using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Api;
using WildeHumanMod.Data;

namespace WildeHumanMod.Config
{
    /// <summary>
    /// L1-R 同域 Tag 确定性排序服务（平行独立命名空间原则）：
    /// - 仅处理 OwnerModId == "wilde_human_mod" 的 L1 自有 Tag；
    /// - 子 Mod（L2/L3）注入的 Tag 与未定义临时 Tag 原位不动（由各 Mod 自身排序服务管理）；
    /// - 提取 L1 Tag 下标与值 → 按 (SortClass, SortWeight, TagId) 排序 → 原位写回。
    /// </summary>
    public static class WildeTagSortService
    {
        public static List<string> SortOwnTagsInPlace(List<string> tags)
        {
            if (tags == null) return new List<string>();
            if (tags.Count <= 1) return new List<string>(tags);

            var ownIndices = new List<int>(tags.Count);
            var ownTags = new List<string>(tags.Count);

            for (int i = 0; i < tags.Count; i++)
            {
                string t = tags[i];
                if (string.IsNullOrWhiteSpace(t)) continue;
                if (IsOwnTag(t))
                {
                    ownIndices.Add(i);
                    ownTags.Add(t);
                }
            }

            if (ownTags.Count <= 1) return new List<string>(tags);

            ownTags.Sort(CompareOwnTags);

            var result = new List<string>(tags);
            for (int i = 0; i < ownIndices.Count; i++)
            {
                result[ownIndices[i]] = ownTags[i];
            }
            return result;
        }

        public static bool SortOwnTagsInPlaceMutate(EmployeeContainerData emp)
        {
            if (emp == null || emp.Tags == null || emp.Tags.Count <= 1) return false;
            var sorted = SortOwnTagsInPlace(emp.Tags);
            bool changed = sorted.Count != emp.Tags.Count;
            if (!changed)
            {
                for (int i = 0; i < sorted.Count; i++)
                {
                    if (!string.Equals(sorted[i], emp.Tags[i], StringComparison.Ordinal))
                    {
                        changed = true;
                        break;
                    }
                }
            }
            if (changed)
            {
                emp.Tags = sorted;
            }
            return changed;
        }

        private static int CompareOwnTags(string a, string b)
        {
            var (ca, wa) = GetSortKey(a);
            var (cb, wb) = GetSortKey(b);
            if (ca != cb) return ca.CompareTo(cb);
            if (wa != wb) return wa.CompareTo(wb);
            return string.CompareOrdinal(a, b);
        }

        private static bool IsOwnTag(string tagId)
        {
            if (string.IsNullOrWhiteSpace(tagId)) return false;
            if (ModEntry.DispatchRegistry != null &&
                ModEntry.DispatchRegistry.TryGetTagDefinition(tagId, out var def) &&
                def != null)
            {
                return string.Equals(def.OwnerModId, ModEntry.ModId, StringComparison.OrdinalIgnoreCase);
            }

            return WildeDimensionConfig.TryGetDimensionAndTierByTagId(tagId, out _, out _, out _, out _) ||
                   WildeEquipmentConfig.IsEquipmentTag(tagId);
        }

        private static (int SortClass, int SortWeight) GetSortKey(string tagId)
        {
            DispatchTagDefinition def = null;
            ModEntry.DispatchRegistry?.TryGetTagDefinition(tagId, out def);
            string category = def?.Category ?? string.Empty;

            // SortClass 0：维度档位（按维度注册序 + 同维度内档位升序）
            if (string.Equals(category, WildeDimensionConfig.DimensionCategory, StringComparison.OrdinalIgnoreCase) ||
                WildeDimensionConfig.TryGetDimensionAndTierByTagId(tagId, out _, out _, out _, out _))
            {
                if (WildeDimensionConfig.TryGetDimensionAndTierByTagId(tagId, out int dimIdx, out int tierIdx, out _, out _))
                {
                    return (0, dimIdx * 100 + tierIdx);
                }
                return (0, 9999);
            }

            // SortClass 2：装备附 Tag（按装备槽位顺序）
            if (string.Equals(category, WildeEquipmentConfig.EquipmentCategory, StringComparison.OrdinalIgnoreCase) ||
                WildeEquipmentConfig.IsEquipmentTag(tagId))
            {
                return (2, WildeEquipmentConfig.GetEquipmentTagSlotOrder(tagId));
            }

            // SortClass 1：固有特质 Tag（按 PoolWeight 降序）
            float pw = def != null ? def.PoolWeight : 1.0f;
            int w = -Mathf.RoundToInt(pw * 1000f);
            return (1, w);
        }
    }
}
