using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Text;

namespace WildeHumanMod.Operations
{
    /// <summary>
    /// 《劳务派遣》每日运营简报聚合器与输出栏溢出兜底工具：
    /// - 收集夜间 5 步管线与子 Mod 钩子产生的关键事件，合并为一份《劳务派遣每日运营简报》推送，避免多条零散日志刷屏；
    /// - 提供 MoveItemWithOverflowFallback，确保超出容器格子的副产物/返还物自动安全送往前台临时收货区，绝不吞物品。
    /// </summary>
    public static class WildeDailyBriefing
    {
        private static readonly List<string> Entries = new List<string>();
        private static int _totalCreditsDelta;
        private static int _totalReputationDelta;
        private static bool _inNightlyPipeline;

        public static bool IsInNightlyPipeline => _inNightlyPipeline;

        public static void BeginNightlyReport()
        {
            Entries.Clear();
            _totalCreditsDelta = 0;
            _totalReputationDelta = 0;
            _inNightlyPipeline = true;
        }

        public static void AddLine(string message, int creditDelta = 0, int reputationDelta = 0)
        {
            // T2-9：日间事件（如白天辞退/没收）直接写入当日夜日志，避免被次夜 BeginNightlyReport 清空丢失
            if (!_inNightlyPipeline)
            {
                if (!string.IsNullOrWhiteSpace(message) && PlayerStore.HasInstance)
                {
                    PlayerStore.Instance.AddNightLog($"{WildeText.Get("wilde_brief_prefix")} {message}", reputationDelta < 0 ? "#683813" : "#193850");
                }
                return;
            }

            if (!string.IsNullOrWhiteSpace(message))
            {
                Entries.Add(message);
            }
            _totalCreditsDelta += creditDelta;
            _totalReputationDelta += reputationDelta;
        }

        public static string FlushToNightLog()
        {
            _inNightlyPipeline = false;
            if (Entries.Count == 0 && _totalCreditsDelta == 0 && _totalReputationDelta == 0)
            {
                return WildeText.Get("wilde_brief_daily_empty");
            }

            string creditStr = $"{(_totalCreditsDelta >= 0 ? "+" : "")}{_totalCreditsDelta}";
            string repStr = $"{(_totalReputationDelta >= 0 ? "+" : "")}{_totalReputationDelta}";
            string body = string.Join(WildeText.Get("wilde_brief_separator"), Entries);
            string full = WildeText.Get("wilde_brief_daily_header", creditStr, repStr, body);

            if (PlayerStore.HasInstance)
            {
                PlayerStore.Instance.AddNightLog(full, _totalReputationDelta < 0 ? "#683813" : "#193850");
            }

            if (Config.WildeModSettings.DebugLogEnabled)
            {
                Debug.Log($"[{ModEntry.ModDisplayName}] {full}");
            }

            Entries.Clear();
            return full;
        }

        /// <summary>
        /// 输出栏溢出兜底：优先放入目标容器/格子，若已满则安全送往前台柜台/临时收货区，绝不丢失物品
        /// </summary>
        public static void MoveItemWithOverflowFallback(GameItem item, IEnumerable<GameInventory> preferredContainers = null)
        {
            if (item == null) return;
            try
            {
                ModHelper.SetItemOwnerShip(item, true);
                if (preferredContainers != null)
                {
                    foreach (var inv in preferredContainers)
                    {
                        if (inv == null) continue;
                        if (inv is GameSlotInventory slot && slot.childItem != null) continue;
                        if (inv.mayInventoryAddItemFunc != null && !inv.mayInventoryAddItemFunc(item, inv)) continue;
                        if (inv.UncheckedAccept(item)) return;
                    }
                }

                ModHelper.MoveItemToFrontCounter(item);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 输出溢出兜底转移物品 '{item?.identifier}' 时警告: {ex.Message}");
            }
        }
    }
}
