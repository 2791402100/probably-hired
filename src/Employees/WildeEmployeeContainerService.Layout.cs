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
    public static partial class WildeEmployeeContainerService
    {
        /// <summary>
        /// 构建 192×256 像素档案夹窗口（WildeDossierPanel）并绑定各专属槽位规则与原生「使用」按钮
        /// </summary>
        public static void BuildAndAttachMachineryWindow(GameItem containerItem) =>
            AttachMachineryWindow(containerItem, strict: false);

        private static bool CompletePanel(WildeDossierPanel panel) =>
            panel != null && panel.SlotSupply1 != null && panel.SlotSupply2 != null &&
            panel.SlotToy != null && panel.BriefcaseGrid != null && panel.SlotEquipHead != null &&
            panel.SlotEquipTorso != null && panel.SlotEquipArms != null && panel.SlotEquipLegs != null &&
            panel.SlotEquipGeneral != null;

        private static bool MatchesPanel(ContainerUiBinding b, WildeDossierPanel panel) =>
            b != null && CompletePanel(panel) && b.Dossier == panel &&
            b.SlotSupply1 == panel.SlotSupply1 && b.SlotSupply2 == panel.SlotSupply2 &&
            b.SlotToy == panel.SlotToy && b.BriefcaseGrid == panel.BriefcaseGrid &&
            b.SlotEquipHead == panel.SlotEquipHead && b.SlotEquipTorso == panel.SlotEquipTorso &&
            b.SlotEquipArms == panel.SlotEquipArms && b.SlotEquipLegs == panel.SlotEquipLegs &&
            b.SlotEquipGeneral == panel.SlotEquipGeneral;

        private static bool CanReplaceDossierWindow(GameItem item)
        {
            var window = item.contentWindow;
            if (window == null) return true;
            if (window.childElement != null && window.childElement is not GraphNodeStorage &&
                window.childElement is not MachineryContainer) return false;
            // Traverse each storage once. A malformed graph must never be interpreted as empty.
            var seen = new HashSet<GraphNodeStorage> { item };
            var pending = new Stack<GraphNodeStorage>();
            pending.Push(window);
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (node == null || !seen.Add(node)) continue;
                if (node is GameItem) return false;
                var children = node.children;
                if (children == null) return false;
                foreach (var child in children) pending.Push(child);
            }
            return true;
        }

        private static void AttachMachineryWindow(GameItem containerItem, bool strict)
        {
            if (containerItem == null) return;

            containerItem.EnableTag(ContainerHelper.STORABLE_PACKAGE_TAG, true);

            var existingDossier = containerItem.contentWindow?.childElement as WildeDossierPanel;
            if (UiBindings.TryGetValue(containerItem, out var existingBinding) &&
                MatchesPanel(existingBinding, existingDossier))
            {
                if (!strict) RefreshContainerLayoutAndVisuals(containerItem);
                return;
            }

            UiBindings.Remove(containerItem);
            try
            {
                // 1. 若读档已通过工厂创建了 WildeDossierPanel 并由 SaveManager 回填了老存档槽位物品，直接复用
                if (CompletePanel(existingDossier))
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
                    if (!strict) RefreshContainerLayoutAndVisuals(containerItem);
                    return;
                }

                if (!CanReplaceDossierWindow(containerItem))
                    throw new InvalidOperationException($"Preserved non-empty or unreadable legacy dossier window for {GetEmployeeId(containerItem)}.");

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

                if (!MatchesPanel(binding, containerItem.contentWindow?.childElement as WildeDossierPanel))
                    throw new InvalidOperationException("Incomplete dossier layout");
                UiBindings[containerItem] = binding;
                WireSlotValidatorsAndItemHooks(containerItem, binding);
                if (!strict) RefreshContainerLayoutAndVisuals(containerItem);
            }
            catch (Exception ex)
            {
                UiBindings.Remove(containerItem);
                if (strict) throw;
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
            if (EmployeeUnitAvailability.IsSuspended(emp)) return;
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
    }
}
