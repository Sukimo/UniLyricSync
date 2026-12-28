using System;
using TMPro;
using UnityEngine;

namespace UniLyricSync
{
    /// <summary>
    /// Stateless, zero-allocation evaluation logic for word timing and highlight colours.
    /// Shared by both <see cref="UniLyricPlayer"/> (Runtime) and the Editor preview window so
    /// preview fidelity matches the shipped player exactly.
    /// </summary>
    public static class UniLyricEvaluator
    {
        /// <summary>
        /// Returns the duration of the track in seconds (AudioClip length if assigned, otherwise the latest marker endTime).
        /// </summary>
        public static float GetTrackDuration(UniLyricData data)
        {
            if (data == null)
                return 0f;

            if (data.AudioClip != null && data.AudioClip.length > 0f)
                return data.AudioClip.length;

            UniLyricMarker[] markers = data.Markers;
            float maxEnd = 0f;
            for (int i = 0; i < markers.Length; i++)
            {
                if (markers[i].endTime > maxEnd)
                    maxEnd = markers[i].endTime;
            }

            return maxEnd;
        }

        /// <summary>
        /// Evaluates the highlight colour of a single word marker at <paramref name="time"/> seconds,
        /// smoothly blending default -> highlight -> done according to <paramref name="transitionDuration"/>.
        /// </summary>
        public static Color32 EvaluateWordColor(
            in UniLyricMarker marker,
            float time,
            Color32 defaultCol,
            Color32 highlightCol,
            Color32 doneCol,
            float transitionDuration)
        {
            float start = marker.startTime;
            float end = marker.endTime >= start ? marker.endTime : start;

            if (time < start)
                return defaultCol;

            if (transitionDuration <= 0f)
                return time <= end ? highlightCol : doneCol;

            if (time <= end)
            {
                float wordDuration = end - start;
                float fadeIn = wordDuration > 0f ? Mathf.Min(transitionDuration, wordDuration) : 0f;
                if (fadeIn > 0f && time < start + fadeIn)
                {
                    float t = SmoothStep01((time - start) / fadeIn);
                    return Color32.Lerp(defaultCol, highlightCol, t);
                }

                return highlightCol;
            }

            float elapsedAfter = time - end;
            if (elapsedAfter < transitionDuration)
            {
                float t = SmoothStep01(elapsedAfter / transitionDuration);
                return Color32.Lerp(highlightCol, doneCol, t);
            }

            return doneCol;
        }

        /// <summary>
        /// Evaluates all word colours into a caller-owned buffer and outputs the currently active word index (-1 if none).
        /// Tolerates unsorted or empty marker arrays safely.
        /// </summary>
        public static void EvaluateAllWordColors(
            UniLyricData data,
            float time,
            Color32[] destinationBuffer,
            out int activeWordIndex)
        {
            activeWordIndex = -1;
            if (data == null)
                return;

            UniLyricMarker[] markers = data.Markers;
            int count = markers.Length;
            if (count == 0)
                return;

            Color32 defaultCol = data.DefaultColor;
            Color32 highlightCol = data.HighlightColor;
            Color32 doneCol = data.DoneColor;
            float transition = data.TransitionDuration;
            int writeCount = destinationBuffer != null ? Mathf.Min(count, destinationBuffer.Length) : 0;

            for (int i = 0; i < count; i++)
            {
                UniLyricMarker marker = markers[i];
                float end = marker.endTime >= marker.startTime ? marker.endTime : marker.startTime;

                if (time >= marker.startTime && time <= end)
                    activeWordIndex = i;

                if (i < writeCount)
                    destinationBuffer[i] = EvaluateWordColor(in marker, time, defaultCol, highlightCol, doneCol, transition);
            }
        }

        /// <summary>
        /// Rebuilds a UTF-16 character-index-to-marker-index lookup table for O(characterCount) per-frame TMP updates.
        /// Call when the data asset or lyrics string changes.
        /// </summary>
        public static void BuildCharToMarkerMap(UniLyricData data, ref int[] charToMarkerMap)
        {
            if (data == null)
            {
                charToMarkerMap = Array.Empty<int>();
                return;
            }

            string lyrics = data.LyricsText;
            int length = lyrics.Length;
            if (charToMarkerMap == null || charToMarkerMap.Length != length)
                charToMarkerMap = length > 0 ? new int[length] : Array.Empty<int>();

            for (int i = 0; i < length; i++)
                charToMarkerMap[i] = -1;

            UniLyricMarker[] markers = data.Markers;
            for (int m = 0; m < markers.Length; m++)
            {
                UniLyricMarker marker = markers[m];
                if (marker.charLength <= 0)
                    continue;

                int start = marker.charStart < 0 ? 0 : marker.charStart;
                int end = marker.charStart + marker.charLength;
                if (end > length)
                    end = length;

                for (int c = start; c < end; c++)
                    charToMarkerMap[c] = m;
            }
        }

        /// <summary>
        /// Applies evaluated word colours directly to a <see cref="TMP_Text"/> vertex colour buffer with zero GC allocations.
        /// Assumes <see cref="TMP_Text.ForceMeshUpdate"/> was already called after assigning the lyrics text.
        /// </summary>
        public static void ApplyColorsToTMP(
            TMP_Text targetText,
            Color32 defaultColor,
            Color32[] wordColors,
            int[] charToMarkerMap)
        {
            if (targetText == null)
                return;

            TMP_TextInfo textInfo = targetText.textInfo;
            if (textInfo == null || textInfo.characterCount == 0)
                return;

            int charCount = textInfo.characterCount;
            int mapLength = charToMarkerMap != null ? charToMarkerMap.Length : 0;
            int wordCount = wordColors != null ? wordColors.Length : 0;
            TMP_CharacterInfo[] charInfos = textInfo.characterInfo;
            TMP_MeshInfo[] meshInfos = textInfo.meshInfo;

            for (int i = 0; i < charCount; i++)
            {
                if (!charInfos[i].isVisible)
                    continue;

                int srcIndex = charInfos[i].index;
                Color32 color = defaultColor;
                if (srcIndex >= 0 && srcIndex < mapLength)
                {
                    int markerIdx = charToMarkerMap[srcIndex];
                    if (markerIdx >= 0 && markerIdx < wordCount)
                        color = wordColors[markerIdx];
                }

                int materialIndex = charInfos[i].materialReferenceIndex;
                int vertexIndex = charInfos[i].vertexIndex;
                Color32[] vertexColors = meshInfos[materialIndex].colors32;
                if (vertexColors == null || vertexIndex + 3 >= vertexColors.Length)
                    continue;

                vertexColors[vertexIndex] = color;
                vertexColors[vertexIndex + 1] = color;
                vertexColors[vertexIndex + 2] = color;
                vertexColors[vertexIndex + 3] = color;
            }

            targetText.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
        }

        /// <summary>
        /// Safely extracts the substring referenced by <paramref name="marker"/> from <paramref name="lyrics"/>.
        /// </summary>
        public static string GetMarkerSubstring(string lyrics, in UniLyricMarker marker)
        {
            if (string.IsNullOrEmpty(lyrics) || marker.charStart < 0 || marker.charLength <= 0)
                return string.Empty;

            if (marker.charStart >= lyrics.Length)
                return string.Empty;

            int len = Mathf.Min(marker.charLength, lyrics.Length - marker.charStart);
            return lyrics.Substring(marker.charStart, len);
        }

        private static float SmoothStep01(float x)
        {
            if (x <= 0f) return 0f;
            if (x >= 1f) return 1f;
            return x * x * (3f - 2f * x);
        }
    }
}
