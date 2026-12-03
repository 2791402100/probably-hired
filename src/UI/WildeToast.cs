using System;
using UnityEngine;

namespace WildeHumanMod.UI
{
    /// <summary>
    /// 交互动作即时光标提示助手（L1-TF3-D / T3-6）：
    /// - 统一切入原版 OverlayHandler.ShowTooltip 同一覆盖层通道，并通过 Harmony Prefix 拦截
    ///   ItemTooltipHandler.OnEventUpdate / OnEventReset（避免修改 InputActionHandler.enabled 而被
    ///   EmporiumEntry.Update 每帧调用 EnableAllHandlers() 触发 UpdateReset 覆写闪烁）；
    /// - 由 WildeEmployeeManualUI.Update 每帧驱动计时，2.5 秒、鼠标移动超过 12px 或开始拖拽时自动 HideTooltip；
    /// - OverlayHandler 不可用时安全回退至 TooltipManager._instance.SetAndShowTooltip。
    /// </summary>
    public static class WildeToast
    {
        private const float MoveThresholdSqr = 12f * 12f;

        private static bool _overlayToastActive;
        private static OverlayHandler _overlayHost;
        private static Vector3 _overlayAnchorMouse;
        private static float _overlayDeadline;
        private static int _overlayStartFrame;

        private static bool _fallbackActive;
        private static TooltipManager _fallbackHost;
        private static string _fallbackExpectedText;
        private static float _fallbackDeadline;

        public static bool IsOverlayToastActive => _overlayToastActive;

        public static bool Show(
            string text,
            RenderHandler.ColorPalette palette = RenderHandler.ColorPalette.White,
            float durationSeconds = 2.5f)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;

            WildeEmployeeManualUI.EnsureInstalled();

            float safeDuration = Mathf.Max(0.5f, durationSeconds);
            var overlay = OverlayHandler.current;
            if (overlay != null)
            {
                ClearFallbackState();

                try
                {
                    _overlayToastActive = true;
                    var richText = new RichTextBuilder().Add(text, palette).Build();
                    Vector3 anchorMouse = Input.mousePosition;
                    overlay.ShowTooltip(anchorMouse, new Vector2(16f, 16f), richText, 80);

                    _overlayHost = overlay;
                    _overlayAnchorMouse = anchorMouse;
                    _overlayDeadline = Time.realtimeSinceStartup + safeDuration;
                    _overlayStartFrame = Time.frameCount;
                    return true;
                }
                catch
                {
                    DismissOverlay(overlay);
                    return false;
                }
            }

            return ShowViaTooltipManagerFallback(text, palette, safeDuration);
        }

        private static bool ShowViaTooltipManagerFallback(
            string text,
            RenderHandler.ColorPalette palette,
            float safeDuration)
        {
            var tm = TooltipManager._instance;
            if (tm == null) return false;

            DismissOverlay(_overlayHost);

            string formatted = palette != RenderHandler.ColorPalette.None
                ? $"<color=#{(int)palette:X6}>{text}</color>"
                : text;

            try
            {
                tm.SetAndShowTooltip(formatted, tm);
                _fallbackActive = true;
                _fallbackHost = tm;
                _fallbackExpectedText = formatted;
                _fallbackDeadline = Time.realtimeSinceStartup + safeDuration;
                return true;
            }
            catch
            {
                ClearFallbackState();
                return false;
            }
        }

        internal static void Tick()
        {
            if (_overlayToastActive && Time.frameCount > _overlayStartFrame)
            {
                Vector3 delta = Input.mousePosition - _overlayAnchorMouse;
                if (_overlayHost == null ||
                    Time.realtimeSinceStartup >= _overlayDeadline ||
                    UIDragHandler.isDraggingAnyUI ||
                    (delta.x * delta.x + delta.y * delta.y) > MoveThresholdSqr)
                {
                    DismissOverlay(_overlayHost);
                }
            }

            if (_fallbackActive && Time.realtimeSinceStartup >= _fallbackDeadline)
            {
                var tm = _fallbackHost != null ? _fallbackHost : TooltipManager._instance;
                string expected = _fallbackExpectedText;
                ClearFallbackState();
                HideFallbackIfMatches(tm, expected);
            }
        }

        private static void HideFallbackIfMatches(TooltipManager tm, string expected)
        {
            try
            {
                if (tm != null &&
                    tm.tooltipGameobject != null &&
                    tm.tooltipGameobject.activeSelf &&
                    tm.content != null &&
                    string.Equals(tm.content.text, expected, StringComparison.Ordinal))
                {
                    tm.HideTooltip(tm);
                }
            }
            catch { }
        }

        private static void ClearFallbackState(bool hideTooltip = false)
        {
            var tm = _fallbackHost != null ? _fallbackHost : TooltipManager._instance;
            string expected = _fallbackExpectedText;
            bool wasActive = _fallbackActive;

            _fallbackActive = false;
            _fallbackHost = null;
            _fallbackExpectedText = null;
            _fallbackDeadline = 0f;

            if (hideTooltip && wasActive)
            {
                HideFallbackIfMatches(tm, expected);
            }
        }

        private static void DismissOverlay(OverlayHandler overlay)
        {
            _overlayToastActive = false;
            var target = overlay != null ? overlay : (_overlayHost != null ? _overlayHost : OverlayHandler.current);
            _overlayHost = null;
            try
            {
                target?.HideTooltip();
            }
            catch { }
        }

        public static void Clear()
        {
            DismissOverlay(_overlayHost);
            ClearFallbackState(hideTooltip: true);
        }
    }
}
