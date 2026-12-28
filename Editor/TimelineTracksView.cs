// Editor-only. Will NOT be included in player builds.
using System;
using UnityEditor;
using UnityEngine;

namespace UniLyricSync.Editor
{
    /// <summary>
    /// Type A Timeline layout: separate Ruler, Audio Track (waveform + scrubbing), and Trigger Track (range markers),
    /// plus a horizontal scrollbar. All marker mutations flow through <see cref="SerializedProperty"/>.
    /// </summary>
    internal sealed class TimelineTracksView
    {
        public const float LabelWidth = 90f;
        private const float RulerHeight = 22f;
        private const float AudioTrackHeight = 72f;
        private const float TriggerTrackHeight = 54f;
        private const float ScrollbarHeight = 14f;
        private const float HandleWidth = 10f;
        private const float MinMarkerDuration = 0.02f;

        private enum DragMode
        {
            None,
            Scrub,
            MoveStartPin,
            MoveMarker,
            ResizeStart,
            ResizeEnd
        }

        private DragMode _dragMode = DragMode.None;
        private int _dragMarkerIndex = -1;
        private float _dragStartMouseTime;
        private float _dragOrigStartTime;
        private float _dragOrigEndTime;

        private GUIStyle _trackLabelStyle;
        private GUIStyle _clippedMiniLabel;
        private GUIStyle _markerLabelStyle;

        public float LastTrackWidth { get; private set; } = 400f;

        public void ResetInteraction()
        {
            _dragMode = DragMode.None;
            _dragMarkerIndex = -1;
        }

        public void DrawAndHandleLayout(
            UniLyricData data,
            SerializedObject serializedObject,
            SerializedProperty markersProp,
            TimelineViewport viewport,
            float duration,
            ref float playheadTime,
            ref float startPinTime,
            ref int selectedMarkerIndex,
            bool isPlaying,
            Action<float> onScrubPlayhead,
            Action<float> onAddMarkerAtTime,
            Action<int> onDeleteMarker,
            Action onSortMarkers,
            Action onScheduleWaveformBake,
            Action repaint)
        {
            EnsureStyles();

            float totalHeight = RulerHeight + AudioTrackHeight + TriggerTrackHeight + ScrollbarHeight + 4f;
            Rect outerRect = GUILayoutUtility.GetRect(10f, totalHeight, GUILayout.ExpandWidth(true));

            float trackX = outerRect.x + LabelWidth;
            float trackW = Mathf.Max(60f, outerRect.width - LabelWidth);
            if (Event.current.type == EventType.Repaint)
                LastTrackWidth = trackW;

            float y = outerRect.y;
            Rect rulerLabelRect = new Rect(outerRect.x, y, LabelWidth, RulerHeight);
            Rect rulerRect = new Rect(trackX, y, trackW, RulerHeight);
            y += RulerHeight;

            Rect audioLabelRect = new Rect(outerRect.x, y, LabelWidth, AudioTrackHeight);
            Rect audioRect = new Rect(trackX, y, trackW, AudioTrackHeight);
            y += AudioTrackHeight;

            Rect triggerLabelRect = new Rect(outerRect.x, y, LabelWidth, TriggerTrackHeight);
            Rect triggerRect = new Rect(trackX, y, trackW, TriggerTrackHeight);
            y += TriggerTrackHeight + 2f;

            Rect scrollRect = new Rect(trackX, y, trackW, ScrollbarHeight);

            float safeDuration = Mathf.Max(1f, duration);
            float contentWidth = viewport.GetContentWidth(trackW, safeDuration);
            float maxScroll = Mathf.Max(0f, contentWidth - trackW);
            viewport.ClampScroll(maxScroll);
            startPinTime = Mathf.Clamp(startPinTime, 0f, safeDuration);

            // Draw sections
            DrawRuler(rulerLabelRect, rulerRect, viewport, safeDuration, playheadTime, startPinTime);
            DrawAudioTrack(audioLabelRect, audioRect, data, viewport, safeDuration, playheadTime, startPinTime, onScheduleWaveformBake);
            DrawTriggerTrack(triggerLabelRect, triggerRect, data, viewport, safeDuration, playheadTime, startPinTime, selectedMarkerIndex);

            // Bottom separator & scrollbar
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(new Rect(outerRect.x, triggerRect.yMax - 0.5f, outerRect.width, 0.5f),
                    new Color(0f, 0f, 0f, 0.5f));
            }

