using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using WildeHumanMod.Api;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;
using WildeHumanMod.Items;
using WildeHumanMod.Operations;
using WildeHumanMod.Tech;
using WildeHumanMod.Text;
using WildeHumanMod.UI;

namespace WildeHumanMod.LifeSupport
{
    /// <summary>
    /// 集中维生供能网络与营养膏发放机（养殖投喂机两栏 + 原版电源槽架构）：
    /// - 电源口：原生 MachineHelper.PowerPanel + SetupBatterySlot，仅接受电池或电流转换器，通电方可转化与供能；
    /// - 补给储料仓（5×4）：放入高能营养包、原版食物与水桶/水瓶；
    /// - 只抽水不毁桶：对接原版 WaterHelper，精确抽取容器内 mL 饮水并把空桶/空瓶留在储料仓归还玩家；
    /// - 全店全覆盖扫描：同时扫描前台、后台主仓、saveBags、储藏区及多页子箱，0 延迟刷新与精准续航计算。
    /// </summary>
    public static class WildeLifeSupportService
    {
        public const string RolePower = "power";
        public const string RoleHopper = "wilde_ls_hopper";
        public const string RoleControl = "wilde_ls_control";
        public const string TagAutoFeedDisabled = "WILDE_DISPENSER_AUTO_OFF";
        public const string TagDispenserUpgradeLevel = "WILDE_DISPENSER_UPGRADE_LEVEL_INT";

        /// <summary>
        /// 获取配置表中营养膏发放机每日投喂运行耗电量（默认 7 kJ/天，装料不耗电）
        /// </summary>
        public static int DailyPowerCost =>
            Math.Max(0, WildeBalanceConfig.Current.LifeSupport.DispenserDailyPowerCost);

        public static int GetMaxUpgradeLevel() =>
            Math.Max(0, WildeBalanceConfig.Current.LifeSupport.DispenserMaxUpgradeLevel);

        public static int GetDispenserUpgradeLevel(GameItem dispenser)
        {
            if (dispenser == null) return 0;
            try
            {
                return Mathf.Clamp(dispenser.GetTagReadonly(TagDispenserUpgradeLevel).GetInt(), 0, GetMaxUpgradeLevel());
            }
            catch
            {
                return 0;
            }
        }

        public static int GetEffectiveNetworkUpgradeLevel(GameItem hintDispenser = null)
        {
            int best = hintDispenser != null ? GetDispenserUpgradeLevel(hintDispenser) : 0;
            foreach (var kv in DispenserBindings)
            {
                if (kv.Key != null)
                {
                    int lv = GetDispenserUpgradeLevel(kv.Key);
                    if (lv > best) best = lv;
                }
            }
            var all = FindAllStoreItemsWithTag(WildeItemIds.TagNutrientDispenser);
            for (int i = 0; i < all.Count; i++)
            {
                int lv = GetDispenserUpgradeLevel(all[i]);
                if (lv > best) best = lv;
            }
            return best;
        }

        public static int GetMaxEnergyKcalForLevel(int level)
        {
            var arr = WildeBalanceConfig.Current.LifeSupport.DispenserMaxEnergyKcalByLevel;
            if (arr == null || arr.Length == 0) return 20000;
            int idx = Mathf.Clamp(level, 0, arr.Length - 1);
            return Math.Max(1000, arr[idx]);
        }

        public static int GetMaxWaterMlForLevel(int level)
        {
            var arr = WildeBalanceConfig.Current.LifeSupport.DispenserMaxWaterMlByLevel;
            if (arr == null || arr.Length == 0) return 15000;
            int idx = Mathf.Clamp(level, 0, arr.Length - 1);
            return Math.Max(1000, arr[idx]);
        }

        public static int GetCurrentMaxEnergyKcal(GameItem hintDispenser = null) =>
            GetMaxEnergyKcalForLevel(GetEffectiveNetworkUpgradeLevel(hintDispenser));

        public static int GetCurrentMaxWaterMl(GameItem hintDispenser = null) =>
            GetMaxWaterMlForLevel(GetEffectiveNetworkUpgradeLevel(hintDispenser));

        public static bool CanUpgradeDispenser(GameItem target, GameItem electronicPart = null)
        {
            if (target == null || !target.IsTag(WildeItemIds.TagNutrientDispenser)) return false;
            try
            {
                if (!GeneralHelper.IsItemOwned(target)) return false;
                if (electronicPart != null && !GeneralHelper.IsItemOwned(electronicPart)) return false;
            }
            catch { }
            return GetDispenserUpgradeLevel(target) < GetMaxUpgradeLevel();
        }

        public static bool TryUpgradeDispenser(GameItem target, GameItem electronicPart)
        {
            if (electronicPart == null || !CanUpgradeDispenser(target, electronicPart)) return false;

            int nextLv = GetDispenserUpgradeLevel(target) + 1;
            target.ModifyTag(TagDispenserUpgradeLevel, t => t.Enable().SetInt(nextLv), false);
            target.unitValue += electronicPart.unitValue;

            try { StartingPerkContent.ConsumeUpgradeMaterial(electronicPart); }
            catch { WildeEmployeeContainerService.RemoveConsumableAfterUse(electronicPart); }

            try { AudioManager.Instance?.TryPlayOne("ratchet", "click_vintage"); } catch { }
            try { target.Validate(); } catch { }

            int newKcal = GetMaxEnergyKcalForLevel(nextLv);
            int newWater = GetMaxWaterMlForLevel(nextLv);
            string note = $"扩容至 Lv.{nextLv}/{GetMaxUpgradeLevel()}!";
            RefreshDispenserVisual(target, note);
            RefreshAllDispenserVisuals();
            WildeToast.Show(
                $"[营养机扩容] 营养膏发放机已升级至 Lv.{nextLv}/{GetMaxUpgradeLevel()}，储存上限提升至 {newKcal:N0} kcal / {newWater:N0} mL。",
                RenderHandler.ColorPalette.LightCyan
            );
            return true;
        }

        private class DispenserUiBinding
        {
            public MachineryPanelRow Row;
            public MachineryPanel PanelControl;
            public MachineryText StatusText;
            public MachineryButton BtnToggleAuto;
            public MachineryButton BtnConvertAll;
            public MachineryButton BtnFeedAllNow;
            public MachineryButton BtnDrainToContainer;
            public MachineryButton BtnDiscardWater;
            public GameSlotInventory SlotPower;
            public GameGridInventory HopperGrid;
        }

        private static readonly Dictionary<GameItem, DispenserUiBinding> DispenserBindings =
            new Dictionary<GameItem, DispenserUiBinding>();

        public static void ClearSessionCaches()
        {
            DispenserBindings.Clear();
        }

        /// <summary>
        /// 供 ModItemDirectory 注册的营养膏发放机工厂（原版电源口 + 5×4 补给储料仓 + 投喂控制栏）
        /// </summary>
        public static GameItem CreateNutrientDispenserItem(ModItemDirectory dir)
        {
            var item = dir.Empty();
            item.SetSpriteAndShapeFromMod(ModEntry.ModId, "wilde_nutrient_dispenser");
            item.name = WildeText.Get("wilde_item_nutrient_dispenser_name");
            item.shortDescription = WildeText.Get("wilde_item_nutrient_dispenser_desc");
            item.flavorText = WildeText.Get("wilde_item_nutrient_dispenser_flavor");
            item.unitValue = Math.Max(1, WildeBalanceConfig.Current.ItemPrices.NutrientDispenser);
            try { MachineryHelper.InitMachinery(item, DailyPowerCost, false); }
            catch
            {
                item.SetGameItemType("MACHINE");
                item.ModifyTag("machinery_drawn_power", t => { t.SetEnabled(true); t.SetInt(DailyPowerCost); }, false);
            }
            item.EnableTag(WildeItemIds.TagWildeItem, true);
            item.EnableTag(WildeItemIds.TagNutrientDispenser, true);
            item.ModifyTag(TagDispenserUpgradeLevel, t => { t.SetEnabled(true); t.SetInt(0); }, false);
            ModHelper.SetSource(item, ModEntry.ModId, ModEntry.ModDisplayName);
            try { AudioHelper.InitMetalMachine(item); } catch { }

            BuildAndAttachDispenserWindow(item);
            return item;
        }

        public static bool IsAutoFeedEnabled(GameItem dispenser)
        {
            return dispenser != null && !dispenser.IsTag(TagAutoFeedDisabled);
        }

