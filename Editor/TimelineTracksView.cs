// Editor-only. Will NOT be included in player builds.
using System;
using UnityEditor;
using UnityEngine;

namespace UniLyricSync.Editor
{
    /// <summary>
    /// Renders and handles input for the Ruler, Audio Track, and Trigger Track.
    /// Uses GUI.BeginClip to prevent zoomed markers/playheads from overlapping the label column,
    /// and enforces marker wordIndex and selection invariants on add/drag/delete.
    /// </summary>
    [Serializable]
    internal sealed class TimelineTracksView
    {
        private const float MarkerWidth = 2f;
        private const float MarkerHitW = 12f;

        [SerializeField] private int _selectedMarker = -1;

        private int _draggingMarkerWordIndex = -1;
        private bool _isDragging;
        private bool _isScrubbing;

        private GUIStyle _trackLabelStyle;

        public int SelectedMarker
        {
            get => _selectedMarker;
            set => _selectedMarker = value;
        }

        public void ResetInteraction()
        {
            _selectedMarker = -1;
            _draggingMarkerWordIndex = -1;
            _isDragging = false;
            _isScrubbing = false;
        }

        public void ClampSelection(UniLyricData data)
        {
            if (data == null || data.markers == null || _selectedMarker >= data.markers.Count)
                _selectedMarker = -1;
        }

        public static int FindMarkerIndexByWordIndex(UniLyricData data, int wordIndex)
        {
            if (data == null || data.markers == null) return -1;
            for (int i = 0; i < data.markers.Count; i++)
            {
                if (data.markers[i].wordIndex == wordIndex)
                    return i;
            }
            return -1;
        }

        // ══════════════════════════════════════════════════════════════════════
        // RULER
        // ══════════════════════════════════════════════════════════════════════
        public void DrawRuler(
            Rect rulerRect,
            float windowWidth,
            float labelWidth,
            UniLyricData data,
            TimelineViewport viewport,
            float playheadTime)
        {
            if (Event.current.type != EventType.Repaint) return;

            EditorGUI.DrawRect(new Rect(0f, rulerRect.y, windowWidth, rulerRect.height),
                               new Color(0.15f, 0.15f, 0.15f, 1f));
            EditorGUI.DrawRect(new Rect(0f, rulerRect.y, labelWidth, rulerRect.height),
                               new Color(0.18f, 0.18f, 0.18f, 1f));

            if (data == null || data.audioClip == null || data.audioClip.length <= 0f)
                return;

            float duration = data.audioClip.length;
            float tickStep = viewport.ChooseTickStep(duration, rulerRect.width);
            Color tickColor = new Color(0.55f, 0.55f, 0.55f, 1f);

            GUI.BeginClip(rulerRect);
            for (float t = 0f; t <= duration + 0.001f; t += tickStep)
            {
                float localX = viewport.TimeToX(t, rulerRect, duration) - rulerRect.x;
                if (localX < -50f || localX > rulerRect.width + 50f) continue;

                EditorGUI.DrawRect(
                    new Rect(localX, rulerRect.height * 0.55f, 0.5f, rulerRect.height * 0.45f),
                    tickColor);

                GUI.color = new Color(0.65f, 0.65f, 0.65f);
                GUI.Label(new Rect(localX + 2f, 2f, 48f, 14f),
                          TimelineViewport.FormatTime(t), EditorStyles.miniLabel);
                GUI.color = Color.white;
            }

            DrawPlayheadLineLocal(rulerRect, duration, viewport, playheadTime);
            GUI.EndClip();
        }

