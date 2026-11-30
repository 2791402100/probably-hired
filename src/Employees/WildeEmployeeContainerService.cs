using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Items;
using WildeHumanMod.LifeSupport;
using WildeHumanMod.Operations;
using WildeHumanMod.Story;
using WildeHumanMod.Tech;
using WildeHumanMod.Text;
using WildeHumanMod.UI;

namespace WildeHumanMod.Employees
{
    /// <summary>
    /// 员工档案箱实体管理（v0.9.16 像素档案夹 WildeDossierPanel 架构）：
    /// - 外部为标准 2×3 可入箱物品；
    /// - 双击打开为 192×256 像素档案夹窗口（证件照裁切、四态 LED、原版三色进度条、不旋转四色印章墙、3 真实可拖放槽位 + 6×4 专业小皮箱翻页）；
    /// - 完整支持 DECISIONS #4 五锚点区块槽（含 L2/L3 通用分页 ExtraPageTab）与老存档 BFS 节点编号 100% 无损兼容。
    /// </summary>
    public static class WildeEmployeeContainerService
    {
        public const int BriefcaseGridWidth = 6;
        public const int BriefcaseGridHeight = 4;

        public const string RoleStatus = "wilde_status";
        public const string RoleSupply1 = "wilde_supply_1";
        public const string RoleSupply2 = "wilde_supply_2";
        public const string RoleToy = "wilde_toy";
        public const string RoleBriefcase = "wilde_briefcase";

        private class ContainerUiBinding
        {
            public WildeDossierPanel Dossier;
            public GameSlotInventory SlotSupply1;
            public GameSlotInventory SlotSupply2;
            public GameSlotInventory SlotToy;
            public GameGridInventory BriefcaseGrid;
            public GameSlotInventory SlotEquipHead;
            public GameSlotInventory SlotEquipTorso;
            public GameSlotInventory SlotEquipArms;
            public GameSlotInventory SlotEquipLegs;
            public GameSlotInventory SlotEquipGeneral;
        }

        private static readonly Dictionary<GameItem, ContainerUiBinding> UiBindings =
            new Dictionary<GameItem, ContainerUiBinding>();

        /// <summary>
        /// 尚未正式签约的柜台求职候选人临时托管表（避免玩家拒绝购买时污染正式员工花名册）
        /// </summary>
        private static readonly Dictionary<string, EmployeeContainerData> PendingCandidates =
            new Dictionary<string, EmployeeContainerData>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, float> LastUseFeedbackTimes =
            new Dictionary<string, float>(StringComparer.Ordinal);

        public static bool IsPendingCandidate(string empId)
        {
            return !string.IsNullOrEmpty(empId) && PendingCandidates.ContainsKey(empId);
        }

        public static void DiscardPendingCandidate(string empId)
        {
            if (!string.IsNullOrEmpty(empId)) PendingCandidates.Remove(empId);
        }

        /// <summary>
        /// 读档或开启新档时清空会话缓存，避免上一个存档的容器引用残留污染全店扫描
        /// </summary>
        public static void ClearSessionCaches()
        {
            UiBindings.Clear();
            PendingCandidates.Clear();
            LastUseFeedbackTimes.Clear();
            WildeToast.Clear();
        }

        private static void NotifyUseFeedback(EmployeeContainerData emp, bool succeeded, string feedback)
        {
            if (emp == null || string.IsNullOrWhiteSpace(feedback)) return;
            string dedupKey = $"{emp.EmployeeId}|{(succeeded ? "1" : "0")}|{feedback}";
            float now = Time.realtimeSinceStartup;
            if (LastUseFeedbackTimes.TryGetValue(dedupKey, out float last) && (now - last) < 3.0f)
            {
                return;
            }
            LastUseFeedbackTimes[dedupKey] = now;
            string prefix = string.IsNullOrEmpty(emp.DisplayName) ? string.Empty : $"[{emp.DisplayName}] ";
            string text = !string.IsNullOrEmpty(emp.DisplayName) && feedback.Contains(emp.DisplayName)
                ? feedback
                : $"{prefix}{feedback}";
            WildeToast.Show(text, succeeded ? RenderHandler.ColorPalette.LightGreen : RenderHandler.ColorPalette.LightOrange);
        }

        /// <summary>
        /// 返回当前会话中所有已绑定且未被销毁的员工容器缓存（用于全店扫描兜底，自动剔除已销毁的幽灵引用）
        /// </summary>
        public static List<GameItem> GetCachedContainers()
        {
            var list = new List<GameItem>();
            var deadKeys = new List<GameItem>();
            foreach (var kv in UiBindings)
            {
                var item = kv.Key;
                if (item == null || IsContainerElementDestroyed(item))
                {
                    deadKeys.Add(item);
                    continue;
                }
                list.Add(item);
            }
            for (int i = 0; i < deadKeys.Count; i++)
            {
                UiBindings.Remove(deadKeys[i]);
            }
            return list;
        }

