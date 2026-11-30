using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;
using WildeHumanMod.Api;
using WildeHumanMod.Text;

namespace WildeHumanMod.Config
{
    /// <summary>
    /// L1-R 标准化维度池配置（严格映射 config/wilde_dimensions.json，零权限 ModHelper 沙箱版本化契约）：
    /// - 定义 L1 基础维度（容貌/体力/口才/灵巧/仪态）的可扩档位、钟形掷骰权重与买方偏好池权重；
    /// - 提供 9 个旧版劳务 Tag 的老档无缝迁移映射；
    /// - 提供装备 TierModifier（如辅助外骨骼 physique +1 档）的外置声明。
    /// </summary>
    public class WildeDimensionConfig
    {
        public const string RelativeConfigPath = "config/wilde_dimensions.json";
        public const string CurrentSchemaVersion = "1.0.0";
        public const string DimensionCategory = "dimension";

        [JsonProperty("version")]
        public string Version { get; set; } = CurrentSchemaVersion;

        [JsonProperty("dimension_domains")]
        public DimensionDomainSet DimensionDomains { get; set; } = new DimensionDomainSet();

        [JsonProperty("old_tag_migration")]
        public Dictionary<string, LegacyTagMigrationRule> OldTagMigration { get; set; } =
            new Dictionary<string, LegacyTagMigrationRule>(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("equipment_tier_modifiers")]
        public Dictionary<string, EquipmentTierModifierRule> EquipmentTierModifiers { get; set; } =
            new Dictionary<string, EquipmentTierModifierRule>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, (int DimIndex, int TierIndex, DimensionConfigEntry Dim, DimensionTierEntry Tier)> TagLookup =
            new Dictionary<string, (int, int, DimensionConfigEntry, DimensionTierEntry)>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, DimensionConfigEntry> DimLookup =
            new Dictionary<string, DimensionConfigEntry>(StringComparer.OrdinalIgnoreCase);

        public static WildeDimensionConfig Current { get; private set; } = CreateDefault();
        public static string LoadedSource { get; private set; } = "DefaultFallback";

        public static WildeDimensionConfig LoadOrInitialize(string modId)
        {
            try
            {
                string rawJson = null;

                if (ModHelper.ModDataFileExists(modId, RelativeConfigPath))
                {
                    rawJson = ModHelper.ReadModDataFileText(modId, RelativeConfigPath);
                    var existing = string.IsNullOrWhiteSpace(rawJson)
                        ? null
                        : JsonConvert.DeserializeObject<WildeDimensionConfig>(rawJson);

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
                    var parsed = JsonConvert.DeserializeObject<WildeDimensionConfig>(rawJson);
                    if (parsed != null && parsed.DimensionDomains?.Common != null && parsed.DimensionDomains.Common.Count > 0)
                    {
                        parsed.EnsureNonNullAndRebuildLookups();
                        Current = parsed;
                        if (WildeModSettings.DebugLogEnabled)
                        {
                            Debug.Log($"[{ModEntry.ModDisplayName}] 维度池配置加载成功 (version={Current.Version}, source={LoadedSource}, dims={Current.GetAllDimensions().Count})。");
                        }
                        return Current;
                    }
                }

                Current = CreateDefault();
                LoadedSource = "GeneratedDefault";
                var fallbackJson = JsonConvert.SerializeObject(Current, Formatting.Indented);
                ModHelper.WriteModDataFileText(modId, RelativeConfigPath, fallbackJson);
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 未找到外部 {RelativeConfigPath}，已自动生成默认 v{Current.Version} 维度池配置。");
            }
            catch (Exception ex)
            {
                Current = CreateDefault();
                LoadedSource = "ErrorFallback";
                Debug.LogError($"[{ModEntry.ModDisplayName}] 读取 {RelativeConfigPath} 失败，已回退内置默认维度池: {ex.Message}");
            }

            Current.EnsureNonNullAndRebuildLookups();
            return Current;
        }

