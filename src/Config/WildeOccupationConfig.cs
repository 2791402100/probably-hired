using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;
using WildeHumanMod.Text;

namespace WildeHumanMod.Config
{
    /// <summary>
    /// 职业雇佣者配置（严格映射 config/wilde_occupations.json，对齐 collab/plans/OCCUPATION_BUYERS.md）：
    /// - 表现层 + 喜好 Tag 倾向偏置（不锁死、不新增价格轴、不写新台词族）；
    /// - 立绘池默认严格随雇主阵营四池（ll/bm/ul/rev）同源，支持可选 sprite_pool 覆写；
    /// - displayName 直接走原版职业词表（通过 Localization/zh.csv + en.csv 本地化）。
    /// </summary>
    public class WildeOccupationConfig
    {
        public const string RelativeConfigPath = "config/wilde_occupations.json";
        public const string CurrentSchemaVersion = "1.1.0";

        [JsonProperty("version")]
        public string Version { get; set; } = CurrentSchemaVersion;

        [JsonProperty("occupations")]
        public List<OccupationEntry> Occupations { get; set; } = new List<OccupationEntry>();

        public static WildeOccupationConfig Current { get; private set; } = CreateDefault();
        public static string LoadedSource { get; private set; } = "DefaultFallback";

        public static WildeOccupationConfig LoadOrInitialize(string modId)
        {
            try
            {
                string rawJson = null;

                if (ModHelper.ModDataFileExists(modId, RelativeConfigPath))
                {
                    rawJson = ModHelper.ReadModDataFileText(modId, RelativeConfigPath);
                    var existing = string.IsNullOrWhiteSpace(rawJson)
                        ? null
                        : JsonConvert.DeserializeObject<WildeOccupationConfig>(rawJson);

                    if (existing != null &&
                        string.Equals(existing.Version, CurrentSchemaVersion, StringComparison.OrdinalIgnoreCase))
                    {
                        LoadedSource = "ModDataFolder";
                    }
                    else if (ModHelper.ModFileExists(modId, RelativeConfigPath))
                    {
                        rawJson = ModHelper.ReadModFileText(modId, RelativeConfigPath);
                        LoadedSource = "ModBundleUpgradedToDataFolder";
                        if (!string.IsNullOrWhiteSpace(rawJson))
                        {
                            ModHelper.WriteModDataFileText(modId, RelativeConfigPath, rawJson);
                        }
                    }
                    else
                    {
                        rawJson = null;
                    }
                }
                else if (ModHelper.ModFileExists(modId, RelativeConfigPath))
                {
                    rawJson = ModHelper.ReadModFileText(modId, RelativeConfigPath);
                    LoadedSource = "ModBundleSeededToDataFolder";
                    if (!string.IsNullOrWhiteSpace(rawJson))
                    {
                        ModHelper.WriteModDataFileText(modId, RelativeConfigPath, rawJson);
                    }
                }

                if (!string.IsNullOrWhiteSpace(rawJson))
                {
                    var parsed = JsonConvert.DeserializeObject<WildeOccupationConfig>(rawJson);
                    if (parsed != null && parsed.Occupations != null && parsed.Occupations.Count > 0)
                    {
                        parsed.EnsureNonNull();
                        Current = parsed;
                        if (WildeModSettings.DebugLogEnabled)
                        {
                            Debug.Log($"[{ModEntry.ModDisplayName}] 职业雇佣者配置加载成功 (version={Current.Version}, source={LoadedSource}, occupations={Current.Occupations.Count})。");
                        }
                        return Current;
                    }
                }

                Current = CreateDefault();
                LoadedSource = "GeneratedDefault";
                var fallbackJson = JsonConvert.SerializeObject(Current, Formatting.Indented);
                ModHelper.WriteModDataFileText(modId, RelativeConfigPath, fallbackJson);
            }
            catch (Exception ex)
            {
                Current = CreateDefault();
                LoadedSource = "ErrorFallback";
                Debug.LogError($"[{ModEntry.ModDisplayName}] 读取 {RelativeConfigPath} 失败，已回退默认职业表: {ex.Message}");
            }

            return Current;
        }

