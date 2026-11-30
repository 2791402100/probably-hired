using System;
using System.Collections;
using UnityEngine;

namespace WildeHumanMod.UI
{
    /// <summary>
    /// 交互动作即时光标提示助手（L1-TF3-D / T3-6）：
    /// - 统一切入原版 OverlayHandler.ShowTooltip 同一覆盖层通道，并通过 Harmony Prefix 拦截
    ///   ItemTooltipHandler.OnEventUpdate / OnEventReset（避免修改 InputActionHandler.enabled 而被
    ///   EmporiumEntry.Update 每帧调用 EnableAllHandlers() 触发 UpdateReset 覆写闪烁）；
    /// - 2.5 秒、鼠标移动超过 12px 或开始拖拽时自动 HideTooltip 并解除拦截；
    /// - OverlayHandler 不可用时安全回退至 TooltipManager._instance.SetAndShowTooltip。
    /// </summary>
    public static class WildeToast
    {
        private static int _activeToken;
        private static bool _overlayToastActive;
        private static Coroutine _overlayCoroutine;
        private static OverlayHandler _overlayHost;
        private static Coroutine _fallbackCoroutine;

        public static bool IsOverlayToastActive => _overlayToastActive;

        public static bool Show(
            string text,
            RenderHandler.ColorPalette palette = RenderHandler.ColorPalette.White,
            float durationSeconds = 2.5f)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;

            float safeDuration = Mathf.Max(0.5f, durationSeconds);
            var overlay = OverlayHandler.current;
            if (overlay != null)
            {
                StopFallbackCoroutine();
                StopOverlayCoroutine(overlay);

                try
                {
                    _overlayToastActive = true;
                    var richText = new RichTextBuilder().Add(text, palette).Build();
                    Vector3 anchorMouse = Input.mousePosition;
                    overlay.ShowTooltip(anchorMouse, new Vector2(16f, 16f), richText, 80);

                    int token = ++_activeToken;
                    _overlayHost = overlay;
                    _overlayCoroutine = overlay.StartCoroutine(
                        AutoHideOverlayRoutine(overlay, token, anchorMouse, safeDuration));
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

            string formatted = palette != RenderHandler.ColorPalette.None
                ? $"<color=#{(int)palette:X6}>{text}</color>"
                : text;

            try
            {
                tm.SetAndShowTooltip(formatted, tm);
                int token = ++_activeToken;
                StopFallbackCoroutine();
                _fallbackCoroutine = tm.StartCoroutine(
                    AutoHideFallbackRoutine(tm, token, formatted, safeDuration));
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static IEnumerator AutoHideOverlayRoutine(
            OverlayHandler overlay,
            int token,
            Vector3 anchorMousePos,
            float delay)
        {
            float deadline = Time.realtimeSinceStartup + delay;
            const float moveThresholdSqr = 12f * 12f;

            yield return null;

            while (_activeToken == token)
            {
                if (Time.realtimeSinceStartup >= deadline || UIDragHandler.isDraggingAnyUI)
                {
                    break;
                }
                Vector3 delta = Input.mousePosition - anchorMousePos;
                if ((delta.x * delta.x + delta.y * delta.y) > moveThresholdSqr)
                {
                    break;
                }
                yield return null;
            }

            if (_activeToken == token)
            {
                DismissOverlay(overlay);
                _overlayCoroutine = null;
                _overlayHost = null;
            }
        }

        private static IEnumerator AutoHideFallbackRoutine(
            TooltipManager tm,
            int token,
            string expectedText,
            float delay)
        {
            yield return new WaitForSecondsRealtime(delay);
            try
            {
                if (_activeToken == token &&
                    tm != null &&
                    tm.tooltipGameobject != null &&
                    tm.tooltipGameobject.activeSelf &&
                    tm.content != null &&
                    string.Equals(tm.content.text, expectedText, StringComparison.Ordinal))
                {
                    tm.HideTooltip(tm);
                }
            }
            catch { }
            if (_activeToken == token)
            {
                _fallbackCoroutine = null;
            }
        }

        private static void StopOverlayCoroutine(OverlayHandler fallbackHost)
        {
            if (_overlayCoroutine == null) return;
            try
            {
                var host = _overlayHost != null ? _overlayHost : fallbackHost;
                if (host != null)
                {
                    host.StopCoroutine(_overlayCoroutine);
                }
            }
            catch { }
            _overlayCoroutine = null;
            _overlayHost = null;
        }

        private static void StopFallbackCoroutine()
        {
            if (_fallbackCoroutine == null) return;
            try
            {
                var tm = TooltipManager._instance;
                if (tm != null)
                {
                    tm.StopCoroutine(_fallbackCoroutine);
                }
            }
            catch { }
            _fallbackCoroutine = null;
        }

        private static void DismissOverlay(OverlayHandler overlay)
        {
            _overlayToastActive = false;
            try
            {
                var target = overlay != null ? overlay : OverlayHandler.current;
                target?.HideTooltip();
            }
            catch { }
        }

        public static void Clear()
        {
            _activeToken++;
            StopOverlayCoroutine(OverlayHandler.current);
            DismissOverlay(OverlayHandler.current);
            StopFallbackCoroutine();
        }
    }
}
