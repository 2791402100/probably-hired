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
    public static partial class WildeEmployeeContainerService
    {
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
            if (emp != null && (emp.VisualTier == EmployeeVisualTier.Grey_Dead ||
                Api.EmployeeUnitAvailability.IsSuspended(emp))) return false;
            if (WildeEquipmentConfig.CanEquipInSlot(candidate, slotKey)) return true;

            if (string.Equals(slotKey?.Trim(), WildeItemIds.EquipSlotGeneral, StringComparison.OrdinalIgnoreCase) &&
                ModEntry.DispatchRegistry != null &&
                ModEntry.DispatchRegistry.IsRegisteredGeneralEquipItem(candidate.identifier))
            {
                return true;
            }

            return false;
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
        /// 向员工容器自带的个人补给槽/小皮箱塞入物品（如三叶入职自带绿针），失败返回 false
        /// </summary>
        public static bool TryPlaceItemInSupplySlot(GameItem containerItem, GameItem item)
        {
            if (containerItem == null || item == null) return false;
            try
            {
                if (UiBindings.TryGetValue(containerItem, out var b) && b != null)
                {
                    if (b.SlotSupply1 != null && b.SlotSupply1.childItem == null)
                    {
                        GraphUtils.TryAcceptAll(b.SlotSupply1, item);
                        if (item.parentInventory != null) return true;
                    }
                    if (b.SlotSupply2 != null && b.SlotSupply2.childItem == null)
                    {
                        GraphUtils.TryAcceptAll(b.SlotSupply2, item);
                        if (item.parentInventory != null) return true;
                    }
                    if (b.BriefcaseGrid != null)
                    {
                        GraphUtils.TryAcceptAll(b.BriefcaseGrid, item);
                        if (item.parentInventory != null) return true;
                    }
                }
            }
            catch { }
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

        private static bool CanInsertIntoSupplySlot(GameItem containerItem, GameItem candidate)
        {
            if (candidate == null) return false;
            if (candidate.IsTag(WildeItemIds.TagEmployeeContainer)) return false;

            var emp = GetEmployeeData(containerItem);
            if (emp != null && (emp.VisualTier == EmployeeVisualTier.Grey_Dead ||
                !Api.EmployeeUnitAvailability.CanReceiveBiologicalCare(emp))) return false;

            if (candidate.IsTag(WildeItemIds.TagForgeryItem))
                return WildeTechTree.IsDoctor2Unlocked;

            return IsMedOrDailySupply(candidate);
        }

        private static bool CanInsertIntoToySlot(GameItem containerItem, GameItem candidate)
        {
            if (candidate == null) return false;
            if (candidate.IsTag(WildeItemIds.TagEmployeeContainer)) return false;

            var emp = GetEmployeeData(containerItem);
            if (emp != null && (emp.VisualTier == EmployeeVisualTier.Grey_Dead ||
                Api.EmployeeUnitAvailability.IsSuspended(emp))) return false;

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
            if (emp != null && (emp.VisualTier == EmployeeVisualTier.Grey_Dead ||
                Api.EmployeeUnitAvailability.IsSuspended(emp))) return false;

            if (candidate.IsTag(WildeItemIds.TagForgeryItem) && !WildeTechTree.IsDoctor2Unlocked)
                return false;

            return true;
        }
    }
}
