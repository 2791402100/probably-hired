using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;
using WildeHumanMod.Api;
using WildeHumanMod.Items;
using WildeHumanMod.Text;

namespace WildeHumanMod.Config
{
    /// <summary>
    /// L1-1 人形装备系统外置配置（严格映射 config/wilde_equipment.json，零权限 ModHelper 沙箱版本化契约）：
    /// - 定义部位槽（head / torso / arms / legs / general）、双生命周期（durable / one_shot）与最大耐久；
    /// - 支持装备直接注入装备 Tag（grant_tags）与跨维度档位修正（tier_modifiers，D5=B 维度化）。
    /// </summary>
    public class WildeEquipmentConfig
    {
        public const string RelativeConfigPath = "config/wilde_equipment.json";
        public const string CurrentSchemaVersion = "1.2.0";
        public const string EquipmentCategory = "equipment";

        public static readonly string[] OrderedSlotKeys =
        {
            WildeItemIds.EquipSlotHead,
            WildeItemIds.EquipSlotTorso,
            WildeItemIds.EquipSlotArms,
            WildeItemIds.EquipSlotLegs,
            WildeItemIds.EquipSlotGeneral
        };

        [JsonProperty("version")]
        public string Version { get; set; } = CurrentSchemaVersion;

        [JsonProperty("equipment")]
        public List<EquipmentItemEntry> Equipment { get; set; } = new List<EquipmentItemEntry>();

        [JsonProperty("equipment_tag_bonuses")]
        public Dictionary<string, EquipmentTagBonusEntry> EquipmentTagBonuses { get; set; } =
            new Dictionary<string, EquipmentTagBonusEntry>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, EquipmentItemEntry> ByItemId =
            new Dictionary<string, EquipmentItemEntry>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, int> TagSlotOrders =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public static WildeEquipmentConfig Current { get; private set; } = CreateDefault();
        public static string LoadedSource { get; private set; } = "DefaultFallback";

        public static WildeEquipmentConfig LoadOrInitialize(string modId)
        {
            try
            {
                var upgraded = ReadLegacyEquipmentConfig(modId);
                if (upgraded != null)
                {
                    upgraded.EnsureNonNullAndRebuildLookups();
                    Current = upgraded;
                    LoadedSource = "MigratedModDataFolder";
                    try { WildeConfigFiles.WriteDefault(modId, RelativeConfigPath, Current); }
                    catch (Exception ex) { Debug.LogWarning(ex.Message); }
                    return Current;
                }

                string rawJson = WildeConfigFiles.ReadVersioned<WildeEquipmentConfig>(
                    modId, RelativeConfigPath, CurrentSchemaVersion, config => config.Version, out var source);
                if (source != null) LoadedSource = source;

                if (!string.IsNullOrWhiteSpace(rawJson))
                {
                    var parsed = JsonConvert.DeserializeObject<WildeEquipmentConfig>(rawJson);
                    if (parsed != null && parsed.Equipment != null && parsed.Equipment.Count > 0)
                    {
                        parsed.EnsureNonNullAndRebuildLookups();
                        Current = parsed;
                        if (WildeModSettings.DebugLogEnabled)
                        {
                            Debug.Log($"[{ModEntry.ModDisplayName}] 装备配置加载成功 (version={Current.Version}, source={LoadedSource}, items={Current.Equipment.Count})。");
                        }
                        return Current;
                    }
                }

                Current = CreateDefault();
                LoadedSource = "GeneratedDefault";
                WildeConfigFiles.WriteDefault(modId, RelativeConfigPath, Current);
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 未找到外部 {RelativeConfigPath}，已自动生成默认 v{Current.Version} 装备配置。");
            }
            catch (Exception ex)
            {
                Current = CreateDefault();
                LoadedSource = "ErrorFallback";
                Debug.LogError($"[{ModEntry.ModDisplayName}] 读取 {RelativeConfigPath} 失败，已回退内置默认装备配置: {ex.Message}");
            }

            Current.EnsureNonNullAndRebuildLookups();
            return Current;
        }

