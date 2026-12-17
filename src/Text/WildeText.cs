using System;
using System.Collections.Generic;
using UnityEngine;

namespace WildeHumanMod.Text
{
    /// <summary>
    /// 《劳务派遣》官方 CSV 本地化薄包装层（零权限零反射，兼容 L1 本体与 L2/L3 子 Mod 跨 Mod 键隔离）：
    /// - 走官方 ModHelper.GetLocalized(modId, key, args) 链路；
    /// - 内置 zh-Hans / zh-Hant -> zh 三行防御兜底；
    /// - 提供 Pick(prefix, count, args) 高频台词随机变体；
    /// - 提供 ResolveEntry 支持 "key:xxx" 键引用与 JSON 纯文本字面量双轨兼容；
    /// - 提供 BuildMultiSentenceDialogue 将 "|" 分隔的多句文本组装为原版 NextDialogue 链。
    /// </summary>
    public static class WildeText
    {
        public const string KeyPrefix = "key:";

        public static string Get(string key, params object[] args)
        {
            return GetForMod(ModEntry.ModId, key, args);
        }

        private static Func<string> currentLocale = LocHelper.GetCurrentLocaleCode;

        private static bool Usable(string text, string key) =>
            !string.IsNullOrWhiteSpace(text) && text != key && text != KeyPrefix + key;

        public static string GetForMod(string modId, string key, params object[] args)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            string owner = string.IsNullOrWhiteSpace(modId) ? ModEntry.ModId : modId;
            string locale = "en";
            try { locale = currentLocale() ?? "en"; } catch { }
            string result = Lookup(owner, locale, key, args);
            if (!Usable(result, key) && !string.Equals(owner, ModEntry.ModId, StringComparison.OrdinalIgnoreCase))
                result = Lookup(ModEntry.ModId, locale, key, args);
            return Usable(result, key) ? result : key;
        }

        private static string Lookup(string id, string locale, string key, object[] args)
        {
            try
            {
                if (locale.StartsWith("zh", StringComparison.OrdinalIgnoreCase) &&
                    !locale.Equals("zh", StringComparison.OrdinalIgnoreCase) &&
                    TryGetDirectLocaleEntry(id, "zh", key, out string zh) && Usable(zh, key))
                    return SafeFormat(zh, args);
                // Avoid a missing-mod warning for logical owners embedded in the host.
                if (id != ModEntry.ModId && !HasLocalKey(id, key)) return null;
                try { return ModHelper.GetLocalized(id, key, args); }
                catch
                {
                    if (TryGetDirectLocaleEntry(id, locale, key, out string raw) ||
                        TryGetDirectLocaleEntry(id, "en", key, out raw))
                        return SafeFormat(raw, args);
                }
            }
            catch { }
            return null;
        }

