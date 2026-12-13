using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;
using WildeHumanMod.Config;

namespace WildeHumanMod.Data
{
    /// <summary>
    /// 随游戏存档严格隔离的持久化仓库（基于官方 ModHelper.GetModData / SetModData）
    /// 保证不同存档独立、读档自动回滚，且未触发玩法前零污染原版存档。
    /// </summary>
    public static class WildeSaveRepository
    {
        private const string SaveKey = "wilde_human_state_v1";

        public static WildeSaveState Current { get; private set; } = new WildeSaveState();
        public static bool IsLoaded { get; private set; }
        public static bool IsDirty { get; private set; }

        public static void MarkDirty()
        {
            IsDirty = true;
        }

        /// <summary>
        /// 读档或开新档时调用：从当前游戏存档的 ModDataStore 载入隔离状态
        /// </summary>
        public static void LoadForCurrentSave(string modId, string reason)
        {
            string rawJson = null;
            try
            {
                if (ModHelper.HasModData(modId, SaveKey))
                {
                    rawJson = ModHelper.GetModData(modId, SaveKey, null);
                    if (!string.IsNullOrWhiteSpace(rawJson))
                    {
                        var parsed = JsonConvert.DeserializeObject<WildeSaveState>(rawJson);
                        if (parsed != null)
                        {
                            parsed.EnsureCollectionsNonNull();
                            IsDirty = false;
                            MigrateLegacySaveIfNeeded(parsed);
                            Current = parsed;
                            IsLoaded = true;
                            if (WildeModSettings.DebugLogEnabled)
                            {
                                Debug.Log(
                                    $"[{ModEntry.ModDisplayName}] 存档状态已载入 ({reason}) -> " +
                                    $"已解锁={Current.IsSystemUnlocked}, 员工数={Current.Employees.Count}, 外派数={Current.Deployments.Count}"
                                );
                            }
                            return;
                        }
                    }
                }

                // 新档或未启用本玩法的原版存档：创建干净的未解锁状态，不主动写入存档
                Current = new WildeSaveState();
                IsLoaded = true;
                IsDirty = false;
                if (WildeModSettings.DebugLogEnabled)
                {
                    Debug.Log($"[{ModEntry.ModDisplayName}] 初始化全新空白存档状态 ({reason})，等待文化部人脉 1 解锁（零原版侵入）。");
                }
            }
            catch (Exception ex)
            {
                // T2-12：解析失败回退空白前，先在 ModData 目录保留损坏原文备份以供抢救
                if (!string.IsNullOrWhiteSpace(rawJson))
                {
                    try { ModHelper.WriteModDataFileText(modId, "wilde_state.corrupt.bak", rawJson); } catch { }
                }
                Current = new WildeSaveState();
                IsLoaded = true;
                IsDirty = false;
                Debug.LogError($"[{ModEntry.ModDisplayName}] 读取存档状态异常（已备份损坏原文至 wilde_state.corrupt.bak），已回退空白状态: {ex.Message}");
            }
        }

        private static void MigrateLegacySaveIfNeeded(WildeSaveState state)
        {
            if (state == null) return;
            foreach (var kv in state.Employees)
            {
                var emp = kv.Value;
                if (emp == null) continue;
                if (string.IsNullOrEmpty(emp.UnitTypeId)) emp.UnitTypeId = "human";
                if (string.IsNullOrEmpty(emp.SourceModId)) emp.SourceModId = ModEntry.ModId;
                bool suspended = Api.EmployeeUnitAvailability.IsSuspended(emp);
                if (!suspended && emp.UnitPriceMultiplier <= 0f) emp.UnitPriceMultiplier = 1.0f;
                if (!suspended && emp.EntryDailyPrice <= 0)
                {
                    emp.EntryDailyPrice = emp.AppearanceBasePrice > 0
                        ? emp.AppearanceBasePrice
                        : Math.Max(1, WildeBalanceConfig.Current.PricingAndEconomy.UnifiedHumanDailyPrice);
                    IsDirty = true;
                }
                emp.ExtensionData ??= new Dictionary<string, string>();
                emp.Tags ??= new List<string>();
                emp.HealthConditions ??= new List<HealthConditionType>();
                emp.InternalGridItems ??= new List<InternalSlotItemSnapshot>();
            }
            if (state.SchemaVersion < 2)
            {
                state.SchemaVersion = 2;
                IsDirty = true;
            }
        }

        /// <summary>
        /// 重置为新游戏状态
        /// </summary>
        public static void ResetForNewGame(string scenarioId)
        {
            Current = new WildeSaveState();
            IsLoaded = true;
            IsDirty = false;
            if (WildeModSettings.DebugLogEnabled)
            {
                Debug.Log($"[{ModEntry.ModDisplayName}] 检测到新游戏启动 (scenario={scenarioId})，已重置随档状态。");
            }
        }

        /// <summary>
        /// 将当前状态序列化写回原版存档的 ModDataStore（仅在已脏或系统已解锁时落盘）
        /// </summary>
        public static void SaveToCurrentSave(string modId, bool force = false)
        {
            if (!IsLoaded) return;
            if (!force && !IsDirty && !Current.IsSystemUnlocked) return;

            try
            {
                Current.EnsureCollectionsNonNull();
                var json = JsonConvert.SerializeObject(Current, Formatting.None);
                ModHelper.SetModData(modId, SaveKey, json);
                IsDirty = false;
                if (WildeModSettings.DebugLogEnabled)
                {
                    Debug.Log(
                        $"[{ModEntry.ModDisplayName}] 存档状态已同步至 ModDataStore " +
                        $"(员工={Current.Employees.Count}, 外派={Current.Deployments.Count}, 长度={json.Length} chars)。"
                    );
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModEntry.ModDisplayName}] 保存存档状态失败: {ex.Message}");
            }
        }
    }
}