        // ══════════════════════════════════════════════════════════════════════
        // AUDIO TRACK
        // ══════════════════════════════════════════════════════════════════════
        public void DrawAudioTrack(
            Rect audioTrackRect,
            Rect labelRect,
            float windowWidth,
            UniLyricData data,
            TimelineViewport viewport,
            float playheadTime,
            Action requestBake)
        {
            if (Event.current.type != EventType.Repaint) return;
            EnsureStyles();

            EditorGUI.DrawRect(new Rect(0f, audioTrackRect.y, windowWidth, audioTrackRect.height),
                               new Color(0.13f, 0.19f, 0.28f, 1f));

            EditorGUI.DrawRect(labelRect, new Color(0.16f, 0.16f, 0.16f, 1f));
            GUI.Label(new Rect(labelRect.x + 8f, labelRect.y + 6f, labelRect.width - 10f, 16f),
                      "Audio", _trackLabelStyle);

            AudioClip clip = data != null ? data.audioClip : null;
            if (clip != null)
            {
                GUI.Label(new Rect(labelRect.x + 8f, labelRect.y + 22f, labelRect.width - 10f, 14f),
                          clip.name, EditorStyles.miniLabel);
            }

            Texture2D waveform = clip != null ? UniLyricWaveformBaker.GetCached(clip) : null;
            if (waveform != null)
            {
                Rect uvRect = viewport.GetUVRect();
                GUI.DrawTextureWithTexCoords(audioTrackRect, waveform, uvRect);
            }
            else if (clip != null)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.4f);
                GUI.Label(new Rect(audioTrackRect.x + 12f, audioTrackRect.y + 24f, 300f, 20f),
                          "Baking waveform…");
                GUI.color = Color.white;
                requestBake?.Invoke();
            }
            else
            {
                GUI.color = new Color(1f, 1f, 1f, 0.25f);
                GUI.Label(new Rect(audioTrackRect.x + 12f, audioTrackRect.y + 24f, 300f, 20f),
                          "← assign an AudioClip");
                GUI.color = Color.white;
            }

            if (clip != null)
            {
                GUI.color = new Color(0.35f, 0.65f, 0.95f, 1f);
                GUI.Label(new Rect(audioTrackRect.x + 8f, audioTrackRect.y + 4f, 300f, 16f),
                          $"{clip.name}  ·  {clip.length:F1}s",
                          EditorStyles.miniBoldLabel);
                GUI.color = Color.white;

                GUI.BeginClip(audioTrackRect);
                DrawPlayheadLineLocal(audioTrackRect, clip.length, viewport, playheadTime);
                GUI.EndClip();
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        // TRIGGER TRACK
        // ══════════════════════════════════════════════════════════════════════
        public void DrawTriggerTrack(
            Rect triggerTrackRect,
            Rect labelRect,
            float windowWidth,
            UniLyricData data,
            TimelineViewport viewport,
            float playheadTime)
        {
            if (Event.current.type != EventType.Repaint || data == null) return;
            EnsureStyles();

            EditorGUI.DrawRect(new Rect(0f, triggerTrackRect.y, windowWidth, triggerTrackRect.height),
                               new Color(0.15f, 0.17f, 0.13f, 1f));

            EditorGUI.DrawRect(labelRect, new Color(0.16f, 0.16f, 0.16f, 1f));
            GUI.Label(new Rect(labelRect.x + 8f, labelRect.y + 6f, labelRect.width - 10f, 16f),
                      "Triggers", _trackLabelStyle);
            GUI.color = new Color(0.7f, 0.7f, 0.7f);
            GUI.Label(new Rect(labelRect.x + 8f, labelRect.y + 22f, labelRect.width - 10f, 14f),
                      $"{data.markers.Count} markers", EditorStyles.miniLabel);
            GUI.color = Color.white;

            if (data.markers.Count == 0 && data.audioClip != null)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.3f);
                GUI.Label(new Rect(triggerTrackRect.x + triggerTrackRect.width * 0.5f - 80f,
                                   triggerTrackRect.y + 15f, 160f, 18f),
                          "click to add trigger", EditorStyles.centeredGreyMiniLabel);
                GUI.color = Color.white;
            }

            float clipLength = data.audioClip != null ? data.audioClip.length : 0f;

            GUI.BeginClip(triggerTrackRect);
            if (clipLength > 0f)
            {
                for (int i = 0; i < data.markers.Count; i++)
                    DrawMarkerLocal(i, triggerTrackRect, clipLength, data, viewport);

                if (data.endMarkerTime > 0f)
                {
                    float ex = viewport.TimeToX(data.endMarkerTime, triggerTrackRect, clipLength) - triggerTrackRect.x;
                    EditorGUI.DrawRect(new Rect(ex - 1f, 0f, 2f, triggerTrackRect.height),
                                       new Color(0.4f, 0.85f, 1f, 0.9f));
                    GUI.color = new Color(0.4f, 0.85f, 1f);
                    GUI.Label(new Rect(ex + 3f, 2f, 40f, 14f), "END", EditorStyles.miniLabel);
                    GUI.color = Color.white;
                }

                DrawPlayheadLineLocal(triggerTrackRect, clipLength, viewport, playheadTime);
            }
            GUI.EndClip();

