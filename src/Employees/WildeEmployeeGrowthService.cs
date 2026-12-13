using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Items;
using WildeHumanMod.Operations;
using WildeHumanMod.Text;

namespace WildeHumanMod.Employees
{
    public static class WildeEmployeeGrowthService
    {
        private static WildeGrowthConfig Rules => WildeGrowthConfig.Current;
        internal static bool Forbidden(string id) =>
            string.Equals(id, WildeItemIds.EvacBeacon, StringComparison.OrdinalIgnoreCase) ||
            (id?.IndexOf("perfume", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0;

        private static bool Natural(string id) => id != "appearance" &&
            (id == "physique" || id == "eloquence" || id == "dexterity" || id == "presentability") &&
            Array.IndexOf(Rules.ExcludedDimensions, id) < 0;

        internal static void RecordMatch(List<string> ids, string tag)
        {
            if (WildeDimensionConfig.TryGetDimensionTierIndex(WildeTagPoolConfig.ResolveAlias(tag), out var d, out _) &&
                Natural(d.DimensionId) && !ids.Contains(d.DimensionId)) ids.Add(d.DimensionId);
        }

        private static int Raw(EmployeeContainerData emp, string id) =>
            WildeDimensionConfig.TryGetDimension(id, out var dim)
                ? WildeEmployeeProfileService.GetRawDimensionValue(emp, dim) : 100;

        private static bool Increase(EmployeeContainerData emp, string id, int gain, int cap, List<string> changes)
        {
            if (!WildeDimensionConfig.TryGetDimension(id, out var dim)) return false;
            int before = Raw(emp, id);
            int after = Math.Min(Math.Min(100, cap), before + Mathf.Clamp(gain, 0, 100));
            if (after <= before) return false;
            emp.ExtensionData ??= new Dictionary<string, string>();
            emp.ExtensionData[WildeEmployeeProfileService.DimKeyPrefix + id] = after.ToString(CultureInfo.InvariantCulture);
            var name = WildeDimensionConfig.ResolveDimensionDisplayName(dim);
            changes?.Add(WildeText.Get("wilde_growth_change", name, before, after));
            WildeDimensionConfig.GetTierForValue(dim, before, out int oldTier);
            var tier = WildeDimensionConfig.GetTierForValue(dim, after, out int newTier);
            if (newTier > oldTier)
                WildeDailyBriefing.AddLine(WildeText.Get("wilde_growth_promoted", emp.DisplayName, name,
                    WildeDimensionConfig.ResolveTierShortLabel(tier), after));
            return true;
        }

        private static void Sync(EmployeeContainerData emp)
        {
            WildeEmployeeProfileService.SyncDimensionTags(emp);
            emp.AppearanceBasePrice = WildeDispatchEconomy.GetPermanentDailyPrice(emp);
            WildeSaveRepository.MarkDirty();
        }

        internal static void Grow(EmployeeContainerData emp, DeploymentRecord rec, Func<int,int,int> roll)
        {
            if (!Api.EmployeeUnitAvailability.CanReceiveBiologicalCare(emp) ||
                emp.VisualTier == EmployeeVisualTier.Grey_Dead || rec?.MatchedDimensionIds == null) return;
            bool changed = false;
            int cap = Mathf.Clamp(Rules.NaturalGrowthCap, 1, 90);
            foreach (var id in new HashSet<string>(rec.MatchedDimensionIds))
            {
                if (!Natural(id)) continue;
                int value = Raw(emp, id);
                if (value >= cap) continue;
                int[] range = Rules.NaturalRanges[value < 26 ? 0 : value < 71 ? 1 : 2];
                float factor = Rules.DayFactors[Mathf.Clamp(rec.DaysTotal - 1, 0, Rules.DayFactors.Length - 1)];
                changed |= Increase(emp, id, Mathf.RoundToInt(roll(range[0], range[1] + 1) * factor), cap, null);
            }
            if (changed) Sync(emp);
        }

        private static CultivationRule Rule(GameItem item)
        {
            if (item == null || Forbidden(item.identifier) || HopperHelper.IsHopper(item)) return null;
            string key = item.identifier ?? "";
            if (WineHelper.IsFinishedWine(item))
            {
                if (WineHelper.GetWineQualityTier(item) < Math.Max(1, Rules.WineMinQualityTier)) return null;
                key = "aged_wine";
            }
            else if (item.itemTypes != null && item.IsGameItemType("ART"))
            {
                if (!item.IsGameItemType("LUXURY_ITEM")) return null;
                key = "intact_art";
            }
            else if (key == "intact_art" || key == "aged_wine") return null;
            return Rules.Cultivation.TryGetValue(key, out var rule) ? rule : null;
        }

        public static bool IsCultivationItem(GameItem item) => Rule(item) != null;

        internal static bool Cultivate(EmployeeContainerData emp, GameItem item, int day, out string feedback)
        {
            feedback = WildeText.Get("wilde_feedback_unusable");
            if (!Api.EmployeeUnitAvailability.CanReceiveBiologicalCare(emp)) return false;
            var rule = Rule(item);
            if (rule == null || emp == null || emp.IsDeployed || emp.VisualTier == EmployeeVisualTier.Grey_Dead || day < 0) return false;
            if (emp.LastCultivationDay == day)
            {
                feedback = WildeText.Get("wilde_growth_daily_limit");
                return false;
            }
            string id = rule.Dimension;
            if (id == "presentability" && Raw(emp, id) == 100) id = "eloquence";
            else if (id == "eloquence" && Raw(emp, id) == 100) id = "presentability";
            int value = Raw(emp, id);
            var changes = new List<string>();
            int cap = item.identifier == "shampoo" ? Math.Min(70, rule.Cap) : rule.Cap;
            int gainIdx = WineHelper.IsFinishedWine(item)
                ? Mathf.Clamp(WineHelper.GetWineQualityTier(item) - Math.Max(1, Rules.WineMinQualityTier), 0, rule.Gains.Length - 1)
                : (value < 71 ? 0 : value < 91 ? 1 : 2);
            Increase(emp, id, rule.Gains[gainIdx], cap, changes);
            if (rule.PhysiqueBonus > 0) Increase(emp, "physique", rule.PhysiqueBonus, 100, changes);
            if (changes.Count == 0)
            {
                feedback = WildeText.Get("wilde_growth_at_cap");
                return false;
            }
            emp.LastCultivationDay = day;
            Sync(emp);
            feedback = string.Join(" / ", changes);
            return true;
        }

        internal static string Progress(EmployeeContainerData emp, bool wrap = false)
        {
            var parts = new List<string>();
            foreach (var ds in WildeEmployeeProfileService.GetActiveDimensionSummary(emp))
            {
                var d = ds.Dimension;
                int n = ds.BaseValue;
                string suffix = n == 100 ? "" : !Natural(d.DimensionId) ? WildeText.Get("wilde_growth_requires_item")
                    : "/" + (n < 26 ? 26 : n < 71 ? 71 : n < 91 ? 91 : 100) +
                      (n >= Math.Min(90, Rules.NaturalGrowthCap) ? WildeText.Get("wilde_growth_bottleneck") : "");
                parts.Add(WildeText.Get("wilde_growth_progress", WildeDimensionConfig.ResolveDimensionDisplayName(d),
                    WildeDimensionConfig.ResolveTierShortLabel(d.Tiers[ds.BaseTierIndex]), n, suffix));
            }
            if (!wrap || parts.Count < 4) return string.Join("  ", parts);
            return string.Join("  ", parts.GetRange(0, 3)) + "\n" + string.Join("  ", parts.GetRange(3, parts.Count - 3));
        }

        internal static string FormatDimensionStampText(EmployeeContainerData emp, string tagId, string displayName)
        {
            if (emp == null || string.IsNullOrEmpty(tagId)) return displayName;
            string canonical = WildeTagPoolConfig.ResolveAlias(tagId);
            if (!WildeDimensionConfig.TryGetDimensionAndTierByTagId(canonical, out _, out _, out var dim, out _) || dim == null)
                return displayName;

            int val = WildeEmployeeProfileService.GetRawDimensionValue(emp, dim);
            int next = val < 26 ? 26 : val < 71 ? 71 : val < 91 ? 91 : 100;
            return val >= 100 ? $"{displayName} 100" : $"{displayName} {val}/{next}";
        }

        internal static string BuildDimensionStampTooltip(EmployeeContainerData emp, string tagId, string baseTooltip)
        {
            if (emp == null || string.IsNullOrEmpty(tagId)) return baseTooltip;
            string canonical = WildeTagPoolConfig.ResolveAlias(tagId);
            if (!WildeDimensionConfig.TryGetDimensionAndTierByTagId(canonical, out _, out _, out var dim, out _) || dim == null)
                return baseTooltip;

            int val = WildeEmployeeProfileService.GetRawDimensionValue(emp, dim);
            int next = val < 26 ? 26 : val < 71 ? 71 : val < 91 ? 91 : 100;
            string line;
            if (val >= 100)
            {
                line = WildeText.Get("wilde_stamp_growth_max");
            }
            else if (!Natural(dim.DimensionId))
            {
                line = WildeText.Get("wilde_stamp_growth_appearance", val, next);
            }
            else if (val >= Math.Min(90, Rules.NaturalGrowthCap))
            {
                line = WildeText.Get("wilde_stamp_growth_bottleneck", val, next);
            }
            else
            {
                line = WildeText.Get("wilde_stamp_growth_normal", val, next, Math.Max(0, next - val));
            }
            return string.IsNullOrEmpty(baseTooltip) ? line : $"{baseTooltip}\n{line}";
        }
    }
}
