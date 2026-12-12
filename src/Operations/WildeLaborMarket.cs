using System;
using UnityEngine;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Text;

namespace WildeHumanMod.Operations
{
    internal static class WildeLaborMarket
    {
        internal const string Unemployment = "mass_unemployment";
        internal const string Shortage = "labor_shortage";
        private static WildeGrowthConfig Rules => WildeGrowthConfig.Current;
        private static WildeSaveState State => WildeSaveRepository.Current;
        private static string Active => State?.MarketEventDaysRemaining > 0 ? State.ActiveMarketEventId : "";
        internal static float Signing => Active == Unemployment ? Rules.UnemploymentSigning :
            Active == Shortage ? Rules.ShortageSigning : 1f;
        internal static float Premium => Active == Shortage ? Rules.ShortagePremium : 1f;
        internal static int Tip(int amount) => Mathf.RoundToInt(amount * Premium);
        internal static bool ExtraApplicant => Active == Unemployment &&
            UnityEngine.Random.value < Mathf.Clamp01(Rules.ExtraApplicantChance);

        internal static string Status => Describe(State);
        private static string Describe(WildeSaveState s) =>
            s == null || s.MarketEventDaysRemaining <= 0 ? WildeText.Get("wilde_market_normal") :
            WildeText.Get(s.ActiveMarketEventId == Shortage ? "wilde_market_shortage" : "wilde_market_unemployment",
                s.MarketEventDaysRemaining, (s.ActiveMarketEventId == Shortage ? Rules.ShortageSigning : Rules.UnemploymentSigning) - 1f,
                Rules.ShortagePremium - 1f);

        internal static void Tick(WildeSaveState s, Func<float> roll, Func<int,int,int> range)
        {
            int Pick(int[] bounds) => range(Math.Max(1, bounds[0]), Math.Max(1, Math.Max(bounds[0], bounds[1])) + 1);
            if (s.MarketEventDaysRemaining > 0 && (s.ActiveMarketEventId == Shortage || s.ActiveMarketEventId == Unemployment))
            {
                if (--s.MarketEventDaysRemaining == 0)
                {
                    s.ActiveMarketEventId = "";
                    s.MarketEventCooldownDays = Pick(Rules.Cooldown);
                }
                return;
            }
            s.ActiveMarketEventId = "";
            s.MarketEventDaysRemaining = 0;
            if (s.MarketEventCooldownDays > 0) { s.MarketEventCooldownDays--; return; }
            if (!s.IsSystemUnlocked || Rules.EventChance <= 0 || (Rules.EventChance < 1 && roll() >= Rules.EventChance)) return;
            s.ActiveMarketEventId = roll() < .5f ? Unemployment : Shortage;
            s.MarketEventDaysRemaining = Pick(Rules.EventDuration);
            WildeDailyBriefing.AddLine(Describe(s));
        }
    }
}
