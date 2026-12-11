using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using WildeHumanMod.Api;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;
using WildeHumanMod.Items;
using WildeHumanMod.Operations;
using WildeHumanMod.Tech;
using WildeHumanMod.Text;
using WildeHumanMod.UI;

namespace WildeHumanMod.LifeSupport
{
    public static partial class WildeLifeSupportService
    {
        /// <summary>
        /// 识别原版液体水容器（水桶/水瓶，只抽水不毁桶）及单次饮用水口粮
        /// </summary>
        public static bool IsWaterContainerOrDrink(GameItem item)
        {
            if (item == null || HopperHelper.IsHopper(item)) return false;
            if (item.IsTag(WildeItemIds.TagEmployeeContainer)) return false;
            if (IsLiquidContainerItem(item)) return true;
            return item.IsTag("WATER") || item.IsTag("WATER_RATION") || item.IsTag("BREVAGE");
        }

        public static bool IsLiquidContainerItem(GameItem item)
        {
            if (item == null) return false;
            return item.IsTag(WaterHelper.LIQUID_CONTAINER_TAG) ||
                   item.IsTag(LiquidContainerHelper.LIQUID_CONTAINER_TAG);
        }

        public static int GetExtractableWaterMl(GameItem item)
        {
            if (item == null) return 0;

            // 1. 原版 WaterHelper 水桶/水瓶（支持精确 mL 读数）
            if (item.IsTag(WaterHelper.LIQUID_CONTAINER_TAG))
            {
                try
                {
                    if (WaterHelper.IsEmpty(item)) return 0;
                    return Math.Max(0, WaterHelper.GetCurrentCapacityML(item));
                }
                catch { }
            }

            // 2. 旧式 LiquidContainerHelper 液体容器
            if (item.IsTag(LiquidContainerHelper.LIQUID_CONTAINER_TAG))
            {
                try
                {
                    var cur = item.GetTagReadonly(LiquidContainerHelper.LIQUID_CONTAINER_CURRENT);
                    if (cur != null) return Math.Max(0, cur.GetInt());
                }
                catch { }
            }

            // 3. 一次性水袋/饮水口粮（非可重复灌装水桶，精准对齐原版 FoodItemDirectory 水量）
            if (item.IsTag("WATER_RATION") || item.IsTag("WATER") || item.IsTag("BREVAGE"))
            {
                return GetDisposableWaterRationMl(item);
            }

            return 0;
        }

        private static int GetDisposableWaterRationMl(GameItem item)
        {
            if (item == null) return 0;
            if (string.Equals(item.identifier, WildeItemIds.VanillaWaterRation, StringComparison.OrdinalIgnoreCase))
            {
                return 750;
            }
            if (string.Equals(item.identifier, WildeItemIds.VanillaWaterRationSmall, StringComparison.OrdinalIgnoreCase))
            {
                return 375;
            }
            return 500;
        }

        /// <summary>
        /// 从液体容器提取指定毫升数（只抽水不毁桶！）；仅对非容器型一次性水袋才销毁物品
        /// </summary>
        public static int ExtractWaterMl(GameItem item, int maxNeededMl = int.MaxValue)
        {
            return ExtractWaterMl(item, maxNeededMl, out _);
        }

        public static int ExtractWaterMl(GameItem item, int maxNeededMl, out int waterPurity)
        {
            waterPurity = -1;
            if (item == null || maxNeededMl <= 0) return 0;

            // 情况 A：原版 WaterHelper 水桶/水瓶 -> 先快照纯度再抽水（防空桶后读不到），空桶完好留在储料仓
            if (item.IsTag(WaterHelper.LIQUID_CONTAINER_TAG))
            {
                try
                {
                    if (WaterHelper.IsEmpty(item)) return 0;
                    int avail = Math.Max(0, WaterHelper.GetCurrentCapacityML(item));
                    if (avail <= 0) return 0;

                    waterPurity = item.IsTag("WINE_CONTAINER_TAG")
                        ? WaterFeatureHelper.BASE_WATER_PURITY
                        : WaterHelper.GetWaterPurity(item);

                    int take = Math.Min(avail, maxNeededMl);
                    if (take >= avail)
                    {
                        WaterHelper.EmptyContainer(item);
                    }
                    else
                    {
                        WaterHelper.RemoveMl(item, take);
                    }
                    return take;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] WaterHelper 抽水异常: {ex.Message}");
                    return 0;
                }
            }