        public static void BuildAndAttachDispenserWindow(GameItem dispenserItem)
        {
            if (dispenserItem == null) return;

            if (DispenserBindings.TryGetValue(dispenserItem, out var cached) && cached != null)
            {
                RefreshDispenserVisual(dispenserItem);
                return;
            }

            try
            {
                var existingRows = GraphUtils.FindAllChildrenType<MachineryPanelRow>(dispenserItem, null, null);
                if (existingRows != null && existingRows.Count > 0)
                {
                    BindExistingDispenserRow(dispenserItem, existingRows[0]);
                    return;
                }

                // 1. 最左侧：原版标准电源插槽（仅接受电池或电流转换器）
                var slotPower = new GameSlotInventory();
                MachineHelper.SetupBatterySlot(slotPower, dispenserItem);
                var panelPower = MachineHelper.PowerPanel(slotPower);

                // 2. 中间：5×4 补给储料仓（一次囤满多日高能营养包、原版食物与水桶/水瓶）
                var hopperGrid = new GameGridInventory(5, 4);
                hopperGrid.mayInventoryAddItemFunc = (candidate, inv) =>
                    IsConvertibleFood(candidate) || IsWaterContainerOrDrink(candidate);
                hopperGrid.onSlotAddItemEndFunc = (it, inv, slot) => RefreshDispenserVisual(dispenserItem);
                hopperGrid.onSlotRemoveItemEndFunc = (it, inv, slot) => RefreshDispenserVisual(dispenserItem);
                var panelHopper = new MachineryPanel(WildeText.Get("wilde_ui_dispenser_panel_hopper"), hopperGrid, RoleHopper);

                // 3. 右侧：养殖投喂机同款控制与供能监控栏
                var statusText = new MachineryText(WildeText.Get("wilde_ui_dispenser_ready"), 10, HorizontalAlignmentOptions.Left, false);
                statusText.SetFillWidth(true);
                statusText.SetMinHeight(92);

                var btnToggleAuto = new MachineryButton(
                    WildeText.Get("wilde_ui_dispenser_auto_on"),
                    () => ToggleAutoFeed(dispenserItem),
                    104,
                    16
                );
                btnToggleAuto.SetDescription(WildeText.Get("wilde_ui_dispenser_tip_auto"));

                var btnConvertAll = new MachineryButton(
                    WildeText.Get("wilde_ui_dispenser_btn_convert"),
                    () => ConvertAllInHopper(dispenserItem, hopperGrid),
                    104,
                    16
                );
                btnConvertAll.SetDescription(WildeText.Get("wilde_ui_dispenser_tip_convert"));

                var btnFeedAllNow = new MachineryButton(
                    WildeText.Get("wilde_ui_dispenser_btn_feed_all"),
                    () => FeedAllInStoreEmployeesNow(dispenserItem),
                    104,
                    16
                );
                btnFeedAllNow.SetDescription(WildeText.Get("wilde_ui_dispenser_tip_feed_all"));

                var btnDrainToContainer = new MachineryButton(
                    WildeText.Get("wilde_ui_dispenser_btn_drain"),
                    () => DrainWaterToContainer(dispenserItem, hopperGrid),
                    104,
                    16
                );
                btnDrainToContainer.SetDescription(WildeText.Get("wilde_ui_dispenser_tip_drain"));

                var btnDiscardWater = new MachineryButton(
                    WildeText.Get("wilde_ui_dispenser_btn_discard_water"),
                    () => ConfirmDiscardWaterBuffer(dispenserItem),
                    104,
                    16
                );
                btnDiscardWater.SetDescription(WildeText.Get("wilde_ui_dispenser_tip_discard_water"));

                var controlStack = MachineryStack.Vertical(statusText, btnToggleAuto, btnConvertAll, btnFeedAllNow, btnDrainToContainer, btnDiscardWater);
                var panelControl = new MachineryPanel(WildeText.Get("wilde_ui_dispenser_panel_control"), controlStack, RoleControl);
                panelControl.SetMinWidth(160);

                var window = MachineHelper.CreateMachineryWindow(true, panelPower, panelHopper, panelControl);
                dispenserItem.SetContentWindow(window);
                ContainerHelper.InitContainerItemTagOnly(dispenserItem);

                var binding = new DispenserUiBinding
                {
                    Row = window.childElement as MachineryPanelRow,
                    PanelControl = panelControl,
                    StatusText = statusText,
                    BtnToggleAuto = btnToggleAuto,
                    BtnConvertAll = btnConvertAll,
                    BtnFeedAllNow = btnFeedAllNow,
                    BtnDrainToContainer = btnDrainToContainer,
                    BtnDiscardWater = btnDiscardWater,
                    SlotPower = slotPower,
                    HopperGrid = hopperGrid
                };

                slotPower.onSlotAddItemEndFunc += (it, inv, slot) => RefreshDispenserVisual(dispenserItem);
                slotPower.onSlotRemoveItemEndFunc += (it, inv, slot) => RefreshDispenserVisual(dispenserItem);

                DispenserBindings[dispenserItem] = binding;
                RefreshDispenserVisual(dispenserItem);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModEntry.ModDisplayName}] 构建营养膏发放机窗口失败: {ex}");
            }
        }

        private static void BindExistingDispenserRow(GameItem dispenserItem, MachineryPanelRow row)
        {
            var binding = new DispenserUiBinding
            {
                Row = row,
                PanelControl = row.GetPanel(RoleControl)
            };

            binding.SlotPower = MachineHelper.GetBatterySlot(dispenserItem);
            var pHopper = row.GetPanel(RoleHopper);
            binding.HopperGrid = FindPanelGrid(pHopper);

            if (binding.SlotPower != null)
            {
                MachineHelper.SetupBatterySlot(binding.SlotPower, dispenserItem);
                binding.SlotPower.onSlotAddItemEndFunc += (it, inv, slot) => RefreshDispenserVisual(dispenserItem);
                binding.SlotPower.onSlotRemoveItemEndFunc += (it, inv, slot) => RefreshDispenserVisual(dispenserItem);
            }

            if (binding.HopperGrid != null)
            {
                binding.HopperGrid.mayInventoryAddItemFunc = (candidate, inv) =>
                    IsConvertibleFood(candidate) || IsWaterContainerOrDrink(candidate);
                binding.HopperGrid.onSlotAddItemEndFunc = (it, inv, slot) => RefreshDispenserVisual(dispenserItem);
                binding.HopperGrid.onSlotRemoveItemEndFunc = (it, inv, slot) => RefreshDispenserVisual(dispenserItem);
            }

            if (binding.PanelControl != null)
            {
                var statusText = new MachineryText(WildeText.Get("wilde_ui_loading"), 10, HorizontalAlignmentOptions.Left, false);
                statusText.SetFillWidth(true);
                statusText.SetMinHeight(92);

                var btnToggleAuto = new MachineryButton(WildeText.Get("wilde_ui_dispenser_auto_on"), () => ToggleAutoFeed(dispenserItem), 104, 16);
                btnToggleAuto.SetDescription(WildeText.Get("wilde_ui_dispenser_tip_auto"));

                var btnConvertAll = new MachineryButton(
                    WildeText.Get("wilde_ui_dispenser_btn_convert"),
                    () => ConvertAllInHopper(dispenserItem, binding.HopperGrid),
                    104,
                    16
                );
                btnConvertAll.SetDescription(WildeText.Get("wilde_ui_dispenser_tip_convert"));

                var btnFeedAllNow = new MachineryButton(
                    WildeText.Get("wilde_ui_dispenser_btn_feed_all"),
                    () => FeedAllInStoreEmployeesNow(dispenserItem),
                    104,
                    16
                );
                btnFeedAllNow.SetDescription(WildeText.Get("wilde_ui_dispenser_tip_feed_all"));

                var btnDrainToContainer = new MachineryButton(
                    WildeText.Get("wilde_ui_dispenser_btn_drain"),
                    () => DrainWaterToContainer(dispenserItem, binding.HopperGrid),
                    104,
                    16
                );
                btnDrainToContainer.SetDescription(WildeText.Get("wilde_ui_dispenser_tip_drain"));

                var btnDiscardWater = new MachineryButton(
                    WildeText.Get("wilde_ui_dispenser_btn_discard_water"),
                    () => ConfirmDiscardWaterBuffer(dispenserItem),
                    104,
                    16
                );
                btnDiscardWater.SetDescription(WildeText.Get("wilde_ui_dispenser_tip_discard_water"));

                binding.PanelControl.SetMinWidth(160);
                binding.PanelControl.SetContent(MachineryStack.Vertical(statusText, btnToggleAuto, btnConvertAll, btnFeedAllNow, btnDrainToContainer, btnDiscardWater));
                binding.StatusText = statusText;
                binding.BtnToggleAuto = btnToggleAuto;
                binding.BtnConvertAll = btnConvertAll;
                binding.BtnFeedAllNow = btnFeedAllNow;
                binding.BtnDrainToContainer = btnDrainToContainer;
                binding.BtnDiscardWater = btnDiscardWater;
            }

            DispenserBindings[dispenserItem] = binding;
            RefreshDispenserVisual(dispenserItem);
        }

        private static GameGridInventory FindPanelGrid(MachineryPanel panel)
        {
            if (panel == null) return null;
            var list = new List<GraphNodeStorage>();
            panel.CollectStorage(list);
            foreach (var s in list)
            {
                if (s is GameGridInventory grid) return grid;
            }
            return null;
        }

        private static void ToggleAutoFeed(GameItem dispenserItem)
        {
            if (dispenserItem == null) return;
            bool nextOff = IsAutoFeedEnabled(dispenserItem);
            dispenserItem.ModifyTag(TagAutoFeedDisabled, t => t.SetEnabled(nextOff), false);
            RefreshDispenserVisual(dispenserItem);
        }

        public static bool HasValidPowerSource(GameSlotInventory slotPower, int requiredEnergy = -1)
        {
            if (requiredEnergy < 0) requiredEnergy = DailyPowerCost;
            var powerItem = slotPower?.childItem;
            if (powerItem == null) return false;
            try
            {
                return PowerHelper.CanDrawPowerSource(powerItem, requiredEnergy);
            }
            catch
            {
                return false;
            }
        }

        public static bool TryConsumePower(GameSlotInventory slotPower, int energyCost = -1)
        {
            if (energyCost < 0) energyCost = DailyPowerCost;
            if (energyCost <= 0) return true;
            var powerItem = slotPower?.childItem;
            if (powerItem == null) return false;
            try
            {
                if (!PowerHelper.CanDrawPowerSource(powerItem, energyCost)) return false;
                PowerHelper.DrawPowerSource(powerItem, energyCost);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsConvertibleFood(GameItem item)
        {
            if (item == null) return false;
            if (item.IsTag(WildeItemIds.TagEmployeeContainer)) return false;
            if (item.IsTag(WildeItemIds.TagNutrientPack) || item.identifier == WildeItemIds.HighEnergyPack)
                return true;
            return item.IsTag("FOOD") || item.IsTag("PROCESSED_FOOD") || item.IsTag("TREAT");
        }

        /// <summary>
        /// 识别原版液体水容器（水桶/水瓶，只抽水不毁桶）及单次饮用水口粮
        /// </summary>
        public static bool IsWaterContainerOrDrink(GameItem item)
        {
            if (item == null) return false;
            if (item.IsTag(WildeItemIds.TagEmployeeContainer)) return false;
            if (IsLiquidContainerItem(item)) return true;
            return item.IsTag("WATER") || item.IsTag("WATER_RATION") || item.IsTag("BREVAGE");
        }

        public static bool IsLiquidContainerItem(GameItem item)
        {
            if (item == null) return false;
            return item.IsTag(WaterHelper.LIQUID_CONTAINER_TAG) ||
                   item.IsTag(LiquidContainerHelper.LIQUID_CONTAINER_TAG);
        }

        public static int GetExtractableWaterMl(GameItem item)
        {
            if (item == null) return 0;

            // 1. 原版 WaterHelper 水桶/水瓶（支持精确 mL 读数）
            if (item.IsTag(WaterHelper.LIQUID_CONTAINER_TAG))
            {
                try
                {
                    if (WaterHelper.IsEmpty(item)) return 0;
                    return Math.Max(0, WaterHelper.GetCurrentCapacityML(item));
                }
                catch { }
            }

            // 2. 旧式 LiquidContainerHelper 液体容器
            if (item.IsTag(LiquidContainerHelper.LIQUID_CONTAINER_TAG))
            {
                try
                {
                    var cur = item.GetTagReadonly(LiquidContainerHelper.LIQUID_CONTAINER_CURRENT);
                    if (cur != null) return Math.Max(0, cur.GetInt());
                }
                catch { }
            }

            // 3. 一次性水袋/饮水口粮（非可重复灌装水桶，精准对齐原版 FoodItemDirectory 水量）
            if (item.IsTag("WATER_RATION") || item.IsTag("WATER") || item.IsTag("BREVAGE"))
            {
                return GetDisposableWaterRationMl(item);
            }

            return 0;
        }

        private static int GetDisposableWaterRationMl(GameItem item)
        {
            if (item == null) return 0;
            if (string.Equals(item.identifier, WildeItemIds.VanillaWaterRation, StringComparison.OrdinalIgnoreCase))
            {
                return 750;
            }
            if (string.Equals(item.identifier, WildeItemIds.VanillaWaterRationSmall, StringComparison.OrdinalIgnoreCase))
            {
                return 375;
            }
            return 500;
        }

        /// <summary>
        /// 从液体容器提取指定毫升数（只抽水不毁桶！）；仅对非容器型一次性水袋才销毁物品
        /// </summary>
        public static int ExtractWaterMl(GameItem item, int maxNeededMl = int.MaxValue)
        {
            return ExtractWaterMl(item, maxNeededMl, out _);
        }

        public static int ExtractWaterMl(GameItem item, int maxNeededMl, out int waterPurity)
        {
            waterPurity = -1;
            if (item == null || maxNeededMl <= 0) return 0;

            // 情况 A：原版 WaterHelper 水桶/水瓶 -> 先快照纯度再抽水（防空桶后读不到），空桶完好留在储料仓
            if (item.IsTag(WaterHelper.LIQUID_CONTAINER_TAG))
            {
                try
                {
                    if (WaterHelper.IsEmpty(item)) return 0;
                    int avail = Math.Max(0, WaterHelper.GetCurrentCapacityML(item));
                    if (avail <= 0) return 0;

                    waterPurity = item.IsTag("WINE_CONTAINER_TAG")
                        ? WaterFeatureHelper.BASE_WATER_PURITY
                        : WaterHelper.GetWaterPurity(item);

                    int take = Math.Min(avail, maxNeededMl);
                    if (take >= avail)
                    {
                        WaterHelper.EmptyContainer(item);
                    }
                    else
                    {
                        WaterHelper.RemoveMl(item, take);
                    }
                    return take;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] WaterHelper 抽水异常: {ex.Message}");
                    return 0;
                }
            }

            // 情况 B：旧式 LiquidContainerHelper 水壶 -> 同样只扣水量，绝不毁容器（无纯度轴，按 -1 视同合格）
            if (item.IsTag(LiquidContainerHelper.LIQUID_CONTAINER_TAG))
            {
                try
                {
                    var curTag = item.GetTagReadonly(LiquidContainerHelper.LIQUID_CONTAINER_CURRENT);
                    int avail = curTag != null ? Math.Max(0, curTag.GetInt()) : 0;
                    if (avail <= 0) return 0;

                    int take = Math.Min(avail, maxNeededMl);
                    LiquidContainerHelper.RemoveVolume(item, take);
                    return take;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] LiquidContainerHelper 抽水异常: {ex.Message}");
                    return 0;
                }
            }

            // 情况 C：一次性水袋/饮料（无纯度特征，按 -1 视同合格）
            if (item.IsTag("WATER_RATION") || item.IsTag("WATER") || item.IsTag("BREVAGE"))
            {
                int rationMl = GetDisposableWaterRationMl(item);
                WildeEmployeeContainerService.RemoveConsumableAfterUse(item);
                return rationMl;
            }

            return 0;
        }

        public const string ExtKeyWaterLastBadPurity = WildeEmployeeKeys.WaterLastBadPurity;

        internal static string FormatDispenserWaterPurity(string waterName, int purity) =>
            WildeText.Get("wilde_tip_dispenser_water_purity", waterName, $"{purity / 100f:0.#}%");

        /// <summary>
        /// 获取维生饮水缓冲池队头批次（即下一口被消耗的水）纯度；池空返回 false，无纯度记录旧批次返回 true 且 purity = -1。
        /// </summary>
        public static bool TryGetBufferHeadPurity(out int purity)
        {
            purity = -1;
            var save = WildeSaveRepository.Current;
            if (save == null || save.LifeSupportWaterMl <= 0) return false;

            int tracked = 0;
            if (save.LifeSupportWaterBatches != null)
            {
                for (int i = 0; i < save.LifeSupportWaterBatches.Count; i++)
                {
                    var b = save.LifeSupportWaterBatches[i];
                    if (b != null && b.VolumeMl > 0) tracked += b.VolumeMl;
                }
            }
            if (save.LifeSupportWaterMl > tracked)
            {
                purity = -1;
                return true;
            }
            if (save.LifeSupportWaterBatches != null)
            {
                for (int i = 0; i < save.LifeSupportWaterBatches.Count; i++)
                {
                    var b = save.LifeSupportWaterBatches[i];
                    if (b != null && b.VolumeMl > 0)
                    {
                        purity = b.Purity;
                        return true;
                    }
                }
            }
            return true;
        }

        public static bool TryGetWaterDiscomfortInfo(EmployeeContainerData emp, out int daysRemaining, out int lastBadPurity)
        {
            daysRemaining = 0;
            lastBadPurity = -1;
            if (emp?.ExtensionData == null) return false;

            bool hasAny = false;
            if (emp.ExtensionData.TryGetValue(WildeEmployeeKeys.WaterDiscomfortDays, out var dRaw) && int.TryParse(dRaw, out int d))
            {
                daysRemaining = Math.Max(0, d);
                hasAny = true;
            }
            if (emp.ExtensionData.TryGetValue(ExtKeyWaterLastBadPurity, out var pRaw) && int.TryParse(pRaw, out int p))
            {
                lastBadPurity = p;
                hasAny = true;
            }
            return hasAny;
        }

        private static void EnqueueWaterBatch(WildeSaveState save, int ml, int purity)
        {
            if (save == null || ml <= 0) return;
            save.EnsureCollectionsNonNull();

            // 若旧档池中有未记账的历史存水，先补齐为无纯度前置批次，保障总量一致
            int tracked = 0;
            for (int i = 0; i < save.LifeSupportWaterBatches.Count; i++)
            {
                var b = save.LifeSupportWaterBatches[i];
                if (b != null && b.VolumeMl > 0) tracked += b.VolumeMl;
            }
            int untrackedBefore = save.LifeSupportWaterMl - tracked;
            if (untrackedBefore > 0)
            {
                save.LifeSupportWaterBatches.Insert(0, new WaterBufferBatch { VolumeMl = untrackedBefore, Purity = -1 });
            }

            save.LifeSupportWaterMl = Math.Max(0, save.LifeSupportWaterMl + ml);
            if (save.LifeSupportWaterBatches.Count > 0)
            {
                var tail = save.LifeSupportWaterBatches[save.LifeSupportWaterBatches.Count - 1];
                if (tail != null && tail.Purity == purity)
                {
                    tail.VolumeMl += ml;
                    return;
                }
            }
            save.LifeSupportWaterBatches.Add(new WaterBufferBatch { VolumeMl = ml, Purity = purity });
        }

        private static int ConsumeWaterFromBuffer(WildeSaveState save, int neededMl, out int worstPurity)
        {
            worstPurity = -1;
            if (save == null || neededMl <= 0 || save.LifeSupportWaterMl <= 0) return 0;
            save.EnsureCollectionsNonNull();

            int tracked = 0;
            for (int i = 0; i < save.LifeSupportWaterBatches.Count; i++)
            {
                var b = save.LifeSupportWaterBatches[i];
                if (b != null && b.VolumeMl > 0) tracked += b.VolumeMl;
            }
            int legacyDelta = save.LifeSupportWaterMl - tracked;
            if (legacyDelta > 0)
            {
                save.LifeSupportWaterBatches.Insert(0, new WaterBufferBatch { VolumeMl = legacyDelta, Purity = -1 });
            }

            int consume = Math.Min(neededMl, save.LifeSupportWaterMl);
            int remaining = consume;
            while (remaining > 0 && save.LifeSupportWaterBatches.Count > 0)
            {
                var head = save.LifeSupportWaterBatches[0];
                if (head == null || head.VolumeMl <= 0)
                {
                    save.LifeSupportWaterBatches.RemoveAt(0);
                    continue;
                }

                if (head.Purity >= 0 && (worstPurity < 0 || head.Purity < worstPurity))
                {
                    worstPurity = head.Purity;
                }

                int take = Math.Min(remaining, head.VolumeMl);
                head.VolumeMl -= take;
                remaining -= take;
                if (head.VolumeMl <= 0)
                {
                    save.LifeSupportWaterBatches.RemoveAt(0);
                }
            }

            save.LifeSupportWaterMl = Math.Max(0, save.LifeSupportWaterMl - consume);
            if (save.LifeSupportWaterMl == 0)
            {
                save.LifeSupportWaterBatches.Clear();
            }
            return consume;
        }

        private static void ApplyWaterQualityEffect(EmployeeContainerData emp, int waterPurity, bool fromNightlyPipeline)
        {
            if (emp == null || waterPurity < 0) return;
            // 原版 BASE_WATER_PURITY = 9800（基础水 98%）；低于 9800 属于幽灵水(9600)/锈水(9000)/阴沟水(3500)
            if (waterPurity >= WaterFeatureHelper.BASE_WATER_PURITY) return;

            var ls = WildeBalanceConfig.Current.LifeSupport;
            bool isSewage = waterPurity < WaterFeatureHelper.RUST_WATER_PURITY;
            int penalty = isSewage ? Math.Max(0, ls.SewageSatisfactionPenalty) : Math.Max(0, ls.BadWaterSatisfactionPenalty);
            int days = isSewage ? Math.Max(1, ls.SewageDiscomfortDays) : Math.Max(1, ls.BadWaterDiscomfortDays);

            emp.ExtensionData ??= new Dictionary<string, string>();
            int curDay = VanillaSecurityBridge.GetCurrentDay();
            if (fromNightlyPipeline)
            {
                if (curDay >= 0 &&
                    emp.ExtensionData.TryGetValue(WildeEmployeeKeys.WaterLastPenaltyDay, out var lastDay) &&
                    string.Equals(lastDay, curDay.ToString(), StringComparison.Ordinal))
                {
                    return;
                }
                if (curDay < 0 && emp.ExtensionData.ContainsKey(WildeEmployeeKeys.WaterDiscomfortDays))
                {
                    return;
                }
            }

            emp.Satisfaction = Mathf.Clamp(emp.Satisfaction - penalty, 0, 100);
            emp.HealthConditions ??= new List<HealthConditionType>();
            if (!emp.HealthConditions.Contains(HealthConditionType.BodyDiscomfort))
            {
                emp.HealthConditions.Add(HealthConditionType.BodyDiscomfort);
            }

            int prevDays = 0;
            if (emp.ExtensionData.TryGetValue(WildeEmployeeKeys.WaterDiscomfortDays, out var prevRaw))
            {
                int.TryParse(prevRaw, out prevDays);
            }
            emp.ExtensionData[WildeEmployeeKeys.WaterDiscomfortDays] = Math.Max(prevDays, days).ToString();
            emp.ExtensionData[ExtKeyWaterLastBadPurity] = waterPurity.ToString();
            if (curDay >= 0)
            {
                emp.ExtensionData[WildeEmployeeKeys.WaterLastPenaltyDay] = curDay.ToString();
            }

            string waterName = WaterFeatureHelper.GetWaterDisplayName(waterPurity);
            if (string.IsNullOrEmpty(waterName))
            {
                waterName = WaterFeatureHelper.GUTTERFLOW_WATER_DISPLAY;
            }
            WildeDailyBriefing.AddLine(WildeText.Get("wilde_brief_bad_water", emp.DisplayName, waterName, penalty));
        }

        public static bool ClearWaterDiscomfort(EmployeeContainerData emp)
        {
            if (emp == null) return false;
            bool had = emp.HealthConditions != null && emp.HealthConditions.Remove(HealthConditionType.BodyDiscomfort);
            if (emp.ExtensionData != null)
            {
                if (emp.ExtensionData.Remove(WildeEmployeeKeys.WaterDiscomfortDays)) had = true;
                if (emp.ExtensionData.Remove(ExtKeyWaterLastBadPurity)) had = true;
            }
            return had;
        }

        public static float EstimateFoodKcal(GameItem item)
        {
            if (item == null) return 0f;
            if (item.IsTag(WildeItemIds.TagNutrientPack) || item.identifier == WildeItemIds.HighEnergyPack)
            {
                return Mathf.Max(1000f, WildeBalanceConfig.Current.LifeSupport.HighEnergyPackKcal);
            }

            long val = Math.Max(5L, item.unitValue);
            return Mathf.Clamp(val * 120f, 800f, 6000f);
        }

        private static void DrainWaterToContainer(GameItem dispenserItem, GameGridInventory hopper)
        {
            var save = WildeSaveRepository.Current;
            if (save == null || save.LifeSupportWaterMl <= 0)
            {
                string emptyMsg = WildeText.Get("wilde_ui_dispenser_drain_empty");
                RefreshDispenserVisual(dispenserItem, emptyMsg);
                WildeToast.Show(emptyMsg, RenderHandler.ColorPalette.LightOrange);
                return;
            }

            GameItem targetContainer = null;
            int freeMl = 0;
            if (hopper?.childItems != null)
            {
                for (int i = 0; i < hopper.childItems.Count; i++)
                {
                    var candidate = hopper.childItems[i];
                    if (candidate == null ||
                        !candidate.IsTag(WaterHelper.LIQUID_CONTAINER_TAG) ||
                        candidate.IsTag("WINE_CONTAINER_TAG"))
                    {
                        continue;
                    }
                    int capMl = WaterHelper.GetTotalCapacityML(candidate);
                    int curMl = WaterHelper.GetCurrentCapacityML(candidate);
                    int roomMl = Math.Max(0, capMl - curMl);
                    if (roomMl > 0)
                    {
                        targetContainer = candidate;
                        freeMl = roomMl;
                        break;
                    }
                }
            }

            if (targetContainer == null || freeMl <= 0)
            {
                string noContainerMsg = WildeText.Get("wilde_ui_dispenser_drain_no_container");
                RefreshDispenserVisual(dispenserItem, noContainerMsg);
                WildeToast.Show(noContainerMsg, RenderHandler.ColorPalette.LightOrange);
                return;
            }

            int wantMl = Math.Min(freeMl, save.LifeSupportWaterMl);
            int actualMl = ConsumeWaterFromBuffer(save, wantMl, out int worstPurity);
            if (actualMl <= 0) return;

            bool isLegacyUnknown = worstPurity < 0;
            int effectivePurity = isLegacyUnknown ? WaterFeatureHelper.BASE_WATER_PURITY : worstPurity;
            int grade = effectivePurity >= 9990 ? 0
                : (effectivePurity >= 9900 ? 1
                : (effectivePurity >= 9800 ? 2
                : (effectivePurity >= 9600 ? 3
                : (effectivePurity >= 9000 ? 4 : 5))));

            WaterHelper.AddWater(
                targetContainer,
                grade,
                addAmount: actualMl * 1000,
                useRange: true,
                lowPara: effectivePurity,
                highPara: effectivePurity
            );

            WildeSaveRepository.MarkDirty();
            RefreshAllDispenserVisuals();

            string waterName = WaterFeatureHelper.GetWaterDisplayName(effectivePurity);
            if (string.IsNullOrEmpty(waterName))
            {
                waterName = WildeText.Get("wilde_water_generic_name");
            }
            string containerName = !string.IsNullOrWhiteSpace(targetContainer.name)
                ? targetContainer.name
                : targetContainer.identifier;
            string okMsg = isLegacyUnknown
                ? WildeText.Get("wilde_brief_dispenser_drain_legacy", actualMl, containerName)
                : WildeText.Get("wilde_brief_dispenser_drain_ok", actualMl, waterName, containerName);

            RefreshDispenserVisual(dispenserItem, okMsg);
            WildeToast.Show(okMsg, RenderHandler.ColorPalette.LightCyan);
        }

        private static void ConfirmDiscardWaterBuffer(GameItem dispenserItem)
        {
            var save = WildeSaveRepository.Current;
            if (save == null || save.LifeSupportWaterMl <= 0)
            {
                string emptyMsg = WildeText.Get("wilde_ui_dispenser_drain_empty");
                RefreshDispenserVisual(dispenserItem, emptyMsg);
                WildeToast.Show(emptyMsg, RenderHandler.ColorPalette.LightOrange);
                return;
            }

            int curMl = save.LifeSupportWaterMl;
            if (GenericConfirmationUIManager.Instance != null)
            {
                GenericConfirmationUIManager.Instance.OpenPanel(
                    WildeText.Get("wilde_ui_dispenser_discard_confirm", curMl.ToString("N0")),
                    WildeText.Get("wilde_ui_confirm_yes"),
                    WildeText.Get("wilde_ui_confirm_no"),
                    () =>
                    {
                        GenericConfirmationUIManager.Instance.ClosePanel();
                        ExecuteDiscardWaterBuffer(dispenserItem);
                    },
                    () =>
                    {
                        GenericConfirmationUIManager.Instance.ClosePanel();
                    }
                );
            }
            else
            {
                ExecuteDiscardWaterBuffer(dispenserItem);
            }
        }

        private static void ExecuteDiscardWaterBuffer(GameItem dispenserItem)
        {
            var save = WildeSaveRepository.Current;
            if (save == null || save.LifeSupportWaterMl <= 0) return;

            int discardedMl = save.LifeSupportWaterMl;
            save.LifeSupportWaterMl = 0;
            save.LifeSupportWaterBatches?.Clear();

            WildeSaveRepository.MarkDirty();
            RefreshAllDispenserVisuals();

            string msg = WildeText.Get("wilde_brief_dispenser_discard_done", discardedMl.ToString("N0"));
            RefreshDispenserVisual(dispenserItem, msg);
            WildeToast.Show(msg, RenderHandler.ColorPalette.LightOrange);
        }

        private static void ConvertAllInHopper(GameItem dispenserItem, GameGridInventory hopper)
        {
            if (hopper?.childItems == null || hopper.childItems.Count == 0)
            {
                RefreshDispenserVisual(dispenserItem, "储料仓为空");
                return;
            }

            var save = WildeSaveRepository.Current;
            int maxKcal = GetCurrentMaxEnergyKcal(dispenserItem);
            int maxWater = GetCurrentMaxWaterMl(dispenserItem);
            float curKcal = save.LifeSupportEnergyKcal;
            int curWater = save.LifeSupportWaterMl;

            // 装料/抽水完全不耗电，严格按当前储存上限抽取（水桶余水与满仓后多余食物均保留不浪费）
            var snapshot = new List<GameItem>(hopper.childItems);
            float addedKcal = 0f;
            int addedWaterMl = 0;
            bool hitFoodCap = false;
            bool hitWaterCap = false;

            // 先同步本方法前的存水增量入口，确保 EnqueueWaterBatch 直接写入 save.LifeSupportWaterMl 与批次队列
            save.LifeSupportWaterMl = curWater;

            foreach (var it in snapshot)
            {
                if (it == null) continue;

                if (IsLiquidContainerItem(it))
                {
                    int remainMl = Math.Max(0, maxWater - save.LifeSupportWaterMl);
                    if (remainMl <= 0)
                    {
                        hitWaterCap = true;
                        continue;
                    }
                    int extracted = ExtractWaterMl(it, remainMl, out int waterPurity);
                    if (extracted > 0)
                    {
                        EnqueueWaterBatch(save, extracted, waterPurity);
                        addedWaterMl += extracted;
                    }
                    if (save.LifeSupportWaterMl >= maxWater) hitWaterCap = true;
                    continue;
                }

                if (IsConvertibleFood(it))
                {
                    while (curKcal < maxKcal && it != null)
                    {
                        float gain = EstimateFoodKcal(it);
                        float actualGain = Mathf.Min(gain, maxKcal - curKcal);
                        curKcal += actualGain;
                        addedKcal += actualGain;
                        bool willDestroy = it.unitCount <= 1;
                        WildeEmployeeContainerService.RemoveConsumableAfterUse(it);
                        if (willDestroy) break;
                    }
                    if (curKcal >= maxKcal) hitFoodCap = true;
                    continue;
                }

                if (IsWaterContainerOrDrink(it))
                {
                    while (save.LifeSupportWaterMl < maxWater && it != null)
                    {
                        int remainMl = Math.Max(0, maxWater - save.LifeSupportWaterMl);
                        if (remainMl <= 0) break;
                        bool willDestroy = it.unitCount <= 1;
                        int extracted = ExtractWaterMl(it, remainMl, out int waterPurity);
                        int clamped = Math.Min(extracted, remainMl);
                        if (clamped > 0)
                        {
                            EnqueueWaterBatch(save, clamped, waterPurity);
                            addedWaterMl += clamped;
                        }
                        if (extracted <= 0 || willDestroy) break;
                    }
                    if (save.LifeSupportWaterMl >= maxWater) hitWaterCap = true;
                }
            }

            if (addedKcal > 0f || addedWaterMl > 0)
            {
                save.LifeSupportEnergyKcal = curKcal;
                WildeSaveRepository.MarkDirty();

                string capHint = (hitFoodCap || hitWaterCap) ? "(已达上限)" : "";
                string note = $"装料完成{capHint}: +{addedKcal:N0}kcal / +{addedWaterMl:N0}mL";
                RefreshDispenserVisual(dispenserItem, note);
                RefreshAllDispenserVisuals();

                if (WildeModSettings.DebugLogEnabled)
                {
                    Debug.Log(
                        $"[{ModEntry.ModDisplayName}] 营养膏发放机装料成功（0耗电）: +{addedKcal:N0} kcal, +{addedWaterMl:N0} mL | " +
                        $"当前池={save.LifeSupportEnergyKcal:N0}/{maxKcal:N0} kcal, {save.LifeSupportWaterMl:N0}/{maxWater:N0} mL。"
                    );
                }
            }
            else
            {
                string note = (hitFoodCap || hitWaterCap) ? "储料池已满(可用电子元件升级扩容)" : "无可提取的食物或饮水";
                RefreshDispenserVisual(dispenserItem, note);
            }
        }

        /// <summary>
        /// 手动点击【全部喂满】：通电状态下为当前在库（未派遣）所有存活生物员工补满饱食与水分。
        /// - 数值平衡：每补满 100 饱食耗 manual_feed_kcal_per_100_hunger（默认 4000 kcal = 40 kcal/点），
        ///   每补满 100 水分耗 manual_feed_water_ml_per_100_hydration（默认 3000 mL = 30 mL/点）；
        /// - 耗电规则：每消耗 1 人·天标准用量扣除 1 kJ 电力，不满 1 kJ 按 1 kJ 计。
        /// </summary>
        private static void FeedAllInStoreEmployeesNow(GameItem dispenserItem)
        {
            if (dispenserItem == null) return;
            if (!DispenserBindings.TryGetValue(dispenserItem, out var binding) || binding == null) return;

            SyncPriorityListIntegrity();
            var save = WildeSaveRepository.Current;
            var ls = WildeBalanceConfig.Current.LifeSupport;
            var inStoreContainers = ScanInStoreLivingEmployeeContainers();

            var needyEmployees = new List<EmployeeContainerData>();
            foreach (var empId in save.PriorityList)
            {
                if (!save.Employees.TryGetValue(empId, out var emp) || emp == null) continue;
                if (emp.IsDeployed || emp.VisualTier == EmployeeVisualTier.Grey_Dead) continue;

                WildeHumanMod.Api.UnitTypeDefinition typeDef = null;
                ModEntry.DispatchRegistry?.TryGetUnitType(emp.UnitTypeId, out typeDef);
                bool biological = typeDef == null || typeDef.MaintenanceChannel == WildeHumanMod.Api.MaintenanceChannelType.BiologicalLifeSupport;
                if (!biological) continue;

                if (emp.HungerValue < 100 || emp.HydrationValue < 100)
                {
                    needyEmployees.Add(emp);
                }
            }

            if (needyEmployees.Count == 0)
            {
                RefreshDispenserVisual(dispenserItem, "在库全员已满饱食/水分(0耗电)");
                return;
            }

            if (!HasValidPowerSource(binding.SlotPower, 1))
            {
                RefreshDispenserVisual(dispenserItem, "未通电或电量不足(至少需 1kJ)");
                return;
            }

            float kcalPerPoint = Math.Max(1f, ls.ManualFeedKcalPer100Hunger) / 100f;
            float mlPerPoint = Math.Max(1f, ls.ManualFeedWaterMlPer100Hydration) / 100f;
            float kjPerPersonDay = Mathf.Max(0.1f, ls.ManualFeedPowerKjPerPersonDay);

            float poolKcal = save.LifeSupportEnergyKcal;
            int poolWater = save.LifeSupportWaterMl;
            float totalKcalUsed = 0f;
            int totalWaterUsed = 0;
            float totalPersonDays = 0f;
            int fedCount = 0;
            bool stoppedByPower = false;

            foreach (var emp in needyEmployees)
            {
                int hungerGap = Math.Max(0, 100 - emp.HungerValue);
                int waterGap = Math.Max(0, 100 - emp.HydrationValue);

                float needKcal = hungerGap * kcalPerPoint;
                int needWater = Mathf.CeilToInt(waterGap * mlPerPoint);

                float giveKcal = hungerGap > 0 ? Mathf.Min(needKcal, poolKcal) : 0f;
                int giveWater = waterGap > 0 ? Math.Min(needWater, poolWater) : 0;

                if (giveKcal <= 0.01f && giveWater <= 0) continue;

                float foodDays = ls.DailyNeedKcal > 0 ? (giveKcal / ls.DailyNeedKcal) : 0f;
                float waterDays = ls.DailyNeedWaterMl > 0 ? ((float)giveWater / ls.DailyNeedWaterMl) : 0f;
                float empPersonDays = Math.Max(foodDays, waterDays);

                int projectedPower = Math.Max(1, Mathf.CeilToInt((totalPersonDays + empPersonDays) * kjPerPersonDay));
                if (!HasValidPowerSource(binding.SlotPower, projectedPower))
                {
                    stoppedByPower = true;
                    break;
                }

                poolKcal -= giveKcal;
                poolWater -= giveWater;
                totalKcalUsed += giveKcal;
                totalWaterUsed += giveWater;
                totalPersonDays += empPersonDays;

                if (hungerGap > 0 && giveKcal > 0.01f)
                {
                    if (giveKcal >= needKcal - 0.01f)
                    {
                        emp.HungerValue = 100;
                        emp.ConsecutiveNoFoodDays = 0;
                    }
                    else
                    {
                        int addH = Mathf.Clamp(Mathf.RoundToInt(giveKcal / kcalPerPoint), 1, hungerGap);
                        emp.HungerValue = Mathf.Clamp(emp.HungerValue + addH, 0, 100);
                    }
                }

                if (waterGap > 0 && giveWater > 0)
                {
                    int drained = ConsumeWaterFromBuffer(save, giveWater, out int batchPurity);
                    poolWater = save.LifeSupportWaterMl;
                    if (drained > 0)
                    {
                        ApplyWaterQualityEffect(emp, batchPurity, fromNightlyPipeline: false);
                    }
                    if (giveWater >= needWater)
                    {
                        emp.HydrationValue = 100;
                        emp.ConsecutiveNoWaterDays = 0;
                    }
                    else
                    {
                        int addW = Mathf.Clamp(Mathf.RoundToInt(giveWater / mlPerPoint), 1, waterGap);
                        emp.HydrationValue = Mathf.Clamp(emp.HydrationValue + addW, 0, 100);
                    }
                }

                WildeEmployeeContainerService.RefreshVisualTier(emp);
                if (inStoreContainers.TryGetValue(emp.EmployeeId, out var container) && container != null)
                {
                    WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(container);
                }

                fedCount++;
            }

            if (fedCount == 0)
            {
                RefreshDispenserVisual(dispenserItem, stoppedByPower ? "电量不足，无法启动投喂" : "维生池粮/水不足，请先装料");
                return;
            }

            int powerCost = Math.Max(1, Mathf.CeilToInt(totalPersonDays * kjPerPersonDay));
            TryConsumePower(binding.SlotPower, powerCost);

            save.LifeSupportEnergyKcal = Mathf.Max(0f, poolKcal);
            save.LifeSupportWaterMl = Math.Max(0, save.LifeSupportWaterMl);
            WildeSaveRepository.MarkDirty();

            try { AudioManager.Instance?.Play3("click_vintage"); } catch { }

            string tail = stoppedByPower ? "(电量耗尽中止)" : "";
            string summary = $"喂满 {fedCount}/{needyEmployees.Count}人{tail}: -{totalKcalUsed:N0}kcal/-{totalWaterUsed:N0}mL/-{powerCost}kJ";
            RefreshDispenserVisual(dispenserItem, summary);
            RefreshAllDispenserVisuals();
            WildeToast.Show($"[手动投喂] {summary}", RenderHandler.ColorPalette.LightCyan);
        }

        /// <summary>
        /// 高性能全店扫描：直接复用原版 PlayerStore.FindAllItem(true) 单次遍历（已覆盖前后台、展示柜与全部嵌套容器），
        /// 消除多重冗余 GraphUtils 树递归带来的性能开销。
        /// </summary>
        public static List<GameItem> FindAllStoreItemsWithTag(string tag)
        {
            var result = new List<GameItem>();
            if (string.IsNullOrEmpty(tag)) return result;

            var seen = new HashSet<GameItem>();
            if (PlayerStore.HasInstance && PlayerStore.Instance != null)
            {
                try
                {
                    var allOwned = PlayerStore.Instance.FindAllItem(true);
                    if (allOwned != null)
                    {
                        for (int i = 0; i < allOwned.Count; i++)
                        {
                            var it = allOwned[i];
                            if (it != null && it.IsTag(tag) && seen.Add(it))
                            {
                                result.Add(it);
                            }
                        }
                    }
                }
                catch { }
            }

            // 针对员工容器追加极轻量的当前会话缓存兜底（避免拖拽瞬态漏检）
            if (string.Equals(tag, WildeItemIds.TagEmployeeContainer, StringComparison.OrdinalIgnoreCase))
            {
                var cachedList = WildeEmployeeContainerService.GetCachedContainers();
                for (int i = 0; i < cachedList.Count; i++)
                {
                    var cached = cachedList[i];
                    if (cached != null && cached.parentInventory != null && cached.IsTag(tag) && seen.Add(cached))
                    {
                        result.Add(cached);
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// 夜间自动投喂运行：从全店通电发放机扣除 1 次每日运行电力（DailyPowerCost=7），并在需要时自动从储料仓补给池子
        /// </summary>
        private static bool TryRunNightlyDispenserPowerAndRefill(float requiredKcal, int requiredWaterMl, out int powerSpent)
        {
            powerSpent = 0;
            var save = WildeSaveRepository.Current;
            var dispensers = FindAllStoreItemsWithTag(WildeItemIds.TagNutrientDispenser);

            // T2-5：无营养膏发放机时无法执行自动投喂（与“通电才可投放”设定保持一致）
            if (dispensers.Count == 0)
            {
                return false;
            }

            bool anyPoweredDispenser = false;
            foreach (var d in dispensers)
            {
                BuildAndAttachDispenserWindow(d);
                if (!DispenserBindings.TryGetValue(d, out var b)) continue;
                if (!HasValidPowerSource(b.SlotPower, DailyPowerCost)) continue;

                // 每晚仅在主运行发放机扣除 1 次每日耗电（7 kJ）
                if (!anyPoweredDispenser)
                {
                    if (TryConsumePower(b.SlotPower, DailyPowerCost))
                    {
                        anyPoweredDispenser = true;
                        powerSpent = DailyPowerCost;
                    }
                    else
                    {
                        continue;
                    }
                }

                // 若开启自动投喂且池子不足，从储料仓按缺口（且不超储存上限）抽水与吞入食物
                if (!IsAutoFeedEnabled(d) || b.HopperGrid?.childItems == null) continue;
                int maxKcal = GetCurrentMaxEnergyKcal(d);
                int maxWater = GetCurrentMaxWaterMl(d);
                float targetKcal = Mathf.Min(requiredKcal, maxKcal);
                int targetWater = Math.Min(requiredWaterMl, maxWater);
                if (save.LifeSupportEnergyKcal >= targetKcal && save.LifeSupportWaterMl >= targetWater) continue;

                var snapshot = new List<GameItem>(b.HopperGrid.childItems);
                foreach (var it in snapshot)
                {
                    if (it == null) continue;

                    if (save.LifeSupportWaterMl < targetWater && IsWaterContainerOrDrink(it))
                    {
                        int needMl = targetWater - save.LifeSupportWaterMl;
                        int got = ExtractWaterMl(it, needMl, out int waterPurity);
                        if (got > 0)
                        {
                            EnqueueWaterBatch(save, got, waterPurity);
                            if (save.LifeSupportWaterMl > maxWater) save.LifeSupportWaterMl = maxWater;
                        }
                        continue;
                    }

                    while (save.LifeSupportEnergyKcal < targetKcal && IsConvertibleFood(it))
                    {
                        save.LifeSupportEnergyKcal = Mathf.Min(maxKcal, save.LifeSupportEnergyKcal + EstimateFoodKcal(it));
                        bool willDestroy = it.unitCount <= 1;
                        WildeEmployeeContainerService.RemoveConsumableAfterUse(it);
                        if (willDestroy) break;
                    }
                }
            }

            return anyPoweredDispenser;
        }

        /// <summary>
        /// 全店穿透扫描：找到所有在库存活员工容器（含前台、后台、储藏区、多页箱）
        /// </summary>
        public static Dictionary<string, GameItem> ScanInStoreLivingEmployeeContainers()
        {
            var map = new Dictionary<string, GameItem>(StringComparer.OrdinalIgnoreCase);
            var containers = FindAllStoreItemsWithTag(WildeItemIds.TagEmployeeContainer);
            foreach (var c in containers)
            {
                var emp = WildeEmployeeContainerService.GetEmployeeData(c);
                if (emp == null || emp.IsDeployed || emp.VisualTier == EmployeeVisualTier.Grey_Dead)
                    continue;
                map[emp.EmployeeId] = c;
            }
            return map;
        }

        public static int GetInStoreLivingEmployeeCount()
        {
            SyncPriorityListIntegrity();
            int count = 0;
            foreach (var kv in WildeSaveRepository.Current.Employees)
            {
                var e = kv.Value;
                if (e != null && !e.IsDeployed && e.VisualTier != EmployeeVisualTier.Grey_Dead)
                {
                    count++;
                }
            }
            return count;
        }

        public static void RefreshDispenserVisual(GameItem dispenserItem, string statusNote = null)
        {
            if (dispenserItem == null) return;
            try
            {
                dispenserItem.ModifyTag("machinery_drawn_power", t => { t.SetEnabled(true); t.SetInt(DailyPowerCost); }, false);
            }
            catch { }
            if (!DispenserBindings.TryGetValue(dispenserItem, out var b) || b == null) return;

            bool autoOn = IsAutoFeedEnabled(dispenserItem);
            bool powered = HasValidPowerSource(b.SlotPower, DailyPowerCost);
            try
            {
                if (b.BtnToggleAuto != null && b.BtnToggleAuto.handler != null)
                {
                    b.BtnToggleAuto.SetText(autoOn
                        ? WildeText.Get("wilde_ui_dispenser_auto_on")
                        : WildeText.Get("wilde_ui_dispenser_auto_off"));
                }
            }
            catch { }

            if (b.StatusText != null)
            {
                var save = WildeSaveRepository.Current;
                var ls = WildeBalanceConfig.Current.LifeSupport;
                int lv = GetDispenserUpgradeLevel(dispenserItem);
                int maxLv = GetMaxUpgradeLevel();
                int maxKcal = GetCurrentMaxEnergyKcal(dispenserItem);
                int maxWater = GetCurrentMaxWaterMl(dispenserItem);
                int inStoreCount = GetInStoreLivingEmployeeCount();
                float dailyKcal = inStoreCount * ls.DailyNeedKcal;
                int dailyWaterMl = inStoreCount * ls.DailyNeedWaterMl;
                string daysKcal = dailyKcal > 0 ? $"{(save.LifeSupportEnergyKcal / dailyKcal):0.#}天" : "无员工";
                string daysWater = dailyWaterMl > 0 ? $"{((float)save.LifeSupportWaterMl / dailyWaterMl):0.#}天" : "无员工";
                string powerLabel = powered ? $"已通电(日耗{DailyPowerCost})" : $"未通电(需{DailyPowerCost}/天)";
                string purityLine = string.Empty;
                if (TryGetBufferHeadPurity(out int headPurity))
                {
                    if (headPurity < 0)
                    {
                        purityLine = $"\n<color=#B8B8B8>{WildeText.Get("wilde_tip_dispenser_water_purity_unknown")}</color>";
                    }
                    else
                    {
                        string waterName = WaterFeatureHelper.GetWaterDisplayName(headPurity);
                        if (string.IsNullOrEmpty(waterName))
                        {
                            waterName = WildeText.Get("wilde_water_generic_name");
                        }
                        string purityHex = headPurity < WaterFeatureHelper.RUST_WATER_PURITY
                            ? "#FF5A5A"
                            : (headPurity < WaterFeatureHelper.BASE_WATER_PURITY ? "#FFB347" : "#8BE9FD");
                        purityLine = $"\n<color={purityHex}>{FormatDispenserWaterPurity(waterName, headPurity)}</color>";
                    }
                }
                string extra = string.IsNullOrEmpty(statusNote) ? "" : $"\n{statusNote}";

                b.StatusText.SetText(
                    $"扩容 Lv.{lv}/{maxLv} | 电源: {powerLabel}\n" +
                    $"在库活员: {inStoreCount}人 | 续航 粮{daysKcal}/水{daysWater}\n" +
                    $"能量池: {save.LifeSupportEnergyKcal:N0} / {maxKcal:N0} kcal\n" +
                    $"饮水池: {save.LifeSupportWaterMl:N0} / {maxWater:N0} mL{purityLine}{extra}"
                );
            }

            try { b.Row?.Validate(); } catch { }
        }

        public static void RefreshAllDispenserVisuals()
        {
            // 先刷新所有缓存中已绑定过的发放机实例（包含刚打开在前台手边的）
            var visited = new HashSet<GameItem>();
            foreach (var kv in new List<KeyValuePair<GameItem, DispenserUiBinding>>(DispenserBindings))
            {
                if (kv.Key != null && visited.Add(kv.Key))
                {
                    RefreshDispenserVisual(kv.Key);
                }
            }

            // 再穿透扫描全店补齐读档尚未打开过的发放机
            var dispensers = FindAllStoreItemsWithTag(WildeItemIds.TagNutrientDispenser);
            foreach (var d in dispensers)
            {
                if (d == null) continue;
                BuildAndAttachDispenserWindow(d);
                if (visited.Add(d))
                {
                    RefreshDispenserVisual(d);
                }
            }
        }

        public static void SyncPriorityListIntegrity()
        {
            var save = WildeSaveRepository.Current;
            save.EnsureCollectionsNonNull();

            save.PriorityList.RemoveAll(id => string.IsNullOrEmpty(id) || !save.Employees.ContainsKey(id));
            foreach (var kv in save.Employees)
            {
                if (!save.PriorityList.Contains(kv.Key))
                {
                    save.PriorityList.Add(kv.Key);
                }
            }
        }

        /// <summary>
        /// 阶段二：通电投喂机自动补给 → 全员床位锁死 → 在库食水(kcal/mL)贪婪分配与满意度结算
        /// </summary>
        public static string RunNightlyLifeSupportAndBeds()
        {
            var save = WildeSaveRepository.Current;
            if (!save.IsSystemUnlocked && save.Employees.Count == 0)
                return "系统未解锁且无员工，跳过维生结算。";

            SyncPriorityListIntegrity();

            var bal = WildeBalanceConfig.Current;
            var ls = bal.LifeSupport;
            var satCfg = bal.SatisfactionAndDefection;
            var inStoreContainers = ScanInStoreLivingEmployeeContainers();
            int livingInStoreCount = GetInStoreLivingEmployeeCount();
            int dormCap = WildeTechTree.GetDormCapacity();

            bool dispenserPowered = TryRunNightlyDispenserPowerAndRefill(
                livingInStoreCount * ls.DailyNeedKcal,
                livingInStoreCount * ls.DailyNeedWaterMl,
                out int powerSpent
            );

            int bedAssignedCount = 0;
            int fedCount = 0;
            int wateredCount = 0;
            int insomniaTriggered = 0;

            foreach (var empId in save.PriorityList)
            {
                if (!save.Employees.TryGetValue(empId, out var emp) || emp == null) continue;
                if (emp.VisualTier == EmployeeVisualTier.Grey_Dead) continue;

                // 查询 IUnitRegistry 判断该单位是否占用人类床位及是否走生物食水通道
                WildeHumanMod.Api.UnitTypeDefinition typeDef = null;
                ModEntry.DispatchRegistry?.TryGetUnitType(emp.UnitTypeId, out typeDef);
                bool occupiesBed = !emp.BypassBedLimit && (typeDef == null || typeDef.OccupiesBed);
                bool biologicalMaintenance = typeDef == null || typeDef.MaintenanceChannel == WildeHumanMod.Api.MaintenanceChannelType.BiologicalLifeSupport;

                // 1. 住宿床位按签约在册顺位锁死（v1.1：含外派中；非占用床位单位自动跳过）
                bool countsForBed = occupiesBed && (ls.BedAllocationCountsDeployed || !emp.IsDeployed);
                bool hasBed = true;
                if (countsForBed)
                {
                    if (bedAssignedCount < dormCap)
                    {
                        bedAssignedCount++;
                        hasBed = true;
                        emp.ConsecutiveNoBedDays = 0;
                        emp.HasInsomniaDebuff = false;
                        emp.HealthConditions.Remove(HealthConditionType.Insomnia);
                    }
                    else
                    {
                        hasBed = false;
                        emp.ConsecutiveNoBedDays++;
                        if (!emp.IsDeployed && emp.ConsecutiveNoBedDays >= ls.NoBedInsomniaTriggerDays)
                        {
                            if (UnityEngine.Random.value < ls.NoBedInsomniaDailyChance)
                            {
                                emp.HasInsomniaDebuff = true;
                                if (!emp.HealthConditions.Contains(HealthConditionType.Insomnia))
                                    emp.HealthConditions.Add(HealthConditionType.Insomnia);
                                insomniaTriggered++;
                            }
                        }
                    }
                }

                if (emp.IsDeployed || !biologicalMaintenance) continue;

                inStoreContainers.TryGetValue(empId, out var containerItem);

                // 2. 食物贪婪分配（kcal，需发放机通电才可投放）
                bool foodMet;
                if (dispenserPowered && save.LifeSupportEnergyKcal >= ls.DailyNeedKcal)
                {
                    save.LifeSupportEnergyKcal -= ls.DailyNeedKcal;
                    emp.ConsecutiveNoFoodDays = 0;
                    emp.HungerValue = 100;
                    foodMet = true;
                    fedCount++;
                }
                else
                {
                    float ratio = (dispenserPowered && ls.DailyNeedKcal > 0) ? Mathf.Clamp01(save.LifeSupportEnergyKcal / ls.DailyNeedKcal) : 0f;
                    if (dispenserPowered) save.LifeSupportEnergyKcal = 0f;
                    emp.ConsecutiveNoFoodDays++;
                    int drop = Mathf.RoundToInt(ls.HungerDropPerUnfedDay * (1f - ratio));
                    emp.HungerValue = Mathf.Clamp(emp.HungerValue - Math.Max(1, drop), 0, 100);
                    foodMet = false;
                }

                // 3. 饮水贪婪分配（精确原版 mL，需发放机通电才可投放；L1-3 逐批次追踪纯度并判身体不适）
                bool waterMet;
                if (dispenserPowered && save.LifeSupportWaterMl >= ls.DailyNeedWaterMl)
                {
                    ConsumeWaterFromBuffer(save, ls.DailyNeedWaterMl, out int fedPurity);
                    emp.ConsecutiveNoWaterDays = 0;
                    emp.HydrationValue = 100;
                    waterMet = true;
                    wateredCount++;
                    ApplyWaterQualityEffect(emp, fedPurity, fromNightlyPipeline: true);
                }
                else
                {
                    float ratio = (dispenserPowered && ls.DailyNeedWaterMl > 0) ? Mathf.Clamp01((float)save.LifeSupportWaterMl / ls.DailyNeedWaterMl) : 0f;
                    if (dispenserPowered && save.LifeSupportWaterMl > 0)
                    {
                        ConsumeWaterFromBuffer(save, save.LifeSupportWaterMl, out int partialPurity);
                        ApplyWaterQualityEffect(emp, partialPurity, fromNightlyPipeline: true);
                    }
                    emp.ConsecutiveNoWaterDays++;
                    int drop = Mathf.RoundToInt(ls.HydrationDropPerUnwateredDay * (1f - ratio));
                    emp.HydrationValue = Mathf.Clamp(emp.HydrationValue - Math.Max(1, drop), 0, 100);
                    waterMet = false;
                }

                // 4. 满意度结算
                if (foodMet && waterMet && hasBed)
                {
                    emp.Satisfaction = Mathf.Clamp(emp.Satisfaction + satCfg.DailyNaturalSatRegen, 0, 100);
                }
                else
                {
                    if (!hasBed)
                    {
                        emp.Satisfaction = Mathf.Clamp(emp.Satisfaction + satCfg.NoBedDailySatPenalty, 0, 100);
                    }

                    int worstGap = Math.Max(emp.ConsecutiveNoFoodDays, emp.ConsecutiveNoWaterDays);
                    if (worstGap > 0)
                    {
                        var tiers = satCfg.StarvationDailySatPenalties;
                        int idx = Math.Min(worstGap - 1, tiers.Length - 1);
                        int penalty = tiers[Math.Max(0, idx)];
                        emp.Satisfaction = Mathf.Clamp(emp.Satisfaction + penalty, 0, satCfg.StarvationSatisfactionCap);
                    }
                }

                WildeEmployeeContainerService.RefreshVisualTier(emp);
                if (containerItem != null)
                {
                    WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(containerItem);
                }
            }

            WildeSaveRepository.MarkDirty();
            RefreshAllDispenserVisuals();

            string powerNote = dispenserPowered ? $"耗电 -{powerSpent}kJ" : "发放机未通电(停止投喂!)";
            string summary =
                $"维生结算完成（{powerNote}）：床位 {bedAssignedCount}/{(dormCap == int.MaxValue ? "∞" : dormCap.ToString())} | " +
                $"供粮 {fedCount} 人 / 供水 {wateredCount} 人 | 失眠触发 {insomniaTriggered} 人 | " +
                $"剩余 {save.LifeSupportEnergyKcal:N0} kcal / {save.LifeSupportWaterMl:N0} mL";

            string briefLine = (!dispenserPowered && livingInStoreCount > 0)
                ? WildeText.Get("wilde_brief_dispenser_unpowered")
                : string.Empty;

            if (!WildeHumanMod.Operations.WildeDailyBriefing.IsInNightlyPipeline &&
                !string.IsNullOrEmpty(briefLine) &&
                PlayerStore.HasInstance)
            {
                PlayerStore.Instance.AddNightLog($"[劳务维生] {briefLine}", "#FFAA44");
            }

            if (WildeModSettings.DebugLogEnabled)
            {
                Debug.Log($"[{ModEntry.ModDisplayName}] {summary}");
            }

            return briefLine;
        }

        /// <summary>
        /// 阶段三：次日清晨载入（清零每日护理限次、记录昨日无疲惫完整休养、疲惫 -1、刷新四档状态）
        /// </summary>
        public static void RunMorningRefresh()
        {
            var save = WildeSaveRepository.Current;
            if (save.Employees.Count == 0) return;

            var inStoreContainers = ScanInStoreLivingEmployeeContainers();

            foreach (var kv in save.Employees)
            {
                var emp = kv.Value;
                if (emp == null) continue;

                emp.CareItemsUsedToday = 0;

                if (emp.VisualTier == EmployeeVisualTier.Grey_Dead || emp.IsDeployed)
                    continue;

                emp.RestedWithoutFatigueYesterday = (emp.FatigueDaysRemaining == 0);

                if (emp.FatigueDaysRemaining > 0)
                {
                    emp.FatigueDaysRemaining--;
                    if (emp.FatigueDaysRemaining == 0)
                    {
                        emp.AntiFatigueDosesThisCycle = 0;
                    }
                }

                // L1-3：水质导致的「身体不适」每日清晨递减，归零即自然消除
                if (emp.HealthConditions != null && emp.HealthConditions.Contains(HealthConditionType.BodyDiscomfort))
                {
                    int remainDiscomfort = 0;
                    if (emp.ExtensionData != null && emp.ExtensionData.TryGetValue(WildeEmployeeKeys.WaterDiscomfortDays, out var rawDays))
                    {
                        int.TryParse(rawDays, out remainDiscomfort);
                    }
                    remainDiscomfort--;
                    if (remainDiscomfort <= 0)
                    {
                        ClearWaterDiscomfort(emp);
                    }
                    else
                    {
                        emp.ExtensionData ??= new Dictionary<string, string>();
                        emp.ExtensionData[WildeEmployeeKeys.WaterDiscomfortDays] = remainDiscomfort.ToString();
                    }
                }

                WildeEmployeeContainerService.RefreshVisualTier(emp);
                if (inStoreContainers.TryGetValue(emp.EmployeeId, out var c))
                {
                    WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(c);
                }
            }

            WildeSaveRepository.MarkDirty();
            RefreshAllDispenserVisuals();
        }
    }
}
