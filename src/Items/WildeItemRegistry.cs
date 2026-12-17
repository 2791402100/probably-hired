using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;
using WildeHumanMod.LifeSupport;
using WildeHumanMod.Text;
using WildeHumanMod.UI;

namespace WildeHumanMod.Items
{
    /// <summary>
    /// 全套基础静态物品注册中心（挂接官方 ModHook.OnModItemDirectoryInit 与原版风格 Tooltip 渲染）：
    /// - 严格对齐原版 GameItemElement.GetTooltipBasic() 6 段分层结构：
    ///   名称/标签 -> 估价 -> 动态数值/进度条/状态（纯 RenderHandler.ColorPalette）-> shortDescription（白字）-> flavorText（灰斜体）-> 容器提示 & Mod 来源
    /// - 所有名称、shortDescription、flavorText 与动态标签走 Localization/zh.csv + en.csv（WildeText.Get）。
    /// - 双态霓虹灯牌严格对齐原版 item_sign_* 全族规范：仅 name + shortDescription，无 flavorText。
    /// </summary>
    public static class WildeItemRegistry
    {
        public static void RegisterItems(ModItemDirectory directory)
        {
            if (directory == null) return;

            // 1. 设施、员工档案箱与工具
            directory.Add(WildeItemIds.EmployeeContainer, () => WildeEmployeeContainerService.CreateEmployeeContainerShell(directory));
            directory.Add(WildeItemIds.ColorSign, () => CreateColorSign(directory));
            directory.Add(WildeItemIds.StarterStorage, () => CreateStarterStorage(directory));
            directory.Add(WildeItemIds.NutrientDispenser, () => WildeLifeSupportService.CreateNutrientDispenserItem(directory));
            directory.Add(WildeItemIds.EmployeeManual, () => CreateEmployeeManual(directory));

            // 2. 补给与耗材（L1 通用合法品）
            directory.Add(WildeItemIds.EvacBeacon, () => CreateCareEquipment(directory, false));
            directory.Add(WildeItemIds.AutoCareCabinet, () => CreateCareEquipment(directory, true));
            directory.Add(WildeItemIds.HighEnergyPack, () => CreateHighEnergyPack(directory));
            directory.Add(WildeItemIds.AntiFatigueDrug, () => CreateAntiFatigueDrug(directory));
            directory.Add(WildeItemIds.AntiFatigueLite, () => CreateAntiFatigueLite(directory));

            // 3. 特殊遗物与打包袋
            directory.Add(WildeItemIds.PlasticBag, () => CreatePlasticBag(directory));
            directory.Add(WildeItemIds.SanyeCloverHairpin, () => CreateSanyeCloverHairpin(directory));

            // 4. L1-1 人形装备（从 wilde_equipment.json 动态注册，含外骨骼与伪装贴纸）
            var eqList = WildeEquipmentConfig.Current?.Equipment;
            int eqCount = 0;
            if (eqList != null)
            {
                for (int i = 0; i < eqList.Count; i++)
                {
                    var eq = eqList[i];
                    if (eq == null || string.IsNullOrWhiteSpace(eq.Identifier)) continue;
                    var captured = eq;
                    directory.Add(captured.Identifier, () => CreateEquipmentItem(directory, captured));
                    eqCount++;
                }
            }

            if (WildeModSettings.DebugLogEnabled)
            {
                Debug.Log($"[{ModEntry.ModDisplayName}] 已向 ModItemDirectory 注册 {WildeItemIds.AllModItemIds.Length} 种静态物品（含 {eqCount} 件配置装备）。");
            }
        }

        /// <summary>
        /// 原版风格动态 Tooltip 渲染（仅输出动态数值、进度条、当前模式与原版色板操作提示；静态功能与风味由引擎自动渲染 shortDescription / flavorText）
        /// </summary>
        public static void AppendCustomTooltip(RichTextBuilder builder, GameItem item)
        {
            if (builder == null || item == null) return;

            if (WildeLifeSupportService.IsDossier(item))
            {
                WildeEmployeeContainerService.AppendEmployeeTooltip(builder, item);
                return;
            }

            if (WildeLifeSupportService.IsColorSign(item))
            {
                AppendColorSignTooltip(builder, item);
                builder.AddLine(Operations.WildeLaborMarket.Status, ignoreEmpty: true, RenderHandler.ColorPalette.LightCyan);
                return;
            }

            if (WildeLifeSupportService.IsCabinet(item))
            {
                builder.AddLine(WildeText.Get("wilde_tip_dispenser_level", WildeLifeSupportService.GetCabinetLevel(item), 2),
                    ignoreEmpty: true, RenderHandler.ColorPalette.LightCyan);
                return;
            }

            if (WildeLifeSupportService.IsNutrientDispenserItem(item))
            {
                AppendNutrientDispenserTooltip(builder, item);
                return;
            }

            if (item.identifier == WildeItemIds.HighEnergyPack)
            {
                builder.AddLine(WildeText.Get("wilde_tip_pack_kcal", WildeLifeSupportService.EstimateFoodKcal(item)),
                    ignoreEmpty: true, RenderHandler.ColorPalette.LightCyan);
                return;
            }

            if (item.identifier == WildeItemIds.AntiFatigueLite || item.IsTag(WildeItemIds.TagAntiFatigue) ||
                string.Equals(item.identifier, WildeItemIds.AntiFatigueDrug, StringComparison.OrdinalIgnoreCase))
            {
                var cd = WildeBalanceConfig.Current.ConsumablesAndDrugs;
                builder.AddLine(
                    WildeEmployeeContainerService.IsDilutedAntiFatigue(item)
                        ? WildeText.Get("wilde_tip_lite_effect", cd.AntiFatigueLiteSuccessChance, cd.AntiFatigueLiteReductionDays, cd.AntiFatigueMaxDosesPerCycle)
                        : WildeText.Get("wilde_tip_drug_effect", cd.AntiFatigueReductionDays, cd.AntiFatigueMaxDosesPerCycle),
                    ignoreEmpty: true,
                    RenderHandler.ColorPalette.LightCyan
                );
                return;
            }

            if (item.IsTag(WildeItemIds.TagEmployeeManual) ||
                string.Equals(item.identifier, WildeItemIds.EmployeeManual, StringComparison.OrdinalIgnoreCase))
            {
                builder.AddLine(
                    WildeText.Get("wilde_tip_manual_hint"),
                    ignoreEmpty: true,
                    RenderHandler.ColorPalette.LightBlue,
                    bold: false,
                    italic: true
                );
                return;
            }

            if (item.IsTag(WildeItemIds.TagSanyeRelic) ||
                string.Equals(item.identifier, WildeItemIds.SanyeCloverHairpin, StringComparison.OrdinalIgnoreCase))
            {
                float pct = WildeBalanceConfig.Current.SatisfactionAndDefection.SanyeRelicDefectionReduction * 100f;
                builder.AddLine(
                    WildeText.Get("wilde_tip_relic_defection", pct.ToString("0.##")),
                    ignoreEmpty: true,
                    RenderHandler.ColorPalette.LightGreen
                );
                return;
            }

            if (WildeLifeSupportService.IsEquipment(item) &&
                WildeEquipmentConfig.TryGetEquipment(item.identifier, out var eqCfg) &&
                eqCfg != null)
            {
                AppendEquipmentTooltip(builder, item, eqCfg);
            }

            // 简易过渡储藏箱与廉价塑料袋由原版 shortDescription + flavorText + ContainerHelper 自动渲染，均无需额外拼接。
        }

