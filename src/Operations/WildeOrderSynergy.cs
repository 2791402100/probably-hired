using System;
using UnityEngine;
using WildeHumanMod.Api;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Text;

namespace WildeHumanMod.Operations
{
    /// <summary>
    /// Stage 5：人数驱动多单、2–3 人团体单与 L1/L2 双灯牌客源协同计算器（纯无状态逻辑，便于离线单测）。
    /// </summary>
    public static class WildeOrderSynergy
    {
        private static WildeGrowthConfig Rules => WildeGrowthConfig.Current ?? new WildeGrowthConfig();

        public static int CountLivingEmployees()
        {
            var emps = WildeSaveRepository.Current?.Employees;
            if (emps == null) return 0;
            int count = 0;
            foreach (var kv in emps)
            {
                var e = kv.Value;
                if (WildeDispatchEconomy.CountsForOrders(e)) count++;
            }
            return count;
        }

        public static int CountIdleEligibleEmployees()
        {
            var emps = WildeSaveRepository.Current?.Employees;
            if (emps == null) return 0;
            int count = 0;
            foreach (var kv in emps)
            {
                var e = kv.Value;
                if (e != null && e.VisualTier != EmployeeVisualTier.Grey_Dead && WildeDispatchEconomy.CanDispatch(e))
                    count++;
            }
            return count;
        }

        public static void GetExtraOrderChances(int livingRosterCount, out float secondChance, out float thirdChance)
        {
            var cfg = Rules;
            int min2 = Math.Max(1, cfg.ExtraOrder2MinRoster);
            int min3 = Math.Max(min2 + 1, cfg.ExtraOrder3MinRoster);
            secondChance = livingRosterCount < min2
                ? 0f
                : Mathf.Clamp((livingRosterCount - min2 + 1) * Mathf.Max(0f, cfg.ExtraOrder2PerEmployee), 0f, Mathf.Clamp01(cfg.ExtraOrder2MaxChance));
            thirdChance = livingRosterCount < min3
                ? 0f
                : Mathf.Clamp((livingRosterCount - min3 + 1) * Mathf.Max(0f, cfg.ExtraOrder3PerEmployee), 0f, Mathf.Clamp01(cfg.ExtraOrder3MaxChance));
        }

        /// <summary>
        /// 统一规划当日客流：
        /// - 存在有效招客来源时保底至少 1 单；
        /// - 切招人模式且店内已有存活员工时，不再停摆全店当天客源（保留基础招客保底）；
        /// - 随存活员工数 N 递增第 2 单 / 第 3 单概率；
        /// - L1 + L2 双灯牌同摆共享总人数额度，2 单时优先拆为 1 L1 + 1 L2，防白天敲门爆炸。
        /// </summary>
        public static void PlanDailyBuyerSlots(
            bool hasLocalSolicit,
            bool hasExtSolicit,
            bool hasLocalRecruit,
            bool hasExtRecruit,
            int livingRosterCount,
            Func<float> roll,
            out int l1Buyers,
            out int extBuyers,
            out bool spawnL1Recruit,
            out bool spawnExtRecruit)
        {
            l1Buyers = 0;
            extBuyers = 0;
            spawnL1Recruit = hasLocalRecruit;
            spawnExtRecruit = hasExtRecruit;

            GetBuyerModes(hasLocalSolicit, hasExtSolicit, hasLocalRecruit, hasExtRecruit,
                livingRosterCount, out bool effectiveLocalBuyer, out bool effectiveExtBuyer);
            if (!effectiveLocalBuyer && !effectiveExtBuyer) return;

            int maxDaily = Math.Max(1, Rules.MaxDailyDispatchBuyers);
            bool dualActive = effectiveLocalBuyer && effectiveExtBuyer;
            GetExtraOrderChances(livingRosterCount, out float secondChance, out float thirdChance);

            int totalBuyers;
            if (dualActive)
            {
                // 双灯牌同摆：保底至少 2 单（1 L1 + 1 L2），不互相抢基础名额；4 人起继续按第 3 单概率加客
                totalBuyers = Math.Min(maxDaily, 2);
                if (maxDaily >= 3 && thirdChance > 0f && roll() < thirdChance) totalBuyers++;
            }
            else
            {
                totalBuyers = 1;
                if (maxDaily >= 2 && secondChance > 0f && roll() < secondChance) totalBuyers++;
                if (maxDaily >= 3 && thirdChance > 0f && roll() < thirdChance) totalBuyers++;
            }
            totalBuyers = Mathf.Clamp(totalBuyers, 1, maxDaily);

            if (effectiveLocalBuyer && !effectiveExtBuyer)
            {
                l1Buyers = totalBuyers;
            }
            else if (!effectiveLocalBuyer && effectiveExtBuyer)
            {
                extBuyers = totalBuyers;
            }
            else
            {
                if (totalBuyers == 1)
                {
                    if (roll() < 0.5f) l1Buyers = 1;
                    else extBuyers = 1;
                }
                else
                {
                    l1Buyers = 1;
                    extBuyers = 1;
                    for (int extra = totalBuyers - 2; extra > 0; extra--)
                    {
                        if (roll() < 0.5f) l1Buyers++;
                        else extBuyers++;
                    }
                }
            }
        }

