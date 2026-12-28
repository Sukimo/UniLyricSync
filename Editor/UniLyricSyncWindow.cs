// Editor-only. Will NOT be included in player builds.
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace UniLyricSync.Editor
{
    /// <summary>
    /// Layer 1 Editor authoring window for <see cref="UniLyricData"/>.
    /// Open via: Window → UniLyricSync
    ///
    /// Thin orchestrator delegating viewport math, audio preview, tracks, and lyric preview
    /// to dedicated Editor helper classes. All writes flow through <see cref="SerializedObject"/>.
    /// </summary>
    public sealed class UniLyricSyncWindow : EditorWindow
    {
        private const float MinMarkerDuration = 0.02f;
        private const double RepaintInterval = 1.0 / 60.0;

        private UniLyricData _data;
        private SerializedObject _serializedObject;
        private SerializedProperty _audioClipProp;
        private SerializedProperty _lyricsProp;
        private SerializedProperty _markersProp;
        private SerializedProperty _defaultColorProp;
        private SerializedProperty _highlightColorProp;
        private SerializedProperty _doneColorProp;
        private SerializedProperty _transitionDurationProp;

        private readonly TimelineViewport _viewport = new TimelineViewport();
        private readonly TimelineTracksView _tracksView = new TimelineTracksView();
        private readonly LyricPreviewView _previewView = new LyricPreviewView();
        private readonly List<UniLyricValidationIssue> _validationIssues = new List<UniLyricValidationIssue>();
        private readonly List<(int start, int length)> _wordSpansBuffer = new List<(int start, int length)>();

        private float _playheadTime;
        private float _startPinTime;
        private int _selectedMarkerIndex = -1;

        private bool _isPlaying;
        private double _lastUpdateTime;
        private double _lastRepaintTime;
        private double _playStartWallTime;
        private float _playStartTrackTime;
        private bool _isBakeScheduled;

        private Vector2 _lyricsScroll;
        private Vector2 _inspectorScroll;

        // ── Menu item & entry points ──────────────────────────────────────────
        [MenuItem("Window/UniLyricSync")]
        public static void Open()
        {
            ConfigureWindow(GetWindow<UniLyricSyncWindow>());
        }

        public static void OpenWithData(UniLyricData data)
        {
            var win = GetWindow<UniLyricSyncWindow>();
            ConfigureWindow(win);
            win.SetData(data);
            win.Show();
        }

        private static void ConfigureWindow(UniLyricSyncWindow win)
        {
            win.titleContent = new GUIContent("UniLyricSync");
            win.minSize = new Vector2(680f, 480f);
        }

        // ── Unity lifecycle ───────────────────────────────────────────────────
        private void OnEnable()
        {
            _viewport.Zoom = UniLyricEditorState.Zoom;
            _viewport.ScrollX = UniLyricEditorState.ScrollX;
            _startPinTime = Mathf.Max(0f, UniLyricEditorState.StartPinTime);
            _playheadTime = _startPinTime;
            _selectedMarkerIndex = UniLyricEditorState.SelectedMarkerIndex;

            _tracksView.OnRulerPinMenuRequested += HandlePinMenuRequested;

            if (_data == null)
            {
                string guid = UniLyricEditorState.LastDataGuid;
                if (!string.IsNullOrEmpty(guid))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!string.IsNullOrEmpty(path))
                        SetData(AssetDatabase.LoadAssetAtPath<UniLyricData>(path));
                }
            }

            EditorApplication.update += OnEditorUpdate;
            Undo.undoRedoPerformed += OnUndoRedo;
        }

        private void OnDisable()
        {
            StopPreview();
            _isBakeScheduled = false;

            UniLyricEditorState.Zoom = _viewport.Zoom;
            UniLyricEditorState.ScrollX = _viewport.ScrollX;
            UniLyricEditorState.StartPinTime = _startPinTime;
            UniLyricEditorState.SelectedMarkerIndex = _selectedMarkerIndex;

            _tracksView.OnRulerPinMenuRequested -= HandlePinMenuRequested;
            EditorApplication.update -= OnEditorUpdate;
            Undo.undoRedoPerformed -= OnUndoRedo;
        }

        private void SetData(UniLyricData data)
        {
            if (_data == data && _serializedObject != null)
                return;

            StopPreview();
            _tracksView.ResetInteraction();
            _data = data;
            _selectedMarkerIndex = -1;
            _startPinTime = 0f;
            _playheadTime = 0f;

            if (_data != null)
            {
                string path = AssetDatabase.GetAssetPath(_data);
                UniLyricEditorState.LastDataGuid = string.IsNullOrEmpty(path)
                    ? string.Empty
                    : AssetDatabase.AssetPathToGUID(path);

                _serializedObject = new SerializedObject(_data);
                _audioClipProp = _serializedObject.FindProperty("audioClip");
                _lyricsProp = _serializedObject.FindProperty("lyricsText");
                _markersProp = _serializedObject.FindProperty("markers");
                _defaultColorProp = _serializedObject.FindProperty("defaultColor");
                _highlightColorProp = _serializedObject.FindProperty("highlightColor");
                _doneColorProp = _serializedObject.FindProperty("doneColor");
                _transitionDurationProp = _serializedObject.FindProperty("transitionDuration");

                if (_data.AudioClip != null)
                    ScheduleWaveformBake();
            }
            else
            {
                UniLyricEditorState.LastDataGuid = string.Empty;
                _serializedObject = null;
                _audioClipProp = null;
                _lyricsProp = null;
                _markersProp = null;
                _defaultColorProp = null;
                _highlightColorProp = null;
                _doneColorProp = null;
                _transitionDurationProp = null;
            }

            Repaint();
        }

        private void OnUndoRedo()
        {
            if (_serializedObject != null)
            {
                _serializedObject.Update();
                ClampSelectedMarker();
                Repaint();
            }
        }

        private void OnEditorUpdate()
        {
            if (!_isPlaying || _data == null)
                return;

            double now = EditorApplication.timeSinceStartup;
            float dt = (float)(now - _lastUpdateTime);
            _lastUpdateTime = now;

            float duration = GetTimelineDuration();
            AudioClip clip = _data.AudioClip;

            if (clip != null && EditorAudioPreview.IsAvailable)
            {
                if (EditorAudioPreview.IsPlaying())
                {
                    float pos = EditorAudioPreview.GetPositionSeconds();
                    float wallPos = _playStartTrackTime + (float)(now - _playStartWallTime);
                    if (duration > 0f && (pos >= duration || wallPos >= duration))
                    {
                        _playheadTime = duration;
                        StopPreview();
                    }
                    else
                    {
                        _playheadTime = Mathf.Clamp(pos, 0f, duration);
                    }
                }
                else
                {
                    _playheadTime = duration;
                    StopPreview();
                }
            }
            else
            {
                _playheadTime += Mathf.Max(0f, dt);
                if (duration > 0f && _playheadTime >= duration)
                {
                    _playheadTime = duration;
                    StopPreview();
                }
            }

            if (!_isPlaying || now - _lastRepaintTime >= RepaintInterval)
            {
                _lastRepaintTime = now;
                Repaint();
            }
        }

        private void OnGUI()
        {
            if (_data == null || _serializedObject == null)
            {
                DrawWelcome();
                return;
            }

            _serializedObject.Update();
            ClampSelectedMarker();

            DrawToolbar();

            if (!string.IsNullOrEmpty(EditorAudioPreview.ErrorMessage))
                EditorGUILayout.HelpBox(EditorAudioPreview.ErrorMessage, MessageType.Warning);

            float duration = GetTimelineDuration();
            _tracksView.DrawAndHandleLayout(
                _data,
                _serializedObject,
                _markersProp,
                _viewport,
                duration,
                ref _playheadTime,
                ref _startPinTime,
                ref _selectedMarkerIndex,
                _isPlaying,
                t => SetPlayhead(t, duration),
                AddMarkerAtTime,
                DeleteMarker,
                SortMarkersByStartTime,
                ScheduleWaveformBake,
                Repaint);

            _previewView.DrawLayout(_data, _playheadTime, position.width);

            DrawBottomPanels();
            HandleGlobalKeyboard();

            if (_serializedObject.ApplyModifiedProperties())
                Repaint();
        }

        // ══════════════════════════════════════════════════════════════════════
        // WELCOME SCREEN
        // ══════════════════════════════════════════════════════════════════════
        private void DrawWelcome()
        {
            GUILayout.FlexibleSpace();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(360f)))
                {
                    GUILayout.Space(8f);
                    GUILayout.Label("UniLyricSync", EditorStyles.boldLabel);
                    GUILayout.Space(4f);
                    GUILayout.Label("Assign an existing UniLyricData asset or create a new one.", EditorStyles.wordWrappedMiniLabel);
                    GUILayout.Space(10f);

                    EditorGUI.BeginChangeCheck();
                    var picked = (UniLyricData)EditorGUILayout.ObjectField(
                        "Lyric Data", _data, typeof(UniLyricData), false);
                    if (EditorGUI.EndChangeCheck() && picked != null)
                        SetData(picked);

                    GUILayout.Space(8f);
                    GUILayout.Label("— or —", EditorStyles.centeredGreyMiniLabel);
                    GUILayout.Space(8f);

                    if (GUILayout.Button("Create New Lyric Data Asset", GUILayout.Height(28f)))
                    {
                        string path = EditorUtility.SaveFilePanelInProject(
                            "Create Lyric Data", "NewUniLyricData", "asset",
                            "Choose where to save the UniLyricData asset");

                        if (!string.IsNullOrEmpty(path))
                        {
                            var newData = CreateInstance<UniLyricData>();
                            AssetDatabase.CreateAsset(newData, path);
                            AssetDatabase.SaveAssets();
                            SetData(newData);
                        }
                    }

                    GUILayout.Space(6f);
                }
                GUILayout.FlexibleSpace();
            }
            GUILayout.FlexibleSpace();
        }

        // ══════════════════════════════════════════════════════════════════════
        // TOOLBAR (2 ROWS, NATIVE UNITY TOOLBAR)
        // ══════════════════════════════════════════════════════════════════════
        private void DrawToolbar()
        {
            float duration = GetTimelineDuration();

            // Row 1: Asset, Playback, Time, Zoom, Clear All
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                EditorGUI.BeginChangeCheck();
                var picked = (UniLyricData)EditorGUILayout.ObjectField(
                    _data, typeof(UniLyricData), false, GUILayout.MinWidth(130f), GUILayout.MaxWidth(200f));
                if (EditorGUI.EndChangeCheck())
                    SetData(picked);

                GUILayout.Space(4f);

                if (GUILayout.Button(_isPlaying ? "Pause" : "Play", EditorStyles.toolbarButton, GUILayout.Width(48f)))
                    TogglePlay();

                if (GUILayout.Button(new GUIContent("From Pin", "Play immediately from the green Start Pin"),
                        EditorStyles.toolbarButton, GUILayout.Width(62f)))
                    PlayFromStartPin();

                if (GUILayout.Button(new GUIContent("Stop", "Stop and return playhead to the green Start Pin"),
                        EditorStyles.toolbarButton, GUILayout.Width(42f)))
                {
                    StopPreview();
                    _playheadTime = Mathf.Clamp(_startPinTime, 0f, duration);
                }

                GUILayout.Space(4f);
                GUILayout.Label(
                    $"{TimelineViewport.FormatTime(_playheadTime)} / {TimelineViewport.FormatTime(duration)}  (Pin {TimelineViewport.FormatTime(_startPinTime)})",
                    EditorStyles.miniLabel, GUILayout.Width(178f));

                GUILayout.FlexibleSpace();

                if (GUILayout.Button("−", EditorStyles.toolbarButton, GUILayout.Width(20f)))
                    _viewport.ZoomOut();
                _viewport.Zoom = GUILayout.HorizontalSlider(_viewport.Zoom, TimelineViewport.MinZoom, TimelineViewport.MaxZoom, GUILayout.Width(76f));
                if (GUILayout.Button("+", EditorStyles.toolbarButton, GUILayout.Width(20f)))
                    _viewport.ZoomIn();
                if (GUILayout.Button("Fit", EditorStyles.toolbarButton, GUILayout.Width(28f)))
                    _viewport.FitToWidth(Mathf.Max(60f, position.width - TimelineTracksView.LabelWidth), duration);

                GUILayout.Space(4f);
                GUI.color = new Color(1f, 0.72f, 0.72f);
                if (GUILayout.Button("Clear All", EditorStyles.toolbarButton, GUILayout.Width(60f)))
                {
                    if (_markersProp.arraySize > 0 && EditorUtility.DisplayDialog(
                            "Clear All Markers", "Remove all word markers from this asset?", "Clear", "Cancel"))
                    {
                        _markersProp.ClearArray();
                        _selectedMarkerIndex = -1;
                        _tracksView.ResetInteraction();
                    }
                }
                GUI.color = Color.white;
            }

            // Row 2: Word/Marker authoring actions
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                int wordCount = CountWords(_lyricsProp.stringValue);
                int markerCount = _markersProp.arraySize;
                GUILayout.Label($"Words: {markerCount}/{wordCount}", EditorStyles.miniLabel, GUILayout.Width(82f));

                bool canAddMarker = wordCount > 0 && markerCount < wordCount;
                using (new EditorGUI.DisabledScope(!canAddMarker))
                {
                    var addContent = new GUIContent(
                        "+ Marker",
                        canAddMarker
                            ? "Add marker for the next unmapped word at the playhead"
                            : (wordCount == 0 ? "Enter lyrics first before adding markers" : "All words already have markers"));
                    if (GUILayout.Button(addContent, EditorStyles.toolbarButton, GUILayout.Width(68f)))
                        AddMarkerAtTime(_playheadTime);
                }

                if (GUILayout.Button("Auto-Split Words", EditorStyles.toolbarButton, GUILayout.Width(108f)))
                    AutoSplitWordsFromLyrics();

                GUILayout.FlexibleSpace();
                GUILayout.Label("Space: Play/Pause · Alt+Click ruler: Start Pin · Drag edges: Resize", EditorStyles.miniLabel);
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        // BOTTOM SPLIT PANELS (LYRICS + SETTINGS / MARKER / VALIDATION)
        // ══════════════════════════════════════════════════════════════════════
        private void DrawBottomPanels()
        {
            EditorGUILayout.Space(2f);
            using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true)))
            {
                // Left column: AudioClip + Lyrics editor
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(position.width * 0.50f)))
                {
                    EditorGUI.BeginChangeCheck();
                    EditorGUILayout.PropertyField(_audioClipProp, new GUIContent("Audio Clip"));
                    if (EditorGUI.EndChangeCheck())
                    {
                        StopPreview();
                        if (_audioClipProp.objectReferenceValue != null)
                            ScheduleWaveformBake();
                    }

                    EditorGUILayout.LabelField("Lyrics", EditorStyles.boldLabel);
                    _lyricsScroll = EditorGUILayout.BeginScrollView(_lyricsScroll, GUILayout.ExpandHeight(true));
                    EditorGUI.BeginChangeCheck();
                    string editedLyrics = EditorGUILayout.TextArea(_lyricsProp.stringValue, GUILayout.ExpandHeight(true));
                    if (EditorGUI.EndChangeCheck())
                        _lyricsProp.stringValue = editedLyrics;
                    EditorGUILayout.EndScrollView();
                }

                // Right column: Highlight Settings, Selected Marker, Validation
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.ExpandWidth(true)))
                {
                    _inspectorScroll = EditorGUILayout.BeginScrollView(_inspectorScroll, GUILayout.ExpandHeight(true));

                    EditorGUILayout.LabelField("Highlight Settings", EditorStyles.boldLabel);
                    EditorGUILayout.PropertyField(_defaultColorProp, new GUIContent("Default Color"));
                    EditorGUILayout.PropertyField(_highlightColorProp, new GUIContent("Highlight Color"));
                    EditorGUILayout.PropertyField(_doneColorProp, new GUIContent("Done Color"));
                    EditorGUILayout.PropertyField(_transitionDurationProp, new GUIContent("Transition (s)"));

                    EditorGUILayout.Space(8f);
                    DrawSelectedMarkerInspector();

                    EditorGUILayout.Space(8f);
                    DrawValidationPanel();

                    EditorGUILayout.EndScrollView();
                }
            }
        }

        private void DrawSelectedMarkerInspector()
        {
            EditorGUILayout.LabelField("Selected Marker", EditorStyles.boldLabel);
            if (_selectedMarkerIndex < 0 || _selectedMarkerIndex >= _markersProp.arraySize)
            {
                EditorGUILayout.LabelField("Click a marker on the Trigger track to edit, or click empty space to add.", EditorStyles.wordWrappedMiniLabel);
                return;
            }

            SerializedProperty elem = _markersProp.GetArrayElementAtIndex(_selectedMarkerIndex);
            SerializedProperty startProp = elem.FindPropertyRelative("startTime");
            SerializedProperty endProp = elem.FindPropertyRelative("endTime");
            SerializedProperty charStartProp = elem.FindPropertyRelative("charStart");
            SerializedProperty charLengthProp = elem.FindPropertyRelative("charLength");

            var previewMarker = new UniLyricMarker(
                startProp.floatValue,
                endProp.floatValue,
                charStartProp.intValue,
                charLengthProp.intValue);

            string wordText = UniLyricEvaluator.GetMarkerSubstring(_lyricsProp.stringValue, in previewMarker);
            EditorGUILayout.LabelField("Word", string.IsNullOrEmpty(wordText) ? "(out of range)" : $"\"{wordText}\" (#{_selectedMarkerIndex})");

            EditorGUILayout.PropertyField(startProp, new GUIContent("Start Time (s)"));
            EditorGUILayout.PropertyField(endProp, new GUIContent("End Time (s)"));
            EditorGUILayout.PropertyField(charStartProp, new GUIContent("Char Start"));
            EditorGUILayout.PropertyField(charLengthProp, new GUIContent("Char Length"));

            if (startProp.floatValue < 0f) startProp.floatValue = 0f;
            if (endProp.floatValue < startProp.floatValue) endProp.floatValue = startProp.floatValue;
            if (charStartProp.intValue < 0) charStartProp.intValue = 0;
            if (charLengthProp.intValue < 1) charLengthProp.intValue = 1;

            EditorGUILayout.Space(4f);
            if (GUILayout.Button("Delete Selected Marker"))
                DeleteMarker(_selectedMarkerIndex);
        }

        private void DrawValidationPanel()
        {
            _validationIssues.Clear();
            int count = _data.Validate(_validationIssues);

            if (count == 0)
            {
                EditorGUILayout.HelpBox("Data contract valid (0 issues).", MessageType.None);
                return;
            }

            EditorGUILayout.LabelField($"Validation ({count})", EditorStyles.boldLabel);
            int shown = Mathf.Min(count, 5);
            for (int i = 0; i < shown; i++)
            {
                UniLyricValidationIssue issue = _validationIssues[i];
                MessageType msgType = issue.Severity == UniLyricValidationSeverity.Error
                    ? MessageType.Error
                    : MessageType.Warning;
                EditorGUILayout.HelpBox(issue.ToString(), msgType);
            }

            if (count > shown)
                EditorGUILayout.LabelField($"...and {count - shown} more issue(s).", EditorStyles.miniLabel);
        }

        // ══════════════════════════════════════════════════════════════════════
        // KEYBOARD & PLAYBACK
        // ══════════════════════════════════════════════════════════════════════
        private void HandleGlobalKeyboard()
        {
            Event e = Event.current;
            if (e.type != EventType.KeyDown || EditorGUIUtility.editingTextField)
                return;

            if (e.keyCode == KeyCode.Space)
            {
                TogglePlay();
                e.Use();
            }
            else if ((e.keyCode == KeyCode.Delete || e.keyCode == KeyCode.Backspace)
                     && _selectedMarkerIndex >= 0
                     && _selectedMarkerIndex < _markersProp.arraySize)
            {
                DeleteMarker(_selectedMarkerIndex);
                e.Use();
            }
        }

        private void HandlePinMenuRequested(float newPinTime)
        {
            _startPinTime = Mathf.Clamp(newPinTime, 0f, GetTimelineDuration());
            if (!_isPlaying)
                _playheadTime = _startPinTime;
        }

        private void TogglePlay()
        {
            if (_isPlaying) StopPreview();
            else StartPreview();
        }

        private void StartPreview()
        {
            if (_data == null)
                return;

            float duration = GetTimelineDuration();
            if (duration > 0f && _playheadTime >= duration - 0.01f)
                _playheadTime = Mathf.Clamp(_startPinTime, 0f, duration);

            _isPlaying = true;
            _lastUpdateTime = EditorApplication.timeSinceStartup;
            _playStartWallTime = _lastUpdateTime;
            _playStartTrackTime = _playheadTime;

            if (_data.AudioClip != null && EditorAudioPreview.IsAvailable)
                EditorAudioPreview.Play(_data.AudioClip, _playheadTime);
        }

        private void PlayFromStartPin()
        {
            if (_data == null)
                return;

            float duration = GetTimelineDuration();
            _playheadTime = Mathf.Clamp(_startPinTime, 0f, duration);
            StartPreview();
            Repaint();
        }

        private void StopPreview()
        {
            _isPlaying = false;
            EditorAudioPreview.Stop();
        }

        private void SetPlayhead(float timeSeconds, float duration)
        {
            _playheadTime = Mathf.Clamp(timeSeconds, 0f, duration);
            if (_isPlaying)
            {
                _playStartWallTime = EditorApplication.timeSinceStartup;
                _playStartTrackTime = _playheadTime;
                if (_data != null && _data.AudioClip != null && EditorAudioPreview.IsAvailable)
                    EditorAudioPreview.Seek(_data.AudioClip, _playheadTime);
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        // MARKER AUTHORING
        // ══════════════════════════════════════════════════════════════════════
        private void AddMarkerAtTime(float startTime)
        {
            string lyrics = _lyricsProp.stringValue ?? string.Empty;
            if (!TryFindNextUnmappedWordSpan(lyrics, out int charStart, out int charLength))
            {
                int wordCount = CountWords(lyrics);
                ShowNotification(new GUIContent(
                    wordCount == 0
                        ? "Enter lyrics before adding markers."
                        : $"All {wordCount} word(s) already have markers."));
                return;
            }

            float duration = Mathf.Max(1f, GetTimelineDuration());
            float endTime = Mathf.Min(duration, startTime + 0.35f);
            if (endTime <= startTime)
                endTime = startTime + MinMarkerDuration;

            int newIndex = _markersProp.arraySize;
            _markersProp.InsertArrayElementAtIndex(newIndex);
            SerializedProperty elem = _markersProp.GetArrayElementAtIndex(newIndex);
            elem.FindPropertyRelative("startTime").floatValue = startTime;
            elem.FindPropertyRelative("endTime").floatValue = endTime;
            elem.FindPropertyRelative("charStart").intValue = charStart;
            elem.FindPropertyRelative("charLength").intValue = charLength;

            _selectedMarkerIndex = newIndex;
            SortMarkersByStartTime();
        }

        private void DeleteMarker(int index)
        {
            if (index < 0 || index >= _markersProp.arraySize)
                return;

            _markersProp.DeleteArrayElementAtIndex(index);
            if (_selectedMarkerIndex >= _markersProp.arraySize)
                _selectedMarkerIndex = _markersProp.arraySize - 1;
        }

        private void AutoSplitWordsFromLyrics()
        {
            string lyrics = _lyricsProp.stringValue ?? string.Empty;
            ExtractWordSpans(lyrics, _wordSpansBuffer);

            if (_wordSpansBuffer.Count == 0)
                return;

            float totalDuration = Mathf.Max(_wordSpansBuffer.Count * 0.25f, GetTimelineDuration());
            float step = totalDuration / _wordSpansBuffer.Count;

            _markersProp.ClearArray();
            for (int k = 0; k < _wordSpansBuffer.Count; k++)
            {
                _markersProp.InsertArrayElementAtIndex(k);
                SerializedProperty elem = _markersProp.GetArrayElementAtIndex(k);
                elem.FindPropertyRelative("startTime").floatValue = k * step;
                elem.FindPropertyRelative("endTime").floatValue = (k + 1) * step;
                elem.FindPropertyRelative("charStart").intValue = _wordSpansBuffer[k].start;
                elem.FindPropertyRelative("charLength").intValue = _wordSpansBuffer[k].length;
            }

            _selectedMarkerIndex = 0;
        }

        private bool TryFindNextUnmappedWordSpan(string lyrics, out int charStart, out int charLength)
        {
            charStart = 0;
            charLength = 0;

            ExtractWordSpans(lyrics, _wordSpansBuffer);
            if (_wordSpansBuffer.Count == 0 || _markersProp.arraySize >= _wordSpansBuffer.Count)
                return false;

            for (int w = 0; w < _wordSpansBuffer.Count; w++)
            {
                int spanStart = _wordSpansBuffer[w].start;
                int spanEnd = spanStart + _wordSpansBuffer[w].length;
                bool isMapped = false;

                for (int m = 0; m < _markersProp.arraySize; m++)
                {
                    SerializedProperty elem = _markersProp.GetArrayElementAtIndex(m);
                    int mStart = elem.FindPropertyRelative("charStart").intValue;
                    int mLen = elem.FindPropertyRelative("charLength").intValue;
                    if (mLen <= 0)
                        continue;

                    int mEnd = mStart + mLen;
                    if (spanStart < mEnd && mStart < spanEnd)
                    {
                        isMapped = true;
                        break;
                    }
                }

                if (!isMapped)
                {
                    charStart = spanStart;
                    charLength = _wordSpansBuffer[w].length;
                    return true;
                }
            }

            return false;
        }

        private void SortMarkersByStartTime()
        {
            int count = _markersProp.arraySize;
            if (count <= 1)
                return;

            var items = new (UniLyricMarker marker, bool wasSelected)[count];
            for (int i = 0; i < count; i++)
            {
                SerializedProperty elem = _markersProp.GetArrayElementAtIndex(i);
                items[i] = (
                    new UniLyricMarker(
                        elem.FindPropertyRelative("startTime").floatValue,
                        elem.FindPropertyRelative("endTime").floatValue,
                        elem.FindPropertyRelative("charStart").intValue,
                        elem.FindPropertyRelative("charLength").intValue),
                    i == _selectedMarkerIndex);
            }

            Array.Sort(items, (a, b) => a.marker.startTime.CompareTo(b.marker.startTime));

            for (int i = 0; i < count; i++)
            {
                SerializedProperty elem = _markersProp.GetArrayElementAtIndex(i);
                elem.FindPropertyRelative("startTime").floatValue = items[i].marker.startTime;
                elem.FindPropertyRelative("endTime").floatValue = items[i].marker.endTime;
                elem.FindPropertyRelative("charStart").intValue = items[i].marker.charStart;
                elem.FindPropertyRelative("charLength").intValue = items[i].marker.charLength;
                if (items[i].wasSelected)
                    _selectedMarkerIndex = i;
            }
        }

        private void ClampSelectedMarker()
        {
            if (_markersProp == null || _markersProp.arraySize == 0)
                _selectedMarkerIndex = -1;
            else if (_selectedMarkerIndex >= _markersProp.arraySize)
                _selectedMarkerIndex = _markersProp.arraySize - 1;
        }

        private float GetTimelineDuration()
        {
            if (_data == null)
                return 0f;

            float duration = UniLyricEvaluator.GetTrackDuration(_data);
            return duration > 0f ? duration : 10f;
        }

        private void ScheduleWaveformBake()
        {
            if (_isBakeScheduled || _data == null || _data.AudioClip == null)
                return;

            _isBakeScheduled = true;
            AudioClip targetClip = _data.AudioClip;

            EditorApplication.delayCall += () =>
            {
                _isBakeScheduled = false;
                if (targetClip == null)
                    return;

                UniLyricWaveformBaker.GetOrBake(targetClip);
                if (this != null)
                    Repaint();
            };
        }

        private static void ExtractWordSpans(string lyrics, List<(int start, int length)> output)
        {
            output.Clear();
            if (string.IsNullOrEmpty(lyrics))
                return;

            int i = 0;
            while (i < lyrics.Length)
            {
                while (i < lyrics.Length && char.IsWhiteSpace(lyrics[i])) i++;
                if (i >= lyrics.Length) break;
                int start = i;
                while (i < lyrics.Length && !char.IsWhiteSpace(lyrics[i])) i++;
                output.Add((start, i - start));
            }
        }

        private static int CountWords(string lyrics)
        {
            if (string.IsNullOrEmpty(lyrics))
                return 0;

            int count = 0;
            int i = 0;
            while (i < lyrics.Length)
            {
                while (i < lyrics.Length && char.IsWhiteSpace(lyrics[i])) i++;
                if (i >= lyrics.Length) break;
                count++;
                while (i < lyrics.Length && !char.IsWhiteSpace(lyrics[i])) i++;
            }

            return count;
        }
    }
}