        public static bool IsContainerElementDestroyed(GameItem container)
        {
            if (container == null) return true;
            try
            {
                if (container is GameItemElement elem)
                {
                    // GameItem.Destroy() 后其底层 Unity RectTransform / TreeNodeRender 会变为假 null
                    if (elem.rectTransform == null || elem.handler == null || elem.handler.rectTransform == null)
                    {
                        return true;
                    }
                }
            }
            catch
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// 统一安全销毁员工容器：先从 UiBindings 注销避免清晨/全店扫描碰到幽灵面板，再隔离执行关窗、弹出与销毁
        /// </summary>
        public static void UnbindAndSafeDestroyContainer(GameItem containerItem)
        {
            if (containerItem == null) return;
            UiBindings.Remove(containerItem);

            try
            {
                if (containerItem.contentWindow != null && WindowsHandler.current != null)
                {
                    WindowsHandler.CloseWindow(containerItem.contentWindow);
                }
            }
            catch { }

            try
            {
                containerItem.parentInventory?.Expel(containerItem);
            }
            catch { }

            try
            {
                containerItem.Destroy();
            }
            catch { }
        }

        /// <summary>
        /// 供 ModItemDirectory 注册的 2×3 员工容器工厂
        /// </summary>
        public static GameItem CreateEmployeeContainerShell(ModItemDirectory dir)
        {
            var item = dir.Empty();
            item.SetSpriteAndShapeFromMod(ModEntry.ModId, "wilde_employee_container");
            item.name = WildeText.Get("wilde_item_employee_container_unbound");
            item.shortDescription = WildeText.Get("wilde_item_employee_container_desc");
            item.flavorText = WildeText.Get("wilde_item_employee_container_flavor");
            item.unitValue = 0;
            item.SetGameItemType("STORAGE");
            item.SetGameItemType(WildeItemIds.TypeRaceHuman);
            item.EnableTag(WildeItemIds.TagWildeItem, true);
            item.EnableTag(WildeItemIds.TagEmployeeContainer, true);
            item.EnableTag(WildeItemIds.TagRaceHuman, true);
            ModHelper.SetSource(item, ModEntry.ModId, ModEntry.ModDisplayName);
            try { AudioHelper.InitCase(item); } catch { }

            BuildAndAttachMachineryWindow(item);
            return item;
        }

        /// <summary>
        /// 构建 192×256 像素档案夹窗口（WildeDossierPanel）并绑定各专属槽位规则与原生「使用」按钮
        /// </summary>
        public static void BuildAndAttachMachineryWindow(GameItem containerItem)
        {
            if (containerItem == null) return;

            // 若当前会话已绑定过 UI，直接刷新避免覆盖丢失引用
            if (UiBindings.TryGetValue(containerItem, out var existingBinding) && existingBinding != null)
            {
                RefreshContainerLayoutAndVisuals(containerItem);
                return;
            }

            try
            {
                // 1. 若读档已通过工厂创建了 WildeDossierPanel 并由 SaveManager 回填了老存档槽位物品，直接复用
                if (containerItem.contentWindow?.childElement is WildeDossierPanel existingDossier)
                {
                    var reused = new ContainerUiBinding
                    {
                        Dossier = existingDossier,
                        SlotSupply1 = existingDossier.SlotSupply1,
                        SlotSupply2 = existingDossier.SlotSupply2,
                        SlotToy = existingDossier.SlotToy,
                        BriefcaseGrid = existingDossier.BriefcaseGrid,
                        SlotEquipHead = existingDossier.SlotEquipHead,
                        SlotEquipTorso = existingDossier.SlotEquipTorso,
                        SlotEquipArms = existingDossier.SlotEquipArms,
                        SlotEquipLegs = existingDossier.SlotEquipLegs,
                        SlotEquipGeneral = existingDossier.SlotEquipGeneral
                    };
                    UiBindings[containerItem] = reused;
                    existingDossier.RepositionBriefcaseGrid();
                    WireSlotValidatorsAndItemHooks(containerItem, reused);
                    RefreshContainerLayoutAndVisuals(containerItem);
                    return;
                }

                // 2. 创建 4 个原生持久化槽位（严格固定顺序 1/2/Toy/Briefcase，保证 SaveManager BFS 节点号与旧版 100% 一致）
                var slotSupply1 = new GameSlotInventory(2, 2);
                slotSupply1.SetTooltipName(WildeText.Get("wilde_ui_container_slot_supply1_tip"));
                slotSupply1.slotPriorityFunc = (it, inv, slot) => 10;

                var slotSupply2 = new GameSlotInventory(2, 2);
                slotSupply2.SetTooltipName(WildeText.Get("wilde_ui_container_slot_supply2_tip"));
                slotSupply2.slotPriorityFunc = (it, inv, slot) => 9;

                var slotToy = new GameSlotInventory(2, 2);
                slotToy.SetTooltipName(WildeText.Get("wilde_ui_container_slot_toy_tip"));
                slotToy.slotPriorityFunc = (it, inv, slot) => 8;

                var briefcaseGrid = new GameGridInventory(BriefcaseGridWidth, BriefcaseGridHeight);

                // 2b. L1-1 严格追加在 BriefcaseGrid 之后的 5 身体装备槽（BFS 拓扑向后兼容）
                var slotEquipHead = CreateEquipmentSlot(WildeItemIds.EquipSlotHead);
                var slotEquipTorso = CreateEquipmentSlot(WildeItemIds.EquipSlotTorso);
                var slotEquipArms = CreateEquipmentSlot(WildeItemIds.EquipSlotArms);
                var slotEquipLegs = CreateEquipmentSlot(WildeItemIds.EquipSlotLegs);
                var slotEquipGeneral = CreateEquipmentSlot(WildeItemIds.EquipSlotGeneral);

                // 3. 创建无原版灰框的 192×256 Classic PixelWindow（保留原版右上角 ×，夹壳自挂拖动）
                var window = new PixelWindow(
                    WildeDossierPanel.TotalWidth,
                    WildeDossierPanel.TotalHeight,
                    canMove: true,
                    xPadding: 0,
                    yPadding: 0,
                    title: null,
                    style: WindowStyle.Classic
                );
                window.HideBorder();

                var dossier = new WildeDossierPanel(
                    containerItem,
                    window,
                    slotSupply1,
                    slotSupply2,
                    slotToy,
                    briefcaseGrid,
                    slotEquipHead,
                    slotEquipTorso,
                    slotEquipArms,
                    slotEquipLegs,
                    slotEquipGeneral,
                    slot => HandlePanelUseSlot(containerItem, slot)
                );

                window.Attach(dossier);
                containerItem.SetContentWindow(window);
                ContainerHelper.InitContainerItemTagOnly(containerItem);

                var binding = new ContainerUiBinding
                {
                    Dossier = dossier,
                    SlotSupply1 = slotSupply1,
                    SlotSupply2 = slotSupply2,
                    SlotToy = slotToy,
                    BriefcaseGrid = briefcaseGrid,
                    SlotEquipHead = slotEquipHead,
                    SlotEquipTorso = slotEquipTorso,
                    SlotEquipArms = slotEquipArms,
                    SlotEquipLegs = slotEquipLegs,
                    SlotEquipGeneral = slotEquipGeneral
                };

                UiBindings[containerItem] = binding;
                WireSlotValidatorsAndItemHooks(containerItem, binding);
                RefreshContainerLayoutAndVisuals(containerItem);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModEntry.ModDisplayName}] 构建员工档案箱窗口失败: {ex}");
            }
        }

        private static GameSlotInventory CreateEquipmentSlot(string slotKey)
        {
            var slot = new GameSlotInventory(2, 2);
            slot.SetTooltipName(WildeEquipmentConfig.GetSlotDisplayName(slotKey));
            slot.slotPriorityFunc = (it, inv, sl) => 5;
            return slot;
        }

        private static void WireSlotValidatorsAndItemHooks(GameItem containerItem, ContainerUiBinding b)
        {
            // 药品/用品 1：仅允许药品/日用品（以及解锁医生 2 后的伪造品）
            if (b.SlotSupply1 != null)
            {
                b.SlotSupply1.mayInventoryAddItemFunc = (candidate, inv) =>
                    CanInsertIntoSupplySlot(containerItem, candidate);
            }

            // 药品/用品 2：仅在人脉 >= 2 时允许放入药品/日用品
            if (b.SlotSupply2 != null)
            {
                b.SlotSupply2.mayInventoryAddItemFunc = (candidate, inv) =>
                    WildeTechTree.GetMinistryTier() >= 2 && CanInsertIntoSupplySlot(containerItem, candidate);
            }

            // 成人玩具槽：仅在人脉 >= 2 时允许放入成人玩具（兼容《可能是成人用品》）
            if (b.SlotToy != null)
            {
                b.SlotToy.mayInventoryAddItemFunc = (candidate, inv) =>
                    WildeTechTree.GetMinistryTier() >= 2 && CanInsertIntoToySlot(containerItem, candidate);
            }

            // 专业小皮箱自由网格：仅在人脉 >= 3 时开放自由放入
            if (b.BriefcaseGrid != null)
            {
                b.BriefcaseGrid.mayInventoryAddItemFunc = (candidate, inv) =>
                    WildeTechTree.GetMinistryTier() >= 3 && CanInsertIntoBriefcase(containerItem, candidate);
            }

            // L1-1 身体装备槽（按部位匹配；允许死前活体穿脱，无需等待人脉 2）
            WireEquipValidator(containerItem, b.SlotEquipHead, WildeItemIds.EquipSlotHead);
            WireEquipValidator(containerItem, b.SlotEquipTorso, WildeItemIds.EquipSlotTorso);
            WireEquipValidator(containerItem, b.SlotEquipArms, WildeItemIds.EquipSlotArms);
            WireEquipValidator(containerItem, b.SlotEquipLegs, WildeItemIds.EquipSlotLegs);
            WireEquipValidator(containerItem, b.SlotEquipGeneral, WildeItemIds.EquipSlotGeneral);

            // 同时保留原版便捷操作：直接把药品/日用品拖放到 2×3 员工容器上即可主动使用
            containerItem.mayItemTargetThisFunc = (dragged, target) =>
                CanTargetEmployeeWithConsumable(target, dragged);
            containerItem.canItemTargetThisFunc = (dragged, target) =>
                WildeTechTree.IsDoctor1Unlocked && CanTargetEmployeeWithConsumable(target, dragged);
            containerItem.onItemTargetThisFunc = (dragged, target) =>
                HandleDropConsumableOnEmployee(target, dragged);
        }

        private static void WireEquipValidator(GameItem containerItem, GameSlotInventory slot, string slotKey)
        {
            if (slot == null) return;
            slot.mayInventoryAddItemFunc = (candidate, inv) =>
                CanInsertIntoEquipmentSlot(containerItem, candidate, slotKey);
        }

        private static bool CanInsertIntoEquipmentSlot(GameItem containerItem, GameItem candidate, string slotKey)
        {
            if (candidate == null) return false;
            var emp = GetEmployeeData(containerItem);
            if (emp != null && emp.VisualTier == EmployeeVisualTier.Grey_Dead) return false;
            return WildeEquipmentConfig.CanEquipInSlot(candidate, slotKey);
        }