        private static WildeEquipmentConfig ReadLegacyEquipmentConfig(string modId)
        {
            if (!ModHelper.ModDataFileExists(modId, RelativeConfigPath)) return null;
            string raw = ModHelper.ReadModDataFileText(modId, RelativeConfigPath);
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var legacy = JsonConvert.DeserializeObject<WildeEquipmentConfig>(raw);
            if (legacy == null || legacy.Equipment == null || legacy.Equipment.Count == 0) return null;
            bool isV10 = string.Equals(legacy.Version, "1.0.0", StringComparison.OrdinalIgnoreCase);
            bool isV11 = string.Equals(legacy.Version, "1.1.0", StringComparison.OrdinalIgnoreCase);
            if (!isV10 && !isV11) return null;

            foreach (var item in CreateDefault().Equipment)
            {
                var existing = legacy.Equipment.Find(entry =>
                    entry != null && string.Equals(entry.Identifier, item.Identifier, StringComparison.OrdinalIgnoreCase));
                if (existing == null)
                {
                    if (item.Identifier == WildeItemIds.HeadBeautifier ||
                        item.Identifier == WildeItemIds.PostureCorrector ||
                        item.Identifier == WildeItemIds.TeleprompterGoggles)
                    {
                        legacy.Equipment.Add(item);
                    }
                    continue;
                }

                if ((item.Identifier == WildeItemIds.Exoskeleton && existing.SpriteKey == WildeItemIds.AntiFatigueLite) ||
                    (item.Identifier == WildeItemIds.DisguiseSticker && existing.SpriteKey == WildeItemIds.SanyeCloverHairpin))
                {
                    existing.SpriteKey = item.SpriteKey;
                }

                int legacyDefaultPrice = string.Equals(item.Identifier, WildeItemIds.DisguiseSticker, StringComparison.OrdinalIgnoreCase)
                    ? 30
                    : 120;
                if (existing.Price == legacyDefaultPrice || existing.Price <= 0)
                {
                    existing.Price = item.Price;
                }
            }
            legacy.Version = CurrentSchemaVersion;
            return legacy;
        }

        public static bool TryGetEquipment(string itemId, out EquipmentItemEntry entry)
        {
            entry = null;
            if (string.IsNullOrWhiteSpace(itemId)) return false;
            EnsureLookupsReady();
            return ByItemId.TryGetValue(itemId.Trim(), out entry);
        }

