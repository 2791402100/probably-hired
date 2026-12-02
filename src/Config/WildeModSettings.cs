using UnityEngine;
using WildeHumanMod.Text;

namespace WildeHumanMod.Config
{
    /// <summary>
    /// 《劳务派遣》L1 通用配置（原怀孕三档与暗街商人配置已剥离至 L2《皮条客》）
    /// </summary>
    public static class WildeModSettings
    {
        // v0.9.20 已彻底移除遗留的独立 F9 IMGUI 调试窗（原版 F9 调试菜单保留官方 ModHelper.AddDebugFunction 按钮）
        public static bool DevMenuEnabled => false;
        public static bool DebugLogEnabled => (ModHelper.GetConfig(ModEntry.ModId)?.Get("enable_debug_logs")?.BoxedValue as bool?) ?? false;

        private static bool _initialized;
        private static bool _sectionLocalized;

        public static void Initialize(string modId)
        {
            if (_initialized) return;
            DefineAllEntries(modId);
            _initialized = true;
        }

        /// <summary>
        /// ModLoader 在 Init/OnEnable 之后才调用 LoadLocalization，故在资源就绪（OnModItemDirectoryInit）后刷新一次节标题，
        /// 让设置面板 Section 正确显示为本地化文本且自动保留玩家保存的配置值。
        /// </summary>
        public static void RefreshLocalizedSection(string modId)
        {
            if (_sectionLocalized || !WildeText.HasKey("wilde_cfg_section")) return;
            DefineAllEntries(modId);
            _initialized = true;
        }

        private static void DefineAllEntries(string modId)
        {
            var config = ModHelper.GetConfig(modId);
            if (config == null) return;

            bool hasLoc = WildeText.HasKey("wilde_cfg_section");
            string section = hasLoc ? WildeText.Get("wilde_cfg_section") : "Debug";
            if (hasLoc) _sectionLocalized = true;

            config.Define(
                key: "enable_debug_logs",
                defaultValue: false,
                section: section,
                label: () => WildeText.Get("wilde_cfg_verbose"),
                tooltip: () => WildeText.Get("wilde_cfg_verbose_tip"),
                requiresRestart: false
            );
        }

        public static void LogCurrentSettings()
        {
            if (!DebugLogEnabled) return;
            Debug.Log($"[{ModEntry.ModDisplayName}] 当前 L1 设置 -> 调试日志={DebugLogEnabled}");
        }
    }
}
