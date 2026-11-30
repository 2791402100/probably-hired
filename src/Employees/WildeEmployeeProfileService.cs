using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using UnityEngine;
using WildeHumanMod.Config;
using WildeHumanMod.Data;

namespace WildeHumanMod.Employees
{
    public struct EmployeeDimensionSnapshot
    {
        public DimensionConfigEntry Dimension;
        public int BaseValue;
        public int BaseTierIndex;
        public int FinalTierIndex;
        public int TierShift;
        public DimensionTierEntry FinalTier;
    }

    /// <summary>
    /// L1-R 员工基础维度生成、老档旧 Tag 迁移、装备 TierModifier Clamp 与同域保序服务：
    /// - 维度值写入 EmployeeContainerData.ExtensionData["wilde_dim_<id>"]；
    /// - 显化档位 Tag 写入 emp.Tags（经 WildeTagSortService.SortOwnTagsInPlaceMutate 保持 L1 域内确定序）；
    /// - 老存档旧 Tag（strong/enduring/polite/...）迁移为对应维度值并剥离旧 Tag，保留其余固有特质；
    /// - 外骨骼等装备的 TierModifier 通过 Clamp(T_base + Σ M_i, T_min, T_max) 无损计算实时有效档位。
    /// </summary>
    public static class WildeEmployeeProfileService
    {
        public const string DimKeyPrefix = "wilde_dim_";
        public const string ExtKeyEquipTierModifiers = "wilde_equip_tier_mods";
        public const string ExtKeyAllowedDimensionIds = "wilde_allowed_dim_ids";

        public static void InitializeAllLoadedEmployees()
        {
            var save = WildeSaveRepository.Current;
            if (save?.Employees == null || save.Employees.Count == 0) return;

            int updated = 0;
            foreach (var kv in save.Employees)
            {
                var emp = kv.Value;
                if (emp == null) continue;
                if (EnsureEmployeeProfileInitialized(emp))
                {
                    updated++;
                }
            }

            if (updated > 0 && WildeModSettings.DebugLogEnabled)
            {
                Debug.Log($"[{ModEntry.ModDisplayName}] L1 维度池初始化/迁移完成：已更新 {updated} 名员工档案。");
            }
        }

        public static bool EnsureEmployeeProfileInitialized(EmployeeContainerData emp)
        {
            if (emp == null) return false;

            emp.ExtensionData ??= new Dictionary<string, string>();
            emp.Tags ??= new List<string>();
            bool dirty = false;

            var dimCfg = WildeDimensionConfig.Current ?? WildeDimensionConfig.CreateDefault();
            var dims = dimCfg.GetAllDimensions();

            // 1. 收集并迁移 9 个旧劳务 Tag（不伤及其余特质如 tech_handy / discreet / gentle / punctual）
            var migratedTargets = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = emp.Tags.Count - 1; i >= 0; i--)
            {
                string raw = emp.Tags[i];
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string canonical = WildeTagPoolConfig.ResolveAlias(raw);
                if (dimCfg.OldTagMigration != null && dimCfg.OldTagMigration.TryGetValue(canonical, out var rule) && rule != null)
                {
                    if (WildeDimensionConfig.TryGetDimension(rule.Dimension, out var targetDim))
                    {
                        int tierIdx = WildeDimensionConfig.FindTierIndexByTierIdOrTag(targetDim, rule.Tier);
                        if (tierIdx >= 0)
                        {
                            if (!migratedTargets.TryGetValue(targetDim.DimensionId, out int existingIdx) || tierIdx > existingIdx)
                            {
                                migratedTargets[targetDim.DimensionId] = tierIdx;
                            }
                        }
                    }
                    emp.Tags.RemoveAt(i);
                    dirty = true;
                }
            }

