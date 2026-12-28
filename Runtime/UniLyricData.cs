using System;
using System.Collections.Generic;
using UnityEngine;

namespace UniLyricSync
{
    [CreateAssetMenu(
        fileName = "NewUniLyricData",
        menuName = "UniLyricSync/Lyric Data",
        order = 0)]
    public class UniLyricData : ScriptableObject
    {
        private static readonly char[] WordSeparators = { ' ', '\n', '\r', '\t' };

        [Header("Audio")]
        [Tooltip("AudioClip to play. Use Load Type: Compressed In Memory (or Decompress On Load) for waveform baking; use Streaming on Mobile via platform overrides if needed.")]
        public AudioClip audioClip;

        [Header("Lyrics")]
        [TextArea(3, 10)]
        [Tooltip("Full lyrics. Words split on whitespace — each word = one marker.")]
        public string lyricsText = "";

        [Header("Trigger Markers")]
        [Tooltip("Maintained by the Editor Window. Each marker = one word activation time.")]
        public List<UniLyricMarker> markers = new List<UniLyricMarker>();

        // ── Colours ──────────────────────────────────────────────────────────
        [Header("Colours")]
        [Tooltip("Active (highlighted) word colour.")]
        public Color highlightColor = Color.white;

        [Tooltip("Words not yet reached.")]
        public Color defaultColor = new Color(0.55f, 0.55f, 0.55f, 1f);

        [Tooltip("Words already passed.")]
        public Color doneColor = new Color(0.35f, 0.35f, 0.35f, 1f);

        // ── Transition ───────────────────────────────────────────────────────
        [Header("Transition")]
        [Tooltip("0 = instant snap. Higher = slower lerp. Framerate-independent.")]
        [Range(0f, 1f)]
        public float transitionSmoothness = 0.08f;

        // ── End marker ───────────────────────────────────────────────────────
        [Header("End Marker")]
        [Tooltip("Time (seconds) when the last word fades back to doneColor.\n" +
                 "Set automatically when you place the end marker in the Editor Window.\n" +
                 "0 = disabled (last word stays highlighted until playback stops).")]
        public float endMarkerTime = 0f;

        [NonSerialized] private string _cachedLyricsSource;
        [NonSerialized] private string[] _cachedWords;

        // ── Helpers ──────────────────────────────────────────────────────────
        public string[] Words
        {
            get
            {
                if (_cachedWords != null && string.Equals(_cachedLyricsSource, lyricsText, StringComparison.Ordinal))
                    return _cachedWords;

                _cachedLyricsSource = lyricsText;
                _cachedWords = string.IsNullOrWhiteSpace(lyricsText)
                    ? Array.Empty<string>()
                    : lyricsText.Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries);
                return _cachedWords;
            }
        }

        /// <summary>
        /// Enforces Data invariants for both Editor and script-created/hand-edited assets:
        /// removes out-of-range markers, clamps timestamps, syncs cached word strings,
        /// and sorts markers chronologically if out of order.
        /// Returns true if any marker was modified.
        /// </summary>
        public bool ValidateAndNormalize()
        {
            if (markers == null)
            {
                markers = new List<UniLyricMarker>();
                return true;
            }

            string[] words = Words;
            float maxTime = audioClip != null && audioClip.length > 0f ? audioClip.length : float.MaxValue;
            bool changed = false;

            for (int i = markers.Count - 1; i >= 0; i--)
            {
                UniLyricMarker m = markers[i];
                if (m.wordIndex < 0 || m.wordIndex >= words.Length)
                {
                    markers.RemoveAt(i);
                    changed = true;
                    continue;
                }

                float clampedTime = Mathf.Clamp(m.time, 0f, maxTime);
                string expectedWord = words[m.wordIndex];

                if (!Mathf.Approximately(m.time, clampedTime) ||
                    !string.Equals(m.word, expectedWord, StringComparison.Ordinal))
                {
                    m.time = clampedTime;
                    m.word = expectedWord;
                    markers[i] = m;
                    changed = true;
                }
            }

            bool needsSort = false;
            for (int i = 1; i < markers.Count; i++)
            {
                if (markers[i].time < markers[i - 1].time)
                {
                    needsSort = true;
                    break;
                }
            }

            if (needsSort)
            {
                SortMarkers();
                changed = true;
            }

            return changed;
        }

        public int GetActiveWordIndex(float time)
        {
            if (markers == null || markers.Count == 0) return -1;

            int active = -1;
            for (int i = 0; i < markers.Count; i++)
            {
                if (markers[i].time <= time) active = markers[i].wordIndex;
                else break;
            }
            return active;
        }

        public void SortMarkers() =>
            markers.Sort((a, b) => a.time.CompareTo(b.time));
    }
}