        public static (string SlotKey, GameSlotInventory Slot)[] GetEquipmentSlots(GameItem containerItem)
        {
            if (containerItem != null && UiBindings.TryGetValue(containerItem, out var b) && b != null)
            {
                return new[]
                {
                    (WildeItemIds.EquipSlotHead, b.SlotEquipHead),
                    (WildeItemIds.EquipSlotTorso, b.SlotEquipTorso),
                    (WildeItemIds.EquipSlotArms, b.SlotEquipArms),
                    (WildeItemIds.EquipSlotLegs, b.SlotEquipLegs),
                    (WildeItemIds.EquipSlotGeneral, b.SlotEquipGeneral)
                };
            }
            if (containerItem?.contentWindow?.childElement is WildeDossierPanel panel)
            {
                return new[]
                {
                    (WildeItemIds.EquipSlotHead, panel.SlotEquipHead),
                    (WildeItemIds.EquipSlotTorso, panel.SlotEquipTorso),
                    (WildeItemIds.EquipSlotArms, panel.SlotEquipArms),
                    (WildeItemIds.EquipSlotLegs, panel.SlotEquipLegs),
                    (WildeItemIds.EquipSlotGeneral, panel.SlotEquipGeneral)
                };
            }
            return Array.Empty<(string, GameSlotInventory)>();
        }

