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
    }
}
