// Editor-only. Will NOT be included in player builds.
using System;
using UnityEditor;
using UnityEngine;

namespace UniLyricSync.Editor
{
    /// <summary>
    /// Main Editor Window for UniLyricSync.
    /// Open via: Window → UniLyricSync
    ///
    /// Thin orchestrator delegating viewport math, audio preview, tracks, and lyric preview
    /// to dedicated Editor helper classes.
    /// </summary>
    public class UniLyricSyncWindow : EditorWindow
    {
        private const string LastDataGuidPrefKey = "UniLyricSync_LastDataGuid";
        private const double RepaintInterval = 1.0 / 60.0;

        private const float ToolbarHeight = 34f;
        private const float RulerHeight = 22f;
        private const float AudioTrackHeight = 68f;
        private const float TriggerTrackHeight = 48f;
        private const float PreviewMinHeight = 70f;
        private const float InspectorHeight = 36f;
        private const float LabelWidth = 90f;

        [SerializeField] private UniLyricData _data;
        [SerializeField] private TimelineViewport _viewport = new TimelineViewport();
        [SerializeField] private TimelineTracksView _tracksView = new TimelineTracksView();
        [SerializeField] private bool _showLyricsPopup;
        [SerializeField] private string _lyricsEditBuffer = "";

        private readonly EditorAudioPreview _audioPreview = new EditorAudioPreview();
        private readonly LyricPreviewView _previewView = new LyricPreviewView();

        private double _lastRepaintTime;
        private bool _isBakeScheduled;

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
            win._data = data;
            win._tracksView.ResetInteraction();
            win.SaveLastDataGuid();
            win._audioPreview.Stop();
            win.Repaint();
        }

        private static void ConfigureWindow(UniLyricSyncWindow win)
        {
            win.titleContent = new GUIContent("UniLyricSync");
            win.minSize = new Vector2(600f, 460f);
        }

