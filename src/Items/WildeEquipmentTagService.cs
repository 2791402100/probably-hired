using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;

namespace WildeHumanMod.Items
{
    /// <summary>
    /// L1-1 装备入槽/出槽双通道同步管线（来源追踪 + 精准剥离 + D5=B 维度 TierModifier）：
    /// - 追踪装备直接授予的 equipment_* Tag（写入 ExtensionData["wilde_equipment_tags"]）；
    /// - 汇总穿戴装备对基础维度的档位偏移（写入 ExtensionData["wilde_equip_tier_mods"]）；
    /// - 调用 WildeEmployeeProfileService.SyncDimensionTags 执行 Clamp 重算与同域 Tag 原位保序；
    /// - 管理持久型装备在 GameItem 原生 Tag 上的剩余耐久读写。
    /// </summary>
    public static class WildeEquipmentTagService
    {
        public const string ExtKeyEquipmentTags = "wilde_equipment_tags";

        public static int GetItemDurability(GameItem item)
        {
            if (item == null) return 0;
            if (!WildeEquipmentConfig.TryGetEquipment(item.identifier, out var cfg) || cfg == null)
            {
                return -1;
            }
            if (cfg.IsOneShot) return 1;

            try
            {
                var tag = item.GetTagReadonly(WildeItemIds.TagEquipmentDurability);
                if (tag != null)
                {
                    string raw = tag.GetString();
                    if (!string.IsNullOrWhiteSpace(raw) &&
                        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                    {
                        return Math.Max(0, parsed);
                    }
                }
            }
            catch { }

            return Math.Max(1, cfg.MaxDurability);
        }

        public static void SetItemDurability(GameItem item, int durability)
        {
            if (item == null) return;
            if (!WildeEquipmentConfig.TryGetEquipment(item.identifier, out var cfg) || cfg == null) return;
            int clamped = cfg.IsOneShot ? 1 : Math.Max(0, Math.Min(cfg.MaxDurability, durability));
            try
            {
                item.ModifyTag(WildeItemIds.TagEquipmentDurability, t =>
                {
                    t.SetEnabled(true);
                    t.SetString(clamped.ToString(CultureInfo.InvariantCulture));
                }, false);
            }
            catch { }
        }

        public static bool SyncEquipmentTags(EmployeeContainerData emp, GameItem containerItem)
        {
            if (emp == null) return false;
            emp.ExtensionData ??= new Dictionary<string, string>();
            emp.Tags ??= new List<string>();

            bool changed = false;

            // 1. 精准剥离此前由 L1 装备注入的 Tag
            var prevTags = ReadTrackedEquipTags(emp);
            if (prevTags.Count > 0)
            {
                var prevSet = new HashSet<string>(prevTags, StringComparer.OrdinalIgnoreCase);
                for (int i = emp.Tags.Count - 1; i >= 0; i--)
                {
                    if (prevSet.Contains(emp.Tags[i]))
                    {
                        emp.Tags.RemoveAt(i);
                        changed = true;
                    }
                }
            }

            // 2. 扫描当前在槽装备（容器存在时扫实槽；容器未挂在台面如归还交接空槽时自动清零回退基础档位）
            var desiredTags = new List<string>();
            var desiredTagSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var desiredTierShifts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            if (containerItem != null)
            {
                var eqSlots = WildeEmployeeContainerService.GetEquipmentSlots(containerItem);
                for (int s = 0; s < eqSlots.Length; s++)
                {
                    var slot = eqSlots[s].Slot;
                    var item = slot?.childItem;
                    if (item == null || string.IsNullOrWhiteSpace(item.identifier)) continue;
                    if (!WildeEquipmentConfig.TryGetEquipment(item.identifier, out var eqCfg) || eqCfg == null) continue;

                    // 2a. 装备附 Tag
                    if (eqCfg.GrantTags != null)
                    {
                        for (int t = 0; t < eqCfg.GrantTags.Count; t++)
                        {
                            string gt = eqCfg.GrantTags[t];
                            if (!string.IsNullOrWhiteSpace(gt) && desiredTagSet.Add(gt))
                            {
                                desiredTags.Add(gt);
                            }
                        }
                    }

                    // 2b. D5=B 维度档位修正（合并 equip 自身 tier_modifiers 与 dimensions.json equipment_tier_modifiers，按同维度去重累加）
                    var appliedDimsForItem = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (eqCfg.TierModifiers != null)
                    {
                        for (int m = 0; m < eqCfg.TierModifiers.Count; m++)
                        {
                            var mod = eqCfg.TierModifiers[m];
                            if (mod == null || string.IsNullOrWhiteSpace(mod.Dimension) || mod.TierShift == 0) continue;
                            if (appliedDimsForItem.Add(mod.Dimension))
                            {
                                AddShift(desiredTierShifts, mod.Dimension, mod.TierShift);
                            }
                        }
                    }

                    var dimRule = WildeDimensionConfig.GetEquipmentTierModifier(item.identifier);
                    if (dimRule != null && !string.IsNullOrWhiteSpace(dimRule.Dimension) && dimRule.TierShift != 0)
                    {
                        if (appliedDimsForItem.Add(dimRule.Dimension))
                        {
                            AddShift(desiredTierShifts, dimRule.Dimension, dimRule.TierShift);
                        }
                    }
                }
            }

            // 3. 写入新装备 Tag 与序列化追踪状态
            for (int i = 0; i < desiredTags.Count; i++)
            {
                string tag = desiredTags[i];
                if (!ContainsIgnoreCase(emp.Tags, tag))
                {
                    emp.Tags.Add(tag);
                    changed = true;
                }
            }

            string newTagsJson = desiredTags.Count > 0 ? JsonConvert.SerializeObject(desiredTags) : string.Empty;
            string oldTagsJson = emp.ExtensionData.TryGetValue(ExtKeyEquipmentTags, out var ot) ? (ot ?? string.Empty) : string.Empty;
            if (!string.Equals(newTagsJson, oldTagsJson, StringComparison.Ordinal))
            {
                if (string.IsNullOrEmpty(newTagsJson)) emp.ExtensionData.Remove(ExtKeyEquipmentTags);
                else emp.ExtensionData[ExtKeyEquipmentTags] = newTagsJson;
                changed = true;
            }

            string newModsJson = desiredTierShifts.Count > 0 ? JsonConvert.SerializeObject(desiredTierShifts) : string.Empty;
            string oldModsJson = emp.ExtensionData.TryGetValue(WildeEmployeeProfileService.ExtKeyEquipTierModifiers, out var om) ? (om ?? string.Empty) : string.Empty;
            if (!string.Equals(newModsJson, oldModsJson, StringComparison.Ordinal))
            {
                if (string.IsNullOrEmpty(newModsJson)) emp.ExtensionData.Remove(WildeEmployeeProfileService.ExtKeyEquipTierModifiers);
                else emp.ExtensionData[WildeEmployeeProfileService.ExtKeyEquipTierModifiers] = newModsJson;
                changed = true;
            }

            // 4. 按最新 TierModifier 重算维度 Clamp 档位并执行 L1 同域保序
            if (WildeEmployeeProfileService.SyncDimensionTags(emp))
            {
                changed = true;
            }

            if (changed)
            {
                WildeSaveRepository.MarkDirty();
            }

            return changed;
        }

        private static List<string> ReadTrackedEquipTags(EmployeeContainerData emp)
        {
            if (emp?.ExtensionData == null) return new List<string>();
            if (!emp.ExtensionData.TryGetValue(ExtKeyEquipmentTags, out var raw) || string.IsNullOrWhiteSpace(raw))
            {
                return new List<string>();
            }
            try
            {
                return JsonConvert.DeserializeObject<List<string>>(raw) ?? new List<string>();
            }
            catch
            {
                return new List<string>();
            }
        }

        private static void AddShift(Dictionary<string, int> map, string dimensionId, int shift)
        {
            string key = dimensionId.Trim();
            map.TryGetValue(key, out int cur);
            map[key] = cur + shift;
        }

        private static bool ContainsIgnoreCase(List<string> list, string target)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], target, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
