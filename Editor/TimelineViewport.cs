// Editor-only. Will NOT be included in player builds.
using UnityEngine;

namespace UniLyricSync.Editor
{
    /// <summary>
    /// Manages pixel-per-second timeline zoom, horizontal scroll, tick spacing, and time-to-pixel conversions.
    /// </summary>
    internal sealed class TimelineViewport
    {
        public const float MinZoom = 20f;   // pixels per second
        public const float MaxZoom = 800f;  // pixels per second

        private static readonly float[] NiceTickSteps =
            { 0.1f, 0.25f, 0.5f, 1f, 2f, 5f, 10f, 15f, 30f, 60f };

        private float _zoom = 120f;
        private float _scrollX;

        public float Zoom
        {
            get => _zoom;
            set => _zoom = Mathf.Clamp(value, MinZoom, MaxZoom);
        }

        public float ScrollX
        {
            get => _scrollX;
            set => _scrollX = Mathf.Max(0f, value);
        }

        public void ZoomIn()
        {
            _zoom = Mathf.Clamp(_zoom * 1.25f, MinZoom, MaxZoom);
        }

        public void ZoomOut()
        {
            _zoom = Mathf.Clamp(_zoom / 1.25f, MinZoom, MaxZoom);
        }

        public void FitToWidth(float trackWidth, float duration)
        {
            if (trackWidth <= 20f || duration <= 0.01f)
            {
                _zoom = 120f;
                _scrollX = 0f;
                return;
            }

            _zoom = Mathf.Clamp((trackWidth - 16f) / duration, MinZoom, MaxZoom);
            _scrollX = 0f;
        }

        public void Pan(float pixelDelta, float maxScroll)
        {
            _scrollX = Mathf.Clamp(_scrollX + pixelDelta, 0f, Mathf.Max(0f, maxScroll));
        }

        public void ClampScroll(float maxScroll)
        {
            _scrollX = Mathf.Clamp(_scrollX, 0f, Mathf.Max(0f, maxScroll));
        }

        public void ZoomAroundMouse(float mouseX, Rect trackRect, float scrollDeltaY)
        {
            float timeUnderMouse = ScreenXToTime(trackRect, mouseX);
            float factor = scrollDeltaY > 0f ? 0.88f : 1.14f;
            _zoom = Mathf.Clamp(_zoom * factor, MinZoom, MaxZoom);
            _scrollX = Mathf.Max(0f, timeUnderMouse * _zoom - (mouseX - trackRect.x));
        }

        public float GetContentWidth(float trackWidth, float duration)
        {
            return Mathf.Max(trackWidth, duration * _zoom + 32f);
        }

        public float TimeToScreenX(Rect trackRect, float timeSeconds)
        {
            return trackRect.x + timeSeconds * _zoom - _scrollX;
        }

        public float ScreenXToTime(Rect trackRect, float screenX)
        {
            return (screenX - trackRect.x + _scrollX) / Mathf.Max(1f, _zoom);
        }

        public float ChooseTickStep(float trackWidth)
        {
            if (trackWidth <= 0f)
                return 1f;

            float visibleDuration = trackWidth / Mathf.Max(1f, _zoom);
            float maxTicks = Mathf.Max(1f, trackWidth / 72f);
            float rawStep = visibleDuration / maxTicks;

            for (int i = 0; i < NiceTickSteps.Length; i++)
            {
                if (NiceTickSteps[i] >= rawStep)
                    return NiceTickSteps[i];
            }

            return NiceTickSteps[NiceTickSteps.Length - 1];
        }

        public static string FormatTime(float t)
        {
            if (t < 0f || float.IsNaN(t)) t = 0f;
            int m = Mathf.FloorToInt(t / 60f);
            float s = t - m * 60f;
            return $"{m}:{s:00.00}";
        }
    }
}