        private static RenderHandler.ColorPalette GetMeterColor(float ratio, RenderHandler.ColorPalette healthyColor)
        {
            if (ratio < 0.25f) return RenderHandler.ColorPalette.LightRed;
            if (ratio < 0.60f) return RenderHandler.ColorPalette.Yellow;
            return healthyColor;
        }

        /// <summary>
        /// 营养膏发放机动态区：对齐原版 MachineFeedDispenser + AnimalCage（每日耗电已由 MachineryHelper 自动渲染，不重复）
        /// </summary>
        private static void AppendNutrientDispenserTooltip(RichTextBuilder builder, GameItem dispenser)
        {
            var save = WildeSaveRepository.Current;
            int lv = WildeLifeSupportService.GetDispenserUpgradeLevel(dispenser);
            int maxLv = WildeLifeSupportService.GetMaxUpgradeLevel();
            int maxKcal = WildeLifeSupportService.GetCurrentMaxEnergyKcal(dispenser);
            int maxWater = WildeLifeSupportService.GetCurrentMaxWaterMl(dispenser);
            int curKcal = save != null ? Mathf.Clamp(Mathf.RoundToInt(save.LifeSupportEnergyKcal), 0, maxKcal) : 0;
            int curWater = save != null ? Mathf.Clamp(save.LifeSupportWaterMl, 0, maxWater) : 0;

            float kcalRatio = maxKcal > 0 ? (float)curKcal / maxKcal : 0f;
            float waterRatio = maxWater > 0 ? (float)curWater / maxWater : 0f;

            var kcalColor = GetMeterColor(kcalRatio, RenderHandler.ColorPalette.LightCyan);
            var waterColor = GetMeterColor(waterRatio, RenderHandler.ColorPalette.LightCyan);

            builder.AddLine(" ");
            builder.Add(WildeText.Get("wilde_tip_dispenser_kcal"), RenderHandler.ColorPalette.LightCyan);
            builder.AddProgressBar(kcalRatio, 10, kcalColor, RenderHandler.ColorPalette.VeryDarkCyan, null, " ");
            builder.AddLine($"({curKcal:N0}/{maxKcal:N0} kcal)", ignoreEmpty: true, kcalColor);

            builder.Add(WildeText.Get("wilde_tip_dispenser_water"), RenderHandler.ColorPalette.LightCyan);
            builder.AddProgressBar(waterRatio, 10, waterColor, RenderHandler.ColorPalette.VeryDarkCyan, null, " ");
            builder.AddLine($"({curWater:N0}/{maxWater:N0} mL)", ignoreEmpty: true, waterColor);

            if (WildeLifeSupportService.TryGetBufferHeadPurity(out int headPurity))
            {
                if (headPurity < 0)
                {
                    builder.AddLine(
                        WildeText.Get("wilde_tip_dispenser_water_purity_unknown"),
                        ignoreEmpty: true,
                        RenderHandler.ColorPalette.LightGray
                    );
                }
                else
                {
                    string waterName = WaterFeatureHelper.GetWaterDisplayName(headPurity);
                    if (string.IsNullOrEmpty(waterName))
                    {
                        waterName = WaterFeatureHelper.GUTTERFLOW_WATER_DISPLAY;
                    }
                    var pColor = headPurity < WaterFeatureHelper.RUST_WATER_PURITY
                        ? RenderHandler.ColorPalette.LightRed
                        : (headPurity < WaterFeatureHelper.BASE_WATER_PURITY
                            ? RenderHandler.ColorPalette.LightOrange
                            : RenderHandler.ColorPalette.LightCyan);
                    builder.AddLine(
                        WildeLifeSupportService.FormatDispenserWaterPurity(waterName, headPurity),
                        ignoreEmpty: true,
                        pColor
                    );
                }
            }

            builder.AddLine(
                WildeText.Get("wilde_tip_dispenser_level", lv, maxLv),
                ignoreEmpty: true,
                RenderHandler.ColorPalette.LightCyan
            );

            var (curGridW, curGridH) = WildeLifeSupportService.GetDispenserHopperSize(lv);
            builder.AddLine(
                WildeText.Get("wilde_tip_dispenser_hopper_size", curGridW, curGridH),
                ignoreEmpty: true,
                RenderHandler.ColorPalette.LightGray
            );

            bool autoOn = WildeLifeSupportService.IsAutoFeedEnabled(dispenser);
            builder.Add(WildeText.Get("wilde_tip_dispenser_auto_convert_label"), RenderHandler.ColorPalette.LightGray);
            builder.AddLine(
                WildeText.Get(autoOn ? "wilde_tip_dispenser_auto_on" : "wilde_tip_dispenser_auto_off"),
                ignoreEmpty: true,
                autoOn ? RenderHandler.ColorPalette.LightGreen : RenderHandler.ColorPalette.LightRed,
                bold: true
            );

            if (lv < maxLv)
            {
                int nextKcal = WildeLifeSupportService.GetMaxEnergyKcalForLevel(lv + 1);
                int nextWater = WildeLifeSupportService.GetMaxWaterMlForLevel(lv + 1);
                var (nextGridW, nextGridH) = WildeLifeSupportService.GetDispenserHopperSize(lv + 1);
                int progress = WildeLifeSupportService.GetDispenserUpgradeProgress(dispenser);
                int required = WildeLifeSupportService.GetDispenserUpgradePartsRequired(lv);
                builder.AddLine(
                    WildeText.Get("wilde_tip_dispenser_upgrade_progress", progress, required, required - progress),
                    ignoreEmpty: true,
                    RenderHandler.ColorPalette.LightBlue
                );
                builder.AddLine(
                    WildeText.Get("wilde_tip_dispenser_upgrade_hint", lv + 1, nextKcal.ToString("N0"), nextWater.ToString("N0")),
                    ignoreEmpty: true,
                    RenderHandler.ColorPalette.LightBlue
                );
                builder.AddLine(
                    WildeText.Get("wilde_tip_dispenser_upgrade_grid", nextGridW, nextGridH),
                    ignoreEmpty: true,
                    RenderHandler.ColorPalette.LightBlue
                );
            }
            else
            {
                builder.AddLine(
                    WildeText.Get("wilde_tip_dispenser_max_level"),
                    ignoreEmpty: true,
                    RenderHandler.ColorPalette.Cyan
                );
            }
        }

