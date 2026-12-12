using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WildeHumanMod.Config
{
    /// <summary>
    /// 外置数值平衡表（严格映射 config/wilde_balance.json，禁止在业务代码中硬编码常数）
    /// </summary>
    public class WildeBalanceConfig
    {
        public const string RelativeConfigPath = "config/wilde_balance.json";
        public const string CurrentSchemaVersion = "1.10.0";

        [JsonProperty("version")]
        public string Version { get; set; } = CurrentSchemaVersion;

        [JsonProperty("status_cause_tips")]
        public Dictionary<string, string> StatusCauseTips { get; set; } = CreateDefaultStatusCauseTips();

        [JsonProperty("employee_use_whitelist")]
        public List<string> EmployeeUseWhitelist { get; set; }

        [JsonProperty("employee_carry_whitelist")]
        public List<string> EmployeeCarryWhitelist { get; set; }

        [JsonProperty("life_support")]
        public LifeSupportBalance LifeSupport { get; set; } = new LifeSupportBalance();

        [JsonProperty("pricing_and_economy")]
        public PricingAndEconomyBalance PricingAndEconomy { get; set; } = new PricingAndEconomyBalance();

        [JsonProperty("consumables_and_drugs")]
        public ConsumablesAndDrugsBalance ConsumablesAndDrugs { get; set; } = new ConsumablesAndDrugsBalance();

        [JsonProperty("satisfaction_and_defection")]
        public SatisfactionAndDefectionBalance SatisfactionAndDefection { get; set; } = new SatisfactionAndDefectionBalance();

        [JsonProperty("reputation_penalties")]
        public ReputationPenaltiesBalance ReputationPenalties { get; set; } = new ReputationPenaltiesBalance();

        [JsonProperty("sentinel_syndrome")]
        public SentinelSyndromeBalance SentinelSyndrome { get; set; } = new SentinelSyndromeBalance();

        [JsonProperty("item_prices")]
        public ItemPricesBalance ItemPrices { get; set; } = new ItemPricesBalance();

        [JsonProperty("operations")]
        public OperationsBalance Operations { get; set; } = new OperationsBalance();

        public static WildeBalanceConfig Current { get; private set; } = CreateDefault();
        public static string LoadedSource { get; private set; } = "DefaultFallback";

        public static WildeBalanceConfig CreateDefault()
        {
            var cfg = new WildeBalanceConfig
            {
                EmployeeUseWhitelist = CreateDefaultEmployeeUseWhitelist(),
                EmployeeCarryWhitelist = CreateDefaultEmployeeCarryWhitelist()
            };
            cfg.EnsureSectionsNonNull();
            return cfg;
        }

        /// <summary>
        /// 零敏感权限加载：优先读取 Mod 专属数据目录（方便玩家调参且更新不覆盖），
        /// 首次运行时自动从 Mod 包内置的 config/wilde_balance.json 同步一份至数据目录。
        /// </summary>
        public static WildeBalanceConfig LoadOrInitialize(string modId)
        {
            try
            {
                string rawJson = WildeConfigFiles.ReadVersioned<WildeBalanceConfig>(
                    modId, RelativeConfigPath, CurrentSchemaVersion, config => config.Version, out var source, MigrateBalance);
                if (source != null) LoadedSource = source;

                if (!string.IsNullOrWhiteSpace(rawJson))
                {
                    var parsed = JsonConvert.DeserializeObject<WildeBalanceConfig>(rawJson);
                    if (parsed != null)
                    {
                        parsed.EnsureSectionsNonNull();
                        Current = parsed;
                        if (WildeModSettings.DebugLogEnabled)
                        {
                            Debug.Log(
                                $"[{ModEntry.ModDisplayName}] 平衡配置加载成功 (version={Current.Version}, source={LoadedSource}, " +
                                $"dorm1WeeklyRent={Current.LifeSupport.DormLv1WeeklyRent}, comfortBonus={Current.PricingAndEconomy.ComfortPriceBonus:P0}, " +
                                $"antiFatiguePrice={Current.ConsumablesAndDrugs.AntiFatigueDrugPrice})。"
                            );
                        }
                        return Current;
                    }
                }

                // 若两处都不存在，将内置标准结构序列化写入数据目录作为兜底
                Current = CreateDefault();
                LoadedSource = "GeneratedDefault";
                WildeConfigFiles.WriteDefault(modId, RelativeConfigPath, Current);
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 未找到外部 {RelativeConfigPath}，已在数据目录自动生成默认 v{Current.Version} 配置。");
            }
            catch (Exception ex)
            {
                Current = CreateDefault();
                LoadedSource = "ErrorFallback";
                Debug.LogError($"[{ModEntry.ModDisplayName}] 读取 {RelativeConfigPath} 失败，已回退默认配置: {ex.Message}");
            }

            return Current;
        }

        private static string MigrateBalance(string json)
        {
            var root = JsonConvert.DeserializeObject<JObject>(json, new JsonSerializerSettings
            {
                FloatParseHandling = FloatParseHandling.Decimal,
                DateParseHandling = DateParseHandling.None
            });
            string version = (string)root?["version"];
            if (version == "1.9.0")
            {
                ReplaceOldDefault(root["life_support"] as JObject, "starter_water_ration_count", 2m, 3m);
                root["version"] = CurrentSchemaVersion;
                return root.ToString(Formatting.Indented);
            }
            if (version != "1.6.0" && version != "1.7.0" && version != "1.8.0") return null;
            var ops = root["operations"] as JObject;
            if (version == "1.6.0" && ops != null)
            {
                // Only replace the complete previous default stock. Preserve custom rows and fields.
                var previous = JArray.FromObject(new[]
                {
                    new PeerMerchantStockEntry { ItemId = "wilde_high_energy_pack", MinCount = 2, MaxCount = 3, Chance = 1f },
                    new PeerMerchantStockEntry { ItemId = "water_ration", MinCount = 2, MaxCount = 3, Chance = 1f },
                    new PeerMerchantStockEntry { ItemId = "wilde_anti_fatigue_drug", MinCount = 3, MaxCount = 3, Chance = 1f },
                    new PeerMerchantStockEntry { ItemId = "wilde_exoskeleton", MinCount = 1, MaxCount = 1, Chance = 1f }
                });
                var reader = new JsonTextReader(new System.IO.StringReader(previous.ToString(Formatting.None)))
                {
                    FloatParseHandling = FloatParseHandling.Decimal
                };
                if (ops["peer_merchant_stock"] == null || JToken.DeepEquals(ops["peer_merchant_stock"], JArray.Load(reader)))
                    ops["peer_merchant_stock"] = JArray.FromObject(OperationsBalance.CreateDefaultPeerMerchantStock());
                ops["peer_merchant_equipment_pool"] ??= JArray.FromObject(OperationsBalance.CreateDefaultPeerMerchantEquipmentPool());
                ops["peer_merchant_equipment_min"] ??= 1;
                ops["peer_merchant_equipment_max"] ??= 2;
            }
            var deathChance = ops?["risk_buyer_daily_death_chance"];
            if (deathChance != null && (deathChance.Type == JTokenType.Integer || deathChance.Type == JTokenType.Float) &&
                deathChance.Value<decimal>() == 0.25m)
                ops["risk_buyer_daily_death_chance"] = 0.01m;
            ApplyPhase2Defaults(root);
            root["version"] = CurrentSchemaVersion;
            return root.ToString(Formatting.Indented);
        }

        private static void ApplyPhase2Defaults(JObject root)
        {
            ReplaceOldDefault(root["life_support"] as JObject, "daily_need_water_ml", 600m, 250m);
            ReplaceOldDefault(root["life_support"] as JObject, "manual_feed_water_ml_per_100_hydration", 3000m, 1250m);
            ReplaceOldDefault(root["life_support"] as JObject, "high_energy_pack_kcal", 10000m, 3000m);
            ReplaceOldDefault(root["life_support"] as JObject, "starter_pack_total_kcal", 30000m, 9000m);
            ReplaceOldDefault(root["life_support"] as JObject, "starter_water_ration_count", 2m, 3m);
            ReplaceOldDefault(root["pricing_and_economy"] as JObject, "unified_human_daily_price", 65m, 75m);
            ReplaceOldDefault(root["consumables_and_drugs"] as JObject, "anti_fatigue_lite_price", 50m, 48m);
            ReplaceOldDefault(root["consumables_and_drugs"] as JObject, "anti_fatigue_reduction_days", 1m, 2m);
            ReplaceOldDefault(root["item_prices"] as JObject, "high_energy_pack", 45m, 65m);
            ReplaceOldDefault(root["operations"] as JObject, "buyer_budget_margin", 1.3m, 1.25m);
            ReplaceOldDefault(root["operations"] as JObject, "recruit_term14_cost_multiplier", 1.55m, 2.65m);
            ReplaceOldDefault(root["operations"] as JObject, "recruit_lifetime_cost_multiplier", 2.6m, 4.6m);
            ReplaceOldDefault(root["operations"] as JObject, "renewal_cost_multiplier_7d", 1.5m, 1m);
            ReplaceOldDefault(root["operations"] as JObject, "renewal_cost_multiplier_14d", 2.5m, 1.75m);
            ReplaceOldDefault(root["operations"] as JObject, "renewal_cost_multiplier_lifetime", 4.5m, 3.2m);

            if (root["employee_use_whitelist"] is JArray usable)
                AddItemId(usable, "wilde_anti_fatigue_lite");
            if (root["operations"]?["peer_merchant_stock"] is JArray stock)
            {
                foreach (var entry in OperationsBalance.CreateDefaultPeerMerchantStock())
                {
                    if (entry.ItemId != "wilde_anti_fatigue_drug" && entry.ItemId != "wilde_anti_fatigue_lite") continue;
                    bool exists = false;
                    foreach (var row in stock)
                        exists |= string.Equals((string)(row as JObject)?["item_id"], entry.ItemId, StringComparison.OrdinalIgnoreCase);
                    if (!exists) stock.Add(JObject.FromObject(entry));
                }
            }
        }

        private static void AddItemId(JArray list, string id)
        {
            foreach (var value in list)
                if (string.Equals((string)value, id, StringComparison.OrdinalIgnoreCase)) return;
            list.Add(id);
        }

        private static void ReplaceOldDefault(JObject section, string key, decimal previous, decimal next)
        {
            var token = section?[key];
            if (token != null && (token.Type == JTokenType.Integer || token.Type == JTokenType.Float) &&
                token.Value<decimal>() == previous)
                section[key] = next;
        }

        private void EnsureSectionsNonNull()
        {
            StatusCauseTips = StatusCauseTips != null && StatusCauseTips.Count > 0
                ? new Dictionary<string, string>(StatusCauseTips, StringComparer.OrdinalIgnoreCase)
                : CreateDefaultStatusCauseTips();
            EmployeeUseWhitelist ??= CreateDefaultEmployeeUseWhitelist();
            EmployeeUseWhitelist.RemoveAll(id => Employees.WildeEmployeeGrowthService.Forbidden(id));
            EmployeeCarryWhitelist ??= new List<string>();
            if (!IsItemInEmployeeCarryWhitelist(Items.WildeItemIds.EvacBeacon))
                EmployeeCarryWhitelist.Add(Items.WildeItemIds.EvacBeacon);
            LifeSupport ??= new LifeSupportBalance();
            if (LifeSupport.DispenserMaxEnergyKcalByLevel == null || LifeSupport.DispenserMaxEnergyKcalByLevel.Length == 0)
            {
                LifeSupport.DispenserMaxEnergyKcalByLevel = new[] { 20000, 80000, 250000, 1000000 };
            }
            if (LifeSupport.DispenserMaxWaterMlByLevel == null || LifeSupport.DispenserMaxWaterMlByLevel.Length == 0)
            {
                LifeSupport.DispenserMaxWaterMlByLevel = new[] { 15000, 60000, 200000, 1000000 };
            }
            PricingAndEconomy ??= new PricingAndEconomyBalance();
            if (PricingAndEconomy.DimensionDailyAdjustments == null || PricingAndEconomy.DimensionDailyAdjustments.Length != 4)
                PricingAndEconomy.DimensionDailyAdjustments = new[] { -10, 0, 20, 40 };
            ConsumablesAndDrugs ??= new ConsumablesAndDrugsBalance();
            SatisfactionAndDefection ??= new SatisfactionAndDefectionBalance();
            ReputationPenalties ??= new ReputationPenaltiesBalance();
            SentinelSyndrome ??= new SentinelSyndromeBalance();
            ItemPrices ??= new ItemPricesBalance();
            Operations ??= new OperationsBalance();
            Operations.BuyerFactionBudgetMultipliers ??= new OperationsBalance().BuyerFactionBudgetMultipliers;
            if (Operations.PeerMerchantStock == null || Operations.PeerMerchantStock.Count == 0)
            {
                Operations.PeerMerchantStock = OperationsBalance.CreateDefaultPeerMerchantStock();
            }
            if (Operations.PeerMerchantEquipmentPool == null)
            {
                Operations.PeerMerchantEquipmentPool = OperationsBalance.CreateDefaultPeerMerchantEquipmentPool();
            }
            if (Operations.PeerMerchantEquipmentMin < 0) Operations.PeerMerchantEquipmentMin = 0;
            if (Operations.PeerMerchantEquipmentMax < Operations.PeerMerchantEquipmentMin)
            {
                Operations.PeerMerchantEquipmentMax = Operations.PeerMerchantEquipmentMin;
            }
            if (SatisfactionAndDefection.StarvationDailySatPenalties == null ||
                SatisfactionAndDefection.StarvationDailySatPenalties.Length == 0)
            {
                SatisfactionAndDefection.StarvationDailySatPenalties = new[] { -5, -10, -20 };
            }
        }

        public bool IsItemInEmployeeUseWhitelist(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId) || EmployeeUseWhitelist == null || EmployeeUseWhitelist.Count == 0)
            {
                return false;
            }
            for (int i = 0; i < EmployeeUseWhitelist.Count; i++)
            {
                if (string.Equals(EmployeeUseWhitelist[i], itemId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public bool IsItemInEmployeeCarryWhitelist(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId) || EmployeeCarryWhitelist == null || EmployeeCarryWhitelist.Count == 0)
            {
                return false;
            }
            for (int i = 0; i < EmployeeCarryWhitelist.Count; i++)
            {
                if (string.Equals(EmployeeCarryWhitelist[i], itemId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static List<string> CreateDefaultEmployeeUseWhitelist() =>
            new List<string>
            {
                "wilde_anti_fatigue_drug",
                "wilde_anti_fatigue_lite",
                "large_purple_injector",
                "bandage_item",
                "hemostatic_bandage_item",
                "topical_bandage_item",
                "salve",
                "blood_bag",
                "toothpaste",
                "toilet_paper",
                "paper_towel",
                "shampoo",
                "box_tampon",
                "skincare_cream"
            };

        public static List<string> CreateDefaultEmployeeCarryWhitelist() =>
            new List<string>
            {
                "wilde_evac_beacon",
                "birth_control_pill",
                "pack_condom"
            };

        public static Dictionary<string, string> CreateDefaultStatusCauseTips() =>
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "overdose", "wilde_tip_cause_overdose" },
                { "insomnia", "wilde_tip_cause_insomnia" },
                { "sentinel", "wilde_tip_cause_sentinel" },
                { "injured", "wilde_tip_cause_injured" },
                { "disease", "wilde_tip_cause_disease" },
                { "body_discomfort", "wilde_tip_cause_body_discomfort" }
            };

        public static string GetStatusCauseTipKey(string statusKey, string fallbackKey)
        {
            if (string.IsNullOrWhiteSpace(statusKey)) return fallbackKey;
            var map = Current?.StatusCauseTips;
            if (map != null && map.TryGetValue(statusKey.Trim(), out var key) && !string.IsNullOrWhiteSpace(key))
            {
                return key.Trim();
            }
            return fallbackKey;
        }
    }

    public class LifeSupportBalance
    {
        [JsonProperty("food_fallback_kcal")]
        public int FoodFallbackKcal { get; set; } = 200;

        [JsonProperty("dispenser_hopper_base_width")]
        public int DispenserHopperBaseWidth { get; set; } = 5;

        [JsonProperty("dispenser_hopper_base_height")]
        public int DispenserHopperBaseHeight { get; set; } = 4;

        [JsonProperty("dispenser_hopper_cells_per_level")]
        public int DispenserHopperCellsPerLevel { get; set; } = 1;

        [JsonProperty("daily_need_kcal")]
        public int DailyNeedKcal { get; set; } = 800;

        [JsonProperty("daily_need_water_ml")]
        public int DailyNeedWaterMl { get; set; } = 250;

        [JsonProperty("dispenser_daily_power_cost")]
        public int DispenserDailyPowerCost { get; set; } = 3;

        [JsonProperty("hunger_thirst_discomfort_threshold_pct")]
        public int HungerThirstDiscomfortThresholdPct { get; set; } = 30;

        [JsonProperty("dispenser_max_upgrade_level")]
        public int DispenserMaxUpgradeLevel { get; set; } = 3;

        [JsonProperty("dispenser_upgrade_parts_by_level")]
        public int[] DispenserUpgradePartsByLevel { get; set; } = new[] { 3, 5, 12 };

        [JsonProperty("dispenser_max_energy_kcal_by_level")]
        public int[] DispenserMaxEnergyKcalByLevel { get; set; } = new[] { 20000, 80000, 250000, 1000000 };

        [JsonProperty("dispenser_max_water_ml_by_level")]
        public int[] DispenserMaxWaterMlByLevel { get; set; } = new[] { 15000, 60000, 200000, 1000000 };

        [JsonProperty("manual_feed_kcal_per_100_hunger")]
        public int ManualFeedKcalPer100Hunger { get; set; } = 4000;

        [JsonProperty("manual_feed_water_ml_per_100_hydration")]
        public int ManualFeedWaterMlPer100Hydration { get; set; } = 1250;

        [JsonProperty("manual_feed_power_kj_per_person_day")]
        public float ManualFeedPowerKjPerPersonDay { get; set; } = 1.0f;

        [JsonProperty("high_energy_pack_kcal")]
        public int HighEnergyPackKcal { get; set; } = 3000;

        [JsonProperty("starter_pack_total_kcal")]
        public int StarterPackTotalKcal { get; set; } = 9000;

        [JsonProperty("starter_battery_charge_kj")]
        public int StarterBatteryChargeKj { get; set; } = 50;

        [JsonProperty("starter_water_ration_count")]
        public int StarterWaterRationCount { get; set; } = 3;

        [JsonProperty("hunger_drop_per_unfed_day")]
        public int HungerDropPerUnfedDay { get; set; } = 15;

        [JsonProperty("hydration_drop_per_unwatered_day")]
        public int HydrationDropPerUnwateredDay { get; set; } = 25;

        [JsonProperty("dorm_lv1_capacity")]
        public int DormLv1Capacity { get; set; } = 10;

        [JsonProperty("dorm_lv1_weekly_rent")]
        public int DormLv1WeeklyRent { get; set; } = 15;

        [JsonProperty("dorm_lv2_additional_capacity")]
        public int DormLv2AdditionalCapacity { get; set; } = 10;

        [JsonProperty("dorm_lv2_additional_weekly_rent")]
        public int DormLv2AdditionalWeeklyRent { get; set; } = 35;

        [JsonProperty("dorm_lv3_unlimited_capacity")]
        public bool DormLv3UnlimitedCapacity { get; set; } = true;

        [JsonProperty("bed_allocation_counts_deployed")]
        public bool BedAllocationCountsDeployed { get; set; } = true;

        [JsonProperty("no_bed_insomnia_trigger_days")]
        public int NoBedInsomniaTriggerDays { get; set; } = 3;

        [JsonProperty("no_bed_insomnia_daily_chance")]
        public float NoBedInsomniaDailyChance { get; set; } = 0.35f;

        [JsonProperty("insomnia_price_penalty")]
        public float InsomniaPricePenalty { get; set; } = -0.30f;

        [JsonProperty("bad_water_satisfaction_penalty")]
        public int BadWaterSatisfactionPenalty { get; set; } = 10;

        [JsonProperty("sewage_satisfaction_penalty")]
        public int SewageSatisfactionPenalty { get; set; } = 15;

        [JsonProperty("bad_water_discomfort_days")]
        public int BadWaterDiscomfortDays { get; set; } = 1;

        [JsonProperty("sewage_discomfort_days")]
        public int SewageDiscomfortDays { get; set; } = 2;

        [JsonProperty("body_discomfort_price_penalty")]
        public float BodyDiscomfortPricePenalty { get; set; } = -0.15f;
    }

    public class PricingAndEconomyBalance
    {
        [JsonProperty("minimum_human_daily_price")]
        public int MinimumHumanDailyPrice { get; set; } = 30;

        [JsonProperty("dimension_daily_adjustments")]
        public int[] DimensionDailyAdjustments { get; set; } = new[] { -10, 0, 20, 40 };

        [JsonProperty("cozy_contract_multiplier")]
        public float CozyContractMultiplier { get; set; } = 0.85f;

        [JsonProperty("normal_contract_multiplier")]
        public float NormalContractMultiplier { get; set; } = 1.0f;

        [JsonProperty("hard_contract_multiplier")]
        public float HardContractMultiplier { get; set; } = 1.05f;

        [JsonProperty("challenge_contract_multiplier")]
        public float ChallengeContractMultiplier { get; set; } = 1.1f;

        [JsonProperty("unified_human_daily_price")]
        public int UnifiedHumanDailyPrice { get; set; } = 75;

        [JsonProperty("base_daily_price_normal_min")]
        public int BaseDailyPriceNormalMin { get; set; } = 65;

        [JsonProperty("base_daily_price_normal_max")]
        public int BaseDailyPriceNormalMax { get; set; } = 65;

        [JsonProperty("base_daily_price_premium_min")]
        public int BaseDailyPricePremiumMin { get; set; } = 65;

        [JsonProperty("base_daily_price_premium_max")]
        public int BaseDailyPricePremiumMax { get; set; } = 65;

        [JsonProperty("sanye_base_daily_price")]
        public int SanyeBaseDailyPrice { get; set; } = 65;

        [JsonProperty("recruitment_cost_daily_price_multiplier_min")]
        public float RecruitmentCostDailyPriceMultiplierMin { get; set; } = 2.0f;

        [JsonProperty("recruitment_cost_daily_price_multiplier_max")]
        public float RecruitmentCostDailyPriceMultiplierMax { get; set; } = 3.0f;

        [JsonProperty("flaw_tag_recruit_cost_multiplier")]
        public float FlawTagRecruitCostMultiplier { get; set; } = 0.85f;

        [JsonProperty("liked_tag_price_bonus")]
        public float LikedTagPriceBonus { get; set; } = 0.20f;

        [JsonProperty("disliked_tag_price_penalty")]
        public float DislikedTagPricePenalty { get; set; } = -0.25f;

        [JsonProperty("virgin_tag_first_day_bonus")]
        public float VirginTagFirstDayBonus { get; set; } = 1.00f;

        [JsonProperty("virgin_bonus_first_day_only")]
        public bool VirginBonusFirstDayOnly { get; set; } = true;

        [JsonProperty("comfort_price_bonus")]
        public float ComfortPriceBonus { get; set; } = 0.20f;

        [JsonProperty("mild_hunger_or_thirst_price_penalty")]
        public float MildHungerOrThirstPricePenalty { get; set; } = -0.15f;

        [JsonProperty("sentinel_overdue_price_penalty")]
        public float SentinelOverduePricePenalty { get; set; } = -0.15f;

        [JsonProperty("min_price_multiplier")]
        public float MinPriceMultiplier { get; set; } = 0.25f;

        [JsonProperty("corpse_recycle_price_min")]
        public int CorpseRecyclePriceMin { get; set; } = 30;

        [JsonProperty("corpse_recycle_price_max")]
        public int CorpseRecyclePriceMax { get; set; } = 45;
    }

    public class ConsumablesAndDrugsBalance
    {
        [JsonProperty("anti_fatigue_minimum_purity")]
        public int AntiFatigueMinimumPurity { get; set; } = 60;

        [JsonProperty("anti_fatigue_lite_success_chance")]
        public float AntiFatigueLiteSuccessChance { get; set; } = 0.75f;

        [JsonProperty("anti_fatigue_lite_reduction_days")]
        public int AntiFatigueLiteReductionDays { get; set; } = 1;

        [JsonProperty("anti_fatigue_lite_regular_stock_chance")]
        public float AntiFatigueLiteRegularStockChance { get; set; } = 0.35f;

        [JsonProperty("anti_fatigue_drug_price")]
        public int AntiFatigueDrugPrice { get; set; } = 120;

        [JsonProperty("anti_fatigue_lite_price")]
        public int AntiFatigueLitePrice { get; set; } = 48;

        [JsonProperty("anti_fatigue_reduction_days")]
        public int AntiFatigueReductionDays { get; set; } = 2;

        [JsonProperty("anti_fatigue_max_doses_per_cycle")]
        public int AntiFatigueMaxDosesPerCycle { get; set; } = 1;

        [JsonProperty("anti_fatigue_overdose_triggers_injury")]
        public bool AntiFatigueOverdoseTriggersInjury { get; set; } = true;

        [JsonProperty("fake_blood_price")]
        public int FakeBloodPrice { get; set; } = 70;

        [JsonProperty("fake_breast_price")]
        public int FakeBreastPrice { get; set; } = 50;
    }

    public class SatisfactionAndDefectionBalance
    {
        [JsonProperty("initial_satisfaction_normal")]
        public int InitialSatisfactionNormal { get; set; } = 60;

        [JsonProperty("initial_satisfaction_sanye")]
        public int InitialSatisfactionSanye { get; set; } = 70;

        [JsonProperty("comfort_min_satisfaction")]
        public int ComfortMinSatisfaction { get; set; } = 80;

        [JsonProperty("defection_threshold")]
        public int DefectionThreshold { get; set; } = 30;

        [JsonProperty("starvation_satisfaction_cap")]
        public int StarvationSatisfactionCap { get; set; } = 60;

        [JsonProperty("daily_natural_sat_regen")]
        public int DailyNaturalSatRegen { get; set; } = 2;

        [JsonProperty("basic_care_item_sat_gain")]
        public int BasicCareItemSatGain { get; set; } = 4;

        [JsonProperty("luxury_item_sat_gain")]
        public int LuxuryItemSatGain { get; set; } = 12;

        [JsonProperty("care_item_max_uses_per_day")]
        public int CareItemMaxUsesPerDay { get; set; } = 1;

        [JsonProperty("no_bed_daily_sat_penalty")]
        public int NoBedDailySatPenalty { get; set; } = -2;

        [JsonProperty("starvation_daily_sat_penalties")]
        public int[] StarvationDailySatPenalties { get; set; } = new[] { -5, -10, -20 };

        [JsonProperty("defection_daily_chance_tier_20_to_29")]
        public float DefectionDailyChanceTier20To29 { get; set; } = 0.05f;

        [JsonProperty("defection_daily_chance_tier_10_to_19")]
        public float DefectionDailyChanceTier10To19 { get; set; } = 0.15f;

        [JsonProperty("defection_daily_chance_tier_1_to_9")]
        public float DefectionDailyChanceTier1To9 { get; set; } = 0.35f;

        [JsonProperty("sanye_relic_defection_reduction")]
        public float SanyeRelicDefectionReduction { get; set; } = 0.01f;
    }

    public class ReputationPenaltiesBalance
    {
        [JsonProperty("early_dismiss_min")]
        public int EarlyDismissMin { get; set; } = 10;

        [JsonProperty("early_dismiss_max")]
        public int EarlyDismissMax { get; set; } = 20;

        [JsonProperty("early_dismiss_contract_scale_days")]
        public int EarlyDismissContractScaleDays { get; set; } = 14;

        [JsonProperty("in_store_defection")]
        public int InStoreDefection { get; set; } = 15;

        [JsonProperty("deployed_defection")]
        public int DeployedDefection { get; set; } = 20;

        [JsonProperty("neglect_death_in_store")]
        public int NeglectDeathInStore { get; set; } = 20;
    }

    public class SentinelSyndromeBalance
    {
        [JsonProperty("daily_irreversible_damage")]
        public float DailyIrreversibleDamage { get; set; } = 15.0f;

        [JsonProperty("lethal_damage_threshold")]
        public float LethalDamageThreshold { get; set; } = 100.0f;

        [JsonProperty("safe_period_days")]
        public int SafePeriodDays { get; set; } = 7;

        [JsonProperty("max_safe_period_days")]
        public int MaxSafePeriodDays { get; set; } = 14;
    }

    public class ItemPricesBalance
    {
        [JsonProperty("color_sign")]
        public int ColorSign { get; set; } = 80;

        [JsonProperty("starter_storage")]
        public int StarterStorage { get; set; } = 120;

        [JsonProperty("nutrient_dispenser")]
        public int NutrientDispenser { get; set; } = 260;

        [JsonProperty("employee_manual")]
        public int EmployeeManual { get; set; } = 10;

        [JsonProperty("high_energy_pack")]
        public int HighEnergyPack { get; set; } = 65;
    }

    public class OperationsBalance
    {
        [JsonProperty("buyer_budget_minimum")]
        public int BuyerBudgetMinimum { get; set; } = 100;

        [JsonProperty("buyer_median_salary_weight")]
        public float BuyerMedianSalaryWeight { get; set; } = 1.15f;

        [JsonProperty("buyer_top_salary_weight")]
        public float BuyerTopSalaryWeight { get; set; } = 1.15f;

        [JsonProperty("buyer_lower_top_salary_weight")]
        public float BuyerLowerTopSalaryWeight { get; set; } = 0.95f;

        [JsonProperty("buyer_faction_budget_multipliers")]
        public Dictionary<string, float> BuyerFactionBudgetMultipliers { get; set; } = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            ["FACTION_LOWER_LEVEL"] = 1.15f,
            ["FACTION_BLACK_MARKET"] = 1.4f,
            ["FACTION_UPPER_LEVEL"] = 1.75f,
            ["FACTION_REVOLUTION"] = 1.4f,
        };

        [JsonProperty("recruit_term7_cost_multiplier")]
        public float RecruitTerm7CostMultiplier { get; set; } = 1.55f;

        [JsonProperty("recruit_min_bargain_factor")]
        public float RecruitMinBargainFactor { get; set; } = 0.82f;

        [JsonProperty("renewal_current_daily_share")]
        public float RenewalCurrentDailyShare { get; set; } = 0.5f;

        [JsonProperty("fatigue_short_order_days")]
        public int FatigueShortOrderDays { get; set; } = 1;

        [JsonProperty("fatigue_long_order_days")]
        public int FatigueLongOrderDays { get; set; } = 2;

        [JsonProperty("fatigue_physique_threshold")]
        public int FatiguePhysiqueThreshold { get; set; } = 71;

        [JsonProperty("fatigue_physique_discount")]
        public int FatiguePhysiqueDiscount { get; set; } = 1;

        [JsonProperty("batch_return_max_containers")]
        public int BatchReturnMaxContainers { get; set; } = 3;

        [JsonProperty("batch_return_max_representatives")]
        public int BatchReturnMaxRepresentatives { get; set; } = 3;

        [JsonProperty("deployment_buyers_per_day_min")]
        public int DeploymentBuyersPerDayMin { get; set; } = 1;

        [JsonProperty("deployment_buyers_per_day_max")]
        public int DeploymentBuyersPerDayMax { get; set; } = 2;

        [JsonProperty("recruit_candidate_daily_chance")]
        public float RecruitCandidateDailyChance { get; set; } = 0.65f;

        [JsonProperty("sign_solicit_daily_chance")]
        public float SignSolicitDailyChance { get; set; } = 1.0f;

        [JsonProperty("sign_solicit_buyers_count")]
        public int SignSolicitBuyersCount { get; set; } = 1;

        [JsonProperty("sign_recruit_daily_chance")]
        public float SignRecruitDailyChance { get; set; } = 1.0f;

        [JsonProperty("sign_recruit_candidates_count")]
        public int SignRecruitCandidatesCount { get; set; } = 1;

        [JsonProperty("peer_merchant_weekday")]
        public int PeerMerchantWeekday { get; set; } = 1;

        [JsonProperty("peer_merchant_daily_chance_on_weekday")]
        public float PeerMerchantDailyChanceOnWeekday { get; set; } = 1.0f;

        [JsonProperty("peer_merchant_stock", ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<PeerMerchantStockEntry> PeerMerchantStock { get; set; } = CreateDefaultPeerMerchantStock();

        [JsonProperty("peer_merchant_equipment_min")]
        public int PeerMerchantEquipmentMin { get; set; } = 1;

        [JsonProperty("peer_merchant_equipment_max")]
        public int PeerMerchantEquipmentMax { get; set; } = 2;

        [JsonProperty("peer_merchant_equipment_pool", ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<string> PeerMerchantEquipmentPool { get; set; } = CreateDefaultPeerMerchantEquipmentPool();

        [JsonProperty("barter_contract_chance")]
        public float BarterContractChance { get; set; } = 1.0f;

        [JsonProperty("barter_contract_days")]
        public int BarterContractDays { get; set; } = 7;

        [JsonProperty("barter_contract_initial_satisfaction")]
        public int BarterContractInitialSatisfaction { get; set; } = 45;

        [JsonProperty("barter_contract_initial_hunger")]
        public int BarterContractInitialHunger { get; set; } = 55;

        [JsonProperty("barter_contract_initial_hydration")]
        public int BarterContractInitialHydration { get; set; } = 55;

        public static List<PeerMerchantStockEntry> CreateDefaultPeerMerchantStock()
        {
            return new List<PeerMerchantStockEntry>
            {
                new PeerMerchantStockEntry
                {
                    ItemId = "wilde_high_energy_pack",
                    MinCount = 2,
                    MaxCount = 2,
                    Chance = 1.0f
                },
                new PeerMerchantStockEntry
                {
                    ItemId = "water_ration",
                    MinCount = 3,
                    MaxCount = 3,
                    Chance = 1.0f
                },
                new PeerMerchantStockEntry
                {
                    ItemId = "wilde_anti_fatigue_drug",
                    MinCount = 1,
                    MaxCount = 1,
                    Chance = 1.0f
                },
                new PeerMerchantStockEntry
                {
                    ItemId = "wilde_anti_fatigue_lite",
                    MinCount = 1,
                    MaxCount = 2,
                    Chance = 1.0f
                }
            };
        }

        public static List<string> CreateDefaultPeerMerchantEquipmentPool()
        {
            return new List<string>
            {
                "wilde_exoskeleton",
                "wilde_disguise_sticker",
                "wilde_head_beautifier",
                "wilde_posture_corrector",
                "wilde_teleprompter_goggles"
            };
        }

        [JsonProperty("buyer_requested_days_min")]
        public int BuyerRequestedDaysMin { get; set; } = 1;

        [JsonProperty("buyer_requested_days_max")]
        public int BuyerRequestedDaysMax { get; set; } = 3;

        [JsonProperty("buyer_max_employees_per_order")]
        public int BuyerMaxEmployeesPerOrder { get; set; } = 1;

        [JsonProperty("buyer_budget_margin")]
        public float BuyerBudgetMargin { get; set; } = 1.25f;

        [JsonProperty("buyer_risk_chance")]
        public float BuyerRiskChance { get; set; } = 0.08f;

        [JsonProperty("buyer_risk_by_reputation")]
        public BuyerRiskCurve BuyerRiskByReputation { get; set; } = new BuyerRiskCurve();

        [JsonProperty("risk_buyer_daily_death_chance")]
        public float RiskBuyerDailyDeathChance { get; set; } = 0.01f;

        [JsonProperty("forgery_exposure_chance")]
        public float ForgeryExposureChance { get; set; } = 0.35f;

        [JsonProperty("forgery_exposure_reputation_penalty")]
        public int ForgeryExposureReputationPenalty { get; set; } = 10;

        [JsonProperty("toy_damage_chance")]
        public float ToyDamageChance { get; set; } = 0.30f;

        [JsonProperty("recruit_term14_chance")]
        public float RecruitTerm14Chance { get; set; } = 0.40f;

        [JsonProperty("recruit_lifetime_chance")]
        public float RecruitLifetimeChance { get; set; } = 0.25f;

        [JsonProperty("recruit_term14_cost_multiplier")]
        public float RecruitTerm14CostMultiplier { get; set; } = 2.65f;

        [JsonProperty("recruit_lifetime_cost_multiplier")]
        public float RecruitLifetimeCostMultiplier { get; set; } = 4.6f;

        [JsonProperty("recruit_second_tag_chance")]
        public float RecruitSecondTagChance { get; set; } = 0.55f;

        [JsonProperty("recruit_pitch_second_chance")]
        public float RecruitPitchSecondChance { get; set; } = 0.40f;

        [JsonProperty("recruit_closer_chance")]
        public float RecruitCloserChance { get; set; } = 0.40f;

        [JsonProperty("recruit_origin_scav_weight")]
        public float RecruitOriginScavWeight { get; set; } = 30f;

        [JsonProperty("recruit_origin_lower_weight")]
        public float RecruitOriginLowerWeight { get; set; } = 40f;

        [JsonProperty("recruit_origin_miner_weight")]
        public float RecruitOriginMinerWeight { get; set; } = 15f;

        [JsonProperty("recruit_origin_courier_weight")]
        public float RecruitOriginCourierWeight { get; set; } = 15f;

        [JsonProperty("renewal_cost_multiplier_7d")]
        public float RenewalCostMultiplier7d { get; set; } = 1f;

        [JsonProperty("renewal_cost_multiplier_14d")]
        public float RenewalCostMultiplier14d { get; set; } = 1.75f;

        [JsonProperty("renewal_cost_multiplier_lifetime")]
        public float RenewalCostMultiplierLifetime { get; set; } = 3.2f;

        [JsonProperty("tip_lower_faction_min")]
        public int TipLowerFactionMin { get; set; } = 2;

        [JsonProperty("tip_lower_faction_max")]
        public int TipLowerFactionMax { get; set; } = 8;

        [JsonProperty("tip_black_market_min")]
        public int TipBlackMarketMin { get; set; } = 8;

        [JsonProperty("tip_black_market_max")]
        public int TipBlackMarketMax { get; set; } = 20;

        [JsonProperty("tip_upper_faction_min")]
        public int TipUpperFactionMin { get; set; } = 18;

        [JsonProperty("tip_upper_faction_max")]
        public int TipUpperFactionMax { get; set; } = 40;

        /// <summary>
        /// 雇主槽位拼凑引擎：无 Persona 开场时触发 Tag×阵营场景首句的概率（默认 0.80）
        /// </summary>
        [JsonProperty("buyer_opener_chance_default")]
        public float BuyerOpenerChanceDefault { get; set; } = 0.80f;

        /// <summary>
        /// 雇主槽位拼凑引擎：已触发 Persona 开场时叠加 Tag×阵营场景首句的概率（默认 0.60，防双开场过长）
        /// </summary>
        [JsonProperty("buyer_opener_chance_with_persona")]
        public float BuyerOpenerChanceWithPersona { get; set; } = 0.60f;

        [JsonProperty("multi_condition_chance_t2")]
        public float MultiConditionChanceT2 { get; set; } = 0.60f;

        [JsonProperty("multi_condition_chance_t3")]
        public float MultiConditionChanceT3 { get; set; } = 0.50f;

        [JsonProperty("ministry3_high_tier_weight_multiplier")]
        public float Ministry3HighTierWeightMultiplier { get; set; } = 1.5f;

        [JsonProperty("max_conditions_per_order")]
        public int MaxConditionsPerOrder { get; set; } = 3;
    }

    public class PeerMerchantStockEntry
    {
        [JsonProperty("item_id")]
        public string ItemId { get; set; } = string.Empty;

        [JsonProperty("min_count")]
        public int MinCount { get; set; } = 1;

        [JsonProperty("max_count")]
        public int MaxCount { get; set; } = 1;

        [JsonProperty("chance")]
        public float Chance { get; set; } = 1.0f;
    }
}