            EditorGUI.DrawRect(new Rect(0f, triggerTrackRect.yMax - 0.5f, windowWidth, 0.5f),
                               new Color(0f, 0f, 0f, 0.5f));
        }

        // ══════════════════════════════════════════════════════════════════════
        // INPUT HANDLING
        // ══════════════════════════════════════════════════════════════════════
        public void HandleEvents(
            Rect rulerRect,
            Rect audioTrackRect,
            Rect triggerTrackRect,
            float windowWidth,
            float windowHeight,
            float labelWidth,
            UniLyricData data,
            TimelineViewport viewport,
            EditorAudioPreview audio,
            Action repaint)
        {
            if (data == null || data.audioClip == null || data.audioClip.length <= 0f)
                return;

            Event e = Event.current;
            float clipLength = data.audioClip.length;

            // ScrollWheel zoom / pan
            if (e.type == EventType.ScrollWheel
                && new Rect(labelWidth, 0f, windowWidth - labelWidth, windowHeight).Contains(e.mousePosition))
            {
                if (e.alt)
                    viewport.Pan(e.delta.y * 0.01f);
                else
                    viewport.ZoomAroundMouse(e.mousePosition.x, audioTrackRect, clipLength, e.delta.y);

                e.Use();
                repaint?.Invoke();
                return;
            }

            // Scrubbing in ruler or audio track
            bool inScrubZone = rulerRect.Contains(e.mousePosition) || audioTrackRect.Contains(e.mousePosition);
            if (e.type == EventType.MouseDown && e.button == 0 && inScrubZone)
            {
                _isScrubbing = true;
                float t = viewport.XToTime(e.mousePosition.x, audioTrackRect, clipLength);
                audio.ScrubTo(data.audioClip, t);
                repaint?.Invoke();
                e.Use();
                return;
            }

            if (_isScrubbing)
            {
                if (e.type == EventType.MouseDrag)
                {
                    float t = viewport.XToTime(e.mousePosition.x, audioTrackRect, clipLength);
                    audio.ScrubTo(data.audioClip, t);
                    repaint?.Invoke();
                    e.Use();
                    return;
                }
                if (e.type == EventType.MouseUp)
                {
                    _isScrubbing = false;
                    e.Use();
                    return;
                }
            }

            // Dragging a trigger marker
            if (_isDragging && _draggingMarkerWordIndex >= 0)
            {
                if (e.type == EventType.MouseDrag)
                {
                    float newTime = viewport.XToTime(e.mousePosition.x, audioTrackRect, clipLength);
                    int idx = FindMarkerIndexByWordIndex(data, _draggingMarkerWordIndex);
                    if (idx >= 0)
                    {
                        Undo.RecordObject(data, "Move Trigger");
                        UniLyricMarker marker = data.markers[idx];
                        marker.time = newTime;
                        data.markers[idx] = marker;
                        EditorUtility.SetDirty(data);
                        repaint?.Invoke();
                    }
                    e.Use();
                }
                else if (e.type == EventType.MouseUp)
                {
                    Undo.RecordObject(data, "Move Trigger");
                    data.SortMarkers();
                    _selectedMarker = FindMarkerIndexByWordIndex(data, _draggingMarkerWordIndex);
                    EditorUtility.SetDirty(data);

                    _isDragging = false;
                    _draggingMarkerWordIndex = -1;
                    repaint?.Invoke();
                    e.Use();
                }
                return;
            }

            if (!triggerTrackRect.Contains(e.mousePosition))
                return;

            // Left-click: select/drag existing marker, or add new marker
            if (e.type == EventType.MouseDown && e.button == 0)
            {
                int hit = HitTestMarker(e.mousePosition.x, audioTrackRect, clipLength, data, viewport);
                if (hit >= 0)
                {
                    _selectedMarker = hit;
                    _draggingMarkerWordIndex = data.markers[hit].wordIndex;
                    _isDragging = true;
                }
                else
                {
                    AddMarkerAt(data, viewport.XToTime(e.mousePosition.x, audioTrackRect, clipLength));
                }
                repaint?.Invoke();
                e.Use();
                return;
            }

            // Right-click: delete marker
            if (e.type == EventType.MouseDown && e.button == 1)
            {
                int hit = HitTestMarker(e.mousePosition.x, audioTrackRect, clipLength, data, viewport);
                if (hit >= 0)
                {
                    GenericMenu menu = new GenericMenu();
                    int capturedHit = hit;
                    menu.AddItem(new GUIContent("Delete Trigger"), false, () =>
                    {
                        if (data == null || capturedHit < 0 || capturedHit >= data.markers.Count)
                            return;

                        Undo.RecordObject(data, "Delete Trigger");
                        data.markers.RemoveAt(capturedHit);
                        EditorUtility.SetDirty(data);

                        if (_selectedMarker == capturedHit)
                            _selectedMarker = -1;
                        else if (_selectedMarker > capturedHit)
                            _selectedMarker--;

                        repaint?.Invoke();
                    });
                    menu.ShowAsContext();
                    e.Use();
                }
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        // HELPERS
        // ══════════════════════════════════════════════════════════════════════
        private void AddMarkerAt(UniLyricData data, float time)
        {
            string[] words = data.Words;
            int nextWordIdx = FindFirstUnusedWordIndex(data, words.Length);

            if (nextWordIdx < 0)
            {
                Debug.LogWarning("[UniLyricSync] All words already have triggers. " +
                                 "Add more words in 'Set Lyrics' first.");
                return;
            }

            Undo.RecordObject(data, "Add Trigger");
            data.markers.Add(new UniLyricMarker(time, nextWordIdx, words[nextWordIdx]));
            data.SortMarkers();
            _selectedMarker = FindMarkerIndexByWordIndex(data, nextWordIdx);
            EditorUtility.SetDirty(data);
        }

        private static int FindFirstUnusedWordIndex(UniLyricData data, int wordCount)
        {
            for (int w = 0; w < wordCount; w++)
            {
                if (FindMarkerIndexByWordIndex(data, w) < 0)
                    return w;
            }
            return -1;
        }

        private static int HitTestMarker(
            float mouseX,
            Rect trackRect,
            float clipLength,
            UniLyricData data,
            TimelineViewport viewport)
        {
            for (int i = 0; i < data.markers.Count; i++)
            {
                float mx = viewport.TimeToX(data.markers[i].time, trackRect, clipLength);
                if (Mathf.Abs(mouseX - mx) <= MarkerHitW * 0.5f)
                    return i;
            }
            return -1;
        }

        private void DrawMarkerLocal(
            int index,
            Rect triggerTrackRect,
            float clipLength,
            UniLyricData data,
            TimelineViewport viewport)
        {
            UniLyricMarker m = data.markers[index];
            float localX = viewport.TimeToX(m.time, triggerTrackRect, clipLength) - triggerTrackRect.x;
            if (localX < -120f || localX > triggerTrackRect.width + 120f)
                return;

            bool selected = index == _selectedMarker;
            Color barCol = selected ? new Color(1f, 0.85f, 0.2f) : new Color(0.9f, 0.75f, 0.1f);

            EditorGUI.DrawRect(
                new Rect(localX - MarkerWidth * 0.5f, 0f, MarkerWidth, triggerTrackRect.height),
                barCol);

            float dSize = selected ? 7f : 5f;
            DrawDiamond(new Vector2(localX, 4f), dSize, barCol);

            if (!string.IsNullOrEmpty(m.word))
            {
                float tagW = m.word.Length * 7f + 10f;
                Rect tagRect = new Rect(localX + 4f, 10f, tagW, 16f);

                EditorGUI.DrawRect(tagRect, selected
                    ? new Color(0.95f, 0.8f, 0.15f)
                    : new Color(0.7f, 0.6f, 0.1f));

                GUI.color = new Color(0.1f, 0.08f, 0f);
                GUI.Label(tagRect, m.word, EditorStyles.miniLabel);
                GUI.color = Color.white;
            }
        }

        private static void DrawPlayheadLineLocal(
            Rect trackRect,
            float clipLength,
            TimelineViewport viewport,
            float playheadTime)
        {
            float localX = viewport.TimeToX(playheadTime, trackRect, clipLength) - trackRect.x;
            if (localX < -2f || localX > trackRect.width + 2f)
                return;

            EditorGUI.DrawRect(
                new Rect(localX - 0.75f, 0f, 1.5f, trackRect.height),
                new Color(1f, 0.4f, 0.15f, 0.9f));
        }

        private static void DrawDiamond(Vector2 centre, float halfSize, Color col)
        {
            EditorGUI.DrawRect(new Rect(centre.x - halfSize, centre.y - 1f, halfSize * 2f, 2f), col);
            EditorGUI.DrawRect(new Rect(centre.x - 1f, centre.y - halfSize, 2f, halfSize * 2f), col);
        }

        private void EnsureStyles()
        {
            if (_trackLabelStyle != null) return;
            _trackLabelStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = new Color(0.75f, 0.75f, 0.75f) },
                fontStyle = FontStyle.Bold,
                fontSize = 10
            };
        }
    }
}