        public static OccupationEntry RollForFaction(string faction)
        {
            var list = Current?.Occupations;
            if (list == null || list.Count == 0) return null;

            var matches = new List<OccupationEntry>();
            float totalWeight = 0f;
            for (int i = 0; i < list.Count; i++)
            {
                var occ = list[i];
                if (occ == null) continue;
                if (string.Equals(occ.Faction, faction, StringComparison.OrdinalIgnoreCase))
                {
                    float w = Mathf.Max(0.01f, occ.Weight);
                    matches.Add(occ);
                    totalWeight += w;
                }
            }

            if (matches.Count == 0) return null;

            float roll = UnityEngine.Random.Range(0f, totalWeight);
            float acc = 0f;
            for (int i = 0; i < matches.Count; i++)
            {
                acc += Mathf.Max(0.01f, matches[i].Weight);
                if (roll <= acc) return matches[i];
            }
            return matches[matches.Count - 1];
        }

        public static string ResolveDisplayName(OccupationEntry occ)
        {
            if (occ == null) return string.Empty;
            if (!string.IsNullOrWhiteSpace(occ.DisplayNameKey) && WildeText.HasKey(occ.DisplayNameKey))
            {
                return WildeText.Get(occ.DisplayNameKey);
            }
            return !string.IsNullOrWhiteSpace(occ.DisplayName) ? occ.DisplayName : occ.OccupationId;
        }

        public static float GetTagBiasMultiplier(OccupationEntry occ, string tagId)
        {
            if (occ == null || occ.TagBias == null || string.IsNullOrWhiteSpace(tagId)) return 1.0f;
            if (occ.TagBias.TryGetValue(tagId, out float mult) && mult > 0f)
            {
                return mult;
            }
            return 1.0f;
        }

        private void EnsureNonNull()
        {
            Occupations ??= new List<OccupationEntry>();
            for (int i = 0; i < Occupations.Count; i++)
            {
                Occupations[i]?.EnsureNonNull();
            }
        }