            if (maxScroll > 0f)
                viewport.ScrollX = GUI.HorizontalScrollbar(scrollRect, viewport.ScrollX, trackW, 0f, contentWidth);

            // Input
            HandleEvents(
                rulerRect,
                audioRect,
                triggerRect,
                data,
                serializedObject,
                markersProp,
                viewport,
                safeDuration,
                maxScroll,
                ref playheadTime,
                ref startPinTime,
                ref selectedMarkerIndex,
                isPlaying,
                onScrubPlayhead,
                onAddMarkerAtTime,
                onDeleteMarker,
                onSortMarkers,
                repaint);
        }

        // ══════════════════════════════════════════════════════════════════════
        // RULER
        // ══════════════════════════════════════════════════════════════════════
        private void DrawRuler(
            Rect labelRect,
            Rect rulerRect,
            TimelineViewport viewport,
            float duration,
            float playheadTime,
            float startPinTime)
        {
            if (Event.current.type != EventType.Repaint)
                return;

            EditorGUI.DrawRect(labelRect, new Color(0.18f, 0.18f, 0.18f, 1f));
            EditorGUI.DrawRect(rulerRect, new Color(0.15f, 0.16f, 0.18f, 1f));

            float step = viewport.ChooseTickStep(rulerRect.width);
            float startSec = Mathf.Floor(Mathf.Max(0f, viewport.ScreenXToTime(rulerRect, rulerRect.x)) / step) * step;
            float endSec = Mathf.Min(duration + step, viewport.ScreenXToTime(rulerRect, rulerRect.xMax) + step);
            Color tickColor = new Color(0.55f, 0.58f, 0.62f, 1f);

            GUI.BeginClip(rulerRect);
            for (float t = startSec; t <= endSec + 0.0001f; t += step)
            {
                float localX = viewport.TimeToScreenX(rulerRect, t) - rulerRect.x;
                if (localX < -50f || localX > rulerRect.width + 50f)
                    continue;

                EditorGUI.DrawRect(new Rect(localX, rulerRect.height * 0.55f, 1f, rulerRect.height * 0.45f), tickColor);
                GUI.color = new Color(0.70f, 0.72f, 0.75f);
                GUI.Label(new Rect(localX + 3f, 2f, 54f, 14f), TimelineViewport.FormatTime(t), EditorStyles.miniLabel);
                GUI.color = Color.white;
            }

            // Start Pin handle (green)
            float pinLocalX = viewport.TimeToScreenX(rulerRect, startPinTime) - rulerRect.x;
            if (pinLocalX >= -8f && pinLocalX <= rulerRect.width + 8f)
            {
                EditorGUI.DrawRect(new Rect(pinLocalX - 1f, 0f, 2f, rulerRect.height), new Color(0.20f, 0.85f, 0.45f, 0.85f));
                EditorGUI.DrawRect(new Rect(pinLocalX - 5f, 1f, 10f, 11f), new Color(0.20f, 0.85f, 0.45f, 1f));
            }

            DrawPlayheadLocal(rulerRect, viewport, playheadTime);
            GUI.EndClip();
        }

