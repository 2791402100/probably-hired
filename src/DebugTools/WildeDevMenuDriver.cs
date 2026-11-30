namespace WildeHumanMod.DebugTools
{
    /// <summary>
    /// v0.9.20 已移除历史遗留的独立 F9 IMGUI 调试后门菜单（消除与原版 F9 调试面板的双窗冲突；
    /// 调试按钮统一收归官方 ModHelper.AddDebugFunction 注册至原版 F9 菜单）。
    /// </summary>
    public static class WildeDevMenuDriver
    {
        public static void EnsureInstalled() { }
        public static void TearDown() { }
    }
}
