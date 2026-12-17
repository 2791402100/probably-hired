using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using WildeHumanMod.Api;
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
    public static partial class WildeEmployeeContainerService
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

        internal static void ForgetContainerBinding(GameItem item) => UiBindings.Remove(item);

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

        public static string GetEmployeeId(GameItem containerItem)
        {
            if (containerItem == null) return null;
            string Read(TagSystem tags) =>
                tags != null && tags.TryGetTag(WildeItemIds.TagEmployeeIdKey, out var tag) ? tag?.GetString() : null;
            string id = Read(containerItem.modifiedState);
            if (string.IsNullOrWhiteSpace(id)) id = Read(containerItem.state);
            return string.IsNullOrWhiteSpace(id) ? null : id;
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
            GameItem item;
            try
            {
                item = CreateAndRegisterEmployeeContainer(data,
                    () => ModHelper.SpawnItem(WildeItemIds.EmployeeContainer),
                    (container, employee) =>
                    {
                        WriteEmployeeId(container, employee.EmployeeId);
                        if (GetEmployeeId(container) != employee.EmployeeId) return false;
                        AttachMachineryWindow(container, strict: true);
                        ModHelper.SetItemOwnerShip(container, true);
                        if (moveToFrontCounter) ModHelper.MoveItemToFrontCounter(container);
                        return !IsContainerElementDestroyed(container) &&
                            UiBindings.ContainsKey(container) &&
                            (!moveToFrontCounter || container.parentInventory != null);
                    },
                    UnbindAndSafeDestroyContainer);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] Dossier creation failed: {ex}");
                return null;
            }
            if (item == null) return null;

            try
            {
                EnsurePortraitKey(data);
                WildeEmployeeProfileService.EnsureEmployeeProfileInitialized(data);
                WildeDispatchEconomy.CaptureEntryDailyPrice(data);
                RefreshContainerLayoutAndVisuals(item);
                WildeLifeSupportService.RefreshAllDispenserVisuals();
            }
            catch (Exception ex) { Debug.LogWarning($"[{ModEntry.ModDisplayName}] Refresh after dossier creation failed: {ex}"); }

            return item;
        }

        internal static GameItem CreateAndRegisterEmployeeContainer(EmployeeContainerData data, Func<GameItem> spawn,
            Func<GameItem, EmployeeContainerData, bool> bind, Action<GameItem> discard)
        {
            if (data == null || string.IsNullOrEmpty(data.EmployeeId) || EmployeeUnitAvailability.IsSuspended(data))
                return null;

            var save = WildeSaveRepository.Current;
            var item = spawn();
            if (item == null) return null;

            bool registered = false;
            try
            {
                if (!bind(item, data)) return null;
                if (!ReferenceEquals(save, WildeSaveRepository.Current)) return null;

                if ((string.IsNullOrWhiteSpace(data.SourceModId) ||
                     string.Equals(data.SourceModId, ModEntry.ModId, StringComparison.OrdinalIgnoreCase)) &&
                    ModEntry.DispatchRegistry.TryGetExactUnitType(data.UnitTypeId, out var definition))
                    data.SourceModId = definition.SourceModId;

                save.Employees[data.EmployeeId] = data;
                if (!save.PriorityList.Contains(data.EmployeeId)) save.PriorityList.Add(data.EmployeeId);
                WildeSaveRepository.MarkDirty();
                registered = true;
                return item;
            }
            finally
            {
                if (!registered) discard(item);
            }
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
            WildeDispatchEconomy.CaptureEntryDailyPrice(candidate);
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

            WriteEmployeeId(item, data.EmployeeId);
            BuildAndAttachMachineryWindow(item);
            RefreshContainerLayoutAndVisuals(item);
        }

        private static void WriteEmployeeId(GameItem item, string employeeId)
        {
            // 严格参照原版 ModHelper.SetSource：skipValidate=false 以便提交 ValidateShapeState
            item.ModifyTag(WildeItemIds.TagEmployeeIdKey, t =>
            {
                t.SetEnabled(true);
                t.SetString(employeeId);
            }, false);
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
                    WildeLifeSupportService.RepairLoadedKind(it);
                    var emp = GetEmployeeData(it);
                    if (EmployeeUnitAvailability.IsSuspended(emp)) continue;
                    BuildAndAttachMachineryWindow(it);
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