        private static GameItem CreateCareEquipment(ModItemDirectory dir, bool cabinet)
        {
            var cfg = WildeGrowthConfig.Current;
            string id = cabinet ? WildeItemIds.AutoCareCabinet : WildeItemIds.EvacBeacon;
            var item = CreateBaseItem(dir, cabinet ? WildeItemIds.AutoCareCabinet : WildeItemIds.EvacBeacon,
                WildeText.Get(id + "_name"), WildeText.Get(id + "_desc"), WildeText.Get(id + "_flavor"),
                Math.Max(1, cabinet ? cfg.CabinetPrice : cfg.BeaconPrice), cabinet ? "MACHINE" : "TOOL", id);
            int side = cabinet ? 2 : 1;
            item.SetShape(new GridShapeBuilder().SetDataFill(side, side));
            if (cabinet) WildeLifeSupportService.InitCabinet(item);
            return item;
        }

        private static GameItem CreateBaseItem(
            ModItemDirectory directory,
            string spriteKey,
            string displayName,
            string shortDescription,
            string flavorText,
            long unitValue,
            string itemType,
            params string[] extraTags)
        {
            var item = directory.Empty();
            item.SetSpriteAndShapeFromMod(ModEntry.ModId, spriteKey);
            item.name = displayName;
            item.shortDescription = shortDescription ?? string.Empty;
            item.flavorText = flavorText ?? string.Empty;
            item.unitValue = unitValue;

            if (!string.IsNullOrEmpty(itemType))
            {
                item.SetGameItemType(itemType);
            }

            item.EnableTag(WildeItemIds.TagWildeItem, true);
            ModHelper.SetSource(item, ModEntry.ModId, ModEntry.ModDisplayName);

            if (extraTags != null)
            {
                foreach (var tag in extraTags)
                {
                    if (!string.IsNullOrEmpty(tag))
                    {
                        item.EnableTag(tag, true);
                    }
                }
            }

            return item;
        }

        private static GameItem CreateColorSign(ModItemDirectory dir)
        {
            // 对齐原版 item_sign_* 全族：仅 name + shortDescription，不设 flavorText
            var item = CreateBaseItem(
                dir,
                WildeItemIds.SpriteColorSignSolicit,
                WildeText.Get("wilde_item_color_sign_name_solicit"),
                WildeText.Get("wilde_item_color_sign_desc"),
                string.Empty,
                Math.Max(1, WildeBalanceConfig.Current.ItemPrices.ColorSign),
                "MACHINE",
                WildeItemIds.TagColorSign,
                "IMPORTANT_TAG"
            );

            item.ModifyTag(WildeItemIds.TagColorSignMode, t =>
            {
                t.Enable().SetString(WildeItemIds.SignModeSolicit);
            }, false);

            BindColorSignInteractions(item);
            RefreshColorSignVisual(item);
            return item;
        }

