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

        public static bool IsUsableCareItem(GameItem item)
        {
            if (item == null) return false;
            var id = item.identifier ?? string.Empty;
            if (string.IsNullOrWhiteSpace(id)) return false;
            if (WildeEmployeeGrowthService.Forbidden(id)) return false;
            if (WildeEmployeeGrowthService.IsCultivationItem(item)) return true;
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
            if (id == WildeItemIds.EvacBeacon) return true;
            if (WildeEmployeeGrowthService.Forbidden(id)) return false;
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
            if (!Api.EmployeeUnitAvailability.CanReceiveBiologicalCare(GetEmployeeData(containerItem))) return false;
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
            string eligibilityFeedback = GetCareRejectionMessage(emp, consumable, out string id);
            if (eligibilityFeedback != null)
            {
                feedback = WildeText.JoinPipeForLog(eligibilityFeedback);
                return false;
            }

            if (WildeEmployeeGrowthService.Forbidden(id))
            {
                feedback = WildeText.Get("wilde_feedback_unusable");
                return false;
            }
            if (WildeEmployeeGrowthService.IsCultivationItem(consumable))
            {
                bool applied = WildeEmployeeGrowthService.Cultivate(emp, consumable, Api.VanillaSecurityBridge.GetCurrentDay(), out feedback);
                if (applied)
                {
                    try { if (WildeEmployeeManualUI.IsOpen()) WildeEmployeeManualUI.RebuildTabletWindow(); }
                    catch (Exception ex) { Debug.LogWarning($"[Wilde] Manual refresh failed: {ex.Message}"); }
                }
                return applied;
            }
            var bal = WildeBalanceConfig.Current;

            // 1. 强效清疲惫剂（v1.1 防永动机规则，按 identifier 精准匹配）
            if (string.Equals(id, WildeItemIds.AntiFatigueDrug, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(id, WildeItemIds.AntiFatigueLite, StringComparison.OrdinalIgnoreCase))
            {
                return ApplyAntiFatigueDrug(emp, containerItem, consumable, bal, out feedback);
            }

            // 2. 免疫宁注射器（原版 ID: large_purple_injector，延长哨兵崩溃综合征安全期 +7 天，上限 14 天；兼治 L1-3 水质身体不适）
            if (id == WildeItemIds.VanillaImmunivaxInjector ||
                id.Equals("immunivax", StringComparison.OrdinalIgnoreCase) ||
                consumable.IsTag("carmicheal"))
            {
                return ApplyImmunivax(emp, containerItem, bal, out feedback);
            }

            // 3. 绷带/外伤药：治疗受伤、药物过量内伤或 L1-3 水质身体不适
            if (id.IndexOf("bandage", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("salve", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.Equals("blood_bag", StringComparison.OrdinalIgnoreCase))
            {
                return ApplyInjuryCare(emp, containerItem, out feedback);
            }

            // 4. 奢侈护理品（香水/护肤霜等，受每日限次约束）
            if (id.IndexOf("skincare", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ApplyLuxuryCare(emp, containerItem, bal, out feedback);
            }

            // 5. 常规基础日用品（牙膏/卫生纸/洗发水等，受每日限次约束）
            if (IsUsableCareItem(consumable))
            {
                return ApplyBasicCare(emp, containerItem, bal, out feedback);
            }

            feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_unusable"));
            return false;
        }

        private static string GetCareRejectionMessage(EmployeeContainerData emp, GameItem consumable, out string id)
        {
            id = string.Empty;
            if (emp == null || consumable == null)
            {
                return WildeText.Get("wilde_feedback_invalid");
            }

            if (!Api.EmployeeUnitAvailability.CanReceiveBiologicalCare(emp))
            {
                return WildeText.Get("wilde_reason_unavailable");
            }

            if (!WildeTechTree.IsDoctor1Unlocked)
            {
                return WildeText.Get("wilde_feedback_doctor_locked");
            }

            if (emp.VisualTier == EmployeeVisualTier.Grey_Dead)
            {
                return WildeText.Get("wilde_feedback_dead");
            }

            id = consumable.identifier ?? string.Empty;

            if (IsCarriableSupply(consumable) && !IsUsableCareItem(consumable))
            {
                return WildeText.Get("wilde_feedback_carry_only");
            }

            return null;
        }

        internal static bool IsDilutedAntiFatigue(GameItem consumable)
        {
            if (consumable == null || consumable.identifier == WildeItemIds.AntiFatigueLite) return true;
            int total = ChemicalHelper.GetTotalVolume(consumable);
            int active = consumable.ReadTagInt(Liquid.GetCurrentPartFromId("caffeine"));
            int minimum = Mathf.Clamp(WildeBalanceConfig.Current.ConsumablesAndDrugs.AntiFatigueMinimumPurity, 0, 100);
            return total <= 0 || active * 100d / total < minimum;
        }

        internal static int GetAntiFatigueReduction(bool diluted, float roll, ConsumablesAndDrugsBalance rules)
        {
            if (!diluted) return Math.Max(0, rules.AntiFatigueReductionDays);
            float chance = Mathf.Clamp01(rules.AntiFatigueLiteSuccessChance);
            return (chance >= 1f || roll < chance) ? Math.Max(0, rules.AntiFatigueLiteReductionDays) : 0;
        }

        private static bool ApplyAntiFatigueDrug(EmployeeContainerData emp, GameItem containerItem, GameItem consumable, WildeBalanceConfig bal, out string feedback)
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
                    emp.HealthConditions ??= new List<HealthConditionType>();
                    if (!emp.HealthConditions.Contains(HealthConditionType.DrugOverdoseInjury))
                    {
                        emp.HealthConditions.Add(HealthConditionType.DrugOverdoseInjury);
                    }
                }

                RefreshAfterCareUse(containerItem);
                feedback = WildeText.JoinPipeForLog(WildeText.Get("wilde_feedback_overdose"));
                return true;
            }

            bool diluted = IsDilutedAntiFatigue(consumable);
            var rules = bal.ConsumablesAndDrugs;
            int reduction = Math.Min(emp.FatigueDaysRemaining,
                GetAntiFatigueReduction(diluted, diluted ? UnityEngine.Random.value : 0f, rules));
            emp.FatigueDaysRemaining -= reduction;
            emp.AntiFatigueDosesThisCycle++;
            if (emp.FatigueDaysRemaining == 0)
            {
                emp.AntiFatigueDosesThisCycle = 0;
            }

            RefreshAfterCareUse(containerItem);
            feedback = reduction == 0 ? WildeText.Get("wilde_feedback_lite_no_effect") : WildeText.JoinPipeForLog(WildeText.Get(
                "wilde_feedback_med_taken",
                reduction,
                emp.FatigueDaysRemaining,
                emp.AntiFatigueDosesThisCycle,
                bal.ConsumablesAndDrugs.AntiFatigueMaxDosesPerCycle
            ));
            return true;
        }

        private static bool ApplyImmunivax(EmployeeContainerData emp, GameItem containerItem, WildeBalanceConfig bal, out string feedback)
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
                RefreshAfterCareUse(containerItem);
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
                    RefreshAfterCareUse(containerItem);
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
            RefreshAfterCareUse(containerItem);
            feedback = WildeText.JoinPipeForLog(WildeText.Get(
                "wilde_feedback_sentinel_shot",
                beforeDays,
                emp.SentinelSafeDaysRemaining,
                emp.SentinelIrreversibleDamage.ToString("0.#")
            ));
            return true;
        }

        private static bool ApplyInjuryCare(EmployeeContainerData emp, GameItem containerItem, out string feedback)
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
            RefreshAfterCareUse(containerItem);
            feedback = WildeText.JoinPipeForLog(hadInjury
                ? WildeText.Get("wilde_feedback_healed")
                : WildeText.Get("wilde_feedback_water_discomfort_healed", emp.DisplayName));
            return true;
        }

        private static bool ApplyLuxuryCare(EmployeeContainerData emp, GameItem containerItem, WildeBalanceConfig bal, out string feedback)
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
            RefreshAfterCareUse(containerItem);
            feedback = WildeText.JoinPipeForLog(WildeText.Get(
                "wilde_feedback_care_lux",
                gain,
                emp.Satisfaction,
                emp.CareItemsUsedToday,
                maxPerDay
            ));
            return true;
        }

        private static bool ApplyBasicCare(EmployeeContainerData emp, GameItem containerItem, WildeBalanceConfig bal, out string feedback)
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
            RefreshAfterCareUse(containerItem);
            feedback = WildeText.JoinPipeForLog(WildeText.Get(
                "wilde_feedback_care_basic",
                gain,
                emp.Satisfaction,
                emp.CareItemsUsedToday,
                maxPerDay
            ));
            return true;
        }

        private static void RefreshAfterCareUse(GameItem containerItem)
        {
            RefreshContainerLayoutAndVisuals(containerItem);
            WildeSaveRepository.MarkDirty();
        }

        public static void RemoveConsumableAfterUse(GameItem consumable) => TryRemoveConsumableAfterUse(consumable);

        internal static bool TryRemoveConsumableAfterUse(GameItem consumable)
        {
            if (consumable == null) return false;
            try
            {
                if (consumable.unitCount > 1)
                {
                    consumable.SetAmount(consumable.unitCount - 1);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 递减堆叠消耗品数量时警告: {ex.Message}");
                return false;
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
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 销毁已消耗物品时警告: {ex.Message}");
                return false;
            }
        }
    }
}
