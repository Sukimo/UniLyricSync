// Editor-only. Will NOT be included in player builds.
using System;
using UnityEngine;

namespace UniLyricSync.Editor
{
    /// <summary>
    /// Manages timeline zoom, horizontal scroll, UV viewport mapping, and time-to-pixel conversions.
    /// Serializable so zoom and scroll survive Unity domain reloads.
    /// </summary>
    [Serializable]
    internal sealed class TimelineViewport
    {
        public const float MinZoom = 1f;
        public const float MaxZoom = 20f;

        private static readonly float[] NiceTickSteps =
            { 0.1f, 0.25f, 0.5f, 1f, 2f, 5f, 10f, 15f, 30f, 60f };

        [SerializeField] private float _zoom = 1f;
        [SerializeField] private float _scrollX = 0f;

        public float Zoom => _zoom;
        public float ScrollX => _scrollX;

        public void ZoomIn()
        {
            _zoom = Mathf.Min(MaxZoom, _zoom * 1.5f);
            ClampScroll();
        }

        public void ZoomOut()
        {
            _zoom = Mathf.Max(MinZoom, _zoom / 1.5f);
            ClampScroll();
        }

        public void Reset()
        {
            _zoom = 1f;
            _scrollX = 0f;
        }

        public void Pan(float scrollDelta)
        {
            _scrollX += scrollDelta;
            ClampScroll();
        }

        public void ZoomAroundMouse(float mouseX, Rect trackRect, float clipLength, float scrollDeltaY)
        {
            float tAtMouse = XToTime(mouseX, trackRect, clipLength);
            _zoom = Mathf.Clamp(_zoom * (scrollDeltaY > 0f ? 0.85f : 1.18f), MinZoom, MaxZoom);

            if (clipLength > 0f && trackRect.width > 0f)
            {
                float uvW = 1f / _zoom;
                float frac = (mouseX - trackRect.x) / trackRect.width;
                float normTime = tAtMouse / clipLength;
                float uvX = normTime - frac * uvW;
                float denom = 1f - uvW;
                _scrollX = denom > 0.0001f ? uvX / denom : 0f;
                ClampScroll();
            }
        }

        public Rect GetUVRect()
        {
            float safeZoom = Mathf.Clamp(_zoom, MinZoom, MaxZoom);
            float uvW = 1f / safeZoom;
            float uvX = Mathf.Clamp(_scrollX * (1f - uvW), 0f, 1f - uvW);
            return new Rect(uvX, 0f, uvW, 1f);
        }

        public float TimeToX(float time, Rect trackRect, float clipLength)
        {
            if (clipLength <= 0f || trackRect.width <= 0f)
                return trackRect.x;

            Rect uv = GetUVRect();
            float norm = time / clipLength;
            float frac = (norm - uv.x) / uv.width;
            return trackRect.x + frac * trackRect.width;
        }

        public float XToTime(float x, Rect trackRect, float clipLength)
        {
            if (clipLength <= 0f || trackRect.width <= 0f)
                return 0f;

            Rect uv = GetUVRect();
            float frac = (x - trackRect.x) / trackRect.width;
            float norm = uv.x + frac * uv.width;
            return Mathf.Clamp(norm * clipLength, 0f, clipLength);
        }

        public float ChooseTickStep(float clipLength, float trackWidth)
        {
            if (clipLength <= 0f || trackWidth <= 0f)
                return 1f;

            float visibleDuration = clipLength / Mathf.Max(MinZoom, _zoom);
            float maxTicks = Mathf.Max(1f, trackWidth / 70f);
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

        private void ClampScroll() => _scrollX = Mathf.Clamp01(_scrollX);
    }
}