        public static string GetColorSignMode(GameItem sign)
        {
            if (sign == null) return WildeItemIds.SignModeSolicit;
            try
            {
                string mode = sign.GetTagReadonly(WildeItemIds.TagColorSignMode)?.GetString();
                if (string.Equals(mode, WildeItemIds.SignModeRecruit, StringComparison.OrdinalIgnoreCase))
                {
                    return WildeItemIds.SignModeRecruit;
                }
            }
            catch { }
            return WildeItemIds.SignModeSolicit;
        }

        public static bool IsColorSignRecruitMode(GameItem sign)
        {
            return string.Equals(GetColorSignMode(sign), WildeItemIds.SignModeRecruit, StringComparison.OrdinalIgnoreCase);
        }

        public static void SetColorSignMode(GameItem sign, string mode)
        {
            if (sign == null) return;
            string normalized = string.Equals(mode, WildeItemIds.SignModeRecruit, StringComparison.OrdinalIgnoreCase)
                ? WildeItemIds.SignModeRecruit
                : WildeItemIds.SignModeSolicit;

            sign.ModifyTag(WildeItemIds.TagColorSignMode, t =>
            {
                t.Enable().SetString(normalized);
            }, false);

            RefreshColorSignVisual(sign);
        }

        public static void ToggleColorSignMode(GameItem sign)
        {
            if (sign == null) return;
            string nextMode = IsColorSignRecruitMode(sign)
                ? WildeItemIds.SignModeSolicit
                : WildeItemIds.SignModeRecruit;
            SetColorSignMode(sign, nextMode);
            try { AudioManager.Instance?.TryPlayOne("click_vintage"); } catch { }
        }

        public static void BindColorSignInteractions(GameItem sign)
        {
            if (sign == null) return;
            sign.mayStackItemFunc = (a, b) => false;
            sign.mayActivateSlotItemFunc = (s, inv, slot) => GeneralHelper.IsItemOwned(s);
            sign.canActivateSlotItemFunc = (s, inv, slot) => true;
            sign.onActivateSlotItemFunc = (s, inv, slot) => ToggleColorSignMode(s);
        }

        public static void RefreshColorSignVisual(GameItem sign)
        {
            if (sign == null) return;
            bool isRecruit = IsColorSignRecruitMode(sign);
            string targetSprite = isRecruit
                ? WildeItemIds.SpriteColorSignRecruit
                : WildeItemIds.SpriteColorSignSolicit;

            sign.name = WildeText.Get(isRecruit ? "wilde_item_color_sign_name_recruit" : "wilde_item_color_sign_name_solicit");
            sign.shortDescription = WildeText.Get("wilde_item_color_sign_desc");
            sign.flavorText = string.Empty;
            sign.useSpriteFromMod = true;
            RestoreColorSignFootprint(sign);
            try
            {
                sign.SetSpriteQuick(ModEntry.ModId, targetSprite);
            }
            catch
            {
                try { sign.SetSpriteAndShapeFromMod(ModEntry.ModId, targetSprite); } catch { }
            }
            try { sign.Validate(); } catch { }
        }

        private static void RestoreColorSignFootprint(GameItem item)
        {
            const int width = 2;
            const int height = 2;
            var shape = item.shape;
            bool solid = shape != null && shape.width == width && shape.height == height;
            for (int y = 0; solid && y < height; y++)
                for (int x = 0; solid && x < width; x++)
                    solid = shape.GetLocal(x, y) != 0;
            if (solid) return;

            var footprint = new GridShapeBuilder().SetDataFill(width, height);
            if (item.parentInventory is GameGridInventory grid)
            {
                var placement = new GridShapeBuilder(footprint).SetTransform(item.modifiedShape);
                if (!grid.CheckShapePlacement(item, placement, new List<GameItem>())) return;
                item.modifiedShape = placement;
                item.modifiedXOrigin = 0;
                item.modifiedYOrigin = 0;
            }
            item.SetShape(footprint);
        }

        public static bool IsColorSignInShowcase(GameItem sign) =>
            sign != null && GetActiveShowcaseColorSigns().Contains(sign);

        public static List<GameItem> GetActiveShowcaseColorSigns() =>
            GetActiveShowcaseSigns(WildeItemIds.ColorSign, WildeItemIds.TagColorSign);

        // ID-only showcase counts cannot rule out a tag-only hanging sign.
        public static List<GameItem> GetActiveShowcaseSigns(string itemId, string signTag)
        {
            var active = new List<GameItem>();
            var store = EmporiumEntry.Instance;
            if (store == null) return active;
            var seen = new HashSet<GameItem>();
            var showcase = store.showcaseElement?.childItems;
            if (showcase != null)
            {
                foreach (var item in showcase)
                {
                    if (item == null) continue;
                    if (WildeLifeSupportService.HasKind(item, signTag, itemId) && seen.Add(item)) active.Add(item);
                }
            }

            foreach (var item in store.GetAllOwnedItems())
            {
                if (item == null || !WildeLifeSupportService.HasKind(item, signTag, itemId) || item.unitCount <= 0 ||
                    !string.Equals(item.parentInventory?.identifier, "billboards.hanging.inventory", StringComparison.Ordinal) ||
                    !GeneralHelper.IsItemOwned(item)) continue;

                if (item.state?.dict != null &&
                    item.state.dict.TryGetValue("billboards.item.lighting.v1", out var lighting) &&
                    lighting != null && !lighting.valueBool) continue;

                if (seen.Add(item)) active.Add(item);
            }
            return active;
        }