        // ══════════════════════════════════════════════════════════════════════
        // AUDIO TRACK
        // ══════════════════════════════════════════════════════════════════════
        private void DrawAudioTrack(
            Rect labelRect,
            Rect audioRect,
            UniLyricData data,
            TimelineViewport viewport,
            float duration,
            float playheadTime,
            float startPinTime,
            Action onScheduleWaveformBake)
        {
            if (Event.current.type != EventType.Repaint)
                return;

            EditorGUI.DrawRect(labelRect, new Color(0.16f, 0.16f, 0.16f, 1f));
            EditorGUI.DrawRect(audioRect, new Color(0.12f, 0.17f, 0.25f, 1f));

            GUI.Label(new Rect(labelRect.x + 8f, labelRect.y + 8f, labelRect.width - 12f, 16f), "Audio", _trackLabelStyle);

            AudioClip clip = data != null ? data.AudioClip : null;
            if (clip != null)
            {
                GUI.color = new Color(0.70f, 0.74f, 0.78f);
                GUI.Label(new Rect(labelRect.x + 8f, labelRect.y + 26f, labelRect.width - 12f, 14f), clip.name, _clippedMiniLabel);
                GUI.color = Color.white;
            }

            GUI.BeginClip(audioRect);
            if (clip != null)
            {
                Texture2D waveform = UniLyricWaveformBaker.GetCached(clip);
                if (waveform != null)
                {
                    float clipWidth = Mathf.Max(1f, clip.length * viewport.Zoom);
                    Rect waveRect = new Rect(-viewport.ScrollX, 0f, clipWidth, audioRect.height);
                    GUI.DrawTexture(waveRect, waveform, ScaleMode.StretchToFill);
                }
                else
                {
                    GUI.color = new Color(1f, 1f, 1f, 0.45f);
                    GUI.Label(new Rect(12f, 26f, 240f, 18f), "Baking waveform...");
                    GUI.color = Color.white;
                    onScheduleWaveformBake?.Invoke();
                }

                GUI.color = new Color(0.45f, 0.75f, 1f, 0.95f);
                GUI.Label(new Rect(8f, 4f, Mathf.Max(0f, audioRect.width - 16f), 16f),
                    $"{clip.name}  ·  {clip.length:F2}s", EditorStyles.miniBoldLabel);
                GUI.color = Color.white;
            }
            else
            {
                GUI.color = new Color(1f, 1f, 1f, 0.35f);
                GUI.Label(new Rect(12f, 26f, 280f, 18f), "Assign an AudioClip in the panel below (or preview silently)");
                GUI.color = Color.white;
            }

            DrawStartPinLocal(audioRect, viewport, startPinTime);
            DrawPlayheadLocal(audioRect, viewport, playheadTime);
            GUI.EndClip();

            EditorGUI.DrawRect(new Rect(labelRect.x, audioRect.yMax - 0.5f, labelRect.width + audioRect.width, 0.5f),
                new Color(0f, 0f, 0f, 0.45f));
        }

