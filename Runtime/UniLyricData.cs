using System;
using System.Collections.Generic;
using UnityEngine;

namespace UniLyricSync
{
    /// <summary>
    /// Layer 2 Data contract for a word-synced lyric track.
    /// Every serialized field has a direct Runtime consumer; no editor-only state is stored here.
    /// </summary>
    [CreateAssetMenu(
        fileName = "NewUniLyricData",
        menuName = "UniLyricSync/Lyric Data",
        order = 0)]
    public sealed class UniLyricData : ScriptableObject
    {
        public const int CurrentSchemaVersion = 2;

        [SerializeField, HideInInspector]
        private int schemaVersion = CurrentSchemaVersion;

        [Header("Audio")]
        [SerializeField]
        [Tooltip("AudioClip to play. Nullable — when unassigned, Runtime advances using deltaTime.")]
        private AudioClip audioClip;

        [Header("Lyrics")]
        [SerializeField, TextArea(4, 12)]
        [Tooltip("Full lyrics text rendered on TMP_Text.")]
        private string lyricsText = string.Empty;

        [Header("Markers")]
        [SerializeField]
        [Tooltip("Ordered non-overlapping word timing and character-span markers.")]
        private UniLyricMarker[] markers = Array.Empty<UniLyricMarker>();

        [Header("Colours")]
        [SerializeField]
        [Tooltip("Words not yet reached.")]
        private Color32 defaultColor = new Color32(140, 140, 140, 255);

        [SerializeField]
        [Tooltip("Active (highlighted) word colour.")]
        private Color32 highlightColor = new Color32(255, 255, 255, 255);

        [SerializeField]
        [Tooltip("Words already passed.")]
        private Color32 doneColor = new Color32(90, 90, 90, 255);

        [Header("Transition")]
        [SerializeField, Min(0f)]
        [Tooltip("SmoothStep transition duration in seconds (0 = instant switch).")]
        private float transitionDuration = 0.08f;

        public int SchemaVersion => schemaVersion;
        public AudioClip AudioClip => audioClip;
        public string LyricsText => lyricsText ?? string.Empty;
        public UniLyricMarker[] Markers => markers ?? Array.Empty<UniLyricMarker>();
        public Color32 DefaultColor => defaultColor;
        public Color32 HighlightColor => highlightColor;
        public Color32 DoneColor => doneColor;
        public float TransitionDuration => transitionDuration < 0f ? 0f : transitionDuration;

        /// <summary>
        /// Creates a runtime <see cref="UniLyricData"/> instance from code without needing the Editor tool.
        /// </summary>
        public static UniLyricData CreateRuntimeInstance(
            AudioClip clip,
            string lyrics,
            UniLyricMarker[] wordMarkers,
            Color32 defaultCol,
            Color32 highlightCol,
            Color32 doneCol,
            float transitionSeconds = 0.08f,
            int version = CurrentSchemaVersion)
        {
            var asset = CreateInstance<UniLyricData>();
            asset.schemaVersion = version;
            asset.audioClip = clip;
            asset.lyricsText = lyrics ?? string.Empty;
            asset.markers = wordMarkers ?? Array.Empty<UniLyricMarker>();
            asset.defaultColor = defaultCol;
            asset.highlightColor = highlightCol;
            asset.doneColor = doneCol;
            asset.transitionDuration = Mathf.Max(0f, transitionSeconds);
            asset.MigrateIfNeeded();
            return asset;
        }

        /// <summary>
        /// Normalizes older or hand-authored data in-place so Runtime tolerates non-Editor assets safely.
        /// </summary>
        public void MigrateIfNeeded()
        {
            if (schemaVersion < CurrentSchemaVersion)
            {
                if (lyricsText == null)
                    lyricsText = string.Empty;

                if (markers == null)
                    markers = Array.Empty<UniLyricMarker>();

                if (transitionDuration < 0f)
                    transitionDuration = 0f;

                schemaVersion = CurrentSchemaVersion;
            }
        }

        /// <summary>
        /// Validates all Data contract invariants. Shared by both Runtime and Editor.
        /// Appends issues to <paramref name="results"/> (if non-null) and returns total issue count.
        /// </summary>
        public int Validate(List<UniLyricValidationIssue> results)
        {
            int count = 0;

            void Add(UniLyricValidationSeverity severity, int index, string message)
            {
                count++;
                results?.Add(new UniLyricValidationIssue(severity, index, message));
            }

            if (transitionDuration < 0f)
                Add(UniLyricValidationSeverity.Error, -1, "Transition duration must be >= 0.");

            string text = lyricsText ?? string.Empty;
            int textLength = text.Length;
            UniLyricMarker[] list = markers ?? Array.Empty<UniLyricMarker>();
            float clipLength = audioClip != null ? audioClip.length : -1f;

            for (int i = 0; i < list.Length; i++)
            {
                UniLyricMarker current = list[i];

                if (current.startTime < 0f)
                {
                    Add(UniLyricValidationSeverity.Error, i,
                        $"startTime ({current.startTime:0.###}s) must be >= 0.");
                }

                if (current.endTime < current.startTime)
                {
                    Add(UniLyricValidationSeverity.Error, i,
                        $"endTime ({current.endTime:0.###}s) must be >= startTime ({current.startTime:0.###}s).");
                }

                if (clipLength >= 0f && current.endTime > clipLength + 0.001f)
                {
                    Add(UniLyricValidationSeverity.Warning, i,
                        $"endTime ({current.endTime:0.###}s) exceeds AudioClip length ({clipLength:0.###}s).");
                }

                if (current.charStart < 0 || current.charLength < 1 || current.charStart + current.charLength > textLength)
                {
                    Add(UniLyricValidationSeverity.Error, i,
                        $"Character range [{current.charStart}, {current.charStart + current.charLength}) is outside lyrics length ({textLength}).");
                }

                if (i > 0)
                {
                    UniLyricMarker prev = list[i - 1];
                    if (current.startTime < prev.startTime)
                    {
                        Add(UniLyricValidationSeverity.Error, i,
                            $"startTime ({current.startTime:0.###}s) is earlier than previous marker startTime ({prev.startTime:0.###}s).");
                    }
                    else if (current.startTime < prev.endTime)
                    {
                        Add(UniLyricValidationSeverity.Error, i,
                            $"startTime ({current.startTime:0.###}s) overlaps previous marker endTime ({prev.endTime:0.###}s).");
                    }
                }

                int curStart = current.charStart;
                int curEnd = current.charStart + current.charLength;
                if (current.charLength >= 1)
                {
                    for (int j = 0; j < i; j++)
                    {
                        UniLyricMarker other = list[j];
                        if (other.charLength < 1)
                            continue;

                        int otherStart = other.charStart;
                        int otherEnd = other.charStart + other.charLength;
                        if (curStart < otherEnd && otherStart < curEnd)
                        {
                            Add(UniLyricValidationSeverity.Error, i,
                                $"Character span [{curStart}, {curEnd}) overlaps marker #{j} [{otherStart}, {otherEnd}).");
                            break;
                        }
                    }
                }
            }

            return count;
        }

        private void OnEnable()
        {
            MigrateIfNeeded();
        }

        private void OnValidate()
        {
            if (transitionDuration < 0f)
                transitionDuration = 0f;

            MigrateIfNeeded();
        }
    }
}