        internal static List<GameItem> LoadedSigns(string itemId, string signTag)
        {
            var signs = WildeLifeSupportService.FindStoreItems(signTag,
                item => WildeLifeSupportService.HasKind(item, signTag, itemId));
            // Hanging slots can be exposed only by the owned-item query, even when switched off.
            if (PlayerStore.HasInstance && EmporiumEntry.Instance != null)
                foreach (var item in EmporiumEntry.Instance.GetAllOwnedItems())
                    if (item?.parentInventory?.identifier == "billboards.hanging.inventory" &&
                        WildeLifeSupportService.HasKind(item, signTag, itemId) &&
                        GeneralHelper.IsItemOwned(item) && !signs.Contains(item)) signs.Add(item);
            return signs;
        }

        public static void RebindAllLoadedColorSigns()
        {
            var signs = LoadedSigns(WildeItemIds.ColorSign, WildeItemIds.TagColorSign);
            for (int i = 0; i < signs.Count; i++)
            {
                var s = signs[i];
                if (s == null) continue;
                WildeLifeSupportService.RepairLoadedKind(s);
                BindColorSignInteractions(s);
                RefreshColorSignVisual(s);
            }
        }

        /// <summary>
        /// 读档/热启用时将旧存档内所有 Mod 物品的 name / shortDescription / flavorText 及原生热量标签同步对齐至新版原版标准
        /// </summary>
        public static void RefreshAllLoadedModItemDescriptions()
        {
            var allModItems = WildeLifeSupportService.FindAllStoreItemsWithTag(WildeItemIds.TagWildeItem);
            if (allModItems == null) return;

            for (int i = 0; i < allModItems.Count; i++)
            {
                var it = allModItems[i];
                if (it == null) continue;

                WildeLifeSupportService.RepairLoadedKind(it);
                RestoreEquipmentFootprint(it, it.identifier);
                var id = WildeLifeSupportService.IsCabinet(it) ? WildeItemIds.AutoCareCabinet :
                    WildeLifeSupportService.IsColorSign(it) ? WildeItemIds.ColorSign : it.identifier;
                switch (id)
                {
                    case WildeItemIds.AutoCareCabinet:
                    case WildeItemIds.EvacBeacon:
                        it.name = WildeText.Get(id + "_name");
                        it.shortDescription = WildeText.Get(id + "_desc");
                        it.flavorText = WildeText.Get(id + "_flavor");
                        if (id == WildeItemIds.AutoCareCabinet)
                        {
                            WildeLifeSupportService.ResizeCabinet(it);
                            if (string.Equals(it.spritePath, "wilde_starter_storage", StringComparison.OrdinalIgnoreCase))
                            {
                                it.useSpriteFromMod = true;
                                if (it is GameItemElement)
                                    it.SetSpriteQuick(ModEntry.ModId, WildeItemIds.AutoCareCabinet);
                                else
                                {
                                    it.spriteAtlasPath = ModEntry.ModId;
                                    it.spritePath = WildeItemIds.AutoCareCabinet;
                                }
                            }
                        }
                        break;
                    case WildeItemIds.NutrientDispenser:
                        WildeLifeSupportService.RestoreDispenserTags(it);
                        WildeLifeSupportService.RestoreDispenserFootprint(it);
                        it.name = WildeText.Get("wilde_item_nutrient_dispenser_name");
                        it.shortDescription = WildeText.Get("wilde_item_nutrient_dispenser_desc");
                        it.flavorText = WildeText.Get("wilde_item_nutrient_dispenser_flavor");
                        break;
                    case WildeItemIds.HighEnergyPack:
                        it.name = WildeText.Get("wilde_item_high_energy_pack_name");
                        it.shortDescription = WildeText.Get("wilde_item_high_energy_pack_desc");
                        it.flavorText = WildeText.Get("wilde_item_high_energy_pack_flavor");
                        NormalizeSavedNutritionPack(it);
                        break;
                    case WildeItemIds.ColorSign:
                        RefreshColorSignVisual(it);
                        break;
                    case WildeItemIds.EmployeeManual:
                        it.name = WildeText.Get("wilde_item_employee_manual_name");
                        it.shortDescription = WildeText.Get("wilde_item_employee_manual_desc");
                        it.flavorText = WildeText.Get("wilde_item_employee_manual_flavor");
                        break;
                    case WildeItemIds.EmployeeContainer:
                        it.shortDescription = WildeText.Get("wilde_item_employee_container_desc");
                        it.flavorText = WildeText.Get("wilde_item_employee_container_flavor");
                        var empData = WildeEmployeeContainerService.GetEmployeeData(it);
                        if (empData == null)
                        {
                            it.name = WildeText.Get("wilde_item_employee_container_unbound");
                        }
                        WildeEmployeeContainerService.SyncEmployeeRaceTypeAndTag(it, empData);
                        break;
                    case WildeItemIds.AntiFatigueDrug:
                        it.name = WildeText.Get("wilde_item_anti_fatigue_drug_name");
                        it.shortDescription = WildeText.Get("wilde_item_anti_fatigue_drug_desc");
                        it.flavorText = WildeText.Get("wilde_item_anti_fatigue_drug_flavor");
                        break;
                    case WildeItemIds.AntiFatigueLite:
                        NormalizeSavedAntiFatigueLite(it);
                        it.name = WildeText.Get("wilde_item_anti_fatigue_lite_name");
                        it.shortDescription = WildeText.Get("wilde_item_anti_fatigue_lite_desc");
                        it.flavorText = WildeText.Get("wilde_item_anti_fatigue_lite_flavor");
                        break;
                    case WildeItemIds.StarterStorage:
                        it.name = WildeText.Get("wilde_item_starter_storage_name");
                        it.shortDescription = WildeText.Get("wilde_item_starter_storage_desc");
                        it.flavorText = WildeText.Get("wilde_item_starter_storage_flavor");
                        break;
                    case WildeItemIds.PlasticBag:
                        it.name = WildeText.Get("wilde_item_plastic_bag_name");
                        it.shortDescription = WildeText.Get("wilde_item_plastic_bag_desc");
                        it.flavorText = WildeText.Get("wilde_item_plastic_bag_flavor");
                        break;
                    case WildeItemIds.SanyeCloverHairpin:
                        it.name = WildeText.Get("wilde_item_sanye_clover_hairpin_name");
                        it.shortDescription = WildeText.Get("wilde_item_sanye_clover_hairpin_desc");
                        it.flavorText = WildeText.Get("wilde_item_sanye_clover_hairpin_flavor");
                        break;
                }
            }
        }

