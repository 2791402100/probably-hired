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
    public static partial class WildeLifeSupportService
    {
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
            if (target?.identifier == WildeItemIds.AutoCareCabinet)
                return CanUpgradeCabinet(target, electronicPart);
            if (target == null || !target.IsTag(WildeItemIds.TagNutrientDispenser)) return false;
            try
            {
                if (!GeneralHelper.IsItemOwned(target)) return false;
                if (electronicPart != null && !GeneralHelper.IsItemOwned(electronicPart)) return false;
            }
            catch { }
            return GetDispenserUpgradeLevel(target) < GetMaxUpgradeLevel();
        }

        private const string TagDispenserUpgradeProgress = "WILDE_DISPENSER_UPG_PROG_INT";

        public static int GetDispenserUpgradePartsRequired(int level)
        {
            var costs = WildeBalanceConfig.Current.LifeSupport.DispenserUpgradePartsByLevel;
            if (costs == null || costs.Length == 0)
                return level <= 0 ? 3 : level == 1 ? 5 : 12;
            return Math.Max(1, costs[Mathf.Clamp(level, 0, costs.Length - 1)]);
        }

        public static int GetDispenserUpgradeProgress(GameItem dispenser)
        {
            if (dispenser == null || !dispenser.IsTag(TagDispenserUpgradeProgress)) return 0;
            return Mathf.Clamp(dispenser.GetTagReadonly(TagDispenserUpgradeProgress).GetInt(), 0,
                GetDispenserUpgradePartsRequired(GetDispenserUpgradeLevel(dispenser)) - 1);
        }

        public static bool TryUpgradeDispenser(GameItem target, GameItem electronicPart)
        {
            if (electronicPart == null || !CanUpgradeDispenser(target, electronicPart)) return false;
            if (target.identifier == WildeItemIds.AutoCareCabinet) return UpgradeCabinet(target, electronicPart);

            int level = GetDispenserUpgradeLevel(target);
            int required = GetDispenserUpgradePartsRequired(level);
            int progress = GetDispenserUpgradeProgress(target) + 1;
            long partValue = electronicPart.unitValue;
            if (electronicPart.unitCount > 1)
                electronicPart.SetAmount(electronicPart.unitCount - 1);
            else
                electronicPart.Destroy();

            bool upgraded = progress >= required;
            target.ModifyTag(TagDispenserUpgradeProgress, t => t.Enable().SetInt(upgraded ? 0 : progress), false);
            int nextLv = level + 1;
            if (upgraded)
                target.ModifyTag(TagDispenserUpgradeLevel, t => t.Enable().SetInt(nextLv), false);
            target.unitValue += partValue;

            try { AudioManager.Instance?.TryPlayOne("ratchet", "click_vintage"); } catch { }
            try { target.Validate(); } catch { }

            if (!upgraded)
            {
                string progressText = WildeText.Get("wilde_tip_dispenser_upgrade_progress", progress, required, required - progress);
                RefreshDispenserVisual(target, progressText);
                WildeToast.Show(progressText, RenderHandler.ColorPalette.LightCyan);
                return true;
            }

            BuildAndAttachDispenserWindow(target);
            int newKcal = GetMaxEnergyKcalForLevel(nextLv);
            int newWater = GetMaxWaterMlForLevel(nextLv);
            string note = WildeText.Get("wilde_ui_dispenser_expanded", nextLv, GetMaxUpgradeLevel());
            RefreshDispenserVisual(target, note);
            RefreshAllDispenserVisuals();
            WildeToast.Show(
                WildeText.Get("wilde_ui_dispenser_expanded_detail", nextLv, GetMaxUpgradeLevel(), newKcal, newWater),
                RenderHandler.ColorPalette.LightCyan
            );
            return true;
        }

        /// <summary>
        /// 供 ModItemDirectory 注册的营养膏发放机工厂（原版电源口 + 5×4 补给储料仓 + 投喂控制栏）
        /// </summary>
        public static GameItem CreateNutrientDispenserItem(ModItemDirectory dir)
        {
            var item = dir.Empty();
            item.SetSpriteAndShapeFromMod(ModEntry.ModId, "wilde_nutrient_dispenser");
            item.SetShape(new GridShapeBuilder().SetDataFill(3, 2));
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

        internal static void RestoreDispenserFootprint(GameItem item)
        {
            if (item.shape == null || item.modifiedShape == null ||
                (item.shape.width == 3 && item.shape.height == 2)) return;
            var previous = item.modifiedShape;
            var footprint = new GridShapeBuilder().SetDataFill(3, 2);
            var placement = new GridShapeBuilder(footprint).SetTransform(previous);
            if (item.parentInventory is GameGridInventory grid)
            {
                var ignored = new List<GameItem>();
                if (!grid.CheckShapePlacement(item, placement, ignored))
                {
                    // Keep the former occupied rectangle in a tightly packed inventory.
                    placement.SetOrientation(previous.orientation + 1);
                    if (!grid.CheckShapePlacement(item, placement, ignored)) return;
                }
            }
            item.modifiedShape = placement;
            item.modifiedXOrigin = 0;
            item.modifiedYOrigin = 0;
            item.SetShape(footprint);
        }

        public static bool IsAutoFeedEnabled(GameItem dispenser)
        {
            return dispenser != null && !dispenser.IsTag(TagAutoFeedDisabled);
        }

        public static void BuildAndAttachDispenserWindow(GameItem dispenserItem) => BuildDispenserWindow(dispenserItem, null);

        private static void BuildDispenserWindow(GameItem dispenserItem, int? networkLevel)
        {
            if (dispenserItem == null) return;

            if (DispenserBindings.TryGetValue(dispenserItem, out var cached) && cached != null)
            {
                ResizeDispenserHopper(dispenserItem, cached.HopperGrid);
                RefreshDispenserStatus(dispenserItem, null, networkLevel);
                return;
            }

            try
            {
                var existingRows = GraphUtils.FindAllChildrenType<MachineryPanelRow>(dispenserItem, null, null);
                if (existingRows != null && existingRows.Count > 0)
                {
                    BindExistingDispenserRow(dispenserItem, existingRows[0], networkLevel);
                    return;
                }

                // 1. 最左侧：原版标准电源插槽（仅接受电池或电流转换器）
                var slotPower = new GameSlotInventory();
                MachineHelper.SetupBatterySlot(slotPower, dispenserItem);
                var panelPower = MachineHelper.PowerPanel(slotPower);

                // 2. 中间：5×4 补给储料仓（一次囤满多日高能营养包、原版食物与水桶/水瓶）
                var (width, height) = GetDispenserHopperSize(GetDispenserUpgradeLevel(dispenserItem));
                var hopperGrid = new GameGridInventory(width, height);
                hopperGrid.mayInventoryAddItemFunc = (candidate, inv) =>
                    IsConvertibleFood(candidate) || IsWaterContainerOrDrink(candidate);
                hopperGrid.onSlotAddItemEndFunc = (it, inv, slot) => OnHopperItemInserted(dispenserItem, hopperGrid, it);
                hopperGrid.onSlotRemoveItemEndFunc = (it, inv, slot) => RefreshDispenserVisual(dispenserItem);
                var panelHopper = new MachineryPanel(WildeText.Get("wilde_ui_dispenser_panel_hopper"), hopperGrid, RoleHopper);

                // 3. 右侧：养殖投喂机同款控制与供能监控栏
                var statusText = new MachineryText(WildeText.Get("wilde_ui_dispenser_ready"), 10, HorizontalAlignmentOptions.Left, false);
                statusText.SetFillWidth(true);
                statusText.SetMinHeight(92);

                var btnToggleAuto = new MachineryButton(
                    WildeText.Get("wilde_ui_dispenser_auto_convert_on"),
                    () => ToggleAutoFeed(dispenserItem),
                    104,
                    16
                );
                btnToggleAuto.SetDescription(WildeText.Get("wilde_ui_dispenser_tip_auto_convert"));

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
                dispenserItem.onCycleEndLateSlotItemFunc = ConvertLateDispenserFood;
                window.openCallback += () => RefreshDispenserVisual(dispenserItem);
                RefreshDispenserStatus(dispenserItem, null, networkLevel);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModEntry.ModDisplayName}] 构建营养膏发放机窗口失败: {ex}");
            }
        }

        private static void BindExistingDispenserRow(GameItem dispenserItem, MachineryPanelRow row, int? networkLevel)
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
                binding.HopperGrid.onSlotAddItemEndFunc = (it, inv, slot) => OnHopperItemInserted(dispenserItem, binding.HopperGrid, it);
                binding.HopperGrid.onSlotRemoveItemEndFunc = (it, inv, slot) => RefreshDispenserVisual(dispenserItem);
            }

            if (binding.PanelControl != null)
            {
                var statusText = new MachineryText(WildeText.Get("wilde_ui_loading"), 10, HorizontalAlignmentOptions.Left, false);
                statusText.SetFillWidth(true);
                statusText.SetMinHeight(92);

                var btnToggleAuto = new MachineryButton(WildeText.Get("wilde_ui_dispenser_auto_convert_on"), () => ToggleAutoFeed(dispenserItem), 104, 16);
                btnToggleAuto.SetDescription(WildeText.Get("wilde_ui_dispenser_tip_auto_convert"));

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
            dispenserItem.onCycleEndLateSlotItemFunc = ConvertLateDispenserFood;
            ResizeDispenserHopper(dispenserItem, binding.HopperGrid);
            if (dispenserItem.contentWindow is PixelWindow window)
                window.openCallback += () => RefreshDispenserVisual(dispenserItem);
            RefreshDispenserStatus(dispenserItem, null, networkLevel);
        }

        internal static (int Width, int Height) GetDispenserHopperSize(int level)
        {
            var config = WildeBalanceConfig.Current.LifeSupport;
            int extra = Math.Max(0, level) * Math.Max(0, config.DispenserHopperCellsPerLevel);
            return (Math.Max(1, config.DispenserHopperBaseWidth) + extra,
                Math.Max(1, config.DispenserHopperBaseHeight) + extra);
        }

        private static void ResizeDispenserHopper(GameItem dispenserItem, GameGridInventory hopper)
        {
            if (hopper?.inventoryShape == null || SaveManager.IsDecoding) return;
            var (width, height) = GetDispenserHopperSize(GetDispenserUpgradeLevel(dispenserItem));
            int currentWidth = hopper.inventoryShape.width;
            int currentHeight = hopper.inventoryShape.height;
            if (width <= currentWidth && height <= currentHeight) return;

            // SetShape calls Validate. Only grow the existing grid, never expel or reposition its contents.
            hopper.SetShape(Math.Max(width, currentWidth), Math.Max(height, currentHeight));
            if (dispenserItem.contentWindow is PixelWindow openWindow && !ReferenceEquals(openWindow.handler, null))
            {
                RefreshOpenDispenserWindow(openWindow, () => openWindow.Validate());
            }
        }

        private static void ConvertLateDispenserFood(GameItem dispenserItem, GameInventory inventory, SlotMarker slot)
        {
            if (!IsAutoFeedEnabled(dispenserItem) || !GeneralHelper.IsItemOwned(dispenserItem) ||
                !DispenserBindings.TryGetValue(dispenserItem, out var binding)) return;
            if (binding == null || !HasValidPowerSource(binding.SlotPower, DailyPowerCost)) return;
            var hopper = binding.HopperGrid;
            if (hopper?.childItems == null || hopper.childItems.Count == 0) return;

            var save = WildeSaveRepository.Current;
            int capacity = GetCurrentMaxEnergyKcal(dispenserItem);
            if (save.LifeSupportEnergyKcal >= capacity) return;
            float initial = save.LifeSupportEnergyKcal;
            foreach (var item in new List<GameItem>(hopper.childItems))
            {
                if (item == null || HopperHelper.IsHopper(item) || IsLiquidContainerItem(item)) continue;
                save.LifeSupportEnergyKcal = LoadFoodIntoBuffer(item, save.LifeSupportEnergyKcal, capacity, capacity, automatic: true);
                if (save.LifeSupportEnergyKcal >= capacity) break;
            }
            if (save.LifeSupportEnergyKcal == initial) return;
            WildeSaveRepository.MarkDirty();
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

        private static readonly Dictionary<GameItem, GameGridInventory> PendingAutoConverts =
            new Dictionary<GameItem, GameGridInventory>();
        private static bool _isAutoConvertingHopper;
        private static int _autoConvertQueuedFrame = -1;

        private static void ClearPendingAutoConverts()
        {
            PendingAutoConverts.Clear();
            _isAutoConvertingHopper = false;
            _autoConvertQueuedFrame = -1;
        }

        private static void OnHopperItemInserted(GameItem dispenserItem, GameGridInventory hopper, GameItem added)
        {
            RefreshDispenserVisual(dispenserItem);
            if (_isAutoConvertingHopper || SaveManager.IsDecoding || dispenserItem == null || hopper == null) return;
            if (!IsAutoFeedEnabled(dispenserItem)) return;
            if (added == null || HopperHelper.IsHopper(added)) return;
            try
            {
                if (!GeneralHelper.IsItemOwned(dispenserItem)) return;
            }
            catch { }

            PendingAutoConverts[dispenserItem] = hopper;
            _autoConvertQueuedFrame = Time.frameCount;
            try { WildeEmployeeManualUI.EnsureInstalled(); } catch { }
        }

        internal static void PumpPendingAutoConverts()
        {
            if (PendingAutoConverts.Count == 0 || _isAutoConvertingHopper || SaveManager.IsDecoding) return;
            if (Time.frameCount <= _autoConvertQueuedFrame) return;

            var batch = new List<KeyValuePair<GameItem, GameGridInventory>>(PendingAutoConverts);
            PendingAutoConverts.Clear();
            _autoConvertQueuedFrame = -1;

            _isAutoConvertingHopper = true;
            try
            {
                bool anyConverted = false;
                for (int i = 0; i < batch.Count; i++)
                {
                    var machine = batch[i].Key;
                    var hopper = batch[i].Value;
                    if (machine == null || hopper == null) continue;
                    if (machine is GameItemElement elem && elem.IsDestroyed()) continue;
                    if (!IsAutoFeedEnabled(machine)) continue;
                    try
                    {
                        if (!GeneralHelper.IsItemOwned(machine)) continue;
                    }
                    catch { }
                    if (ConvertAllInHopper(machine, hopper, automatic: true, silentWhenNoChange: true))
                        anyConverted = true;
                }
                if (anyConverted)
                {
                    try { AudioManager.Instance?.TryPlayOne("click_vintage"); } catch { }
                }
            }
            finally
            {
                _isAutoConvertingHopper = false;
            }
        }

        private static void ToggleAutoFeed(GameItem dispenserItem)
        {
            if (dispenserItem == null) return;
            bool nextOff = IsAutoFeedEnabled(dispenserItem);
            dispenserItem.ModifyTag(TagAutoFeedDisabled, t => t.SetEnabled(nextOff), false);
            try { AudioManager.Instance?.TryPlayOne("click_vintage"); } catch { }
            if (!nextOff && DispenserBindings.TryGetValue(dispenserItem, out var binding) && binding?.HopperGrid != null)
            {
                _isAutoConvertingHopper = true;
                try
                {
                    ConvertAllInHopper(dispenserItem, binding.HopperGrid, automatic: true, silentWhenNoChange: true);
                }
                finally
                {
                    _isAutoConvertingHopper = false;
                }
            }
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

        public static void RefreshDispenserVisual(GameItem dispenserItem, string statusNote = null) =>
            RefreshDispenserStatus(dispenserItem, statusNote, null);

        private static void RefreshDispenserStatus(GameItem dispenserItem, string statusNote, int? networkLevel)
        {
            if (dispenserItem == null) return;
            try
            {
                dispenserItem.ModifyTag("machinery_drawn_power", t => { t.SetEnabled(true); t.SetInt(DailyPowerCost); }, false);
            }
            catch { }
            if (!DispenserBindings.TryGetValue(dispenserItem, out var b) || b == null) return;
            if (!(dispenserItem.contentWindow is PixelWindow openWindow) || ReferenceEquals(openWindow.handler, null)) return;

            RefreshOpenDispenserWindow(openWindow, () =>
            {
                bool autoOn = IsAutoFeedEnabled(dispenserItem);
                bool powered = HasValidPowerSource(b.SlotPower, DailyPowerCost);
                if (b.BtnToggleAuto != null && b.BtnToggleAuto.handler != null)
                {
                    b.BtnToggleAuto.SetText(autoOn
                        ? WildeText.Get("wilde_ui_dispenser_auto_convert_on")
                        : WildeText.Get("wilde_ui_dispenser_auto_convert_off"));
                }

                if (b.StatusText != null)
                {
                    var save = WildeSaveRepository.Current;
                    var ls = WildeBalanceConfig.Current.LifeSupport;
                    int lv = GetDispenserUpgradeLevel(dispenserItem);
                    int maxLv = GetMaxUpgradeLevel();
                    int level = networkLevel ?? GetEffectiveNetworkUpgradeLevel(dispenserItem);
                    int maxKcal = GetMaxEnergyKcalForLevel(level);
                    int maxWater = GetMaxWaterMlForLevel(level);
                    int inStoreCount = GetInStoreLivingEmployeeCount();
                    float dailyKcal = inStoreCount * ls.DailyNeedKcal;
                    int dailyWaterMl = inStoreCount * ls.DailyNeedWaterMl;
                    string daysKcal = dailyKcal > 0 ? WildeText.Get("wilde_manual_contract_days", (save.LifeSupportEnergyKcal / dailyKcal).ToString("0.#")) : WildeText.Get("wilde_dispenser_no_staff");
                    string daysWater = dailyWaterMl > 0 ? WildeText.Get("wilde_manual_contract_days", ((float)save.LifeSupportWaterMl / dailyWaterMl).ToString("0.#")) : WildeText.Get("wilde_dispenser_no_staff");
                    string powerLabel = powered ? WildeText.Get("wilde_dispenser_power_on", DailyPowerCost) : WildeText.Get("wilde_dispenser_power_off", DailyPowerCost);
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
                        WildeText.Get("wilde_dispenser_level_power", lv, maxLv, powerLabel) + "\n" +
                        WildeText.Get("wilde_dispenser_reserves", inStoreCount, daysKcal, daysWater) + "\n" +
                        WildeText.Get("wilde_dispenser_energy", save.LifeSupportEnergyKcal.ToString("N0"), maxKcal.ToString("N0")) + "\n" +
                        WildeText.Get("wilde_dispenser_water", save.LifeSupportWaterMl.ToString("N0"), maxWater.ToString("N0")) + purityLine + extra
                    );
                }
                b.Row?.Validate();
            });
        }

        private static void RefreshOpenDispenserWindow(PixelWindow window, Action refresh)
        {
            if (window == null) return;
            try
            {
                var render = window.handler;
                if (ReferenceEquals(render, null) || render == null || render.gameObject == null || !render.gameObject.activeInHierarchy) return;
                refresh();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] Dispenser UI refresh failed: {ex.Message}");
            }
        }

        public static void RefreshAllDispenserVisuals()
        {
            var machines = new HashSet<GameItem>(DispenserBindings.Keys);
            machines.UnionWith(FindAllStoreItemsWithTag(WildeItemIds.TagNutrientDispenser));
            int level = 0;
            foreach (var machine in machines)
                if (machine != null) level = Math.Max(level, GetDispenserUpgradeLevel(machine));
            foreach (var machine in machines)
            {
                if (machine == null) continue;
                try { BuildDispenserWindow(machine, level); }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] Could not refresh dispenser: {ex.Message}");
                }
            }
        }
    }
}
