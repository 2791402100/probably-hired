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
    }
}
