using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Api;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;
using WildeHumanMod.Items;
using WildeHumanMod.LifeSupport;
using WildeHumanMod.Story;
using WildeHumanMod.Tech;
using WildeHumanMod.Text;

namespace WildeHumanMod.Operations
{
    public enum BuyerRejectCode
    {
        None = 0,
        Invalid,
        WrongItem,
        WrongRace,
        Dead,
        Fatigue,
        Overdose,
        Starving,
        ContractShort,
        QuotaFull,
        OverBudget,
        BridgeBlocked,
        WrongTag
    }

    public struct CachedBuyerEval
    {
        public bool Accepted;
        public BuyerRejectCode RejectCode;
        public string RejectReason;
        public int TotalPrice;
        public int LiveBudget;
        public double BargainFactor;
    }

    public class DeploymentBuyerOrder
    {
        public int RequestedDays;
        public int MaxEmployees = 1;
        public int SoldCount;
        public int RemainingBudget;
        public string BuyerFaction = "FACTION_LOWER_LEVEL";
        public string Persona = "plain";
        public string OccupationId = string.Empty;
        public string OccupationDisplayName = string.Empty;
        public string RequiredUnitTypeId = "human";
        public string LikedTag = string.Empty;
        public string DislikedTag = string.Empty;
        public List<string> LikedTags = new List<string>();
        public int ConditionCount => LikedTags != null ? LikedTags.Count : 0;
        internal bool UseL1OrderTemplate;
        public bool RequireAtLeastOneLikedTag;

        internal bool IsMultiConditionTagRequired(string tagId) =>
            !UseL1OrderTemplate || WildeDimensionConfig.TryGetDimensionTierIndex(tagId, out _, out _);

        public string MissingRequiredTag = string.Empty;
        public List<string> LikedTagList = new List<string>(1);
        public List<string> DislikedTagList = new List<string>(1);
        public bool RiskBuyer;
        public List<GameItem> TableItemsOrdered = new List<GameItem>();
        public Dictionary<GameItem, CachedBuyerEval> EvalCache = new Dictionary<GameItem, CachedBuyerEval>();
    }

        public class RecruitCandidateOffer
        {
            public EmployeeContainerData Candidate;
            public GameItem TableContainer;
            public int SignCost;
            public bool PlacedOnTable;
            public bool Purchased;
            /// <summary>出身立绘池（scav/lower/miner/courier）——决定求职开场语料族</summary>
            public string OriginPool;
        }

    /// <summary>
    /// 第六阶段全原生客流与柜台交易引擎（v0.7.3）：
    /// - 严格执行人数上限（默认 1 人）、原版预算上限、红字硬拒单与关闭零售加价；
    /// - 精准维护台面报价覆盖表与多件出售兜底，避免重复容器或幽灵员工；
    /// - 按游戏天数做每日客流注入防重，并在读档/开新档时清空会话缓存；
    /// - 归还/续约/求职全链路零硬编码，所有常数读取自 config/wilde_balance.json。
    /// </summary>
    public static class WildeClientOperationsService
    {
        public const string RenewalWindowId = "wilde_renewal_choice_tablet";

        private static readonly Dictionary<StoreClient, DeploymentBuyerOrder> ActiveBuyerOrders =
            new Dictionary<StoreClient, DeploymentBuyerOrder>();

        [ThreadStatic]
        private static bool _useL1TemplateForNextBuyer;

        private static readonly Dictionary<StoreClient, RecruitCandidateOffer> ActiveRecruitOffers =
            new Dictionary<StoreClient, RecruitCandidateOffer>();

        private static readonly Dictionary<GameItem, int> ActiveQuoteOverrides =
            new Dictionary<GameItem, int>();

        // 贫穷者以物换物「卖身契」会话跟踪（按 BarterOffer 绑定，防止翻页反复刷词条）
        private static readonly Dictionary<BarterOffer, EmployeeContainerData> BarterContractCandidates =
            new Dictionary<BarterOffer, EmployeeContainerData>();
        private static GameItem _pendingAcceptedBarterContainer;
        private static EmployeeContainerData _pendingAcceptedBarterCandidate;

        // 每日客流注入防重天号（C2）与已入队归还员工防重集合（防止同日重复进场演两次动画/对话）
        private static int _lastReturnInjectDay = -1;
        private static int _lastNormalInjectDay = -1;
        private static int _lastRenewalInjectDay = -1;
        private static readonly HashSet<string> QueuedReturnEmployeeIds =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] CandidateNames =
        {
            "林雾", "苏汐", "白露", "沈星", "江晚", "顾念", "叶蓁", "温梨",
            "程雪", "许清", "夏栀", "陆瑶", "南枝", "周眠", "宋瓷", "季安"
        };

