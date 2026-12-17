using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Api;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;
using WildeHumanMod.Items;
using WildeHumanMod.Operations;
using WildeHumanMod.Text;

namespace WildeHumanMod.LifeSupport
{
    public static partial class WildeLifeSupportService
    {
        private const string CabinetLevel = "WILDE_CARE_LEVEL";
        private const string CabinetPanel = "wilde_care_inventory";

        internal static void InitCabinet(GameItem item)
        {
            item.ModifyTag(CabinetLevel, t => t.Enable().SetInt(0), true);
            var grid = new GameGridInventory(4, 3);
            var panel = new MachineryPanel(WildeText.Get("wilde_cabinet_supply"), grid, CabinetPanel);
            var window = MachineHelper.CreateMachineryWindow(true, panel);
            item.SetContentWindow(window);
            ContainerHelper.InitContainerItemTagOnly(item);
            window.openCallback += () => ResizeCabinet(item);
        }

        private static GameGridInventory CabinetGrid(GameItem item)
        {
            var rows = GraphUtils.FindAllChildrenType<MachineryPanelRow>(item, null, null);
            return rows?.Count > 0 ? FindPanelGrid(rows[0].GetPanel(CabinetPanel)) : null;
        }

        internal static int GetCabinetLevel(GameItem item) =>
            Mathf.Clamp(item.ReadTagInt(CabinetLevel), 0, 2);

        internal static void ResizeCabinet(GameItem item)
        {
            if (!IsCabinet(item) || SaveManager.IsDecoding) return;
            RepairLoadedKind(item);
            var grid = CabinetGrid(item);
            if (grid == null) return;
            GrowCabinetGrid(grid, item.ReadTagInt(CabinetLevel));
            if (item.contentWindow is PixelWindow window && !ReferenceEquals(window.handler, null))
                RefreshOpenDispenserWindow(window, () => window.Validate());
        }

        internal static void GrowCabinetGrid(GameGridInventory grid, int level)
        {
            int extra = Mathf.Clamp(level, 0, 2);
            var shape = grid?.inventoryShape;
            if (shape != null && (shape.width < 4 + extra || shape.height < 3 + extra))
                grid.SetShape(Math.Max(shape.width, 4 + extra), Math.Max(shape.height, 3 + extra));
        }

        private static bool CanUpgradeCabinet(GameItem item, GameItem part) =>
            IsCabinet(item) && GeneralHelper.IsItemOwned(item) && (part == null || GeneralHelper.IsItemOwned(part)) &&
            item.ReadTagInt(CabinetLevel) < 2 && CabinetGrid(item) != null;

        private static bool UpgradeCabinet(GameItem item, GameItem part)
        {
            int level = item.ReadTagInt(CabinetLevel) + 1;
            item.ModifyTag(CabinetLevel, t => t.Enable().SetInt(level), false);
            ResizeCabinet(item);
            WildeEmployeeContainerService.RemoveConsumableAfterUse(part);
            UI.WildeToast.Show(WildeText.Get("wilde_cabinet_expanded", level, 4 + level, 3 + level),
                RenderHandler.ColorPalette.LightCyan);
            return true;
        }

        private static bool InjurySupply(string id) => id == "bandage_item" || id == "hemostatic_bandage_item" ||
            id == "topical_bandage_item" || id == "salve" || id == "blood_bag";

        internal static bool CabinetSupply(GameItem item)
        {
            if (item == null || item.unitCount <= 0 || HopperHelper.IsHopper(item) ||
                item.IsTag("IMPORTANT_TAG") || item.IsTag("WINE_CONTAINER_TAG") ||
                item.IsTag("LUXURY_ITEM") || item.IsTag("ART") || item.IsTag("WINE") ||
                (item.itemTypes != null && (item.IsGameItemType("ART") ||
                    item.IsGameItemType("LUXURY_ITEM") || item.IsGameItemType("WINE"))) ||
                WineHelper.IsFinishedWine(item) || WildeEmployeeGrowthService.IsCultivationItem(item)) return false;
            string id = item.identifier;
            if (string.IsNullOrEmpty(id) || WildeEmployeeGrowthService.Forbidden(id) ||
                id == WildeItemIds.AntiFatigueDrug || id == WildeItemIds.AntiFatigueLite ||
                id == WildeItemIds.VanillaImmunivaxInjector || id == "immunivax" || item.IsTag("carmicheal") ||
                id == "blue_blood_bag") return false;
            return InjurySupply(id) || id == "toilet_paper" || id == WildeItemIds.VanillaToothpaste ||
                id == "soap" || ModEntry.DispatchRegistry?.IsEmployeeUsableItem(id) == true;
        }

