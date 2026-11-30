using System;
using UnityEngine;
using WildeHumanMod.Config;

namespace WildeHumanMod.Api
{
    /// <summary>
    /// 原版治安、声望、犯罪额度与时间桥接层（零反射直连官方原生静态 API，供 L1/L2/L3 统一调用）
    /// </summary>
    public static class VanillaSecurityBridge
    {
        public const string FactionLower = "FACTION_LOWER_LEVEL";
        public const string FactionBlackMarket = "FACTION_BLACK_MARKET";
        public const string FactionUpper = "FACTION_UPPER_LEVEL";
        public const string FactionSecurity = "FACTION_SECURITY";

        public static int GetCurrentDay()
        {
            try
            {
                int day = StoreStation.GetDayCounter();
                if (day > 0) return day;
            }
            catch { }

            try
            {
                return GameMaster.current?.turnManager != null ? GameMaster.current.turnManager.GetDays() : 0;
            }
            catch
            {
                return 0;
            }
        }

        public static void ModFactionReputation(string faction, int delta, bool notify = true)
        {
            if (delta == 0) return;
            try
            {
                StoreReputation.ModReputation(string.IsNullOrEmpty(faction) ? FactionLower : faction, delta, notify);
            }
            catch (Exception ex)
            {
                if (WildeModSettings.DebugLogEnabled)
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] 调整阵营声望({faction}, {delta})失败: {ex.Message}");
            }
        }

        public static void ModSecurityReputation(int delta)
        {
            if (delta == 0) return;
            try { StoreReputation.ModSecReputation(delta); }
            catch (Exception ex)
            {
                if (WildeModSettings.DebugLogEnabled)
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] 调整治安声望({delta})失败: {ex.Message}");
            }
        }

        public static void CommitCrime(string crimeType, int amount)
        {
            if (amount <= 0 || !PlayerStore.HasInstance || PlayerStore.Instance?.secData == null) return;
            try { PlayerStore.Instance.secData.CommitCrime(string.IsNullOrEmpty(crimeType) ? "FRAUD" : crimeType, amount); }
            catch (Exception ex)
            {
                if (WildeModSettings.DebugLogEnabled)
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] 写入犯罪额度({crimeType}, {amount})失败: {ex.Message}");
            }
        }

        public static void TriggerCounterContrabandSearch()
        {
            try { ContrabandHelper.SecurityCheckCounter(); }
            catch (Exception ex)
            {
                if (WildeModSettings.DebugLogEnabled)
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] 触发柜台违禁品搜查失败: {ex.Message}");
            }
        }

        public static bool IsContrabandItem(GameItem item)
        {
            if (item == null) return false;
            try { if (item.IsTag(ContrabandHelper.CONTRABAND_ITEM_TAG)) return true; }
            catch { }
            return item.IsTag("CONTRABAND") || item.IsTag(Items.WildeItemIds.TagForgeryItem);
        }

        public static void MarkAsHotStolenItem(GameItem item)
        {
            if (item == null) return;
            try
            {
                // 直连原版 StolenHelper（设置 STOLEN_TAG + STOLEN_VALUE_INT=100，支持原版治安搜查与夜间热度衰减）
                StolenHelper.SetHeat(item, 100);
            }
            catch (Exception ex)
            {
                if (WildeModSettings.DebugLogEnabled)
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] 标记 100% 热度赃物失败: {ex.Message}");
            }
        }
    }
}
