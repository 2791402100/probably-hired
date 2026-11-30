using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

namespace WildeHumanMod.Config
{
    public class PortraitAnchorEntry
    {
        [JsonProperty("head_x")]
        public float HeadX { get; set; } = 0.5f;

        [JsonProperty("head_y")]
        public float HeadY { get; set; } = 0.25f;
    }

    /// <summary>
    /// 可选外部立绘头部锚点校准表（L1-PF，严格映射 config/wilde_portrait_anchors.json，缺省不自动生成）：
    /// - head_x / head_y 为归一化 0~1（0=左/顶）；
    /// - 先读随包内置文件（若存在），再叠加 ModData 目录（玩家/作者自定义覆盖）；
    /// - 删去文件即无缝回退默认 alpha/tight/33% 解析链。
    /// </summary>
    public class WildePortraitAnchorConfig
    {
        public const string RelativeConfigPath = "config/wilde_portrait_anchors.json";

        private static readonly Dictionary<string, PortraitAnchorEntry> ActiveAnchors =
            new Dictionary<string, PortraitAnchorEntry>(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("version")]
        public string Version { get; set; } = "1.0.0";

        [JsonProperty("anchors")]
        public Dictionary<string, PortraitAnchorEntry> Anchors { get; set; } =
            new Dictionary<string, PortraitAnchorEntry>(StringComparer.OrdinalIgnoreCase);

        public static void LoadOptional(string modId)
        {
            ActiveAnchors.Clear();
            if (string.IsNullOrWhiteSpace(modId)) return;

            MergeFromModSource(modId, fromDataFolder: false);
            MergeFromModSource(modId, fromDataFolder: true);

            if (ActiveAnchors.Count > 0 && WildeModSettings.DebugLogEnabled)
            {
                Debug.Log($"[{ModEntry.ModDisplayName}] 已加载外部立绘锚点校准表 {RelativeConfigPath}（{ActiveAnchors.Count} 项）。");
            }
        }

        public static bool TryGetAnchor(string portraitKey, string spriteName, out PortraitAnchorEntry entry)
        {
            entry = null;
            if (ActiveAnchors.Count == 0) return false;

            if (!string.IsNullOrWhiteSpace(portraitKey) &&
                ActiveAnchors.TryGetValue(portraitKey.Trim(), out entry) &&
                entry != null)
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(spriteName) &&
                ActiveAnchors.TryGetValue(spriteName.Trim(), out entry) &&
                entry != null)
            {
                return true;
            }

            return false;
        }

        private static void MergeFromModSource(string modId, bool fromDataFolder)
        {
            try
            {
                bool exists = fromDataFolder
                    ? ModHelper.ModDataFileExists(modId, RelativeConfigPath)
                    : ModHelper.ModFileExists(modId, RelativeConfigPath);
                if (!exists) return;

                string rawJson = fromDataFolder
                    ? ModHelper.ReadModDataFileText(modId, RelativeConfigPath)
                    : ModHelper.ReadModFileText(modId, RelativeConfigPath);
                if (string.IsNullOrWhiteSpace(rawJson)) return;

                var parsed = JsonConvert.DeserializeObject<WildePortraitAnchorConfig>(rawJson);
                if (parsed?.Anchors == null || parsed.Anchors.Count == 0) return;

                foreach (var kv in parsed.Anchors)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null) continue;
                    ActiveAnchors[kv.Key.Trim()] = kv.Value;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 读取可选 {RelativeConfigPath} ({(fromDataFolder ? "ModData" : "Bundle")}) 失败（已忽略）: {ex.Message}");
            }
        }
    }
}