            // 情况 B：旧式 LiquidContainerHelper 水壶 -> 同样只扣水量，绝不毁容器（无纯度轴，按 -1 视同合格）
            if (item.IsTag(LiquidContainerHelper.LIQUID_CONTAINER_TAG))
            {
                try
                {
                    var curTag = item.GetTagReadonly(LiquidContainerHelper.LIQUID_CONTAINER_CURRENT);
                    int avail = curTag != null ? Math.Max(0, curTag.GetInt()) : 0;
                    if (avail <= 0) return 0;

                    int take = Math.Min(avail, maxNeededMl);
                    LiquidContainerHelper.RemoveVolume(item, take);
                    return take;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] LiquidContainerHelper 抽水异常: {ex.Message}");
                    return 0;
                }
            }

            // 情况 C：一次性水袋/饮料（无纯度特征，按 -1 视同合格）
            if (item.IsTag("WATER_RATION") || item.IsTag("WATER") || item.IsTag("BREVAGE"))
            {
                int rationMl = GetDisposableWaterRationMl(item);
                WildeEmployeeContainerService.RemoveConsumableAfterUse(item);
                return rationMl;
            }

            return 0;
        }

        internal static string FormatDispenserWaterPurity(string waterName, int purity) =>
            WildeText.Get("wilde_tip_dispenser_water_purity", waterName, $"{purity / 100f:0.#}%");

        /// <summary>
        /// 获取维生饮水缓冲池队头批次（即下一口被消耗的水）纯度；池空返回 false，无纯度记录旧批次返回 true 且 purity = -1。
        /// </summary>
        public static bool TryGetBufferHeadPurity(out int purity)
        {
            purity = -1;
            var save = WildeSaveRepository.Current;
            if (save == null || save.LifeSupportWaterMl <= 0) return false;

            int tracked = 0;
            if (save.LifeSupportWaterBatches != null)
            {
                for (int i = 0; i < save.LifeSupportWaterBatches.Count; i++)
                {
                    var b = save.LifeSupportWaterBatches[i];
                    if (b != null && b.VolumeMl > 0) tracked += b.VolumeMl;
                }
            }
            if (save.LifeSupportWaterMl > tracked)
            {
                purity = -1;
                return true;
            }
            if (save.LifeSupportWaterBatches != null)
            {
                for (int i = 0; i < save.LifeSupportWaterBatches.Count; i++)
                {
                    var b = save.LifeSupportWaterBatches[i];
                    if (b != null && b.VolumeMl > 0)
                    {
                        purity = b.Purity;
                        return true;
                    }
                }
            }
            return true;
        }

        public static bool TryGetWaterDiscomfortInfo(EmployeeContainerData emp, out int daysRemaining, out int lastBadPurity)
        {
            daysRemaining = 0;
            lastBadPurity = -1;
            if (emp?.ExtensionData == null) return false;

            bool hasAny = false;
            if (emp.ExtensionData.TryGetValue(WildeEmployeeKeys.WaterDiscomfortDays, out var dRaw) && int.TryParse(dRaw, out int d))
            {
                daysRemaining = Math.Max(0, d);
                hasAny = true;
            }
            if (emp.ExtensionData.TryGetValue(ExtKeyWaterLastBadPurity, out var pRaw) && int.TryParse(pRaw, out int p))
            {
                lastBadPurity = p;
                hasAny = true;
            }
            return hasAny;
        }

        private static void EnqueueWaterBatch(WildeSaveState save, int ml, int purity)
        {
            if (save == null || ml <= 0) return;
            save.EnsureCollectionsNonNull();

            // 若旧档池中有未记账的历史存水，先补齐为无纯度前置批次，保障总量一致
            int tracked = 0;
            for (int i = 0; i < save.LifeSupportWaterBatches.Count; i++)
            {
                var b = save.LifeSupportWaterBatches[i];
                if (b != null && b.VolumeMl > 0) tracked += b.VolumeMl;
            }
            int untrackedBefore = save.LifeSupportWaterMl - tracked;
            if (untrackedBefore > 0)
            {
                save.LifeSupportWaterBatches.Insert(0, new WaterBufferBatch { VolumeMl = untrackedBefore, Purity = -1 });
            }

            save.LifeSupportWaterMl = Math.Max(0, save.LifeSupportWaterMl + ml);
            if (save.LifeSupportWaterBatches.Count > 0)
            {
                var tail = save.LifeSupportWaterBatches[save.LifeSupportWaterBatches.Count - 1];
                if (tail != null && tail.Purity == purity)
                {
                    tail.VolumeMl += ml;
                    return;
                }
            }
            save.LifeSupportWaterBatches.Add(new WaterBufferBatch { VolumeMl = ml, Purity = purity });
        }

        private static int ConsumeWaterFromBuffer(WildeSaveState save, int neededMl, out int worstPurity)
        {
            worstPurity = -1;
            if (save == null || neededMl <= 0 || save.LifeSupportWaterMl <= 0) return 0;
            save.EnsureCollectionsNonNull();

            int tracked = 0;
            for (int i = 0; i < save.LifeSupportWaterBatches.Count; i++)
            {
                var b = save.LifeSupportWaterBatches[i];
                if (b != null && b.VolumeMl > 0) tracked += b.VolumeMl;
            }
            int legacyDelta = save.LifeSupportWaterMl - tracked;
            if (legacyDelta > 0)
            {
                save.LifeSupportWaterBatches.Insert(0, new WaterBufferBatch { VolumeMl = legacyDelta, Purity = -1 });
            }

            int consume = Math.Min(neededMl, save.LifeSupportWaterMl);
            int remaining = consume;
            while (remaining > 0 && save.LifeSupportWaterBatches.Count > 0)
            {
                var head = save.LifeSupportWaterBatches[0];
                if (head == null || head.VolumeMl <= 0)
                {
                    save.LifeSupportWaterBatches.RemoveAt(0);
                    continue;
                }

                if (head.Purity >= 0 && (worstPurity < 0 || head.Purity < worstPurity))
                {
                    worstPurity = head.Purity;
                }

                int take = Math.Min(remaining, head.VolumeMl);
                head.VolumeMl -= take;
                remaining -= take;
                if (head.VolumeMl <= 0)
                {
                    save.LifeSupportWaterBatches.RemoveAt(0);
                }
            }

            save.LifeSupportWaterMl = Math.Max(0, save.LifeSupportWaterMl - consume);
            if (save.LifeSupportWaterMl == 0)
            {
                save.LifeSupportWaterBatches.Clear();
            }
            return consume;
        }

        private static void ApplyWaterQualityEffect(EmployeeContainerData emp, int waterPurity, bool fromNightlyPipeline)
        {
            if (emp == null || waterPurity < 0) return;
            // 原版 BASE_WATER_PURITY = 9800（基础水 98%）；低于 9800 属于幽灵水(9600)/锈水(9000)/阴沟水(3500)
            if (waterPurity >= WaterFeatureHelper.BASE_WATER_PURITY) return;

            var ls = WildeBalanceConfig.Current.LifeSupport;
            bool isSewage = waterPurity < WaterFeatureHelper.RUST_WATER_PURITY;
            int penalty = isSewage ? Math.Max(0, ls.SewageSatisfactionPenalty) : Math.Max(0, ls.BadWaterSatisfactionPenalty);
            int days = isSewage ? Math.Max(1, ls.SewageDiscomfortDays) : Math.Max(1, ls.BadWaterDiscomfortDays);

            emp.ExtensionData ??= new Dictionary<string, string>();
            int curDay = VanillaSecurityBridge.GetCurrentDay();
            if (fromNightlyPipeline)
            {
                if (curDay >= 0 &&
                    emp.ExtensionData.TryGetValue(WildeEmployeeKeys.WaterLastPenaltyDay, out var lastDay) &&
                    string.Equals(lastDay, curDay.ToString(), StringComparison.Ordinal))
                {
                    return;
                }
                if (curDay < 0 && emp.ExtensionData.ContainsKey(WildeEmployeeKeys.WaterDiscomfortDays))
                {
                    return;
                }
            }

            emp.Satisfaction = Mathf.Clamp(emp.Satisfaction - penalty, 0, 100);
            emp.HealthConditions ??= new List<HealthConditionType>();
            if (!emp.HealthConditions.Contains(HealthConditionType.BodyDiscomfort))
            {
                emp.HealthConditions.Add(HealthConditionType.BodyDiscomfort);
            }

            int prevDays = 0;
            if (emp.ExtensionData.TryGetValue(WildeEmployeeKeys.WaterDiscomfortDays, out var prevRaw))
            {
                int.TryParse(prevRaw, out prevDays);
            }
            emp.ExtensionData[WildeEmployeeKeys.WaterDiscomfortDays] = Math.Max(prevDays, days).ToString();
            emp.ExtensionData[ExtKeyWaterLastBadPurity] = waterPurity.ToString();
            if (curDay >= 0)
            {
                emp.ExtensionData[WildeEmployeeKeys.WaterLastPenaltyDay] = curDay.ToString();
            }

            string waterName = WaterFeatureHelper.GetWaterDisplayName(waterPurity);
            if (string.IsNullOrEmpty(waterName))
            {
                waterName = WaterFeatureHelper.GUTTERFLOW_WATER_DISPLAY;
            }
            WildeDailyBriefing.AddLine(WildeText.Get("wilde_brief_bad_water", emp.DisplayName, waterName, penalty));
        }

        public static bool ClearWaterDiscomfort(EmployeeContainerData emp)
        {
            if (emp == null) return false;
            bool had = emp.HealthConditions != null && emp.HealthConditions.Remove(HealthConditionType.BodyDiscomfort);
            if (emp.ExtensionData != null)
            {
                if (emp.ExtensionData.Remove(WildeEmployeeKeys.WaterDiscomfortDays)) had = true;
                if (emp.ExtensionData.Remove(ExtKeyWaterLastBadPurity)) had = true;
            }
            return had;
        }

        public static float EstimateFoodKcal(GameItem item)
        {
            if (!IsConvertibleFood(item)) return 0f;
            var balance = WildeBalanceConfig.Current.LifeSupport;
            if (item.IsTag(WildeItemIds.TagNutrientPack) || item.identifier == WildeItemIds.HighEnergyPack)
                return Math.Max(1, balance.HighEnergyPackKcal);

            int calories = item.ReadTagInt(FoodItemHelper.CALORIE_VALUE_TAG);
            return calories > 0 ? calories : Math.Max(1, balance.FoodFallbackKcal);
        }

        private static void DrainWaterToContainer(GameItem dispenserItem, GameGridInventory hopper)
        {
            var save = WildeSaveRepository.Current;
            if (save == null || save.LifeSupportWaterMl <= 0)
            {
                string emptyMsg = WildeText.Get("wilde_ui_dispenser_drain_empty");
                RefreshDispenserVisual(dispenserItem, emptyMsg);
                WildeToast.Show(emptyMsg, RenderHandler.ColorPalette.LightOrange);
                return;
            }

            GameItem targetContainer = null;
            int freeMl = 0;
            if (hopper?.childItems != null)
            {
                for (int i = 0; i < hopper.childItems.Count; i++)
                {
                    var candidate = hopper.childItems[i];
                    if (candidate == null ||
                        !candidate.IsTag(WaterHelper.LIQUID_CONTAINER_TAG) ||
                        candidate.IsTag("WINE_CONTAINER_TAG"))
                    {
                        continue;
                    }
                    int capMl = WaterHelper.GetTotalCapacityML(candidate);
                    int curMl = WaterHelper.GetCurrentCapacityML(candidate);
                    int roomMl = Math.Max(0, capMl - curMl);
                    if (roomMl > 0)
                    {
                        targetContainer = candidate;
                        freeMl = roomMl;
                        break;
                    }
                }
            }

            if (targetContainer == null || freeMl <= 0)
            {
                string noContainerMsg = WildeText.Get("wilde_ui_dispenser_drain_no_container");
                RefreshDispenserVisual(dispenserItem, noContainerMsg);
                WildeToast.Show(noContainerMsg, RenderHandler.ColorPalette.LightOrange);
                return;
            }

            int wantMl = Math.Min(freeMl, save.LifeSupportWaterMl);
            int actualMl = ConsumeWaterFromBuffer(save, wantMl, out int worstPurity);
            if (actualMl <= 0) return;

            bool isLegacyUnknown = worstPurity < 0;
            int effectivePurity = isLegacyUnknown ? WaterFeatureHelper.BASE_WATER_PURITY : worstPurity;
            int grade = effectivePurity >= 9990 ? 0
                : (effectivePurity >= 9900 ? 1
                : (effectivePurity >= 9800 ? 2
                : (effectivePurity >= 9600 ? 3
                : (effectivePurity >= 9000 ? 4 : 5))));

            WaterHelper.AddWater(
                targetContainer,
                grade,
                addAmount: actualMl * 1000,
                useRange: true,
                lowPara: effectivePurity,
                highPara: effectivePurity
            );

            WildeSaveRepository.MarkDirty();
            RefreshAllDispenserVisuals();

            string waterName = WaterFeatureHelper.GetWaterDisplayName(effectivePurity);
            if (string.IsNullOrEmpty(waterName))
            {
                waterName = WildeText.Get("wilde_water_generic_name");
            }
            string containerName = !string.IsNullOrWhiteSpace(targetContainer.name)
                ? targetContainer.name
                : targetContainer.identifier;
            string okMsg = isLegacyUnknown
                ? WildeText.Get("wilde_brief_dispenser_drain_legacy", actualMl, containerName)
                : WildeText.Get("wilde_brief_dispenser_drain_ok", actualMl, waterName, containerName);

            RefreshDispenserVisual(dispenserItem, okMsg);
            WildeToast.Show(okMsg, RenderHandler.ColorPalette.LightCyan);
        }

        private static void ConfirmDiscardWaterBuffer(GameItem dispenserItem)
        {
            var save = WildeSaveRepository.Current;
            if (save == null || save.LifeSupportWaterMl <= 0)
            {
                string emptyMsg = WildeText.Get("wilde_ui_dispenser_drain_empty");
                RefreshDispenserVisual(dispenserItem, emptyMsg);
                WildeToast.Show(emptyMsg, RenderHandler.ColorPalette.LightOrange);
                return;
            }

            int curMl = save.LifeSupportWaterMl;
            if (GenericConfirmationUIManager.Instance != null)
            {
                GenericConfirmationUIManager.Instance.OpenPanel(
                    WildeText.Get("wilde_ui_dispenser_discard_confirm", curMl.ToString("N0")),
                    WildeText.Get("wilde_ui_confirm_yes"),
                    WildeText.Get("wilde_ui_confirm_no"),
                    () =>
                    {
                        GenericConfirmationUIManager.Instance.ClosePanel();
                        ExecuteDiscardWaterBuffer(dispenserItem);
                    },
                    () =>
                    {
                        GenericConfirmationUIManager.Instance.ClosePanel();
                    }
                );
            }
            else
            {
                ExecuteDiscardWaterBuffer(dispenserItem);
            }
        }

        private static void ExecuteDiscardWaterBuffer(GameItem dispenserItem)
        {
            var save = WildeSaveRepository.Current;
            if (save == null || save.LifeSupportWaterMl <= 0) return;

            int discardedMl = save.LifeSupportWaterMl;
            save.LifeSupportWaterMl = 0;
            save.LifeSupportWaterBatches?.Clear();

            WildeSaveRepository.MarkDirty();
            RefreshAllDispenserVisuals();

            string msg = WildeText.Get("wilde_brief_dispenser_discard_done", discardedMl.ToString("N0"));
            RefreshDispenserVisual(dispenserItem, msg);
            WildeToast.Show(msg, RenderHandler.ColorPalette.LightOrange);
        }
    }
}