        // ── Unity lifecycle ───────────────────────────────────────────────────
        private void OnEnable()
        {
            EditorApplication.update += OnEditorUpdate;
            Undo.undoRedoPerformed += OnUndoRedo;

            if (_data == null)
            {
                string guid = EditorPrefs.GetString(LastDataGuidPrefKey, "");
                if (!string.IsNullOrEmpty(guid))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!string.IsNullOrEmpty(path))
                        _data = AssetDatabase.LoadAssetAtPath<UniLyricData>(path);
                }
            }
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            Undo.undoRedoPerformed -= OnUndoRedo;
            _audioPreview.Stop();
            _isBakeScheduled = false;
        }

        private void OnUndoRedo()
        {
            _tracksView.ClampSelection(_data);
            Repaint();
        }

        private void OnEditorUpdate()
        {
            if (!_audioPreview.IsPlaying)
                return;

            AudioClip clip = _data != null ? _data.audioClip : null;
            bool changed = _audioPreview.Tick(clip);
            if (!changed)
                return;

            double now = EditorApplication.timeSinceStartup;
            if (!_audioPreview.IsPlaying || now - _lastRepaintTime >= RepaintInterval)
            {
                _lastRepaintTime = now;
                Repaint();
            }
        }

        private void OnGUI()
        {
            if (_data == null)
            {
                DrawWelcome();
                return;
            }

            float y = 0f;
            float w = position.width;

            DrawToolbar(new Rect(0f, y, w, ToolbarHeight));
            if (_data == null)
            {
                Repaint();
                return;
            }
            y += ToolbarHeight;

            if (Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(new Rect(0f, y, w, 0.5f), new Color(0f, 0f, 0f, 0.4f));
            y += 1f;

            float trackW = Mathf.Max(0f, w - LabelWidth);

            Rect rulerRect = new Rect(LabelWidth, y, trackW, RulerHeight);
            y += RulerHeight;

            Rect audioTrackRect = new Rect(LabelWidth, y, trackW, AudioTrackHeight);
            y += AudioTrackHeight;

            Rect triggerTrackRect = new Rect(LabelWidth, y, trackW, TriggerTrackHeight);
            y += TriggerTrackHeight;

            Rect initialPreviewRect = new Rect(0f, y, w, PreviewMinHeight);

            _tracksView.DrawRuler(rulerRect, w, LabelWidth, _data, _viewport, _audioPreview.PlayheadTime);
            _tracksView.DrawAudioTrack(
                audioTrackRect,
                new Rect(0f, audioTrackRect.y, LabelWidth, AudioTrackHeight),
                w,
                _data,
                _viewport,
                _audioPreview.PlayheadTime,
                ScheduleWaveformBake);
            _tracksView.DrawTriggerTrack(
                triggerTrackRect,
                new Rect(0f, triggerTrackRect.y, LabelWidth, TriggerTrackHeight),
                w,
                _data,
                _viewport,
                _audioPreview.PlayheadTime);

            Rect finalPreviewRect = _previewView.Draw(
                initialPreviewRect, w, LabelWidth, PreviewMinHeight, _data, _audioPreview.PlayheadTime);

            Rect inspectorRect = new Rect(0f, finalPreviewRect.yMax, w, InspectorHeight);
            DrawInspectorStrip(inspectorRect);

            if (_showLyricsPopup)
            {
                DrawLyricsPopup();
                return;
            }

            _tracksView.HandleEvents(
                rulerRect,
                audioTrackRect,
                triggerTrackRect,
                w,
                position.height,
                LabelWidth,
                _data,
                _viewport,
                _audioPreview,
                Repaint);
        }

        // ══════════════════════════════════════════════════════════════════════
        // WELCOME SCREEN
        // ══════════════════════════════════════════════════════════════════════
        private void DrawWelcome()
        {
            GUILayout.FlexibleSpace();
            GUILayout.BeginVertical();
            GUILayout.Space(20f);

            GUILayout.Label("UniLyricSync", EditorStyles.boldLabel);
            GUILayout.Space(8f);
            GUILayout.Label("No UniLyricData asset loaded.", EditorStyles.wordWrappedLabel);
            GUILayout.Space(12f);

            EditorGUI.BeginChangeCheck();
            _data = (UniLyricData)EditorGUILayout.ObjectField(
                "Lyric Data", _data, typeof(UniLyricData), false);
            if (EditorGUI.EndChangeCheck())
            {
                _tracksView.ResetInteraction();
                SaveLastDataGuid();
            }

            GUILayout.Space(8f);
            GUILayout.Label("— or —", EditorStyles.centeredGreyMiniLabel);
            GUILayout.Space(8f);

            if (GUILayout.Button("Create New Lyric Data Asset"))
            {
                string path = EditorUtility.SaveFilePanelInProject(
                    "Create Lyric Data", "NewUniLyricData", "asset",
                    "Choose where to save the UniLyricData asset");

                if (!string.IsNullOrEmpty(path))
                {
                    var newData = CreateInstance<UniLyricData>();
                    AssetDatabase.CreateAsset(newData, path);
                    AssetDatabase.SaveAssets();
                    _data = newData;
                    _tracksView.ResetInteraction();
                    SaveLastDataGuid();
                }
            }

            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
        }

        // ══════════════════════════════════════════════════════════════════════
        // TOOLBAR
        // ══════════════════════════════════════════════════════════════════════
        private void DrawToolbar(Rect rect)
        {
            if (Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(rect, new Color(0.22f, 0.22f, 0.22f, 1f));

            GUILayout.BeginArea(rect);
            GUILayout.BeginHorizontal();
            GUILayout.Space(8f);

            EditorGUI.BeginChangeCheck();
            _data = (UniLyricData)EditorGUILayout.ObjectField(
                _data, typeof(UniLyricData), false, GUILayout.Width(160f));
            if (EditorGUI.EndChangeCheck())
            {
                _tracksView.ResetInteraction();
                SaveLastDataGuid();
                _audioPreview.Stop();
            }

            GUILayout.Space(8f);

            bool hasClip = _data != null && _data.audioClip != null;
            GUI.enabled = hasClip;
            if (_audioPreview.IsPlaying)
            {
                if (GUILayout.Button("■ Stop", GUILayout.Width(60f)))
                    _audioPreview.Stop();
            }
            else
            {
                if (GUILayout.Button("▶ Play", GUILayout.Width(60f)))
                    _audioPreview.Start(_data.audioClip);
            }
            GUI.enabled = true;

            GUILayout.Space(4f);

            GUI.enabled = _data != null;
            if (GUILayout.Button("Set Lyrics", GUILayout.Width(80f)))
            {
                _lyricsEditBuffer = _data.lyricsText;
                _showLyricsPopup = !_showLyricsPopup;
            }
            GUI.enabled = true;

            GUILayout.Space(4f);

            if (_data != null)
            {
                EditorGUI.BeginChangeCheck();
                AudioClip newClip = (AudioClip)EditorGUILayout.ObjectField(
                    _data.audioClip, typeof(AudioClip), false, GUILayout.Width(160f));
                if (EditorGUI.EndChangeCheck() && newClip != _data.audioClip)
                {
                    Undo.RecordObject(_data, "Assign AudioClip");
                    _data.audioClip = newClip;
                    EditorUtility.SetDirty(_data);

                    if (newClip != null)
                        ScheduleWaveformBake();

                    _audioPreview.Stop();
                }
            }

            GUILayout.FlexibleSpace();

            GUI.enabled = hasClip;
            if (GUILayout.Button("−", GUILayout.Width(22f))) _viewport.ZoomOut();
            GUILayout.Label($"{_viewport.Zoom:F1}×", EditorStyles.miniLabel, GUILayout.Width(32f));
            if (GUILayout.Button("+", GUILayout.Width(22f))) _viewport.ZoomIn();
            if (GUILayout.Button("Fit", GUILayout.Width(28f))) _viewport.Reset();
            GUI.enabled = true;

            GUILayout.Space(6f);

            GUI.enabled = hasClip;
            GUI.color = new Color(0.6f, 0.85f, 1f);
            if (GUILayout.Button("⏹ End", GUILayout.Width(52f)))
            {
                Undo.RecordObject(_data, "Set End Marker");
                _data.endMarkerTime = _audioPreview.PlayheadTime;
                EditorUtility.SetDirty(_data);
            }
            GUI.color = Color.white;
            GUI.enabled = true;

            GUILayout.Space(6f);

            float clipLen = hasClip ? _data.audioClip.length : 0f;
            GUILayout.Label(
                $"{TimelineViewport.FormatTime(_audioPreview.PlayheadTime)} / {TimelineViewport.FormatTime(clipLen)}",
                EditorStyles.boldLabel, GUILayout.Width(110f));

            GUILayout.Space(4f);

            GUI.enabled = _data != null;
            GUI.color = new Color(1f, 0.6f, 0.6f);
            if (GUILayout.Button("Clear All", GUILayout.Width(70f)))
            {
                if (EditorUtility.DisplayDialog("Clear All Triggers",
                    "Remove all trigger markers?", "Clear", "Cancel"))
                {
                    Undo.RecordObject(_data, "Clear All Triggers");
                    _data.markers.Clear();
                    _data.endMarkerTime = 0f;
                    EditorUtility.SetDirty(_data);
                    _tracksView.ResetInteraction();
                }
            }
            GUI.color = Color.white;
            GUI.enabled = true;

            GUILayout.Space(8f);
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        // ══════════════════════════════════════════════════════════════════════
        // INSPECTOR STRIP
        // ══════════════════════════════════════════════════════════════════════
        private void DrawInspectorStrip(Rect inspectorRect)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(inspectorRect, new Color(0.17f, 0.17f, 0.17f, 1f));
                EditorGUI.DrawRect(new Rect(0f, inspectorRect.y, position.width, 0.5f),
                                   new Color(0f, 0f, 0f, 0.5f));
            }

            float x = 8f;
            float y = inspectorRect.y + 8f;
            int selected = _tracksView.SelectedMarker;

            if (selected >= 0 && selected < _data.markers.Count)
            {
                UniLyricMarker m = _data.markers[selected];

                GUI.color = new Color(0.7f, 0.7f, 0.7f);
                GUI.Label(new Rect(x, y, 60f, 18f), "Selected:", EditorStyles.miniLabel);
                GUI.color = Color.white;
                x += 62f;

                GUI.Label(new Rect(x, y, 100f, 18f),
                    $"\"{m.word}\" #{selected}", EditorStyles.miniBoldLabel);
                x += 104f;

                GUI.color = new Color(0.6f, 0.6f, 0.6f);
                GUI.Label(new Rect(x, y, 40f, 18f), "Time:", EditorStyles.miniLabel);
                GUI.color = Color.white;
                x += 42f;

                EditorGUI.BeginChangeCheck();
                float newTime = EditorGUI.FloatField(new Rect(x, y - 1f, 55f, 16f), m.time);
                if (EditorGUI.EndChangeCheck())
                {
                    int movedWordIdx = m.wordIndex;
                    Undo.RecordObject(_data, "Edit Trigger Time");
                    m.time = Mathf.Clamp(newTime, 0f,
                        _data.audioClip != null ? _data.audioClip.length : 999f);
                    _data.markers[selected] = m;
                    _data.SortMarkers();
                    _tracksView.SelectedMarker =
                        TimelineTracksView.FindMarkerIndexByWordIndex(_data, movedWordIdx);
                    EditorUtility.SetDirty(_data);
                }
            }
            else
            {
                GUI.color = new Color(0.45f, 0.45f, 0.45f);
                GUI.Label(new Rect(x, y, 320f, 18f),
                    "Click a trigger to select · Click track to add · Right-click to delete",
                    EditorStyles.miniLabel);
                GUI.color = Color.white;
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        // LYRICS POPUP
        // ══════════════════════════════════════════════════════════════════════
        private void DrawLyricsPopup()
        {
            float pw = Mathf.Min(460f, position.width - 40f);
            float ph = 220f;
            float px = (position.width - pw) * 0.5f;
            float py = 40f;
            Rect popupRect = new Rect(px, py, pw, ph);

            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(new Rect(px + 4f, py + 4f, pw, ph), new Color(0f, 0f, 0f, 0.4f));
                EditorGUI.DrawRect(popupRect, new Color(0.2f, 0.2f, 0.2f, 1f));
                DrawRectOutline(popupRect, new Color(0.4f, 0.4f, 0.4f), 1f);
            }

            GUILayout.BeginArea(popupRect);
            GUILayout.Label("Edit Lyrics", EditorStyles.boldLabel);

            _lyricsEditBuffer = EditorGUILayout.TextArea(_lyricsEditBuffer, GUILayout.Height(120f));

            int wordCount = CountWords(_lyricsEditBuffer);
            EditorGUILayout.LabelField($"{wordCount} words detected", EditorStyles.centeredGreyMiniLabel);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Apply"))
            {
                Undo.RecordObject(_data, "Set Lyrics");
                _data.lyricsText = _lyricsEditBuffer;
                _data.ValidateAndNormalize();
                _tracksView.ClampSelection(_data);
                EditorUtility.SetDirty(_data);
                _showLyricsPopup = false;
                Repaint();
            }
            if (GUILayout.Button("Cancel"))
                _showLyricsPopup = false;
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        // ══════════════════════════════════════════════════════════════════════
        // HELPERS
        // ══════════════════════════════════════════════════════════════════════
        private void ScheduleWaveformBake()
        {
            if (_isBakeScheduled || _data == null || _data.audioClip == null)
                return;

            _isBakeScheduled = true;
            AudioClip targetClip = _data.audioClip;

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

        private static int CountWords(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;

            int count = 0;
            bool inWord = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool isSep = c == ' ' || c == '\t' || c == '\n' || c == '\r';
                if (!isSep && !inWord)
                {
                    count++;
                    inWord = true;
                }
                else if (isSep)
                {
                    inWord = false;
                }
            }
            return count;
        }

        private static void DrawRectOutline(Rect r, Color col, float thickness)
        {
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, thickness), col);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - thickness, r.width, thickness), col);
            EditorGUI.DrawRect(new Rect(r.x, r.y, thickness, r.height), col);
            EditorGUI.DrawRect(new Rect(r.xMax - thickness, r.y, thickness, r.height), col);
        }

        public void SaveLastDataGuid()
        {
            if (_data == null)
            {
                EditorPrefs.DeleteKey(LastDataGuidPrefKey);
                return;
            }

            string path = AssetDatabase.GetAssetPath(_data);
            string guid = AssetDatabase.AssetPathToGUID(path);
            EditorPrefs.SetString(LastDataGuidPrefKey, guid);
        }
    }
}