        public List<DimensionConfigEntry> GetAllDimensions()
        {
            return DimensionDomains?.Common ?? new List<DimensionConfigEntry>();
        }

        public static bool TryGetDimension(string dimId, out DimensionConfigEntry dim)
        {
            dim = null;
            if (string.IsNullOrWhiteSpace(dimId)) return false;
            EnsureLookupsReady();
            return DimLookup.TryGetValue(dimId.Trim(), out dim);
        }

        public static bool TryGetDimensionAndTierByTagId(
            string tagId,
            out int dimIndex,
            out int tierIndex,
            out DimensionConfigEntry dim,
            out DimensionTierEntry tier)
        {
            dimIndex = -1;
            tierIndex = -1;
            dim = null;
            tier = null;
            if (string.IsNullOrWhiteSpace(tagId)) return false;
            EnsureLookupsReady();
            if (!TagLookup.TryGetValue(tagId.Trim(), out var tuple)) return false;
            dimIndex = tuple.DimIndex;
            tierIndex = tuple.TierIndex;
            dim = tuple.Dim;
            tier = tuple.Tier;
            return true;
        }

        public static bool TryGetDimensionTierIndex(string tagId, out DimensionConfigEntry dim, out int tierIndex)
        {
            return TryGetDimensionAndTierByTagId(tagId, out _, out tierIndex, out dim, out _);
        }

