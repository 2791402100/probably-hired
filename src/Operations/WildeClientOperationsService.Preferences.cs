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
    public static partial class WildeClientOperationsService
    {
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
            if (useL1OrderTemplate && WildeTagPoolConfig.Current?.Tags != null)
            {
                configuredTraitIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in WildeTagPoolConfig.Current.Tags)
                {
                    if (entry != null) configuredTraitIds.Add(entry.TagId);
                }
            }

            // L1 订单固定拆为：1 个硬性维度要求（按人脉封顶档位避免初期卡死）+ 至少 1 个软性特征偏好（仅加成不拒单）
            int maxDimTierForL1 = ministryTier <= 1 ? 1 : (ministryTier == 2 ? 2 : 3);
            var likePool = new List<DispatchTagDefinition>();
            var fallbackDimPool = new List<DispatchTagDefinition>();
            var traitPool = new List<DispatchTagDefinition>();
            for (int i = 0; i < defs.Count; i++)
            {
                var d = defs[i];
                if (d == null || !d.CanBeLiked) continue;
                if (WildeDimensionConfig.IsMigratedLegacyTag(d.TagId)) continue;
                if (!useL1OrderTemplate)
                {
                    likePool.Add(d);
                }
                else if (WildeDimensionConfig.TryGetDimensionTierIndex(d.TagId, out _, out int dimTierIdx))
                {
                    fallbackDimPool.Add(d);
                    if (dimTierIdx >= 1 && dimTierIdx <= maxDimTierForL1) likePool.Add(d);
                }
                else if ((configuredTraitIds == null || configuredTraitIds.Contains(d.TagId)) &&
                         !string.Equals(d.Category, WildeEquipmentConfig.EquipmentCategory, StringComparison.OrdinalIgnoreCase) &&
                         !string.Equals(d.Category, "flaw", StringComparison.OrdinalIgnoreCase))
                {
                    traitPool.Add(d);
                }
            }
            if (useL1OrderTemplate && likePool.Count == 0) likePool = fallbackDimPool;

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

            int targetCount = useL1OrderTemplate ? Math.Max(2, desiredCount) : Math.Max(1, desiredCount);
            var chosenDefs = new List<DispatchTagDefinition>(targetCount);
            var workingPool = new List<DispatchTagDefinition>(likePool);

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

                // L1 第一条固定从维度池抽取（硬要求）；后续改从正面特征池抽取（软偏好仅加成），不回补维度。
                if (useL1OrderTemplate && c == 0) workingPool = new List<DispatchTagDefinition>(traitPool);
                workingPool.RemoveAll(cand =>
                    cand == null ||
                    string.Equals(cand.TagId, picked.TagId, StringComparison.OrdinalIgnoreCase) ||
                    AreTagsOpposite(picked, cand));
            }

            var dislikePool = new List<DispatchTagDefinition>();
            var fallbackDislikePool = new List<DispatchTagDefinition>();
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
                if (inLiked) continue;
                fallbackDislikePool.Add(d);
                if (useL1OrderTemplate)
                {
                    // L1 厌恶固定只从特征/瑕疵池抽取，严禁再抽维度或装备
                    if (WildeDimensionConfig.TryGetDimensionTierIndex(d.TagId, out _, out _)) continue;
                    if (string.Equals(d.Category, WildeEquipmentConfig.EquipmentCategory, StringComparison.OrdinalIgnoreCase)) continue;
                }
                dislikePool.Add(d);
            }
            if (dislikePool.Count == 0) dislikePool = fallbackDislikePool;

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
                float flawBoost = (useL1OrderTemplate && string.Equals(d.Category, "flaw", StringComparison.OrdinalIgnoreCase)) ? 2.5f : 1.0f;
                return Mathf.Max(0.01f, d.PoolWeight * fMult * oppBoost * flawBoost);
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
        /// 解析单位种族/类型显示名（人类 -> WildeText.Get("wilde_race_human")；支持 L2/L3 注册的非人类物种，如性偶/伪人等）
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
            return string.Equals(normalized, "human", StringComparison.OrdinalIgnoreCase) ? WildeText.Get("wilde_race_human") : normalized;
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
                return baseText + "|" + WildeText.Get("wilde_negot_extra_condition_hasty", string.Join(WildeText.Get("wilde_roster_separator"), extraNames));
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
                : WildeText.Get("wilde_buyer_request_fallback", requestedDays);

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
                ? WildeText.Get("wilde_buyer_disliked_fallback")
                : (state == "liked"
                    ? WildeText.Get("wilde_buyer_liked_fallback")
                    : WildeText.Get("wilde_buyer_neutral_fallback"));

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
    }
}
