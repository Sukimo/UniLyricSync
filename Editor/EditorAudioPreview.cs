// Editor-only. Will NOT be included in player builds.
using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace UniLyricSync.Editor
{
    /// <summary>
    /// Handles Editor-side audio preview playback via UnityEditor.AudioUtil reflection
    /// with safe bounds guards and explicit warning if internal API signatures change.
    /// </summary>
    internal sealed class EditorAudioPreview
    {
        private static MethodInfo _playClipMethod;
        private static MethodInfo _stopClipsMethod;
        private static bool _reflectionLookedUp;
        private static bool _reflectionWarned;

        private bool _isPlaying;
        private double _playStartTime;
        private float _playheadTime;

        public bool IsPlaying => _isPlaying;
        public float PlayheadTime => _playheadTime;

        public void Start(AudioClip clip)
        {
            if (clip == null || clip.length <= 0f || clip.samples <= 0)
                return;

            _isPlaying = true;
            _playheadTime = Mathf.Clamp(_playheadTime, 0f, clip.length);
            _playStartTime = EditorApplication.timeSinceStartup - _playheadTime;
            PlayClipAtTime(clip, _playheadTime);
        }

        public void Stop()
        {
            _isPlaying = false;
            _playheadTime = 0f;
            StopAllClips();
        }

        public void ScrubTo(AudioClip clip, float time)
        {
            if (clip == null || clip.length <= 0f)
            {
                _playheadTime = 0f;
                return;
            }

            _playheadTime = Mathf.Clamp(time, 0f, clip.length);
            if (_isPlaying)
            {
                StopAllClips();
                _playStartTime = EditorApplication.timeSinceStartup - _playheadTime;
                PlayClipAtTime(clip, _playheadTime);
            }
        }

        /// <summary>
        /// Advances playhead time while playing. Returns true if state changed and UI needs repaint.
        /// </summary>
        public bool Tick(AudioClip clip)
        {
            if (!_isPlaying)
                return false;

            double now = EditorApplication.timeSinceStartup;
            _playheadTime = (float)(now - _playStartTime);

            if (clip == null || clip.length <= 0f || _playheadTime >= clip.length)
                Stop();

            return true;
        }

        private static void EnsureReflection()
        {
            if (_reflectionLookedUp)
                return;

            _reflectionLookedUp = true;

            var asm = typeof(AudioImporter).Assembly;
            Type audioUtil = asm.GetType("UnityEditor.AudioUtil");
            if (audioUtil == null)
            {
                WarnReflectionFailure("UnityEditor.AudioUtil type not found.");
                return;
            }

            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public;

            _playClipMethod = audioUtil.GetMethod(
                "PlayPreviewClip",
                flags,
                null,
                new[] { typeof(AudioClip), typeof(int), typeof(bool) },
                null);

            _stopClipsMethod = audioUtil.GetMethod("StopAllPreviewClips", flags);

            if (_playClipMethod == null || _stopClipsMethod == null)
                WarnReflectionFailure("AudioUtil.PlayPreviewClip / StopAllPreviewClips signature not found.");
        }

        private static void WarnReflectionFailure(string detail)
        {
            if (_reflectionWarned) return;
            _reflectionWarned = true;
            Debug.LogWarning($"[UniLyricSync] Editor audio preview unavailable: {detail}");
        }

        private static void PlayClipAtTime(AudioClip clip, float startTime)
        {
            if (clip == null || clip.samples <= 0)
                return;

            EnsureReflection();
            if (_playClipMethod == null)
                return;

            int startSample = Mathf.RoundToInt(startTime * clip.frequency);
            startSample = Mathf.Clamp(startSample, 0, clip.samples - 1);
            _playClipMethod.Invoke(null, new object[] { clip, startSample, false });
        }

        private static void StopAllClips()
        {
            EnsureReflection();
            _stopClipsMethod?.Invoke(null, null);
        }
    }
}