            // 2. 为尚未写入 ExtensionData 的维度掷值（优先继承迁移档位）
            for (int i = 0; i < dims.Count; i++)
            {
                var dim = dims[i];
                if (dim == null || string.IsNullOrWhiteSpace(dim.DimensionId) || dim.Tiers.Count == 0) continue;

                string extKey = DimKeyPrefix + dim.DimensionId;
                if (emp.ExtensionData.TryGetValue(extKey, out var rawVal) &&
                    int.TryParse(rawVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out int existingVal) &&
                    existingVal >= dim.MinValue && existingVal <= dim.MaxValue)
                {
                    continue;
                }

                DimensionTierEntry chosenTier = null;
                if (migratedTargets.TryGetValue(dim.DimensionId, out int migratedIdx) &&
                    migratedIdx >= 0 && migratedIdx < dim.Tiers.Count)
                {
                    chosenTier = dim.Tiers[migratedIdx];
                }
                else
                {
                    chosenTier = RollBellCurveTier(dim);
                }

                int minV = Math.Max(dim.MinValue, chosenTier.MinInclusive);
                int maxV = Math.Max(minV, Math.Min(dim.MaxValue, chosenTier.MaxInclusive));
                int rolled = UnityEngine.Random.Range(minV, maxV + 1);
                emp.ExtensionData[extKey] = rolled.ToString(CultureInfo.InvariantCulture);
                dirty = true;
            }

            // 3. 同步档位 Tag 并执行 L1 同域保序
            if (SyncDimensionTags(emp))
            {
                dirty = true;
            }

            if (dirty)
            {
                WildeSaveRepository.MarkDirty();
            }
            return dirty;
        }

        public static bool SyncDimensionTags(EmployeeContainerData emp)
        {
            if (emp == null) return false;
            emp.ExtensionData ??= new Dictionary<string, string>();
            emp.Tags ??= new List<string>();

            var shifts = ReadEquipmentTierModifiers(emp);
            var dims = (WildeDimensionConfig.Current ?? WildeDimensionConfig.CreateDefault()).GetAllDimensions();
            var allowedDims = ReadAllowedDimensionIds(emp);

            var desiredDimTags = new List<string>(dims.Count);
            for (int i = 0; i < dims.Count; i++)
            {
                var dim = dims[i];
                if (dim == null || dim.Tiers == null || dim.Tiers.Count == 0) continue;
                if (allowedDims != null && !allowedDims.Contains(dim.DimensionId)) continue;

                int baseVal = GetRawDimensionValue(emp, dim);
                WildeDimensionConfig.GetTierForValue(dim, baseVal, out int baseTierIdx);
                int shift = shifts.TryGetValue(dim.DimensionId, out int s) ? s : 0;
                int finalTierIdx = Mathf.Clamp(baseTierIdx + shift, 0, dim.Tiers.Count - 1);

                var finalTier = dim.Tiers[finalTierIdx];
                if (finalTier != null && !string.IsNullOrWhiteSpace(finalTier.TagId))
                {
                    desiredDimTags.Add(finalTier.TagId);
                }
            }

            var desiredSet = new HashSet<string>(desiredDimTags, StringComparer.OrdinalIgnoreCase);
            bool changed = false;

            // 清除失效的 L1 维度 Tag（保留 L2/L3 与固有/装备 Tag）
            for (int i = emp.Tags.Count - 1; i >= 0; i--)
            {
                string tag = emp.Tags[i];
                if (string.IsNullOrWhiteSpace(tag))
                {
                    emp.Tags.RemoveAt(i);
                    changed = true;
                    continue;
                }
                if (IsL1DimensionTag(tag) && !desiredSet.Contains(tag))
                {
                    emp.Tags.RemoveAt(i);
                    changed = true;
                }
            }

            for (int i = 0; i < desiredDimTags.Count; i++)
            {
                string t = desiredDimTags[i];
                if (!ContainsTagIgnoreCase(emp.Tags, t))
                {
                    emp.Tags.Add(t);
                    changed = true;
                }
            }

            if (WildeTagSortService.SortOwnTagsInPlaceMutate(emp))
            {
                changed = true;
            }

            return changed;
        }

