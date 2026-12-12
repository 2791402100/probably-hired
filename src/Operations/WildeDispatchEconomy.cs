using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;

namespace WildeHumanMod.Operations
{
    public static class WildeDispatchEconomy
    {
        private static readonly string[] SalaryDimensions =
            { "appearance", "physique", "eloquence", "dexterity", "presentability" };

        public static float RetailMarkup => GetRetailMarkup(Difficulty.Rules.retailMarkup);

        internal static float GetRetailMarkup(int percentage) => percentage / 100f;

        private static float ContractDifficulty =>
            GetContractDifficulty(Difficulty.Current.id, Difficulty.Rules.reputationGainMultiplier);

        internal static float GetContractDifficulty(string difficultyId, float reputationGain)
        {
            var economy = WildeBalanceConfig.Current.PricingAndEconomy;
            switch (difficultyId)
            {
                case "cozy": return economy.CozyContractMultiplier;
                case "normal": return economy.NormalContractMultiplier;
                case "hard": return economy.HardContractMultiplier;
                case "challenge": return economy.ChallengeContractMultiplier;
                default:
                    if (float.IsNaN(reputationGain)) return economy.NormalContractMultiplier;
                    return reputationGain >= 1f
                        ? Mathf.Lerp(economy.NormalContractMultiplier, economy.CozyContractMultiplier, (reputationGain - 1f) * 2f)
                        : Mathf.Lerp(economy.NormalContractMultiplier, economy.ChallengeContractMultiplier, (1f - reputationGain) * 2f);
            }
        }

        public static int GetPermanentDailyPrice(EmployeeContainerData employee)
        {
            var economy = WildeBalanceConfig.Current.PricingAndEconomy;
            if (employee == null) return economy.UnifiedHumanDailyPrice;
            if (!string.Equals(employee.UnitTypeId, "human", StringComparison.OrdinalIgnoreCase))
                return Math.Max(1, employee.AppearanceBasePrice);

            int daily = economy.UnifiedHumanDailyPrice;
            foreach (string id in SalaryDimensions)
            {
                if (!WildeDimensionConfig.TryGetDimension(id, out var dimension)) continue;
                WildeDimensionConfig.GetTierForValue(dimension,
                    WildeEmployeeProfileService.GetRawDimensionValue(employee, dimension), out int tier);
                if (tier >= 0 && tier < economy.DimensionDailyAdjustments.Length)
                    daily += economy.DimensionDailyAdjustments[tier];
            }
            return Math.Max(economy.MinimumHumanDailyPrice, daily);
        }

        internal static void CaptureEntryDailyPrice(EmployeeContainerData employee)
        {
            if (employee.EntryDailyPrice > 0) return;
            employee.EntryDailyPrice = GetPermanentDailyPrice(employee);
        }

        internal static int GetSigningPrice(EmployeeContainerData employee, double bargainFactor = 1.0)
        {
            var config = WildeBalanceConfig.Current.Operations;
            float term = employee.ContractDaysRemaining < 0 ? config.RecruitLifetimeCostMultiplier :
                employee.ContractDaysRemaining >= 14 ? config.RecruitTerm14CostMultiplier : config.RecruitTerm7CostMultiplier;
            float discount = Mathf.Clamp((float)bargainFactor, config.RecruitMinBargainFactor, 1f);
            return Math.Max(1, Mathf.RoundToInt(employee.EntryDailyPrice * term * ContractDifficulty * discount * WildeLaborMarket.Signing));
        }

        internal static float GetRenewalBase(EmployeeContainerData employee)
        {
            float current = GetPermanentDailyPrice(employee);
            return Mathf.Max(employee.EntryDailyPrice,
                current * WildeBalanceConfig.Current.Operations.RenewalCurrentDailyShare);
        }

        internal static int GetRenewalPrice(EmployeeContainerData employee, float termMultiplier) =>
            Math.Max(1, Mathf.RoundToInt(GetRenewalBase(employee) * termMultiplier * ContractDifficulty));

        public static int GetBuyerBudget(string faction, int days, int maxEmployees)
        {
            var ready = new List<int>();
            double total = 0;
            int livingCount = 0;
            foreach (var employee in WildeSaveRepository.Current.Employees.Values)
            {
                if (employee == null || employee.VisualTier == EmployeeVisualTier.Grey_Dead) continue;
                int daily = GetPermanentDailyPrice(employee);
                total += daily;
                livingCount++;
                if (CanDispatch(employee)) ready.Add(daily);
            }

            var operations = WildeBalanceConfig.Current.Operations;
            float anchor = livingCount > 0 ? (float)(total / livingCount) : GetPermanentDailyPrice(null);
            bool lower = faction == StoreReputation.FACTION_LOWER_LEVEL;
            if (ready.Count > 0)
            {
                ready.Sort();
                int middle = ready.Count / 2;
                float median = (ready[middle] + ready[(ready.Count - 1) / 2]) * 0.5f;
                float top = lower ? operations.BuyerLowerTopSalaryWeight : operations.BuyerTopSalaryWeight;
                anchor = Mathf.Max(median * operations.BuyerMedianSalaryWeight, ready[ready.Count - 1] * top);
            }
            float multiplier = operations.BuyerFactionBudgetMultipliers.TryGetValue(faction ?? "", out float factor) ? factor : 1f;
            return Math.Max(operations.BuyerBudgetMinimum, Mathf.RoundToInt(anchor * multiplier * (1f + RetailMarkup) *
                Math.Max(1, days) * Math.Max(1, maxEmployees) * operations.BuyerBudgetMargin * WildeLaborMarket.Premium));
        }

        internal static bool CanDispatch(EmployeeContainerData employee) =>
            !employee.IsDeployed && employee.FatigueDaysRemaining <= 0 && employee.ContractDaysRemaining != 0 &&
            !employee.HasDrugOverdoseInjury && employee.HungerValue > 0 && employee.HydrationValue > 0 &&
            employee.HealthConditions?.Contains(HealthConditionType.Injured) != true &&
            employee.HealthConditions?.Contains(HealthConditionType.DrugOverdoseInjury) != true;

        internal static int GetReturnFatigue(EmployeeContainerData employee, int days)
        {
            var config = WildeBalanceConfig.Current.Operations;
            int fatigue = days <= 1 ? config.FatigueShortOrderDays : config.FatigueLongOrderDays;
            if (WildeDimensionConfig.TryGetDimension("physique", out var physique) &&
                WildeEmployeeProfileService.GetRawDimensionValue(employee, physique) >= config.FatiguePhysiqueThreshold)
                fatigue -= config.FatiguePhysiqueDiscount;
            return Math.Max(1, fatigue);
        }
    }
}