        public static WildeOccupationConfig CreateDefault()
        {
            var cfg = new WildeOccupationConfig
            {
                Version = CurrentSchemaVersion,
                Occupations = new List<OccupationEntry>
                {
                    // FACTION_LOWER_LEVEL (10)
                    Make("foreman", "FACTION_LOWER_LEVEL", "工头", 1.2f, "lower", ("strong", 2.5f), ("enduring", 2.0f), ("efficient", 1.5f)),
                    Make("maintenance_worker", "FACTION_LOWER_LEVEL", "维护工人", 1.2f, "eng", ("tech_handy", 2.8f), ("enduring", 1.8f), ("strong", 1.4f)),
                    Make("miner", "FACTION_LOWER_LEVEL", "矿工", 1.1f, "miner", ("strong", 2.6f), ("enduring", 2.4f)),
                    Make("ll_mechanic", "FACTION_LOWER_LEVEL", "下层区修理工", 1.1f, "eng", ("tech_handy", 3.0f), ("efficient", 1.6f)),
                    Make("scrap_collector", "FACTION_LOWER_LEVEL", "废品收购人", 1.0f, "scav", ("strong", 2.2f), ("enduring", 1.8f), ("efficient", 1.5f)),
                    Make("sick_child_carer", "FACTION_LOWER_LEVEL", "病童看护者", 0.9f, "lower", ("gentle", 3.2f), ("tidy", 2.0f), ("polite", 1.6f)),
                    Make("water_hoarder", "FACTION_LOWER_LEVEL", "囤水者", 0.9f, "lower", ("discreet", 2.5f), ("strong", 1.8f), ("enduring", 1.6f)),
                    Make("courier", "FACTION_LOWER_LEVEL", "快递员", 1.0f, "courier", ("punctual", 3.0f), ("efficient", 2.0f), ("discreet", 1.5f)),
                    Make("hydro_farmer", "FACTION_LOWER_LEVEL", "水培农场主", 1.0f, "farmer", ("enduring", 2.4f), ("tidy", 2.0f), ("tech_handy", 1.8f)),
                    Make("spacer_chef", "FACTION_LOWER_LEVEL", "星际客厨师", 1.0f, "chef", ("efficient", 2.4f), ("tidy", 2.2f), ("polite", 1.8f)),

                    // FACTION_BLACK_MARKET (6)
                    Make("scrap_dealer", "FACTION_BLACK_MARKET", "废料商人", 1.1f, "bm", ("strong", 2.2f), ("efficient", 1.8f), ("discreet", 1.6f)),
                    Make("mercenary", "FACTION_BLACK_MARKET", "雇佣兵", 1.1f, "merc", ("strong", 2.4f), ("enduring", 2.2f), ("punctual", 1.8f)),
                    Make("salvage_pilot", "FACTION_BLACK_MARKET", "打捞船飞行员", 1.0f, "bm", ("tech_handy", 2.8f), ("punctual", 2.0f), ("enduring", 1.6f)),
                    Make("shady_farmer", "FACTION_BLACK_MARKET", "可疑的农场主", 0.9f, "farmer", ("enduring", 2.5f), ("discreet", 2.4f), ("tidy", 1.5f)),
                    Make("cartel_handler", "FACTION_BLACK_MARKET", "卡特尔接头人", 1.1f, "cartel", ("discreet", 3.0f), ("presentable", 1.8f), ("polite", 1.6f)),
                    Make("ll_arms_dealer", "FACTION_BLACK_MARKET", "下层区武器商人", 1.0f, "bm", ("discreet", 2.8f), ("tech_handy", 2.2f), ("punctual", 1.6f)),

                    // FACTION_UPPER_LEVEL (5)
                    Make("ul_private_chef", "FACTION_UPPER_LEVEL", "上层区私人厨师", 1.1f, "chef", ("tidy", 2.8f), ("polite", 2.2f), ("efficient", 1.8f)),
                    Make("corpo_waste_manager", "FACTION_UPPER_LEVEL", "企业废弃物管理员", 1.0f, "upper", ("efficient", 2.6f), ("discreet", 2.2f), ("tidy", 1.6f)),
                    Make("station_engineer", "FACTION_UPPER_LEVEL", "空间站工程师", 1.0f, "eng", ("tech_handy", 3.0f), ("punctual", 2.0f), ("efficient", 1.8f)),
                    Make("mid_nurse", "FACTION_UPPER_LEVEL", "中层区护士", 1.0f, "med", ("gentle", 3.0f), ("tidy", 2.4f), ("polite", 1.8f)),
                    Make("ul_servant", "FACTION_UPPER_LEVEL", "上层区仆从", 1.2f, "upper", ("presentable", 3.0f), ("polite", 2.6f), ("tidy", 2.0f)),

                    // FACTION_REVOLUTION (4)
                    Make("rev_quartermaster", "FACTION_REVOLUTION", "革命军军需官", 1.2f, "rev", ("punctual", 2.8f), ("discreet", 2.4f), ("efficient", 2.2f)),
                    Make("rev_guerrilla", "FACTION_REVOLUTION", "革命军游击队", 1.2f, "rev", ("enduring", 2.6f), ("strong", 2.2f), ("discreet", 2.0f)),
                    Make("rev_propagandist", "FACTION_REVOLUTION", "革命军宣传员", 1.0f, "rev", ("polite", 2.4f), ("presentable", 2.2f), ("efficient", 1.8f)),
                    Make("rev_courier", "FACTION_REVOLUTION", "革命军联络员", 1.0f, "rev", ("discreet", 2.8f), ("punctual", 2.4f), ("enduring", 1.8f))
                }
            };
            cfg.EnsureNonNull();
            return cfg;
        }

        private static OccupationEntry Make(string id, string faction, string cn, float weight, string spritePool, params (string tag, float bias)[] biases)
        {
            var dict = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            if (biases != null)
            {
                for (int i = 0; i < biases.Length; i++)
                {
                    dict[biases[i].tag] = biases[i].bias;
                }
            }
            return new OccupationEntry
            {
                OccupationId = id,
                Faction = faction,
                DisplayName = cn,
                DisplayNameKey = $"wilde_occ_{id}",
                Weight = weight,
                SpritePool = spritePool ?? string.Empty,
                TagBias = dict
            };
        }
    }

    public class OccupationEntry
    {
        [JsonProperty("occupation_id")]
        public string OccupationId { get; set; } = string.Empty;

        [JsonProperty("faction")]
        public string Faction { get; set; } = "FACTION_LOWER_LEVEL";

        [JsonProperty("display_name")]
        public string DisplayName { get; set; } = string.Empty;

        [JsonProperty("display_name_key")]
        public string DisplayNameKey { get; set; } = string.Empty;

        [JsonProperty("weight")]
        public float Weight { get; set; } = 1.0f;

        [JsonProperty("sprite_pool")]
        public string SpritePool { get; set; } = string.Empty;

        [JsonProperty("tag_bias")]
        public Dictionary<string, float> TagBias { get; set; } = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        public void EnsureNonNull()
        {
            TagBias = TagBias != null
                ? new Dictionary<string, float>(TagBias, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        }
    }
}