        internal static void RunCabinets()
        {
            var cabinets = FindAllStoreItemsWithTag(WildeItemIds.AutoCareCabinet);
            if (cabinets.Count == 0) return;
            var stock = new List<GameItem>();
            foreach (var cabinet in cabinets)
            {
                if (!GeneralHelper.IsItemOwned(cabinet)) continue;
                RepairLoadedKind(cabinet);
                var grid = CabinetGrid(cabinet);
                if (grid?.childItems == null) continue;
                foreach (var item in grid.childItems)
                    if (CabinetSupply(item) && GeneralHelper.IsItemOwned(item)) stock.Add(item);
            }
            var employees = ScanInStoreLivingEmployeeContainers();
            if (employees.Count == 0) return;
            var summary = new AutoCareNightSummary();
            var treated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in employees)
            {
                if (!WildeSaveRepository.Current.Employees.TryGetValue(pair.Key, out var emp)) continue;
                CareForEmployee(emp, pair.Value, stock, treated, summary);
            }
            var lines = new List<string>();
            foreach (var entry in summary.Consumed) lines.Add($"{entry.Key} ×{entry.Value}");
            int left = 0;
            foreach (var item in stock) left += item.unitCount;
            WildeDailyBriefing.AddLine(WildeText.Get("wilde_cabinet_report", summary.TreatedEmployeeIds.Count,
                lines.Count == 0 ? WildeText.Get("wilde_tag_missing") : string.Join(" / ", lines), left));
        }

        internal static void CareForEmployee(EmployeeContainerData emp, GameItem container, List<GameItem> stock,
            HashSet<string> treated, AutoCareNightSummary summary)
        {
            if (!EmployeeUnitAvailability.CanReceiveBiologicalCare(emp) ||
                emp.IsDeployed || emp.VisualTier == EmployeeVisualTier.Grey_Dead) return;
            bool Consume(GameItem item)
            {
                if (!CabinetSupply(item) || !stock.Contains(item)) return false;
                string label = string.IsNullOrEmpty(item.name) ? item.identifier : item.name;
                bool last = item.unitCount <= 1;
                if (!WildeEmployeeContainerService.TryRemoveConsumableAfterUse(item)) return false;
                if (last) stock.Remove(item);
                summary.Consumed.TryGetValue(label, out int count);
                summary.Consumed[label] = count + 1;
                summary.TreatedEmployeeIds.Add(emp.EmployeeId);
                WildeSaveRepository.MarkDirty();
                return true;
            }

            emp.HealthConditions ??= new List<HealthConditionType>();
            var hooks = ModEntry.DispatchRegistry?.AutoCareHooks;
            bool injuryHandledByHook = false;
            if (!treated.Contains(emp.EmployeeId) && hooks != null)
            {
                foreach (var hook in hooks.ToArray())
                {
                    if (hook is not IAutoCareCabinetInjuryHook injuryHook) continue;
                    var injuryStock = stock.FindAll(i => CabinetSupply(i) && InjurySupply(i.identifier));
                    bool active = true, consumed = false, handled = false;
                    try
                    {
                        handled = injuryHook.TryTreatInjuryNightly(emp, container, injuryStock.AsReadOnly(),
                            item =>
                            {
                                if (!active || !injuryStock.Contains(item)) return;
                                active = false;
                                consumed = Consume(item);
                            }, summary);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[Wilde] Auto care injury hook failed: {e.Message}");
                    }
                    finally { active = false; }
                    if (handled || consumed)
                    {
                        treated.Add(emp.EmployeeId);
                        injuryHandledByHook = true;
                        break;
                    }
                }
            }

            if (!injuryHandledByHook && !treated.Contains(emp.EmployeeId) && (emp.HasDrugOverdoseInjury ||
                emp.HealthConditions.Contains(HealthConditionType.Injured) ||
                emp.HealthConditions.Contains(HealthConditionType.DrugOverdoseInjury) ||
                emp.HealthConditions.Contains(HealthConditionType.BodyDiscomfort)) &&
                Consume(stock.Find(i => i != null && InjurySupply(i.identifier) && CabinetSupply(i))))
            {
                treated.Add(emp.EmployeeId);
                emp.HasDrugOverdoseInjury = false;
                emp.HealthConditions.Remove(HealthConditionType.Injured);
                emp.HealthConditions.Remove(HealthConditionType.DrugOverdoseInjury);
                ClearWaterDiscomfort(emp);
            }

            if (hooks != null)
            {
                foreach (var hook in hooks.ToArray())
                {
                    var allowed = stock.FindAll(i => CabinetSupply(i) && !InjurySupply(i.identifier));
                    bool active = true;
                    try
                    {
                        hook.OnAutoCareCabinetNightly(emp, container, allowed.AsReadOnly(),
                            item => { if (active && allowed.Contains(item)) Consume(item); }, summary);
                    }
                    catch (Exception e) { Debug.LogWarning($"[Wilde] Auto care hook failed: {e.Message}"); }
                    finally { active = false; }
                }
            }

            var rules = WildeBalanceConfig.Current.SatisfactionAndDefection;
            if (emp.Satisfaction < WildeGrowthConfig.Current.CareBelow &&
                emp.CareItemsUsedToday < rules.CareItemMaxUsesPerDay &&
                Consume(stock.Find(i => i?.identifier == "toilet_paper" && CabinetSupply(i))))
            {
                emp.Satisfaction = Mathf.Clamp(emp.Satisfaction + rules.BasicCareItemSatGain, 0, 100);
                emp.CareItemsUsedToday++;
            }
        }
    }
}