        public static bool HasKey(string key, string modId = null)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return (!string.IsNullOrEmpty(modId) && modId != ModEntry.ModId && HasLocalKey(modId, key))
                || HasLocalKey(ModEntry.ModId, key);
        }

        private static bool HasLocalKey(string id, string key)
        {
            try
            {
                var mod = ModLoader.Mods.Find(m => m?.Manifest != null &&
                    string.Equals(m.Manifest.ID, id, StringComparison.OrdinalIgnoreCase));
                if (mod?.Localization != null)
                    foreach (var table in mod.Localization.Values)
                        if (table != null && table.TryGetValue(key, out string text) && Usable(text, key)) return true;
            }
            catch { }
            return false;
        }

        public static string Pick(string keyPrefix, int count, params object[] args)
        {
            return PickForMod(ModEntry.ModId, keyPrefix, count, args);
        }

        public static string PickForMod(string modId, string keyPrefix, int count, params object[] args)
        {
            if (string.IsNullOrEmpty(keyPrefix)) return string.Empty;
            int safeCount = Math.Max(1, count);
            int idx = UnityEngine.Random.Range(1, safeCount + 1);
            return GetForMod(modId, $"{keyPrefix}_{idx}", args);
        }

        /// <summary>
        /// 双轨解析器：
        /// - 若以 "key:" 开头，则按 ownerModId 从对应 Mod 的 Localization/*.csv 解析（实现 L2/L3 跨 Mod 键隔离）；
        /// - 否则视为外部玩家在 JSON 中直写的纯文本字面量，直接执行 {0} 格式化返回。
        /// </summary>
        public static string ResolveEntry(string ownerModId, string rawOrKey, string fallback = "", params object[] args)
        {
            if (string.IsNullOrWhiteSpace(rawOrKey))
            {
                return SafeFormat(fallback ?? string.Empty, args);
            }

            string trimmed = rawOrKey.Trim();
            if (trimmed.StartsWith(KeyPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string key = trimmed.Substring(KeyPrefix.Length).Trim();
                if (string.IsNullOrEmpty(key))
                {
                    return SafeFormat(fallback ?? string.Empty, args);
                }

                string resolved = GetForMod(ownerModId, key, args);
                if (!string.IsNullOrEmpty(resolved) && !string.Equals(resolved, key, StringComparison.Ordinal))
                {
                    return resolved;
                }

                return SafeFormat(fallback ?? string.Empty, args);
            }

            return SafeFormat(trimmed, args);
        }

        /// <summary>
        /// 将 "|" 分隔的多句文本组装为原版 Dialogue 链（不限句数，贴合原版 NPC 多句对话风味），
        /// 若传入 onFinalEndAction，则挂在链尾最后一句节点上，确保玩家看完所有分句后才触发回调。
        /// </summary>
        public static Dialogue BuildMultiSentenceDialogue(string speaker, string pipeSeparatedText, Action onFinalEndAction = null)
        {
            string safeSpeaker = speaker ?? string.Empty;
            if (string.IsNullOrWhiteSpace(pipeSeparatedText))
            {
                var empty = new Dialogue().SetText(safeSpeaker, string.Empty);
                if (onFinalEndAction != null) empty.SetEndAction(onFinalEndAction);
                return empty;
            }

            string[] rawParts = pipeSeparatedText.Split('|');
            var parts = new List<string>(rawParts.Length);
            for (int i = 0; i < rawParts.Length; i++)
            {
                string p = rawParts[i]?.Trim();
                if (!string.IsNullOrEmpty(p))
                {
                    parts.Add(p);
                }
            }

            if (parts.Count == 0)
            {
                var single = new Dialogue().SetText(safeSpeaker, pipeSeparatedText.Trim());
                if (onFinalEndAction != null) single.SetEndAction(onFinalEndAction);
                return single;
            }

            var root = new Dialogue();
            var cursor = root.SetText(safeSpeaker, parts[0]);
            for (int i = 1; i < parts.Count; i++)
            {
                cursor = cursor.NextDialogue().SetText(safeSpeaker, parts[i]);
            }
            if (onFinalEndAction != null)
            {
                cursor.SetEndAction(onFinalEndAction);
            }
            return root;
        }

        /// <summary>
        /// 为整条 Dialogue 链表统一设置 priority（例如成交台词设 5 以压过柜台放置反应台词的 4，防止 StartDialogue 被低优静默吞掉）
        /// </summary>
        public static Dialogue SetChainPriority(Dialogue root, int priority)
        {
            for (var cur = root; cur != null; cur = cur.nextDialogue)
            {
                cur.priority = priority;
            }
            return root;
        }

        /// <summary>
        /// 获取 Dialogue 链表的尾节点，供 StoreClient.acceptDealDialogueLastLine 挂载，
        /// 根治多句成交台词因首节点 nextDialogue != null 导致原版 StoreClient.OnDealAccepted 提前 return 不触发自动离场的顽疾
        /// </summary>
        public static Dialogue GetLastDialogueNode(Dialogue root)
        {
            if (root == null) return null;
            var cur = root;
            int guard = 0;
            while (cur.nextDialogue != null && guard++ < 64)
            {
                cur = cur.nextDialogue;
            }
            return cur;
        }

        /// <summary>
        /// 将 "|" 分隔的短拍文本转为多行 UI 标签文本（适用于弹窗 AddLabel 等支持换行的面板控件）
        /// </summary>
        public static string JoinPipeForLabel(string pipeSeparatedText)
        {
            if (string.IsNullOrEmpty(pipeSeparatedText) || pipeSeparatedText.IndexOf('|') < 0)
            {
                return pipeSeparatedText ?? string.Empty;
            }

            string[] parts = pipeSeparatedText.Split('|');
            var cleaned = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i]?.Trim();
                if (!string.IsNullOrEmpty(p)) cleaned.Add(p);
            }
            return string.Join("\n", cleaned);
        }

        /// <summary>
        /// 将 "|" 分隔的短拍文本平滑合并为单行反馈/简报文本（中文标点后直连，英文/数字后补空格）
        /// </summary>
        public static string JoinPipeForLog(string pipeSeparatedText)
        {
            if (string.IsNullOrEmpty(pipeSeparatedText) || pipeSeparatedText.IndexOf('|') < 0)
            {
                return pipeSeparatedText ?? string.Empty;
            }

            string[] parts = pipeSeparatedText.Split('|');
            var sb = new System.Text.StringBuilder(pipeSeparatedText.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i]?.Trim();
                if (string.IsNullOrEmpty(p)) continue;
                if (sb.Length > 0)
                {
                    char last = sb[sb.Length - 1];
                    bool isCjkPunct = last == '。' || last == '！' || last == '？' || last == '…' || last == '；' || last == '—' || last == '）';
                    if (!isCjkPunct) sb.Append(' ');
                }
                sb.Append(p);
            }
            return sb.ToString();
        }

        private static bool TryGetDirectLocaleEntry(string modId, string locale, string key, out string value)
        {
            value = null;
            var loadedMod = ModLoader.Mods.Find(m => m?.Manifest != null &&
                string.Equals(m.Manifest.ID, modId, StringComparison.OrdinalIgnoreCase));
            if (loadedMod?.Localization == null) return false;
            return loadedMod.Localization.TryGetValue(locale, out var dict) &&
                   dict != null &&
                   dict.TryGetValue(key, out value);
        }

        public static string SafeFormat(string template, params object[] args)
        {
            if (string.IsNullOrEmpty(template)) return string.Empty;
            if (args == null || args.Length == 0) return template;
            try
            {
                return string.Format(template, args);
            }
            catch (FormatException)
            {
                return template;
            }
        }
    }
}