        /// <summary>
        /// R2-6（U17-B）：买主喜好/要求匹配判定——L1 五基础维度按「同维度档位序 ≥ 要求档位」命中，
        /// 其余固有特质/L2 性癖与身体档位维持精确命中（厌恶 Tag 不调用本方法，保持精确点名）。
        /// </summary>
        public static bool DoesEmployeeMatchPreferredTag(IList<string> empTags, string requiredTagId)
        {
            if (empTags == null || empTags.Count == 0 || string.IsNullOrWhiteSpace(requiredTagId)) return false;
            string reqCanonical = WildeTagPoolConfig.ResolveAlias(requiredTagId);

            for (int i = 0; i < empTags.Count; i++)
            {
                string empTag = empTags[i];
                if (string.IsNullOrWhiteSpace(empTag)) continue;
                string empCanonical = WildeTagPoolConfig.ResolveAlias(empTag);
                if (string.Equals(empCanonical, reqCanonical, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            if (TryGetDimensionTierIndex(reqCanonical, out var reqDim, out int reqTierIdx) && reqDim != null)
            {
                for (int i = 0; i < empTags.Count; i++)
                {
                    string empTag = empTags[i];
                    if (string.IsNullOrWhiteSpace(empTag)) continue;
                    string empCanonical = WildeTagPoolConfig.ResolveAlias(empTag);
                    if (TryGetDimensionTierIndex(empCanonical, out var empDim, out int empTierIdx) &&
                        empDim != null &&
                        string.Equals(empDim.DimensionId, reqDim.DimensionId, StringComparison.OrdinalIgnoreCase) &&
                        empTierIdx >= reqTierIdx)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public static DimensionTierEntry GetTierForValue(DimensionConfigEntry dim, int value, out int tierIndex)
        {
            tierIndex = 0;
            if (dim?.Tiers == null || dim.Tiers.Count == 0) return null;
            int clamped = Mathf.Clamp(value, dim.MinValue, dim.MaxValue);
            for (int i = 0; i < dim.Tiers.Count; i++)
            {
                var t = dim.Tiers[i];
                if (t == null) continue;
                if (clamped >= t.MinInclusive && clamped <= t.MaxInclusive)
                {
                    tierIndex = i;
                    return t;
                }
            }
            for (int i = dim.Tiers.Count - 1; i >= 0; i--)
            {
                if (clamped >= dim.Tiers[i].MinInclusive)
                {
                    tierIndex = i;
                    return dim.Tiers[i];
                }
            }
            tierIndex = 0;
            return dim.Tiers[0];
        }

        public static int FindTierIndexByTierIdOrTag(DimensionConfigEntry dim, string tierIdOrTag)
        {
            if (dim?.Tiers == null || string.IsNullOrWhiteSpace(tierIdOrTag)) return -1;
            string needle = tierIdOrTag.Trim();
            for (int i = 0; i < dim.Tiers.Count; i++)
            {
                var t = dim.Tiers[i];
                if (t == null) continue;
                if (string.Equals(t.TierId, needle, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(t.TagId, needle, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        public static bool IsMigratedLegacyTag(string tagId)
        {
            if (string.IsNullOrWhiteSpace(tagId) || Current?.OldTagMigration == null) return false;
            return Current.OldTagMigration.ContainsKey(tagId.Trim());
        }

        public static EquipmentTierModifierRule GetEquipmentTierModifier(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId) || Current?.EquipmentTierModifiers == null) return null;
            return Current.EquipmentTierModifiers.TryGetValue(itemId.Trim(), out var rule) ? rule : null;
        }

        public static string ResolveDimensionDisplayName(DimensionConfigEntry dim)
        {
            if (dim == null) return string.Empty;
            if (!string.IsNullOrWhiteSpace(dim.DisplayNameKey) && WildeText.HasKey(dim.DisplayNameKey))
            {
                return WildeText.Get(dim.DisplayNameKey);
            }
            return dim.DimensionId;
        }

        public static string ResolveTierShortLabel(DimensionTierEntry tier)
        {
            if (tier == null) return string.Empty;
            if (!string.IsNullOrWhiteSpace(tier.ShortLabelKey) && WildeText.HasKey(tier.ShortLabelKey))
            {
                return WildeText.Get(tier.ShortLabelKey);
            }
            if (!string.IsNullOrWhiteSpace(tier.DisplayNameKey) && WildeText.HasKey(tier.DisplayNameKey))
            {
                return WildeText.Get(tier.DisplayNameKey);
            }
            return tier.TierId;
        }

        public static void RegisterDimensionTags(LaborDispatchRegistry registry)
        {
            if (registry == null) return;
            EnsureLookupsReady();
            var dims = Current.GetAllDimensions();
            for (int dIdx = 0; dIdx < dims.Count; dIdx++)
            {
                var dim = dims[dIdx];
                if (dim?.Tiers == null || dim.Tiers.Count == 0) continue;

                var siblingTagIds = new List<string>(dim.Tiers.Count);
                for (int tIdx = 0; tIdx < dim.Tiers.Count; tIdx++)
                {
                    var t = dim.Tiers[tIdx];
                    if (t != null && !string.IsNullOrWhiteSpace(t.TagId))
                    {
                        siblingTagIds.Add(t.TagId);
                    }
                }

                for (int tIdx = 0; tIdx < dim.Tiers.Count; tIdx++)
                {
                    var tier = dim.Tiers[tIdx];
                    if (tier == null || string.IsNullOrWhiteSpace(tier.TagId)) continue;

                    var opposites = new List<string>(siblingTagIds.Count);
                    for (int s = 0; s < siblingTagIds.Count; s++)
                    {
                        if (!string.Equals(siblingTagIds[s], tier.TagId, StringComparison.OrdinalIgnoreCase))
                        {
                            opposites.Add(siblingTagIds[s]);
                        }
                    }

                    string linePrefix = $"wilde_dim_{dim.DimensionId}_{tier.TierId}";
                    var reqLines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "default", new List<string> { $"key:{linePrefix}_req_1" } }
                    };
                    var likedLines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "default", new List<string> { $"key:{linePrefix}_liked_1" } }
                    };
                    var dislikedLines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "default", new List<string> { $"key:{linePrefix}_disliked_1" } }
                    };

                    var def = new DispatchTagDefinition
                    {
                        TagId = tier.TagId,
                        DisplayName = tier.TagId,
                        DisplayNameKey = !string.IsNullOrWhiteSpace(tier.DisplayNameKey)
                            ? tier.DisplayNameKey
                            : $"wilde_tag_dim_{dim.DimensionId}_{tier.TierId}",
                        DescriptionKey = $"{linePrefix}_tip",
                        OwnerModId = ModEntry.ModId,
                        Category = DimensionCategory,
                        PoolWeight = Mathf.Max(0.01f, tier.PoolWeight),
                        CandidateWeight = 0f,
                        CanBeLiked = tier.CanBeLiked,
                        CanBeDisliked = tier.CanBeDisliked,
                        LikedPriceBonus = tier.LikedPriceBonus,
                        DislikedPricePenalty = tier.DislikedPricePenalty,
                        LegalRiskClass = 0,
                        OppositeTags = opposites,
                        FactionLikedWeights = dim.FactionLikedWeights != null
                            ? new Dictionary<string, float>(dim.FactionLikedWeights, StringComparer.OrdinalIgnoreCase)
                            : new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase),
                        FactionDislikedWeights = dim.FactionDislikedWeights != null
                            ? new Dictionary<string, float>(dim.FactionDislikedWeights, StringComparer.OrdinalIgnoreCase)
                            : new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase),
                        BuyerRequestLines = reqLines,
                        BuyerLikedLines = likedLines,
                        BuyerDislikedLines = dislikedLines
                    };

                    registry.RegisterTag(ModEntry.ModId, def);
                }
            }
        }

        private static void EnsureLookupsReady()
        {
            if (Current == null)
            {
                Current = CreateDefault();
            }
            if (TagLookup.Count == 0 && Current.GetAllDimensions().Count > 0)
            {
                Current.EnsureNonNullAndRebuildLookups();
            }
        }

        private void EnsureNonNullAndRebuildLookups()
        {
            DimensionDomains ??= new DimensionDomainSet();
            DimensionDomains.Common ??= new List<DimensionConfigEntry>();
            OldTagMigration = OldTagMigration != null
                ? new Dictionary<string, LegacyTagMigrationRule>(OldTagMigration, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, LegacyTagMigrationRule>(StringComparer.OrdinalIgnoreCase);
            EquipmentTierModifiers = EquipmentTierModifiers != null
                ? new Dictionary<string, EquipmentTierModifierRule>(EquipmentTierModifiers, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, EquipmentTierModifierRule>(StringComparer.OrdinalIgnoreCase);

            DimLookup.Clear();
            TagLookup.Clear();

            var dims = DimensionDomains.Common;
            for (int dIdx = 0; dIdx < dims.Count; dIdx++)
            {
                var dim = dims[dIdx];
                if (dim == null || string.IsNullOrWhiteSpace(dim.DimensionId)) continue;
                dim.EnsureNonNull();
                DimLookup[dim.DimensionId] = dim;

                for (int tIdx = 0; tIdx < dim.Tiers.Count; tIdx++)
                {
                    var tier = dim.Tiers[tIdx];
                    if (tier == null || string.IsNullOrWhiteSpace(tier.TagId)) continue;
                    TagLookup[tier.TagId] = (dIdx, tIdx, dim, tier);
                }
            }
        }

        public static WildeDimensionConfig CreateDefault()
        {
            var cfg = new WildeDimensionConfig
            {
                Version = CurrentSchemaVersion,
                DimensionDomains = new DimensionDomainSet
                {
                    Common = new List<DimensionConfigEntry>
                    {
                        BuildDim("appearance", ("plain", 1, 25), ("medium", 26, 70), ("good", 71, 90), ("fine", 91, 100),
                            0.7f, 1.4f, 2.2f, 0.8f, 0.7f, 1.0f, 1.8f, 0.8f),
                        BuildDim("physique", ("weak", 1, 25), ("medium", 26, 70), ("strong", 71, 90), ("brawny", 91, 100),
                            2.2f, 1.2f, 0.5f, 1.9f, 1.4f, 1.0f, 1.2f, 1.2f),
                        BuildDim("eloquence", ("clumsy", 1, 25), ("medium", 26, 70), ("eloquent", 71, 90), ("silver", 91, 100),
                            0.8f, 1.4f, 2.0f, 1.5f, 0.9f, 1.8f, 1.4f, 1.3f),
                        BuildDim("dexterity", ("clumsy", 1, 25), ("medium", 26, 70), ("deft", 71, 90), ("master", 91, 100),
                            1.2f, 1.3f, 1.6f, 1.7f, 1.2f, 1.1f, 1.6f, 1.3f),
                        BuildDim("presentability", ("rough", 1, 25), ("medium", 26, 70), ("graceful", 71, 90), ("refined", 91, 100),
                            0.6f, 1.0f, 2.4f, 0.9f, 0.8f, 1.0f, 1.9f, 1.1f)
                    }
                },
                OldTagMigration = new Dictionary<string, LegacyTagMigrationRule>(StringComparer.OrdinalIgnoreCase)
                {
                    { "strong", new LegacyTagMigrationRule { Dimension = "physique", Tier = "strong" } },
                    { "enduring", new LegacyTagMigrationRule { Dimension = "physique", Tier = "medium" } },
                    { "presentable", new LegacyTagMigrationRule { Dimension = "presentability", Tier = "medium" } },
                    { "polite", new LegacyTagMigrationRule { Dimension = "eloquence", Tier = "medium" } },
                    { "efficient", new LegacyTagMigrationRule { Dimension = "dexterity", Tier = "medium" } },
                    { "tidy", new LegacyTagMigrationRule { Dimension = "dexterity", Tier = "medium" } },
                    { "talkative", new LegacyTagMigrationRule { Dimension = "eloquence", Tier = "clumsy" } },
                    { "clumsy", new LegacyTagMigrationRule { Dimension = "dexterity", Tier = "clumsy" } },
                    { "sluggish", new LegacyTagMigrationRule { Dimension = "physique", Tier = "weak" } }
                },
                EquipmentTierModifiers = new Dictionary<string, EquipmentTierModifierRule>(StringComparer.OrdinalIgnoreCase)
                {
                    { "wilde_exoskeleton", new EquipmentTierModifierRule { Dimension = "physique", TierShift = 1 } }
                }
            };
            cfg.EnsureNonNullAndRebuildLookups();
            return cfg;
        }

        private static DimensionConfigEntry BuildDim(
            string dimId,
            (string id, int min, int max) t0,
            (string id, int min, int max) t1,
            (string id, int min, int max) t2,
            (string id, int min, int max) t3,
            float llLike, float bmLike, float ulLike, float revLike,
            float llDis, float bmDis, float ulDis, float revDis)
        {
            return new DimensionConfigEntry
            {
                DimensionId = dimId,
                DisplayNameKey = $"wilde_dim_{dimId}",
                MinValue = 1,
                MaxValue = 100,
                FactionLikedWeights = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
                {
                    { "FACTION_LOWER_LEVEL", llLike },
                    { "FACTION_BLACK_MARKET", bmLike },
                    { "FACTION_UPPER_LEVEL", ulLike },
                    { "FACTION_REVOLUTION", revLike }
                },
                FactionDislikedWeights = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
                {
                    { "FACTION_LOWER_LEVEL", llDis },
                    { "FACTION_BLACK_MARKET", bmDis },
                    { "FACTION_UPPER_LEVEL", ulDis },
                    { "FACTION_REVOLUTION", revDis }
                },
                Tiers = new List<DimensionTierEntry>
                {
                    BuildTier(dimId, t0.id, t0.min, t0.max, 0.15f, 0.35f, 0.08f, -0.25f),
                    BuildTier(dimId, t1.id, t1.min, t1.max, 0.50f, 1.10f, 0.15f, -0.15f),
                    BuildTier(dimId, t2.id, t2.min, t2.max, 0.25f, 0.45f, 0.25f, -0.15f),
                    BuildTier(dimId, t3.id, t3.min, t3.max, 0.10f, 0.20f, 0.40f, -0.20f)
                }
            };
        }

        private static DimensionTierEntry BuildTier(
            string dimId, string tierId, int min, int max,
            float spawnW, float poolW, float likeBonus, float dislikePenalty)
        {
            return new DimensionTierEntry
            {
                TierId = tierId,
                DisplayNameKey = $"wilde_tag_dim_{dimId}_{tierId}",
                ShortLabelKey = $"wilde_tier_dim_{dimId}_{tierId}",
                TagId = $"wilde_dim_{dimId}_{tierId}",
                MinInclusive = min,
                MaxInclusive = max,
                SpawnWeight = spawnW,
                PoolWeight = poolW,
                LikedPriceBonus = likeBonus,
                DislikedPricePenalty = dislikePenalty,
                CanBeLiked = true,
                CanBeDisliked = true
            };
        }
    }

    public class DimensionDomainSet
    {
        [JsonProperty("common")]
        public List<DimensionConfigEntry> Common { get; set; } = new List<DimensionConfigEntry>();
    }

    public class DimensionConfigEntry
    {
        [JsonProperty("dimension_id")]
        public string DimensionId { get; set; } = string.Empty;

        [JsonProperty("display_name_key")]
        public string DisplayNameKey { get; set; } = string.Empty;

        [JsonProperty("min_value")]
        public int MinValue { get; set; } = 1;

        [JsonProperty("max_value")]
        public int MaxValue { get; set; } = 100;

        [JsonProperty("faction_liked_weights")]
        public Dictionary<string, float> FactionLikedWeights { get; set; } = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("faction_disliked_weights")]
        public Dictionary<string, float> FactionDislikedWeights { get; set; } = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("tiers")]
        public List<DimensionTierEntry> Tiers { get; set; } = new List<DimensionTierEntry>();

        public void EnsureNonNull()
        {
            Tiers ??= new List<DimensionTierEntry>();
            FactionLikedWeights = FactionLikedWeights != null
                ? new Dictionary<string, float>(FactionLikedWeights, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            FactionDislikedWeights = FactionDislikedWeights != null
                ? new Dictionary<string, float>(FactionDislikedWeights, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public class DimensionTierEntry
    {
        [JsonProperty("tier_id")]
        public string TierId { get; set; } = string.Empty;

        [JsonProperty("display_name_key")]
        public string DisplayNameKey { get; set; } = string.Empty;

        [JsonProperty("short_label_key")]
        public string ShortLabelKey { get; set; } = string.Empty;

        [JsonProperty("tag_id")]
        public string TagId { get; set; } = string.Empty;

        [JsonProperty("min_inclusive")]
        public int MinInclusive { get; set; } = 1;

        [JsonProperty("max_inclusive")]
        public int MaxInclusive { get; set; } = 25;

        [JsonProperty("spawn_weight")]
        public float SpawnWeight { get; set; } = 0.25f;

        [JsonProperty("pool_weight")]
        public float PoolWeight { get; set; } = 1.0f;

        [JsonProperty("liked_price_bonus")]
        public float LikedPriceBonus { get; set; } = 0.15f;

        [JsonProperty("disliked_price_penalty")]
        public float DislikedPricePenalty { get; set; } = -0.15f;

        [JsonProperty("can_be_liked")]
        public bool CanBeLiked { get; set; } = true;

        [JsonProperty("can_be_disliked")]
        public bool CanBeDisliked { get; set; } = true;
    }

    public class LegacyTagMigrationRule
    {
        [JsonProperty("dimension")]
        public string Dimension { get; set; } = string.Empty;

        [JsonProperty("tier")]
        public string Tier { get; set; } = string.Empty;
    }

    public class EquipmentTierModifierRule
    {
        [JsonProperty("dimension")]
        public string Dimension { get; set; } = string.Empty;

        [JsonProperty("tier_shift")]
        public int TierShift { get; set; }
    }
}
