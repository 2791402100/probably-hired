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

        private static HashSet<GameItem> NetworkMachines(GameItem hint)
        {
            bool live = PlayerStore.HasInstance;
            var store = live ? FindAllStoreItemsWithTag(WildeItemIds.TagNutrientDispenser) : null;
            store?.RemoveAll(item => item is GameItemElement elem && elem.IsDestroyed());
            return SelectNetworkMachines(store, hint);
        }

        // Null means no live store. An empty live store must never inherit a cached upgrade.
        private static HashSet<GameItem> SelectNetworkMachines(List<GameItem> store, GameItem hint)
        {
            var machines = new HashSet<GameItem>();
            if (store != null)
            {
                foreach (var item in store)
                    if (IsNutrientDispenserItem(item) && GeneralHelper.IsItemOwned(item)) machines.Add(item);
            }
            else
            {
                if (hint != null) machines.Add(hint);
                foreach (var pair in DispenserBindings)
                    if (pair.Value != null && IsNutrientDispenserItem(pair.Key))
                        machines.Add(pair.Key);
            }

            foreach (var key in new List<GameItem>(DispenserBindings.Keys))
                if (!machines.Contains(key))
                {
                    DispenserBindings.Remove(key);
                    PendingAutoConverts.Remove(key);
                }
            return machines;
        }

        private static int NetworkLevel(IEnumerable<GameItem> machines)
        {
            int best = 0;
            foreach (var machine in machines) best = Math.Max(best, GetDispenserUpgradeLevel(machine));
            return best;
        }

        public static int GetEffectiveNetworkUpgradeLevel(GameItem hintDispenser = null) =>
            NetworkLevel(NetworkMachines(hintDispenser));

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

        internal static bool IsNutrientDispenserItem(GameItem item) =>
            item != null && (string.Equals(item.identifier, WildeItemIds.NutrientDispenser, StringComparison.OrdinalIgnoreCase)
                || item.modifiedState?.IsTag(WildeItemIds.TagNutrientDispenser) == true
                || item.state?.IsTag(WildeItemIds.TagNutrientDispenser) == true);

        internal static void RestoreDispenserTags(GameItem item)
        {
            if (!IsNutrientDispenserItem(item) || item.state == null) return;
            // Repair both the saved state and its current view without resetting upgrade counters.
            int level = item.state.IsTag(TagDispenserUpgradeLevel) || item.modifiedState == null
                ? item.state.GetTag(TagDispenserUpgradeLevel).GetInt()
                : item.ReadTagInt(TagDispenserUpgradeLevel);
            void Restore(TagSystem tags)
            {
                if (tags == null) return;
                tags.EnableTag(WildeItemIds.TagWildeItem);
                tags.EnableTag(WildeItemIds.TagNutrientDispenser);
                if (!tags.IsTag(TagDispenserUpgradeLevel))
                    tags.GetTag(TagDispenserUpgradeLevel).Enable().SetInt(level);
                if (!tags.IsTag("machinery_drawn_power"))
                    tags.GetTag("machinery_drawn_power").Enable().SetInt(DailyPowerCost);
            }
            Restore(item.state);
            if (!ReferenceEquals(item.state, item.modifiedState)) Restore(item.modifiedState);
        }

        public static bool CanUpgradeDispenser(GameItem target, GameItem electronicPart = null)
        {
            if (IsCabinet(target))
                return CanUpgradeCabinet(target, electronicPart);
            if (!IsNutrientDispenserItem(target)) return false;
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
            if (IsCabinet(target)) return UpgradeCabinet(target, electronicPart);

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
            int newKcal = GetCurrentMaxEnergyKcal(target);
            int newWater = GetCurrentMaxWaterMl(target);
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

        private static bool CompleteDispenserBinding(DispenserUiBinding b, MachineryPanelRow row) =>
            row != null && b != null && b.Row == row && b.SlotPower != null && b.HopperGrid != null &&
            b.PanelControl != null && b.StatusText != null && row.GetPanel(RoleControl) == b.PanelControl &&
            b.SlotPower.parent == row && b.HopperGrid.parent == row &&
            row.GetStorage(0) == b.SlotPower && FindPanelGrid(row.GetPanel(RoleHopper)) == b.HopperGrid;

        // Keep entire inventories, including rotated items, slot markers and container ports.
        private static (GameSlotInventory Power, GameGridInventory Hopper) SnapshotDispenserStorage(
            GameItem machine, DispenserUiBinding cached)
        {
            GameSlotInventory power = null;
            GameGridInventory hopper = null;
            foreach (var storage in GraphUtils.FindChildrenType<GameInventory>(machine.contentWindow ?? (GraphNodeStorage)machine))
            {
                if (storage is GameSlotInventory slot)
                {
                    if (power != null && power != slot) throw new InvalidOperationException("Ambiguous dispenser power slots");
                    power = slot;
                }
                if (storage is GameGridInventory grid)
                {
                    if (hopper != null && hopper != grid) throw new InvalidOperationException("Ambiguous dispenser hoppers");
                    hopper = grid;
                }
            }
            return (power ?? cached?.SlotPower, hopper ?? cached?.HopperGrid);
        }

        private static void TransferDispenserStorage(GameInventory inventory, GraphNodeStorage owner)
        {
            if (inventory == null || inventory.parent == owner) return;
            if (inventory.parent != null) inventory.RemoveParent(inventory.parent);
            if (owner != null && !inventory.AddParent(owner))
                throw new InvalidOperationException("Dispenser inventory could not be relinked");
        }

        private static void BuildDispenserWindow(GameItem dispenserItem, int? networkLevel)
        {
            if (dispenserItem == null) return;
            RestoreDispenserTags(dispenserItem);
            var previous = dispenserItem.contentWindow;
            var row = previous?.childElement as MachineryPanelRow;
            DispenserBindings.TryGetValue(dispenserItem, out var cached);
            if (CompleteDispenserBinding(cached, row))
            {
                ResizeDispenserHopper(dispenserItem, cached.HopperGrid);
                RefreshDispenserStatus(dispenserItem, null, networkLevel);
                return;
            }

            DispenserBindings.Remove(dispenserItem);
            try
            {
                var (power, hopper) = SnapshotDispenserStorage(dispenserItem, cached);
                if (cached == null && row?.GetPanel(RoleControl) != null && power != null && hopper != null &&
                    MachineHelper.GetBatterySlot(dispenserItem) == power && FindPanelGrid(row.GetPanel(RoleHopper)) == hopper)
                {
                    BindExistingDispenserRow(dispenserItem, row, power, hopper, networkLevel);
                    return;
                }

                var (width, height) = GetDispenserHopperSize(GetDispenserUpgradeLevel(dispenserItem));
                power ??= new GameSlotInventory();
                hopper ??= new GameGridInventory(width, height);
                var powerOwner = power.parent;
                var gridOwner = hopper.parent;
                var oldPowerParent = power.handler?.parent;
                var oldGridParent = hopper.handler?.parent;
                PixelWindow replacement = null;
                try
                {
                    var powerPanel = MachineHelper.PowerPanel(power);
                    var hopperPanel = new MachineryPanel(WildeText.Get("wilde_ui_dispenser_panel_hopper"), hopper, RoleHopper);
                    var controls = new MachineryPanel(WildeText.Get("wilde_ui_dispenser_panel_control"), null, RoleControl);
                    replacement = MachineHelper.CreateMachineryWindow(true, powerPanel, hopperPanel, controls);
                    var next = (MachineryPanelRow)replacement.childElement;
                    TransferDispenserStorage(power, next);
                    TransferDispenserStorage(hopper, next);
                    dispenserItem.SetContentWindow(replacement);
                    ContainerHelper.InitContainerItemTagOnly(dispenserItem);
                    BindExistingDispenserRow(dispenserItem, next, power, hopper, networkLevel);
                }
                catch
                {
                    DispenserBindings.Remove(dispenserItem);
                    TransferDispenserStorage(power, powerOwner);
                    TransferDispenserStorage(hopper, gridOwner);
                    if (oldPowerParent != null) power.handler.SetParent(oldPowerParent);
                    if (oldGridParent != null) hopper.handler.SetParent(oldGridParent);
                    if (dispenserItem.contentWindow != previous) dispenserItem.SetContentWindow(previous);
                    throw;
                }
                previous?.Destroy();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModEntry.ModDisplayName}] Dispenser window repair failed: {ex}");
            }
        }

        private static void OnBatteryChanged(GameItem item, GameInventory inventory, SlotMarker marker)
        {
            var machine = inventory?.GetParentItem();
            if (machine != null) RefreshDispenserVisual(machine);
        }

        private static void BindBatteryEvents(GameSlotInventory slot, GameItem machine,
            Action<GameSlotInventory, GameItem> setup)
        {
            Action<GameItem, GameInventory, SlotMarker> changed = OnBatteryChanged;
            // Native setup also appends audio callbacks. Run it only on first attachment.
            if (slot.onSlotAddItemEndFunc == null ||
                Array.IndexOf(slot.onSlotAddItemEndFunc.GetInvocationList(), changed) < 0)
                setup(slot, machine);
            slot.onSlotAddItemEndFunc -= changed;
            slot.onSlotRemoveItemEndFunc -= changed;
            slot.onSlotAddItemEndFunc += changed;
            slot.onSlotRemoveItemEndFunc += changed;
        }

        private static void BindExistingDispenserRow(GameItem dispenserItem, MachineryPanelRow row,
            GameSlotInventory power, GameGridInventory hopper, int? networkLevel)
        {
            var binding = new DispenserUiBinding
            {
                Row = row, PanelControl = row.GetPanel(RoleControl), SlotPower = power, HopperGrid = hopper
            };
            if (binding.PanelControl == null || power == null || hopper == null)
                throw new InvalidOperationException("Incomplete dispenser window");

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

            if (!CompleteDispenserBinding(binding, row)) throw new InvalidOperationException("Invalid dispenser binding");
            ResizeDispenserHopper(dispenserItem, hopper);
            BindBatteryEvents(power, dispenserItem, MachineHelper.SetupBatterySlot);
            hopper.mayInventoryAddItemFunc = (candidate, inv) =>
                IsConvertibleFood(candidate) || IsWaterContainerOrDrink(candidate);
            hopper.onSlotAddItemEndFunc = (it, inv, slot) => OnHopperItemInserted(dispenserItem, hopper, it);
            hopper.onSlotRemoveItemEndFunc = (it, inv, slot) => RefreshDispenserVisual(dispenserItem);
            DispenserBindings[dispenserItem] = binding;
            dispenserItem.onCycleEndLateSlotItemFunc = ConvertLateDispenserFood;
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
            if (dispenserItem == null || !DispenserBindings.TryGetValue(dispenserItem, out var binding)) return;
            TryAutoConvert(dispenserItem, binding?.HopperGrid);
        }

        private static bool TryAutoConvert(GameItem machine, GameGridInventory hopper)
        {
            if (_isAutoConvertingHopper || SaveManager.IsDecoding || machine == null || hopper == null ||
                !IsAutoFeedEnabled(machine) || !GeneralHelper.IsItemOwned(machine)) return false;
            _isAutoConvertingHopper = true;
            try { return ConvertAllInHopper(machine, hopper, automatic: true, silentWhenNoChange: true); }
            finally { _isAutoConvertingHopper = false; }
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

        private static readonly Dictionary<GameItem, (GameGridInventory Grid, int QueuedFrame)> PendingAutoConverts = new();
        private static bool _isAutoConvertingHopper;

        private static void ClearPendingAutoConverts()
        {
            PendingAutoConverts.Clear();
            _isAutoConvertingHopper = false;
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

            QueueAutoConvert(dispenserItem, hopper, Time.frameCount);
            try { WildeEmployeeManualUI.EnsureInstalled(); } catch { }
        }

        private static void QueueAutoConvert(GameItem machine, GameGridInventory grid, int frame)
        {
            PendingAutoConverts[machine] = (grid, PendingAutoConverts.TryGetValue(machine, out var old)
                ? old.QueuedFrame : frame);
        }

        private static List<GameItem> TakeReadyMachines(int frame)
        {
            var ready = new List<GameItem>();
            foreach (var pair in PendingAutoConverts)
                if (frame > pair.Value.QueuedFrame) ready.Add(pair.Key);
            return ready;
        }

        internal static void PumpPendingAutoConverts()
        {
            if (PendingAutoConverts.Count == 0 || _isAutoConvertingHopper || SaveManager.IsDecoding) return;
            bool converted = false;
            foreach (var machine in TakeReadyMachines(Time.frameCount))
            {
                if (!PendingAutoConverts.TryGetValue(machine, out var entry)) continue;
                PendingAutoConverts.Remove(machine);
                if (machine is GameItemElement elem && elem.IsDestroyed()) continue;
                converted |= TryAutoConvert(machine, entry.Grid);
            }
            if (converted)
            {
                try { AudioManager.Instance?.TryPlayOne("click_vintage"); } catch { }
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
                TryAutoConvert(dispenserItem, binding.HopperGrid);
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
            var machines = NetworkMachines(null);
            int level = NetworkLevel(machines);
            foreach (var machine in machines)
            {
                if (machine == null) continue;
                // Outside a loaded store, existing bindings may supply capacity but there is no UI to build.
                if (!PlayerStore.HasInstance && machine.contentWindow == null) continue;
                try { BuildDispenserWindow(machine, level); }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] Could not refresh dispenser: {ex.Message}");
                }
            }
        }
    }
}
