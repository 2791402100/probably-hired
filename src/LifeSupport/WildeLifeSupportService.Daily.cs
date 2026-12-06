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
        /// 手动点击【全部喂满】：通电状态下为当前在库（未派遣）所有存活生物员工补满饱食与水分。
        /// - 数值平衡：每补满 100 饱食耗 manual_feed_kcal_per_100_hunger（默认 4000 kcal = 40 kcal/点），
        ///   每补满 100 水分耗 manual_feed_water_ml_per_100_hydration（默认 3000 mL = 30 mL/点）；
        /// - 耗电规则：每消耗 1 人·天标准用量扣除 1 kJ 电力，不满 1 kJ 按 1 kJ 计。
        /// </summary>
        private static void FeedAllInStoreEmployeesNow(GameItem dispenserItem)
        {
            if (dispenserItem == null) return;
            if (!DispenserBindings.TryGetValue(dispenserItem, out var binding) || binding == null) return;

            SyncPriorityListIntegrity();
            var save = WildeSaveRepository.Current;
            var ls = WildeBalanceConfig.Current.LifeSupport;
            var inStoreContainers = ScanInStoreLivingEmployeeContainers();

            var needyEmployees = new List<EmployeeContainerData>();
            foreach (var empId in save.PriorityList)
            {
                if (!save.Employees.TryGetValue(empId, out var emp) || emp == null) continue;
                if (emp.IsDeployed || emp.VisualTier == EmployeeVisualTier.Grey_Dead) continue;

                WildeHumanMod.Api.UnitTypeDefinition typeDef = null;
                ModEntry.DispatchRegistry?.TryGetUnitType(emp.UnitTypeId, out typeDef);
                bool biological = typeDef == null || typeDef.MaintenanceChannel == WildeHumanMod.Api.MaintenanceChannelType.BiologicalLifeSupport;
                if (!biological) continue;

                if (emp.HungerValue < 100 || emp.HydrationValue < 100)
                {
                    needyEmployees.Add(emp);
                }
            }

            if (needyEmployees.Count == 0)
            {
                RefreshDispenserVisual(dispenserItem, "在库全员已满饱食/水分(0耗电)");
                return;
            }

            if (!HasValidPowerSource(binding.SlotPower, 1))
            {
                RefreshDispenserVisual(dispenserItem, "未通电或电量不足(至少需 1kJ)");
                return;
            }

            float kcalPerPoint = Math.Max(1f, ls.ManualFeedKcalPer100Hunger) / 100f;
            float mlPerPoint = Math.Max(1f, ls.ManualFeedWaterMlPer100Hydration) / 100f;
            float kjPerPersonDay = Mathf.Max(0.1f, ls.ManualFeedPowerKjPerPersonDay);

            float poolKcal = save.LifeSupportEnergyKcal;
            int poolWater = save.LifeSupportWaterMl;
            float totalKcalUsed = 0f;
            int totalWaterUsed = 0;
            float totalPersonDays = 0f;
            int fedCount = 0;
            bool stoppedByPower = false;

            foreach (var emp in needyEmployees)
            {
                int hungerGap = Math.Max(0, 100 - emp.HungerValue);
                int waterGap = Math.Max(0, 100 - emp.HydrationValue);

                float needKcal = hungerGap * kcalPerPoint;
                int needWater = Mathf.CeilToInt(waterGap * mlPerPoint);

                float giveKcal = hungerGap > 0 ? Mathf.Min(needKcal, poolKcal) : 0f;
                int giveWater = waterGap > 0 ? Math.Min(needWater, poolWater) : 0;

                if (giveKcal <= 0.01f && giveWater <= 0) continue;

                float foodDays = ls.DailyNeedKcal > 0 ? (giveKcal / ls.DailyNeedKcal) : 0f;
                float waterDays = ls.DailyNeedWaterMl > 0 ? ((float)giveWater / ls.DailyNeedWaterMl) : 0f;
                float empPersonDays = Math.Max(foodDays, waterDays);

                int projectedPower = Math.Max(1, Mathf.CeilToInt((totalPersonDays + empPersonDays) * kjPerPersonDay));
                if (!HasValidPowerSource(binding.SlotPower, projectedPower))
                {
                    stoppedByPower = true;
                    break;
                }

                poolKcal -= giveKcal;
                poolWater -= giveWater;
                totalKcalUsed += giveKcal;
                totalWaterUsed += giveWater;
                totalPersonDays += empPersonDays;

                if (hungerGap > 0 && giveKcal > 0.01f)
                {
                    if (giveKcal >= needKcal - 0.01f)
                    {
                        emp.HungerValue = 100;
                        emp.ConsecutiveNoFoodDays = 0;
                    }
                    else
                    {
                        int addH = Mathf.Clamp(Mathf.RoundToInt(giveKcal / kcalPerPoint), 1, hungerGap);
                        emp.HungerValue = Mathf.Clamp(emp.HungerValue + addH, 0, 100);
                    }
                }

                if (waterGap > 0 && giveWater > 0)
                {
                    int drained = ConsumeWaterFromBuffer(save, giveWater, out int batchPurity);
                    poolWater = save.LifeSupportWaterMl;
                    if (drained > 0)
                    {
                        ApplyWaterQualityEffect(emp, batchPurity, fromNightlyPipeline: false);
                    }
                    if (giveWater >= needWater)
                    {
                        emp.HydrationValue = 100;
                        emp.ConsecutiveNoWaterDays = 0;
                    }
                    else
                    {
                        int addW = Mathf.Clamp(Mathf.RoundToInt(giveWater / mlPerPoint), 1, waterGap);
                        emp.HydrationValue = Mathf.Clamp(emp.HydrationValue + addW, 0, 100);
                    }
                }

                WildeEmployeeContainerService.RefreshVisualTier(emp);
                if (inStoreContainers.TryGetValue(emp.EmployeeId, out var container) && container != null)
                {
                    WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(container);
                }

                fedCount++;
            }

            if (fedCount == 0)
            {
                RefreshDispenserVisual(dispenserItem, stoppedByPower ? "电量不足，无法启动投喂" : "维生池粮/水不足，请先装料");
                return;
            }

            int powerCost = Math.Max(1, Mathf.CeilToInt(totalPersonDays * kjPerPersonDay));
            TryConsumePower(binding.SlotPower, powerCost);

            save.LifeSupportEnergyKcal = Mathf.Max(0f, poolKcal);
            save.LifeSupportWaterMl = Math.Max(0, save.LifeSupportWaterMl);
            WildeSaveRepository.MarkDirty();

            try { AudioManager.Instance?.Play3("click_vintage"); } catch { }

            string tail = stoppedByPower ? "(电量耗尽中止)" : "";
            string summary = $"喂满 {fedCount}/{needyEmployees.Count}人{tail}: -{totalKcalUsed:N0}kcal/-{totalWaterUsed:N0}mL/-{powerCost}kJ";
            RefreshDispenserVisual(dispenserItem, summary);
            RefreshAllDispenserVisuals();
            WildeToast.Show($"[手动投喂] {summary}", RenderHandler.ColorPalette.LightCyan);
        }

        /// <summary>
        /// 夜间自动投喂运行：从全店通电发放机扣除 1 次每日运行电力（DailyPowerCost=7），并在需要时自动从储料仓补给池子
        /// </summary>
        private static bool TryRunNightlyDispenserPowerAndRefill(float requiredKcal, int requiredWaterMl, out int powerSpent)
        {
            powerSpent = 0;
            var save = WildeSaveRepository.Current;
            var dispensers = FindAllStoreItemsWithTag(WildeItemIds.TagNutrientDispenser);

            // T2-5：无营养膏发放机时无法执行自动投喂（与“通电才可投放”设定保持一致）
            if (dispensers.Count == 0)
            {
                return false;
            }

            bool anyPoweredDispenser = false;
            foreach (var d in dispensers)
            {
                BuildAndAttachDispenserWindow(d);
                if (!DispenserBindings.TryGetValue(d, out var b)) continue;
                if (!HasValidPowerSource(b.SlotPower, DailyPowerCost)) continue;

                // 每晚仅在主运行发放机扣除 1 次每日耗电（7 kJ）
                if (!anyPoweredDispenser)
                {
                    if (TryConsumePower(b.SlotPower, DailyPowerCost))
                    {
                        anyPoweredDispenser = true;
                        powerSpent = DailyPowerCost;
                    }
                    else
                    {
                        continue;
                    }
                }

                // 若开启自动投喂且池子不足，从储料仓按缺口（且不超储存上限）抽水与吞入食物
                if (!IsAutoFeedEnabled(d) || b.HopperGrid?.childItems == null) continue;
                int maxKcal = GetCurrentMaxEnergyKcal(d);
                int maxWater = GetCurrentMaxWaterMl(d);
                float targetKcal = Mathf.Min(requiredKcal, maxKcal);
                int targetWater = Math.Min(requiredWaterMl, maxWater);
                if (save.LifeSupportEnergyKcal >= targetKcal && save.LifeSupportWaterMl >= targetWater) continue;

                var snapshot = new List<GameItem>(b.HopperGrid.childItems);
                foreach (var it in snapshot)
                {
                    if (it == null) continue;

                    if (save.LifeSupportWaterMl < targetWater && IsWaterContainerOrDrink(it))
                    {
                        int needMl = targetWater - save.LifeSupportWaterMl;
                        int got = ExtractWaterMl(it, needMl, out int waterPurity);
                        if (got > 0)
                        {
                            EnqueueWaterBatch(save, got, waterPurity);
                            if (save.LifeSupportWaterMl > maxWater) save.LifeSupportWaterMl = maxWater;
                        }
                        continue;
                    }

                    while (save.LifeSupportEnergyKcal < targetKcal && IsConvertibleFood(it))
                    {
                        save.LifeSupportEnergyKcal = Mathf.Min(maxKcal, save.LifeSupportEnergyKcal + EstimateFoodKcal(it));
                        bool willDestroy = it.unitCount <= 1;
                        WildeEmployeeContainerService.RemoveConsumableAfterUse(it);
                        if (willDestroy) break;
                    }
                }
            }

            return anyPoweredDispenser;
        }

        /// <summary>
        /// 全店穿透扫描：找到所有在库存活员工容器（含前台、后台、储藏区、多页箱）
        /// </summary>
        public static Dictionary<string, GameItem> ScanInStoreLivingEmployeeContainers()
        {
            var map = new Dictionary<string, GameItem>(StringComparer.OrdinalIgnoreCase);
            var containers = FindAllStoreItemsWithTag(WildeItemIds.TagEmployeeContainer);
            foreach (var c in containers)
            {
                var emp = WildeEmployeeContainerService.GetEmployeeData(c);
                if (emp == null || emp.IsDeployed || emp.VisualTier == EmployeeVisualTier.Grey_Dead)
                    continue;
                map[emp.EmployeeId] = c;
            }
            return map;
        }

        public static int GetInStoreLivingEmployeeCount()
        {
            SyncPriorityListIntegrity();
            int count = 0;
            foreach (var kv in WildeSaveRepository.Current.Employees)
            {
                var e = kv.Value;
                if (e != null && !e.IsDeployed && e.VisualTier != EmployeeVisualTier.Grey_Dead)
                {
                    count++;
                }
            }
            return count;
        }

        public static void SyncPriorityListIntegrity()
        {
            var save = WildeSaveRepository.Current;
            save.EnsureCollectionsNonNull();

            save.PriorityList.RemoveAll(id => string.IsNullOrEmpty(id) || !save.Employees.ContainsKey(id));
            foreach (var kv in save.Employees)
            {
                if (!save.PriorityList.Contains(kv.Key))
                {
                    save.PriorityList.Add(kv.Key);
                }
            }
        }

        /// <summary>
        /// 阶段二：通电投喂机自动补给 → 全员床位锁死 → 在库食水(kcal/mL)贪婪分配与满意度结算
        /// </summary>
        public static string RunNightlyLifeSupportAndBeds()
        {
            var save = WildeSaveRepository.Current;
            if (!save.IsSystemUnlocked && save.Employees.Count == 0)
                return "系统未解锁且无员工，跳过维生结算。";

            SyncPriorityListIntegrity();

            var bal = WildeBalanceConfig.Current;
            var ls = bal.LifeSupport;
            var satCfg = bal.SatisfactionAndDefection;
            var inStoreContainers = ScanInStoreLivingEmployeeContainers();
            int livingInStoreCount = GetInStoreLivingEmployeeCount();
            int dormCap = WildeTechTree.GetDormCapacity();

            bool dispenserPowered = TryRunNightlyDispenserPowerAndRefill(
                livingInStoreCount * ls.DailyNeedKcal,
                livingInStoreCount * ls.DailyNeedWaterMl,
                out int powerSpent
            );

            int bedAssignedCount = 0;
            int fedCount = 0;
            int wateredCount = 0;
            int insomniaTriggered = 0;

            foreach (var empId in save.PriorityList)
            {
                if (!save.Employees.TryGetValue(empId, out var emp) || emp == null) continue;
                if (emp.VisualTier == EmployeeVisualTier.Grey_Dead) continue;

                // 查询 IUnitRegistry 判断该单位是否占用人类床位及是否走生物食水通道
                WildeHumanMod.Api.UnitTypeDefinition typeDef = null;
                ModEntry.DispatchRegistry?.TryGetUnitType(emp.UnitTypeId, out typeDef);
                bool occupiesBed = !emp.BypassBedLimit && (typeDef == null || typeDef.OccupiesBed);
                bool biologicalMaintenance = typeDef == null || typeDef.MaintenanceChannel == WildeHumanMod.Api.MaintenanceChannelType.BiologicalLifeSupport;

                // 1. 住宿床位按签约在册顺位锁死（v1.1：含外派中；非占用床位单位自动跳过）
                bool countsForBed = occupiesBed && (ls.BedAllocationCountsDeployed || !emp.IsDeployed);
                bool hasBed = true;
                if (countsForBed)
                {
                    if (bedAssignedCount < dormCap)
                    {
                        bedAssignedCount++;
                        hasBed = true;
                        emp.ConsecutiveNoBedDays = 0;
                        emp.HasInsomniaDebuff = false;
                        emp.HealthConditions.Remove(HealthConditionType.Insomnia);
                    }
                    else
                    {
                        hasBed = false;
                        emp.ConsecutiveNoBedDays++;
                        if (!emp.IsDeployed && emp.ConsecutiveNoBedDays >= ls.NoBedInsomniaTriggerDays)
                        {
                            if (UnityEngine.Random.value < ls.NoBedInsomniaDailyChance)
                            {
                                emp.HasInsomniaDebuff = true;
                                if (!emp.HealthConditions.Contains(HealthConditionType.Insomnia))
                                    emp.HealthConditions.Add(HealthConditionType.Insomnia);
                                insomniaTriggered++;
                            }
                        }
                    }
                }

                if (emp.IsDeployed || !biologicalMaintenance) continue;

                inStoreContainers.TryGetValue(empId, out var containerItem);

                // 2. 食物贪婪分配（kcal，需发放机通电才可投放）
                bool foodMet;
                if (dispenserPowered && save.LifeSupportEnergyKcal >= ls.DailyNeedKcal)
                {
                    save.LifeSupportEnergyKcal -= ls.DailyNeedKcal;
                    emp.ConsecutiveNoFoodDays = 0;
                    emp.HungerValue = 100;
                    foodMet = true;
                    fedCount++;
                }
                else
                {
                    float ratio = (dispenserPowered && ls.DailyNeedKcal > 0) ? Mathf.Clamp01(save.LifeSupportEnergyKcal / ls.DailyNeedKcal) : 0f;
                    if (dispenserPowered) save.LifeSupportEnergyKcal = 0f;
                    emp.ConsecutiveNoFoodDays++;
                    int drop = Mathf.RoundToInt(ls.HungerDropPerUnfedDay * (1f - ratio));
                    emp.HungerValue = Mathf.Clamp(emp.HungerValue - Math.Max(1, drop), 0, 100);
                    foodMet = false;
                }

                // 3. 饮水贪婪分配（精确原版 mL，需发放机通电才可投放；L1-3 逐批次追踪纯度并判身体不适）
                bool waterMet;
                if (dispenserPowered && save.LifeSupportWaterMl >= ls.DailyNeedWaterMl)
                {
                    ConsumeWaterFromBuffer(save, ls.DailyNeedWaterMl, out int fedPurity);
                    emp.ConsecutiveNoWaterDays = 0;
                    emp.HydrationValue = 100;
                    waterMet = true;
                    wateredCount++;
                    ApplyWaterQualityEffect(emp, fedPurity, fromNightlyPipeline: true);
                }
                else
                {
                    float ratio = (dispenserPowered && ls.DailyNeedWaterMl > 0) ? Mathf.Clamp01((float)save.LifeSupportWaterMl / ls.DailyNeedWaterMl) : 0f;
                    if (dispenserPowered && save.LifeSupportWaterMl > 0)
                    {
                        ConsumeWaterFromBuffer(save, save.LifeSupportWaterMl, out int partialPurity);
                        ApplyWaterQualityEffect(emp, partialPurity, fromNightlyPipeline: true);
                    }
                    emp.ConsecutiveNoWaterDays++;
                    int drop = Mathf.RoundToInt(ls.HydrationDropPerUnwateredDay * (1f - ratio));
                    emp.HydrationValue = Mathf.Clamp(emp.HydrationValue - Math.Max(1, drop), 0, 100);
                    waterMet = false;
                }

                // 4. 满意度结算
                if (foodMet && waterMet && hasBed)
                {
                    emp.Satisfaction = Mathf.Clamp(emp.Satisfaction + satCfg.DailyNaturalSatRegen, 0, 100);
                }
                else
                {
                    if (!hasBed)
                    {
                        emp.Satisfaction = Mathf.Clamp(emp.Satisfaction + satCfg.NoBedDailySatPenalty, 0, 100);
                    }

                    int worstGap = Math.Max(emp.ConsecutiveNoFoodDays, emp.ConsecutiveNoWaterDays);
                    if (worstGap > 0)
                    {
                        var tiers = satCfg.StarvationDailySatPenalties;
                        int idx = Math.Min(worstGap - 1, tiers.Length - 1);
                        int penalty = tiers[Math.Max(0, idx)];
                        emp.Satisfaction = Mathf.Clamp(emp.Satisfaction + penalty, 0, satCfg.StarvationSatisfactionCap);
                    }
                }

                WildeEmployeeContainerService.RefreshVisualTier(emp);
                if (containerItem != null)
                {
                    WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(containerItem);
                }
            }

            WildeSaveRepository.MarkDirty();
            RefreshAllDispenserVisuals();

            string powerNote = dispenserPowered ? $"耗电 -{powerSpent}kJ" : "发放机未通电(停止投喂!)";
            string summary =
                $"维生结算完成（{powerNote}）：床位 {bedAssignedCount}/{(dormCap == int.MaxValue ? "∞" : dormCap.ToString())} | " +
                $"供粮 {fedCount} 人 / 供水 {wateredCount} 人 | 失眠触发 {insomniaTriggered} 人 | " +
                $"剩余 {save.LifeSupportEnergyKcal:N0} kcal / {save.LifeSupportWaterMl:N0} mL";

            string briefLine = (!dispenserPowered && livingInStoreCount > 0)
                ? WildeText.Get("wilde_brief_dispenser_unpowered")
                : string.Empty;

            if (!WildeHumanMod.Operations.WildeDailyBriefing.IsInNightlyPipeline &&
                !string.IsNullOrEmpty(briefLine) &&
                PlayerStore.HasInstance)
            {
                PlayerStore.Instance.AddNightLog($"[劳务维生] {briefLine}", "#FFAA44");
            }

            if (WildeModSettings.DebugLogEnabled)
            {
                Debug.Log($"[{ModEntry.ModDisplayName}] {summary}");
            }

            return briefLine;
        }

        /// <summary>
        /// 阶段三：跨日休养结算（在入睡存档前执行：清零每日护理限次、记录昨日无疲惫完整休养、疲惫 -1、刷新四档状态）
        /// </summary>
        public static void RunMorningRefresh()
        {
            var save = WildeSaveRepository.Current;
            if (save.Employees.Count == 0) return;

            int curDay = WildeHumanMod.Api.VanillaSecurityBridge.GetCurrentDay();
            if (curDay >= 0 && save.LastMorningRefreshSleepDay == curDay) return;

            foreach (var kv in save.Employees)
            {
                var emp = kv.Value;
                if (emp == null) continue;

                emp.CareItemsUsedToday = 0;

                if (emp.VisualTier == EmployeeVisualTier.Grey_Dead || emp.IsDeployed)
                    continue;

                emp.RestedWithoutFatigueYesterday = (emp.FatigueDaysRemaining == 0);

                if (emp.FatigueDaysRemaining > 0)
                {
                    emp.FatigueDaysRemaining--;
                    if (emp.FatigueDaysRemaining == 0)
                    {
                        emp.AntiFatigueDosesThisCycle = 0;
                    }
                }

                // L1-3：水质导致的「身体不适」每日跨日递减，归零即自然消除
                if (emp.HealthConditions != null && emp.HealthConditions.Contains(HealthConditionType.BodyDiscomfort))
                {
                    int remainDiscomfort = 0;
                    if (emp.ExtensionData != null && emp.ExtensionData.TryGetValue(WildeEmployeeKeys.WaterDiscomfortDays, out var rawDays))
                    {
                        int.TryParse(rawDays, out remainDiscomfort);
                    }
                    remainDiscomfort--;
                    if (remainDiscomfort <= 0)
                    {
                        ClearWaterDiscomfort(emp);
                    }
                    else
                    {
                        emp.ExtensionData ??= new Dictionary<string, string>();
                        emp.ExtensionData[WildeEmployeeKeys.WaterDiscomfortDays] = remainDiscomfort.ToString();
                    }
                }

                WildeEmployeeContainerService.RefreshVisualTier(emp);
            }

            if (curDay >= 0) save.LastMorningRefreshSleepDay = curDay;
            WildeSaveRepository.MarkDirty();

            foreach (var pair in ScanInStoreLivingEmployeeContainers())
            {
                try
                {
                    WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(pair.Value);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] Employee container refresh failed ({pair.Key}): {ex.Message}");
                }
            }
        }
    }
}