        private static readonly Dictionary<string, string> LegacyBridgeTagDisplayNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] VanillaBargainFeatureIds =
        {
            "bargainDiscount", "bargainMarkup", "bargainBuyingMarkup", "bargainBuyingDiscount",
            "blackmailDiscount", "blackmailMarkup", "threatenDiscount", "threatenMarkup"
        };

        /// <summary>
        /// 计算原版议价/打折/加价/勒索/威胁对物品的实时 Final 乘区（与原版 BargainUIManager.BARGAIN_FEATURE_IDS 100% 同源）
        /// </summary>
        public static double GetBargainPriceFactor(GameItem item)
        {
            if (item == null) return 1.0;
            double factor = 1.0;
            for (int i = 0; i < VanillaBargainFeatureIds.Length; i++)
            {
                var feat = item.FindItemFeatureByID(VanillaBargainFeatureIds[i]);
                if (feat != null && !feat.isDisabled)
                {
                    factor *= Math.Max(0.0, 1.0 + (double)feat.GetCurrentValueMod() / 100.0);
                }
            }
            return factor;
        }

        /// <summary>
        /// 将原版打折/加价乘区应用到员工外派基准报价，得到实时议价后的最终成交价
        /// </summary>
        public static int ApplyBargainPriceFactor(GameItem item, int basePrice)
        {
            if (basePrice <= 0) return 0;
            double factor = GetBargainPriceFactor(item);
            return Math.Max(1, (int)Math.Round(basePrice * factor));
        }

        private static int GetLiveClientBudget(StoreClient client, DeploymentBuyerOrder order)
        {
            if (client != null && client.useClientBudget)
            {
                return Math.Max(0, client.GetBudget());
            }
            return order != null ? Math.Max(0, order.RemainingBudget) : 0;
        }

        /// <summary>
        /// 获取全系列存活 Tag 档案全集（汇聚 config/wilde_tags.json、子 Mod RegisterTag 及兼容旧式 ITradeAndTagBridge）
        /// </summary>
        private static List<DispatchTagDefinition> GetEffectiveTagDefinitions()
        {
            var map = new Dictionary<string, DispatchTagDefinition>(StringComparer.OrdinalIgnoreCase);
            var ordered = new List<DispatchTagDefinition>();

            if (ModEntry.DispatchRegistry != null)
            {
                foreach (var td in ModEntry.DispatchRegistry.RegisteredTags)
                {
                    if (td == null || string.IsNullOrWhiteSpace(td.TagId)) continue;
                    if (!map.ContainsKey(td.TagId))
                    {
                        map[td.TagId] = td;
                        ordered.Add(td);
                    }
                }

                // 兼容仅实现 ITradeAndTagBridge.RegisterTags 的旧式子 Mod
                var legacyPool = new List<string>();
                foreach (var bridge in ModEntry.DispatchRegistry.TradeBridges)
                {
                    bridge?.RegisterTags(legacyPool, LegacyBridgeTagDisplayNames);
                }
                for (int i = 0; i < legacyPool.Count; i++)
                {
                    string lid = legacyPool[i];
                    if (string.IsNullOrWhiteSpace(lid) || map.ContainsKey(lid)) continue;
                    LegacyBridgeTagDisplayNames.TryGetValue(lid, out var lName);
                    var synth = new DispatchTagDefinition
                    {
                        TagId = lid,
                        DisplayName = string.IsNullOrWhiteSpace(lName) ? lid : lName,
                        OwnerModId = ModEntry.ModId
                    };
                    map[lid] = synth;
                    ordered.Add(synth);
                }
            }

            if (ordered.Count == 0 && WildeTagPoolConfig.Current?.Tags != null)
            {
                foreach (var entry in WildeTagPoolConfig.Current.Tags)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.TagId)) continue;
                    ordered.Add(entry.ToDefinition(ModEntry.ModId));
                }
            }

            return ordered;
        }

        private static bool AreTagsOpposite(DispatchTagDefinition a, DispatchTagDefinition b)
        {
            if (a == null || b == null) return false;
            if (a.OppositeTags != null)
            {
                for (int i = 0; i < a.OppositeTags.Count; i++)
                {
                    if (string.Equals(a.OppositeTags[i], b.TagId, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            if (b.OppositeTags != null)
            {
                for (int i = 0; i < b.OppositeTags.Count; i++)
                {
                    if (string.Equals(b.OppositeTags[i], a.TagId, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            return false;
        }

        private static DispatchTagDefinition PickWeightedTag(List<DispatchTagDefinition> candidates, Func<DispatchTagDefinition, float> weightSelector)
        {
            if (candidates == null || candidates.Count == 0) return null;
            float total = 0f;
            var weights = new float[candidates.Count];
            for (int i = 0; i < candidates.Count; i++)
            {
                float w = Mathf.Max(0f, weightSelector(candidates[i]));
                weights[i] = w;
                total += w;
            }
            if (total <= 0.0001f)
            {
                return candidates[UnityEngine.Random.Range(0, candidates.Count)];
            }
            float roll = UnityEngine.Random.Range(0f, total);
            float acc = 0f;
            for (int i = 0; i < candidates.Count; i++)
            {
                acc += weights[i];
                if (roll <= acc) return candidates[i];
            }
            return candidates[candidates.Count - 1];
        }

        private static List<string> RollCandidateTags(float secondTagChance, out bool hasFlawTag)
        {
            hasFlawTag = false;
            var result = new List<string>();
            var allDefs = GetEffectiveTagDefinitions();
            if (allDefs.Count == 0) return result;

            // 维度档位与装备附 Tag 不走随机固有特质抽取，已迁移的 9 个旧劳务 Tag 亦不再刷在新人身上
            var defs = new List<DispatchTagDefinition>(allDefs.Count);
            for (int i = 0; i < allDefs.Count; i++)
            {
                var d = allDefs[i];
                if (d == null || d.CandidateWeight <= 0f) continue;
                if (string.Equals(d.Category, WildeDimensionConfig.DimensionCategory, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(d.Category, WildeEquipmentConfig.EquipmentCategory, StringComparison.OrdinalIgnoreCase)) continue;
                if (WildeDimensionConfig.IsMigratedLegacyTag(d.TagId)) continue;
                defs.Add(d);
            }
            if (defs.Count == 0) return result;

            var first = PickWeightedTag(defs, d => Mathf.Max(0.01f, d.CandidateWeight));
            if (first == null) return result;
            result.Add(first.TagId);
            if (string.Equals(first.Category, "flaw", StringComparison.OrdinalIgnoreCase)) hasFlawTag = true;

            if (defs.Count > 1 && UnityEngine.Random.value < secondTagChance)
            {
                var remaining = new List<DispatchTagDefinition>();
                for (int i = 0; i < defs.Count; i++)
                {
                    var cand = defs[i];
                    if (cand == null || string.Equals(cand.TagId, first.TagId, StringComparison.OrdinalIgnoreCase)) continue;
                    if (AreTagsOpposite(first, cand)) continue;
                    // 避免同一候选人同时抽到 2 个纯负面特质
                    if (hasFlawTag && string.Equals(cand.Category, "flaw", StringComparison.OrdinalIgnoreCase)) continue;
                    remaining.Add(cand);
                }

                if (remaining.Count > 0)
                {
                    var second = PickWeightedTag(remaining, d => Mathf.Max(0.01f, d.CandidateWeight));
                    if (second != null)
                    {
                        result.Add(second.TagId);
                        if (string.Equals(second.Category, "flaw", StringComparison.OrdinalIgnoreCase)) hasFlawTag = true;
                    }
                }
            }

            return result;
        }

        private static List<string> RollMultipleLikedTags(
            string buyerFaction,
            OccupationEntry occupation,
            int desiredCount,
            int ministryTier,
            bool useL1OrderTemplate,
            out string dislikedTag)
        {
            var likedResult = new List<string>(Math.Max(1, desiredCount));
            dislikedTag = string.Empty;
            var defs = GetEffectiveTagDefinitions();
            if (defs.Count == 0) return likedResult;

            HashSet<string> configuredTraitIds = null;
            if (useL1OrderTemplate && desiredCount > 1 && WildeTagPoolConfig.Current?.Tags != null)
            {
                configuredTraitIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in WildeTagPoolConfig.Current.Tags)
                {
                    if (entry != null) configuredTraitIds.Add(entry.TagId);
                }
            }

            var likePool = new List<DispatchTagDefinition>();
            var traitPool = new List<DispatchTagDefinition>();
            for (int i = 0; i < defs.Count; i++)
            {
                var d = defs[i];
                if (d == null || !d.CanBeLiked) continue;
                if (WildeDimensionConfig.IsMigratedLegacyTag(d.TagId)) continue;
                if (!useL1OrderTemplate || WildeDimensionConfig.TryGetDimensionTierIndex(d.TagId, out _, out _))
                {
                    likePool.Add(d);
                }
                else if (configuredTraitIds?.Contains(d.TagId) == true &&
                         !string.Equals(d.Category, WildeEquipmentConfig.EquipmentCategory, StringComparison.OrdinalIgnoreCase))
                {
                    traitPool.Add(d);
                }
            }
            if (!useL1OrderTemplate && likePool.Count == 0) likePool = new List<DispatchTagDefinition>(defs);

            // 人脉 3：L1 仅对维度池计算高档阈值；共用入口保留原池及权重。
            float highTierThreshold = float.MaxValue;
            float highTierMult = 1.0f;
            if (ministryTier >= 3 && likePool.Count > 0)
            {
                highTierMult = Mathf.Max(1.0f, WildeBalanceConfig.Current.Operations.Ministry3HighTierWeightMultiplier);
                var bonuses = new List<float>(likePool.Count);
                for (int i = 0; i < likePool.Count; i++)
                {
                    bonuses.Add(WildePricingAndDeploymentService.GetEffectiveTagLikedBonus(likePool[i].TagId));
                }
                bonuses.Sort((a, b) => b.CompareTo(a));
                int cutoffIdx = Math.Max(0, (bonuses.Count + 2) / 3 - 1);
                highTierThreshold = bonuses[Math.Min(cutoffIdx, bonuses.Count - 1)];
            }

            var chosenDefs = new List<DispatchTagDefinition>(Math.Max(1, desiredCount));
            var workingPool = new List<DispatchTagDefinition>(likePool);
            int targetCount = Math.Max(1, desiredCount);

            for (int c = 0; c < targetCount && workingPool.Count > 0; c++)
            {
                var picked = PickWeightedTag(workingPool, d =>
                {
                    float fMult = (d.FactionLikedWeights != null && !string.IsNullOrEmpty(buyerFaction) &&
                                   d.FactionLikedWeights.TryGetValue(buyerFaction, out float fw))
                        ? fw
                        : 1.0f;
                    // 职业 Tag 倾向只偏置喜好掷骰权重，不锁死、不动议价乘区（OCCUPATION_BUYERS 红线 1）
                    float occBias = WildeOccupationConfig.GetTagBiasMultiplier(occupation, d.TagId);
                    float tierBoost = 1.0f;
                    if (ministryTier >= 3 && highTierMult > 1.0f && (!useL1OrderTemplate || c == 0))
                    {
                        float b = WildePricingAndDeploymentService.GetEffectiveTagLikedBonus(d.TagId);
                        if (b >= highTierThreshold) tierBoost = highTierMult;
                    }
                    return Mathf.Max(0.01f, d.PoolWeight * fMult * occBias * tierBoost);
                });
                if (picked == null) break;

                chosenDefs.Add(picked);
                likedResult.Add(picked.TagId);

                // L1 第一条固定从维度池抽取；其余改从固有特质池抽，不回补维度。
                if (useL1OrderTemplate && c == 0) workingPool = traitPool;
                workingPool.RemoveAll(cand =>
                    cand == null ||
                    string.Equals(cand.TagId, picked.TagId, StringComparison.OrdinalIgnoreCase) ||
                    AreTagsOpposite(picked, cand));
            }

            var dislikePool = new List<DispatchTagDefinition>();
            for (int i = 0; i < defs.Count; i++)
            {
                var d = defs[i];
                if (d == null || !d.CanBeDisliked) continue;
                if (WildeDimensionConfig.IsMigratedLegacyTag(d.TagId)) continue;
                bool inLiked = false;
                for (int k = 0; k < chosenDefs.Count; k++)
                {
                    if (string.Equals(d.TagId, chosenDefs[k].TagId, StringComparison.OrdinalIgnoreCase))
                    {
                        inLiked = true;
                        break;
                    }
                }
                if (!inLiked) dislikePool.Add(d);
            }

            var dislikedDef = PickWeightedTag(dislikePool, d =>
            {
                float fMult = (d.FactionDislikedWeights != null && !string.IsNullOrEmpty(buyerFaction) &&
                               d.FactionDislikedWeights.TryGetValue(buyerFaction, out float fw))
                    ? fw
                    : 1.0f;
                bool hasOpp = false;
                for (int k = 0; k < chosenDefs.Count; k++)
                {
                    if (AreTagsOpposite(chosenDefs[k], d))
                    {
                        hasOpp = true;
                        break;
                    }
                }
                float oppBoost = hasOpp ? 1.5f : 1.0f;
                return Mathf.Max(0.01f, d.PoolWeight * fMult * oppBoost);
            });
            if (dislikedDef != null) dislikedTag = dislikedDef.TagId;

            return likedResult;
        }

        public static List<string> GetEffectiveOrderLikedTags(DeploymentBuyerOrder order)
        {
            if (order == null) return new List<string>();
            if (order.LikedTags != null && order.LikedTags.Count > 0) return order.LikedTags;
            if (!string.IsNullOrEmpty(order.LikedTag)) return new List<string> { order.LikedTag };
            return new List<string>();
        }

        private static string PickTagDialogueLine(
            DispatchTagDefinition def,
            Dictionary<string, List<string>> lineMap,
            string faction,
            string fallback,
            params object[] args)
        {
            if (def == null || lineMap == null || lineMap.Count == 0) return fallback;

            List<string> candidates = null;
            if (!string.IsNullOrEmpty(faction) && lineMap.TryGetValue(faction, out var fList) && fList != null && fList.Count > 0)
            {
                candidates = fList;
            }
            else if (lineMap.TryGetValue("default", out var dList) && dList != null && dList.Count > 0)
            {
                candidates = dList;
            }

            if (candidates == null || candidates.Count == 0) return fallback;
            string picked = candidates[UnityEngine.Random.Range(0, candidates.Count)];
            return WildeText.ResolveEntry(def.OwnerModId, picked, fallback, args);
        }

        /// <summary>
        /// 严格按雇主阵营从原版 SpriteDict 对应阵营纯人类池抽取立绘（支持职业可选 sprite_pool 覆写），杜绝身份与立绘错配
        /// </summary>
        public static string GetSpriteNameForFaction(string buyerFaction, string spritePoolOverride = null)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(spritePoolOverride))
                {
                    string pool = spritePoolOverride.Trim().ToLowerInvariant();
                    if (pool == "upper") return SpriteDict.GetRandomUpperSpriteName();
                    if (pool == "bm" || pool == "shady") return SpriteDict.GetRandomShadySpriteName();
                    if (pool == "rev") return SpriteDict.GetRandomRevSpriteName();
                    if (pool == "lower") return SpriteDict.GetRandomLowerLevelSpriteName();
                    if (pool == "med") return SpriteDict.GetRandomMedSpriteName();
                    if (pool == "eng") return SpriteDict.GetRandomEngSpriteName();
                    if (pool == "merc") return SpriteDict.GetRandomMercSpriteName();
                    if (pool == "farmer") return SpriteDict.GetRandomFarmerSpriteName();
                    if (pool == "chef") return SpriteDict.GetRandomChefSpriteName();
                    if (pool == "scav") return SpriteDict.GetRandomScavSpriteName();
                    if (pool == "miner") return SpriteDict.GetRandomMinerSpriteName();
                    if (pool == "courier") return SpriteDict.GetCourrierSpriteName();
                    if (pool == "cartel") return SpriteDict.GetCartelHandlerSpriteName();
                }

                if (string.Equals(buyerFaction, "FACTION_UPPER_LEVEL", StringComparison.OrdinalIgnoreCase))
                    return SpriteDict.GetRandomUpperSpriteName();
                if (string.Equals(buyerFaction, "FACTION_BLACK_MARKET", StringComparison.OrdinalIgnoreCase))
                    return SpriteDict.GetRandomShadySpriteName();
                if (string.Equals(buyerFaction, "FACTION_REVOLUTION", StringComparison.OrdinalIgnoreCase))
                    return SpriteDict.GetRandomRevSpriteName();
                return SpriteDict.GetRandomLowerLevelSpriteName();
            }
            catch
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// 解析单位种族/类型显示名（人类 -> "人类"；支持 L2/L3 注册的非人类物种，如性偶/伪人等）
        /// </summary>
        public static string GetRaceDisplayName(string unitTypeId)
        {
            string normalized = string.IsNullOrWhiteSpace(unitTypeId) ? "human" : unitTypeId.Trim().ToLowerInvariant();
            string locKey = $"wilde_race_{normalized}";
            if (WildeText.HasKey(locKey))
            {
                return WildeText.Get(locKey);
            }
            if (ModEntry.DispatchRegistry != null &&
                ModEntry.DispatchRegistry.TryGetUnitType(normalized, out var def) &&
                def != null &&
                !string.IsNullOrWhiteSpace(def.DisplayName))
            {
                return def.DisplayName;
            }
            return string.Equals(normalized, "human", StringComparison.OrdinalIgnoreCase) ? "人类" : normalized;
        }

        private static string GetFactionShortCode(string faction)
        {
            if (string.Equals(faction, "FACTION_UPPER_LEVEL", StringComparison.OrdinalIgnoreCase)) return "ul";
            if (string.Equals(faction, "FACTION_BLACK_MARKET", StringComparison.OrdinalIgnoreCase)) return "bm";
            if (string.Equals(faction, "FACTION_REVOLUTION", StringComparison.OrdinalIgnoreCase)) return "rev";
            return "ll";
        }

        private static string RollBuyerPersona()
        {
            // 普通人 ~55%，六档怪癖共 ~45%（符合 STYLE_CARD §八 v2）
            float r = UnityEngine.Random.value;
            if (r < 0.55f) return "plain";
            if (r < 0.63f) return "chatty";
            if (r < 0.71f) return "hasty";
            if (r < 0.79f) return "jaded";
            if (r < 0.86f) return "picky";
            if (r < 0.93f) return "storyteller";
            return "poser";
        }

        private static string ResolveBuyerRequestText(
            List<string> likedTags, string buyerFaction, int requestedDays, string persona, bool useL1OrderTemplate)
        {
            string primaryTag = (likedTags != null && likedTags.Count > 0) ? likedTags[0] : string.Empty;
            string baseText = ResolveBuyerRequestText(primaryTag, buyerFaction, requestedDays, persona);
            if (likedTags == null || likedTags.Count <= 1) return baseText;

            var extraNames = new List<string>(likedTags.Count - 1);
            for (int i = 1; i < likedTags.Count; i++)
            {
                if (string.IsNullOrEmpty(likedTags[i])) continue;
                extraNames.Add(GetTagDisplayName(likedTags[i]));
            }
            if (extraNames.Count == 0) return baseText;

            if (!useL1OrderTemplate && string.Equals(persona, "hasty", StringComparison.OrdinalIgnoreCase))
            {
                return baseText + "|" + WildeText.Get("wilde_negot_extra_condition_hasty", string.Join("、", extraNames));
            }

            var sb = new System.Text.StringBuilder(baseText);
            for (int i = 0; i < extraNames.Count; i++)
            {
                sb.Append('|').Append(useL1OrderTemplate ? WildeText.Get("wilde_negot_liked", extraNames[i])
                    : WildeText.Get("wilde_negot_extra_condition", extraNames[i]));
            }
            return sb.ToString();
        }

        private static string ResolveBuyerRequestText(string likedTag, string buyerFaction, int requestedDays, string persona)
        {
            string fCode = GetFactionShortCode(buyerFaction);
            string safePersona = string.IsNullOrEmpty(persona) ? "plain" : persona;
            string genericKeyPrefix = $"wilde_line_buyer_req_generic_{fCode}";
            string genericFallback = WildeText.HasKey($"{genericKeyPrefix}_1")
                ? WildeText.Pick(genericKeyPrefix, 2, requestedDays)
                : $"急活，缺人手，借个靠谱的 {requestedDays} 天。|要求在平板上。";

            // 1. 最高优先级：子 Mod 通过 ILaborDispatchApi.RegisterLineOverride 注册的专属台词
            if (ModEntry.DispatchRegistry != null)
            {
                string overrideByTag = ModEntry.DispatchRegistry.ResolveLine($"buyer_request_{likedTag}", buyerFaction, "request", string.Empty);
                if (!string.IsNullOrEmpty(overrideByTag))
                {
                    return WildeText.SafeFormat(overrideByTag, requestedDays);
                }
                string overrideGeneral = ModEntry.DispatchRegistry.ResolveLine("buyer_request", buyerFaction, likedTag, string.Empty);
                if (!string.IsNullOrEmpty(overrideGeneral))
                {
                    return WildeText.SafeFormat(overrideGeneral, requestedDays);
                }
            }

            // 2. 次优先级：槽位拼凑引擎（命中内置三主语变体锚池时动态拼装：persona 开场 + 场景 opener + 三主语锚 + 尾刺 / 急性子整链 burst）
            if (!string.IsNullOrEmpty(likedTag) && WildeText.HasKey($"wilde_tag_{likedTag}_anchor_1"))
            {
                // 急性子整链替换为单句 burst（无开场无尾刺）
                if (string.Equals(safePersona, "hasty", StringComparison.OrdinalIgnoreCase))
                {
                    string burstKey = $"wilde_persona_hasty_burst_{likedTag}";
                    if (WildeText.HasKey(burstKey))
                    {
                        return WildeText.Get(burstKey, requestedDays);
                    }
                }

                var parts = new List<string>(5);
                bool hasPersona = !string.Equals(safePersona, "plain", StringComparison.OrdinalIgnoreCase);
                bool emittedPersonaOpener = false;

                // 2a. Persona 开场（非普通人：50% 掷出；其中 20% 回头客变体 catch）
                if (hasPersona && UnityEngine.Random.value < 0.50f)
                {
                    string pOpenKey = (UnityEngine.Random.value < 0.20f && WildeText.HasKey($"wilde_persona_{safePersona}_catch_1"))
                        ? WildeText.Get($"wilde_persona_{safePersona}_catch_1")
                        : (WildeText.HasKey($"wilde_persona_{safePersona}_opener_1")
                            ? WildeText.Pick($"wilde_persona_{safePersona}_opener", 2)
                            : string.Empty);
                    if (!string.IsNullOrEmpty(pOpenKey))
                    {
                        parts.Add(pOpenKey);
                        emittedPersonaOpener = true;
                    }
                }

                // 2b. Tag×阵营场景首句槽（默认 80% 掷出；已有 persona 开场时降为 60% 避免链过长，支持配置调参）
                var opsBal = WildeBalanceConfig.Current.Operations;
                float opChance = emittedPersonaOpener
                    ? opsBal.BuyerOpenerChanceWithPersona
                    : opsBal.BuyerOpenerChanceDefault;
                string opPrefix = $"wilde_tag_{likedTag}_op_{fCode}";
                if (UnityEngine.Random.value < opChance && WildeText.HasKey($"{opPrefix}_1"))
                {
                    parts.Add(WildeText.Pick(opPrefix, 2));
                }

                // 2c. 话痨专属 40% 跑题插话槽
                if (string.Equals(safePersona, "chatty", StringComparison.OrdinalIgnoreCase) &&
                    UnityEngine.Random.value < 0.40f &&
                    WildeText.HasKey("wilde_persona_chatty_aside_1"))
                {
                    parts.Add(WildeText.Pick("wilde_persona_chatty_aside", 2));
                }

                // 2d. 业务句锚（必出、永不拼装，三主语变体随机承载 {0} 与 Tag 语义）
                parts.Add(WildeText.Pick($"wilde_tag_{likedTag}_anchor", 3, requestedDays));

                // 2e. 尾刺槽（场面人 60% 用“以上。”；其余 50% 概率按 3:2 比例从阵营通用池/Tag专属池抽取）
                if (string.Equals(safePersona, "poser", StringComparison.OrdinalIgnoreCase) &&
                    UnityEngine.Random.value < 0.60f &&
                    WildeText.HasKey("wilde_persona_poser_close_1"))
                {
                    parts.Add(WildeText.Get("wilde_persona_poser_close_1"));
                }
                else if (UnityEngine.Random.value < 0.50f)
                {
                    bool pickTagTail = UnityEngine.Random.value < 0.40f && WildeText.HasKey($"wilde_tag_{likedTag}_tail_1");
                    if (pickTagTail)
                    {
                        parts.Add(WildeText.Get($"wilde_tag_{likedTag}_tail_1"));
                    }
                    else if (WildeText.HasKey($"wilde_tail_{fCode}_1"))
                    {
                        parts.Add(WildeText.Pick($"wilde_tail_{fCode}", 3));
                    }
                }

                return string.Join("|", parts);
            }

            // 3. 兼容外部自定义/L2 Tag 档案自带的阵营/默认委托台词（跨 Mod 按 OwnerModId 解析 key:）
            if (!string.IsNullOrEmpty(likedTag) &&
                ModEntry.DispatchRegistry != null &&
                ModEntry.DispatchRegistry.TryGetTagDefinition(likedTag, out var tagDef) &&
                tagDef != null)
            {
                string tagLine = PickTagDialogueLine(tagDef, tagDef.BuyerRequestLines, buyerFaction, string.Empty, requestedDays);
                if (!string.IsNullOrEmpty(tagLine))
                {
                    return tagLine;
                }
            }

            // 4. 回退：按阵营口吻通用开场白
            return genericFallback;
        }

        private static string ResolveBuyerReactionText(string state, string matchedTag, string buyerFaction, string persona)
        {
            string fCode = GetFactionShortCode(buyerFaction);
            string safePersona = string.IsNullOrEmpty(persona) ? "plain" : persona;

            // 急性子极简反应
            if (string.Equals(safePersona, "hasty", StringComparison.OrdinalIgnoreCase))
            {
                if (state == "liked" && WildeText.HasKey("wilde_persona_hasty_likpre_1"))
                    return WildeText.Get("wilde_persona_hasty_likpre_1");
                if (state == "disliked" && WildeText.HasKey("wilde_persona_hasty_dispre_1"))
                    return WildeText.Get("wilde_persona_hasty_dispre_1");
            }

            string genericFallbackKey = $"wilde_line_buyer_{state}_{fCode}";
            string hardcodedFallback = state == "disliked"
                ? "我不喜欢这个人的风格，我不会给很多钱。"
                : (state == "liked"
                    ? "太合我胃口了！价格我已经开在交易平板上了。"
                    : "这位还可以，报价已经在交易平板上算好了。");

            string factionFallback = WildeText.HasKey($"{genericFallbackKey}_1")
                ? WildeText.Pick(genericFallbackKey, 2)
                : hardcodedFallback;

            string coreLine = string.Empty;

            // 1. 子 Mod RegisterLineOverride 优先
            if (ModEntry.DispatchRegistry != null)
            {
                string byTag = !string.IsNullOrEmpty(matchedTag)
                    ? ModEntry.DispatchRegistry.ResolveLine($"buyer_{state}_{matchedTag}", buyerFaction, state, string.Empty)
                    : string.Empty;
                if (!string.IsNullOrEmpty(byTag)) coreLine = byTag;

                if (string.IsNullOrEmpty(coreLine))
                {
                    string byState = ModEntry.DispatchRegistry.ResolveLine($"buyer_{state}", buyerFaction, state, string.Empty);
                    if (!string.IsNullOrEmpty(byState)) coreLine = byState;
                }
            }

            // 2. 命中 Tag 档案的专属喜好/厌恶槽点台词
            if (string.IsNullOrEmpty(coreLine) &&
                !string.IsNullOrEmpty(matchedTag) &&
                ModEntry.DispatchRegistry != null &&
                ModEntry.DispatchRegistry.TryGetTagDefinition(matchedTag, out var tagDef) &&
                tagDef != null)
            {
                var map = state == "disliked" ? tagDef.BuyerDislikedLines : (state == "liked" ? tagDef.BuyerLikedLines : null);
                coreLine = PickTagDialogueLine(tagDef, map, buyerFaction, string.Empty);
            }

            // 3. 按阵营口吻回退（下层 / 黑市 / 上层 / 革命军）
            if (string.IsNullOrEmpty(coreLine))
            {
                coreLine = factionFallback;
            }

            // 4. 带 persona 时 50% 概率加前缀修饰（likpre / dispre）
            if (!string.Equals(safePersona, "plain", StringComparison.OrdinalIgnoreCase) &&
                (state == "liked" || state == "disliked") &&
                UnityEngine.Random.value < 0.50f)
            {
                string preKey = state == "liked"
                    ? $"wilde_persona_{safePersona}_likpre_1"
                    : $"wilde_persona_{safePersona}_dispre_1";
                if (WildeText.HasKey(preKey))
                {
                    return WildeText.Get(preKey) + "|" + coreLine;
                }
            }

            return coreLine;
        }

        public static void ClearSessionCaches()
        {
            ActiveBuyerOrders.Clear();
            ActiveRecruitOffers.Clear();
            ActiveQuoteOverrides.Clear();
            BarterContractCandidates.Clear();
            _pendingAcceptedBarterContainer = null;
            _pendingAcceptedBarterCandidate = null;
            QueuedReturnEmployeeIds.Clear();
            _lastReturnInjectDay = -1;
            _lastNormalInjectDay = -1;
            _lastRenewalInjectDay = -1;
            LegacyBridgeTagDisplayNames.Clear();
        }

        public static void ClearDailyReturnQueueGuard()
        {
            QueuedReturnEmployeeIds.Clear();
        }

        private static bool IsEmployeeReturnAlreadyQueued(StoreClientManager manager, string empId)
        {
            if (string.IsNullOrEmpty(empId)) return true;
            if (QueuedReturnEmployeeIds.Contains(empId)) return true;

            try
            {
                if (PlayerStore.HasInstance && PlayerStore.Instance?.currentClientInstance != null)
                {
                    var cur = PlayerStore.Instance.currentClientInstance.GetClientBlueprint();
                    if (cur != null && cur.identifier != null &&
                        cur.identifier.StartsWith("wilde_return_", StringComparison.OrdinalIgnoreCase) &&
                        cur.identifier.IndexOf(empId, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }

                if (manager?.clientStack != null)
                {
                    foreach (var c in manager.clientStack)
                    {
                        if (c != null && c.identifier != null &&
                            c.identifier.StartsWith("wilde_return_", StringComparison.OrdinalIgnoreCase) &&
                            c.identifier.IndexOf(empId, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }

            return false;
        }

        private static int GetCurrentGameDay()
        {
            return WildeHumanMod.Api.VanillaSecurityBridge.GetCurrentDay();
        }

        public static string GetTagDisplayName(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return "无";
            string canonical = WildeTagPoolConfig.ResolveAlias(tag);
            if (ModEntry.DispatchRegistry != null &&
                ModEntry.DispatchRegistry.TryGetTagDefinition(canonical, out var def) &&
                def != null)
            {
                string label = WildeTagPoolConfig.ResolveDisplayName(def);
                return !string.IsNullOrEmpty(label) ? label : canonical;
            }
            if (LegacyBridgeTagDisplayNames.TryGetValue(canonical, out var legacyName) && !string.IsNullOrEmpty(legacyName))
            {
                return legacyName;
            }
            return canonical;
        }

        public static bool TryGetBuyerOrder(StoreClient client, out DeploymentBuyerOrder order)
        {
            if (client != null && ActiveBuyerOrders.TryGetValue(client, out order) && order != null)
            {
                return true;
            }
            order = null;
            return false;
        }

        public static bool TryGetRecruitOffer(StoreClient client, out RecruitCandidateOffer offer)
        {
            if (client != null && ActiveRecruitOffers.TryGetValue(client, out offer) && offer != null)
            {
                return true;
            }
            offer = null;
            return false;
        }

        public static bool TryGetActiveQuotePrice(GameItem item, out int price)
        {
            if (item != null && ActiveQuoteOverrides.TryGetValue(item, out price))
            {
                return true;
            }
            price = 0;
            return false;
        }

        #region 每日客流注入（按游戏天号防重）

        public static void OnGenerateCustomerVeryEarly_Returns(StoreClientManager manager)
        {
            if (manager == null) return;
            int day = GetCurrentGameDay();
            if (day >= 0 && _lastReturnInjectDay == day) return;

            var save = WildeSaveRepository.Current;
            if (save.PendingReturns == null || save.PendingReturns.Count == 0) return;

            var bal = WildeBalanceConfig.Current.Operations;
            var validIds = new List<string>();
            foreach (var id in save.PendingReturns)
            {
                if (!string.IsNullOrEmpty(id) &&
                    save.Employees.ContainsKey(id) &&
                    !validIds.Contains(id) &&
                    !IsEmployeeReturnAlreadyQueued(manager, id))
                {
                    validIds.Add(id);
                }
            }
            if (validIds.Count == 0)
            {
                save.PendingReturns.RemoveAll(id => string.IsNullOrEmpty(id) || !save.Employees.ContainsKey(id));
                return;
            }

            if (day >= 0) _lastReturnInjectDay = day;

            // 无论归还人数多少，统一进行集体分批归还：每批容器上限读配置，立绘代表数封顶 3 人（原版柜台最多 3 站位）；
            // 多批时按倒序插入队首（AddNextClient），确保严格按「批 1 → 批 2 → ... → 雇主/常规客 → 续约」顺序接待。
            int maxPerBatch = Math.Max(1, bal.BatchReturnMaxContainers);
            var batches = new List<List<string>>();
            for (int i = 0; i < validIds.Count; i += maxPerBatch)
            {
                int count = Math.Min(maxPerBatch, validIds.Count - i);
                batches.Add(validIds.GetRange(i, count));
            }
            for (int bIdx = batches.Count - 1; bIdx >= 0; bIdx--)
            {
                var batch = batches[bIdx];
                foreach (var bid in batch) QueuedReturnEmployeeIds.Add(bid);
                manager.AddNextClient(CreateReturnClient(batch, isCollective: batch.Count > 1));
            }
        }

        public static void OnGenerateCustomerNormal(StoreClientManager manager)
        {
            if (manager == null) return;
            if (!WildeTechTree.IsMinistry1Unlocked) return;

            int day = GetCurrentGameDay();
            if (day >= 0 && _lastNormalInjectDay == day) return;
            if (day >= 0) _lastNormalInjectDay = day;

            var ops = WildeBalanceConfig.Current.Operations;

            // 1. 遵循原版招牌效果：仅扫描放置于店前展示橱窗（showcaseElement）内的可变色人力灯牌
            var activeSigns = WildeItemRegistry.GetActiveShowcaseColorSigns();
            bool hasSolicitSign = false;
            bool hasRecruitSign = false;
            for (int i = 0; i < activeSigns.Count; i++)
            {
                if (WildeItemRegistry.IsColorSignRecruitMode(activeSigns[i]))
                {
                    hasRecruitSign = true;
                }
                else
                {
                    hasSolicitSign = true;
                }
            }

            // 粉红招揽灯牌：按配置概率与人数生成外派雇主（即使店内暂无在库员工也照常生成）
            if (hasSolicitSign && (ops.SignSolicitDailyChance >= 1f || UnityEngine.Random.value < ops.SignSolicitDailyChance))
            {
                int buyerCount = Math.Max(1, ops.SignSolicitBuyersCount);
                for (int i = 0; i < buyerCount; i++)
                {
                    manager.AddClient(CreateNativeDeploymentBuyerClient());
                }
            }

            // 蓝色招募灯牌：按配置概率与人数生成求职签约者
            if (hasRecruitSign && (ops.SignRecruitDailyChance >= 1f || UnityEngine.Random.value < ops.SignRecruitDailyChance))
            {
                int recruitCount = Math.Max(1, ops.SignRecruitCandidatesCount);
                for (int i = 0; i < recruitCount; i++)
                {
                    manager.AddClient(CreateRecruitCandidateClient());
                }
            }

            // 2. 同行商人（职业补给 + 灰字回收）：解锁人脉 1 后每周一（day % 7 == 1）固定来访一次
            if (day > 0 && ops.PeerMerchantWeekday >= 0)
            {
                int targetWeekday = ((ops.PeerMerchantWeekday % 7) + 7) % 7;
                if ((day % 7) == targetWeekday &&
                    (ops.PeerMerchantDailyChanceOnWeekday >= 1f || UnityEngine.Random.value < ops.PeerMerchantDailyChanceOnWeekday))
                {
                    manager.AddClient(WildeSupplyAndVendorService.CreatePeerMerchantClient());
                }
            }
        }

        public static void OnGenerateCustomerVeryLate_Renewals(StoreClientManager manager)
        {
            if (manager == null) return;
            int day = GetCurrentGameDay();
            if (day >= 0 && _lastRenewalInjectDay == day) return;

            var save = WildeSaveRepository.Current;
            if (save.PendingRenewals == null || save.PendingRenewals.Count == 0) return;

            if (day >= 0) _lastRenewalInjectDay = day;

            foreach (var empId in new List<string>(save.PendingRenewals))
            {
                if (!save.Employees.TryGetValue(empId, out var emp) || emp == null) continue;
                if (emp.VisualTier == EmployeeVisualTier.Grey_Dead || emp.IsDeployed) continue;
                // 续约客挂在当日队尾（AddClient），符合「早归还 → 中段业务 → 队尾续约」顺序
                manager.AddClient(CreateRenewalClient(empId));
            }
        }

        #endregion

        #region 1. 原生人力外派雇主（严格限额、原版预算、精准报价与红字硬拒单）

        private static StoreClient CreateNativeDeploymentBuyerClient()
        {
            // 仍经过公开无参入口，以保留下游 Harmony 的 Tag 池过滤。
            bool previous = _useL1TemplateForNextBuyer;
            _useL1TemplateForNextBuyer = true;
            try
            {
                return CreateDeploymentBuyerClient();
            }
            finally
            {
                _useL1TemplateForNextBuyer = previous;
            }
        }

        public static StoreClient CreateDeploymentBuyerClient()
        {
            // 进入后立即消费标记，后续回调重入公开入口仍走共享旧模板。
            bool useL1OrderTemplate = _useL1TemplateForNextBuyer;
            _useL1TemplateForNextBuyer = false;
            var bal = WildeBalanceConfig.Current;
            var ops = bal.Operations;

            int minDays = Math.Max(1, ops.BuyerRequestedDaysMin);
            int maxDays = Math.Max(minDays, ops.BuyerRequestedDaysMax);
            int requestedDays = UnityEngine.Random.Range(minDays, maxDays + 1);

            // 先决定雇主阵营（下层区 40% / 黑市 25% / 上层区 20% / 革命军 15%），再掷出职业与 Persona，职业仅偏置喜好 Tag 掷骰
            float roll = UnityEngine.Random.value;
            string buyerFaction = roll < 0.40f
                ? "FACTION_LOWER_LEVEL"
                : (roll < 0.65f
                    ? "FACTION_BLACK_MARKET"
                    : (roll < 0.85f ? "FACTION_UPPER_LEVEL" : "FACTION_REVOLUTION"));
            string persona = RollBuyerPersona();
            var occupation = WildeOccupationConfig.RollForFaction(buyerFaction);
            string occupationName = WildeOccupationConfig.ResolveDisplayName(occupation);
            if (string.IsNullOrWhiteSpace(occupationName))
            {
                occupationName = WildePricingAndDeploymentService.GetFactionLabel(buyerFaction);
            }

            int ministryTier = WildeTechTree.GetMinistryTier();
            int maxConds = Math.Min(Math.Max(1, ops.MaxConditionsPerOrder), ministryTier >= 3 ? 3 : (ministryTier == 2 ? 2 : 1));
            int actualConds = 1;
            if (maxConds >= 3 && UnityEngine.Random.value < ops.MultiConditionChanceT3)
            {
                actualConds = 3;
            }
            else if (maxConds >= 2 && UnityEngine.Random.value < ops.MultiConditionChanceT2)
            {
                actualConds = 2;
            }

            var likedTags = RollMultipleLikedTags(buyerFaction, occupation, actualConds, ministryTier, useL1OrderTemplate, out string disliked);
            string liked = likedTags.Count > 0 ? likedTags[0] : string.Empty;
            bool riskBuyer = UnityEngine.Random.value < ops.BuyerRiskChance;

            int maxEmps = Math.Max(1, ops.BuyerMaxEmployeesPerOrder);
            int budget = Mathf.Max(
                100,
                Mathf.RoundToInt(bal.PricingAndEconomy.UnifiedHumanDailyPrice * requestedDays * ops.BuyerBudgetMargin * maxEmps * 1.5f)
            );

            var order = new DeploymentBuyerOrder
            {
                RequestedDays = requestedDays,
                MaxEmployees = maxEmps,
                SoldCount = 0,
                RemainingBudget = budget,
                BuyerFaction = buyerFaction,
                Persona = persona,
                OccupationId = occupation != null ? occupation.OccupationId : string.Empty,
                OccupationDisplayName = occupationName,
                LikedTag = liked,
                DislikedTag = disliked,
                UseL1OrderTemplate = useL1OrderTemplate,
                LikedTags = new List<string>(likedTags),
                LikedTagList = new List<string>(likedTags),
                DislikedTagList = string.IsNullOrEmpty(disliked) ? new List<string>() : new List<string> { disliked },
                RiskBuyer = riskBuyer
            };

            var client = new StoreClient();
            client.AddTag("wilde_client_deployment_buyer");
            client.clientFaction = buyerFaction;
            client.displayName = occupationName;
            client.realName = occupationName;
            string buyerSprite = GetSpriteNameForFaction(buyerFaction, occupation?.SpritePool);
            if (!string.IsNullOrEmpty(buyerSprite))
            {
                client.spriteName = buyerSprite;
                client.possibleSprites = new List<string> { buyerSprite };
            }
            client.clientIntent = StoreClient.ClientIntent.BUY;
            client.clientBuyingTagList = new List<string> { WildeItemIds.TagEmployeeContainer };
            client.isMultiBuyDisabled = maxEmps <= 1;
            client.useClientBudget = true;
            client.SetClientBudget(budget);
            client.acceptRetailMarkup = false;
            client.buyPriceModifier = 0;
            client.isBargainAvailable = true;
            client.dismissable = true;

            string requestText = ResolveBuyerRequestText(likedTags, buyerFaction, requestedDays, persona, useL1OrderTemplate);
            client.mainDialogue = WildeText.BuildMultiSentenceDialogue(client.displayName, requestText);

            string neutralText = ResolveBuyerReactionText("neutral", string.Empty, buyerFaction, persona);
            client.placeRightItemWhenSellingToDialogue = WildeText.BuildMultiSentenceDialogue(client.displayName, neutralText);

            string fCode = GetFactionShortCode(buyerFaction);
            string wrongText = (string.Equals(persona, "hasty", StringComparison.OrdinalIgnoreCase) && WildeText.HasKey("wilde_persona_hasty_wrong_1"))
                ? WildeText.Get("wilde_persona_hasty_wrong_1")
                : (WildeText.HasKey($"wilde_line_buyer_wrong_{fCode}_1")
                    ? WildeText.Pick($"wilde_line_buyer_wrong_{fCode}", 2)
                    : "这位状态不对，换一个。");
            client.placedWrongItemWhenSellingToDialogue = WildeText.BuildMultiSentenceDialogue(client.displayName, wrongText);

            string acceptText = (string.Equals(persona, "hasty", StringComparison.OrdinalIgnoreCase) && WildeText.HasKey("wilde_persona_hasty_accept_1"))
                ? WildeText.Get("wilde_persona_hasty_accept_1")
                : (WildeText.HasKey($"wilde_line_buyer_accept_{fCode}_1")
                    ? WildeText.Pick($"wilde_line_buyer_accept_{fCode}", 2, requestedDays)
                    : "合作愉快！到期我会按时送回来的。");
            client.acceptDealDialogue = WildeText.SetChainPriority(
                WildeText.BuildMultiSentenceDialogue(client.displayName, acceptText),
                5
            );
            client.acceptDealDialogueLastLine = WildeText.GetLastDialogueNode(client.acceptDealDialogue);
            client.allDoneDialogue = WildeText.SetChainPriority(
                StoreClientDialogList.GetRandomDialogDone().SetEndAction(() =>
                {
                    if (PlayerStore.HasInstance && PlayerStore.Instance != null)
                    {
                        PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
                    }
                }),
                5
            );

            client.willAcceptItem = item => EvaluateBuyerAcceptance(client, item, out _, out _);

            client.onItemAddedToWeighted = item =>
            {
                if (item == null || !item.IsTag(WildeItemIds.TagEmployeeContainer)) return;
                NotifyItemPlacedOnBuyerTable(client, item);
                UpdateBuyerReactionDialogue(client, order, item);
            };
            client.onItemRemovedToWeighted = item => NotifyItemRemovedFromBuyerTable(client, item);

            client.onItemBought = (item, cost) => HandleSoldItemToActiveBuyer(client, item, cost);
            client.onItemSold = (item, cost) => HandleSoldItemToActiveBuyer(client, item, cost);

            client.OnDismiss = () =>
            {
                if (ActiveBuyerOrders.TryGetValue(client, out var o) && o != null)
                {
                    foreach (var it in o.TableItemsOrdered)
                    {
                        if (it != null) ActiveQuoteOverrides.Remove(it);
                    }
                    o.TableItemsOrdered.Clear();
                    o.EvalCache.Clear();
                }
                ActiveBuyerOrders.Remove(client);
            };

            ActiveBuyerOrders[client] = order;
            client.CompleteClientCreation(true);
            return client;
        }

        /// <summary>
        /// 同源五项强制校验（存活/疲惫/伤情/饥渴/契约）与种族校验，供交易平板实时绿红行与柜台拒收逻辑共用，确保 UI 与机制锁永不背离
        /// </summary>
        public static void EvaluateBuyerMandatoryFlags(
            DeploymentBuyerOrder order,
            EmployeeContainerData emp,
            out bool raceOk,
            out bool aliveOk,
            out bool fatigueOk,
            out bool injuryOk,
            out bool vitalsOk,
            out bool contractOk)
        {
            if (emp == null)
            {
                raceOk = aliveOk = fatigueOk = injuryOk = vitalsOk = contractOk = false;
                return;
            }

            WildeEmployeeContainerService.RefreshVisualTier(emp);
            string empRace = string.IsNullOrWhiteSpace(emp.UnitTypeId) ? "human" : emp.UnitTypeId.Trim();
            raceOk = order == null ||
                     string.IsNullOrWhiteSpace(order.RequiredUnitTypeId) ||
                     string.Equals(empRace, order.RequiredUnitTypeId, StringComparison.OrdinalIgnoreCase);

            aliveOk = emp.VisualTier != EmployeeVisualTier.Grey_Dead;
            fatigueOk = emp.FatigueDaysRemaining <= 0;
            injuryOk = !emp.HasDrugOverdoseInjury &&
                       (emp.HealthConditions == null ||
                        (!emp.HealthConditions.Contains(HealthConditionType.Injured) &&
                         !emp.HealthConditions.Contains(HealthConditionType.DrugOverdoseInjury)));
            vitalsOk = emp.HungerValue > 0 && emp.HydrationValue > 0;
            contractOk = emp.ContractDaysRemaining != 0;
        }

        /// <summary>
        /// 获取当前台面最新放入的员工档案箱与档案（用于原版交易平板逐件实时绿红刷新）
        /// </summary>
        public static EmployeeContainerData GetActiveTableEmployee(DeploymentBuyerOrder order, out GameItem focusItem)
        {
            focusItem = null;
            if (order == null) return null;

            order.TableItemsOrdered.RemoveAll(x => x == null);
            for (int i = order.TableItemsOrdered.Count - 1; i >= 0; i--)
            {
                var cand = order.TableItemsOrdered[i];
                if (cand != null && cand.IsTag(WildeItemIds.TagEmployeeContainer))
                {
                    var emp = WildeEmployeeContainerService.GetEmployeeData(cand);
                    if (emp != null)
                    {
                        focusItem = cand;
                        return emp;
                    }
                }
            }

            // 兜底检查柜台区，防止极端情况下 onItemAddedToWeighted 尚未记入
            try
            {
                var backItems = EmporiumEntry.Instance?.backInvinvElement?.childItems;
                if (backItems != null)
                {
                    for (int i = backItems.Count - 1; i >= 0; i--)
                    {
                        var cand = backItems[i];
                        if (cand != null && cand.IsTag(WildeItemIds.TagEmployeeContainer))
                        {
                            var emp = WildeEmployeeContainerService.GetEmployeeData(cand);
                            if (emp != null)
                            {
                                focusItem = cand;
                                return emp;
                            }
                        }
                    }
                }
            }
            catch { }

            return null;
        }

        /// <summary>
        /// 按命中的拒绝原因代码选择对症拒收台词（消化坑点15；急性子保留单字“换！”）
        /// </summary>
        public static string ResolveRejectDialogueForCode(DeploymentBuyerOrder order, BuyerRejectCode code)
        {
            if (order != null &&
                string.Equals(order.Persona, "hasty", StringComparison.OrdinalIgnoreCase) &&
                WildeText.HasKey("wilde_persona_hasty_wrong_1"))
            {
                return WildeText.Get("wilde_persona_hasty_wrong_1");
            }

            switch (code)
            {
                case BuyerRejectCode.Dead:
                    bool isUpper = order != null && string.Equals(order.BuyerFaction, "FACTION_UPPER_LEVEL", StringComparison.OrdinalIgnoreCase);
                    if (isUpper && WildeText.HasKey("wilde_reject_dead_ul")) return WildeText.Get("wilde_reject_dead_ul");
                    if (WildeText.HasKey("wilde_reject_dead")) return WildeText.Get("wilde_reject_dead");
                    break;
                case BuyerRejectCode.Fatigue:
                    if (WildeText.HasKey("wilde_reject_fatigue")) return WildeText.Get("wilde_reject_fatigue");
                    break;
                case BuyerRejectCode.Overdose:
                    if (WildeText.HasKey("wilde_reject_overdose")) return WildeText.Get("wilde_reject_overdose");
                    break;
                case BuyerRejectCode.Starving:
                    if (WildeText.HasKey("wilde_reject_starving")) return WildeText.Get("wilde_reject_starving");
                    break;
                case BuyerRejectCode.ContractShort:
                    if (WildeText.HasKey("wilde_reject_contract"))
                        return WildeText.Get("wilde_reject_contract", order != null ? order.RequestedDays : 1);
                    break;
                case BuyerRejectCode.WrongRace:
                    if (WildeText.HasKey("wilde_reject_race"))
                        return WildeText.Get("wilde_reject_race", GetRaceDisplayName(order?.RequiredUnitTypeId));
                    break;
                case BuyerRejectCode.QuotaFull:
                    if (WildeText.HasKey("wilde_reject_quota")) return WildeText.Get("wilde_reject_quota");
                    break;
                case BuyerRejectCode.OverBudget:
                    if (WildeText.HasKey("wilde_reject_budget")) return WildeText.Get("wilde_reject_budget");
                    break;
                case BuyerRejectCode.WrongTag:
                    if (WildeText.HasKey("wilde_reject_wrong_tag"))
                        return WildeText.Get("wilde_reject_wrong_tag", GetTagDisplayName(order?.MissingRequiredTag));
                    break;
            }

            string fCode = GetFactionShortCode(order?.BuyerFaction);
            return WildeText.HasKey($"wilde_line_buyer_wrong_{fCode}_1")
                ? WildeText.Pick($"wilde_line_buyer_wrong_{fCode}", 2)
                : "这位状态不对，换一个。";
        }

        private static void ApplyRejectDialogue(StoreClient client, DeploymentBuyerOrder order, BuyerRejectCode code)
        {
            if (client == null || order == null || code == BuyerRejectCode.None) return;
            string line = ResolveRejectDialogueForCode(order, code);
            client.placedWrongItemWhenSellingToDialogue = WildeText.BuildMultiSentenceDialogue(client.displayName, line);
        }

        /// <summary>
        /// 统一判定外派雇主是否接收该员工容器（同时检查五项强制条件、种族、人数名额上限、台面排队顺位与剩余预算，并同步刷新对症拒收台词）
        /// </summary>
        public static bool EvaluateBuyerAcceptance(
            StoreClient client,
            GameItem item,
            out string rejectReason,
            out DeploymentQuoteResult quote)
        {
            return EvaluateBuyerAcceptanceInternal(client, item, out rejectReason, out _, out quote);
        }

        private static bool EvaluateBuyerAcceptanceInternal(
            StoreClient client,
            GameItem item,
            out string rejectReason,
            out BuyerRejectCode rejectCode,
            out DeploymentQuoteResult quote)
        {
            rejectReason = string.Empty;
            rejectCode = BuyerRejectCode.None;
            quote = null;

            if (client == null || item == null || !TryGetBuyerOrder(client, out var order) || order == null)
            {
                rejectCode = BuyerRejectCode.Invalid;
                rejectReason = "无效的外派交易";
                return false;
            }

            if (!item.IsTag(WildeItemIds.TagEmployeeContainer))
            {
                rejectCode = BuyerRejectCode.WrongItem;
                rejectReason = "仅租借员工档案箱";
                // T-L2-9 ③：非员工容器（如往在台档案箱内槽放避孕套/道具）绝不改写拒收对话，保留原版「不感兴趣」语义
                return false;
            }

            var emp = WildeEmployeeContainerService.GetEmployeeData(item);
            if (emp == null)
            {
                rejectCode = BuyerRejectCode.Invalid;
                rejectReason = "未绑定员工档案";
                ApplyRejectDialogue(client, order, rejectCode);
                return false;
            }

            EvaluateBuyerMandatoryFlags(order, emp, out bool raceOk, out bool aliveOk, out bool fatigueOk, out bool injuryOk, out bool vitalsOk, out bool contractOk);

            if (!raceOk)
            {
                rejectCode = BuyerRejectCode.WrongRace;
                rejectReason = $"雇主要求种族：{GetRaceDisplayName(order.RequiredUnitTypeId)}";
                ApplyRejectDialogue(client, order, rejectCode);
                return false;
            }

            if (!aliveOk)
            {
                rejectCode = BuyerRejectCode.Dead;
                rejectReason = "已死亡（灰字，仅可出售给同行商/职业商回收）";
                ApplyRejectDialogue(client, order, rejectCode);
                return false;
            }

            if (!contractOk)
            {
                rejectCode = BuyerRejectCode.ContractShort;
                rejectReason = "契约已到期，需先完成续约方可外派";
                ApplyRejectDialogue(client, order, rejectCode);
                return false;
            }

            if (!fatigueOk)
            {
                rejectCode = BuyerRejectCode.Fatigue;
                rejectReason = $"疲惫中（剩 {emp.FatigueDaysRemaining} 天），顾客 100% 拒单";
                ApplyRejectDialogue(client, order, rejectCode);
                return false;
            }

            if (!injuryOk)
            {
                rejectCode = BuyerRejectCode.Overdose;
                rejectReason = "受伤/药物过量内伤，顾客 100% 拒单";
                ApplyRejectDialogue(client, order, rejectCode);
                return false;
            }

            if (!vitalsOk)
            {
                rejectCode = BuyerRejectCode.Starving;
                rejectReason = "极度饥渴（数值归 0），顾客 100% 拒单";
                ApplyRejectDialogue(client, order, rejectCode);
                return false;
            }

            if (order.SoldCount >= order.MaxEmployees)
            {
                rejectCode = BuyerRejectCode.QuotaFull;
                rejectReason = $"本次雇主仅需租借 {order.MaxEmployees} 人，名额已满";
                ApplyRejectDialogue(client, order, rejectCode);
                return false;
            }

            // L1-2B：单条件保持软性；L2 启用 RequireAtLeastOneLikedTag 时至少命中 1 条即可；L1 多条件只硬校验维度。
            order.MissingRequiredTag = string.Empty;
            var reqLikedTags = GetEffectiveOrderLikedTags(order);
            if (reqLikedTags.Count > 1)
            {
                var empTags = emp.Tags ?? new List<string>();
                if (order.RequireAtLeastOneLikedTag)
                {
                    bool anyHit = false;
                    for (int i = 0; i < reqLikedTags.Count; i++)
                    {
                        string reqTag = reqLikedTags[i];
                        if (!string.IsNullOrEmpty(reqTag) &&
                            WildeDimensionConfig.DoesEmployeeMatchPreferredTag(empTags, reqTag))
                        {
                            anyHit = true;
                            break;
                        }
                    }

                    if (!anyHit)
                    {
                        order.MissingRequiredTag = reqLikedTags[0] ?? string.Empty;
                        rejectCode = BuyerRejectCode.WrongTag;
                        rejectReason = WildeText.Get("wilde_reject_reason_wrong_tag_any");
                        ApplyRejectDialogue(client, order, rejectCode);
                        return false;
                    }
                }
                else
                {
                    for (int i = 0; i < reqLikedTags.Count; i++)
                    {
                        string reqTag = reqLikedTags[i];
                        if (string.IsNullOrEmpty(reqTag) || !order.IsMultiConditionTagRequired(reqTag)) continue;
                        bool hit = WildeDimensionConfig.DoesEmployeeMatchPreferredTag(empTags, reqTag);
                        if (!hit)
                        {
                            order.MissingRequiredTag = reqTag;
                            rejectCode = BuyerRejectCode.WrongTag;
                            rejectReason = WildeText.Get("wilde_reject_reason_wrong_tag", GetTagDisplayName(reqTag));
                            ApplyRejectDialogue(client, order, rejectCode);
                            return false;
                        }
                    }
                }
            }

            quote = WildePricingAndDeploymentService.EvaluateDeploymentOffer(
                emp,
                item,
                order.RequestedDays,
                reqLikedTags,
                new List<string> { order.DislikedTag }
            );

            if (quote.IsRejected)
            {
                rejectCode = BuyerRejectCode.Invalid;
                rejectReason = quote.RejectReason;
                ApplyRejectDialogue(client, order, rejectCode);
                return false;
            }

            // 柜台前置校验链第 2 步：广播给子 Mod 校验（如特殊阵营搜查、缺件拒收）
            if (ModEntry.DispatchRegistry != null)
            {
                foreach (var bridge in ModEntry.DispatchRegistry.TradeBridges)
                {
                    if (bridge != null && !bridge.ValidateCounterUnit(emp, item, client, out string bridgeReject))
                    {
                        rejectCode = BuyerRejectCode.BridgeBlocked;
                        rejectReason = string.IsNullOrEmpty(bridgeReject) ? "不满足特殊客户前置校验条件" : bridgeReject;
                        ApplyRejectDialogue(client, order, rejectCode);
                        return false;
                    }
                }
            }

            // 清理台面列表中的无效引用
            order.TableItemsOrdered.RemoveAll(x => x == null);

            // 检查台面顺位：只允许前 (MaxEmployees - SoldCount) 位合格员工通过，其余一律拒收
            int allowedOnTable = Math.Max(0, order.MaxEmployees - order.SoldCount);
            int validBeforeThis = 0;
            foreach (var placed in order.TableItemsOrdered)
            {
                if (placed == item) break;
                var pEmp = WildeEmployeeContainerService.GetEmployeeData(placed);
                if (pEmp == null) continue;
                var pQuote = WildePricingAndDeploymentService.EvaluateDeploymentOffer(
                    pEmp, placed, order.RequestedDays,
                    reqLikedTags,
                    new List<string> { order.DislikedTag }
                );
                if (!pQuote.IsRejected) validBeforeThis++;
            }

            if (validBeforeThis >= allowedOnTable)
            {
                rejectCode = BuyerRejectCode.QuotaFull;
                rejectReason = $"本单限租 {order.MaxEmployees} 人，台面上已有合格员工";
                ApplyRejectDialogue(client, order, rejectCode);
                return false;
            }

            int livePrice = ApplyBargainPriceFactor(item, quote.TotalPrice);
            int liveBudget = GetLiveClientBudget(client, order);
            if (livePrice > liveBudget)
            {
                rejectCode = BuyerRejectCode.OverBudget;
                rejectReason = $"超出雇主当前预算（报价 {livePrice} > 预算 {liveBudget}）";
                ApplyRejectDialogue(client, order, rejectCode);
                return false;
            }

            return true;
        }

        private static void UpdateBuyerReactionDialogue(StoreClient client, DeploymentBuyerOrder order, GameItem item)
        {
            if (client == null || order == null || item == null) return;
            if (!item.IsTag(WildeItemIds.TagEmployeeContainer)) return;

            var emp = WildeEmployeeContainerService.GetEmployeeData(item);
            if (emp == null) return;

            var tags = emp.Tags ?? new List<string>();
            bool hasDisliked = !string.IsNullOrEmpty(order.DislikedTag) &&
                               tags.Exists(t => string.Equals(t, order.DislikedTag, StringComparison.OrdinalIgnoreCase));
            var reqLikedTags = GetEffectiveOrderLikedTags(order);
            bool hasLiked = false;
            if (reqLikedTags.Count > 1)
            {
                hasLiked = reqLikedTags.TrueForAll(req =>
                    string.IsNullOrEmpty(req) || WildeDimensionConfig.DoesEmployeeMatchPreferredTag(tags, req));
            }
            else if (!string.IsNullOrEmpty(order.LikedTag))
            {
                hasLiked = WildeDimensionConfig.DoesEmployeeMatchPreferredTag(tags, order.LikedTag);
            }

            if (hasDisliked)
            {
                string line = ResolveBuyerReactionText("disliked", order.DislikedTag, order.BuyerFaction, order.Persona);
                client.placeRightItemWhenSellingToDialogue = WildeText.BuildMultiSentenceDialogue(client.displayName, line);
            }
            else if (hasLiked)
            {
                string line = ResolveBuyerReactionText("liked", order.LikedTag, order.BuyerFaction, order.Persona);
                client.placeRightItemWhenSellingToDialogue = WildeText.BuildMultiSentenceDialogue(client.displayName, line);
            }
            else
            {
                string line = ResolveBuyerReactionText("neutral", string.Empty, order.BuyerFaction, order.Persona);
                client.placeRightItemWhenSellingToDialogue = WildeText.BuildMultiSentenceDialogue(client.displayName, line);
            }
        }

        /// <summary>
        /// O(1) 零分配高频查询接口（供每帧触发的 Harmony 补丁直接读取，避免每帧重算与 GC 抖动）
        /// </summary>
        public static bool EvaluateBuyerAcceptanceFast(
            StoreClient client,
            GameItem item,
            out string rejectReason,
            out int totalPrice)
        {
            if (item != null && !item.IsTag(WildeItemIds.TagEmployeeContainer))
            {
                rejectReason = "仅租借员工档案箱";
                totalPrice = 0;
                return false;
            }

            if (client != null && item != null && TryGetBuyerOrder(client, out var order) && order != null)
            {
                int liveBudget = GetLiveClientBudget(client, order);
                double bargainFactor = GetBargainPriceFactor(item);

                if (order.EvalCache.TryGetValue(item, out var cached) &&
                    cached.LiveBudget == liveBudget &&
                    Math.Abs(cached.BargainFactor - bargainFactor) < 0.0001)
                {
                    rejectReason = cached.RejectReason;
                    totalPrice = cached.TotalPrice;
                    if (!cached.Accepted && cached.RejectCode != BuyerRejectCode.None)
                    {
                        ApplyRejectDialogue(client, order, cached.RejectCode);
                    }
                    return cached.Accepted;
                }

                bool ok = EvaluateBuyerAcceptanceInternal(client, item, out rejectReason, out var code, out var quote);
                int basePrice = (ok && quote != null && quote.TotalPrice > 0) ? quote.TotalPrice : 0;
                totalPrice = basePrice > 0 ? ApplyBargainPriceFactor(item, basePrice) : 0;
                order.EvalCache[item] = new CachedBuyerEval
                {
                    Accepted = ok,
                    RejectCode = code,
                    RejectReason = rejectReason,
                    TotalPrice = totalPrice,
                    LiveBudget = liveBudget,
                    BargainFactor = bargainFactor
                };
                if (basePrice > 0 && order.TableItemsOrdered.Contains(item))
                {
                    ActiveQuoteOverrides[item] = basePrice;
                    item.SetValue(basePrice);
                }
                return ok;
            }

            rejectReason = "无效的外派交易";
            totalPrice = 0;
            return false;
        }

        public static void NotifyItemPlacedOnBuyerTable(StoreClient client, GameItem item)
        {
            if (client == null || item == null || !item.IsTag(WildeItemIds.TagEmployeeContainer)) return;
            if (!TryGetBuyerOrder(client, out var order) || order == null) return;
            PurgeNonContainerOrderResidues(order);
            if (!order.TableItemsOrdered.Contains(item))
            {
                order.TableItemsOrdered.Add(item);
            }
            RefreshBuyerTableQuotes(client, order);
        }

        public static void NotifyItemRemovedFromBuyerTable(StoreClient client, GameItem item)
        {
            // 仅当当前顾客是外派雇主时才清理外派动态报价；绝不触碰求职者候选容器的 signCost 或其他非容器物品价值
            if (client == null || item == null) return;
            if (!TryGetBuyerOrder(client, out var order) || order == null) return;

            bool isContainer = item.IsTag(WildeItemIds.TagEmployeeContainer);
            ActiveQuoteOverrides.Remove(item);
            if (isContainer)
            {
                item.SetValue(0);
            }
            order.TableItemsOrdered.Remove(item);
            order.EvalCache.Remove(item);
            if (!isContainer) return;
            RefreshBuyerTableQuotes(client, order);
        }

        private static void PurgeNonContainerOrderResidues(DeploymentBuyerOrder order)
        {
            if (order == null) return;
            for (int i = order.TableItemsOrdered.Count - 1; i >= 0; i--)
            {
                var it = order.TableItemsOrdered[i];
                if (it == null || !it.IsTag(WildeItemIds.TagEmployeeContainer))
                {
                    if (it != null)
                    {
                        ActiveQuoteOverrides.Remove(it);
                        order.EvalCache.Remove(it);
                    }
                    order.TableItemsOrdered.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// 当在台员工档案箱内槽放入/取出道具（如避孕套、义乳、假血、玩具）时，实时重算台面报价与交涉平板 UI。
        /// </summary>
        public static void RefreshActiveBuyerTableQuotesIfPresent(GameItem containerItem)
        {
            if (containerItem == null || !containerItem.IsTag(WildeItemIds.TagEmployeeContainer)) return;
            if (!PlayerStore.HasInstance || PlayerStore.Instance == null) return;
            var client = PlayerStore.Instance.currentClientInstance?.GetClientBlueprint();
            if (client == null || !TryGetBuyerOrder(client, out var order) || order == null) return;
            if (!order.TableItemsOrdered.Contains(containerItem)) return;

            RefreshBuyerTableQuotes(client, order);
            UpdateBuyerReactionDialogue(client, order, containerItem);
            try { NegociationUIManager.Instance?.RefreshUI(); } catch { }
        }

        /// <summary>
        /// 当原版议价面板（打折/加价/勒索/威胁）调用 PlayerStore.RefreshCounterItem() 更新雇主活态预算或议价词条时，
        /// 立即重算当前雇主台面全部员工档案箱的报价、准入状态与交涉平板 UI。
        /// </summary>
        public static void RefreshActiveBuyerTableQuotesForCurrentClient()
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance == null) return;
            var client = PlayerStore.Instance.currentClientInstance?.GetClientBlueprint();
            if (client == null || !TryGetBuyerOrder(client, out var order) || order == null) return;

            RefreshBuyerTableQuotes(client, order);
            try { NegociationUIManager.Instance?.RefreshUI(); } catch { }
        }

        private static void RefreshBuyerTableQuotes(StoreClient client, DeploymentBuyerOrder order)
        {
            PurgeNonContainerOrderResidues(order);
            order.EvalCache.Clear();
            int liveBudget = GetLiveClientBudget(client, order);
            foreach (var it in order.TableItemsOrdered)
            {
                bool ok = EvaluateBuyerAcceptanceInternal(client, it, out string reason, out var code, out var quote);
                int basePrice = (ok && quote != null && quote.TotalPrice > 0) ? quote.TotalPrice : 0;
                int livePrice = basePrice > 0 ? ApplyBargainPriceFactor(it, basePrice) : 0;
                order.EvalCache[it] = new CachedBuyerEval
                {
                    Accepted = ok,
                    RejectCode = code,
                    RejectReason = reason,
                    TotalPrice = livePrice,
                    LiveBudget = liveBudget,
                    BargainFactor = GetBargainPriceFactor(it)
                };

                if (basePrice > 0)
                {
                    // ActiveQuoteOverrides 存议价前基准价，由 GetNegociatedValue_Postfix / GetCurrentValue_Postfix 实时叠加原版打折/加价乘区
                    ActiveQuoteOverrides[it] = basePrice;
                    it.SetValue(basePrice);
                }
                else
                {
                    ActiveQuoteOverrides.Remove(it);
                    it.SetValue(0);
                }
            }
        }

        /// <summary>
        /// 原版成交登记（由 onItemBought 与 PlayerStore.OnItemsSold 双重保障，幂等防重）
        /// </summary>
        public static void HandleSoldItemToActiveBuyer(StoreClient client, GameItem item, int finalPrice)
        {
            if (client == null || item == null || !item.IsTag(WildeItemIds.TagEmployeeContainer)) return;
            if (!TryGetBuyerOrder(client, out var order) || order == null) return;

            var emp = WildeEmployeeContainerService.GetEmployeeData(item);
            if (emp == null || emp.IsDeployed) return;

            var q = WildePricingAndDeploymentService.EvaluateDeploymentOffer(
                emp,
                item,
                order.RequestedDays,
                GetEffectiveOrderLikedTags(order),
                new List<string> { order.DislikedTag }
            );

            int paid = finalPrice > 0 ? finalPrice : q.TotalPrice;
            order.SoldCount++;
            order.RemainingBudget = Math.Max(0, order.RemainingBudget - paid);
            if (order.SoldCount >= order.MaxEmployees || order.RemainingBudget <= 0)
            {
                // 名额已满或预算见底时同步将原版 clientBudget 置 0，使 StoreClientInstance.IsClientBusinessDone 原生返回 true 并在成交台词后自动离场
                order.RemainingBudget = 0;
                client.OverrideBudget(0);
            }
            order.TableItemsOrdered.Remove(item);
            ActiveQuoteOverrides.Remove(item);
            PurgeNonContainerOrderResidues(order);

            WildePricingAndDeploymentService.StartDeployment(
                emp,
                item,
                q,
                order.RiskBuyer,
                out _,
                handledByNativeTrade: true,
                nativeFinalPrice: paid,
                buyerFaction: order.BuyerFaction
            );

            // 触发伴随立绘演出：员工立绘按官方动画走到雇主身侧，随雇主一起离开
            WildeCompanionVisualService.ShowDeployedEmployeeBesideBuyer(emp);

            RefreshBuyerTableQuotes(client, order);
        }

        #endregion

        #region 2. 原生路人求职签约客（ClientIntent.SELL + AddDirectSellingItemToTable 摆货上柜台）

        public static StoreClient CreateRecruitCandidateClient()
        {
            var candidate = GenerateRandomCandidate(out string originPool);
            var bal = WildeBalanceConfig.Current;
            var eco = bal.PricingAndEconomy;
            var ops = bal.Operations;
            int tier = WildeTechTree.GetMinistryTier();

            int contractDays = 7;
            float termMult = 1.0f;
            if (tier >= 3 && UnityEngine.Random.value < ops.RecruitLifetimeChance)
            {
                contractDays = -1;
                termMult = ops.RecruitLifetimeCostMultiplier;
            }
            else if (tier >= 2 && UnityEngine.Random.value < ops.RecruitTerm14Chance)
            {
                contractDays = 14;
                termMult = ops.RecruitTerm14CostMultiplier;
            }
            candidate.ContractDaysRemaining = contractDays;

            float baseMult = UnityEngine.Random.Range(
                eco.RecruitmentCostDailyPriceMultiplierMin,
                eco.RecruitmentCostDailyPriceMultiplierMax
            );
            // 若求职者携带纯负面特质（flaw），签约费按配置享有瑕疵折让（支撑“带瑕疵低价签”经济纹理）
            float flawMult = 1.0f;
            if (candidate.Tags != null && ModEntry.DispatchRegistry != null)
            {
                for (int i = 0; i < candidate.Tags.Count; i++)
                {
                    if (ModEntry.DispatchRegistry.TryGetTagDefinition(candidate.Tags[i], out var td) &&
                        td != null &&
                        string.Equals(td.Category, "flaw", StringComparison.OrdinalIgnoreCase))
                    {
                        flawMult = Mathf.Clamp(eco.FlawTagRecruitCostMultiplier, 0.3f, 1.0f);
                        break;
                    }
                }
            }
            int signCost = Mathf.Max(30, Mathf.RoundToInt(candidate.AppearanceBasePrice * baseMult * termMult * flawMult));

            var offer = new RecruitCandidateOffer
            {
                Candidate = candidate,
                SignCost = signCost,
                OriginPool = originPool
            };

            var client = new StoreClient();
            client.AddTag("wilde_client_recruit");
            client.clientFaction = "FACTION_LOWER_LEVEL";
            client.displayName = WildeText.Get("wilde_recruit_title", candidate.DisplayName);
            client.realName = candidate.DisplayName;
            if (!string.IsNullOrEmpty(candidate.PortraitKey))
            {
                client.spriteName = candidate.PortraitKey;
                client.possibleSprites = new List<string> { candidate.PortraitKey };
            }
            client.clientIntent = StoreClient.ClientIntent.SELL;
            client.isBargainAvailable = true;
            client.dismissable = true;

            string termText = contractDays < 0
                ? WildeText.Get("wilde_recruit_term_life")
                : WildeText.Get("wilde_recruit_term_days", contractDays);
            // RECRUIT_LINES 拼装：[出身开场（按立绘池，期限意向嵌末句）] + [Tag 自荐] + [看平板收尾(概率)]
            string opener = WildeText.Pick($"wilde_recruit_open_{originPool}", RecruitOpenerCount(originPool), termText);
            string pitch = BuildRecruitPitch(candidate);
            string closer = UnityEngine.Random.value < ops.RecruitCloserChance
                ? WildeText.Pick("wilde_recruit_close", 3)
                : string.Empty;
            var greetingParts = new List<string> { opener };
            if (!string.IsNullOrEmpty(pitch)) greetingParts.Add(pitch);
            if (!string.IsNullOrEmpty(closer)) greetingParts.Add(closer);
            client.mainDialogue = WildeText.BuildMultiSentenceDialogue(
                candidate.DisplayName,
                string.Join("|", greetingParts)
            );
            client.acceptDealDialogue = WildeText.SetChainPriority(
                WildeText.BuildMultiSentenceDialogue(
                    candidate.DisplayName,
                    WildeText.Get("wilde_line_recruit_accept")
                ),
                5
            );
            client.acceptDealDialogueLastLine = WildeText.GetLastDialogueNode(client.acceptDealDialogue);

            client.OnArrival = () =>
            {
                if (offer.PlacedOnTable || !PlayerStore.HasInstance || PlayerStore.Instance == null) return;
                try
                {
                    var container = WildeEmployeeContainerService.CreateUnregisteredCandidateContainer(candidate, signCost);
                    if (container != null)
                    {
                        offer.TableContainer = container;
                        PlayerStore.Instance.AddDirectSellingItemToTable(container, false, false, true, 0);
                        offer.PlacedOnTable = true;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[{ModEntry.ModDisplayName}] 放置求职者容器上柜台失败: {ex}");
                }
            };

            void HandleRecruitPurchasedByPlayer(GameItem item, int paidAmount)
            {
                if (offer.Purchased) return;
                if (item == null || !item.IsTag(WildeItemIds.TagEmployeeContainer)) return;

                offer.Purchased = true;
                WildeEmployeeContainerService.RegisterPurchasedCandidate(candidate, item);

                if (PlayerStore.HasInstance)
                {
                    PlayerStore.Instance.AddNightLog(
                        WildeText.Get("wilde_brief_recruit_done", paidAmount, candidate.DisplayName, termText, candidate.AppearanceBasePrice),
                        "#98FB98"
                    );
                }
            }

            client.onItemSold = HandleRecruitPurchasedByPlayer;
            client.onItemBought = HandleRecruitPurchasedByPlayer;

            client.onShotDead = () =>
            {
                // B8：先移除销毁柜台上的未签约候选容器，防止残留双容器
                if (offer.TableContainer != null && !offer.Purchased)
                {
                    WildeEmployeeContainerService.UnbindAndSafeDestroyContainer(offer.TableContainer);
                    offer.TableContainer = null;
                }
                WildeEmployeeContainerService.DiscardPendingCandidate(candidate.EmployeeId);
                HandleEmployeeClientShotDead(candidate);
            };

            client.OnDismiss = () =>
            {
                if (!offer.Purchased)
                {
                    WildeEmployeeContainerService.DiscardPendingCandidate(candidate.EmployeeId);
                }
                ActiveRecruitOffers.Remove(client);
            };

            ActiveRecruitOffers[client] = offer;
            client.CompleteClientCreation(true);
            return client;
        }

        private static EmployeeContainerData GenerateRandomCandidate()
        {
            return GenerateRandomCandidate(out string _);
        }

        /// <summary>出身池掷骰（RECRUIT_LINES 接入：立绘池即出身——脸从哪个池来，开场就说哪出身的话）</summary>
        private static EmployeeContainerData GenerateRandomCandidate(out string originPool)
        {
            var bal = WildeBalanceConfig.Current;
            var ops = bal.Operations;
            int unifiedDaily = Math.Max(1, bal.PricingAndEconomy.UnifiedHumanDailyPrice);
            var tags = RollCandidateTags(secondTagChance: ops.RecruitSecondTagChance, out _);

            originPool = RollRecruitOriginPool(out string portraitKey);

            var emp = new EmployeeContainerData
            {
                EmployeeId = $"emp_{Guid.NewGuid().ToString("N").Substring(0, 8)}",
                DisplayName = CandidateNames[UnityEngine.Random.Range(0, CandidateNames.Length)],
                PortraitKey = portraitKey,
                CargoCategory = CargoCategory.Human,
                UnitTypeId = "human",
                SourceModId = ModEntry.ModId,
                UnitPriceMultiplier = 1.0f,
                AppearanceBasePrice = unifiedDaily,
                ContractDaysRemaining = 7,
                Satisfaction = bal.SatisfactionAndDefection.InitialSatisfactionNormal,
                HungerValue = 100,
                HydrationValue = 100,
                Tags = tags
            };
            WildeEmployeeProfileService.EnsureEmployeeProfileInitialized(emp);
            return emp;
        }

        private static string RollRecruitOriginPool(out string portraitKey)
        {
            var ops = WildeBalanceConfig.Current.Operations;
            portraitKey = string.Empty;
            float scav = Math.Max(0f, ops.RecruitOriginScavWeight);
            float lower = Math.Max(0f, ops.RecruitOriginLowerWeight);
            float miner = Math.Max(0f, ops.RecruitOriginMinerWeight);
            float courier = Math.Max(0f, ops.RecruitOriginCourierWeight);
            float total = scav + lower + miner + courier;
            if (total <= 0f)
            {
                lower = 1f;
                total = 1f;
            }
            float roll = UnityEngine.Random.value * total;
            string pool;
            if (roll < scav) pool = "scav";
            else if (roll < scav + lower) pool = "lower";
            else if (roll < scav + lower + miner) pool = "miner";
            else pool = "courier";
            try
            {
                switch (pool)
                {
                    case "scav": portraitKey = SpriteDict.GetRandomScavSpriteName(); break;
                    case "miner": portraitKey = SpriteDict.GetRandomMinerSpriteName(); break;
                    case "courier": portraitKey = SpriteDict.GetCourrierSpriteName(); break;
                    default: portraitKey = SpriteDict.GetRandomLowerLevelSpriteName(); break;
                }
            }
            catch
            {
                pool = "lower";
                try { portraitKey = SpriteDict.GetRandomLowerLevelSpriteName(); } catch { }
            }
            return pool;
        }

        /// <summary>求职开场版式数量（RECRUIT_LINES_zh.csv §1 语料事实，非平衡数值）</summary>
        private static int RecruitOpenerCount(string originPool)
        {
            switch (originPool)
            {
                case "scav": return 3;
                case "miner": return 2;
                case "courier": return 2;
                default: return 3; // lower
            }
        }

        /// <summary>求职者按自身可自荐 Tag 发言（跳过维度/装备等无自荐台词的标签；首条必出，次条按概率追加）</summary>
        private static string BuildRecruitPitch(EmployeeContainerData candidate)
        {
            if (candidate == null || candidate.Tags == null || candidate.Tags.Count == 0) return string.Empty;
            var pitchKeys = new List<string>(candidate.Tags.Count);
            for (int i = 0; i < candidate.Tags.Count; i++)
            {
                string t = candidate.Tags[i];
                if (string.IsNullOrEmpty(t)) continue;
                string key = "wilde_recruit_pitch_" + t;
                if (WildeText.HasKey(key)) pitchKeys.Add(key);
            }
            if (pitchKeys.Count == 0) return string.Empty;

            var ops = WildeBalanceConfig.Current.Operations;
            var parts = new List<string> { WildeText.Get(pitchKeys[0]) };
            if (pitchKeys.Count > 1 && UnityEngine.Random.value < ops.RecruitPitchSecondChance)
            {
                parts.Add(WildeText.Get(pitchKeys[1]));
            }
            return string.Join("|", parts);
        }

        #endregion

        #region 3. 原生队首归还（单人<=3 / 集体>3，防重复交接 + 多槽位物品放回）

        public static StoreClient CreateReturnClient(List<string> empIds, bool isCollective)
        {
            var save = WildeSaveRepository.Current;
            var bal = WildeBalanceConfig.Current.Operations;
            int repCount = Math.Min(empIds.Count, Math.Max(1, Math.Min(3, bal.BatchReturnMaxRepresentatives)));

            var names = new List<string>();
            var empObjects = new List<EmployeeContainerData>();
            string firstPortrait = string.Empty;
            foreach (var id in empIds)
            {
                if (save.Employees.TryGetValue(id, out var e) && e != null)
                {
                    WildeEmployeeContainerService.EnsurePortraitKey(e);
                    if (string.IsNullOrEmpty(firstPortrait))
                    {
                        firstPortrait = e.PortraitKey;
                    }
                    empObjects.Add(e);
                    names.Add(e.VisualTier == EmployeeVisualTier.Grey_Dead ? $"{e.DisplayName}(已故)" : e.DisplayName);
                }
            }

            string speaker = empIds.Count > 1
                ? $"{string.Join("、", names)}（共{repCount}人归队）"
                : (names.Count > 0 ? names[0] : "归队员工");
            bool handedOver = false;

            var client = new StoreClient();
            client.identifier = $"wilde_return_{string.Join("_", empIds)}";
            client.AddTag("wilde_client_return");
            client.displayName = speaker;
            client.realName = speaker;
            if (!string.IsNullOrEmpty(firstPortrait))
            {
                client.spriteName = firstPortrait;
                client.possibleSprites = new List<string> { firstPortrait };
            }
            client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
            client.isBargainAvailable = false;
            client.dismissable = false;
            client.nonShootable = true;

            void DoHandoverOnce()
            {
                if (handedOver) return;
                handedOver = true;
                ExecuteReturnHandover(empIds);
                DismissClientSafely(client);
            }

            string returnFaction = (empObjects.Count > 0 && !string.IsNullOrEmpty(empObjects[0].LastDeploymentFaction))
                ? empObjects[0].LastDeploymentFaction
                : "FACTION_LOWER_LEVEL";
            string returnFactionCode = GetFactionShortCode(returnFaction);
            string returnPrefix = isCollective
                ? $"wilde_line_return_batch_{returnFactionCode}"
                : $"wilde_line_return_solo_{returnFactionCode}";
            int returnVariantCount = isCollective ? 2 : 3;
            object returnArg = isCollective
                ? (object)empIds.Count
                : (names.Count > 0 ? names[0] : speaker);
            string returnText = WildeText.Pick(returnPrefix, returnVariantCount, returnArg);

            int totalPendingTip = 0;
            for (int i = 0; i < empObjects.Count; i++)
            {
                if (empObjects[i] != null && empObjects[i].PendingReturnTip > 0)
                {
                    totalPendingTip += empObjects[i].PendingReturnTip;
                }
            }
            if (totalPendingTip > 0)
            {
                string tipKey = $"wilde_line_return_tip_{returnFactionCode}";
                if (!WildeText.HasKey(tipKey)) tipKey = "wilde_line_return_tip_ll";
                string tipLine = WildeText.Get(tipKey, totalPendingTip);
                if (!string.IsNullOrEmpty(tipLine))
                {
                    returnText = $"{returnText}|{tipLine}";
                }
            }

            var dlg = WildeText.BuildMultiSentenceDialogue(speaker, returnText, DoHandoverOnce);

            client.tryInterceptDismiss = () =>
            {
                DoHandoverOnce();
                return false;
            };
            client.OnArrival = () =>
            {
                // 终极防重守卫：若此批次所有员工已被更早的归还客户交接完成，直接静默离场，绝不重复播台词
                var curSave = WildeSaveRepository.Current;
                bool anyPending = false;
                if (curSave?.PendingReturns != null)
                {
                    foreach (var id in empIds)
                    {
                        if (curSave.PendingReturns.Contains(id))
                        {
                            anyPending = true;
                            break;
                        }
                    }
                }
                if (!anyPending)
                {
                    handedOver = true;
                    client.mainDialogue = null;
                    foreach (var id in empIds) QueuedReturnEmployeeIds.Remove(id);
                    DismissClientSafely(client);
                    return;
                }

                if (empObjects.Count > 1)
                {
                    WildeCompanionVisualService.ShowCollectiveReturnCompanions(empObjects);
                }
            };
            client.OnDismiss = () =>
            {
                foreach (var id in empIds) QueuedReturnEmployeeIds.Remove(id);
            };
            client.mainDialogue = dlg;
            client.CompleteClientCreation(true);
            return client;
        }

        private static void ExecuteReturnHandover(List<string> empIds)
        {
            var save = WildeSaveRepository.Current;
            int handedCount = 0;

            foreach (var id in empIds)
            {
                QueuedReturnEmployeeIds.Remove(id);
                // B2：严格防重——仅处理当前仍在 PendingReturns 队列中的员工，避免重复刷出容器
                if (!save.PendingReturns.Remove(id)) continue;
                if (!save.Employees.TryGetValue(id, out var emp) || emp == null) continue;

                int pendingTip = Math.Max(0, emp.PendingReturnTip);
                if (pendingTip > 0)
                {
                    emp.PendingReturnTip = 0;
                    ModHelper.AddCredit(pendingTip, true);
                    if (PlayerStore.HasInstance)
                    {
                        PlayerStore.Instance.AddNightLog(
                            WildeText.Get(
                                "wilde_brief_tip_return",
                                emp.DisplayName,
                                pendingTip,
                                WildePricingAndDeploymentService.GetFactionLabel(emp.LastDeploymentFaction)
                            ),
                            "#FFD27D"
                        );
                    }
                }

                emp.IsDeployed = false;
                var container = WildeEmployeeContainerService.SpawnEmployeeContainer(emp, moveToFrontCounter: true);
                if (container != null && emp.InternalGridItems != null && emp.InternalGridItems.Count > 0)
                {
                    RestoreSnapshotItemsIntoContainer(container, emp.InternalGridItems);
                }
                if (container != null)
                {
                    WildeEquipmentTagService.SyncEquipmentTags(emp, container);
                    WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(container);
                }
                emp.InternalGridItems?.Clear();
                handedCount++;
            }

            WildeSaveRepository.MarkDirty();
            WildeLifeSupportService.RefreshAllDispenserVisuals();

            if (handedCount > 0 && PlayerStore.HasInstance)
            {
                PlayerStore.Instance.AddNightLog(WildeText.Get("wilde_brief_return_handover", handedCount), "#52F2C2");
            }
        }

        /// <summary>
        /// B7：按槽位类型与空位依次放回随身剩物（含 L1-1 装备槽位与耐久恢复），放不下再安全送往前台，避免多件物品互相覆盖
        /// </summary>
        private static void RestoreSnapshotItemsIntoContainer(GameItem container, List<InternalSlotItemSnapshot> snapshots)
        {
            var invs = GraphUtils.FindAllChildrenType<GameInventory>(container, null, null);

            foreach (var snap in snapshots)
            {
                if (snap == null || string.IsNullOrEmpty(snap.ItemId)) continue;
                try
                {
                    var item = ModHelper.SpawnItem(snap.ItemId);
                    if (item == null) continue;
                    ModHelper.SetItemOwnerShip(item, true);
                    if (snap.StackCount > 1)
                    {
                        try { item.SetAmount(snap.StackCount); } catch { }
                    }

                    if (!string.IsNullOrEmpty(snap.EquipSlot))
                    {
                        if (snap.EquipmentDurability >= 0)
                        {
                            WildeEquipmentTagService.SetItemDurability(item, snap.EquipmentDurability);
                        }
                        var eqSlot = WildeEmployeeContainerService.GetEquipmentSlot(container, snap.EquipSlot);
                        if (eqSlot != null && eqSlot.childItem == null &&
                            (eqSlot.mayInventoryAddItemFunc == null || eqSlot.mayInventoryAddItemFunc(item, eqSlot)) &&
                            eqSlot.UncheckedAccept(item))
                        {
                            continue;
                        }
                    }

                    WildeDailyBriefing.MoveItemWithOverflowFallback(item, invs);
                }
                catch { }
            }
            WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(container);
        }

        #endregion

        #region 4. 队尾续约（零硬编码倍率 + 击毙防重复容器）

        public static StoreClient CreateRenewalClient(string empId)
        {
            var save = WildeSaveRepository.Current;
            save.Employees.TryGetValue(empId, out var emp);
            string speaker = emp != null ? emp.DisplayName : "到期员工";

            var client = new StoreClient();
            client.AddTag("wilde_client_renewal");
            client.displayName = WildeText.Get("wilde_renewal_title", speaker);
            client.realName = speaker;
            if (emp != null)
            {
                WildeEmployeeContainerService.EnsurePortraitKey(emp);
                if (!string.IsNullOrEmpty(emp.PortraitKey))
                {
                    client.spriteName = emp.PortraitKey;
                    client.possibleSprites = new List<string> { emp.PortraitKey };
                }
            }
            client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
            client.isBargainAvailable = false;
            client.dismissable = false;

            var dlg = WildeText.BuildMultiSentenceDialogue(
                speaker,
                WildeText.Get("wilde_line_renewal_greeting", emp?.Satisfaction ?? 60),
                () => OpenRenewalChoicePanel(empId, client)
            );

            client.mainDialogue = dlg;
            client.onShotDead = () =>
            {
                if (emp != null) HandleEmployeeClientShotDead(emp);
                save.PendingRenewals.Remove(empId);
            };
            client.CompleteClientCreation(true);
            return client;
        }

        private static void OpenRenewalChoicePanel(string empId, StoreClient activeClient)
        {
            var mgr = CustomUIManager.Instance;
            var save = WildeSaveRepository.Current;
            if (mgr == null || !save.PendingRenewals.Contains(empId) || !save.Employees.TryGetValue(empId, out var emp) || emp == null)
            {
                DismissClientSafely(activeClient);
                return;
            }

            var ops = WildeBalanceConfig.Current.Operations;
            int renew7 = Mathf.RoundToInt(emp.AppearanceBasePrice * ops.RenewalCostMultiplier7d);
            int renew14 = Mathf.RoundToInt(emp.AppearanceBasePrice * ops.RenewalCostMultiplier14d);
            int renewLife = Mathf.RoundToInt(emp.AppearanceBasePrice * ops.RenewalCostMultiplierLifetime);
            int tier = WildeTechTree.GetMinistryTier();

            try
            {
                if (mgr.IsOpen(RenewalWindowId)) mgr.CloseWindow(RenewalWindowId);

                var b = CustomUIManager.Window(RenewalWindowId, WildeText.Get("wilde_ui_renew_window_title", emp.DisplayName), null)
                    .SetSize(580f, 250f)
                    .Center()
                    .SetDraggable(true)
                    .SetCloseOnEscape(false);

                b.AddHeader(WildeText.Get("wilde_ui_renew_header", emp.DisplayName, emp.AppearanceBasePrice, emp.Satisfaction));
                b.AddLabel(WildeText.JoinPipeForLabel(WildeText.Get("wilde_ui_renew_prompt")));
                b.AddSpace(8f);

                b.BeginRow(6f, TextAnchor.MiddleRight);
                b.AddFlexibleSpace();
                b.AddButton(WildeText.Get("wilde_ui_renew_7", renew7), () => TryConfirmRenewal(emp, 7, renew7, activeClient), "btn_ren_7");
                if (tier >= 2) b.AddButton(WildeText.Get("wilde_ui_renew_14", renew14), () => TryConfirmRenewal(emp, 14, renew14, activeClient), "btn_ren_14");
                if (tier >= 3) b.AddButton(WildeText.Get("wilde_ui_renew_life", renewLife), () => TryConfirmRenewal(emp, -1, renewLife, activeClient), "btn_ren_life");
                b.AddButton(WildeText.Get("wilde_ui_renew_peace"), () =>
                {
                    WildePricingAndDeploymentService.PeacefulEndContract(emp.EmployeeId);
                    mgr.CloseWindow(RenewalWindowId);
                    DismissClientSafely(activeClient);
                }, "btn_ren_peace");
                b.End();

                b.Show();
            }
            catch
            {
                DismissClientSafely(activeClient);
            }
        }

        private static void TryConfirmRenewal(EmployeeContainerData emp, int days, int cost, StoreClient activeClient)
        {
            if (PlayerStore.HasInstance && !PlayerStore.Instance.HasCredit(cost))
            {
                PlayerStore.Instance.AddNightLog(
                    WildeText.Get("wilde_brief_renew_fail", cost, PlayerStore.Instance.GetCash()),
                    "#FFAA44"
                );
                return;
            }

            ModHelper.AddCredit(-cost, true);
            emp.ContractDaysRemaining = days;
            WildeSaveRepository.Current.PendingRenewals.Remove(emp.EmployeeId);
            WildeSaveRepository.MarkDirty();

            if (PlayerStore.HasInstance)
            {
                string term = days < 0
                    ? WildeText.Get("wilde_manual_contract_forever")
                    : WildeText.Get("wilde_manual_contract_days", days);
                PlayerStore.Instance.AddNightLog(
                    WildeText.Get("wilde_brief_renew_done", emp.DisplayName, term, cost),
                    "#98FB98"
                );
            }

            CustomUIManager.Instance?.CloseWindow(RenewalWindowId);
            DismissClientSafely(activeClient);
        }

        /// <summary>
        /// B5：击毙员工类来访者时，优先把店内现存容器就地转灰字，仅在无现存容器时才新建，防止重复容器
        /// </summary>
        private static void HandleEmployeeClientShotDead(EmployeeContainerData emp)
        {
            if (emp == null) return;
            emp.VisualTier = EmployeeVisualTier.Grey_Dead;
            emp.IsDeployed = false;

            WildePricingAndDeploymentService.ApplyReputationPenalty(
                WildeBalanceConfig.Current.ReputationPenalties.NeglectDeathInStore,
                $"柜台击毙员工类来访者({emp.DisplayName})"
            );
            WildeStarterAndSanyeService.DropSanyeRelicIfEligible(emp);

            GameItem existingContainer = null;
            foreach (var c in WildeLifeSupportService.FindAllStoreItemsWithTag(WildeItemIds.TagEmployeeContainer))
            {
                if (string.Equals(WildeEmployeeContainerService.GetEmployeeId(c), emp.EmployeeId, StringComparison.OrdinalIgnoreCase))
                {
                    existingContainer = c;
                    break;
                }
            }

            if (existingContainer != null)
            {
                WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(existingContainer);
            }
            else
            {
                WildeEmployeeContainerService.SpawnEmployeeContainer(emp, moveToFrontCounter: true);
            }

            if (PlayerStore.HasInstance)
            {
                PlayerStore.Instance.AddNightLog(WildeText.Get("wilde_brief_client_shot", emp.DisplayName), "#FF5555");
            }
        }

        #endregion

        #region 5. 供 F9 调试菜单使用的原生召唤入口（B3：调试叫回同步清理外派记录）

        public static string SummonDeploymentBuyerForDebug()
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.storeClientManager == null)
                return "当前未在营业商店内，无法召唤外派雇主。";

            var client = CreateNativeDeploymentBuyerClient();
            PlayerStore.Instance.storeClientManager.AddNextClient(client);
            if (!PlayerStore.Instance.IsClientPresent())
            {
                try { PlayerStore.Instance.TryCallNextClient(); } catch { }
            }
            return "已将 1 位原生【人力外派雇主】排入队首（限租 1 人、带预算与偏好 Tag，红字疲惫将硬拒收）。";
        }

        public static string SummonRecruitCandidateForDebug()
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.storeClientManager == null)
                return "当前未在营业商店内，无法召唤求职签约客。";

            var client = CreateRecruitCandidateClient();
            PlayerStore.Instance.storeClientManager.AddNextClient(client);
            if (!PlayerStore.Instance.IsClientPresent())
            {
                try { PlayerStore.Instance.TryCallNextClient(); } catch { }
            }
            return "已将 1 位原生【路人求职签约客】排入队首（到店自动把 2×3 容器摆上柜台）。";
        }

        public static string SummonExistingReturnForDebug()
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.storeClientManager == null)
                return "当前未在营业商店内。";

            var mgr = PlayerStore.Instance.storeClientManager;
            var save = WildeSaveRepository.Current;
            var batch = new List<string>();
            if (save.PendingReturns != null && save.PendingReturns.Count > 0)
            {
                foreach (var id in save.PendingReturns)
                {
                    if (!string.IsNullOrEmpty(id) &&
                        save.Employees.ContainsKey(id) &&
                        !batch.Contains(id) &&
                        !IsEmployeeReturnAlreadyQueued(mgr, id))
                    {
                        batch.Add(id);
                    }
                }
                if (batch.Count == 0)
                {
                    return "待归还的员工已在今日访客队列或柜台中，无需重复召唤。";
                }
            }
            else
            {
                // B3：若强行提前叫回外派中员工，同步清理其 Deployments 记录并挂上疲惫，防止夜间重复归还
                foreach (var kv in save.Employees)
                {
                    var emp = kv.Value;
                    if (emp == null || !emp.IsDeployed) continue;
                    if (IsEmployeeReturnAlreadyQueued(mgr, kv.Key)) continue;

                    var rec = save.Deployments.Find(d => d != null && string.Equals(d.EmployeeId, kv.Key, StringComparison.OrdinalIgnoreCase));
                    if (rec != null)
                    {
                        emp.FatigueDaysRemaining += Math.Max(1, rec.DaysTotal);
                        emp.AntiFatigueDosesThisCycle = 0;
                        save.Deployments.Remove(rec);
                    }

                    batch.Add(kv.Key);
                    if (!save.PendingReturns.Contains(kv.Key)) save.PendingReturns.Add(kv.Key);
                }
                WildeSaveRepository.MarkDirty();
            }

            if (batch.Count == 0)
            {
                return "当前没有正在外派中或待归还的真实员工（请先通过外派雇主外派 1 位员工后再测试归还）。";
            }

            int day = GetCurrentGameDay();
            if (day >= 0) _lastReturnInjectDay = day;

            int maxPerBatch = Math.Max(1, WildeBalanceConfig.Current.Operations.BatchReturnMaxContainers);
            var subBatches = new List<List<string>>();
            for (int i = 0; i < batch.Count; i += maxPerBatch)
            {
                int count = Math.Min(maxPerBatch, batch.Count - i);
                subBatches.Add(batch.GetRange(i, count));
            }
            for (int bIdx = subBatches.Count - 1; bIdx >= 0; bIdx--)
            {
                var subBatch = subBatches[bIdx];
                foreach (var sid in subBatch) QueuedReturnEmployeeIds.Add(sid);
                mgr.AddNextClient(CreateReturnClient(subBatch, isCollective: subBatch.Count > 1));
            }
            if (!PlayerStore.Instance.IsClientPresent())
            {
                try { PlayerStore.Instance.TryCallNextClient(); } catch { }
            }
            return $"已将真实外派员工（共 {batch.Count} 人）的原生归还代表排入队首（已加防重锁，不会重复归还）。";
        }

        #region 6. 贫穷者以物换物「卖身契」选项（不限性别，沿用当前顾客原版立绘）

        public static bool HasBarterContractOption(StoreClient client)
        {
            if (client == null || client.barterOffer == null) return false;
            return BarterContractCandidates.ContainsKey(client.barterOffer);
        }

        /// <summary>
        /// 在原版贫穷拾荒者（CreateBarterFoodMultiOffer）的原生翻页方案中追加「签下卖身契」方案
        /// </summary>
        public static void TryAppendBarterContractOffer(BarterOffer offer)
        {
            if (offer == null) return;
            if (!WildeTechTree.IsMinistry1Unlocked) return;

            var ops = WildeBalanceConfig.Current.Operations;
            if (ops.BarterContractChance <= 0f) return;
            if (ops.BarterContractChance < 1f && UnityEngine.Random.value >= ops.BarterContractChance) return;

            // 先占位标记该 BarterOffer 拥有卖身契选项；真正翻页到该页时再按当前在场顾客立绘具现化
            BarterContractCandidates[offer] = null;

            offer.AddOfferSet(() =>
            {
                if (!PlayerStore.HasInstance || PlayerStore.Instance == null) return;

                var currentClient = PlayerStore.Instance.currentClientInstance?.GetClientBlueprint();
                if (!BarterContractCandidates.TryGetValue(offer, out var candidate) || candidate == null)
                {
                    candidate = CreateBarterContractCandidate(currentClient);
                    BarterContractCandidates[offer] = candidate;
                }

                var container = WildeEmployeeContainerService.CreateUnregisteredCandidateContainer(candidate, 1);
                if (container != null)
                {
                    PlayerStore.Instance.AddDirectSellingItemToTable(container, false, false, true, 0);
                }
            });
        }

        private static EmployeeContainerData CreateBarterContractCandidate(StoreClient currentClient)
        {
            var bal = WildeBalanceConfig.Current;
            var ops = bal.Operations;
            int unifiedDaily = Math.Max(1, bal.PricingAndEconomy.UnifiedHumanDailyPrice);
            var tags = RollCandidateTags(secondTagChance: 0.65f, out _);

            string portrait = currentClient != null ? (currentClient.spriteName ?? string.Empty) : string.Empty;
            if (string.IsNullOrEmpty(portrait))
            {
                try { portrait = SpriteDict.GetRandomScavSpriteName(); } catch { }
            }

            string pickedName = CandidateNames[UnityEngine.Random.Range(0, CandidateNames.Length)];
            var barterEmp = new EmployeeContainerData
            {
                EmployeeId = $"barter_{Guid.NewGuid().ToString("N").Substring(0, 8)}",
                DisplayName = $"{pickedName}(典身)",
                PortraitKey = portrait,
                CargoCategory = CargoCategory.Human,
                UnitTypeId = "human",
                SourceModId = ModEntry.ModId,
                AppearanceBasePrice = unifiedDaily,
                ContractDaysRemaining = Math.Max(1, ops.BarterContractDays),
                Satisfaction = Mathf.Clamp(ops.BarterContractInitialSatisfaction, 10, 100),
                HungerValue = Mathf.Clamp(ops.BarterContractInitialHunger, 10, 100),
                HydrationValue = Mathf.Clamp(ops.BarterContractInitialHydration, 10, 100),
                Tags = tags
            };
            WildeEmployeeProfileService.EnsureEmployeeProfileInitialized(barterEmp);
            return barterEmp;
        }

        /// <summary>
        /// PlayerStore.AcceptBarter Prefix：捕获当前前台待交付给玩家的「卖身契」候选员工容器
        /// </summary>
        public static void CapturePendingBarterContractOnAccept()
        {
            _pendingAcceptedBarterContainer = null;
            _pendingAcceptedBarterCandidate = null;

            if (!PlayerStore.HasInstance || PlayerStore.Instance == null || EmporiumEntry.Instance == null) return;
            var frontInv = EmporiumEntry.Instance.frontInvinvElement;
            if (frontInv?.childItems == null) return;

            var activeClient = PlayerStore.Instance.currentClientInstance?.GetClientBlueprint();
            if (activeClient?.barterOffer == null) return;
            if (!BarterContractCandidates.TryGetValue(activeClient.barterOffer, out var candidate) || candidate == null)
            {
                return;
            }

            for (int i = 0; i < frontInv.childItems.Count; i++)
            {
                var item = frontInv.childItems[i];
                if (item == null || GeneralHelper.IsItemOwned(item)) continue;
                if (!item.IsTag(WildeItemIds.TagEmployeeContainer)) continue;

                var emp = WildeEmployeeContainerService.GetEmployeeData(item);
                if (emp != null && string.Equals(emp.EmployeeId, candidate.EmployeeId, StringComparison.OrdinalIgnoreCase))
                {
                    _pendingAcceptedBarterContainer = item;
                    _pendingAcceptedBarterCandidate = candidate;
                    break;
                }
            }
        }

        /// <summary>
        /// PlayerStore.AcceptBarter Postfix：若玩家接受了「卖身契」方案，正式登记入册成为员工并清理会话缓存
        /// </summary>
        public static void CompletePendingBarterContractOnAccept()
        {
            var container = _pendingAcceptedBarterContainer;
            var candidate = _pendingAcceptedBarterCandidate;
            _pendingAcceptedBarterContainer = null;
            _pendingAcceptedBarterCandidate = null;

            var activeClient = PlayerStore.HasInstance
                ? PlayerStore.Instance.currentClientInstance?.GetClientBlueprint()
                : null;

            if (activeClient?.barterOffer != null)
            {
                if (candidate == null &&
                    BarterContractCandidates.TryGetValue(activeClient.barterOffer, out var unused) &&
                    unused != null)
                {
                    WildeEmployeeContainerService.DiscardPendingCandidate(unused.EmployeeId);
                }
                BarterContractCandidates.Remove(activeClient.barterOffer);
            }

            if (container == null || candidate == null) return;

            WildeEmployeeContainerService.RegisterPurchasedCandidate(candidate, container);
            if (PlayerStore.HasInstance)
            {
                PlayerStore.Instance.AddNightLog(
                    WildeText.Get(
                        "wilde_brief_barter_done",
                        candidate.DisplayName,
                        candidate.ContractDaysRemaining,
                        candidate.Satisfaction,
                        candidate.HungerValue,
                        candidate.HydrationValue
                    ),
                    "#98FB98"
                );
            }
        }

        #endregion

        private static void DismissClientSafely(StoreClient activeClient)
        {
            if (activeClient != null && PlayerStore.HasInstance)
            {
                try
                {
                    activeClient.tryInterceptDismiss = null;
                    PlayerStore.Instance.DismissCurrentClient(true, true, true);
                }
                catch { }
            }
        }

        #endregion
    }
}