        public static bool CanEquipInSlot(GameItem candidate, string slotKey)
        {
            if (candidate == null || string.IsNullOrWhiteSpace(slotKey)) return false;
            if (candidate.IsTag(WildeItemIds.TagEmployeeContainer)) return false;
            if (!TryGetEquipment(candidate.identifier, out var entry) || entry == null) return false;
            return string.Equals(entry.Slot, slotKey.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public static int GetSlotOrder(string slotKey)
        {
            if (string.IsNullOrWhiteSpace(slotKey)) return 99;
            for (int i = 0; i < OrderedSlotKeys.Length; i++)
            {
                if (string.Equals(OrderedSlotKeys[i], slotKey.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return 99;
        }

        public static string GetSlotDisplayName(string slotKey)
        {
            string key = string.IsNullOrWhiteSpace(slotKey) ? string.Empty : slotKey.Trim().ToLowerInvariant();
            switch (key)
            {
                case WildeItemIds.EquipSlotHead:
                    return WildeText.Get("wilde_equip_slot_head");
                case WildeItemIds.EquipSlotTorso:
                    return WildeText.Get("wilde_equip_slot_torso");
                case WildeItemIds.EquipSlotArms:
                    return WildeText.Get("wilde_equip_slot_arms");
                case WildeItemIds.EquipSlotLegs:
                    return WildeText.Get("wilde_equip_slot_legs");
                default:
                    return WildeText.Get("wilde_equip_slot_general");
            }
        }

        public static bool IsEquipmentTag(string tagId)
        {
            if (string.IsNullOrWhiteSpace(tagId)) return false;
            EnsureLookupsReady();
            return TagSlotOrders.ContainsKey(tagId.Trim()) ||
                   tagId.StartsWith("equipment_", StringComparison.OrdinalIgnoreCase);
        }

        public static int GetEquipmentTagSlotOrder(string tagId)
        {
            if (string.IsNullOrWhiteSpace(tagId)) return 99;
            EnsureLookupsReady();
            return TagSlotOrders.TryGetValue(tagId.Trim(), out int order) ? order : 99;
        }

        public static void RegisterEquipmentTags(LaborDispatchRegistry registry)
        {
            if (registry == null) return;
            EnsureLookupsReady();
            if (Current?.EquipmentTagBonuses == null) return;

            foreach (var kv in Current.EquipmentTagBonuses)
            {
                string tagId = kv.Key;
                var bonus = kv.Value;
                if (string.IsNullOrWhiteSpace(tagId) || bonus == null) continue;

                string linePrefix = $"wilde_equip_tag_{tagId}";
                var def = new DispatchTagDefinition
                {
                    TagId = tagId,
                    DisplayName = tagId,
                    DisplayNameKey = !string.IsNullOrWhiteSpace(bonus.DisplayNameKey)
                        ? bonus.DisplayNameKey
                        : $"wilde_tag_{tagId}",
                    DescriptionKey = $"{linePrefix}_tip",
                    OwnerModId = ModEntry.ModId,
                    Category = EquipmentCategory,
                    PoolWeight = Mathf.Max(0.05f, bonus.PoolWeight),
                    CandidateWeight = 0f,
                    CanBeLiked = bonus.CanBeLiked,
                    CanBeDisliked = bonus.CanBeDisliked,
                    LikedPriceBonus = bonus.LikedPriceBonus,
                    DislikedPricePenalty = bonus.DislikedPricePenalty,
                    LegalRiskClass = 0,
                    OppositeTags = new List<string>(),
                    FactionLikedWeights = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "FACTION_LOWER_LEVEL", 1.1f },
                        { "FACTION_BLACK_MARKET", 1.3f },
                        { "FACTION_UPPER_LEVEL", 0.9f },
                        { "FACTION_REVOLUTION", 1.3f }
                    },
                    FactionDislikedWeights = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase),
                    BuyerRequestLines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "default", new List<string> { $"key:{linePrefix}_req_1" } }
                    },
                    BuyerLikedLines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "default", new List<string> { $"key:{linePrefix}_liked_1" } }
                    },
                    BuyerDislikedLines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                };

