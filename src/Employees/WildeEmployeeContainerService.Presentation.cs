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
        /// <summary>
        /// 严格按 DESIGN.md v1.1 刷新员工四档状态
        /// </summary>
        public static EmployeeVisualTier RefreshVisualTier(EmployeeContainerData emp)
        {
            if (emp == null) return EmployeeVisualTier.Black_Normal;
            if (Api.EmployeeUnitAvailability.IsSuspended(emp)) return emp.VisualTier;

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
                WildeText.Get("wilde_tip_emp_rate_contract", WildeDispatchEconomy.GetPermanentDailyPrice(emp), contractDesc),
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
            builder.AddLine(WildeEmployeeGrowthService.Progress(emp, wrap: true), ignoreEmpty: true, RenderHandler.ColorPalette.LightGray);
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
    }
}
