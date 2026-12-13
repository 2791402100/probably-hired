using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace WildeHumanMod.Data
{
    /// <summary>
    /// 随游戏存档隔离保存的王尔德人力管理系统根状态
    /// </summary>
    public class WildeSaveState
    {
        [JsonProperty("active_market_event_id")]
        public string ActiveMarketEventId { get; set; } = "";
        [JsonProperty("market_event_days_remaining")]
        public int MarketEventDaysRemaining { get; set; }
        [JsonProperty("market_event_cooldown_days")]
        public int MarketEventCooldownDays { get; set; }

        [JsonProperty("schema_version")]
        public int SchemaVersion { get; set; } = 2;

        /// <summary>
        /// 文化部人脉 1 总开关是否已解锁（未解锁前对原版生态零侵入）
        /// </summary>
        [JsonProperty("is_system_unlocked")]
        public bool IsSystemUnlocked { get; set; }

        [JsonProperty("starter_pack_granted")]
        public bool StarterPackGranted { get; set; }

        [JsonProperty("cultivation_guide_delivered")]
        public bool CultivationGuideDelivered { get; set; }

        // The native customer queue is rebuilt on load. Only completed adoption is persistent.
        [JsonIgnore]
        public int SanyeQueuedDay { get; set; }

        // Zero means the invitation was declined. Missing in older saves means the first Tuesday.
        [JsonProperty("sanye_next_visit_day")]
        public int SanyeNextVisitDay { get; set; } = 2;

        [JsonProperty("sanye_has_met")]
        public bool SanyeHasMet { get; set; }

        [JsonProperty("sanye_spawned")]
        public bool SanyeSpawned { get; set; }

        [JsonProperty("sanye_relic_dropped")]
        public bool SanyeRelicDropped { get; set; }

        [JsonProperty("pending_sanye_relic_delivery")]
        public bool PendingSanyeRelicDelivery { get; set; }

        [JsonProperty("sanye_relic_delivery_healed")]
        public bool SanyeRelicDeliveryHealed { get; set; }

        /// <summary>
        /// 员工手册唯一顺位表（存放 employee_id，外派员工保留原位）
        /// </summary>
        [JsonProperty("priority_list")]
        public List<string> PriorityList { get; set; } = new List<string>();

        /// <summary>
        /// 全体员工容器持久化实体表（Key = employee_id）
        /// </summary>
        [JsonProperty("employees")]
        public Dictionary<string, EmployeeContainerData> Employees { get; set; } = new Dictionary<string, EmployeeContainerData>();

        /// <summary>
        /// 外派在途注册表（DeploymentRegistry）
        /// </summary>
        [JsonProperty("deployments")]
        public List<DeploymentRecord> Deployments { get; set; } = new List<DeploymentRecord>();

        /// <summary>
        /// 明日队首归还待办队列（employee_id）
        /// </summary>
        [JsonProperty("pending_returns")]
        public List<string> PendingReturns { get; set; } = new List<string>();

        [JsonProperty("pending_unit_dispatch_returns")]
        public Dictionary<string, DeploymentRecord> PendingUnitDispatchReturns { get; set; } =
            new Dictionary<string, DeploymentRecord>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 明日队尾续约待办队列（employee_id）
        /// </summary>
        [JsonProperty("pending_renewals")]
        public List<string> PendingRenewals { get; set; } = new List<string>();

        /// <summary>
        /// 集中维生供能网络当前能源（kcal）与饮水（mL）缓冲池
        /// </summary>
        [JsonProperty("life_support_energy_kcal")]
        public float LifeSupportEnergyKcal { get; set; }

        [JsonProperty("life_support_water_ml")]
        public int LifeSupportWaterMl { get; set; }

        [JsonProperty("life_support_water_batches")]
        public List<WaterBufferBatch> LifeSupportWaterBatches { get; set; } = new List<WaterBufferBatch>();

        /// <summary>
        /// 已完成跨日疲惫/护理重置结算的入睡日编号（在 SaveGame 落盘前执行，防止同夜重复扣减）
        /// </summary>
        [JsonProperty("last_morning_refresh_sleep_day")]
        public int LastMorningRefreshSleepDay { get; set; } = -1;

        [JsonProperty("last_nightly_pipeline_day")]
        public int LastNightlyPipelineDay { get; set; } = -1;

        public void EnsureCollectionsNonNull()
        {
            PriorityList ??= new List<string>();
            Employees ??= new Dictionary<string, EmployeeContainerData>();
            Deployments ??= new List<DeploymentRecord>();
            PendingReturns ??= new List<string>();
            PendingUnitDispatchReturns ??= new Dictionary<string, DeploymentRecord>(StringComparer.OrdinalIgnoreCase);
            PendingRenewals ??= new List<string>();
            LifeSupportWaterBatches ??= new List<WaterBufferBatch>();
        }
    }

    public class WaterBufferBatch
    {
        [JsonProperty("ml")]
        public int VolumeMl { get; set; }

        [JsonProperty("purity")]
        public int Purity { get; set; } = -1;
    }

    /// <summary>
    /// 员工容器实体（EmployeeContainer），字段与 DESIGN.md v1.1 完全对齐
    /// </summary>
    public class EmployeeContainerData
    {
        [JsonProperty("employee_id")]
        public string EmployeeId { get; set; } = string.Empty;

        [JsonProperty("display_name")]
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>
        /// 员工头像键名（默认分配原版 SpriteDict NPC 头像，支持未来替换为自定义立绘）
        /// </summary>
        [JsonProperty("portrait_key")]
        public string PortraitKey { get; set; } = string.Empty;

        [JsonProperty("cargo_category")]
        public CargoCategory CargoCategory { get; set; } = CargoCategory.Human;

        /// <summary>
        /// 单位大类 ID（默认 "human"，由 IUnitRegistry 注册与路由）
        /// </summary>
        [JsonProperty("unit_type_id")]
        public string UnitTypeId { get; set; } = "human";

        /// <summary>
        /// 注册该单位类型的来源 Mod ID（用于卸载子 Mod 时孤儿降级与清理）
        /// </summary>
        [JsonProperty("source_mod_id")]
        public string SourceModId { get; set; } = "wilde_human_mod";

        /// <summary>
        /// 单位底薪倍率（四段式计价第 2 段，人类统一 1.0f）
        /// </summary>
        [JsonProperty("unit_price_multiplier")]
        public float UnitPriceMultiplier { get; set; } = 1.0f;

        /// <summary>
        /// 是否脱离人类宿舍床位限制（由单位类型或子 Mod 声明）
        /// </summary>
        [JsonProperty("bypass_bed_limit")]
        public bool BypassBedLimit { get; set; }

        /// <summary>
        /// 供 L2/L3 子 Mod 持久化各自专属属性的隔离扩展字典
        /// </summary>
        [JsonProperty("extension_data")]
        public Dictionary<string, string> ExtensionData { get; set; } = new Dictionary<string, string>();

        [JsonProperty("appearance_base_price")]
        public int AppearanceBasePrice { get; set; } = 65;

        [JsonProperty("entry_daily_price")]
        public int EntryDailyPrice { get; set; }

        [JsonProperty("tags")]
        public List<string> Tags { get; set; } = new List<string>();

        /// <summary>
        /// 剩余契约天数（-1 代表终身/无限期合同）
        /// </summary>
        [JsonProperty("contract_days_remaining")]
        public int ContractDaysRemaining { get; set; } = 7;

        [JsonProperty("is_never_defect")]
        public bool IsNeverDefect { get; set; }

        [JsonProperty("satisfaction")]
        public int Satisfaction { get; set; } = 60;

        [JsonProperty("hunger_value")]
        public int HungerValue { get; set; } = 100;

        [JsonProperty("hydration_value")]
        public int HydrationValue { get; set; } = 100;

        [JsonProperty("consecutive_no_food_days")]
        public int ConsecutiveNoFoodDays { get; set; }

        [JsonProperty("consecutive_no_water_days")]
        public int ConsecutiveNoWaterDays { get; set; }

        [JsonProperty("consecutive_no_bed_days")]
        public int ConsecutiveNoBedDays { get; set; }

        [JsonProperty("fatigue_days_remaining")]
        public int FatigueDaysRemaining { get; set; }

        /// <summary>
        /// v1.1 绿字舒适判定：昨日是否处于无疲惫状态且在店内完整休养了 1 天
        /// </summary>
        [JsonProperty("rested_without_fatigue_yesterday")]
        public bool RestedWithoutFatigueYesterday { get; set; }

        /// <summary>
        /// v1.1 清疲惫药防永动机计数：当前外派冷却周期内已服用的剂量
        /// </summary>
        [JsonProperty("anti_fatigue_doses_this_cycle")]
        public int AntiFatigueDosesThisCycle { get; set; }

        /// <summary>
        /// 今日已使用的护理/日用品次数（防廉价日用品刷满意度，每日清晨归零）
        /// </summary>
        [JsonProperty("last_cultivation_day")]
        public int LastCultivationDay { get; set; } = -1;

        [JsonProperty("care_items_used_today")]
        public int CareItemsUsedToday { get; set; }

        /// <summary>
        /// v1.1 连续缺宿 3 天起概率触发的失眠/体虚（普通级红字，顾客压价 -30%）
        /// </summary>
        [JsonProperty("has_insomnia_debuff")]
        public bool HasInsomniaDebuff { get; set; }

        /// <summary>
        /// v1.1 连吃第 2 瓶清疲惫药触发的药物过量/内伤（重度红字，100% 拒单）
        /// </summary>
        [JsonProperty("has_drug_overdose_injury")]
        public bool HasDrugOverdoseInjury { get; set; }

        [JsonProperty("health_conditions")]
        public List<HealthConditionType> HealthConditions { get; set; } = new List<HealthConditionType>();

        [JsonProperty("has_sentinel_syndrome")]
        public bool HasSentinelSyndrome { get; set; }

        [JsonProperty("sentinel_safe_days_remaining")]
        public int SentinelSafeDaysRemaining { get; set; }

        [JsonProperty("sentinel_irreversible_damage")]
        public float SentinelIrreversibleDamage { get; set; }

        [JsonProperty("visual_tier")]
        public EmployeeVisualTier VisualTier { get; set; } = EmployeeVisualTier.Black_Normal;

        [JsonProperty("is_deployed")]
        public bool IsDeployed { get; set; }

        /// <summary>
        /// 最近一次外派的雇主阵营（用于次日归还代表按原雇主阵营口吻交接）
        /// </summary>
        [JsonProperty("last_deployment_faction")]
        public string LastDeploymentFaction { get; set; } = string.Empty;

        [JsonProperty("pending_return_tip")]
        public int PendingReturnTip { get; set; }

        /// <summary>
        /// 统一底层自由网格快照（人脉 1/2/3 通过掩码控制可用格，升级无损）
        /// </summary>
        [JsonProperty("internal_grid_items")]
        public List<InternalSlotItemSnapshot> InternalGridItems { get; set; } = new List<InternalSlotItemSnapshot>();
    }

    /// <summary>
    /// 容器内部格子物品快照
    /// </summary>
    public class InternalSlotItemSnapshot
    {
        [JsonProperty("item_id")]
        public string ItemId { get; set; } = string.Empty;

        [JsonProperty("grid_x")]
        public int GridX { get; set; }

        [JsonProperty("grid_y")]
        public int GridY { get; set; }

        [JsonProperty("stack_count")]
        public int StackCount { get; set; } = 1;

        [JsonProperty("extra_tags")]
        public List<string> ExtraTags { get; set; } = new List<string>();

        [JsonProperty("equip_slot")]
        public string EquipSlot { get; set; } = string.Empty;

        [JsonProperty("equipment_durability")]
        public int EquipmentDurability { get; set; } = -1;
    }

    /// <summary>
    /// 外派在途注册表记录（DeploymentRegistry）
    /// </summary>
    public class DeploymentRecord
    {
        [JsonProperty("matched_dimension_ids")]
        public List<string> MatchedDimensionIds { get; set; } = new List<string>();

        [JsonProperty("deployment_id")]
        public string DeploymentId { get; set; } = string.Empty;

        [JsonProperty("employee_id")]
        public string EmployeeId { get; set; } = string.Empty;

        [JsonProperty("container_snapshot_json")]
        public string ContainerSnapshotJson { get; set; } = string.Empty;

        [JsonProperty("unit_dispatch_payload")]
        public string UnitDispatchPayload { get; set; } = string.Empty;

        [JsonProperty("last_unit_dispatch_night")]
        public int LastUnitDispatchNight { get; set; } = -1;

        [JsonProperty("days_total")]
        public int DaysTotal { get; set; }

        [JsonProperty("days_remaining")]
        public int DaysRemaining { get; set; }

        [JsonProperty("daily_agreed_price")]
        public int DailyAgreedPrice { get; set; }

        [JsonProperty("total_paid_amount")]
        public int TotalPaidAmount { get; set; }

        [JsonProperty("buyer_risk_flag")]
        public bool BuyerRiskFlag { get; set; }

        /// <summary>
        /// 雇主所属阵营（FACTION_LOWER_LEVEL / FACTION_BLACK_MARKET / FACTION_UPPER_LEVEL），决定归还小费梯度
        /// </summary>
        [JsonProperty("buyer_faction")]
        public string BuyerFaction { get; set; } = "FACTION_LOWER_LEVEL";

        /// <summary>
        /// 子 Mod 特定事件标记：若为 true，归还时强制取消尾款与小费
        /// </summary>
        [JsonProperty("cancel_settlement_bonus")]
        public bool CancelSettlementBonus { get; set; }

        /// <summary>
        /// 归还待结算副产物物品 ID 列表（由子 Mod 或事件注入，归还时伴随溢出兜底交接）
        /// </summary>
        [JsonProperty("pending_byproducts")]
        public List<string> PendingByproducts { get; set; } = new List<string>();

        [JsonProperty("has_forgery_items")]
        public bool HasForgeryItems { get; set; }

        [JsonProperty("virgin_first_day_applied")]
        public bool VirginFirstDayApplied { get; set; }
    }
}
