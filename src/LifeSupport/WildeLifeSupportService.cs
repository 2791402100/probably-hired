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
    public static partial class WildeLifeSupportService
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
            ClearPendingAutoConverts();
        }

        public static bool IsConvertibleFood(GameItem item)
        {
            if (item == null || HopperHelper.IsHopper(item)) return false;
            if (item.IsTag(WildeItemIds.TagEmployeeContainer)) return false;
            if (item.IsTag(WildeItemIds.TagNutrientPack) || item.identifier == WildeItemIds.HighEnergyPack)
                return true;
            return item.ReadTagInt(FoodItemHelper.CALORIE_VALUE_TAG) > 0 ||
                item.IsTag("FOOD") || item.IsTag("PROCESSED_FOOD") || item.IsTag("TREAT");
        }

        public const string ExtKeyWaterLastBadPurity = WildeEmployeeKeys.WaterLastBadPurity;

        private static float LoadFoodIntoBuffer(GameItem item, float current, float target, float capacity, bool automatic)
        {
            if (current >= target || item == null || item.unitCount <= 0) return current;
            float calories = EstimateFoodKcal(item);
            if (calories <= 0f) return current;

            while (current < target && (!automatic || capacity - current >= calories))
            {
                bool lastUnit = item.unitCount <= 1;
                if (!WildeEmployeeContainerService.TryRemoveConsumableAfterUse(item)) break;
                current = Mathf.Min(capacity, current + calories);
                if (lastUnit) break;
            }
            return current;
        }

        private static bool ConvertAllInHopper(GameItem dispenserItem, GameGridInventory hopper, bool automatic = false, bool silentWhenNoChange = false)
        {
            if (hopper?.childItems == null || hopper.childItems.Count == 0)
            {
                if (!silentWhenNoChange)
                    RefreshDispenserVisual(dispenserItem, WildeText.Get("wilde_hopper_empty"));
                else
                    RefreshDispenserVisual(dispenserItem);
                return false;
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
                if (it == null || HopperHelper.IsHopper(it)) continue;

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
                    float previous = curKcal;
                    curKcal = LoadFoodIntoBuffer(it, curKcal, maxKcal, maxKcal, automatic: automatic);
                    addedKcal += curKcal - previous;
                    if (curKcal >= maxKcal || (automatic && maxKcal - curKcal < EstimateFoodKcal(it))) hitFoodCap = true;
                    continue;
                }

                if (IsWaterContainerOrDrink(it))
                {
                    while (save.LifeSupportWaterMl < maxWater && it != null)
                    {
                        int remainMl = Math.Max(0, maxWater - save.LifeSupportWaterMl);
                        if (remainMl <= 0) break;
                        int unitMl = GetExtractableWaterMl(it);
                        if (unitMl <= 0) break;
                        if (automatic && remainMl < unitMl)
                        {
                            hitWaterCap = true;
                            break;
                        }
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

                string capHint = (hitFoodCap || hitWaterCap) ? WildeText.Get("wilde_hopper_limit") : "";
                string note = WildeText.Get("wilde_hopper_loaded", capHint, addedKcal, addedWaterMl);
                RefreshDispenserVisual(dispenserItem, note);
                RefreshAllDispenserVisuals();

                if (WildeModSettings.DebugLogEnabled)
                {
                    Debug.Log(
                        $"[{ModEntry.ModDisplayName}] 营养膏发放机装料成功（0耗电, auto={automatic}）: +{addedKcal:N0} kcal, +{addedWaterMl:N0} mL | " +
                        $"当前池={save.LifeSupportEnergyKcal:N0}/{maxKcal:N0} kcal, {save.LifeSupportWaterMl:N0}/{maxWater:N0} mL。"
                    );
                }
                return true;
            }
            else
            {
                if (!silentWhenNoChange)
                {
                    string note = (hitFoodCap || hitWaterCap) ? WildeText.Get("wilde_hopper_full") : WildeText.Get("wilde_hopper_no_supply");
                    RefreshDispenserVisual(dispenserItem, note);
                }
                else
                {
                    RefreshDispenserVisual(dispenserItem);
                }
                return false;
            }
        }


        internal static bool HasKind(GameItem item, string tag, string id) =>
            item != null && (item.identifier == id || item.modifiedState?.IsTag(tag) == true || item.state?.IsTag(tag) == true);

        internal static void RestoreKind(GameItem item, string family, string kind)
        {
            void Repair(TagSystem tags)
            {
                if (tags == null) return;
                if (!tags.IsTag(family)) tags.EnableTag(family);
                if (kind != null && !tags.IsTag(kind)) tags.EnableTag(kind);
            }
            Repair(item.state);
            if (!ReferenceEquals(item.state, item.modifiedState)) Repair(item.modifiedState);
        }

        internal static bool IsDossier(GameItem item) =>
            HasKind(item, WildeItemIds.TagEmployeeContainer, WildeItemIds.EmployeeContainer) &&
            !string.IsNullOrWhiteSpace(WildeEmployeeContainerService.GetEmployeeId(item));

        internal static bool IsCabinet(GameItem item) =>
            HasKind(item, WildeItemIds.AutoCareCabinet, WildeItemIds.AutoCareCabinet);

        internal static bool IsColorSign(GameItem item) =>
            HasKind(item, WildeItemIds.TagColorSign, WildeItemIds.ColorSign);

        internal static bool IsEquipment(GameItem item) =>
            item.identifier is WildeItemIds.Exoskeleton or WildeItemIds.DisguiseSticker or
                WildeItemIds.PostureCorrector or WildeItemIds.HeadBeautifier or WildeItemIds.TeleprompterGoggles ||
            item.IsTag(WildeItemIds.TagEquipmentItem);

        internal static void RepairLoadedKind(GameItem item)
        {
            if (HasKind(item, WildeItemIds.TagEmployeeContainer, WildeItemIds.EmployeeContainer) && !IsDossier(item)) return;
            string kind = IsDossier(item) ? WildeItemIds.TagEmployeeContainer :
                IsColorSign(item) ? WildeItemIds.TagColorSign :
                IsCabinet(item) ? WildeItemIds.AutoCareCabinet :
                IsEquipment(item) ? WildeItemIds.TagEquipmentItem : null;
            RestoreKind(item, WildeItemIds.TagWildeItem, kind);
        }

        private static bool MatchesStoreTag(GameItem item, string tag)
        {
            if (tag == WildeItemIds.TagNutrientDispenser) return IsNutrientDispenserItem(item);
            if (tag == WildeItemIds.TagEmployeeContainer) return IsDossier(item);
            if (tag == WildeItemIds.TagColorSign) return IsColorSign(item);
            if (tag == WildeItemIds.AutoCareCabinet) return IsCabinet(item);
            if (tag == WildeItemIds.TagWildeItem)
            {
                if (HasKind(item, WildeItemIds.TagEmployeeContainer, WildeItemIds.EmployeeContainer)) return IsDossier(item);
                return item.IsTag(tag) || IsNutrientDispenserItem(item) || IsCabinet(item) || IsColorSign(item) ||
                    IsEquipment(item) || Array.IndexOf(WildeItemIds.AllModItemIds, item.identifier) >= 0;
            }
            return item.IsTag(tag);
        }

        public static List<GameItem> FindAllStoreItemsWithTag(string tag) =>
            FindStoreItems(tag, item => MatchesStoreTag(item, tag));

        internal static List<GameItem> FindStoreItems(string tag, Func<GameItem, bool> matches)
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
                            if (it != null && matches(it) && seen.Add(it))
                            {
                                result.Add(it);
                            }
                        }
                    }
                }
                catch { }

                foreach (var item in HiddenStashHelper.GetParkedItems())
                {
                    if (item != null && GeneralHelper.IsItemOwned(item) && matches(item) && seen.Add(item))
                        result.Add(item);
                }
            }

            // 针对员工容器追加极轻量的当前会话缓存兜底（避免拖拽瞬态漏检）
            if (string.Equals(tag, WildeItemIds.TagEmployeeContainer, StringComparison.OrdinalIgnoreCase))
            {
                var cachedList = WildeEmployeeContainerService.GetCachedContainers();
                for (int i = 0; i < cachedList.Count; i++)
                {
                    var cached = cachedList[i];
                    if (cached != null && cached.parentInventory != null && matches(cached) && seen.Add(cached))
                    {
                        result.Add(cached);
                    }
                }
            }

            return result;
        }

    }
}