        /// <summary>
        /// 双态霓虹灯牌动态区：严格对齐原版 BlackLampHelper.CreateBlackLampTooltip（纯 RenderHandler.ColorPalette，零硬编码 hex）
        /// </summary>
        private static void AppendColorSignTooltip(RichTextBuilder builder, GameItem sign)
        {
            bool isRecruit = IsColorSignRecruitMode(sign);
            var signs = GetActiveShowcaseColorSigns();
            bool inShowcase = signs.Contains(sign);
            var extensions = Operations.WildeClientOperationsService.GetExtensionShowcaseSigns?.Invoke();
            var modeColor = isRecruit ? RenderHandler.ColorPalette.LightBlue : RenderHandler.ColorPalette.LightRed;
            string modeLabel = WildeText.Get(isRecruit ? "wilde_tip_sign_mode_recruit" : "wilde_tip_sign_mode_solicit");

            builder.Add(modeLabel, modeColor, "", bold: true);
            builder.AddLine("");

            builder.AddLine(WildeHumanMod.Text.WildeText.Get(inShowcase ? "wilde_sign_displayed" : "wilde_sign_inactive"),
                ignoreEmpty: true, inShowcase ? RenderHandler.ColorPalette.LightGreen : RenderHandler.ColorPalette.LightOrange);
            if (inShowcase) builder.AddLine(
                Operations.WildeOrderSynergy.FormatSignOverview(signs, extensions),
                ignoreEmpty: true, RenderHandler.ColorPalette.LightCyan);

            builder.AddLine(
                WildeText.Get("wilde_tip_sign_hint"),
                ignoreEmpty: true,
                RenderHandler.ColorPalette.LightBlue,
                bold: false,
                italic: true
            );
        }

        private static GameItem CreateStarterStorage(ModItemDirectory dir)
        {
            var item = CreateBaseItem(
                dir,
                "wilde_starter_storage",
                WildeText.Get("wilde_item_starter_storage_name"),
                WildeText.Get("wilde_item_starter_storage_desc"),
                WildeText.Get("wilde_item_starter_storage_flavor"),
                Math.Max(1, WildeBalanceConfig.Current.ItemPrices.StarterStorage),
                "STORAGE"
            );

            try
            {
                var (window, inv) = DirectoryUtils.CreateInventoryWindow(6, 4, true);
                item.SetContentWindow(window);
                ContainerHelper.InitContainerItem(inv, item, null, null);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 初始化简易过渡储藏箱网格时发生警告: {ex.Message}");
            }

            return item;
        }

        private static GameItem CreateEmployeeManual(ModItemDirectory dir)
        {
            var item = CreateBaseItem(
                dir,
                "wilde_employee_manual",
                WildeText.Get("wilde_item_employee_manual_name"),
                WildeText.Get("wilde_item_employee_manual_desc"),
                WildeText.Get("wilde_item_employee_manual_flavor"),
                Math.Max(1, WildeBalanceConfig.Current.ItemPrices.EmployeeManual),
                "DOCUMENT",
                WildeItemIds.TagEmployeeManual
            );

            item.mayActivateSlotItemFunc = (it, inv, slot) => true;
            item.canActivateSlotItemFunc = (it, inv, slot) => true;
            item.onActivateSlotItemFunc = (it, inv, slot) => WildeEmployeeManualUI.Open();
            try { AudioHelper.InitPaperSheet(item); } catch { }
            return item;
        }

        private static GameItem CreateHighEnergyPack(ModItemDirectory dir)
        {
            var item = CreateBaseItem(
                dir,
                "wilde_high_energy_pack",
                WildeText.Get("wilde_item_high_energy_pack_name"),
                WildeText.Get("wilde_item_high_energy_pack_desc"),
                WildeText.Get("wilde_item_high_energy_pack_flavor"),
                Math.Max(1, WildeBalanceConfig.Current.ItemPrices.HighEnergyPack),
                null,
                WildeItemIds.TagNutrientPack
            );
            try { AudioHelper.InitFoodAudio(item); } catch { }
            return item;
        }

        internal static void NormalizeSavedAntiFatigueLite(GameItem item)
        {
            if (item == null || item.identifier != WildeItemIds.AntiFatigueLite) return;
            long price = Math.Max(1, WildeBalanceConfig.Current.ConsumablesAndDrugs.AntiFatigueLitePrice);
            if (item.unitValue == 50) item.unitValue = price;
            if (item.unitBaseValue == 50) item.unitBaseValue = price;
            if (item.backupUnitValue == 50) item.backupUnitValue = price;
        }

