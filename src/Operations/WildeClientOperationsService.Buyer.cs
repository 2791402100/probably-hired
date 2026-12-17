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
            int reputation = StoreReputation.GetStoreReputation(buyerFaction)?.GetReputation() ?? 0;
            bool riskBuyer = UnityEngine.Random.value < (ops.BuyerRiskByReputation ?? BuyerRiskCurve.Default).Evaluate(reputation);

            int maxEmps = useL1OrderTemplate
                ? WildeOrderSynergy.RollGroupOrderSize(
                    WildeOrderSynergy.CountIdleEligibleEmployees(),
                    reputation,
                    ops.BuyerMaxEmployeesPerOrder,
                    () => UnityEngine.Random.value)
                : Math.Max(1, ops.BuyerMaxEmployeesPerOrder);
            float groupMult = WildeOrderSynergy.GetGroupOrderMultiplier(maxEmps);
            int budget = Mathf.RoundToInt(WildeDispatchEconomy.GetBuyerBudget(buyerFaction, requestedDays, maxEmps) * groupMult);

            var order = new DeploymentBuyerOrder
            {
                RequestedDays = requestedDays,
                MaxEmployees = maxEmps,
                GroupPremiumMultiplier = groupMult,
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
            AssignUniqueClientIdentifier(client, "wilde_buyer");
            client.AddTag("wilde_client_deployment_buyer");
            client.clientFaction = buyerFaction;
            string clientTitle = (useL1OrderTemplate && maxEmps > 1)
                ? WildeText.Get("wilde_group_order_title", occupationName, maxEmps)
                : occupationName;
            client.displayName = clientTitle;
            client.realName = clientTitle;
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
            if (useL1OrderTemplate && maxEmps > 1)
            {
                string groupPrefix = WildeText.Get("wilde_group_order_request", maxEmps, requestedDays, groupMult - 1f);
                requestText = string.IsNullOrEmpty(requestText) ? groupPrefix : $"{groupPrefix}|{requestText}";
            }
            client.mainDialogue = WildeText.BuildMultiSentenceDialogue(client.displayName, requestText);

            string neutralText = ResolveBuyerReactionText("neutral", string.Empty, buyerFaction, persona);
            client.placeRightItemWhenSellingToDialogue = WildeText.BuildMultiSentenceDialogue(client.displayName, neutralText);

            string fCode = GetFactionShortCode(buyerFaction);
            string wrongText = (string.Equals(persona, "hasty", StringComparison.OrdinalIgnoreCase) && WildeText.HasKey("wilde_persona_hasty_wrong_1"))
                ? WildeText.Get("wilde_persona_hasty_wrong_1")
                : (WildeText.HasKey($"wilde_line_buyer_wrong_{fCode}_1")
                    ? WildeText.Pick($"wilde_line_buyer_wrong_{fCode}", 2)
                    : WildeText.Get("wilde_buyer_wrong_fallback"));
            client.placedWrongItemWhenSellingToDialogue = WildeText.BuildMultiSentenceDialogue(client.displayName, wrongText);

            string acceptText = (string.Equals(persona, "hasty", StringComparison.OrdinalIgnoreCase) && WildeText.HasKey("wilde_persona_hasty_accept_1"))
                ? WildeText.Get("wilde_persona_hasty_accept_1")
                : (WildeText.HasKey($"wilde_line_buyer_accept_{fCode}_1")
                    ? WildeText.Pick($"wilde_line_buyer_accept_{fCode}", 2, requestedDays)
                    : WildeText.Get("wilde_buyer_accept_fallback"));
            client.acceptDealDialogue = WildeText.SetChainPriority(
                WildeText.BuildMultiSentenceDialogue(client.displayName, acceptText),
                5
            );
            client.acceptDealDialogueLastLine = WildeText.GetLastDialogueNode(client.acceptDealDialogue);
            client.allDoneDialogue = WildeText.SetChainPriority(
                StoreClientDialogList.GetRandomDialogDone().SetEndAction(() =>
                {
                    if (PlayerStore.HasInstance && PlayerStore.Instance.currentClientInstance?.GetClientBlueprint() == client)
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
            out bool contractOk,
            GameItem container = null)
        {
            if (emp == null || EmployeeUnitAvailability.IsSuspended(emp))
            {
                raceOk = aliveOk = fatigueOk = injuryOk = vitalsOk = contractOk = false;
                return;
            }

            WildeEmployeeContainerService.RefreshVisualTier(emp);
            string empRace = string.IsNullOrWhiteSpace(emp.UnitTypeId) ? "human" : emp.UnitTypeId.Trim();
            raceOk = order == null ||
                     string.IsNullOrWhiteSpace(order.RequiredUnitTypeId) ||
                     string.Equals(empRace, order.RequiredUnitTypeId, StringComparison.OrdinalIgnoreCase) ||
                     order.UseL1OrderTemplate && string.Equals(order.RequiredUnitTypeId, "human", StringComparison.OrdinalIgnoreCase) &&
                     EmployeeUnitAvailability.IsNonBiological(emp);

            aliveOk = emp.VisualTier != EmployeeVisualTier.Grey_Dead;
            WildeDispatchEconomy.GetDispatchHealth(emp, container, out fatigueOk, out injuryOk, out vitalsOk);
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
                : WildeText.Get("wilde_buyer_wrong_fallback");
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
                rejectReason = WildeText.Get("wilde_reason_invalid_order");
                return false;
            }

            int slots = order.MaxEmployees - order.SoldCount;
            int available = GetLiveClientBudget(client, order);
            foreach (var placed in order.TableItemsOrdered)
            {
                if (placed == item) break;
                if (placed != null)
                    TrySelectBuyerItem(client, order, placed, ref slots, ref available, out _, out _, out _);
            }
            bool accepted = TrySelectBuyerItem(client, order, item, ref slots, ref available,
                out rejectReason, out rejectCode, out quote);
            if (!accepted) ApplyRejectDialogue(client, order, rejectCode);
            return accepted;
        }

        // Only accepted rows reserve a slot and budget. Never play a preceding row's dialogue.
        private static bool TrySelectBuyerItem(StoreClient client, DeploymentBuyerOrder order, GameItem item,
            ref int slots, ref int available, out string rejectReason, out BuyerRejectCode rejectCode,
            out DeploymentQuoteResult quote)
        {
            quote = null;
            rejectCode = BuyerRejectCode.None;
            rejectReason = string.Empty;
            order.MissingRequiredTag = string.Empty;
            if (ItemPinHelper.IsPinned(item))
            {
                rejectCode = BuyerRejectCode.Invalid;
                rejectReason = WildeText.Get("wilde_reason_invalid_order");
                return false;
            }
            if (!item.IsTag(WildeItemIds.TagEmployeeContainer))
            {
                rejectCode = BuyerRejectCode.WrongItem;
                rejectReason = WildeText.Get("wilde_reason_container_only");
                // T-L2-9 ③：非员工容器（如往在台档案箱内槽放避孕套/道具）绝不改写拒收对话，保留原版「不感兴趣」语义
                return false;
            }

            var emp = WildeEmployeeContainerService.GetEmployeeData(item);
            if (emp == null)
            {
                rejectCode = BuyerRejectCode.Invalid;
                rejectReason = WildeText.Get("wilde_reason_unbound");
                return false;
            }

            if (EmployeeUnitAvailability.IsSuspended(emp))
            {
                rejectCode = BuyerRejectCode.Invalid;
                rejectReason = WildeText.Get("wilde_reason_unavailable");
                return false;
            }

            EvaluateBuyerMandatoryFlags(order, emp, out bool raceOk, out bool aliveOk, out bool fatigueOk, out bool injuryOk, out bool vitalsOk, out bool contractOk, item);

            if (!raceOk)
            {
                rejectCode = BuyerRejectCode.WrongRace;
                rejectReason = WildeText.Get("wilde_reason_species", GetRaceDisplayName(order.RequiredUnitTypeId));
                return false;
            }

            if (!aliveOk)
            {
                rejectCode = BuyerRejectCode.Dead;
                rejectReason = WildeText.Get("wilde_reason_dead_vendor");
                return false;
            }

            if (!contractOk)
            {
                rejectCode = BuyerRejectCode.ContractShort;
                rejectReason = WildeText.Get("wilde_reason_expired");
                return false;
            }

            if (!fatigueOk)
            {
                rejectCode = BuyerRejectCode.Fatigue;
                rejectReason = WildeText.Get("wilde_reason_fatigued", emp.FatigueDaysRemaining);
                return false;
            }

            if (!injuryOk)
            {
                rejectCode = BuyerRejectCode.Overdose;
                rejectReason = WildeText.Get("wilde_reason_injury");
                return false;
            }

            if (!vitalsOk)
            {
                rejectCode = BuyerRejectCode.Starving;
                rejectReason = WildeText.Get(EmployeeUnitAvailability.IsNonBiological(emp) ? "wilde_reason_unavailable" : "wilde_reason_starving");
                return false;
            }

            if (order.SoldCount >= order.MaxEmployees)
            {
                rejectCode = BuyerRejectCode.QuotaFull;
                rejectReason = WildeText.Get("wilde_reason_quota", order.MaxEmployees);
                return false;
            }

            // L1 订单固定硬校验维度要求、软性特征仅加成不拒单；L2 启用 RequireAtLeastOneLikedTag 时至少命中 1 条即可。
            var reqLikedTags = GetEffectiveOrderLikedTags(order);
            if (reqLikedTags.Count > 1 || (order.UseL1OrderTemplate && reqLikedTags.Count >= 1))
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
                return false;
            }

            if (order.MaxEmployees > 1 && order.GroupPremiumMultiplier > 1.0001f)
            {
                quote.TotalPrice = Math.Max(1, Mathf.RoundToInt(quote.TotalPrice * order.GroupPremiumMultiplier));
                string bonusNote = WildeText.Get("wilde_group_order_bonus", order.MaxEmployees, order.GroupPremiumMultiplier - 1f);
                quote.BreakdownText = string.IsNullOrEmpty(quote.BreakdownText)
                    ? bonusNote
                    : $"{quote.BreakdownText} / {bonusNote}";
            }

            // 柜台前置校验链第 2 步：广播给子 Mod 校验（如特殊阵营搜查、缺件拒收）
            if (ModEntry.DispatchRegistry != null)
            {
                foreach (var bridge in ModEntry.DispatchRegistry.TradeBridges)
                {
                    if (bridge != null && !bridge.ValidateCounterUnit(emp, item, client, out string bridgeReject))
                    {
                        rejectCode = BuyerRejectCode.BridgeBlocked;
                        rejectReason = string.IsNullOrEmpty(bridgeReject) ? WildeText.Get("wilde_reason_special") : bridgeReject;
                        return false;
                    }
                }
            }

            if (slots <= 0)
            {
                rejectCode = BuyerRejectCode.QuotaFull;
                rejectReason = WildeText.Get("wilde_reason_counter_full", order.MaxEmployees);
                return false;
            }

            int livePrice = ApplyBargainPriceFactor(item, quote.TotalPrice);
            if (livePrice > available)
            {
                rejectCode = BuyerRejectCode.OverBudget;
                rejectReason = WildeText.Get("wilde_reason_budget", livePrice, available);
                return false;
            }

            slots--;
            available -= livePrice;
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
                rejectReason = WildeText.Get("wilde_reason_container_only");
                totalPrice = 0;
                return false;
            }

            if (client != null && item != null && TryGetBuyerOrder(client, out var order) && order != null)
            {
                int liveBudget = GetLiveClientBudget(client, order);
                foreach (var row in order.TableItemsOrdered)
                {
                    if (row == null || !order.EvalCache.TryGetValue(row, out var prior) ||
                        prior.Pinned != ItemPinHelper.IsPinned(row) || prior.LiveBudget != liveBudget ||
                        Math.Abs(prior.BargainFactor - GetBargainPriceFactor(row)) >= 0.0001)
                    {
                        RefreshBuyerTableQuotes(client, order);
                        break;
                    }
                }
                if (order.EvalCache.TryGetValue(item, out var cached))
                {
                    rejectReason = cached.RejectReason;
                    totalPrice = cached.TotalPrice;
                    order.MissingRequiredTag = cached.MissingTag;
                    if (!cached.Accepted) ApplyRejectDialogue(client, order, cached.RejectCode);
                    return cached.Accepted;
                }
                bool ok = EvaluateBuyerAcceptance(client, item, out rejectReason, out var quote);
                totalPrice = ok ? ApplyBargainPriceFactor(item, quote.TotalPrice) : 0;
                return ok;
            }

            rejectReason = WildeText.Get("wilde_reason_invalid_order");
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

        private static bool RecordBuyerSale(StoreClient client, DeploymentBuyerOrder order, int paid)
        {
            order.SoldCount++;
            // PlayerStore has already debited the live (possibly renegotiated) budget.
            order.RemainingBudget = client.useClientBudget
                ? Math.Max(0, client.GetBudget()) : Math.Max(0, order.RemainingBudget - paid);
            if (order.SoldCount >= order.MaxEmployees || order.RemainingBudget <= 0)
            {
                // 名额已满或预算见底时同步将原版 clientBudget 置 0，使 StoreClientInstance.IsClientBusinessDone 原生返回 true 并在成交台词后自动离场
                order.RemainingBudget = 0;
                client.OverrideBudget(0);
            }
            return order.MaxEmployees > 1 && order.SoldCount == order.MaxEmployees &&
                !order.SuppressDefaultGroupRepBonus;
        }

        private static void RefreshBuyerTableQuotes(StoreClient client, DeploymentBuyerOrder order)
        {
            PurgeNonContainerOrderResidues(order);
            order.EvalCache.Clear();
            int liveBudget = GetLiveClientBudget(client, order);
            int available = liveBudget;
            int slots = order.MaxEmployees - order.SoldCount;
            foreach (var it in order.TableItemsOrdered)
            {
                bool ok = TrySelectBuyerItem(client, order, it, ref slots, ref available, out string reason, out var code, out var quote);
                int basePrice = (ok && quote != null && quote.TotalPrice > 0) ? quote.TotalPrice : 0;
                int livePrice = basePrice > 0 ? ApplyBargainPriceFactor(it, basePrice) : 0;
                order.EvalCache[it] = new CachedBuyerEval
                {
                    Accepted = ok,
                    RejectCode = code,
                    RejectReason = reason,
                    TotalPrice = livePrice,
                    LiveBudget = liveBudget,
                    Pinned = ItemPinHelper.IsPinned(it),
                    MissingTag = order.MissingRequiredTag,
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
        internal static bool TryPrepareNativeUnitSale(StoreClient client, GameItem item)
        {
            if (item == null || !item.IsTag(WildeItemIds.TagEmployeeContainer)) return true;
            var employee = WildeEmployeeContainerService.GetEmployeeData(item);
            if (EmployeeUnitAvailability.IsSuspended(employee)) return false;
            if (!EmployeeUnitAvailability.IsNonBiological(employee)) return true;
            // Ordinary disposals of a destroyed unit still use the existing salvage route.
            if (employee.VisualTier == EmployeeVisualTier.Grey_Dead) return true;
            if (!TryGetBuyerOrder(client, out var order) || order == null || !order.UseL1OrderTemplate) return false;
            int slots = order.MaxEmployees - order.SoldCount;
            int budget = GetLiveClientBudget(client, order);
            return TrySelectBuyerItem(client, order, item, ref slots, ref budget, out _, out _, out var quote) &&
                WildeUnitDeploymentService.PrepareNative(employee, item, quote);
        }

        public static void HandleSoldItemToActiveBuyer(StoreClient client, GameItem item, int finalPrice)
        {
            if (client == null || item == null || !item.IsTag(WildeItemIds.TagEmployeeContainer)) return;
            if (!TryGetBuyerOrder(client, out var order) || order == null) return;

            var emp = WildeEmployeeContainerService.GetEmployeeData(item);
            if (emp == null || emp.IsDeployed) return;

            var q = WildeUnitDeploymentService.PreparedQuote(item);
            if (q == null)
            {
                if (EmployeeUnitAvailability.IsNonBiological(emp)) return;
                q = WildePricingAndDeploymentService.EvaluateDeploymentOffer(emp, item, order.RequestedDays,
                    GetEffectiveOrderLikedTags(order), new List<string> { order.DislikedTag });
                if (order.MaxEmployees > 1 && order.GroupPremiumMultiplier > 1.0001f)
                    q.TotalPrice = Math.Max(1, Mathf.RoundToInt(q.TotalPrice * order.GroupPremiumMultiplier));
            }
            int paid = finalPrice > 0 ? finalPrice : q.TotalPrice;
            if (!WildePricingAndDeploymentService.StartDeployment(
                emp,
                item,
                q,
                order.RiskBuyer,
                out _,
                handledByNativeTrade: true,
                nativeFinalPrice: paid,
                buyerFaction: order.BuyerFaction
            )) return;

            if (RecordBuyerSale(client, order, paid))
            {
                int repBonus = Math.Max(0, WildeGrowthConfig.Current.GroupOrderExtraRepBonus);
                if (repBonus > 0)
                {
                    try
                    {
                        StoreReputation.GetStoreReputation(order.BuyerFaction)?.ModReputation(repBonus);
                        if (PlayerStore.HasInstance)
                        {
                            PlayerStore.Instance.AddNightLog(
                                WildeText.Get("wilde_group_order_rep_log", order.MaxEmployees, WildePricingAndDeploymentService.GetFactionLabel(order.BuyerFaction), repBonus),
                                "#1E4B3A");
                        }
                    }
                    catch { }
                }
            }
            order.TableItemsOrdered.Remove(item);
            ActiveQuoteOverrides.Remove(item);
            PurgeNonContainerOrderResidues(order);

            // 触发伴随立绘演出：员工立绘按官方动画走到雇主身侧，随雇主一起离开
            WildeCompanionVisualService.ShowDeployedEmployeeBesideBuyer(emp);

            RefreshBuyerTableQuotes(client, order);
        }

        #endregion
    }
}
