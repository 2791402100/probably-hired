using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;
using WildeHumanMod.Items;
using WildeHumanMod.LifeSupport;
using WildeHumanMod.Tech;
using WildeHumanMod.Text;

namespace WildeHumanMod.Operations
{
    /// <summary>
    /// 《劳务派遣》L1 商业供货池与独立同行收尸商人服务：
    /// - 仅向原版常规食品/医疗/日用品供货池追加 L1 合法补给与原版卫生/避孕耗材权重（已剥离屠夫非法池至 L2《皮条客》）；
    /// - 提供独立「同行商人」（调用原版商人立绘 GetRandomMerchantSpriteName），按 30~45 元止损回收 Grey_Dead 死亡容器。
    /// </summary>
    public static class WildeSupplyAndVendorService
    {
        public const string PeerCorpseMerchantTag = "wilde_peer_corpse_merchant";

        private static bool _lootTablesRegistered;

        public static void OnLootTablesLoaded()
        {
            if (_lootTablesRegistered) return;

            try
            {
                int patchedTables = 0;
                var tableIds = LootRegistry.TableIds;
                if (tableIds != null)
                {
                    foreach (var tableId in new List<string>(tableIds))
                    {
                        if (string.IsNullOrEmpty(tableId)) continue;
                        string lower = tableId.ToLowerInvariant();

                        if (lower.Contains("food") || lower.Contains("packed"))
                        {
                            LootRegistry.AddEntry(ModEntry.ModId, tableId, WildeItemIds.HighEnergyPack, 0.35f);
                            patchedTables++;
                        }
                        else if (lower.Contains("med"))
                        {
                            LootRegistry.AddEntry(ModEntry.ModId, tableId, WildeItemIds.AntiFatigueDrug, 0.25f);
                            LootRegistry.AddEntry(ModEntry.ModId, tableId, WildeItemIds.VanillaBirthControlPill, 0.30f);
                            patchedTables++;
                        }
                        else if (lower.Contains("amenit") || lower.Contains("household") || lower.Contains("misc"))
                        {
                            LootRegistry.AddEntry(ModEntry.ModId, tableId, WildeItemIds.VanillaPackCondom, 0.30f);
                            LootRegistry.AddEntry(ModEntry.ModId, tableId, WildeItemIds.VanillaToothpaste, 0.25f);
                            LootRegistry.AddEntry(ModEntry.ModId, tableId, WildeItemIds.VanillaToiletPaper, 0.25f);
                            LootRegistry.AddEntry(ModEntry.ModId, tableId, WildeItemIds.DisguiseSticker, 0.15f);
                            LootRegistry.AddEntry(ModEntry.ModId, tableId, WildeItemIds.HeadBeautifier, 0.15f);
                            LootRegistry.AddEntry(ModEntry.ModId, tableId, WildeItemIds.PostureCorrector, 0.15f);
                            LootRegistry.AddEntry(ModEntry.ModId, tableId, WildeItemIds.TeleprompterGoggles, 0.15f);
                            patchedTables++;
                        }
                        else if (lower.Contains("tool") || lower.Contains("tech") || lower.Contains("mech") || lower.Contains("hardware"))
                        {
                            LootRegistry.AddEntry(ModEntry.ModId, tableId, WildeItemIds.Exoskeleton, 0.18f);
                            patchedTables++;
                        }
                    }
                }

                _lootTablesRegistered = true;
                if (WildeModSettings.DebugLogEnabled)
                {
                    Debug.Log($"[{ModEntry.ModDisplayName}] L1 合法供货池联动完成：已向 {patchedTables} 个原版常规表追加权重。");
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 注册 L1 供货池时警告（非致命）: {ex.Message}");
            }
        }

        public static void ResetLootTableRegistrationFlag()
        {
            _lootTablesRegistered = false;
        }

        /// <summary>
        /// 判定顾客是否允许收购灰字死亡容器（L1 独立同行收尸商人 & 原版职业商人）
        /// </summary>
        public static bool IsCorpseRecycleBuyer(StoreClient client)
        {
            if (client == null) return false;
            if (WildeClientOperationsService.TryGetBuyerOrder(client, out _)) return false;
            if (client.IsTag(PeerCorpseMerchantTag)) return true;

            string cid = client.identifier ?? string.Empty;
            string faction = client.clientFaction ?? string.Empty;

            // 支持子 Mod 通过 ILaborDispatchApi.RegisterSpecialVendorBinding 注册自定义回收商 ID
            string customCorpseVendor = ModEntry.DispatchRegistry?.GetSpecialVendorBinding("corpse_vendor", string.Empty);
            if (!string.IsNullOrEmpty(customCorpseVendor) &&
                cid.Equals(customCorpseVendor, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (cid.StartsWith("scavGeneric", StringComparison.OrdinalIgnoreCase) ||
                cid.StartsWith("thiefGeneric", StringComparison.OrdinalIgnoreCase) ||
                cid.Equals("hypertech_smuggler", StringComparison.OrdinalIgnoreCase) ||
                cid.Equals("expeditionSupplier", StringComparison.OrdinalIgnoreCase) ||
                cid.StartsWith("courrier", StringComparison.OrdinalIgnoreCase) ||
                faction.Equals("FACTION_BLACK_MARKET", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        public static int GetCorpseRecyclePrice(EmployeeContainerData emp)
        {
            var eco = WildeBalanceConfig.Current.PricingAndEconomy;
            int min = Math.Max(1, eco.CorpseRecyclePriceMin);
            int max = Math.Max(min, eco.CorpseRecyclePriceMax);
            if (emp == null || string.IsNullOrEmpty(emp.EmployeeId)) return min;

            int span = max - min + 1;
            int offset = Math.Abs(emp.EmployeeId.GetHashCode()) % span;
            return min + offset;
        }

        public static void TryAppendRegularSupplierStock(string category)
        {
            if (!WildeTechTree.IsMinistry1Unlocked) return;
            if (!PlayerStore.HasInstance || PlayerStore.Instance == null) return;

            try
            {
                switch (category)
                {
                    case "food":
                        if (UnityEngine.Random.value < 0.45f)
                            PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.HighEnergyPack, false, false, true, 0);
                        break;

                    case "medical":
                        if (UnityEngine.Random.value < 0.40f)
                            PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.AntiFatigueDrug, false, false, true, 0);
                        if (UnityEngine.Random.value < Mathf.Clamp01(WildeBalanceConfig.Current.ConsumablesAndDrugs.AntiFatigueLiteRegularStockChance))
                            PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.AntiFatigueLite, false, false, true, 0);
                        if (UnityEngine.Random.value < 0.35f)
                            PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.VanillaBirthControlPill, false, false, true, 0);
                        break;

                    case "thief_medical":
                        // 小偷药物池（VENDOR_CHANNELS §六.3 彩蛋）：真疲惫清为主，偶夹稀释货「疲惫轻」
                        if (UnityEngine.Random.value < 0.35f)
                            PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.AntiFatigueDrug, false, false, true, 0);
                        if (UnityEngine.Random.value < 0.18f)
                            PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.AntiFatigueLite, false, false, true, 0);
                        if (UnityEngine.Random.value < 0.30f)
                            PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.VanillaBirthControlPill, false, false, true, 0);
                        break;

                    case "household":
                        if (UnityEngine.Random.value < 0.35f)
                            PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.VanillaPackCondom, false, false, true, 0);
                        if (UnityEngine.Random.value < 0.25f)
                            PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.VanillaToothpaste, false, false, true, 0);
                        if (UnityEngine.Random.value < 0.25f)
                            PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.VanillaToiletPaper, false, false, true, 0);
                        if (UnityEngine.Random.value < 0.20f)
                            PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.DisguiseSticker, false, false, true, 0);
                        break;
                }

                // 商业货架注入池：遍历 L2/L3 子 Mod 注册的额外货架商品（互不顶替）
                if (ModEntry.DispatchRegistry != null)
                {
                    foreach (var entry in ModEntry.DispatchRegistry.VendorStocks)
                    {
                        if (entry == null || !string.Equals(entry.Category, category, StringComparison.OrdinalIgnoreCase)) continue;
                        if (entry.UnlockCondition != null && !entry.UnlockCondition()) continue;
                        if (UnityEngine.Random.value < entry.Chance)
                        {
                            PlayerStore.Instance.TryAddDirectSellingItemToTable(entry.ItemId, false, false, true, 0);
                        }
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// 订阅官方 ModHook.OnPlaceInventorInventoryItemLate：在 Dr. Jackson 博士原生柜台铺货「营养膏发放机」（零 Harmony）
        /// </summary>
        public static void HandlePlaceInventorInventoryItemLate(List<GameItem> allOwnedItems)
        {
            if (!WildeTechTree.IsMinistry1Unlocked) return;
            if (!PlayerStore.HasInstance || PlayerStore.Instance == null) return;

            try
            {
                bool ownsCabinet = allOwnedItems?.Exists(it => it?.identifier == WildeItemIds.AutoCareCabinet) == true ||
                    WildeLifeSupportService.FindAllStoreItemsWithTag(WildeItemIds.AutoCareCabinet).Count > 0;
                if (!ownsCabinet)
                    SafeTryAddDirectSellingItemToTable(WildeItemIds.AutoCareCabinet, "Dr.Jackson");
                SafeTryAddDirectSellingItemToTable(WildeItemIds.EvacBeacon, "Dr.Jackson");
                bool alreadyOwnsDispenser = false;
                if (allOwnedItems != null)
                {
                    for (int i = 0; i < allOwnedItems.Count; i++)
                    {
                        var it = allOwnedItems[i];
                        if (it != null && (it.IsTag(WildeItemIds.TagNutrientDispenser) ||
                            string.Equals(it.identifier, WildeItemIds.NutrientDispenser, StringComparison.OrdinalIgnoreCase)))
                        {
                            alreadyOwnsDispenser = true;
                            break;
                        }
                    }
                }

                // 未持有营养膏发放机时必上架 1 台；已持有时按 20% 概率偶发补货方便多机扩张
                if (!alreadyOwnsDispenser || UnityEngine.Random.value < 0.20f)
                {
                    PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.NutrientDispenser, false, false, true, 0);
                }

                // 杰克逊博士发明家货架同步高概率铺货 L1-1 辅助外骨骼与伪装贴纸
                if (UnityEngine.Random.value < 0.45f)
                {
                    PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.Exoskeleton, false, false, true, 0);
                }
                if (UnityEngine.Random.value < 0.35f)
                {
                    PlayerStore.Instance.TryAddDirectSellingItemToTable(WildeItemIds.DisguiseSticker, false, false, true, 0);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 杰克逊博士柜台铺货营养膏发放机警告: {ex.Message}");
            }
        }

        public static void HandleCorpseSold(GameItem corpseContainer, int paidPrice)
        {
            if (corpseContainer == null || !corpseContainer.IsTag(WildeItemIds.TagEmployeeContainer)) return;

            var emp = WildeEmployeeContainerService.GetEmployeeData(corpseContainer);
            if (emp == null || emp.VisualTier != EmployeeVisualTier.Grey_Dead) return;

            string empId = emp.EmployeeId;
            string empName = emp.DisplayName;
            int price = paidPrice > 0 ? paidPrice : GetCorpseRecyclePrice(emp);

            var save = WildeSaveRepository.Current;
            save.Employees.Remove(empId);
            save.PriorityList.Remove(empId);
            save.PendingReturns.Remove(empId);
            save.PendingRenewals.Remove(empId);
            save.Deployments.RemoveAll(d => d != null && string.Equals(d.EmployeeId, empId, StringComparison.OrdinalIgnoreCase));

            WildeEmployeeContainerService.UnbindAndSafeDestroyContainer(corpseContainer);

            WildeSaveRepository.MarkDirty();
            WildeLifeSupportService.RefreshAllDispenserVisuals();

            if (PlayerStore.HasInstance)
            {
                PlayerStore.Instance.AddNightLog(
                    WildeText.Get("wilde_brief_corpse_recycled", empName, price),
                    "#4A4A52"
                );
            }
        }

        /// <summary>
        /// 独立同行商人（原版商人立绘 + ClientIntent.SELLNBUY 双栖）：
        /// - 售货：按 config/wilde_balance.json 的 peer_merchant_stock（默认高能食品×2 + 水包×3）与 peer_merchant_equipment_pool（随机 1~2 件不重复）及子 Mod "peer_merchant" 扩展池摆货；
        /// - 收货：按 30~45 信用点止损回收 Grey_Dead 灰字死亡档案箱（活员工拒收）。
        /// </summary>
        public static StoreClient CreatePeerMerchantClient()
        {
            string peerName = WildeText.Get("wilde_peer_name");
            var client = new StoreClient();
            client.identifier = "wilde_peer_merchant";
            client.AddTag(PeerCorpseMerchantTag);
            client.displayName = peerName;
            client.realName = peerName;
            client.clientIntent = StoreClient.ClientIntent.SELLNBUY;
            client.clientBuyingTagList = new List<string> { WildeItemIds.TagEmployeeContainer };
            client.useClientBudget = false;
            client.acceptRetailMarkup = false;
            client.isBargainAvailable = true;
            client.dismissable = true;

            try
            {
                string merchantSprite = SpriteDict.GetRandomMerchantSpriteName();
                if (!string.IsNullOrEmpty(merchantSprite))
                {
                    client.spriteName = merchantSprite;
                    client.possibleSprites = new List<string> { merchantSprite };
                }
            }
            catch { }

            var eco = WildeBalanceConfig.Current.PricingAndEconomy;
            client.mainDialogue = WildeText.BuildMultiSentenceDialogue(
                peerName,
                WildeText.Get("wilde_line_peer_greeting", eco.CorpseRecyclePriceMin, eco.CorpseRecyclePriceMax)
            );
            client.acceptDealDialogue = WildeText.SetChainPriority(
                WildeText.BuildMultiSentenceDialogue(
                    peerName,
                    WildeText.Pick("wilde_line_peer_accept", 2)
                ),
                5
            );
            client.acceptDealDialogueLastLine = WildeText.GetLastDialogueNode(client.acceptDealDialogue);

            bool stockPlaced = false;
            client.OnArrival = () =>
            {
                if (stockPlaced || !PlayerStore.HasInstance || PlayerStore.Instance == null) return;
                stockPlaced = true;
                PlacePeerMerchantStockOnTable();
            };

            client.onItemBought = (item, cost) => HandleCorpseSold(item, cost);
            client.CompleteClientCreation(true);
            return client;
        }

        private static void SafeTryAddDirectSellingItemToTable(string itemId, string vendorContext)
        {
            if (string.IsNullOrWhiteSpace(itemId) || !PlayerStore.HasInstance || PlayerStore.Instance == null) return;
            try
            {
                PlayerStore.Instance.TryAddDirectSellingItemToTable(itemId, false, false, true, 0);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] {vendorContext} 摆放商品 '{itemId}' 失败，已跳过继续摆放其余商品: {ex.Message}");
            }
        }

        private static void PlacePeerMerchantStockOnTable()
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance == null) return;

            try
            {
                if (UnityEngine.Random.value < Mathf.Clamp01(WildeGrowthConfig.Current.PeerBeaconChance))
                    SafeTryAddDirectSellingItemToTable(WildeItemIds.EvacBeacon, "同行商人");
                var stockList = WildeBalanceConfig.Current.Operations.PeerMerchantStock;
                if (stockList != null)
                {
                    for (int i = 0; i < stockList.Count; i++)
                    {
                        var entry = stockList[i];
                        if (entry == null || string.IsNullOrWhiteSpace(entry.ItemId)) continue;
                        if (entry.Chance < 1f && UnityEngine.Random.value >= entry.Chance) continue;

                        int minC = Math.Max(0, entry.MinCount);
                        int maxC = Math.Max(minC, entry.MaxCount);
                        int count = minC == maxC ? minC : UnityEngine.Random.Range(minC, maxC + 1);
                        for (int n = 0; n < count; n++)
                        {
                            SafeTryAddDirectSellingItemToTable(entry.ItemId, "同行商人");
                        }
                    }
                }

                var ops = WildeBalanceConfig.Current.Operations;
                var candidates = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (ops.PeerMerchantEquipmentPool != null)
                {
                    for (int i = 0; i < ops.PeerMerchantEquipmentPool.Count; i++)
                    {
                        string eqId = ops.PeerMerchantEquipmentPool[i]?.Trim();
                        if (!string.IsNullOrEmpty(eqId) && seen.Add(eqId))
                        {
                            candidates.Add(eqId);
                        }
                    }
                }
                if (candidates.Count == 0 && WildeEquipmentConfig.Current?.Equipment != null)
                {
                    for (int i = 0; i < WildeEquipmentConfig.Current.Equipment.Count; i++)
                    {
                        string eqId = WildeEquipmentConfig.Current.Equipment[i]?.Identifier?.Trim();
                        if (!string.IsNullOrEmpty(eqId) && seen.Add(eqId))
                        {
                            candidates.Add(eqId);
                        }
                    }
                }

                if (candidates.Count > 0)
                {
                    int minEq = Math.Min(candidates.Count, Math.Max(0, ops.PeerMerchantEquipmentMin));
                    int maxEq = Math.Min(candidates.Count, Math.Max(minEq, ops.PeerMerchantEquipmentMax));
                    int targetCount = Math.Min(candidates.Count, minEq == maxEq ? minEq : UnityEngine.Random.Range(minEq, maxEq + 1));
                    for (int k = 0; k < targetCount; k++)
                    {
                        int pickIdx = UnityEngine.Random.Range(k, candidates.Count);
                        string chosenId = candidates[pickIdx];
                        candidates[pickIdx] = candidates[k];
                        candidates[k] = chosenId;
                        SafeTryAddDirectSellingItemToTable(chosenId, "同行商人");
                    }
                }

                // 预留给后续版本与子 Mod 通过 ILaborDispatchApi.RegisterVendorStock("peer_merchant", ...) 追加额外商品
                if (ModEntry.DispatchRegistry != null)
                {
                    foreach (var ext in ModEntry.DispatchRegistry.VendorStocks)
                    {
                        if (ext == null || !string.Equals(ext.Category, "peer_merchant", StringComparison.OrdinalIgnoreCase)) continue;
                        if (ext.UnlockCondition != null && !ext.UnlockCondition()) continue;
                        if (UnityEngine.Random.value < ext.Chance)
                        {
                            SafeTryAddDirectSellingItemToTable(ext.ItemId, "同行商人");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 同行商人摆放补给货架警告: {ex.Message}");
            }
        }

        /// <summary>
        /// F9 调试面板一键召唤同行商人（与周一自然来访共用同一双栖工厂）
        /// </summary>
        public static string SummonPeerCorpseMerchantForDebug()
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.storeClientManager == null)
                return "当前未在营业商店内，无法召唤同行商人。";

            var client = CreatePeerMerchantClient();
            PlayerStore.Instance.storeClientManager.AddNextClient(client);
            if (!PlayerStore.Instance.IsClientPresent())
            {
                try { PlayerStore.Instance.TryCallNextClient(); } catch { }
            }

            return "已召唤【同行商人】（售卖高能营养包与饮用水包 + 回收灰字死亡容器）进店。";
        }

        public static string SpawnDeadTestEmployeeForDebug()
        {
            var emp = new EmployeeContainerData
            {
                EmployeeId = $"dev_dead_{Guid.NewGuid().ToString("N").Substring(0, 6)}",
                DisplayName = "测试员-灰字已故",
                CargoCategory = CargoCategory.Human,
                UnitTypeId = "human",
                SourceModId = ModEntry.ModId,
                AppearanceBasePrice = WildeBalanceConfig.Current.PricingAndEconomy.UnifiedHumanDailyPrice,
                ContractDaysRemaining = 0,
                Satisfaction = 0,
                HungerValue = 0,
                HydrationValue = 0,
                VisualTier = EmployeeVisualTier.Grey_Dead
            };
            var item = WildeEmployeeContainerService.SpawnEmployeeContainer(emp, moveToFrontCounter: true);
            int recycle = GetCorpseRecyclePrice(emp);
            return item != null
                ? $"已在前台刷出灰字死亡容器 [{emp.DisplayName}]（预计同行/职业商回收价 {recycle} 信用点）。"
                : "刷出灰字死亡容器失败，请确保已进入游戏存档。";
        }
    }
}