        public static List<EmployeeDimensionSnapshot> GetActiveDimensionSummary(EmployeeContainerData emp)
        {
            var result = new List<EmployeeDimensionSnapshot>();
            var dims = (WildeDimensionConfig.Current ?? WildeDimensionConfig.CreateDefault()).GetAllDimensions();
            if (emp == null || dims.Count == 0) return result;

            var shifts = ReadEquipmentTierModifiers(emp);
            var allowedDims = ReadAllowedDimensionIds(emp);
            for (int i = 0; i < dims.Count; i++)
            {
                var dim = dims[i];
                if (dim == null || dim.Tiers == null || dim.Tiers.Count == 0) continue;
                if (allowedDims != null && !allowedDims.Contains(dim.DimensionId)) continue;

                int baseVal = GetRawDimensionValue(emp, dim);
                WildeDimensionConfig.GetTierForValue(dim, baseVal, out int baseTierIdx);
                int shift = shifts.TryGetValue(dim.DimensionId, out int s) ? s : 0;
                int finalTierIdx = Mathf.Clamp(baseTierIdx + shift, 0, dim.Tiers.Count - 1);

                result.Add(new EmployeeDimensionSnapshot
                {
                    Dimension = dim,
                    BaseValue = baseVal,
                    BaseTierIndex = baseTierIdx,
                    FinalTierIndex = finalTierIdx,
                    TierShift = finalTierIdx - baseTierIdx,
                    FinalTier = dim.Tiers[finalTierIdx]
                });
            }

            return result;
        }

        private static HashSet<string> ReadAllowedDimensionIds(EmployeeContainerData emp)
        {
            if (emp?.ExtensionData == null ||
                !emp.ExtensionData.TryGetValue(ExtKeyAllowedDimensionIds, out var raw) ||
                string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] parts = raw.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string item = parts[i]?.Trim();
                if (!string.IsNullOrEmpty(item))
                {
                    set.Add(item);
                }
            }
            return set.Count > 0 ? set : null;
        }

        public static Dictionary<string, int> ReadEquipmentTierModifiers(EmployeeContainerData emp)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (emp?.ExtensionData == null) return map;
            if (!emp.ExtensionData.TryGetValue(ExtKeyEquipTierModifiers, out var raw) || string.IsNullOrWhiteSpace(raw))
            {
                return map;
            }
            try
            {
                var parsed = JsonConvert.DeserializeObject<Dictionary<string, int>>(raw);
                if (parsed != null)
                {
                    foreach (var kv in parsed)
                    {
                        if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value != 0)
                        {
                            map[kv.Key.Trim()] = kv.Value;
                        }
                    }
                }
            }
            catch { }
            return map;
        }

        private static int GetRawDimensionValue(EmployeeContainerData emp, DimensionConfigEntry dim)
        {
            if (emp?.ExtensionData != null &&
                emp.ExtensionData.TryGetValue(DimKeyPrefix + dim.DimensionId, out var raw) &&
                int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val))
            {
                return Mathf.Clamp(val, dim.MinValue, dim.MaxValue);
            }
            return Mathf.Clamp((dim.MinValue + dim.MaxValue) / 2, dim.MinValue, dim.MaxValue);
        }

        private static DimensionTierEntry RollBellCurveTier(DimensionConfigEntry dim)
        {
            float total = 0f;
            for (int i = 0; i < dim.Tiers.Count; i++)
            {
                total += Mathf.Max(0f, dim.Tiers[i]?.SpawnWeight ?? 0f);
            }
            if (total <= 0.0001f)
            {
                return dim.Tiers[UnityEngine.Random.Range(0, dim.Tiers.Count)];
            }

            float roll = UnityEngine.Random.Range(0f, total);
            float acc = 0f;
            for (int i = 0; i < dim.Tiers.Count; i++)
            {
                acc += Mathf.Max(0f, dim.Tiers[i]?.SpawnWeight ?? 0f);
                if (roll <= acc) return dim.Tiers[i];
            }
            return dim.Tiers[dim.Tiers.Count - 1];
        }

        private static bool IsL1DimensionTag(string tagId)
        {
            if (string.IsNullOrWhiteSpace(tagId)) return false;
            return WildeDimensionConfig.TryGetDimensionAndTierByTagId(tagId, out _, out _, out _, out _) ||
                   tagId.StartsWith(DimKeyPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool ContainsTagIgnoreCase(List<string> tags, string target)
        {
            for (int i = 0; i < tags.Count; i++)
            {
                if (string.Equals(tags[i], target, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
