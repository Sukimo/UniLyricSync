// Editor-only. Will NOT be included in player builds.
using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace UniLyricSync.Editor
{
    /// <summary>
    /// Isolated wrapper around Unity's internal <c>UnityEditor.AudioUtil</c> API for Edit-mode audio preview.
    /// Upgrade risk: internal Unity API signatures may change across major Unity versions.
    /// Fails loudly (logs a warning once and exposes <see cref="ErrorMessage"/>) so silent timeline preview remains usable.
    /// </summary>
    internal static class EditorAudioPreview
    {
        private static bool _initialized;
        private static bool _isAvailable;
        private static string _errorMessage = string.Empty;

        private static MethodInfo _playPreviewClip;
        private static MethodInfo _stopAllPreviewClips;
        private static MethodInfo _isPreviewClipPlaying;
        private static MethodInfo _getPreviewClipPosition;
        private static MethodInfo _setPreviewClipSamplePosition;

        public static bool IsAvailable
        {
            get
            {
                EnsureInitialized();
                return _isAvailable;
            }
        }

        public static string ErrorMessage
        {
            get
            {
                EnsureInitialized();
                return _errorMessage;
            }
        }

        public static bool Play(AudioClip clip, float startTimeSeconds)
        {
            EnsureInitialized();
            if (!_isAvailable || clip == null || clip.samples <= 0)
                return false;

            try
            {
                Stop();
                int maxSample = Mathf.Max(0, clip.samples - 1);
                int startSample = Mathf.Clamp(Mathf.RoundToInt(startTimeSeconds * clip.frequency), 0, maxSample);
                _playPreviewClip.Invoke(null, new object[] { clip, startSample, false });
                return true;
            }
            catch (Exception ex)
            {
                MarkUnavailable($"AudioUtil.PlayPreviewClip invocation failed: {ex.Message}");
                return false;
            }
        }

        public static void Stop()
        {
            EnsureInitialized();
            if (!_isAvailable)
                return;

            try
            {
                _stopAllPreviewClips.Invoke(null, null);
            }
            catch (Exception ex)
            {
                MarkUnavailable($"AudioUtil.StopAllPreviewClips invocation failed: {ex.Message}");
            }
        }

        public static bool IsPlaying()
        {
            EnsureInitialized();
            if (!_isAvailable)
                return false;

            try
            {
                return (bool)_isPreviewClipPlaying.Invoke(null, null);
            }
            catch (Exception ex)
            {
                MarkUnavailable($"AudioUtil.IsPreviewClipPlaying invocation failed: {ex.Message}");
                return false;
            }
        }

        public static float GetPositionSeconds()
        {
            EnsureInitialized();
            if (!_isAvailable)
                return 0f;

            try
            {
                return (float)_getPreviewClipPosition.Invoke(null, null);
            }
            catch (Exception ex)
            {
                MarkUnavailable($"AudioUtil.GetPreviewClipPosition invocation failed: {ex.Message}");
                return 0f;
            }
        }

        public static void Seek(AudioClip clip, float timeSeconds)
        {
            EnsureInitialized();
            if (!_isAvailable || clip == null || clip.samples <= 0 || _setPreviewClipSamplePosition == null)
                return;

            try
            {
                int maxSample = Mathf.Max(0, clip.samples - 1);
                int sample = Mathf.Clamp(Mathf.RoundToInt(timeSeconds * clip.frequency), 0, maxSample);
                _setPreviewClipSamplePosition.Invoke(null, new object[] { clip, sample });
            }
            catch (Exception ex)
            {
                MarkUnavailable($"AudioUtil.SetPreviewClipSamplePosition invocation failed: {ex.Message}");
            }
        }

        private static void EnsureInitialized()
        {
            if (_initialized)
                return;

            _initialized = true;
            Assembly editorAssembly = typeof(AudioImporter).Assembly;
            Type audioUtilType = editorAssembly.GetType("UnityEditor.AudioUtil");
            if (audioUtilType == null)
            {
                MarkUnavailable("UnityEditor.AudioUtil type not found in this Unity version. Audio preview disabled; silent timeline preview remains active.");
                return;
            }

            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

            _playPreviewClip = audioUtilType.GetMethod(
                "PlayPreviewClip",
                flags,
                null,
                new[] { typeof(AudioClip), typeof(int), typeof(bool) },
                null);
            _stopAllPreviewClips = audioUtilType.GetMethod("StopAllPreviewClips", flags, null, Type.EmptyTypes, null);
            _isPreviewClipPlaying = audioUtilType.GetMethod("IsPreviewClipPlaying", flags, null, Type.EmptyTypes, null);
            _getPreviewClipPosition = audioUtilType.GetMethod("GetPreviewClipPosition", flags, null, Type.EmptyTypes, null);
            _setPreviewClipSamplePosition = audioUtilType.GetMethod(
                "SetPreviewClipSamplePosition",
                flags,
                null,
                new[] { typeof(AudioClip), typeof(int) },
                null);

            if (_playPreviewClip == null || _stopAllPreviewClips == null || _isPreviewClipPlaying == null || _getPreviewClipPosition == null)
            {
                MarkUnavailable("Required UnityEditor.AudioUtil preview methods were not found in this Unity version. Audio preview disabled; silent timeline preview remains active.");
                return;
            }

            _isAvailable = true;
            _errorMessage = string.Empty;
        }

        private static void MarkUnavailable(string reason)
        {
            _isAvailable = false;
            _errorMessage = reason;
            Debug.LogWarning($"[UniLyricSync] {reason}");
        }
    }
}