                registry.RegisterTag(ModEntry.ModId, def);
            }
        }

        private static void EnsureLookupsReady()
        {
            if (Current == null)
            {
                Current = CreateDefault();
            }
            if (ByItemId.Count == 0 && Current.Equipment != null && Current.Equipment.Count > 0)
            {
                Current.EnsureNonNullAndRebuildLookups();
            }
        }

        private void EnsureNonNullAndRebuildLookups()
        {
            Equipment ??= new List<EquipmentItemEntry>();
            EquipmentTagBonuses = EquipmentTagBonuses != null
                ? new Dictionary<string, EquipmentTagBonusEntry>(EquipmentTagBonuses, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, EquipmentTagBonusEntry>(StringComparer.OrdinalIgnoreCase);

            ByItemId.Clear();
            TagSlotOrders.Clear();

            for (int i = 0; i < Equipment.Count; i++)
            {
                var eq = Equipment[i];
                if (eq == null || string.IsNullOrWhiteSpace(eq.Identifier)) continue;
                eq.EnsureNonNull();
                ByItemId[eq.Identifier] = eq;

                int order = GetSlotOrder(eq.Slot);
                for (int t = 0; t < eq.GrantTags.Count; t++)
                {
                    string gt = eq.GrantTags[t];
                    if (string.IsNullOrWhiteSpace(gt)) continue;
                    if (!TagSlotOrders.TryGetValue(gt, out int prev) || order < prev)
                    {
                        TagSlotOrders[gt] = order;
                    }
                }
            }
        }

        public static WildeEquipmentConfig CreateDefault()
        {
            var cfg = new WildeEquipmentConfig
            {
                Version = CurrentSchemaVersion,
                Equipment = new List<EquipmentItemEntry>
                {
                    new EquipmentItemEntry
                    {
                        Identifier = WildeItemIds.Exoskeleton,
                        DisplayNameKey = "wilde_item_exoskeleton_name",
                        DescKey = "wilde_item_exoskeleton_desc",
                        FlavorKey = "wilde_item_exoskeleton_flavor",
                        Slot = WildeItemIds.EquipSlotArms,
                        Lifecycle = "durable",
                        MaxDurability = 5,
                        GrantTags = new List<string> { "equipment_exoskeleton" },
                        TierModifiers = new List<EquipmentTierModifierRule>
                        {
                            new EquipmentTierModifierRule { Dimension = "physique", TierShift = 1 }
                        },
                        Price = 360,
                        SpriteKey = WildeItemIds.Exoskeleton
                    },
                    new EquipmentItemEntry
                    {
                        Identifier = WildeItemIds.DisguiseSticker,
                        DisplayNameKey = "wilde_item_disguise_sticker_name",
                        DescKey = "wilde_item_disguise_sticker_desc",
                        FlavorKey = "wilde_item_disguise_sticker_flavor",
                        Slot = WildeItemIds.EquipSlotHead,
                        Lifecycle = "one_shot",
                        MaxDurability = 1,
                        GrantTags = new List<string> { "equipment_disguise" },
                        TierModifiers = new List<EquipmentTierModifierRule>(),
                        Price = 210,
                        SpriteKey = WildeItemIds.DisguiseSticker
                    },
                    new EquipmentItemEntry
                    {
                        Identifier = WildeItemIds.HeadBeautifier,
                        DisplayNameKey = "wilde_item_head_beautifier_name",
                        DescKey = "wilde_item_head_beautifier_desc",
                        FlavorKey = "wilde_item_head_beautifier_flavor",
                        Slot = WildeItemIds.EquipSlotHead,
                        Lifecycle = "durable",
                        MaxDurability = 5,
                        TierModifiers = new List<EquipmentTierModifierRule>
                        {
                            new EquipmentTierModifierRule { Dimension = "appearance", TierShift = 1 }
                        },
                        Price = 280,
                        SpriteKey = WildeItemIds.HeadBeautifier
                    },
                    new EquipmentItemEntry
                    {
                        Identifier = WildeItemIds.PostureCorrector,
                        DisplayNameKey = "wilde_item_posture_corrector_name",
                        DescKey = "wilde_item_posture_corrector_desc",
                        FlavorKey = "wilde_item_posture_corrector_flavor",
                        Slot = WildeItemIds.EquipSlotTorso,
                        Lifecycle = "durable",
                        MaxDurability = 5,
                        TierModifiers = new List<EquipmentTierModifierRule>
                        {
                            new EquipmentTierModifierRule { Dimension = "presentability", TierShift = 1 }
                        },
                        Price = 240,
                        SpriteKey = WildeItemIds.PostureCorrector
                    },
                    new EquipmentItemEntry
                    {
                        Identifier = WildeItemIds.TeleprompterGoggles,
                        DisplayNameKey = "wilde_item_teleprompter_goggles_name",
                        DescKey = "wilde_item_teleprompter_goggles_desc",
                        FlavorKey = "wilde_item_teleprompter_goggles_flavor",
                        Slot = WildeItemIds.EquipSlotHead,
                        Lifecycle = "durable",
                        MaxDurability = 5,
                        TierModifiers = new List<EquipmentTierModifierRule>
                        {
                            new EquipmentTierModifierRule { Dimension = "eloquence", TierShift = 1 }
                        },
                        Price = 310,
                        SpriteKey = WildeItemIds.TeleprompterGoggles
                    }
                },
                EquipmentTagBonuses = new Dictionary<string, EquipmentTagBonusEntry>(StringComparer.OrdinalIgnoreCase)
                {
                    {
                        "equipment_exoskeleton",
                        new EquipmentTagBonusEntry
                        {
                            DisplayNameKey = "wilde_tag_equipment_exoskeleton",
                            LikedPriceBonus = 0.15f,
                            DislikedPricePenalty = -0.10f,
                            PoolWeight = 0.55f,
                            CanBeLiked = true,
                            CanBeDisliked = false
                        }
                    },
                    {
                        "equipment_disguise",
                        new EquipmentTagBonusEntry
                        {
                            DisplayNameKey = "wilde_tag_equipment_disguise",
                            LikedPriceBonus = 0.10f,
                            DislikedPricePenalty = -0.10f,
                            PoolWeight = 0.50f,
                            CanBeLiked = true,
                            CanBeDisliked = false
                        }
                    }
                }
            };
            cfg.EnsureNonNullAndRebuildLookups();
            return cfg;
        }
    }

    public class EquipmentItemEntry
    {
        [JsonProperty("identifier")]
        public string Identifier { get; set; } = string.Empty;

        [JsonProperty("display_name_key")]
        public string DisplayNameKey { get; set; } = string.Empty;

        [JsonProperty("desc_key")]
        public string DescKey { get; set; } = string.Empty;

        [JsonProperty("flavor_key")]
        public string FlavorKey { get; set; } = string.Empty;

        [JsonProperty("slot")]
        public string Slot { get; set; } = WildeItemIds.EquipSlotGeneral;

        [JsonProperty("lifecycle")]
        public string Lifecycle { get; set; } = "durable";

        [JsonProperty("max_durability")]
        public int MaxDurability { get; set; } = 5;

        [JsonProperty("grant_tags")]
        public List<string> GrantTags { get; set; } = new List<string>();

        [JsonProperty("tier_modifiers")]
        public List<EquipmentTierModifierRule> TierModifiers { get; set; } = new List<EquipmentTierModifierRule>();

        [JsonProperty("price")]
        public int Price { get; set; } = 50;

        [JsonProperty("sprite_key")]
        public string SpriteKey { get; set; } = WildeItemIds.AntiFatigueLite;

        [JsonIgnore]
        public bool IsOneShot => string.Equals(Lifecycle, "one_shot", StringComparison.OrdinalIgnoreCase);

        [JsonIgnore]
        public bool IsDurable => !IsOneShot;

        public void EnsureNonNull()
        {
            GrantTags ??= new List<string>();
            TierModifiers ??= new List<EquipmentTierModifierRule>();
            if (MaxDurability <= 0) MaxDurability = IsOneShot ? 1 : 5;
        }
    }

    public class EquipmentTagBonusEntry
    {
        [JsonProperty("display_name_key")]
        public string DisplayNameKey { get; set; } = string.Empty;

        [JsonProperty("liked_price_bonus")]
        public float LikedPriceBonus { get; set; } = 0.10f;

        [JsonProperty("disliked_price_penalty")]
        public float DislikedPricePenalty { get; set; } = -0.10f;

        [JsonProperty("pool_weight")]
        public float PoolWeight { get; set; } = 0.50f;

        [JsonProperty("can_be_liked")]
        public bool CanBeLiked { get; set; } = true;

        [JsonProperty("can_be_disliked")]
        public bool CanBeDisliked { get; set; } = false;
    }
}
