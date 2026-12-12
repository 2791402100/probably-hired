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

            string pickedName = WildeText.Get(CandidateNames[UnityEngine.Random.Range(0, CandidateNames.Length)]);
            var barterEmp = new EmployeeContainerData
            {
                EmployeeId = $"barter_{Guid.NewGuid().ToString("N").Substring(0, 8)}",
                DisplayName = WildeText.Get("wilde_roster_pledged", pickedName),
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
                    "#204523"
                );
            }
        }

        #endregion
    }
}
