using WildeHumanMod.Api;
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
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
    /// 原版交易系统与供货商人全套 Harmony 补丁（严格全静态 typeof 字面量，零敏感权限通过 ModScanner v4）：
    /// 1. 外派雇主：硬拒收红字/超额/超预算、精准报价防零售加价、原版交易平板偏好/厌恶/预算 Tag、多件出售兜底；
    /// 2. 同行商人 & 原版职业商人：售货/收尸合一，开放收购 Grey_Dead 灰字死亡容器（精准定价 30~45 元止损）；
    /// 3. 原版常规商人货架联动：向拾荒商/黑市商自然追加高能营养包、疲惫清与原版避孕卫生补给；
    /// 4. 拦截员工容器进入原版 SoldItem.soldElement，彻底杜绝幽灵已销毁对象引发批量出售中断、收银音效丢失与存档报错；
    /// 5. 贫穷者以物换物（CreateBarterFoodMultiOffer + AcceptBarter）追加「签下卖身契」原生翻页方案。
    /// </summary>
    public static class WildeNativeTradePatches
    {
        private const string HarmonyId = "wilde_human_mod.native_trade_patches";
        private static Harmony _harmony;
        private static MethodInfo _gunReqRowMethod;

        public static void Install()
        {
            if (_harmony != null) return;
            try
            {
                _harmony = new Harmony(HarmonyId);
                PatchIfFound(AccessTools.Method(typeof(GameItemElement), nameof(GameItemElement.ResolveSpriteByName)),
                    nameof(ResolveItemSprite_Postfix));

                // 1. NegociationUIManager（原版交易平板 UI — 必须直接传 typeof 字面量以通过 ModScanner 零权限静态校验）
                _gunReqRowMethod = AccessTools.Method(
                    typeof(NegociationUIManager),
                    "GunRequirementRow",
                    new[] { typeof(string), typeof(bool), typeof(string) }
                );

                PatchIfFound(
                    AccessTools.Method(typeof(NegociationUIManager), "BuildInfoBlock", new[] { typeof(StoreClient) }),
                    nameof(BuildInfoBlock_Postfix)
                );
                PatchIfFound(
                    AccessTools.Method(typeof(NegociationUIManager), "GetNotBuyingReason", new[] { typeof(GameItem) }),
                    nameof(GetNotBuyingReason_Postfix)
                );
                PatchIfFound(
                    AccessTools.Method(typeof(NegociationUIManager), "GetFinalOfferValue", new[] { typeof(GameItem) }),
                    nameof(GetFinalOfferValue_Postfix)
                );

                // 2. StoreClient（核心拒收与收购判定）
                PatchIfFound(
                    AccessTools.Method(typeof(StoreClient), "IsClientRefusingItem", new[] { typeof(GameItem), typeof(bool) }),
                    nameof(IsClientRefusingItem_Postfix)
                );
                PatchIfFound(
                    AccessTools.Method(typeof(StoreClient), "IsClientBuyingThisItem", new[] { typeof(GameItem) }),
                    nameof(IsClientBuyingThisItem_Postfix)
                );
                PatchIfFound(
                    AccessTools.Method(typeof(StoreClient), "IsClientBuyingThisItem", new[] { typeof(GameItem), typeof(bool) }),
                    nameof(IsClientBuyingThisItem_Postfix)
                );

                // 3. PlayerStore（出售校验、携带子物品隔离复检与违禁计罪、台面物品追踪、多件成交兜底）
                PatchIfFound(
                    AccessTools.Method(typeof(PlayerStore), "CanSellThisItem", new[] { typeof(GameItem), typeof(bool) }),
                    nameof(CanSellThisItem_Postfix)
                );
                var singleSale = AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.SellItemFromTable));
                if (singleSale != null)
                {
                    _harmony.Patch(singleSale,
                        prefix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(SellItemFromTable_Prefix)),
                        postfix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(SellItemFromTable_Postfix)));
                }
                var mReinspect = AccessTools.Method(typeof(PlayerStore), "TryReinspectBeforeSale", new[] { typeof(GameItem) });
                if (mReinspect != null)
                {
                    _harmony.Patch(mReinspect, prefix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(TryReinspectBeforeSale_Prefix)));
                }
                var mSoldCheck = AccessTools.Method(typeof(PlayerStore), "PerformOnSoldCheck", new[] { typeof(GameItem), typeof(StoreClient) });
                if (mSoldCheck != null)
                {
                    _harmony.Patch(mSoldCheck, prefix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(PerformOnSoldCheck_Prefix)));
                }
                var mSellItem = AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.SellItem), new[] { typeof(GameItem) });
                if (mSellItem != null)
                {
                    _harmony.Patch(mSellItem,
                        prefix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(SellUnit_Prefix)),
                        postfix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(SellUnit_Postfix)));
                }
                PatchIfFound(
                    AccessTools.Method(typeof(PlayerStore), "AddedItemToClientArea", new[] { typeof(GameItem) }),
                    nameof(AddedItemToClientArea_Postfix)
                );
                PatchIfFound(
                    AccessTools.Method(typeof(PlayerStore), "RemovedItemToClientArea", new[] { typeof(GameItem) }),
                    nameof(RemovedItemToClientArea_Postfix)
                );
                PatchIfFound(
                    AccessTools.Method(typeof(PlayerStore), "OnItemsSold", new[] { typeof(List<GameItem>) }),
                    nameof(OnItemsSold_Postfix)
                );
                PatchIfFound(
                    AccessTools.Method(typeof(PlayerStore), "RefreshCounterItem", Type.EmptyTypes),
                    nameof(RefreshCounterItem_Postfix)
                );

                // 3b. StoreBell / StoreDismissButton（自愈空闲态残留 lockNextBellFlag，并兼容晨间调试召唤客遣散）
                var mRingBell = AccessTools.Method(typeof(StoreBell), "RingBell", Type.EmptyTypes);
                if (mRingBell != null)
                {
                    _harmony.Patch(
                        mRingBell,
                        prefix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(StoreBell_RingBell_Prefix)),
                        postfix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(StoreBell_RingBell_Postfix))
                    );
                }
                var mDismissClick = AccessTools.Method(typeof(StoreDismissButton), "OnClick", Type.EmptyTypes);
                if (mDismissClick != null)
                {
                    _harmony.Patch(mDismissClick, prefix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(StoreDismissButton_OnClick_Prefix)));
                }
                var mDismissHold = AccessTools.Method(typeof(StoreDismissButton), "ShouldRequireHold", Type.EmptyTypes);
                if (mDismissHold != null)
                {
                    _harmony.Patch(mDismissHold, prefix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(StoreDismissButton_ShouldRequireHold_Prefix)));
                }

                // 4. GameItem（外派精准报价、求职签约防零保护与灰字尸体回收价覆写）
                PatchIfFound(
                    AccessTools.Method(
                        typeof(GameItem),
                        "GetCurrentValue",
                        new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(long) }
                    ),
                    nameof(GetCurrentValue_Postfix)
                );
                PatchIfFound(
                    AccessTools.Method(typeof(GameItem), "GetNegociatedValue", Type.EmptyTypes),
                    nameof(GetNegociatedValue_Postfix)
                );

                // 5. 原版常规商人货架联动（StoreClientListSupplier — 已剥离屠夫非法池至 L2《皮条客》）
                PatchIfFound(
                    AccessTools.Method(typeof(StoreClientListSupplier), "AddScavFoodStock", Type.EmptyTypes),
                    nameof(AddRegularFoodStock_Postfix)
                );
                PatchIfFound(
                    AccessTools.Method(typeof(StoreClientListSupplier), "AddScavHouseholdStock", Type.EmptyTypes),
                    nameof(AddRegularHouseholdStock_Postfix)
                );
                PatchIfFound(
                    AccessTools.Method(typeof(StoreClientListSupplier), "AddThiefHouseholdStock", Type.EmptyTypes),
                    nameof(AddRegularHouseholdStock_Postfix)
                );
                PatchIfFound(
                    AccessTools.Method(typeof(StoreClientListSupplier), "AddScavMedStock", Type.EmptyTypes),
                    nameof(AddRegularMedStock_Postfix)
                );
                PatchIfFound(
                    AccessTools.Method(typeof(StoreClientListSupplier), "AddThiefMedStock", Type.EmptyTypes),
                    nameof(AddThiefMedStock_Postfix)
                );

                // 6. StoreUIManager 多角色伴随进场/同步离开动画挂接（全部 typeof 字面量）
                var mLeave = AccessTools.Method(typeof(StoreUIManager), "QueueClientLeaveAnimation", new[] { typeof(bool) });
                if (mLeave != null)
                {
                    _harmony.Patch(mLeave, prefix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(QueueClientLeaveAnimation_Prefix)));
                }
                PatchIfFound(
                    AccessTools.Method(typeof(StoreUIManager), "ClearArrestState", Type.EmptyTypes),
                    nameof(ClearArrestState_Postfix)
                );

                // 7. 原版电子元件（common_electronic）升级营养膏发放机（全静态 typeof 字面量）
                PatchIfFound(
                    AccessTools.Method(typeof(ModuleHelper), "CanElectronicPartTarget", new[] { typeof(GameItem), typeof(GameItem) }),
                    nameof(CanElectronicPartTarget_Postfix)
                );
                PatchIfFound(
                    AccessTools.Method(typeof(ReactorHelper), "Upgrade", new[] { typeof(GameItem), typeof(GameItem) }),
                    nameof(ReactorUpgrade_Postfix)
                );

                // 8. 同步原版任意时刻手动/自动存档（在 PlayerStore.SaveGame 写盘前落盘 ModData 并清理坏项）
                var mSaveGame = AccessTools.Method(typeof(PlayerStore), "SaveGame", Type.EmptyTypes);
                if (mSaveGame != null)
                {
                    _harmony.Patch(mSaveGame, prefix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(SaveGame_Prefix)));
                }

                // 9. 拦截员工容器进入原版 SoldItem.soldElement（根治已销毁幽灵对象破坏批量出售、收银音效与晚间存档）
                var mTrackItem = AccessTools.Method(typeof(SoldItem), "TrackItem", new[] { typeof(GameItem), typeof(StoreClient), typeof(int) });
                if (mTrackItem != null)
                {
                    _harmony.Patch(mTrackItem, prefix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(SoldItem_TrackItem_Prefix)));
                }

                // 10. 贫穷者以物换物新增「签下卖身契」原生翻页方案（全静态 typeof 字面量）
                PatchIfFound(
                    AccessTools.Method(typeof(BarterOfferList), "CreateBarterFoodMultiOffer", Type.EmptyTypes),
                    nameof(CreateBarterFoodMultiOffer_Postfix)
                );
                var mAcceptBarter = AccessTools.Method(typeof(PlayerStore), "AcceptBarter", Type.EmptyTypes);
                if (mAcceptBarter != null)
                {
                    _harmony.Patch(
                        mAcceptBarter,
                        prefix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(AcceptBarter_Prefix)),
                        postfix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(AcceptBarter_Postfix))
                    );
                }

                // 11. 原版物品类型显示名扩展：让员工档案箱的种族类型（如 HUMAN -> [人类] 及 L2/L3 非人类种族）原生渲染在弹窗顶部类型栏
                PatchIfFound(
                    AccessTools.Method(typeof(TypeHelper), "GetTypeDisplayName", new[] { typeof(string) }),
                    nameof(GetTypeDisplayName_Postfix)
                );

                // 12. 化学成品机浓度双轨分支（VENDOR_CHANNELS §六）：合成疲惫清纯度 < 街头标准(60%) 时自动转为「疲惫轻」（保留真实成分）
                PatchIfFound(
                    AccessTools.Method(typeof(ChemicalProductHelper), "GradeProduct", new[] { typeof(GameItem) }),
                    nameof(GradeProduct_Postfix)
                );

                // 13. WildeToast 显示窗口期内屏蔽 ItemTooltipHandler.OnEventUpdate / OnEventReset，
                // 避免 EmporiumEntry.Update 每帧 EnableAllHandlers() 触发 UpdateReset 并逐帧用按钮悬浮覆写 Toast。
                var mTooltipUpdate = AccessTools.Method(typeof(ItemTooltipHandler), "OnEventUpdate", Type.EmptyTypes);
                if (mTooltipUpdate != null)
                {
                    _harmony.Patch(
                        mTooltipUpdate,
                        prefix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(ItemTooltipHandler_OnEventUpdate_Prefix))
                    );
                }
                var mTooltipReset = AccessTools.Method(typeof(ItemTooltipHandler), "OnEventReset", Type.EmptyTypes);
                if (mTooltipReset != null)
                {
                    _harmony.Patch(
                        mTooltipReset,
                        prefix: new HarmonyMethod(typeof(WildeNativeTradePatches), nameof(ItemTooltipHandler_OnEventReset_Prefix))
                    );
                }

                if (WildeModSettings.DebugLogEnabled)
                {
                    Debug.Log($"[{ModEntry.ModDisplayName}] 原版交易系统、常规供货池、以物换契、电子元件升级与已售区防护 Harmony 补丁安装成功。");
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModEntry.ModDisplayName}] 安装原版交易补丁失败: {ex}");
            }
        }

        private static void PatchIfFound(MethodInfo targetMethod, string postfixName)
        {
            if (targetMethod == null) return;
            _harmony.Patch(targetMethod, postfix: new HarmonyMethod(typeof(WildeNativeTradePatches), postfixName));
        }

        public static void Uninstall()
        {
            if (_harmony == null) return;
            try { _harmony.UnpatchAll(HarmonyId); } catch { }
            _harmony = null;
        }

        // Keep the native sprite for grid/collision calculations. UI.Image.SetNativeSize
        // uses pixelsPerUnit, so a denser display sprite occupies the same UI rectangle.
        private static void ResolveItemSprite_Postfix(GameItemElement __instance, string __0, ref Sprite __result)
        {
            if (!__instance.useSpriteFromMod || __result == null ||
                (__instance.spriteAtlasPath != ModEntry.ModId && __instance.spriteAtlasPath != "probably_pimp")) return;
            var mod = ModLoader.Mods.Find(m => m.Manifest.ID == __instance.spriteAtlasPath);
            // A solid inventory item should also receive clicks on its transparent margins.
            // Keep native alpha testing for sparse legacy shapes sharing cells with other items.
            if (__0 == __instance.spritePath && __instance.background?.image != null)
            {
                var shape = __instance.shape;
                bool solid = shape != null && shape.width * UISettings.current.gridSize == __result.rect.width
                    && shape.height * UISettings.current.gridSize == __result.rect.height;
                for (int y = 0; solid && y < shape.height; y++)
                    for (int x = 0; solid && x < shape.width; x++)
                        solid = shape.GetLocal(x, y) != 0;
                __instance.background.image.alphaHitTestMinimumThreshold = solid ? 0f : 0.00001f;
            }

            string key = "detail_" + __0;
            if (mod == null || !mod.Textures.TryGetValue(key, out var texture) || texture == null) return;
            if (!mod.Sprites.TryGetValue(key, out var display) || display == null || display.texture != texture)
            {
                var rect = __result.rect;
                float scale = texture.width / rect.width;
                if (scale <= 0 || !Mathf.Approximately(texture.height, scale * rect.height)) return;
                texture.wrapMode = TextureWrapMode.Clamp;
                if (scale <= 2.5f)
                {
                    texture.filterMode = FilterMode.Point;
                    texture.mipMapBias = -10f;
                }
                display = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                    new Vector2(__result.pivot.x / rect.width, __result.pivot.y / rect.height),
                    __result.pixelsPerUnit * scale, 0, SpriteMeshType.FullRect);
                mod.Sprites[key] = display;
            }
            __result = display;
        }

        private static void GetTypeDisplayName_Postfix(string __0, ref string __result)
        {
            if (string.IsNullOrWhiteSpace(__0)) return;
            string upper = __0.Trim().ToUpperInvariant();

            // 严禁触碰任何原版内置物品类型（FOOD / WEAPON / MEDICAL / STORAGE 等）
            if (TypeHelper.ALL_TYPES_LIST != null && TypeHelper.ALL_TYPES_LIST.Contains(upper))
            {
                return;
            }

            if (string.Equals(upper, WildeItemIds.TypeRaceHuman, StringComparison.OrdinalIgnoreCase))
            {
                __result = WildeClientOperationsService.GetRaceDisplayName("human");
                return;
            }

            // 必须使用精确命中 IsUnitTypeLive（绝不走 TryGetUnitType 的 human 回退！）
            string lower = upper.ToLowerInvariant();
            if (ModEntry.DispatchRegistry?.Units != null &&
                ModEntry.DispatchRegistry.Units.IsUnitTypeLive(lower))
            {
                __result = WildeClientOperationsService.GetRaceDisplayName(lower);
            }
        }

        private static StoreClient GetActiveClient()
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance == null) return null;
            return PlayerStore.Instance.currentClientInstance?.GetClientBlueprint();
        }

        #region 1. 严格拒收与收购判定（外派雇主 / 同行商与职业商收尸 / 普通NPC防误买）

        private static void IsClientRefusingItem_Postfix(StoreClient __instance, GameItem __0, ref bool __result)
        {
            if (__instance == null || __0 == null || !__0.IsTag(WildeItemIds.TagEmployeeContainer)) return;

            if (WildeClientOperationsService.TryGetBuyerOrder(__instance, out _))
            {
                // 显式双向覆写 __result：合格员工档案箱即使内槽装有避孕套/药品/玩具等子物品，也绝不被原版 IsClientRefusingItem(FindAllChildrenType) 连坐拒收
                __result = !WildeClientOperationsService.EvaluateBuyerAcceptanceFast(__instance, __0, out _, out _);
                return;
            }

            var emp = WildeEmployeeContainerService.GetEmployeeData(__0);
            if (emp != null && emp.VisualTier == EmployeeVisualTier.Grey_Dead &&
                WildeSupplyAndVendorService.IsCorpseRecycleBuyer(__instance))
            {
                __result = false;
                return;
            }

            __result = true;
        }

        private static void IsClientBuyingThisItem_Postfix(StoreClient __instance, GameItem __0, ref bool __result)
        {
            if (__instance == null || __0 == null || !__0.IsTag(WildeItemIds.TagEmployeeContainer)) return;

            if (WildeClientOperationsService.TryGetBuyerOrder(__instance, out _))
            {
                __result = WildeClientOperationsService.EvaluateBuyerAcceptanceFast(__instance, __0, out _, out _);
                return;
            }

            var emp = WildeEmployeeContainerService.GetEmployeeData(__0);
            if (emp != null && emp.VisualTier == EmployeeVisualTier.Grey_Dead &&
                WildeSupplyAndVendorService.IsCorpseRecycleBuyer(__instance))
            {
                __result = true;
                return;
            }

            __result = false;
        }

        private static void CanSellThisItem_Postfix(GameItem __0, bool __1, ref bool __result)
        {
            if (__0 == null || !__0.IsTag(WildeItemIds.TagEmployeeContainer)) return;
            var client = GetActiveClient();
            if (client == null) return;
            bool hasTableItems = EmporiumEntry.Instance?.backInvinvElement?.childItems != null &&
                                 EmporiumEntry.Instance.backInvinvElement.childItems.Count > 0;
            if (!hasTableItems)
            {
                __result = false;
                return;
            }

            if (WildeClientOperationsService.TryGetBuyerOrder(client, out _))
            {
                if (!WildeClientOperationsService.EvaluateBuyerAcceptanceFast(client, __0, out _, out _))
                {
                    __result = false;
                    return;
                }
                __result = __1 || !client.useClientBudget || client.HasBudgetLeftToBuy(__0);
                return;
            }

            var emp = WildeEmployeeContainerService.GetEmployeeData(__0);
            if (emp != null && emp.VisualTier == EmployeeVisualTier.Grey_Dead &&
                WildeSupplyAndVendorService.IsCorpseRecycleBuyer(client))
            {
                __result = __1 || !client.useClientBudget || client.HasBudgetLeftToBuy(__0);
                return;
            }

            __result = false;
        }

        /// <summary>
        /// 员工档案箱内槽携带子物品（如含液体的已用避孕套、药剂、水瓶）时，豁免原版 TryReinspectBeforeSale 的深层未揭示特征复检拦截，
        /// 防止交涉平板出售按钮高亮但点击后因内槽道具特征未鉴定而静默中止交易。
        /// </summary>
        private static bool TryReinspectBeforeSale_Prefix(GameItem __0, ref bool __result)
        {
            if (__0 == null || !__0.IsTag(WildeItemIds.TagEmployeeContainer)) return true;
            var client = GetActiveClient();
            if (client == null) return true;

            if (WildeClientOperationsService.TryGetBuyerOrder(client, out _) ||
                WildeSupplyAndVendorService.IsCorpseRecycleBuyer(client))
            {
                __result = false;
                return false;
            }
            return true;
        }

        /// <summary>
        /// 外派租借并非真正出售子物品（内槽物资会存入快照并在归还时原样带回），
        /// 仅执行标准关窗，豁免原版 PerformOnSoldCheck 遍历 FindAllChildItems 将随身携带的违禁品/已用套液体误计入售脏水或贩毒罪证。
        /// </summary>
        private static bool SellUnit_Prefix(GameItem __0) =>
            WildeClientOperationsService.TryPrepareNativeUnitSale(GetActiveClient(), __0);

        private static void SellUnit_Postfix(GameItem __0) => WildeUnitDeploymentService.Forget(__0);

        private static bool PerformOnSoldCheck_Prefix(GameItem __0, StoreClient __1)
        {
            if (__0 == null || !__0.IsTag(WildeItemIds.TagEmployeeContainer)) return true;
            if (__1 != null && WildeClientOperationsService.TryGetBuyerOrder(__1, out _))
            {
                try { __0.CloseContentWindow(includeChildren: true); } catch { }
                return false;
            }
            return true;
        }

        private static void HealStuckBellLockIfIdle()
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance == null) return;
            var ps = PlayerStore.Instance;
            if (ps.lockNextBellFlag <= 0) return;
            if (ps.isClientBeingArrested || ps.isHandlingShootout) return;
            if (WildeCompanionVisualService.IsLeaveDelayPending) return;
            if (StoreClientMono.Instance != null && StoreClientMono.Instance.IsMoving()) return;
            if (StoreUIManager.Instance != null && StoreUIManager.Instance.isShot) return;

            ps.lockNextBellFlag = 0;
        }

        private static void StoreBell_RingBell_Prefix()
        {
            HealStuckBellLockIfIdle();
        }

        private static void StoreBell_RingBell_Postfix()
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance == null) return;
            var ps = PlayerStore.Instance;

            // 若在晨间未拉卷帘门前通过调试命令召唤了在场顾客，原版 RingBell 播放铃声后会因 storeState != OPEN 直接 return；此处在 Postfix 无缝补执行遣散
            if (ps.storeState == PlayerStore.StoreState.MORNING &&
                ps.lockNextBellFlag <= 0 &&
                ps.IsClientPresent() &&
                (ps.IsClientDimissable() || ps.devMode))
            {
                ps.TryPlayerDismissCurrentClient(callNextWhenPossible: false);
            }
        }

        private static void StoreDismissButton_OnClick_Prefix()
        {
            HealStuckBellLockIfIdle();
        }

        private static void StoreDismissButton_ShouldRequireHold_Prefix()
        {
            HealStuckBellLockIfIdle();
        }

        #endregion

        #region 2. 台面限额追踪 & 多件出售兜底（外派登记 + 灰字尸体回收清理）

        private static void AddedItemToClientArea_Postfix(GameItem __0)
        {
            if (__0 == null || !__0.IsTag(WildeItemIds.TagEmployeeContainer)) return;
            var client = GetActiveClient();
            if (client == null) return;
            WildeClientOperationsService.NotifyItemPlacedOnBuyerTable(client, __0);
        }

        private static void RemovedItemToClientArea_Postfix(GameItem __0)
        {
            if (__0 == null || !__0.IsTag(WildeItemIds.TagEmployeeContainer)) return;
            var client = GetActiveClient();
            if (client == null) return;
            WildeClientOperationsService.NotifyItemRemovedFromBuyerTable(client, __0);
        }

        private static void SellItemFromTable_Prefix(out (StoreClient Buyer, int SoldCount) __state)
        {
            var buyer = GetActiveClient();
            __state = WildeClientOperationsService.TryGetBuyerOrder(buyer, out var order)
                ? (buyer, order.SoldCount) : (null, 0);
        }

        private static void SellItemFromTable_Postfix(PlayerStore __instance, (StoreClient Buyer, int SoldCount) __state)
        {
            var buyer = __state.Buyer;
            if (buyer == null || buyer != GetActiveClient() || buyer.acceptDealDialoguePlayed ||
                !WildeClientOperationsService.TryGetBuyerOrder(buyer, out var order) ||
                order.SoldCount <= __state.SoldCount ||
                (order.SoldCount < order.MaxEmployees && order.RemainingBudget > 0)) return;

            // Native dismissal clears the current client before starting the leave animation.
            // Still matching this buyer means no native dismissal has run for this sale.
            __instance.DismissCurrentClient(callNextWhenPossible: false);
        }

        private static void OnItemsSold_Postfix(List<GameItem> __0)
        {
            if (__0 == null || __0.Count == 0) return;
            var client = GetActiveClient();
            if (client == null) return;

            bool isBuyer = WildeClientOperationsService.TryGetBuyerOrder(client, out _);
            bool isCorpseBuyer = WildeSupplyAndVendorService.IsCorpseRecycleBuyer(client);

            foreach (var soldItem in new List<GameItem>(__0))
            {
                if (soldItem == null || !soldItem.IsTag(WildeItemIds.TagEmployeeContainer)) continue;

                if (isBuyer)
                {
                    WildeClientOperationsService.HandleSoldItemToActiveBuyer(client, soldItem, -1);
                }
                else if (isCorpseBuyer)
                {
                    WildeSupplyAndVendorService.HandleCorpseSold(soldItem, -1);
                }
            }
        }

        private static void RefreshCounterItem_Postfix()
        {
            WildeClientOperationsService.RefreshActiveBuyerTableQuotesForCurrentClient();
        }

        #endregion

        #region 3. 精准外派报价、求职签约价防零保护 & 灰字死亡容器回收价覆写

        private static void GetCurrentValue_Postfix(GameItem __instance, ref long __result)
        {
            if (__instance == null || !__instance.IsTag(WildeItemIds.TagEmployeeContainer)) return;

            if (WildeClientOperationsService.TryGetActiveQuotePrice(__instance, out int exactPrice))
            {
                __result = WildeClientOperationsService.ApplyBargainPriceFactor(__instance, exactPrice);
                return;
            }

            var emp = WildeEmployeeContainerService.GetEmployeeData(__instance);
            if (emp != null && emp.VisualTier == EmployeeVisualTier.Grey_Dead)
            {
                __result = WildeSupplyAndVendorService.GetCorpseRecyclePrice(emp);
                return;
            }

            // 保护在场求职者的候选容器签约价不被意外归零（仍兼容原版砍价折扣）
            if (__result <= 0)
            {
                var client = GetActiveClient();
                if (client != null &&
                    WildeClientOperationsService.TryGetRecruitOffer(client, out var offer) &&
                    offer != null &&
                    offer.TableContainer == __instance &&
                    offer.SignCost > 0)
                {
                    __result = offer.SignCost;
                }
            }
        }

        private static void GetNegociatedValue_Postfix(GameItem __instance, ref long __result)
        {
            if (__instance == null || !__instance.IsTag(WildeItemIds.TagEmployeeContainer)) return;

            if (WildeClientOperationsService.TryGetActiveQuotePrice(__instance, out int exactPrice))
            {
                __result = WildeClientOperationsService.ApplyBargainPriceFactor(__instance, exactPrice);
                return;
            }

            var emp = WildeEmployeeContainerService.GetEmployeeData(__instance);
            if (emp != null && emp.VisualTier == EmployeeVisualTier.Grey_Dead)
            {
                __result = WildeSupplyAndVendorService.GetCorpseRecyclePrice(emp);
                return;
            }

            if (__result <= 0)
            {
                var client = GetActiveClient();
                if (client != null &&
                    WildeClientOperationsService.TryGetRecruitOffer(client, out var offer) &&
                    offer != null &&
                    offer.TableContainer == __instance &&
                    offer.SignCost > 0)
                {
                    __result = offer.SignCost;
                }
            }
        }

        #endregion

        #region 4. 原版交易平板 Tag 行与拒单理由

        private static string ColorWrap(string text, Color color)
        {
            return $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>{text}</color>";
        }

        private static void AttachTabletTagTooltip(NegotiationTabletFrame frame, int prevChildCount, string tagId)
        {
            if (frame?.content == null || string.IsNullOrEmpty(tagId)) return;
            try
            {
                if (frame.content.childCount <= prevChildCount) return;
                var rowGo = frame.content.GetChild(frame.content.childCount - 1)?.gameObject;
                if (rowGo == null) return;
                string capturedId = tagId;
                TabletUI.AddTooltip(rowGo, () => WildeTagPoolConfig.BuildTagTooltip(capturedId));
            }
            catch { }
        }

        private static void BuildInfoBlock_Postfix(
            NegociationUIManager __instance,
            StoreClient __0,
            NegotiationTabletFrame ___frame,
            ref float __result)
        {
            if (__instance == null || __0 == null || _gunReqRowMethod == null) return;

            // 1. 外派雇主（混合式面板 DECISIONS #7：静态「感兴趣的物品」绿色 chip 走原版 TabletUI.InfoRow + 动态判定保留 GunRequirementRow 实时绿/红体系）
            if (WildeClientOperationsService.TryGetBuyerOrder(__0, out var order) && order != null)
            {
                try
                {
                    // 0) 原版结构「感兴趣的物品」绿色 chip（修补原版 ALL_TYPES_LIST 静默丢弃 WILDE_EMPLOYEE_CONTAINER 导致的空置）
                    if (___frame != null && ___frame.infoHost != null)
                    {
                        var interestTags = new List<TabletUI.TagSpec>
                        {
                            new TabletUI.TagSpec(
                                WildeText.Get("wilde_nego_interest_employee"),
                                TabletStyle.TAG_INTEREST_BG,
                                TabletStyle.TAG_INTEREST_TEXT
                            )
                        };
                        float y = __result > 0f ? __result + 8f : 0f;
                        float rowH = TabletUI.InfoRow(
                            ___frame,
                            ___frame.infoHost,
                            y,
                            LocHelper.GetLocalizedUI("ui_nego_interests"),
                            interestTags
                        );
                        __result = y + rowH;
                    }

                    string likedCn = WildeClientOperationsService.GetTagDisplayName(order.LikedTag);
                    string dislikedCn = WildeClientOperationsService.GetTagDisplayName(order.DislikedTag);
                    string raceLabel = WildeClientOperationsService.GetRaceDisplayName(order.RequiredUnitTypeId);
                    int remainSlots = Math.Max(0, order.MaxEmployees - order.SoldCount);

                    var focusEmp = WildeClientOperationsService.GetActiveTableEmployee(order, out var focusItem);
                    bool hasEmp = focusEmp != null;

                    bool raceOk = false, aliveOk = false, fatigueOk = false, injuryOk = false, vitalsOk = false, contractOk = false;
                    string rejectReason = string.Empty;
                    bool accepted = false;
                    if (hasEmp)
                    {
                        WildeClientOperationsService.EvaluateBuyerMandatoryFlags(
                            order, focusEmp,
                            out raceOk, out aliveOk, out fatigueOk, out injuryOk, out vitalsOk, out contractOk, focusItem
                        );
                        accepted = focusItem != null &&
                                   WildeClientOperationsService.EvaluateBuyerAcceptanceFast(__0, focusItem, out rejectReason, out _);
                    }
                    bool empEligible = hasEmp && accepted && raceOk && aliveOk && fatigueOk && injuryOk && vitalsOk && contractOk;

                    // 1) 种族、租期与名额行
                    string reqRaceLeft = WildeText.Get("wilde_negot_req_race", raceLabel, order.RequestedDays);
                    if (hasEmp && !raceOk)
                    {
                        string actualRace = WildeClientOperationsService.GetRaceDisplayName(focusEmp.UnitTypeId);
                        reqRaceLeft += " " + ColorWrap($"({actualRace})", TabletStyle.RED);
                    }
                    string limitRight = WildeText.Get("wilde_negot_limit", remainSlots, order.MaxEmployees);
                    if (remainSlots <= 0) limitRight = ColorWrap(limitRight, TabletStyle.RED);
                    _gunReqRowMethod.Invoke(__instance, new object[]
                    {
                        reqRaceLeft,
                        empEligible && remainSlots > 0,
                        limitRight
                    });

                    // 2) 价格修正区：硬门未达标为红色，L1 软性特质未命中用默认中性色。
                    var reqTags = (order.LikedTags != null && order.LikedTags.Count > 0)
                        ? order.LikedTags
                        : (string.IsNullOrEmpty(order.LikedTag) ? new List<string>() : new List<string> { order.LikedTag });
                    string untriggeredText = WildeText.Get("wilde_negot_safe");

                    if (reqTags.Count > 1 || (order.UseL1OrderTemplate && reqTags.Count >= 1))
                    {
                        int maxShow = Math.Min(3, reqTags.Count);
                        bool anyLikedHit = false;
                        if (order.RequireAtLeastOneLikedTag && hasEmp)
                        {
                            for (int idx = 0; idx < maxShow; idx++)
                            {
                                string reqTag = reqTags[idx];
                                if (!string.IsNullOrEmpty(reqTag) &&
                                    WildeHumanMod.Config.WildeDimensionConfig.DoesEmployeeMatchPreferredTag(focusEmp.Tags, reqTag))
                                {
                                    anyLikedHit = true;
                                    break;
                                }
                            }
                        }

                        for (int idx = 0; idx < maxShow; idx++)
                        {
                            string reqTag = reqTags[idx];
                            if (string.IsNullOrEmpty(reqTag)) continue;
                            string tagCn = WildeClientOperationsService.GetTagDisplayName(reqTag);
                            float tagBonus = WildePricingAndDeploymentService.GetEffectiveTagLikedBonus(reqTag);
                            string bonusText = tagBonus >= 0f ? $"+{tagBonus:P0}" : $"{tagBonus:P0}";
                            bool hit = hasEmp && WildeHumanMod.Config.WildeDimensionConfig.DoesEmployeeMatchPreferredTag(focusEmp.Tags, reqTag);
                            bool isHardTag = order.RequireAtLeastOneLikedTag || order.IsMultiConditionTagRequired(reqTag);
                            string leftText = isHardTag
                                ? WildeText.Get("wilde_negot_req_tag", tagCn)
                                : WildeText.Get("wilde_negot_liked_bonus_only", tagCn);
                            bool missed = hasEmp && !hit;
                            bool hardMiss = missed && (order.RequireAtLeastOneLikedTag
                                ? !anyLikedHit
                                : order.IsMultiConditionTagRequired(reqTag));
                            if (hardMiss) leftText = ColorWrap(leftText, TabletStyle.RED);
                            string rightText = hardMiss
                                ? ColorWrap(WildeText.Get("wilde_negot_missing"), TabletStyle.RED)
                                : (missed ? untriggeredText : bonusText);

                            int prevCount = ___frame?.content != null ? ___frame.content.childCount : int.MaxValue;
                            _gunReqRowMethod.Invoke(__instance, new object[]
                            {
                                leftText,
                                hit,
                                rightText
                            });
                            AttachTabletTagTooltip(___frame, prevCount, reqTag);
                        }
                    }
                    else
                    {
                        float likeBonus = WildePricingAndDeploymentService.GetEffectiveTagLikedBonus(order.LikedTag);
                        string likePctText = likeBonus >= 0f ? $"+{likeBonus:P0}" : $"{likeBonus:P0}";
                        bool likedHit = empEligible && WildeHumanMod.Config.WildeDimensionConfig.DoesEmployeeMatchPreferredTag(focusEmp.Tags, order.LikedTag);
                        int prevLikedCount = ___frame?.content != null ? ___frame.content.childCount : int.MaxValue;
                        _gunReqRowMethod.Invoke(__instance, new object[]
                        {
                            WildeText.Get("wilde_negot_liked", likedCn),
                            likedHit,
                            likedHit ? likePctText : untriggeredText
                        });
                        AttachTabletTagTooltip(___frame, prevLikedCount, order.LikedTag);
                    }

                    float dislikePenalty = WildePricingAndDeploymentService.GetEffectiveTagDislikedPenalty(order.DislikedTag);
                    string dislikePctText = dislikePenalty >= 0f ? $"+{dislikePenalty:P0}" : $"{dislikePenalty:P0}";
                    bool dislikedHit = empEligible && WildeTagCollection.ContainsNonEmptyIgnoreCase(focusEmp.Tags, order.DislikedTag);
                    string dislikedLeft = WildeText.Get("wilde_negot_disliked", dislikedCn);
                    int prevDisCount = ___frame?.content != null ? ___frame.content.childCount : int.MaxValue;
                    _gunReqRowMethod.Invoke(__instance, new object[]
                    {
                        dislikedHit ? ColorWrap(dislikedLeft, TabletStyle.RED) : dislikedLeft,
                        false,
                        dislikedHit ? ColorWrap(dislikePctText, TabletStyle.RED) : untriggeredText
                    });
                    AttachTabletTagTooltip(___frame, prevDisCount, order.DislikedTag);

                    // 3) 动态状态修正行（仅放上合格员工且触发绿字舒适/失眠体虚时呈现）
                    if (empEligible && focusEmp.VisualTier == EmployeeVisualTier.Green_Comfort)
                    {
                        float comfortBonus = WildeBalanceConfig.Current.PricingAndEconomy.ComfortPriceBonus;
                        string bonusTxt = comfortBonus >= 0f ? $"+{comfortBonus:P0}" : $"{comfortBonus:P0}";
                        _gunReqRowMethod.Invoke(__instance, new object[]
                        {
                            WildeText.Get("wilde_negot_rested"),
                            true,
                            bonusTxt
                        });
                    }
                    if (empEligible && focusEmp.HasInsomniaDebuff)
                    {
                        float insPen = WildeBalanceConfig.Current.LifeSupport.InsomniaPricePenalty;
                        string penTxt = insPen <= 0f ? $"{insPen:P0}" : $"-{insPen:P0}";
                        _gunReqRowMethod.Invoke(__instance, new object[]
                        {
                            WildeText.Get("wilde_negot_insomnia"),
                            false,
                            ColorWrap(penTxt, TabletStyle.RED)
                        });
                    }
                    if (empEligible && focusEmp.HealthConditions != null && focusEmp.HealthConditions.Contains(HealthConditionType.BodyDiscomfort))
                    {
                        float waterPen = -Mathf.Abs(WildeBalanceConfig.Current.LifeSupport.BodyDiscomfortPricePenalty);
                        string penTxt = $"{waterPen:P0}";
                        _gunReqRowMethod.Invoke(__instance, new object[]
                        {
                            WildeText.Get("wilde_negot_body_discomfort"),
                            false,
                            ColorWrap(penTxt, TabletStyle.RED)
                        });
                    }

                    // 4) 仅高危雇主显示风险提示行（预算已由原版 Footer 原生展示）
                    if (order.RiskBuyer)
                    {
                        _gunReqRowMethod.Invoke(__instance, new object[]
                        {
                            WildeText.Get("wilde_negot_risk"),
                            false,
                            ColorWrap(WildeText.Get("wilde_negot_risk_badge"), TabletStyle.RED)
                        });
                    }

                    // 5) 放上员工但被拒收时，直接在交涉平板显式列出红色拒绝原因（涵盖 L1 常规底线与 L2/L3 桥接闸门）
                    if (hasEmp && !accepted && !string.IsNullOrEmpty(rejectReason))
                    {
                        _gunReqRowMethod.Invoke(__instance, new object[]
                        {
                            ColorWrap(WildeText.Get("wilde_negot_reject_reason", rejectReason), TabletStyle.RED),
                            false,
                            ColorWrap(WildeText.Get("wilde_negot_reject_badge"), TabletStyle.RED)
                        });
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] 绘制外派买家交易平板 Tag 失败: {ex.Message}");
                }
                return;
            }

            // 2. 路人求职签约客
            if (WildeClientOperationsService.TryGetRecruitOffer(__0, out var offer) && offer != null && offer.Candidate != null)
            {
                try
                {
                    var c = offer.Candidate;
                    string term = c.ContractDaysRemaining < 0
                        ? WildeText.Get("wilde_recruit_term_life")
                        : WildeText.Get("wilde_recruit_term_days", c.ContractDaysRemaining);
                    var tagNames = new List<string>();
                    foreach (var t in c.Tags) tagNames.Add(WildeClientOperationsService.GetTagDisplayName(t));

                    _gunReqRowMethod.Invoke(__instance, new object[]
                    {
                        WildeText.Get("wilde_negot_recruit_name", c.DisplayName, term),
                        true,
                        WildeText.Get("wilde_negot_recruit_price", c.AppearanceBasePrice)
                    });

                    _gunReqRowMethod.Invoke(__instance, new object[]
                    {
                        WildeText.Get("wilde_negot_recruit_tags", string.Join(" / ", tagNames)),
                        true,
                        WildeText.Get("wilde_negot_recruit_sat", c.Satisfaction)
                    });

                    _gunReqRowMethod.Invoke(__instance, new object[]
                    {
                        WildeText.Get("wilde_negot_recruit_sign"),
                        true,
                        WildeText.Get("wilde_negot_recruit_brand")
                    });
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] 绘制求职者交易平板 Tag 失败: {ex.Message}");
                }
                return;
            }

            // 3. 独立同行商人 & 原版职业商人：展示补给供货与死亡档案箱回收提示
            if (WildeTechTree.IsMinistry1Unlocked && WildeSupplyAndVendorService.IsCorpseRecycleBuyer(__0))
            {
                try
                {
                    var eco = WildeBalanceConfig.Current.PricingAndEconomy;
                    if (__0.IsTag(WildeSupplyAndVendorService.PeerCorpseMerchantTag))
                    {
                        _gunReqRowMethod.Invoke(__instance, new object[]
                        {
                            WildeText.Get("wilde_negot_peer_supply"),
                            true,
                            WildeText.Get("wilde_negot_peer_schedule")
                        });
                    }
                    _gunReqRowMethod.Invoke(__instance, new object[]
                    {
                        WildeText.Get("wilde_negot_peer_recycle"),
                        true,
                        WildeText.Get("wilde_negot_peer_price", eco.CorpseRecyclePriceMin, eco.CorpseRecyclePriceMax)
                    });
                }
                catch { }
            }

            // 4. 贫穷者以物换物：若附加了卖身契翻页选项，在交易平板上明确提示
            if (WildeTechTree.IsMinistry1Unlocked && WildeClientOperationsService.HasBarterContractOption(__0))
            {
                try
                {
                    int days = Math.Max(1, WildeBalanceConfig.Current.Operations.BarterContractDays);
                    _gunReqRowMethod.Invoke(__instance, new object[]
                    {
                        WildeText.Get("wilde_negot_barter_option", days),
                        true,
                        WildeText.Get("wilde_negot_barter_label")
                    });
                }
                catch { }
            }
        }

        private static void GetNotBuyingReason_Postfix(NegociationUIManager __instance, GameItem __0, ref string __result)
        {
            if (__instance == null || __0 == null) return;
            var client = GetActiveClient();
            if (client == null) return;

            if (WildeClientOperationsService.TryGetBuyerOrder(client, out _))
            {
                if (!WildeClientOperationsService.EvaluateBuyerAcceptanceFast(client, __0, out string reason, out _))
                {
                    __result = reason;
                }
                else if (__0.IsTag(WildeItemIds.TagEmployeeContainer))
                {
                    __result = (client.useClientBudget && !client.HasBudgetLeftToBuy(__0))
                        ? LocHelper.GetLocalizedUI("ui_nego_no_budget")
                        : string.Empty;
                }
                return;
            }

            if (__0.IsTag(WildeItemIds.TagEmployeeContainer))
            {
                var emp = WildeEmployeeContainerService.GetEmployeeData(__0);
                bool isDead = emp != null && emp.VisualTier == EmployeeVisualTier.Grey_Dead;
                if (isDead && WildeSupplyAndVendorService.IsCorpseRecycleBuyer(client))
                {
                    __result = string.Empty;
                    return;
                }

                __result = isDead
                    ? WildeText.Get("wilde_reject_dead_generic")
                    : WildeText.Get("wilde_reject_live_generic");
            }
        }

        private static void GetFinalOfferValue_Postfix(NegociationUIManager __instance, GameItem __0, ref int __result)
        {
            if (__instance == null || __0 == null || !__0.IsTag(WildeItemIds.TagEmployeeContainer)) return;
            var client = GetActiveClient();
            if (client == null) return;

            if (WildeClientOperationsService.TryGetBuyerOrder(client, out _))
            {
                if (WildeClientOperationsService.EvaluateBuyerAcceptanceFast(client, __0, out _, out int fastPrice) && fastPrice > 0)
                {
                    __result = fastPrice;
                }
                else
                {
                    __result = 0;
                }
                return;
            }

            var emp = WildeEmployeeContainerService.GetEmployeeData(__0);
            if (emp != null && emp.VisualTier == EmployeeVisualTier.Grey_Dead &&
                WildeSupplyAndVendorService.IsCorpseRecycleBuyer(client))
            {
                __result = WildeSupplyAndVendorService.GetCorpseRecyclePrice(emp);
            }
        }

        #endregion

        #region 5. 原版常规商人供货联动 Postfix

        private static void AddRegularFoodStock_Postfix()
        {
            WildeSupplyAndVendorService.TryAppendRegularSupplierStock("food");
        }

        private static void AddRegularHouseholdStock_Postfix()
        {
            WildeSupplyAndVendorService.TryAppendRegularSupplierStock("household");
        }

        private static void AddRegularMedStock_Postfix()
        {
            WildeSupplyAndVendorService.TryAppendRegularSupplierStock("medical");
        }

        private static void AddThiefMedStock_Postfix()
        {
            WildeSupplyAndVendorService.TryAppendRegularSupplierStock("thief_medical");
        }

        private static void GradeProduct_Postfix(GameItem __0)
        {
            if (__0 == null) return;
            if (!string.Equals(__0.identifier, WildeItemIds.AntiFatigueDrug, StringComparison.OrdinalIgnoreCase)) return;
            // 仅在成品机已将其放入输出格且有实际液体体积时判定（不影响 CreateAntiFatigueDrug 初始化）
            if (__0.parentInventory == null) return;

            try
            {
                int totalVol = ChemicalHelper.GetTotalVolume(__0);
                if (totalVol <= 0) return;

                double purity = ChemicalProductHelper.GetPurity(__0);
                if (purity >= Mathf.Clamp(WildeBalanceConfig.Current.ConsumablesAndDrugs.AntiFatigueMinimumPurity, 0, 100)) return;

                var targetInv = __0.parentInventory;
                bool isOwned = GeneralHelper.IsItemOwned(__0);

                var lite = ModHelper.SpawnItem(WildeItemIds.AntiFatigueLite);
                if (lite == null) return;

                ChemicalHelper.RemoveAllLiquid(lite);
                ChemicalHelper.TransferLiquidToChem(__0, lite, totalVol);
                ChemicalProductHelper.GradeProduct(lite);
                ModHelper.SetItemOwnerShip(lite, isOwned);

                __0.Destroy();
                if (GraphUtils.TryAcceptAll(targetInv, lite) <= 0)
                {
                    ModHelper.MoveItemToFrontCounter(lite);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 化学合成疲惫清降级为疲惫轻时警告: {ex.Message}");
            }
        }

        #endregion

        #region 6. StoreUIManager 多角色伴随离开挂接

        private static bool QueueClientLeaveAnimation_Prefix(StoreUIManager __instance, ref bool __0)
        {
            return WildeCompanionVisualService.HandleClientLeavePrefix(__instance, ref __0);
        }

        private static void ClearArrestState_Postfix(StoreUIManager __instance)
        {
            WildeCompanionVisualService.ClearAndRestoreSecSlots(__instance);
        }

        #endregion

        #region 7. 原版电子元件升级、已售区幽灵防护、存档同步与贫穷者以物换契

        private static void CanElectronicPartTarget_Postfix(GameItem __0, GameItem __1, ref bool __result)
        {
            if (__result || __1 == null) return;
            if (WildeLifeSupportService.CanUpgradeDispenser(__1, __0))
            {
                __result = true;
            }
        }

        private static void ReactorUpgrade_Postfix(GameItem __0, GameItem __1)
        {
            if (__0 == null || __1 == null) return;
            WildeLifeSupportService.TryUpgradeDispenser(__0, __1);
        }

        private static void SaveGame_Prefix()
        {
            PurgeCorruptedSoldElementEntries();
            WildeSaveRepository.SaveToCurrentSave(ModEntry.ModId);
        }

        /// <summary>
        /// 员工容器（外派成交 / 灰字收尸）由劳务派遣独立接管并已安全销毁，禁止进入原版 SoldItem.soldElement，
        /// 彻底杜绝幽灵已销毁对象引发 SellMultiple 只能逐件出售、丢失收银音效与 SaveGame 报错。
        /// </summary>
        private static bool SoldItem_TrackItem_Prefix(GameItem __0)
        {
            if (__0 != null && __0.IsTag(WildeItemIds.TagEmployeeContainer))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// 读档/存盘自愈：清理原版 soldElement 中历史版本可能残留的幽灵员工容器，拯救既有老存档的批量出售与音效。
        /// </summary>
        public static void PurgeCorruptedSoldElementEntries()
        {
            try
            {
                var soldGrid = EmporiumEntry.Instance?.soldElement;
                if (soldGrid?.childItems == null || soldGrid.childItems.Count == 0) return;

                int removed = 0;
                for (int i = soldGrid.childItems.Count - 1; i >= 0; i--)
                {
                    var it = soldGrid.childItems[i];
                    if (it == null ||
                        it.IsTag(WildeItemIds.TagEmployeeContainer) ||
                        WildeEmployeeContainerService.IsContainerElementDestroyed(it))
                    {
                        soldGrid.childItems.RemoveAt(i);
                        removed++;
                    }
                }

                if (removed > 0 && PlayerStore.HasInstance && PlayerStore.Instance?.soldItemsTracker != null)
                {
                    PlayerStore.Instance.soldItemsTracker.RemoveAll(s =>
                        s == null || string.Equals(s.itemId, WildeItemIds.EmployeeContainer, StringComparison.OrdinalIgnoreCase));
                    Debug.Log($"[{ModEntry.ModDisplayName}] 已自愈清理原版 soldElement 中残留的 {removed} 个失效/员工容器条目。");
                }
            }
            catch { }
        }

        private static void CreateBarterFoodMultiOffer_Postfix(BarterOffer __result)
        {
            WildeClientOperationsService.TryAppendBarterContractOffer(__result);
        }

        private static void AcceptBarter_Prefix()
        {
            WildeClientOperationsService.CapturePendingBarterContractOnAccept();
        }

        private static void AcceptBarter_Postfix()
        {
            WildeClientOperationsService.CompletePendingBarterContractOnAccept();
        }

        private static bool ItemTooltipHandler_OnEventUpdate_Prefix(ref bool __result)
        {
            if (WildeHumanMod.UI.WildeToast.IsOverlayToastActive)
            {
                __result = false;
                return false;
            }
            return true;
        }

        private static bool ItemTooltipHandler_OnEventReset_Prefix()
        {
            return !WildeHumanMod.UI.WildeToast.IsOverlayToastActive;
        }

        #endregion
    }
}