        // ══════════════════════════════════════════════════════════════════════
        // TRIGGER TRACK (RANGE MARKERS)
        // ══════════════════════════════════════════════════════════════════════
        private void DrawTriggerTrack(
            Rect labelRect,
            Rect triggerRect,
            UniLyricData data,
            TimelineViewport viewport,
            float duration,
            float playheadTime,
            float startPinTime,
            int selectedMarkerIndex)
        {
            if (data == null)
                return;

            bool isRepaint = Event.current.type == EventType.Repaint;

            if (isRepaint)
            {
                EditorGUI.DrawRect(labelRect, new Color(0.16f, 0.16f, 0.16f, 1f));
                EditorGUI.DrawRect(triggerRect, new Color(0.14f, 0.16f, 0.13f, 1f));

                GUI.Label(new Rect(labelRect.x + 8f, labelRect.y + 8f, labelRect.width - 12f, 16f), "Triggers", _trackLabelStyle);
                GUI.color = new Color(0.70f, 0.72f, 0.70f);
                GUI.Label(new Rect(labelRect.x + 8f, labelRect.y + 26f, labelRect.width - 12f, 14f),
                    $"{data.Markers.Length} markers", _clippedMiniLabel);
                GUI.color = Color.white;
            }

            UniLyricMarker[] markers = data.Markers;
            string lyrics = data.LyricsText;

            if (isRepaint && markers.Length == 0)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.32f);
                GUI.Label(triggerRect, "Click here to place word markers, or press Auto-Split Words", EditorStyles.centeredGreyMiniLabel);
                GUI.color = Color.white;
            }

            GUI.BeginClip(triggerRect);

            // Draw unselected markers first, then selected marker on top
            for (int i = 0; i < markers.Length; i++)
            {
                if (i == selectedMarkerIndex)
                    continue;
                DrawSingleMarkerLocal(triggerRect, markers[i], i, lyrics, viewport, selected: false, isRepaint);
            }

            if (selectedMarkerIndex >= 0 && selectedMarkerIndex < markers.Length)
                DrawSingleMarkerLocal(triggerRect, markers[selectedMarkerIndex], selectedMarkerIndex, lyrics, viewport, selected: true, isRepaint);

            if (isRepaint)
            {
                DrawStartPinLocal(triggerRect, viewport, startPinTime);
                DrawPlayheadLocal(triggerRect, viewport, playheadTime);
            }

            GUI.EndClip();
        }

        private void DrawSingleMarkerLocal(
            Rect triggerRect,
            UniLyricMarker m,
            int index,
            string lyrics,
            TimelineViewport viewport,
            bool selected,
            bool isRepaint)
        {
            float x0 = m.startTime * viewport.Zoom - viewport.ScrollX;
            float x1 = Mathf.Max(x0 + 6f, m.endTime * viewport.Zoom - viewport.ScrollX);
            if (x1 < 0f || x0 > triggerRect.width)
                return;

            var rect = new Rect(x0, 6f, x1 - x0, triggerRect.height - 12f);
            float handleW = Mathf.Min(HandleWidth, rect.width * 0.35f);
            var leftHandle = new Rect(rect.x - 2f, rect.y, handleW + 2f, rect.height);
            var rightHandle = new Rect(rect.xMax - handleW, rect.y, handleW + 2f, rect.height);

            EditorGUIUtility.AddCursorRect(leftHandle, MouseCursor.ResizeHorizontal);
            EditorGUIUtility.AddCursorRect(rightHandle, MouseCursor.ResizeHorizontal);
            if (selected)
            {
                var bodyRect = new Rect(leftHandle.xMax, rect.y, Mathf.Max(0f, rightHandle.x - leftHandle.xMax), rect.height);
                if (bodyRect.width > 0f)
                    EditorGUIUtility.AddCursorRect(bodyRect, MouseCursor.MoveArrow);
            }

            if (!isRepaint)
                return;

            Color fill = selected
                ? new Color(1f, 0.78f, 0.22f, 0.45f)
                : new Color(0.82f, 0.68f, 0.14f, 0.26f);
            Color border = selected
                ? new Color(1f, 0.88f, 0.35f, 1f)
                : new Color(0.92f, 0.78f, 0.20f, 0.85f);

            EditorGUI.DrawRect(rect, fill);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 2f, rect.height), border);
            EditorGUI.DrawRect(new Rect(rect.xMax - 2f, rect.y, 2f, rect.height), border);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1f), border);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), border);

            if (selected)
            {
                var gripColor = new Color(1f, 0.96f, 0.62f, 0.95f);
                float gripH = Mathf.Min(22f, rect.height * 0.55f);
                float gripY = rect.y + (rect.height - gripH) * 0.5f;
                EditorGUI.DrawRect(new Rect(rect.x + 1f, gripY, 3f, gripH), gripColor);
                EditorGUI.DrawRect(new Rect(rect.xMax - 4f, gripY, 3f, gripH), gripColor);
            }

            string word = UniLyricEvaluator.GetMarkerSubstring(lyrics, in m);
            string label = string.IsNullOrEmpty(word) ? $"#{index}" : word;
            GUI.Label(new Rect(rect.x + 6f, rect.y + 4f, Mathf.Max(0f, rect.width - 12f), rect.height - 8f),
                label, _markerLabelStyle);
        }

        // ══════════════════════════════════════════════════════════════════════
        // INPUT HANDLING
        // ══════════════════════════════════════════════════════════════════════
        private void HandleEvents(
            Rect rulerRect,
            Rect audioRect,
            Rect triggerRect,
            UniLyricData data,
            SerializedObject serializedObject,
            SerializedProperty markersProp,
            TimelineViewport viewport,
            float duration,
            float maxScroll,
            ref float playheadTime,
            ref float startPinTime,
            ref int selectedMarkerIndex,
            bool isPlaying,
            Action<float> onScrubPlayhead,
            Action<float> onAddMarkerAtTime,
            Action<int> onDeleteMarker,
            Action onSortMarkers,
            Action repaint)
        {
            Event e = Event.current;
            Vector2 mouse = e.mousePosition;

            bool overTracks = rulerRect.Contains(mouse) || audioRect.Contains(mouse) || triggerRect.Contains(mouse);

            // ScrollWheel: zoom around mouse (Alt + scroll to pan)
            if (e.type == EventType.ScrollWheel && overTracks)
            {
                if (e.alt)
                    viewport.Pan(e.delta.y * 28f, maxScroll);
                else
                    viewport.ZoomAroundMouse(mouse.x, audioRect, e.delta.y);

                e.Use();
                repaint?.Invoke();
                return;
            }

            if (e.type == EventType.MouseDown)
            {
                // Ruler: Right-click menu, Alt/Pin drag Start Pin, Left-click scrub
                if (rulerRect.Contains(mouse))
                {
                    GUI.FocusControl(null);
                    float clickedTime = Mathf.Clamp(viewport.ScreenXToTime(rulerRect, mouse.x), 0f, duration);

                    if (e.button == 1)
                    {
                        ShowRulerContextMenu(clickedTime, isPlaying, ref startPinTime, ref playheadTime, repaint);
                        e.Use();
                        return;
                    }

                    if (e.button == 0)
                    {
                        float pinX = viewport.TimeToScreenX(rulerRect, startPinTime);
                        if (e.alt || Mathf.Abs(mouse.x - pinX) <= 8f)
                        {
                            _dragMode = DragMode.MoveStartPin;
                            startPinTime = clickedTime;
                            if (!isPlaying)
                                playheadTime = startPinTime;
                        }
                        else
                        {
                            _dragMode = DragMode.Scrub;
                            onScrubPlayhead?.Invoke(clickedTime);
                        }

                        e.Use();
                        repaint?.Invoke();
                        return;
                    }
                }

                // Audio track: Left-click scrub (clean separation from markers)
                if (audioRect.Contains(mouse) && e.button == 0)
                {
                    GUI.FocusControl(null);
                    float clickedTime = Mathf.Clamp(viewport.ScreenXToTime(audioRect, mouse.x), 0f, duration);
                    _dragMode = DragMode.Scrub;
                    onScrubPlayhead?.Invoke(clickedTime);
                    e.Use();
                    repaint?.Invoke();
                    return;
                }

                // Trigger track: Select/Move/Resize marker, Add marker on empty space, Right-click delete
                if (triggerRect.Contains(mouse))
                {
                    GUI.FocusControl(null);
                    int hitIndex = HitTestMarker(triggerRect, mouse, data, viewport, selectedMarkerIndex, out DragMode hitMode);

                    if (e.button == 1 && hitIndex >= 0)
                    {
                        selectedMarkerIndex = hitIndex;
                        ShowMarkerContextMenu(hitIndex, serializedObject, onDeleteMarker, repaint);
                        e.Use();
                        return;
                    }

                    if (e.button == 0)
                    {
                        if (hitIndex >= 0)
                        {
                            selectedMarkerIndex = hitIndex;
                            _dragMarkerIndex = hitIndex;
                            _dragMode = hitMode;
                            _dragStartMouseTime = viewport.ScreenXToTime(triggerRect, mouse.x);

                            SerializedProperty elem = markersProp.GetArrayElementAtIndex(hitIndex);
                            _dragOrigStartTime = elem.FindPropertyRelative("startTime").floatValue;
                            _dragOrigEndTime = elem.FindPropertyRelative("endTime").floatValue;
                        }
                        else
                        {
                            float clickedTime = Mathf.Clamp(viewport.ScreenXToTime(triggerRect, mouse.x), 0f, duration);
                            onAddMarkerAtTime?.Invoke(clickedTime);
                        }

                        e.Use();
                        repaint?.Invoke();
                        return;
                    }
                }
            }
            else if (e.type == EventType.MouseDrag && _dragMode != DragMode.None)
            {
                float mouseTime = Mathf.Clamp(viewport.ScreenXToTime(triggerRect, mouse.x), 0f, duration);

                if (_dragMode == DragMode.Scrub)
                {
                    onScrubPlayhead?.Invoke(mouseTime);
                }
                else if (_dragMode == DragMode.MoveStartPin)
                {
                    startPinTime = mouseTime;
                    if (!isPlaying)
                        playheadTime = startPinTime;
                }
                else if (_dragMarkerIndex >= 0 && _dragMarkerIndex < markersProp.arraySize)
                {
                    SerializedProperty elem = markersProp.GetArrayElementAtIndex(_dragMarkerIndex);
                    SerializedProperty startProp = elem.FindPropertyRelative("startTime");
                    SerializedProperty endProp = elem.FindPropertyRelative("endTime");

                    // Clamp against adjacent markers so dragging/resizing cannot create overlaps
                    float minBound = _dragMarkerIndex > 0
                        ? markersProp.GetArrayElementAtIndex(_dragMarkerIndex - 1).FindPropertyRelative("endTime").floatValue
                        : 0f;
                    float maxBound = _dragMarkerIndex + 1 < markersProp.arraySize
                        ? markersProp.GetArrayElementAtIndex(_dragMarkerIndex + 1).FindPropertyRelative("startTime").floatValue
                        : duration;
                    maxBound = Mathf.Max(minBound + MinMarkerDuration, maxBound);

                    if (_dragMode == DragMode.MoveMarker)
                    {
                        float delta = mouseTime - _dragStartMouseTime;
                        float span = Mathf.Min(Mathf.Max(MinMarkerDuration, _dragOrigEndTime - _dragOrigStartTime), maxBound - minBound);
                        float newStart = Mathf.Clamp(_dragOrigStartTime + delta, minBound, Mathf.Max(minBound, maxBound - span));
                        startProp.floatValue = newStart;
                        endProp.floatValue = newStart + span;
                    }
                    else if (_dragMode == DragMode.ResizeStart)
                    {
                        float maxStart = Mathf.Max(minBound, _dragOrigEndTime - MinMarkerDuration);
                        startProp.floatValue = Mathf.Clamp(mouseTime, minBound, maxStart);
                    }
                    else if (_dragMode == DragMode.ResizeEnd)
                    {
                        float minEnd = Mathf.Min(maxBound, _dragOrigStartTime + MinMarkerDuration);
                        endProp.floatValue = Mathf.Clamp(mouseTime, minEnd, maxBound);
                    }
                }

                e.Use();
                repaint?.Invoke();
            }
            else if (e.type == EventType.MouseUp && _dragMode != DragMode.None)
            {
                if (_dragMode == DragMode.MoveMarker || _dragMode == DragMode.ResizeStart || _dragMode == DragMode.ResizeEnd)
                    onSortMarkers?.Invoke();

                _dragMode = DragMode.None;
                _dragMarkerIndex = -1;
                e.Use();
                repaint?.Invoke();
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        // HELPERS
        // ══════════════════════════════════════════════════════════════════════
        private static int HitTestMarker(
            Rect trackRect,
            Vector2 mousePos,
            UniLyricData data,
            TimelineViewport viewport,
            int selectedMarkerIndex,
            out DragMode mode)
        {
            mode = DragMode.None;
            UniLyricMarker[] markers = data.Markers;

            if (selectedMarkerIndex >= 0 && selectedMarkerIndex < markers.Length)
            {
                if (TryHitTestSingleMarker(trackRect, markers[selectedMarkerIndex], mousePos, viewport, out mode))
                    return selectedMarkerIndex;
            }

            for (int i = markers.Length - 1; i >= 0; i--)
            {
                if (i == selectedMarkerIndex)
                    continue;

                if (TryHitTestSingleMarker(trackRect, markers[i], mousePos, viewport, out mode))
                    return i;
            }

            return -1;
        }

        private static bool TryHitTestSingleMarker(
            Rect trackRect,
            UniLyricMarker m,
            Vector2 mousePos,
            TimelineViewport viewport,
            out DragMode mode)
        {
            mode = DragMode.None;
            float x0 = viewport.TimeToScreenX(trackRect, m.startTime);
            float x1 = Mathf.Max(x0 + 6f, viewport.TimeToScreenX(trackRect, m.endTime));
            float width = x1 - x0;
            float handleW = Mathf.Min(HandleWidth, width * 0.35f);

            if (mousePos.x < x0 - 2f || mousePos.x > x1 + 2f)
                return false;

            if (mousePos.x <= x0 + handleW)
                mode = DragMode.ResizeStart;
            else if (mousePos.x >= x1 - handleW)
                mode = DragMode.ResizeEnd;
            else
                mode = DragMode.MoveMarker;

            return true;
        }

        private void ShowRulerContextMenu(
            float clickedTime,
            bool isPlaying,
            ref float startPinTime,
            ref float playheadTime,
            Action repaint)
        {
            // Capture via callback to mutate window state safely
            float capturedTime = clickedTime;
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent($"Set Start Pin Here ({TimelineViewport.FormatTime(capturedTime)})"), false, () =>
            {
                UniLyricEditorState.StartPinTime = capturedTime;
                OnRulerPinMenuRequested?.Invoke(capturedTime);
                repaint?.Invoke();
            });
            menu.AddItem(new GUIContent("Reset Start Pin to 0:00.00"), false, () =>
            {
                UniLyricEditorState.StartPinTime = 0f;
                OnRulerPinMenuRequested?.Invoke(0f);
                repaint?.Invoke();
            });
            menu.ShowAsContext();
        }

        public event Action<float> OnRulerPinMenuRequested;

        private static void ShowMarkerContextMenu(
            int index,
            SerializedObject serializedObject,
            Action<int> onDeleteMarker,
            Action repaint)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Delete Marker"), false, () =>
            {
                serializedObject.Update();
                onDeleteMarker?.Invoke(index);
                serializedObject.ApplyModifiedProperties();
                repaint?.Invoke();
            });
            menu.ShowAsContext();
        }

        private static void DrawStartPinLocal(Rect trackRect, TimelineViewport viewport, float startPinTime)
        {
            float localX = viewport.TimeToScreenX(trackRect, startPinTime) - trackRect.x;
            if (localX < -2f || localX > trackRect.width + 2f)
                return;

            EditorGUI.DrawRect(new Rect(localX - 1f, 0f, 2f, trackRect.height), new Color(0.20f, 0.85f, 0.45f, 0.65f));
        }

        private static void DrawPlayheadLocal(Rect trackRect, TimelineViewport viewport, float playheadTime)
        {
            float localX = viewport.TimeToScreenX(trackRect, playheadTime) - trackRect.x;
            if (localX < -2f || localX > trackRect.width + 2f)
                return;

            EditorGUI.DrawRect(new Rect(localX - 0.75f, 0f, 1.5f, trackRect.height), new Color(1f, 0.40f, 0.18f, 0.95f));
        }

        private void EnsureStyles()
        {
            if (_trackLabelStyle == null)
            {
                _trackLabelStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    normal = { textColor = new Color(0.78f, 0.78f, 0.78f) },
                    fontStyle = FontStyle.Bold,
                    fontSize = 10,
                    clipping = TextClipping.Clip
                };
            }

            if (_clippedMiniLabel == null)
            {
                _clippedMiniLabel = new GUIStyle(EditorStyles.miniLabel)
                {
                    clipping = TextClipping.Clip
                };
            }

            if (_markerLabelStyle == null)
            {
                _markerLabelStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleLeft,
                    clipping = TextClipping.Clip,
                    normal = { textColor = Color.white }
                };
            }
        }
    }
}