        public static int RollGroupOrderSize(int idleEligibleCount, int reputation, int baseMaxEmployees, Func<float> roll)
        {
            var cfg = Rules;
            int minBase = Math.Max(1, baseMaxEmployees);
            int minIdle = Math.Max(2, cfg.GroupOrderMinIdle);
            if (idleEligibleCount < minIdle || reputation < cfg.GroupOrderMinReputation) return minBase;

            int rolled = 1;
            if (idleEligibleCount >= 3 && cfg.GroupOrder3Chance > 0f && roll() < Mathf.Clamp01(cfg.GroupOrder3Chance))
            {
                rolled = 3;
            }
            else if (idleEligibleCount >= 2 && cfg.GroupOrder2Chance > 0f && roll() < Mathf.Clamp01(cfg.GroupOrder2Chance))
            {
                rolled = 2;
            }
            return Math.Max(minBase, rolled);
        }

        public static float GetGroupOrderMultiplier(int maxEmployees)
        {
            if (maxEmployees <= 1) return 1f;
            return 1f + (maxEmployees - 1) * Mathf.Max(0f, Rules.GroupOrderPriceBonusPerExtra);
        }

        internal static void GetBuyerModes(bool hasLocalSolicit, bool hasExtSolicit,
            bool hasLocalRecruit, bool hasExtRecruit, int livingRosterCount,
            out bool effectiveLocalBuyer, out bool effectiveExtBuyer)
        {
            effectiveLocalBuyer = hasLocalSolicit || (hasLocalRecruit && !hasExtSolicit && livingRosterCount >= 1);
            effectiveExtBuyer = hasExtSolicit || (hasExtRecruit && !hasLocalSolicit && livingRosterCount >= 1);

        }

        internal static void GetOrderProbabilities(int n, out double twoPlus, out double three)
        {
            GetOrderProbabilitiesForMode(n, false, out twoPlus, out three);
        }

        internal static void GetOrderProbabilitiesForMode(int n, bool dualSignActive, out double twoPlus, out double three)
        {
            GetExtraOrderChances(n, out float second, out float third);
            double p2 = Rules.MaxDailyDispatchBuyers >= 2 ? second : 0;
            double p3 = Rules.MaxDailyDispatchBuyers >= 3 ? third : 0;
            if (dualSignActive)
            {
                twoPlus = Rules.MaxDailyDispatchBuyers >= 2 ? 1.0 : 0.0;
                three = p3;
                return;
            }
            twoPlus = 1 - (1 - p2) * (1 - p3);
            three = p2 * p3;
        }

        internal static string FormatSignOverview(System.Collections.Generic.List<GameItem> local,
            System.Collections.Generic.List<GameItem> extensions)
        {
            WildeClientOperationsService.GetSignModes(local, extensions, out bool solicit, out bool recruit,
                out var extSolicit, out var extRecruit);
            return FormatSignForecast(CountLivingEmployees(), solicit, recruit, extSolicit.Count > 0,
                extRecruit.Count > 0, WildeClientOperationsService.QueueExtensionSignVisitorTyped != null);
        }

        internal static string FormatSignForecast(int n, bool solicit, bool recruit, bool extSolicit,
            bool extRecruit, bool typed)
        {
            GetBuyerModes(solicit, extSolicit, recruit, extRecruit && typed, n, out bool local, out bool ext);
            int applicants = (recruit ? 1 : 0) + (extRecruit ? 1 : 0);
            bool shared = local && ext;
            int cap = local || ext ? Mathf.Clamp(Rules.MaxDailyDispatchBuyers, 1, 3) : 0;
            int minimum = Math.Min(cap, shared ? 2 : 1);
            GetOrderProbabilitiesForMode(n, shared, out double two, out double three);
            if (cap == 0) two = three = 0;
            var summary = WildeText.Get("wilde_sign_applicants", applicants, n) + "\n" +
                WildeText.Get("wilde_sign_buyers", minimum, cap, Math.Round(two * 100, 2), Math.Round(three * 100, 2));
            if (shared) summary += "\n" + WildeText.Get(cap == 1 ? "wilde_sign_split_one" : "wilde_sign_split");
            return summary + "\n" + WildeText.Get("wilde_sign_rules");
        }

        public static string FormatSignSynergyTooltip(bool dualSignActive, bool isRecruitMode) =>
            FormatSignForecast(CountLivingEmployees(), !isRecruitMode, isRecruitMode, dualSignActive, false, true);
    }
}