        public static GameSlotInventory GetEquipmentSlot(GameItem containerItem, string slotKey)
        {
            if (string.IsNullOrWhiteSpace(slotKey)) return null;
            var slots = GetEquipmentSlots(containerItem);
            for (int i = 0; i < slots.Length; i++)
            {
                if (string.Equals(slots[i].SlotKey, slotKey.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return slots[i].Slot;
                }
            }
            return null;
        }

        public static bool TryGetItemEquipmentSlot(GameItem containerItem, GameItem targetItem, out string slotKey)
        {
            slotKey = string.Empty;
            if (containerItem == null || targetItem == null) return false;
            var slots = GetEquipmentSlots(containerItem);
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].Slot?.childItem == targetItem)
                {
                    slotKey = slots[i].SlotKey;
                    return true;
                }
            }
            return false;
        }

        public static bool HasAnyEquippedItemByData(EmployeeContainerData emp)
        {
            if (emp?.ExtensionData != null)
            {
                if (emp.ExtensionData.TryGetValue(WildeEquipmentTagService.ExtKeyEquipmentTags, out var tagsRaw) &&
                    !string.IsNullOrWhiteSpace(tagsRaw) && tagsRaw != "[]")
                {
                    return true;
                }
                if (emp.ExtensionData.TryGetValue(WildeEmployeeProfileService.ExtKeyEquipTierModifiers, out var modsRaw) &&
                    !string.IsNullOrWhiteSpace(modsRaw) && modsRaw != "{}")
                {
                    return true;
                }
            }

            if (emp == null || string.IsNullOrEmpty(emp.EmployeeId)) return false;
            foreach (var kv in UiBindings)
            {
                var item = kv.Key;
                if (item == null || IsContainerElementDestroyed(item)) continue;
                if (!string.Equals(GetEmployeeId(item), emp.EmployeeId, StringComparison.OrdinalIgnoreCase)) continue;
                var slots = GetEquipmentSlots(item);
                for (int i = 0; i < slots.Length; i++)
                {
                    if (slots[i].Slot?.childItem != null) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 获取员工容器内部全部子槽位中的物品（兼容单槽 + 小皮箱网格）
        /// </summary>
        public static List<GameItem> GetAllInnerItems(GameItem containerItem)
        {
            var result = new List<GameItem>();
            if (containerItem == null) return result;
            var inventories = GraphUtils.FindAllChildrenType<GameInventory>(containerItem, null, null);
            if (inventories == null) return result;

            foreach (var inv in inventories)
            {
                if (inv?.childItems == null) continue;
                foreach (var it in inv.childItems)
                {
                    if (it != null) result.Add(it);
                }
            }
            return result;
        }

        public static string GetEmployeeId(GameItem containerItem)
        {
            if (containerItem == null) return null;
            var tag = containerItem.GetTagReadonly(WildeItemIds.TagEmployeeIdKey);
            if (tag == null) return null;
            var val = tag.GetString();
            return string.IsNullOrEmpty(val) ? null : val;
        }

        public static EmployeeContainerData GetEmployeeData(GameItem containerItem)
        {
            var id = GetEmployeeId(containerItem);
            if (string.IsNullOrEmpty(id)) return null;
            if (WildeSaveRepository.Current.Employees.TryGetValue(id, out var data) && data != null)
            {
                return data;
            }
            if (PendingCandidates.TryGetValue(id, out var pending) && pending != null)
            {
                return pending;
            }
            return null;
        }

        /// <summary>
        /// 为缺失头像的员工自动分配一张原版 NPC 头部立绘 Key；三叶自动绑定/平滑升级至专属立绘 wilde_sanye_portrait
        /// </summary>
        public static void EnsurePortraitKey(EmployeeContainerData data)
        {
            if (data == null) return;

            if (string.Equals(data.EmployeeId, WildeStarterAndSanyeService.SanyeEmployeeId, StringComparison.OrdinalIgnoreCase))
            {
                if (WildeStarterAndSanyeService.EnsureSanyePortraitRegistered() != null)
                {
                    if (!string.Equals(data.PortraitKey, WildeStarterAndSanyeService.SanyePortraitKey, StringComparison.OrdinalIgnoreCase))
                    {
                        data.PortraitKey = WildeStarterAndSanyeService.SanyePortraitKey;
                        WildeSaveRepository.MarkDirty();
                    }
                    return;
                }
            }

            if (!string.IsNullOrEmpty(data.PortraitKey)) return;

            try
            {
                int pick = Math.Abs((data.EmployeeId ?? Guid.NewGuid().ToString()).GetHashCode()) % 5;
                string key = pick switch
                {
                    0 => SpriteDict.GetRandomLowerFemaleSpriteName(),
                    1 => SpriteDict.GetRandomUpperFemaleSpriteName(),
                    2 => SpriteDict.GetRandomMedFemaleSpriteName(),
                    3 => SpriteDict.GetRandomScavFemaleSpriteName(),
                    _ => SpriteDict.GetRandomBMFemaleSpriteName()
                };

                if (string.IsNullOrEmpty(key))
                {
                    key = SpriteDict.GetRandomLowerLevelSpriteName();
                }

                if (!string.IsNullOrEmpty(key))
                {
                    data.PortraitKey = key;
                    WildeSaveRepository.MarkDirty();
                }
            }
            catch
            {
                // 静默忽略未初始化 SpriteDict 的情况
            }
        }

        /// <summary>
        /// 创建一个新的员工数据并生成对应的 2×3 分栏机器容器放到前台
        /// </summary>
        public static GameItem SpawnEmployeeContainer(EmployeeContainerData data, bool moveToFrontCounter = true)
        {
            if (data == null || string.IsNullOrEmpty(data.EmployeeId)) return null;

            EnsurePortraitKey(data);
            WildeEmployeeProfileService.EnsureEmployeeProfileInitialized(data);
            RefreshVisualTier(data);
            WildeSaveRepository.Current.Employees[data.EmployeeId] = data;
            if (!WildeSaveRepository.Current.PriorityList.Contains(data.EmployeeId))
            {
                WildeSaveRepository.Current.PriorityList.Add(data.EmployeeId);
            }
            WildeSaveRepository.MarkDirty();

            var item = ModHelper.SpawnItem(WildeItemIds.EmployeeContainer);
            if (item == null) return null;

            BindEmployeeToItem(item, data);
            ModHelper.SetItemOwnerShip(item, true);

            if (moveToFrontCounter)
            {
                ModHelper.MoveItemToFrontCounter(item);
            }

            // 同步刷新全店已打开的营养膏发放机在库人数与续航显示
            WildeLifeSupportService.RefreshAllDispenserVisuals();

            return item;
        }

        /// <summary>
        /// 为柜台求职者生成尚未正式入册的 2×3 候选员工容器（设置签约价并标记非玩家所有，供原版柜台交易售卖）
        /// </summary>
        public static GameItem CreateUnregisteredCandidateContainer(EmployeeContainerData candidate, int signPrice)
        {
            if (candidate == null || string.IsNullOrEmpty(candidate.EmployeeId)) return null;

            EnsurePortraitKey(candidate);
            WildeEmployeeProfileService.EnsureEmployeeProfileInitialized(candidate);
            RefreshVisualTier(candidate);
            PendingCandidates[candidate.EmployeeId] = candidate;

            var item = ModHelper.SpawnItem(WildeItemIds.EmployeeContainer);
            if (item == null) return null;

            BindEmployeeToItem(item, candidate);
            ModHelper.SetItemOwnerShip(item, false);
            item.SetValue(Math.Max(1, signPrice));
            return item;
        }

        /// <summary>
        /// 玩家在原版柜台付款购入求职者容器后，正式将其写入存档花名册并纳入维生顺位
        /// </summary>
        public static void RegisterPurchasedCandidate(EmployeeContainerData candidate, GameItem containerItem)
        {
            if (candidate == null || string.IsNullOrEmpty(candidate.EmployeeId)) return;

            PendingCandidates.Remove(candidate.EmployeeId);
            EnsurePortraitKey(candidate);
            WildeEmployeeProfileService.EnsureEmployeeProfileInitialized(candidate);
            RefreshVisualTier(candidate);

            var save = WildeSaveRepository.Current;
            save.Employees[candidate.EmployeeId] = candidate;
            if (!save.PriorityList.Contains(candidate.EmployeeId))
            {
                save.PriorityList.Add(candidate.EmployeeId);
            }
            WildeSaveRepository.MarkDirty();

            if (containerItem != null)
            {
                ModHelper.SetItemOwnerShip(containerItem, true);
                containerItem.SetValue(0);
                RefreshContainerLayoutAndVisuals(containerItem);
            }

            WildeLifeSupportService.RefreshAllDispenserVisuals();
        }

        public static void BindEmployeeToItem(GameItem item, EmployeeContainerData data)
        {
            if (item == null || data == null) return;

            // 严格参照原版 ModHelper.SetSource：skipValidate=false 以便提交 ValidateShapeState
            item.ModifyTag(WildeItemIds.TagEmployeeIdKey, t =>
            {
                t.SetEnabled(true);
                t.SetString(data.EmployeeId);
            }, false);

            BuildAndAttachMachineryWindow(item);
            RefreshContainerLayoutAndVisuals(item);
        }

        /// <summary>
        /// 根据当前人脉等级（1/2/3）与赤脚医生 1 状态，动态显隐分栏并刷新状态文本与名称颜色
        /// </summary>
        public static void RefreshContainerLayoutAndVisuals(GameItem containerItem)
        {
            if (containerItem == null) return;
            if (IsContainerElementDestroyed(containerItem))
            {
                UiBindings.Remove(containerItem);
                return;
            }

            var emp = GetEmployeeData(containerItem);
            if (emp != null)
            {
                SyncItemVisualDisplay(containerItem, emp);
            }

            if (!UiBindings.TryGetValue(containerItem, out var b) || b == null) return;

            int ministryTier = WildeTechTree.GetMinistryTier();
            bool doctor1 = WildeTechTree.IsDoctor1Unlocked;

            try
            {
                b.Dossier?.RefreshData(emp, ministryTier, doctor1);
            }
            catch
            {
                // 若底层 Unity UI 对象已被销毁，自动清理失效绑定防止清晨唤醒或切换场景时抛 NRE
                UiBindings.Remove(containerItem);
                return;
            }

            try
            {
                containerItem.contentWindow?.Validate();
            }
            catch
            {
                // 窗口尚未打开时 Validate 可能无 Canvas，忽略即可
            }

            WildeClientOperationsService.RefreshActiveBuyerTableQuotesIfPresent(containerItem);
        }

        private static void HandlePanelUseSlot(GameItem containerItem, GameSlotInventory slot)
        {
            if (containerItem == null || slot == null) return;
            var emp = GetEmployeeData(containerItem);
            if (emp == null) return;

            var child = slot.childItem;
            if (child == null)
            {
                string emptyMsg = WildeText.Get("wilde_feedback_slot_empty");
                NotifyUseFeedback(emp, false, emptyMsg);
                Debug.Log($"[{ModEntry.ModDisplayName}] [{emp.DisplayName}] {emptyMsg}");
                return;
            }

            bool used = TryUseItemOnEmployee(emp, containerItem, child, out string msg);
            if (used)
            {
                RemoveConsumableAfterUse(child);
            }

            RefreshContainerLayoutAndVisuals(containerItem);
            NotifyUseFeedback(emp, used, msg);
            Debug.Log($"[{ModEntry.ModDisplayName}] [面板按钮用药] {emp.DisplayName}: {msg}");
        }

        /// <summary>
        /// 严格按 DESIGN.md v1.1 刷新员工四档状态
        /// </summary>
        public static EmployeeVisualTier RefreshVisualTier(EmployeeContainerData emp)
        {
            if (emp == null) return EmployeeVisualTier.Black_Normal;

            if (emp.VisualTier == EmployeeVisualTier.Grey_Dead)
            {
                return EmployeeVisualTier.Grey_Dead;
            }

            var bal = WildeBalanceConfig.Current;
            int hungerThirstThreshold = Mathf.Clamp(bal.LifeSupport.HungerThirstDiscomfortThresholdPct, 1, 100);

            bool hasAnyDiscomfort =
                emp.FatigueDaysRemaining > 0 ||
                emp.HasDrugOverdoseInjury ||
                emp.HasInsomniaDebuff ||
                emp.HungerValue < hungerThirstThreshold ||
                emp.HydrationValue < hungerThirstThreshold ||
                (emp.HasSentinelSyndrome && emp.SentinelSafeDaysRemaining <= 0) ||
                (emp.HealthConditions != null &&
                 (emp.HealthConditions.Contains(HealthConditionType.Injured) ||
                  emp.HealthConditions.Contains(HealthConditionType.DrugOverdoseInjury) ||
                  emp.HealthConditions.Contains(HealthConditionType.Disease) ||
                  emp.HealthConditions.Contains(HealthConditionType.Insomnia) ||
                  emp.HealthConditions.Contains(HealthConditionType.BodyDiscomfort)));

            if (hasAnyDiscomfort)
            {
                emp.VisualTier = EmployeeVisualTier.Red_Discomfort;
                return emp.VisualTier;
            }

            bool allNeedsMet =
                emp.ConsecutiveNoFoodDays == 0 &&
                emp.ConsecutiveNoWaterDays == 0 &&
                emp.ConsecutiveNoBedDays == 0;

            if (emp.Satisfaction > bal.SatisfactionAndDefection.ComfortMinSatisfaction &&
                allNeedsMet &&
                emp.FatigueDaysRemaining == 0 &&
                emp.RestedWithoutFatigueYesterday)
            {
                emp.VisualTier = EmployeeVisualTier.Green_Comfort;
                return emp.VisualTier;
            }

            emp.VisualTier = EmployeeVisualTier.Black_Normal;
            return emp.VisualTier;
        }

        public static List<string> BuildDiscomfortCauseLabels(EmployeeContainerData emp)
        {
            var labels = new List<string>(9);
            if (emp == null || emp.VisualTier == EmployeeVisualTier.Grey_Dead) return labels;

            void TryAdd(string key, params object[] args)
            {
                if (!WildeText.HasKey(key)) return;
                string text = WildeText.Get(key, args);
                if (!string.IsNullOrWhiteSpace(text) && !string.Equals(text, key, StringComparison.Ordinal))
                {
                    labels.Add(text);
                }
            }

            int hungerThirstThreshold = Mathf.Clamp(WildeBalanceConfig.Current.LifeSupport.HungerThirstDiscomfortThresholdPct, 1, 100);

            if (emp.FatigueDaysRemaining > 0) TryAdd("wilde_led_cause_fatigue", emp.FatigueDaysRemaining);
            if (emp.HasDrugOverdoseInjury || (emp.HealthConditions != null && emp.HealthConditions.Contains(HealthConditionType.DrugOverdoseInjury))) TryAdd("wilde_led_cause_overdose");
            if (emp.HasInsomniaDebuff || (emp.HealthConditions != null && emp.HealthConditions.Contains(HealthConditionType.Insomnia))) TryAdd("wilde_led_cause_insomnia");
            if (emp.HungerValue < hungerThirstThreshold) TryAdd("wilde_led_cause_hunger", emp.HungerValue);
            if (emp.HydrationValue < hungerThirstThreshold) TryAdd("wilde_led_cause_water", emp.HydrationValue);
            if (emp.HasSentinelSyndrome && emp.SentinelSafeDaysRemaining <= 0) TryAdd("wilde_led_cause_sentinel");
            if (emp.HealthConditions != null && emp.HealthConditions.Contains(HealthConditionType.Injured)) TryAdd("wilde_led_cause_injured");
            if (emp.HealthConditions != null && emp.HealthConditions.Contains(HealthConditionType.Disease)) TryAdd("wilde_led_cause_disease");
            if (emp.HealthConditions != null && emp.HealthConditions.Contains(HealthConditionType.BodyDiscomfort)) TryAdd("wilde_led_cause_body_discomfort");

            return labels;
        }

        public static string BuildDiscomfortCauseSummary(EmployeeContainerData emp)
        {
            var labels = BuildDiscomfortCauseLabels(emp);
            return labels.Count > 0 ? string.Join(" · ", labels) : string.Empty;
        }

        public static void SyncItemVisualDisplay(GameItem item, EmployeeContainerData emp)
        {
            if (item == null || emp == null) return;
            RefreshVisualTier(emp);

            string tierBadge;
            string hexColor;
            switch (emp.VisualTier)
            {
                case EmployeeVisualTier.Green_Comfort:
                    tierBadge = WildeText.Get("wilde_tier_comfort");
                    hexColor = "#4EE44E";
                    break;
                case EmployeeVisualTier.Red_Discomfort:
                    tierBadge = WildeText.Get("wilde_tier_discomfort");
                    hexColor = "#FF5555";
                    break;
                case EmployeeVisualTier.Grey_Dead:
                    tierBadge = WildeText.Get("wilde_tier_dead");
                    hexColor = "#888888";
                    break;
                default:
                    tierBadge = WildeText.Get("wilde_tier_normal");
                    hexColor = "#E6E6E6";
                    break;
            }

            item.name = $"<color={hexColor}>[{tierBadge}] {emp.DisplayName}</color>";
            item.shortDescription = WildeText.Get("wilde_item_employee_container_desc");
            item.flavorText = WildeText.Get("wilde_item_employee_container_flavor");
            SyncEmployeeRaceTypeAndTag(item, emp);
            if (!IsPendingCandidate(emp.EmployeeId))
            {
                // 在库活体员工平时估值保持 0（防普通 NPC 误买或窃贼估值挑中），外派交易时由原生报价补丁动态覆写；
                // 仅灰字死亡容器保留尸体回收底价
                item.unitValue = emp.VisualTier == EmployeeVisualTier.Grey_Dead
                    ? WildeBalanceConfig.Current.PricingAndEconomy.CorpseRecyclePriceMin
                    : 0;
            }
        }

        private static bool CanInsertIntoSupplySlot(GameItem containerItem, GameItem candidate)
        {
            if (candidate == null) return false;
            if (candidate.IsTag(WildeItemIds.TagEmployeeContainer)) return false;

            var emp = GetEmployeeData(containerItem);
            if (emp != null && emp.VisualTier == EmployeeVisualTier.Grey_Dead) return false;

            if (candidate.IsTag(WildeItemIds.TagForgeryItem))
                return WildeTechTree.IsDoctor2Unlocked;

            return IsMedOrDailySupply(candidate);
        }

        private static bool CanInsertIntoToySlot(GameItem containerItem, GameItem candidate)
        {
            if (candidate == null) return false;
            if (candidate.IsTag(WildeItemIds.TagEmployeeContainer)) return false;

            var emp = GetEmployeeData(containerItem);
            if (emp != null && emp.VisualTier == EmployeeVisualTier.Grey_Dead) return false;

            // 先询问 L2/L3 挂载的 IUnitModSlotProvider
            if (ModEntry.DispatchRegistry != null)
            {
                ModEntry.DispatchRegistry.TryGetUnitType(emp?.UnitTypeId, out var typeDef);
                foreach (var provider in ModEntry.DispatchRegistry.SlotProviders)
                {
                    if (provider != null && provider.AppliesTo(emp, typeDef))
                    {
                        return provider.CanAcceptPropSlotItem(emp, candidate, out _);
                    }
                }
            }

            // L1 通用道具槽默认接收合法携带道具/日用品/工具，不接收容器套娃
            return !candidate.IsTag(WildeItemIds.TagForgeryItem) || WildeTechTree.IsDoctor2Unlocked;
        }

        private static bool CanInsertIntoBriefcase(GameItem containerItem, GameItem candidate)
        {
            if (candidate == null) return false;
            if (candidate.IsTag(WildeItemIds.TagEmployeeContainer)) return false;

            var emp = GetEmployeeData(containerItem);
            if (emp != null && emp.VisualTier == EmployeeVisualTier.Grey_Dead) return false;

            if (candidate.IsTag(WildeItemIds.TagForgeryItem) && !WildeTechTree.IsDoctor2Unlocked)
                return false;

            return true;
        }

        public static bool IsUsableCareItem(GameItem item)
        {
            if (item == null) return false;
            var id = item.identifier ?? string.Empty;
            if (string.IsNullOrWhiteSpace(id)) return false;
            if (string.Equals(id, WildeItemIds.AntiFatigueLite, StringComparison.OrdinalIgnoreCase))
                return false;

            if (WildeBalanceConfig.Current != null && WildeBalanceConfig.Current.IsItemInEmployeeUseWhitelist(id))
                return true;

            if (ModEntry.DispatchRegistry != null && ModEntry.DispatchRegistry.IsEmployeeUsableItem(id))
                return true;

            return false;
        }

        public static bool IsCarriableSupply(GameItem item)
        {
            if (item == null) return false;
            var id = item.identifier ?? string.Empty;
            if (string.IsNullOrWhiteSpace(id)) return false;
            if (string.Equals(id, WildeItemIds.AntiFatigueLite, StringComparison.OrdinalIgnoreCase))
                return false;

            if (WildeBalanceConfig.Current != null && WildeBalanceConfig.Current.IsItemInEmployeeCarryWhitelist(id))
                return true;

            if (ModEntry.DispatchRegistry != null && ModEntry.DispatchRegistry.IsEmployeeCarriableItem(id))
                return true;

            return false;
        }

        public static bool IsMedOrDailySupply(GameItem item)
        {
            return IsUsableCareItem(item) || IsCarriableSupply(item);
        }

        private static bool CanTargetEmployeeWithConsumable(GameItem containerItem, GameItem consumable)
        {
            if (containerItem == null || consumable == null) return false;
            if (!containerItem.IsTag(WildeItemIds.TagEmployeeContainer)) return false;
            if (consumable.IsTag(WildeItemIds.TagEmployeeContainer)) return false;
            return IsUsableCareItem(consumable);
        }

        private static void HandleDropConsumableOnEmployee(GameItem containerItem, GameItem consumable)
        {
            var emp = GetEmployeeData(containerItem);
            if (emp == null) return;

            bool used = TryUseItemOnEmployee(emp, containerItem, consumable, out string feedback);
            if (used)
            {
                RemoveConsumableAfterUse(consumable);
            }

            RefreshContainerLayoutAndVisuals(containerItem);
            NotifyUseFeedback(emp, used, feedback);
            Debug.Log($"[{ModEntry.ModDisplayName}] [拖放主动用药] {emp.DisplayName}: {feedback}");
        }

        /// <summary>
        /// 赤脚医生 1 在库主动使用药物/日用品（含 v1.1 清疲惫药防永动机锁定规则）
        /// </summary>
        public static bool TryUseItemOnEmployee(
            EmployeeContainerData emp,
            GameItem containerItem,
            GameItem consumable,
            out string feedback)
        {
            if (emp == null || consumable == null)
            {
                feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_invalid"));
                return false;
            }

            if (!WildeTechTree.IsDoctor1Unlocked)
            {
                feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_doctor_locked"));
                return false;
            }

            if (emp.VisualTier == EmployeeVisualTier.Grey_Dead)
            {
                feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_dead"));
                return false;
            }

            var bal = WildeBalanceConfig.Current;
            string id = consumable.identifier ?? string.Empty;

            // 疲惫轻为低于街头标准的稀释品，严格排除一切员工用药与派遣效用（仅可出售）
            if (string.Equals(id, WildeItemIds.AntiFatigueLite, StringComparison.OrdinalIgnoreCase))
            {
                feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_lite_block"));
                return false;
            }

            if (IsCarriableSupply(consumable) && !IsUsableCareItem(consumable))
            {
                feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_carry_only"));
                return false;
            }

            // 1. 强效清疲惫剂（v1.1 防永动机规则，按 identifier 精准匹配）
            if (string.Equals(id, WildeItemIds.AntiFatigueDrug, StringComparison.OrdinalIgnoreCase))
            {
                if (emp.HasDrugOverdoseInjury)
                {
                    feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_injured_block"));
                    return false;
                }

                if (emp.FatigueDaysRemaining <= 0)
                {
                    feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_no_fatigue"));
                    return false;
                }

                if (emp.AntiFatigueDosesThisCycle >= bal.ConsumablesAndDrugs.AntiFatigueMaxDosesPerCycle)
                {
                    emp.AntiFatigueDosesThisCycle++;
                    if (bal.ConsumablesAndDrugs.AntiFatigueOverdoseTriggersInjury)
                    {
                        emp.HasDrugOverdoseInjury = true;
                        if (!emp.HealthConditions.Contains(HealthConditionType.DrugOverdoseInjury))
                        {
                            emp.HealthConditions.Add(HealthConditionType.DrugOverdoseInjury);
                        }
                    }

                    RefreshContainerLayoutAndVisuals(containerItem);
                    WildeSaveRepository.MarkDirty();
                    feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_overdose"));
                    return true;
                }

                emp.FatigueDaysRemaining = Math.Max(0, emp.FatigueDaysRemaining - bal.ConsumablesAndDrugs.AntiFatigueReductionDays);
                emp.AntiFatigueDosesThisCycle++;
                if (emp.FatigueDaysRemaining == 0)
                {
                    emp.AntiFatigueDosesThisCycle = 0;
                }

                RefreshContainerLayoutAndVisuals(containerItem);
                WildeSaveRepository.MarkDirty();
                feedback = WildeText.JoinPipeForLog(WildeText.Get(
                    "wilde_feedback_med_taken",
                    bal.ConsumablesAndDrugs.AntiFatigueReductionDays,
                    emp.FatigueDaysRemaining,
                    emp.AntiFatigueDosesThisCycle,
                    bal.ConsumablesAndDrugs.AntiFatigueMaxDosesPerCycle
                ));
                return true;
            }

            // 2. 免疫宁注射器（原版 ID: large_purple_injector，延长哨兵崩溃综合征安全期 +7 天，上限 14 天；兼治 L1-3 水质身体不适）
            if (id == WildeItemIds.VanillaImmunivaxInjector ||
                id.Equals("immunivax", StringComparison.OrdinalIgnoreCase) ||
                consumable.IsTag("carmicheal"))
            {
                bool hasWaterDiscomfort = emp.HealthConditions != null && emp.HealthConditions.Contains(HealthConditionType.BodyDiscomfort);
                if (!emp.HasSentinelSyndrome && !hasWaterDiscomfort)
                {
                    feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_no_sentinel"));
                    return false;
                }

                if (!emp.HasSentinelSyndrome && hasWaterDiscomfort)
                {
                    WildeLifeSupportService.ClearWaterDiscomfort(emp);
                    RefreshContainerLayoutAndVisuals(containerItem);
                    WildeSaveRepository.MarkDirty();
                    feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_water_discomfort_healed", emp.DisplayName));
                    return true;
                }

                int safeAddDays = Math.Max(1, bal.SentinelSyndrome.SafePeriodDays);
                int maxSafeDays = Math.Max(safeAddDays, bal.SentinelSyndrome.MaxSafePeriodDays);
                if (emp.SentinelSafeDaysRemaining >= maxSafeDays)
                {
                    if (hasWaterDiscomfort)
                    {
                        WildeLifeSupportService.ClearWaterDiscomfort(emp);
                        RefreshContainerLayoutAndVisuals(containerItem);
                        WildeSaveRepository.MarkDirty();
                        feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_water_discomfort_healed", emp.DisplayName));
                        return true;
                    }
                    feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_sentinel_max", maxSafeDays));
                    return false;
                }

                int beforeDays = emp.SentinelSafeDaysRemaining;
                int baseDays = Math.Max(0, beforeDays);
                emp.SentinelSafeDaysRemaining = Math.Min(maxSafeDays, baseDays + safeAddDays);
                emp.HealthConditions.Remove(HealthConditionType.SentinelSyndrome);
                WildeLifeSupportService.ClearWaterDiscomfort(emp);
                RefreshContainerLayoutAndVisuals(containerItem);
                WildeSaveRepository.MarkDirty();
                feedback = WildeText.JoinPipeForLog(WildeText.Get(
                    "wilde_feedback_sentinel_shot",
                    beforeDays,
                    emp.SentinelSafeDaysRemaining,
                    emp.SentinelIrreversibleDamage.ToString("0.#")
                ));
                return true;
            }

            // 3. 绷带/外伤药：治疗受伤、药物过量内伤或 L1-3 水质身体不适
            if (id.IndexOf("bandage", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("salve", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("blood_bag", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bool hadInjury = emp.HasDrugOverdoseInjury ||
                                 emp.HealthConditions.Contains(HealthConditionType.Injured) ||
                                 emp.HealthConditions.Contains(HealthConditionType.DrugOverdoseInjury);
                bool hadWaterDiscomfort = emp.HealthConditions.Contains(HealthConditionType.BodyDiscomfort);
                if (!hadInjury && !hadWaterDiscomfort)
                {
                    feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_no_injury"));
                    return false;
                }

                emp.HasDrugOverdoseInjury = false;
                emp.HealthConditions.Remove(HealthConditionType.Injured);
                emp.HealthConditions.Remove(HealthConditionType.DrugOverdoseInjury);
                WildeLifeSupportService.ClearWaterDiscomfort(emp);
                RefreshContainerLayoutAndVisuals(containerItem);
                WildeSaveRepository.MarkDirty();
                feedback = WildeText.JoinPipeForLog(hadInjury
                    ? WildeText.Get("wilde_feedback_healed")
                    : WildeText.Get("wilde_feedback_water_discomfort_healed", emp.DisplayName));
                return true;
            }

            // 4. 奢侈护理品（香水/护肤霜等，受每日限次约束）
            if (id.IndexOf("perfume", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("skincare", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                int maxPerDay = bal.SatisfactionAndDefection.CareItemMaxUsesPerDay;
                if (emp.CareItemsUsedToday >= maxPerDay)
                {
                    feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_care_max", emp.CareItemsUsedToday, maxPerDay));
                    return false;
                }

                int gain = bal.SatisfactionAndDefection.LuxuryItemSatGain;
                emp.Satisfaction = Mathf.Clamp(emp.Satisfaction + gain, 0, 100);
                emp.CareItemsUsedToday++;
                RefreshContainerLayoutAndVisuals(containerItem);
                WildeSaveRepository.MarkDirty();
                feedback = WildeText.JoinPipeForLog(WildeText.Get(
                    "wilde_feedback_care_lux",
                    gain,
                    emp.Satisfaction,
                    emp.CareItemsUsedToday,
                    maxPerDay
                ));
                return true;
            }

            // 5. 常规基础日用品（牙膏/卫生纸/洗发水等，受每日限次约束）
            if (IsUsableCareItem(consumable))
            {
                int maxPerDay = bal.SatisfactionAndDefection.CareItemMaxUsesPerDay;
                if (emp.CareItemsUsedToday >= maxPerDay)
                {
                    feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_care_max", emp.CareItemsUsedToday, maxPerDay));
                    return false;
                }

                int gain = bal.SatisfactionAndDefection.BasicCareItemSatGain;
                emp.Satisfaction = Mathf.Clamp(emp.Satisfaction + gain, 0, 100);
                emp.CareItemsUsedToday++;
                RefreshContainerLayoutAndVisuals(containerItem);
                WildeSaveRepository.MarkDirty();
                feedback = WildeText.JoinPipeForLog(WildeText.Get(
                    "wilde_feedback_care_basic",
                    gain,
                    emp.Satisfaction,
                    emp.CareItemsUsedToday,
                    maxPerDay
                ));
                return true;
            }

            feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_unusable"));
            return false;
        }

        public static void RemoveConsumableAfterUse(GameItem consumable)
        {
            if (consumable == null) return;
            try
            {
                if (consumable.unitCount > 1)
                {
                    consumable.SetAmount(consumable.unitCount - 1);
                    return;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 递减堆叠消耗品数量时警告: {ex.Message}");
            }

            // 隔离关闭窗口、Expel 与 Destroy，防止隐藏容器窗口内 Expel 抛 TreeNodeRender.SetParent 空引用而跳过 Destroy
            try
            {
                if (consumable.contentWindow != null && WindowsHandler.current != null)
                {
                    WindowsHandler.CloseWindow(consumable.contentWindow);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 关闭消耗品子窗口时警告: {ex.Message}");
            }

            try
            {
                consumable.parentInventory?.Expel(consumable);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 从槽位弹出已消耗物品时警告: {ex.Message}");
            }

            try
            {
                consumable.Destroy();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 销毁已消耗物品时警告: {ex.Message}");
            }
        }

        private static RenderHandler.ColorPalette GetStatusMeterColor(float ratio, RenderHandler.ColorPalette healthyColor)
        {
            if (ratio < 0.25f) return RenderHandler.ColorPalette.LightRed;
            if (ratio < 0.60f) return RenderHandler.ColorPalette.Yellow;
            return healthyColor;
        }

        /// <summary>
        /// 将员工的种族/单位类型（如 human -> HUMAN / WILDE_RACE_HUMAN；L2/L3 非人类如 android / doppelganger 等）
        /// 同步写入物品原版类型栏（GameItemType）与功能 Tag，便于弹窗顶部原生显示 [人类] 及跨 Mod 判定
        /// </summary>
        public static void SyncEmployeeRaceTypeAndTag(GameItem item, EmployeeContainerData emp)
        {
            if (item == null) return;
            string unitTypeId = (emp != null && !string.IsNullOrWhiteSpace(emp.UnitTypeId))
                ? emp.UnitTypeId.Trim().ToLowerInvariant()
                : "human";
            string targetType = unitTypeId.ToUpperInvariant();
            string targetTag = WildeItemIds.TagRacePrefix + targetType;

            try
            {
                // 清理旧的已注册种族类型，防止物种切换或读档迁移后残留双种族标签
                if (ModEntry.DispatchRegistry?.Units != null)
                {
                    foreach (var def in ModEntry.DispatchRegistry.Units.GetAllUnitTypes())
                    {
                        if (def == null || string.IsNullOrWhiteSpace(def.UnitTypeId)) continue;
                        string otherType = def.UnitTypeId.Trim().ToUpperInvariant();
                        if (!string.Equals(otherType, targetType, StringComparison.OrdinalIgnoreCase))
                        {
                            item.RemoveGameItemType(otherType);
                            item.DisableTag(WildeItemIds.TagRacePrefix + otherType);
                        }
                    }
                }
                if (!string.Equals(targetType, WildeItemIds.TypeRaceHuman, StringComparison.OrdinalIgnoreCase))
                {
                    item.RemoveGameItemType(WildeItemIds.TypeRaceHuman);
                    item.DisableTag(WildeItemIds.TagRaceHuman);
                }

                item.SetGameItemType(targetType);
                item.EnableTag(targetTag, true);
            }
            catch { }
        }

        private static string GetUnitTypeDisplayLabel(EmployeeContainerData emp)
        {
            return WildeClientOperationsService.GetRaceDisplayName(emp?.UnitTypeId);
        }

        /// <summary>
        /// 渲染员工档案箱悬浮窗详细信息（对齐原版 HusbandryHelper + AnimalCage：纯 ColorPalette 色板 + AddProgressBar 状态条 + 中文 Tag）
        /// </summary>
        public static void AppendEmployeeTooltip(RichTextBuilder builder, GameItem item)
        {
            if (builder == null || item == null || !item.IsTag(WildeItemIds.TagEmployeeContainer))
                return;

            var emp = GetEmployeeData(item);
            if (emp == null)
            {
                builder.AddLine(WildeText.Get("wilde_tip_emp_unbound"), ignoreEmpty: true, RenderHandler.ColorPalette.LightGray);
                return;
            }

            // 注意：悬浮窗渲染期间不可调用 RefreshContainerLayoutAndVisuals 覆盖 unitValue，仅刷新四档状态
            RefreshVisualTier(emp);
            int tier = WildeTechTree.GetMinistryTier();
            string slotKey = tier >= 3 ? "wilde_tip_emp_tier_3" : (tier == 2 ? "wilde_tip_emp_tier_2" : "wilde_tip_emp_tier_1");
            string contractDesc = emp.ContractDaysRemaining < 0
                ? WildeText.Get("wilde_tip_emp_contract_forever")
                : WildeText.Get("wilde_tip_emp_contract_days", emp.ContractDaysRemaining);

            // 1. 身份与日薪契约头（对齐原版 HusbandryHelper.CreateItemTooltip 的 Cyan + LightCyan 两行）
            builder.AddLine(
                WildeText.Get("wilde_tip_emp_header", emp.DisplayName, GetUnitTypeDisplayLabel(emp)),
                ignoreEmpty: true,
                RenderHandler.ColorPalette.Cyan
            );
            builder.AddLine(
                WildeText.Get("wilde_tip_emp_rate_contract", emp.AppearanceBasePrice, contractDesc),
                ignoreEmpty: true,
                RenderHandler.ColorPalette.LightCyan
            );

            builder.AddLine(" ");

            // 2. 三条原版 AddProgressBar 状态条（按原版红 <25% / 黄 <60% / 绿或青 >=60% 变色）
            float satRatio = Mathf.Clamp01(emp.Satisfaction / 100f);
            var satColor = GetStatusMeterColor(satRatio, RenderHandler.ColorPalette.Green);
            builder.Add(WildeText.Get("wilde_tip_emp_sat"), RenderHandler.ColorPalette.LightCyan);
            builder.AddProgressBar(satRatio, 10, satColor, RenderHandler.ColorPalette.VeryDarkCyan, null, " ");
            builder.AddLine($"({emp.Satisfaction}/100)", ignoreEmpty: true, satColor);

            float hungerRatio = Mathf.Clamp01(emp.HungerValue / 100f);
            var hungerColor = GetStatusMeterColor(hungerRatio, RenderHandler.ColorPalette.LightCyan);
            builder.Add(WildeText.Get("wilde_tip_emp_hunger"), RenderHandler.ColorPalette.LightCyan);
            builder.AddProgressBar(hungerRatio, 10, hungerColor, RenderHandler.ColorPalette.VeryDarkCyan, null, " ");
            builder.AddLine($"({emp.HungerValue}%)", ignoreEmpty: true, hungerColor);

            float waterRatio = Mathf.Clamp01(emp.HydrationValue / 100f);
            var waterColor = GetStatusMeterColor(waterRatio, RenderHandler.ColorPalette.LightCyan);
            builder.Add(WildeText.Get("wilde_tip_emp_water"), RenderHandler.ColorPalette.LightCyan);
            builder.AddProgressBar(waterRatio, 10, waterColor, RenderHandler.ColorPalette.VeryDarkCyan, null, " ");
            builder.AddLine($"({emp.HydrationValue}%)", ignoreEmpty: true, waterColor);

            // 2b. L1 基础维度简览行（容貌/体力/口才/灵巧/仪态 + 装备加档提示）
            var dimSummary = WildeEmployeeProfileService.GetActiveDimensionSummary(emp);
            if (dimSummary.Count > 0)
            {
                builder.Add(WildeText.Get("wilde_tip_emp_dims"), RenderHandler.ColorPalette.LightCyan);
                for (int i = 0; i < dimSummary.Count; i++)
                {
                    var ds = dimSummary[i];
                    if (i > 0) builder.Add(" / ", RenderHandler.ColorPalette.LightGray);
                    string dName = WildeDimensionConfig.ResolveDimensionDisplayName(ds.Dimension);
                    string tShort = WildeDimensionConfig.ResolveTierShortLabel(ds.FinalTier);
                    string text = ds.TierShift != 0
                        ? $"{dName}:{tShort}({(ds.TierShift > 0 ? $"+{ds.TierShift}" : ds.TierShift.ToString())})"
                        : $"{dName}:{tShort}";
                    var color = ds.TierShift > 0
                        ? RenderHandler.ColorPalette.LightGreen
                        : (ds.FinalTierIndex == 0 ? RenderHandler.ColorPalette.LightOrange : RenderHandler.ColorPalette.LightCyan);
                    builder.Add(text, color);
                }
                builder.AddLine("");
            }

            // 3. 特征 Tag 行（走本地化中文显示名；瑕疵 Tag 标橙色，常规 Tag 标浅青）
            builder.Add(WildeText.Get("wilde_tip_emp_tags"), RenderHandler.ColorPalette.LightCyan);
            if (emp.Tags == null || emp.Tags.Count == 0)
            {
                builder.AddLine(WildeText.Get("wilde_tip_emp_tags_none"), ignoreEmpty: true, RenderHandler.ColorPalette.LightGray);
            }
            else
            {
                for (int i = 0; i < emp.Tags.Count; i++)
                {
                    string rawTag = emp.Tags[i];
                    string canonical = WildeTagPoolConfig.ResolveAlias(rawTag);
                    string label = WildeClientOperationsService.GetTagDisplayName(canonical);
                    bool isFlaw = ModEntry.DispatchRegistry != null &&
                                  ModEntry.DispatchRegistry.TryGetTagDefinition(canonical, out var td) &&
                                  td != null &&
                                  string.Equals(td.Category, "flaw", StringComparison.OrdinalIgnoreCase);

                    if (i > 0)
                    {
                        builder.Add(" / ", RenderHandler.ColorPalette.LightGray);
                    }
                    builder.Add(label, isFlaw ? RenderHandler.ColorPalette.LightOrange : RenderHandler.ColorPalette.LightCyan);
                }
                builder.AddLine("");
            }

            // 4. 仅在触发时出现的语义色状态/增益/异常行（零 ASCII 装饰符）
            if (emp.VisualTier == EmployeeVisualTier.Red_Discomfort)
            {
                string causes = BuildDiscomfortCauseSummary(emp);
                if (!string.IsNullOrEmpty(causes))
                {
                    builder.AddLine(
                        WildeText.Get("wilde_tip_emp_discomfort_causes", causes),
                        ignoreEmpty: true,
                        RenderHandler.ColorPalette.LightRed
                    );
                }
            }

            if (IsPendingCandidate(emp.EmployeeId) &&
                !string.IsNullOrEmpty(emp.EmployeeId) &&
                emp.EmployeeId.StartsWith("barter_", StringComparison.OrdinalIgnoreCase))
            {
                builder.AddLine(WildeText.Get("wilde_tip_emp_barter"), ignoreEmpty: true, RenderHandler.ColorPalette.LightYellow);
            }

            if (emp.RestedWithoutFatigueYesterday && emp.VisualTier != EmployeeVisualTier.Grey_Dead)
            {
                builder.AddLine(WildeText.Get("wilde_tip_emp_rested"), ignoreEmpty: true, RenderHandler.ColorPalette.LightGreen);
            }

            if (emp.FatigueDaysRemaining > 0)
            {
                builder.AddLine(
                    WildeText.Get("wilde_tip_emp_fatigue", emp.FatigueDaysRemaining, emp.AntiFatigueDosesThisCycle, WildeBalanceConfig.Current.ConsumablesAndDrugs.AntiFatigueMaxDosesPerCycle),
                    ignoreEmpty: true,
                    RenderHandler.ColorPalette.Yellow
                );
            }

            if (emp.HasDrugOverdoseInjury)
            {
                builder.AddLine(WildeText.Get("wilde_tip_emp_overdose"), ignoreEmpty: true, RenderHandler.ColorPalette.LightRed, bold: true);
            }

            if (emp.HasInsomniaDebuff)
            {
                int penaltyPct = Mathf.Abs(Mathf.RoundToInt(WildeBalanceConfig.Current.LifeSupport.InsomniaPricePenalty * 100f));
                builder.AddLine(WildeText.Get("wilde_tip_emp_insomnia", penaltyPct), ignoreEmpty: true, RenderHandler.ColorPalette.LightOrange);
            }

            if (emp.HealthConditions != null && emp.HealthConditions.Contains(HealthConditionType.BodyDiscomfort))
            {
                int waterPenPct = Mathf.Abs(Mathf.RoundToInt(WildeBalanceConfig.Current.LifeSupport.BodyDiscomfortPricePenalty * 100f));
                builder.AddLine(WildeText.Get("wilde_tip_emp_body_discomfort", waterPenPct), ignoreEmpty: true, RenderHandler.ColorPalette.LightOrange);
            }

            if (emp.HasSentinelSyndrome)
            {
                builder.AddLine(
                    WildeText.Get("wilde_tip_emp_sentinel", emp.SentinelSafeDaysRemaining, emp.SentinelIrreversibleDamage.ToString("0.#")),
                    ignoreEmpty: true,
                    RenderHandler.ColorPalette.LightRed
                );
            }

            // 5. 规格与护理操作提示（对齐原版 AnimalCage 的 LightBlue 提示块）
            builder.AddLine(" ");
            builder.AddLine(WildeText.Get(slotKey), ignoreEmpty: true, RenderHandler.ColorPalette.LightBlue);
            builder.AddLine(
                WildeText.Get(WildeTechTree.IsDoctor1Unlocked ? "wilde_tip_emp_care_unlocked" : "wilde_tip_emp_care_locked"),
                ignoreEmpty: true,
                RenderHandler.ColorPalette.LightBlue,
                bold: false,
                italic: true
            );
        }

        /// <summary>
        /// 读档或科技升级后，重新扫描全店员工容器并同步分栏显隐与视觉名称
        /// </summary>
        public static void RebindAllLoadedContainers()
        {
            try
            {
                var allItems = WildeLifeSupportService.FindAllStoreItemsWithTag(WildeItemIds.TagEmployeeContainer);
                if (allItems == null) return;
                foreach (var it in allItems)
                {
                    BuildAndAttachMachineryWindow(it);
                    var emp = GetEmployeeData(it);
                    if (emp != null)
                    {
                        WildeEmployeeProfileService.EnsureEmployeeProfileInitialized(emp);
                        WildeEquipmentTagService.SyncEquipmentTags(emp, it);
                    }
                    RefreshContainerLayoutAndVisuals(it);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 读档重绑员工分栏容器时警告: {ex.Message}");
            }
        }
    }
}