        internal static void NormalizeSavedNutritionPack(GameItem item)
        {
            item.RemoveGameItemType("FOOD");
            item.RemoveGameItemType("PROCESSED_FOOD");
            item.DisableTag("CANNED_FOOD_TAG");
            item.DisableTag(FoodItemHelper.CALORIE_VALUE_TAG);
            // Preserve custom prices. The decoder restores the previous default from older saves.
            long price = Math.Max(1, WildeBalanceConfig.Current.ItemPrices.HighEnergyPack);
            if (item.unitValue == 45) item.unitValue = price;
            if (item.unitBaseValue == 45) item.unitBaseValue = price;
            if (item.backupUnitValue == 45) item.backupUnitValue = price;
        }

        private static GameItem CreateAntiFatigueDrug(ModItemDirectory dir)
        {
            var item = CreateBaseItem(
                dir,
                "wilde_anti_fatigue_drug",
                WildeText.Get("wilde_item_anti_fatigue_drug_name"),
                WildeText.Get("wilde_item_anti_fatigue_drug_desc"),
                WildeText.Get("wilde_item_anti_fatigue_drug_flavor"),
                WildeBalanceConfig.Current.ConsumablesAndDrugs.AntiFatigueDrugPrice,
                "MEDICAL",
                WildeItemIds.TagAntiFatigue
            );
            // 接通原版化学系统（8000 单位街头级咖啡因 60~80%，兼容化学扫描仪辨伪生态）
            try
            {
                ChemicalHelper.InitChemItem(item, isBlendable: true, isSoluble: true);
                ChemFinisherRecipe.SetCompositionByPurity(item, 60, 80, 8000, "caffeine");
                ChemicalProductHelper.InitChemicalProduct(item, "caffeine");
            }
            catch { }
            try { AudioHelper.InitPillBottleAudio(item); } catch { }
            return item;
        }

        private static GameItem CreateAntiFatigueLite(ModItemDirectory dir)
        {
            var item = CreateBaseItem(
                dir,
                "wilde_anti_fatigue_lite",
                WildeText.Get("wilde_item_anti_fatigue_lite_name"),
                WildeText.Get("wilde_item_anti_fatigue_lite_desc"),
                WildeText.Get("wilde_item_anti_fatigue_lite_flavor"),
                Math.Max(1, WildeBalanceConfig.Current.ConsumablesAndDrugs.AntiFatigueLitePrice),
                "MEDICAL"
            );
            try
            {
                ChemicalHelper.InitChemItem(item, isBlendable: true, isSoluble: true);
                ChemFinisherRecipe.SetCompositionByPurity(item, 30, 55, 8000, "caffeine");
                ChemicalProductHelper.InitChemicalProduct(item, "caffeine");
            }
            catch { }
            try { AudioHelper.InitPillBottleAudio(item); } catch { }
            return item;
        }

        /// <summary>
        /// 向原版化学成品机公开配方列表 ChemFinisherRecipe.chemFinisherRecipes 注册「疲惫清」配方（8000 单位干粉咖啡因，零补丁）
        /// </summary>
        public static void RegisterChemistryRecipes()
        {
            try
            {
                var list = ChemFinisherRecipe.chemFinisherRecipes;
                if (list == null) return;
                list.RemoveAll(r => r != null && string.Equals(r.identifier, WildeItemIds.AntiFatigueDrug, StringComparison.OrdinalIgnoreCase));
                list.Add(new ChemFinisherRecipe
                {
                    identifier = WildeItemIds.AntiFatigueDrug,
                    displayName = WildeText.Get("wilde_item_anti_fatigue_drug_name"),
                    requiredVolume = 8000,
                    isRequireDry = true,
                    minimumPurity = Mathf.Clamp(WildeBalanceConfig.Current.ConsumablesAndDrugs.AntiFatigueMinimumPurity, 0, 100),
                    activeIngredientId = "caffeine"
                });
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 注册疲惫清化学合成配方警告: {ex.Message}");
            }
        }

        public static void UnregisterChemistryRecipes()
        {
            try
            {
                ChemFinisherRecipe.chemFinisherRecipes?.RemoveAll(
                    r => r != null && string.Equals(r.identifier, WildeItemIds.AntiFatigueDrug, StringComparison.OrdinalIgnoreCase)
                );
            }
            catch { }
        }

        private static GameItem CreatePlasticBag(ModItemDirectory dir)
        {
            var item = CreateBaseItem(
                dir,
                "wilde_plastic_bag",
                WildeText.Get("wilde_item_plastic_bag_name"),
                WildeText.Get("wilde_item_plastic_bag_desc"),
                WildeText.Get("wilde_item_plastic_bag_flavor"),
                0,
                "STORAGE"
            );

            try
            {
                var (window, inv) = DirectoryUtils.CreateInventoryWindow(4, 4, true);
                item.SetContentWindow(window);
                ContainerHelper.InitContainerItem(inv, item, null, null);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 初始化廉价塑料袋网格时发生警告: {ex.Message}");
            }

            return item;
        }

        private static GameItem CreateSanyeCloverHairpin(ModItemDirectory dir) =>
            CreateBaseItem(
                dir,
                "wilde_sanye_clover_hairpin",
                WildeText.Get("wilde_item_sanye_clover_hairpin_name"),
                WildeText.Get("wilde_item_sanye_clover_hairpin_desc"),
                WildeText.Get("wilde_item_sanye_clover_hairpin_flavor"),
                0,
                "LUXURY_ITEM",
                WildeItemIds.TagSanyeRelic
            );

