using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using WildeHumanMod.Api;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;
using WildeHumanMod.Items;
using WildeHumanMod.Text;

namespace WildeHumanMod.UI
{
    /// <summary>
    /// L1-1 员工档案箱「装备」页（ExtraPageTab，5 个通用身体槽 + 持久耐久/一次性状态显示 + 维度档位加成预览）
    /// </summary>
    public static class WildeEquipmentPage
    {
        public static void Register(ILaborDispatchApi api)
        {
            if (api == null) return;
            api.RegisterPanelSection(new DossierSectionRegistration
            {
                OwnerModId = ModEntry.ModId,
                SectionId = "wilde_equipment",
                Anchor = DossierSlotAnchor.ExtraPageTab,
                Order = 10,
                AppliesTo = (emp, unitType) => emp != null,
                TabLabel = () => WildeText.Get("wilde_dossier_tab_equip"),
                TabTooltip = () => WildeText.Get("wilde_dossier_tab_equip_tip"),
                HasTabIndicatorDot = emp => WildeEmployeeContainerService.HasAnyEquippedItemByData(emp),
                BuildExtraPage = BuildEquipmentPage
            });
        }

        private static void BuildEquipmentPage(DossierPageContext ctx)
        {
            if (ctx?.Canvas == null || ctx.ContainerItem == null) return;

            var slots = WildeEmployeeContainerService.GetEquipmentSlots(ctx.ContainerItem);
            int equippedCount = 0;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].Slot?.childItem != null) equippedCount++;
            }

            // 1. 顶部标题条 (0, 0, 160, 11)
            var hdrBg = TreeNodeRender.Instantiate().SetParent(ctx.Canvas);
            MachineryStyle.SetFlat(hdrBg, WildeDossierPanel.ColNameBg);
            hdrBg.image.raycastTarget = false;
            MachineryStyle.Place(hdrBg, 0, 0, ctx.Width, 11);

            var hdrTxt = TreeNodeRender.InstantiateText().SetParent(ctx.Canvas);
            MachineryStyle.InitText(hdrTxt, 8, WildeDossierPanel.ColPaper, HorizontalAlignmentOptions.Left, uppercase: false);
            MachineryStyle.Place(hdrTxt, 3, 0, ctx.Width - 6, 11);
            hdrTxt.text.text = WildeText.Get("wilde_equip_header", equippedCount, slots.Length);

            // 2. 五部位 34×34 实操装备槽（第 1 行 3 槽：头/躯/臂；第 2 行 2 槽：腿/通）
            for (int i = 0; i < slots.Length; i++)
            {
                int col = i % 3;
                int row = i / 3;
                int bx = col * 54;
                int by = 14 + row * 36;

                var slotKey = slots[i].SlotKey;
                var slot = slots[i].Slot;
                string slotLabel = WildeEquipmentConfig.GetSlotDisplayName(slotKey);

                if (slot != null)
                {
                    WildeDossierPanel.MountEquipmentSlotInFrame(ctx.Canvas, bx, by, slot);
                }

                // 槽位右侧 18px 部位名 + 耐久状态
                var lblNode = TreeNodeRender.InstantiateText().SetParent(ctx.Canvas);
                MachineryStyle.InitText(lblNode, 7, WildeDossierPanel.ColInkSub, HorizontalAlignmentOptions.Left, uppercase: false);
                MachineryStyle.Place(lblNode, bx + 36, by + 2, 18, 11);
                lblNode.text.text = slotLabel;

                var item = slot?.childItem;
                string statusText = "—";
                Color statusColor = WildeDossierPanel.ColDisabled;
                if (item != null)
                {
                    if (WildeEquipmentConfig.TryGetEquipment(item.identifier, out var eqCfg) && eqCfg != null)
                    {
                        if (eqCfg.IsOneShot)
                        {
                            statusText = WildeText.Get("wilde_equip_oneshot_short");
                            statusColor = WildeDossierPanel.ColStampOrange;
                        }
                        else
                        {
                            int cur = WildeEquipmentTagService.GetItemDurability(item);
                            int max = Math.Max(1, eqCfg.MaxDurability);
                            statusText = $"{cur}/{max}";
                            statusColor = cur <= 1 ? WildeDossierPanel.ColStampRed : WildeDossierPanel.ColStampCyan;
                        }
                    }
                    else
                    {
                        statusText = item.unitCount > 0 ? $"x{item.unitCount}" : "OK";
                        statusColor = WildeDossierPanel.ColStampCyan;
                    }
                }

                var stNode = TreeNodeRender.InstantiateText().SetParent(ctx.Canvas);
                MachineryStyle.InitText(stNode, 6, statusColor, HorizontalAlignmentOptions.Left, uppercase: false);
                MachineryStyle.Place(stNode, bx + 36, by + 16, 18, 12);
                stNode.text.text = statusText;
            }

            // 3. 右下角 (108, 50, 52, 34) 当前维度档位修正汇总或操作说明
            var infoBorder = TreeNodeRender.Instantiate().SetParent(ctx.Canvas);
            MachineryStyle.SetFlat(infoBorder, WildeDossierPanel.ColPaperFold);
            infoBorder.image.raycastTarget = false;
            MachineryStyle.Place(infoBorder, 108, 50, 52, 34);

            var infoFill = TreeNodeRender.Instantiate().SetParent(infoBorder);
            MachineryStyle.SetFlat(infoFill, WildeDossierPanel.ColPaperHi);
            infoFill.image.raycastTarget = false;
            MachineryStyle.Place(infoFill, 1, 1, 50, 32);

            string summary = BuildActiveModifierSummary(ctx.Employee);
            bool hasBoost = !string.IsNullOrEmpty(summary);
            var infoTxt = TreeNodeRender.InstantiateText().SetParent(infoFill);
            MachineryStyle.InitText(
                infoTxt,
                6,
                hasBoost ? WildeDossierPanel.ColStampCyan : WildeDossierPanel.ColInkSub,
                HorizontalAlignmentOptions.Center,
                uppercase: false
            );
            MachineryStyle.Place(infoTxt, 2, 2, 46, 28);
            infoTxt.text.enableWordWrapping = true;
            infoTxt.text.text = hasBoost ? summary : WildeText.Get("wilde_equip_hint");

            string equipTip = BuildEquippedTagsTooltip(ctx.ContainerItem, ctx.Employee);
            if (!string.IsNullOrEmpty(equipTip))
            {
                WildeDossierPanel.AttachHoverTip(infoFill, 0, 0, 50, 32, equipTip);
            }

            ctx.CursorY = 86;
        }

        private static string BuildEquippedTagsTooltip(GameItem containerItem, EmployeeContainerData emp)
        {
            if (containerItem == null) return string.Empty;
            var tips = new List<string>();
            var slots = WildeEmployeeContainerService.GetEquipmentSlots(containerItem);
            for (int i = 0; i < slots.Length; i++)
            {
                var item = slots[i].Slot?.childItem;
                if (item == null || !WildeEquipmentConfig.TryGetEquipment(item.identifier, out var cfg) || cfg?.GrantTags == null)
                {
                    continue;
                }
                for (int t = 0; t < cfg.GrantTags.Count; t++)
                {
                    string tip = WildeTagPoolConfig.BuildTagTooltip(cfg.GrantTags[t]);
                    if (!string.IsNullOrEmpty(tip)) tips.Add(tip);
                }
            }

            if (emp != null)
            {
                var dimSummary = WildeEmployeeProfileService.GetActiveDimensionSummary(emp);
                for (int i = 0; i < dimSummary.Count; i++)
                {
                    if (dimSummary[i].TierShift != 0 && dimSummary[i].FinalTier != null)
                    {
                        string tip = WildeTagPoolConfig.BuildTagTooltip(dimSummary[i].FinalTier.TagId);
                        if (!string.IsNullOrEmpty(tip)) tips.Add(tip);
                    }
                }
            }

            return tips.Count > 0 ? string.Join("\n\n", tips) : string.Empty;
        }

        private static string BuildActiveModifierSummary(EmployeeContainerData emp)
        {
            if (emp == null) return string.Empty;
            var shifts = WildeEmployeeProfileService.ReadEquipmentTierModifiers(emp);
            if (shifts.Count == 0) return string.Empty;

            var lines = new List<string>(shifts.Count);
            foreach (var kv in shifts)
            {
                if (kv.Value == 0) continue;
                string dimName = WildeDimensionConfig.TryGetDimension(kv.Key, out var dim)
                    ? WildeDimensionConfig.ResolveDimensionDisplayName(dim)
                    : kv.Key;
                string sign = kv.Value > 0 ? $"+{kv.Value}" : kv.Value.ToString();
                lines.Add(WildeText.Get("wilde_equip_mod_fmt", dimName, sign));
            }
            return string.Join("\n", lines);
        }
    }
}
