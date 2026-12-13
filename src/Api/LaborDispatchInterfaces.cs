using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Data;

namespace WildeHumanMod.Api
{
    public static class UnitRegistryExtensions
    {
        public static bool TryGetExactUnitType(this IUnitRegistry registry, string unitTypeId, out UnitTypeDefinition definition)
        {
            definition = null;
            return registry != null && registry.IsUnitTypeLive(unitTypeId) &&
                registry.TryGetUnitType(unitTypeId, out definition);
        }
    }

    internal static class EmployeeUnitAvailability
    {
        internal static bool IsSuspended(EmployeeContainerData employee)
        {
            if (employee == null || string.IsNullOrWhiteSpace(employee.UnitTypeId) ||
                string.Equals(employee.UnitTypeId, "human", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(employee.SourceModId) ||
                string.Equals(employee.SourceModId, ModEntry.ModId, StringComparison.OrdinalIgnoreCase))
                return false;

            return !ModEntry.DispatchRegistry.TryGetExactUnitType(employee.UnitTypeId, out var definition) ||
                !string.Equals(definition.SourceModId, employee.SourceModId, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool CanReceiveBiologicalCare(EmployeeContainerData employee) =>
            employee != null && !IsSuspended(employee) &&
            !IsNonBiological(employee);

        internal static bool IsNonBiological(EmployeeContainerData employee) =>
            employee != null && ModEntry.DispatchRegistry.TryGetExactUnitType(employee.UnitTypeId, out var definition) &&
            !definition.IsBiological;
    }

    public interface IAutoCareCabinetHook
    {
        void OnAutoCareCabinetNightly(EmployeeContainerData emp, GameItem containerItem, IList<GameItem> cabinetItems,
            Action<GameItem> consumeItem, AutoCareNightSummary summary);
    }

    public interface IAutoCareCabinetInjuryHook
    {
        bool TryTreatInjuryNightly(EmployeeContainerData emp, GameItem containerItem, IList<GameItem> injurySupplies,
            Action<GameItem> consumeItem, AutoCareNightSummary summary);
    }

    public sealed class AutoCareNightSummary
    {
        public readonly HashSet<string> TreatedEmployeeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, int> Consumed = new Dictionary<string, int>();
    }

    public enum MaintenanceChannelType
    {
        BiologicalLifeSupport = 0,
        BatteryAndDurability = 1,
        Custom = 2
    }

    /// <summary>
    /// 单位详情 UI 路由模式（L1 人类单位默认走 GenericEmployeePanel；VanillaMachineRouter/Custom 预留给 L2/L3 机械体与载具子 Mod 接线）
    /// </summary>
    public enum UnitUiRouteMode
    {
        GenericEmployeePanel = 0,
        VanillaMachineRouter = 1,
        Custom = 2
    }

    public enum ExitOutcomeType
    {
        Dismissed = 0,
        Dead = 1,
        Defected = 2,
        Confiscated = 3,
        Missing = 4
    }

    public class UnitTypeDefinition
    {
        public string UnitTypeId { get; set; } = "human";
        public string DisplayName { get; set; } = "人类员工";
        public string SourceModId { get; set; } = ModEntry.ModId;
        public CargoCategory CargoCategory { get; set; } = CargoCategory.Human;

        public bool IsBiological { get; set; } = true;
        public bool HasCustomBodySlots { get; set; } = false;
        public bool BypassFatigue { get; set; } = false;
        public bool OccupiesBed { get; set; } = true;

        public MaintenanceChannelType MaintenanceChannel { get; set; } = MaintenanceChannelType.BiologicalLifeSupport;
        public UnitUiRouteMode UiRouteMode { get; set; } = UnitUiRouteMode.GenericEmployeePanel;
        public string ManualTabId { get; set; } = "human_roster";

        public int UnifiedBaseDailyPrice { get; set; } = 65;
        public float DefaultUnitPriceMultiplier { get; set; } = 1.0f;
    }

    /// <summary>
    /// 系列级核心议价与台词挂钩 Tag 档案（L1/L2/L3 通用契约）：
    /// - LikedPriceBonus / DislikedPricePenalty 驱动差异化议价乘区（空值回退 wilde_balance.json 全局乘区）；
    /// - LegalRiskClass 标识合法性轴（0=合法 / 1=灰色 / 2=禁忌，供 L2/L3 治安与风控联动）；
    /// - BuyerRequestLines / BuyerLikedLines / BuyerDislikedLines 按阵营映射多句台词（支持 "key:..." 指向 OwnerModId 自家 CSV，或直接文本字面量，多句用 "|" 分隔，占位统一 "{0}"）。
    /// </summary>
    public class DispatchTagDefinition
    {
        public string TagId { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string DisplayNameKey { get; set; } = string.Empty;
        public string DescriptionKey { get; set; } = string.Empty;
        public string OwnerModId { get; set; } = ModEntry.ModId;
        public string Category { get; set; } = "general";

        public float PoolWeight { get; set; } = 1.0f;
        public float CandidateWeight { get; set; } = 1.0f;
        public bool CanBeLiked { get; set; } = true;
        public bool CanBeDisliked { get; set; } = true;

        /// <summary>命中雇主喜好时的独立价格加成（如 0.20f / 0.50f / 1.50f）；为 null 时回退全局 liked_tag_price_bonus</summary>
        public float? LikedPriceBonus { get; set; }

        /// <summary>命中雇主厌恶时的独立价格扣减（如 -0.25f / -0.30f）；为 null 时回退全局 disliked_tag_price_penalty</summary>
        public float? DislikedPricePenalty { get; set; }

        /// <summary>合法性分级：0 = 合法（L1 默认），1 = 灰色，2 = 禁忌（供 L2/L3 治安与搜查联动）</summary>
        public int LegalRiskClass { get; set; } = 0;

        /// <summary>互斥 Tag 列表（同一员工不共存，同一雇主不互抽）</summary>
        public List<string> OppositeTags { get; set; } = new List<string>();

        /// <summary>按雇主阵营（如 FACTION_LOWER_LEVEL / FACTION_BLACK_MARKET / FACTION_UPPER_LEVEL）覆写喜好抽选倍率</summary>
        public Dictionary<string, float> FactionLikedWeights { get; set; } = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        /// <summary>按雇主阵营覆写厌恶抽选倍率</summary>
        public Dictionary<string, float> FactionDislikedWeights { get; set; } = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        /// <summary>雇主进门委托台词池（按阵营名或 "default" 分组，支持 "key:..." 与 "|" 多句，{0}=租借天数）</summary>
        public Dictionary<string, List<string>> BuyerRequestLines { get; set; } = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>台面放上命中本 Tag（喜好）员工时的反应台词池</summary>
        public Dictionary<string, List<string>> BuyerLikedLines { get; set; } = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>台面放上命中本 Tag（厌恶）员工时的挑刺台词池</summary>
        public Dictionary<string, List<string>> BuyerDislikedLines { get; set; } = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    }

    public class VendorStockEntry
    {
        public string OwnerModId { get; set; } = ModEntry.ModId;
        public string Category { get; set; } = "household"; // food / medical / household
        public string ItemId { get; set; } = string.Empty;
        public float Chance { get; set; } = 0.30f;
        public Func<bool> UnlockCondition { get; set; }
    }

    /// <summary>
    /// DECISIONS #4 员工档案箱 UI 区块槽锚点（含 §7 视觉护栏与 L2/L3 通用分页接口）
    /// </summary>
    public enum DossierSlotAnchor
    {
        /// <summary>姓名条右侧徽标位（最多 2 枚 8×8 硬边像素图）</summary>
        HeaderBadge = 0,
        /// <summary>整块替换中上维生框 168×60（如 L3 纯电能源条 + 耐久条）</summary>
        VitalsOverride = 1,
        /// <summary>向印章区注入彩色印章（自动参与红→橙→青→灰排序与流式换行）</summary>
        StampWall = 2,
        /// <summary>右下角专属扩展按钮位 (116, 204, 52, 16)（原版 MachineryButton）</summary>
        BottomAction = 3,
        /// <summary>右侧探出纸页通用翻页书签耳（点击切换中段 168×94 区域，如 L2 身体尺寸/怀孕/器官状态页、L3 13 部位插件页）</summary>
        ExtraPageTab = 4
    }

    public class DossierHeaderBadgeEntry
    {
        public Sprite Sprite { get; set; }
        public Color Tint { get; set; } = Color.white;
        public string Tooltip { get; set; } = string.Empty;
    }

    public class DossierStampEntry
    {
        public string Text { get; set; } = string.Empty;
        public Color Color { get; set; } = new Color(0x28 / 255f, 0x5E / 255f, 0x62 / 255f, 1f);
        /// <summary>排序优先级：0=红告警 / 1=橙瑕疵 / 2=青中性 / 3=灰归档</summary>
        public int SortPriority { get; set; } = 2;
        public string Tooltip { get; set; } = string.Empty;
    }

    public class DossierBottomActionEntry
    {
        public string Label { get; set; } = string.Empty;
        public string Tooltip { get; set; } = string.Empty;
        public bool Enabled { get; set; } = true;
        public Action OnClick { get; set; }
    }

    /// <summary>
    /// L2/L3 通用分页与维生替换区画布上下文：
    /// 提供声明式像素行构建器（标题/键值行/状态进度条/印章组/分割线/注释）以及底层 Canvas 供完全自由绘制。
    /// </summary>
    public class DossierPageContext
    {
        public EmployeeContainerData Employee { get; set; }
        public GameItem ContainerItem { get; set; }
        public UnitTypeDefinition UnitType { get; set; }
        public TreeNodeRender Canvas { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int CursorY { get; set; }
        public Action RequestRefresh { get; set; }

        public Action<string> AddHeader { get; set; }
        public Action<string, string, Color?> AddKeyValue { get; set; }
        public Action<string, float, string, Color?> AddProgressBar { get; set; }
        public Action<IEnumerable<DossierStampEntry>> AddStamps { get; set; }
        public Action AddSeparator { get; set; }
        public Action<string, Color?> AddNote { get; set; }
        /// <summary>主动切至下一页子页（供子 Mod 按语义分类分页，如「三围」/「私密」、「性状态」/「性经历」）</summary>
        public Action NextPage { get; set; }
    }

    /// <summary>
    /// 员工档案箱 UI 区块/分页注册项（RegisterPanelSection）：
    /// L2《皮条客》或 L3《伪人和性偶》可通过 ExtraPageTab 一键在档案夹右缘注册翻页书签，
    /// 切页时固定保留顶部身份头与底部实操槽位，仅平滑替换中段 168×94 纸面画布。
    /// </summary>
    public class DossierSectionRegistration
    {
        public string OwnerModId { get; set; } = ModEntry.ModId;
        public string SectionId { get; set; } = string.Empty;
        public DossierSlotAnchor Anchor { get; set; } = DossierSlotAnchor.ExtraPageTab;
        public int Order { get; set; } = 100;

        /// <summary>单位类型/条件过滤器（null 表示对所有员工生效）</summary>
        public Func<EmployeeContainerData, UnitTypeDefinition, bool> AppliesTo { get; set; }

        // Anchor = HeaderBadge
        public Func<EmployeeContainerData, UnitTypeDefinition, IEnumerable<DossierHeaderBadgeEntry>> GetHeaderBadges { get; set; }
        // Anchor = StampWall
        public Func<EmployeeContainerData, UnitTypeDefinition, IEnumerable<DossierStampEntry>> GetStamps { get; set; }
        // Anchor = BottomAction
        public Func<EmployeeContainerData, GameItem, UnitTypeDefinition, DossierBottomActionEntry> GetBottomAction { get; set; }
        // Anchor = VitalsOverride
        public Action<DossierPageContext> BuildVitalsOverride { get; set; }
        // Anchor = ExtraPageTab（通用分页接口）
        public Func<string> TabLabel { get; set; }
        public Func<string> TabTooltip { get; set; }
        public Func<EmployeeContainerData, bool> HasTabIndicatorDot { get; set; }
        public Action<DossierPageContext> BuildExtraPage { get; set; }
    }

    public interface IUnitRegistry
    {
        void RegisterUnitType(UnitTypeDefinition definition);
        bool RemoveUnitTypes(string ownerModId);
        bool TryGetUnitType(string unitTypeId, out UnitTypeDefinition definition);
        bool IsUnitTypeLive(string unitTypeId);
        IReadOnlyCollection<UnitTypeDefinition> GetAllUnitTypes();
    }

    public interface IUnitModSlotProvider
    {
        string ProviderId { get; }
        bool AppliesTo(EmployeeContainerData unit, UnitTypeDefinition typeDef);
        bool CanAcceptPropSlotItem(EmployeeContainerData unit, GameItem candidate, out string rejectReason);
        void OnNightlyWearAndTear(EmployeeContainerData unit, List<InternalSlotItemSnapshot> items, List<string> nightlyLogs);
    }

    public interface ITradeAndTagBridge
    {
        string BridgeId { get; }
        void RegisterTags(IList<string> tagPool, IDictionary<string, string> tagDisplayNames);
        bool ValidateCounterUnit(EmployeeContainerData unit, GameItem container, StoreClient client, out string rejectReason);
        float GetPriceMultiplierBonus(EmployeeContainerData unit, StoreClient client, IList<string> notes);
        int GetFlatSurcharge(EmployeeContainerData unit, GameItem container, StoreClient client, IList<string> notes);
    }

    public interface ILifeCycleHook
    {
        string HookId { get; }
        void OnNightlyStep1_Maintenance(IList<string> logs);
        void OnNightlyStep2_DecayAndWear(IList<string> logs);
        void OnNightlyStep3_DeploymentEvents(IList<string> logs);
        void OnNightlyStep4_ReturnsAndExits(IList<string> logs);
        void OnNightlyStep5_FixedExpenses(IList<string> logs);
        bool ShouldKeepItemOnExit(EmployeeContainerData unit, ExitOutcomeType exitType, GameItem item);
    }

    /// <summary>
    /// 《劳务派遣》L1 公开接口与四大内容池总控（融合 ownerModId 归属清理、台词覆写池、手册多页签与视觉资源解析）
    /// </summary>
    public interface ILaborDispatchApi
    {
        string FrameworkVersion { get; }
        IUnitRegistry Units { get; }
        void RegisterSlotProvider(IUnitModSlotProvider provider);
        void RegisterTradeBridge(ITradeAndTagBridge bridge);
        void RegisterLifeCycleHook(ILifeCycleHook hook);
        void RegisterAutoCareCabinetHook(IAutoCareCabinetHook hook);

        // 四大内容池：Tag / 台词 / 商人货架 / 手册页签
        void RegisterTag(string ownerModId, DispatchTagDefinition tag);
        bool TryGetTagDefinition(string tagId, out DispatchTagDefinition definition);
        IReadOnlyList<DispatchTagDefinition> GetAllTagDefinitions();
        void RegisterLineOverride(string ownerModId, string contextKey, string faction, string state, Func<string> lineFactory);
        string ResolveLine(string contextKey, string faction = null, string state = null, string fallback = "");
        void RegisterVendorStock(VendorStockEntry entry);
        void RegisterEmployeeUsableItem(string ownerModId, string itemId);
        void RegisterEmployeeCarriableItem(string ownerModId, string itemId);
        void RegisterGeneralEquipItem(string ownerModId, string itemId);
        void RegisterManualTab(string ownerModId, Func<string> titleFactory, Action<CustomUIBuilder> buildTab);
        void RegisterPanelSection(DossierSectionRegistration section);
        void RegisterSpecialVendorBinding(string ownerModId, string bindingRole, string vendorId);
        string GetSpecialVendorBinding(string bindingRole, string defaultVendorId = "");
        void UnregisterAllByMod(string ownerModId);
    }

    public class LaborDispatchRegistry : ILaborDispatchApi, IUnitRegistry
    {
        public const string ExposedServiceKey = "labor_dispatch_api";
        public string FrameworkVersion => "0.9.17";
        public IUnitRegistry Units => this;

        private readonly Dictionary<string, UnitTypeDefinition> _unitTypes =
            new Dictionary<string, UnitTypeDefinition>(StringComparer.OrdinalIgnoreCase);

        private readonly List<IUnitModSlotProvider> _slotProviders = new List<IUnitModSlotProvider>();
        private readonly List<ITradeAndTagBridge> _tradeBridges = new List<ITradeAndTagBridge>();
        private readonly List<ILifeCycleHook> _lifeCycleHooks = new List<ILifeCycleHook>();

        private readonly List<DispatchTagDefinition> _tagPool = new List<DispatchTagDefinition>();
        private readonly Dictionary<string, List<(string owner, string faction, string state, Func<string> line)>> _lineOverrides =
            new Dictionary<string, List<(string, string, string, Func<string>)>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<VendorStockEntry> _vendorStocks = new List<VendorStockEntry>();
        private readonly List<(string owner, string itemId)> _employeeUsableItems =
            new List<(string, string)>();
        private readonly List<(string owner, string itemId)> _employeeCarriableItems =
            new List<(string, string)>();
        private readonly List<(string owner, string itemId)> _generalEquipItems =
            new List<(string, string)>();
        private readonly List<(string owner, Func<string> title, Action<CustomUIBuilder> build)> _manualTabs =
            new List<(string, Func<string>, Action<CustomUIBuilder>)>();
        private readonly List<DossierSectionRegistration> _dossierSections = new List<DossierSectionRegistration>();
        private readonly Dictionary<string, (string owner, string vendorId)> _vendorBindings =
            new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<IUnitModSlotProvider> SlotProviders => _slotProviders;
        public IReadOnlyList<ITradeAndTagBridge> TradeBridges => _tradeBridges;
        public IReadOnlyList<ILifeCycleHook> LifeCycleHooks => _lifeCycleHooks;
        public IReadOnlyList<DispatchTagDefinition> RegisteredTags => _tagPool;
        public IReadOnlyList<VendorStockEntry> VendorStocks => _vendorStocks;
        public IReadOnlyList<(string owner, Func<string> title, Action<CustomUIBuilder> build)> ManualTabs => _manualTabs;
        public IReadOnlyList<DossierSectionRegistration> DossierSections => _dossierSections;

        public LaborDispatchRegistry()
        {
            RegisterUnitType(new UnitTypeDefinition
            {
                UnitTypeId = "human",
                DisplayName = "人类",
                SourceModId = ModEntry.ModId,
                CargoCategory = CargoCategory.Human,
                IsBiological = true,
                HasCustomBodySlots = false,
                BypassFatigue = false,
                OccupiesBed = true,
                MaintenanceChannel = MaintenanceChannelType.BiologicalLifeSupport,
                UiRouteMode = UnitUiRouteMode.GenericEmployeePanel,
                ManualTabId = "human_roster",
                UnifiedBaseDailyPrice = 65,
                DefaultUnitPriceMultiplier = 1.0f
            });
        }

        public void RegisterUnitType(UnitTypeDefinition definition)
        {
            if (definition == null || string.IsNullOrWhiteSpace(definition.UnitTypeId)) return;
            _unitTypes[definition.UnitTypeId] = definition;
        }

        public bool RemoveUnitTypes(string ownerModId)
        {
            if (string.IsNullOrEmpty(ownerModId)) return false;
            var drop = new List<string>();
            foreach (var kv in _unitTypes)
            {
                if (kv.Key != "human" && string.Equals(kv.Value?.SourceModId, ownerModId, StringComparison.OrdinalIgnoreCase))
                    drop.Add(kv.Key);
            }
            foreach (var k in drop) _unitTypes.Remove(k);
            return drop.Count > 0;
        }

        public bool TryGetUnitType(string unitTypeId, out UnitTypeDefinition definition)
        {
            if (!string.IsNullOrEmpty(unitTypeId) && _unitTypes.TryGetValue(unitTypeId, out definition))
                return true;
            return _unitTypes.TryGetValue("human", out definition);
        }

        public bool IsUnitTypeLive(string unitTypeId)
        {
            return !string.IsNullOrEmpty(unitTypeId) && _unitTypes.ContainsKey(unitTypeId);
        }

        public IReadOnlyCollection<UnitTypeDefinition> GetAllUnitTypes() => _unitTypes.Values;

        public void RegisterSlotProvider(IUnitModSlotProvider provider)
        {
            if (provider != null && !_slotProviders.Contains(provider)) _slotProviders.Add(provider);
        }

        public void RegisterTradeBridge(ITradeAndTagBridge bridge)
        {
            if (bridge != null && !_tradeBridges.Contains(bridge)) _tradeBridges.Add(bridge);
        }

        internal readonly List<IAutoCareCabinetHook> AutoCareHooks = new List<IAutoCareCabinetHook>();
        public void RegisterAutoCareCabinetHook(IAutoCareCabinetHook hook)
        {
            if (hook != null && !AutoCareHooks.Contains(hook)) AutoCareHooks.Add(hook);
        }

        public void RegisterLifeCycleHook(ILifeCycleHook hook)
        {
            if (hook != null && !_lifeCycleHooks.Contains(hook)) _lifeCycleHooks.Add(hook);
        }

        public void RegisterTag(string ownerModId, DispatchTagDefinition tag)
        {
            if (tag == null || string.IsNullOrWhiteSpace(tag.TagId)) return;
            tag.OwnerModId = string.IsNullOrEmpty(ownerModId) ? ModEntry.ModId : ownerModId;
            _tagPool.RemoveAll(t => string.Equals(t.TagId, tag.TagId, StringComparison.OrdinalIgnoreCase));
            _tagPool.Add(tag);
        }

        public bool TryGetTagDefinition(string tagId, out DispatchTagDefinition definition)
        {
            if (!string.IsNullOrEmpty(tagId))
            {
                for (int i = 0; i < _tagPool.Count; i++)
                {
                    if (_tagPool[i] != null && string.Equals(_tagPool[i].TagId, tagId, StringComparison.OrdinalIgnoreCase))
                    {
                        definition = _tagPool[i];
                        return true;
                    }
                }
            }
            definition = null;
            return false;
        }

        public IReadOnlyList<DispatchTagDefinition> GetAllTagDefinitions() => _tagPool;

        public void RegisterLineOverride(string ownerModId, string contextKey, string faction, string state, Func<string> lineFactory)
        {
            if (string.IsNullOrWhiteSpace(contextKey) || lineFactory == null) return;
            if (!_lineOverrides.TryGetValue(contextKey, out var list))
            {
                list = new List<(string, string, string, Func<string>)>();
                _lineOverrides[contextKey] = list;
            }
            list.Add((ownerModId ?? ModEntry.ModId, faction ?? string.Empty, state ?? string.Empty, lineFactory));
        }

        public string ResolveLine(string contextKey, string faction = null, string state = null, string fallback = "")
        {
            if (string.IsNullOrEmpty(contextKey) || !_lineOverrides.TryGetValue(contextKey, out var list) || list.Count == 0)
                return fallback;

            Func<string> best = null;
            int bestScore = -1;
            foreach (var entry in list)
            {
                bool fMatch = string.IsNullOrEmpty(entry.faction) || string.Equals(entry.faction, faction, StringComparison.OrdinalIgnoreCase);
                bool sMatch = string.IsNullOrEmpty(entry.state) || string.Equals(entry.state, state, StringComparison.OrdinalIgnoreCase);
                if (!fMatch || !sMatch) continue;

                int score = (string.IsNullOrEmpty(entry.faction) ? 0 : 2) + (string.IsNullOrEmpty(entry.state) ? 0 : 1);
                if (score >= bestScore)
                {
                    bestScore = score;
                    best = entry.line;
                }
            }

            if (best == null) return fallback;
            try { return best() ?? fallback; }
            catch { return fallback; }
        }

        public void RegisterVendorStock(VendorStockEntry entry)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.ItemId)) return;
            _vendorStocks.Add(entry);
        }

        public void RegisterEmployeeUsableItem(string ownerModId, string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return;
            string owner = string.IsNullOrEmpty(ownerModId) ? ModEntry.ModId : ownerModId.Trim();
            string normalizedId = itemId.Trim();
            for (int i = 0; i < _employeeUsableItems.Count; i++)
            {
                if (string.Equals(_employeeUsableItems[i].owner, owner, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(_employeeUsableItems[i].itemId, normalizedId, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            _employeeUsableItems.Add((owner, normalizedId));
        }

        public bool IsEmployeeUsableItem(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return false;
            string normalizedId = itemId.Trim();
            for (int i = 0; i < _employeeUsableItems.Count; i++)
            {
                if (string.Equals(_employeeUsableItems[i].itemId, normalizedId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public void RegisterEmployeeCarriableItem(string ownerModId, string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return;
            string owner = string.IsNullOrEmpty(ownerModId) ? ModEntry.ModId : ownerModId.Trim();
            string normalizedId = itemId.Trim();
            for (int i = 0; i < _employeeCarriableItems.Count; i++)
            {
                if (string.Equals(_employeeCarriableItems[i].owner, owner, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(_employeeCarriableItems[i].itemId, normalizedId, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            _employeeCarriableItems.Add((owner, normalizedId));
        }

        public bool IsEmployeeCarriableItem(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return false;
            string normalizedId = itemId.Trim();
            for (int i = 0; i < _employeeCarriableItems.Count; i++)
            {
                if (string.Equals(_employeeCarriableItems[i].itemId, normalizedId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public void RegisterGeneralEquipItem(string ownerModId, string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return;
            string owner = string.IsNullOrEmpty(ownerModId) ? ModEntry.ModId : ownerModId.Trim();
            string normalizedId = itemId.Trim();
            for (int i = 0; i < _generalEquipItems.Count; i++)
            {
                if (string.Equals(_generalEquipItems[i].owner, owner, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(_generalEquipItems[i].itemId, normalizedId, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            _generalEquipItems.Add((owner, normalizedId));
        }

        public bool IsRegisteredGeneralEquipItem(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return false;
            string normalizedId = itemId.Trim();
            for (int i = 0; i < _generalEquipItems.Count; i++)
            {
                if (string.Equals(_generalEquipItems[i].itemId, normalizedId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public void RegisterManualTab(string ownerModId, Func<string> titleFactory, Action<CustomUIBuilder> buildTab)
        {
            if (titleFactory == null || buildTab == null) return;
            _manualTabs.Add((ownerModId ?? ModEntry.ModId, titleFactory, buildTab));
        }

        public void RegisterPanelSection(DossierSectionRegistration section)
        {
            if (section == null || string.IsNullOrWhiteSpace(section.SectionId)) return;
            section.OwnerModId = string.IsNullOrEmpty(section.OwnerModId) ? ModEntry.ModId : section.OwnerModId;
            _dossierSections.RemoveAll(s =>
                s != null &&
                string.Equals(s.OwnerModId, section.OwnerModId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(s.SectionId, section.SectionId, StringComparison.OrdinalIgnoreCase));
            _dossierSections.Add(section);
            _dossierSections.Sort((a, b) => a.Order.CompareTo(b.Order));
        }

        public void RegisterSpecialVendorBinding(string ownerModId, string bindingRole, string vendorId)
        {
            if (string.IsNullOrWhiteSpace(bindingRole) || string.IsNullOrWhiteSpace(vendorId)) return;
            _vendorBindings[bindingRole] = (ownerModId ?? ModEntry.ModId, vendorId);
        }

        public string GetSpecialVendorBinding(string bindingRole, string defaultVendorId = "")
        {
            if (!string.IsNullOrEmpty(bindingRole) && _vendorBindings.TryGetValue(bindingRole, out var bound) && !string.IsNullOrEmpty(bound.vendorId))
            {
                return bound.vendorId;
            }
            return defaultVendorId ?? string.Empty;
        }

        public void UnregisterAllByMod(string ownerModId)
        {
            if (string.IsNullOrEmpty(ownerModId)) return;
            RemoveUnitTypes(ownerModId);
            _tagPool.RemoveAll(t => string.Equals(t.OwnerModId, ownerModId, StringComparison.OrdinalIgnoreCase));
            _vendorStocks.RemoveAll(v => string.Equals(v.OwnerModId, ownerModId, StringComparison.OrdinalIgnoreCase));
            _employeeUsableItems.RemoveAll(x => string.Equals(x.owner, ownerModId, StringComparison.OrdinalIgnoreCase));
            _employeeCarriableItems.RemoveAll(x => string.Equals(x.owner, ownerModId, StringComparison.OrdinalIgnoreCase));
            _generalEquipItems.RemoveAll(x => string.Equals(x.owner, ownerModId, StringComparison.OrdinalIgnoreCase));
            _manualTabs.RemoveAll(t => string.Equals(t.owner, ownerModId, StringComparison.OrdinalIgnoreCase));
            _dossierSections.RemoveAll(s => s != null && string.Equals(s.OwnerModId, ownerModId, StringComparison.OrdinalIgnoreCase));
            foreach (var kv in _lineOverrides)
            {
                kv.Value.RemoveAll(e => string.Equals(e.owner, ownerModId, StringComparison.OrdinalIgnoreCase));
            }
            var dropBindings = new List<string>();
            foreach (var kv in _vendorBindings)
            {
                if (string.Equals(kv.Value.owner, ownerModId, StringComparison.OrdinalIgnoreCase))
                    dropBindings.Add(kv.Key);
            }
            foreach (var k in dropBindings) _vendorBindings.Remove(k);
        }

        /// <summary>Resolve owned Mod assets and leave native portrait keys to SpriteDict.</summary>
        public static Sprite ResolveVisualSprite(string portraitKey, string sourceModId = null)
        {
            if (string.IsNullOrEmpty(portraitKey)) return null;
            try
            {
                var ui = CustomUIManager.Instance;
                if (ui != null)
                {
                    var sprite = FindOwnedPortrait(ui, sourceModId, portraitKey);
                    if (sprite != null) return sprite;
                    if (sourceModId != ModEntry.ModId)
                    {
                        sprite = FindOwnedPortrait(ui, ModEntry.ModId, portraitKey);
                        if (sprite != null) return sprite;
                    }
                }
                return SpriteDict.Instance?.GetSprite(portraitKey);
            }
            catch
            {
                return null;
            }
        }

        internal static Sprite ResolveCounterSprite(string portraitKey, string sourceModId)
        {
            if (string.IsNullOrEmpty(portraitKey)) return null;

            // Portrait Studio may substitute a UI composition on the generic lookup path.
            // The secondary counter slots are world renderers, so read the registered art.
            if (ModHelper.IsModRunning("PortraitStudio"))
            {
                var sprite = FindOwnedPortrait(null, sourceModId, portraitKey);
                if (sprite != null) return sprite;
                if (sourceModId != ModEntry.ModId)
                {
                    sprite = FindOwnedPortrait(null, ModEntry.ModId, portraitKey);
                    if (sprite != null) return sprite;
                }

                var portraits = SpriteDict.Instance?.spriteDictionary;
                if (portraits != null && portraits.TryGetValue(portraitKey, out sprite))
                    return sprite;
            }
            return ResolveVisualSprite(portraitKey, sourceModId);
        }

        private static Sprite FindOwnedPortrait(CustomUIManager ui, string owner, string key)
        {
            if (string.IsNullOrEmpty(owner)) return null;
            var mod = ModLoader.Mods.Find(entry => entry?.Manifest?.ID == owner);
            if (mod == null) return null;
            if (mod.Sprites != null && mod.Sprites.TryGetValue(key, out var sprite))
                return ui == null ? sprite : ui.GetModSprite(owner, key, true);
            if (mod.PaperSprites != null && mod.PaperSprites.TryGetValue(key, out sprite))
                return ui == null ? sprite : ui.GetModSprite(owner, key, true);
            return null;
        }
    }
}