        private static GameItem CreateEquipmentItem(ModItemDirectory dir, EquipmentItemEntry cfg)
        {
            string spriteKey = string.IsNullOrWhiteSpace(cfg.SpriteKey) ? WildeItemIds.AntiFatigueLite : cfg.SpriteKey;
            string name = WildeText.HasKey(cfg.DisplayNameKey) ? WildeText.Get(cfg.DisplayNameKey) : cfg.Identifier;
            string desc = WildeText.HasKey(cfg.DescKey) ? WildeText.Get(cfg.DescKey) : string.Empty;
            string flavor = WildeText.HasKey(cfg.FlavorKey) ? WildeText.Get(cfg.FlavorKey) : string.Empty;

            var item = CreateBaseItem(
                dir,
                spriteKey,
                name,
                desc,
                flavor,
                Math.Max(1, cfg.Price),
                "TOOL",
                WildeItemIds.TagEquipmentItem
            );

            RestoreEquipmentFootprint(item, cfg.Identifier);
            WildeEquipmentTagService.SetItemDurability(item, cfg.IsOneShot ? 1 : Math.Max(1, cfg.MaxDurability));
            return item;
        }

        private static void RestoreEquipmentFootprint(GameItem item, string identifier)
        {
            int height;
            switch (identifier)
            {
                case "wilde_disguise_sticker":
                case "wilde_posture_corrector":
                case "wilde_exoskeleton":
                    height = 2;
                    break;
                case "wilde_head_beautifier":
                case "wilde_teleprompter_goggles":
                    height = 1;
                    break;
                default:
                    return;
            }

            if (item.shape == null || item.modifiedShape == null ||
                (item.shape.width == 2 && item.shape.height == height)) return;
            var footprint = new GridShapeBuilder().SetDataFill(2, height);
            var placement = new GridShapeBuilder(footprint).SetTransform(item.modifiedShape);
            if (item.parentInventory is GameGridInventory grid &&
                !grid.CheckShapePlacement(item, placement, new List<GameItem>())) return;

            item.modifiedShape = placement;
            item.modifiedXOrigin = 0;
            item.modifiedYOrigin = 0;
            item.SetShape(footprint);
        }

        private static void AppendEquipmentTooltip(RichTextBuilder builder, GameItem item, EquipmentItemEntry cfg)
        {
            string slotLabel = WildeEquipmentConfig.GetSlotDisplayName(cfg.Slot);
            builder.AddLine(
                WildeText.Get("wilde_tip_equip_slot", slotLabel),
                ignoreEmpty: true,
                RenderHandler.ColorPalette.LightCyan
            );

            if (cfg.IsOneShot)
            {
                builder.AddLine(
                    WildeText.Get("wilde_tip_equip_oneshot"),
                    ignoreEmpty: true,
                    RenderHandler.ColorPalette.Yellow
                );
            }
            else
            {
                int curDur = WildeEquipmentTagService.GetItemDurability(item);
                int maxDur = Math.Max(1, cfg.MaxDurability);
                float ratio = Mathf.Clamp01((float)curDur / maxDur);
                var col = GetMeterColor(ratio, RenderHandler.ColorPalette.LightGreen);
                builder.AddLine(
                    WildeText.Get("wilde_tip_equip_durable", curDur, maxDur),
                    ignoreEmpty: true,
                    col
                );
            }

            if (cfg.TierModifiers != null)
            {
                for (int i = 0; i < cfg.TierModifiers.Count; i++)
                {
                    var m = cfg.TierModifiers[i];
                    if (m == null || string.IsNullOrWhiteSpace(m.Dimension) || m.TierShift == 0) continue;
                    string dimName = WildeDimensionConfig.TryGetDimension(m.Dimension, out var dim)
                        ? WildeDimensionConfig.ResolveDimensionDisplayName(dim)
                        : m.Dimension;
                    string sign = m.TierShift > 0 ? $"+{m.TierShift}" : m.TierShift.ToString();
                    builder.AddLine(
                        WildeText.Get("wilde_tip_equip_mod", dimName, sign),
                        ignoreEmpty: true,
                        RenderHandler.ColorPalette.LightGreen
                    );
                }
            }

            if (cfg.GrantTags != null)
            {
                for (int i = 0; i < cfg.GrantTags.Count; i++)
                {
                    string gt = cfg.GrantTags[i];
                    if (string.IsNullOrWhiteSpace(gt)) continue;
                    string tagLabel = WildeHumanMod.Operations.WildeClientOperationsService.GetTagDisplayName(gt);
                    builder.AddLine(
                        WildeText.Get("wilde_tip_equip_grant_tag", tagLabel),
                        ignoreEmpty: true,
                        RenderHandler.ColorPalette.LightBlue
                    );
                }
            }
        }

        /// <summary>
        /// 调试验收工具：在前台一次性刷出全套 L1 Mod 静态物品供直观查看
        /// </summary>
        public static void SpawnAllDebugItemsToCounter()
        {
            int spawned = 0;
            foreach (var id in WildeItemIds.AllModItemIds)
            {
                try
                {
                    var item = ModHelper.SpawnItem(id);
                    if (item != null)
                    {
                        ModHelper.SetItemOwnerShip(item, true);
                        ModHelper.MoveItemToFrontCounter(item);
                        spawned++;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[{ModEntry.ModDisplayName}] 调试刷取物品 '{id}' 失败: {ex.Message}");
                }
            }

            Debug.Log($"[{ModEntry.ModDisplayName}] 已在前台刷出 {spawned}/{WildeItemIds.AllModItemIds.Length} 种测试物品。");
        }
    }
}
