using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WildeHumanMod.Config
{
    public sealed class CultivationRule
    {
        public string Dimension;
        public int[] Gains;
        public int Cap = 100;
        public int PhysiqueBonus;
    }

    public sealed class WildeGrowthConfig
    {
        public static WildeGrowthConfig Current { get; private set; } = new WildeGrowthConfig();
        public const string CurrentSchemaVersion = "1.1.0";
        public string Version = CurrentSchemaVersion;
        public int NaturalGrowthCap = 90;
        public string[] ExcludedDimensions = new string[] {"appearance"};
        public int[][] NaturalRanges = new int[][] {new int[] {5, 8}, new int[] {3, 5}, new int[] {2, 3}};
        public float[] DayFactors = new float[] {1, 1, 1};
        public int BeaconPrice = 180;
        public int CabinetPrice = 360;
        public float PeerBeaconChance = 0.35f;
        public int CareBelow = 70;
        public float EventChance = 0.12f;
        public int[] EventDuration = new int[] {2, 3};
        public int[] Cooldown = new int[] {5, 7};
        public float UnemploymentSigning = 0.6f;
        public float ExtraApplicantChance = 0.35f;
        public float ShortageSigning = 1.35f;
        public float ShortagePremium = 1.18f;
        public int WineMinQualityTier = 3;
        public int ExtraOrder2MinRoster = 2;
        public float ExtraOrder2PerEmployee = 0.30f;
        public float ExtraOrder2MaxChance = 1.00f;
        public int ExtraOrder3MinRoster = 4;
        public float ExtraOrder3PerEmployee = 0.20f;
        public float ExtraOrder3MaxChance = 0.80f;
        public int MaxDailyDispatchBuyers = 3;
        public int GroupOrderMinIdle = 2;
        public float GroupOrder2Chance = 0.35f;
        public float GroupOrder3Chance = 0.18f;
        public int GroupOrderMinReputation = 0;
        public float GroupOrderPriceBonusPerExtra = 0.15f;
        public int GroupOrderExtraRepBonus = 1;
        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public Dictionary<string, CultivationRule> Cultivation = new Dictionary<string, CultivationRule>
        {
            ["skincare_cream"] = new CultivationRule { Dimension = "appearance", Gains = new[] { 19, 12, 5 }, Cap = 100, PhysiqueBonus = 0 },
            ["shampoo"] = new CultivationRule { Dimension = "appearance", Gains = new[] { 3, 3, 3 }, Cap = 70, PhysiqueBonus = 0 },
            ["blue_blood_bag"] = new CultivationRule { Dimension = "physique", Gains = new[] { 14, 10, 5 }, Cap = 100, PhysiqueBonus = 0 },
            ["bottled_water_premium"] = new CultivationRule { Dimension = "physique", Gains = new[] { 14, 12, 5 }, Cap = 100, PhysiqueBonus = 0 },
            ["caviar"] = new CultivationRule { Dimension = "physique", Gains = new[] { 14, 12, 5 }, Cap = 100, PhysiqueBonus = 0 },
            ["sturgeon_roe"] = new CultivationRule { Dimension = "physique", Gains = new[] { 10, 8, 4 }, Cap = 100, PhysiqueBonus = 0 },
            ["large_fish_fillet"] = new CultivationRule { Dimension = "physique", Gains = new[] { 10, 8, 4 }, Cap = 100, PhysiqueBonus = 0 },
            ["eel_fillet"] = new CultivationRule { Dimension = "physique", Gains = new[] { 10, 8, 4 }, Cap = 100, PhysiqueBonus = 0 },
            ["black_injector"] = new CultivationRule { Dimension = "dexterity", Gains = new[] { 16, 12, 5 }, Cap = 100, PhysiqueBonus = 6 },
            ["intact_art"] = new CultivationRule { Dimension = "presentability", Gains = new[] { 12, 10, 4 }, Cap = 100, PhysiqueBonus = 0 },
            ["aged_wine"] = new CultivationRule { Dimension = "eloquence", Gains = new[] { 8, 12, 16 }, Cap = 100, PhysiqueBonus = 0 },
        };

        private static string MigrateGrowth(string json)
        {
            var root = JsonConvert.DeserializeObject<JObject>(json, new JsonSerializerSettings
            {
                FloatParseHandling = FloatParseHandling.Decimal, DateParseHandling = DateParseHandling.None
            });
            if (root == null) return null;
            var version = root.Property("Version", StringComparison.OrdinalIgnoreCase);
            if ((string)version?.Value == CurrentSchemaVersion) return json;
            if ((string)version?.Value != "1.0.0") return null;
            void Upgrade(string field, decimal oldValue, JToken next)
            {
                var token = root.GetValue(field, StringComparison.OrdinalIgnoreCase);
                if (token != null && (token.Type == JTokenType.Integer || token.Type == JTokenType.Float)
                    && token.Value<decimal>() == oldValue) token.Replace(next);
            }
            Upgrade(nameof(ExtraOrder2MinRoster), 3, 2);
            Upgrade(nameof(ExtraOrder2PerEmployee), 0.12m, 0.3m);
            Upgrade(nameof(ExtraOrder2MaxChance), 0.9m, 1m);
            Upgrade(nameof(ExtraOrder3MinRoster), 7, 4);
            Upgrade(nameof(ExtraOrder3PerEmployee), 0.1m, 0.2m);
            Upgrade(nameof(ExtraOrder3MaxChance), 0.6m, 0.8m);
            Upgrade(nameof(GroupOrder2Chance), 0.28m, 0.35m);
            Upgrade(nameof(GroupOrder3Chance), 0.12m, 0.18m);
            Upgrade(nameof(GroupOrderMinReputation), 15, 0);
            version.Value = CurrentSchemaVersion;
            return root.ToString(Formatting.Indented);
        }

        internal static void Load(string id)
        {
            Current = new WildeGrowthConfig();
            try
            {
                var raw = WildeConfigFiles.ReadVersioned<WildeGrowthConfig>(id, "config/wilde_growth.json",
                    CurrentSchemaVersion, c => c.Version, out var source, MigrateGrowth);
                Current = ParseOrDefault(raw, out string error);
                if (error != null) Debug.LogWarning($"[Wilde] Using default growth settings: {error}");
                else Debug.Log($"[Wilde] Growth settings: {source}");
            }
            catch (Exception e) { Debug.LogWarning($"[Wilde] Using default growth settings: {e.Message}"); }
        }

        private static bool Probability(float value) => value >= 0f && value <= 1f;

        private static WildeGrowthConfig ParseOrDefault(string raw, out string error)
        {
            try
            {
                var c = JsonConvert.DeserializeObject<WildeGrowthConfig>(raw ?? "{}");
                if (c?.Version != CurrentSchemaVersion || c.NaturalRanges?.Length != 3 || c.DayFactors == null ||
                    c.DayFactors.Length == 0 || c.ExcludedDimensions == null || c.Cultivation == null ||
                    c.EventDuration?.Length != 2 || c.Cooldown?.Length != 2)
                    throw new FormatException("Invalid growth settings");
                foreach (var pair in c.NaturalRanges)
                    if (pair?.Length != 2 || pair[0] < 0 || pair[1] < pair[0] || pair[1] > 100)
                        throw new FormatException("Invalid growth range");
                foreach (var rule in c.Cultivation.Values)
                    if (rule?.Gains?.Length != 3 || string.IsNullOrWhiteSpace(rule.Dimension))
                        throw new FormatException("Invalid cultivation rule");
                if (c.EventDuration[0] <= 0 || c.EventDuration[1] < c.EventDuration[0] ||
                    c.Cooldown[0] <= 0 || c.Cooldown[1] < c.Cooldown[0] ||
                    c.EventDuration[1] == int.MaxValue || c.Cooldown[1] == int.MaxValue ||
                    !(c.ShortagePremium > 0) || !(c.UnemploymentSigning > 0) || !(c.ShortageSigning > 0))
                    throw new FormatException("Invalid labor market settings");
                if (c.WineMinQualityTier < 1 || c.ExtraOrder2MinRoster < 1 ||
                    c.ExtraOrder2MinRoster == int.MaxValue || c.ExtraOrder3MinRoster <= c.ExtraOrder2MinRoster ||
                    c.MaxDailyDispatchBuyers < 1 || c.GroupOrderMinIdle < 2 ||
                    !Probability(c.ExtraOrder2PerEmployee) || !Probability(c.ExtraOrder3PerEmployee) ||
                    !Probability(c.ExtraOrder2MaxChance) || !Probability(c.ExtraOrder3MaxChance) ||
                    !Probability(c.GroupOrder2Chance) || !Probability(c.GroupOrder3Chance) ||
                    !Probability(c.PeerBeaconChance) || !Probability(c.EventChance) || !Probability(c.ExtraApplicantChance) ||
                    !(c.GroupOrderPriceBonusPerExtra >= 0f) || float.IsInfinity(c.GroupOrderPriceBonusPerExtra) ||
                    c.GroupOrderExtraRepBonus < 0)
                    throw new FormatException("Invalid order or growth limits");
                error = null;
                return c;
            }
            catch (Exception e)
            {
                error = e.Message;
                return new WildeGrowthConfig();
            }
        }
    }
}
