// Editor-only. Will NOT be included in player builds.
using System;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace UniLyricSync.Editor
{
    /// <summary>
    /// Renders the live highlight preview strip by calling Runtime's <see cref="UniLyricEvaluator.EvaluateAllWordColors"/>.
    /// Preview fidelity matches <see cref="UniLyricPlayer"/> exactly.
    /// </summary>
    internal sealed class LyricPreviewView
    {
        private readonly StringBuilder _builder = new StringBuilder(512);
        private readonly GUIContent _tempContent = new GUIContent();
        private Color32[] _wordColors = Array.Empty<Color32>();
        private int[] _orderBuffer = Array.Empty<int>();
        private GUIStyle _previewStyle;

        public void DrawLayout(UniLyricData data, float playheadTime, float windowWidth)
        {
            EnsureStyle();

            string lyrics = data != null ? data.LyricsText : string.Empty;
            UniLyricMarker[] markers = data != null ? data.Markers : Array.Empty<UniLyricMarker>();

            if (_wordColors.Length < markers.Length)
                _wordColors = new Color32[Mathf.Max(1, markers.Length)];

            if (data != null)
                UniLyricEvaluator.EvaluateAllWordColors(data, playheadTime, _wordColors, out _);

            _builder.Clear();
            if (string.IsNullOrEmpty(lyrics))
            {
                _builder.Append("<color=#888888>(No lyrics yet)</color>");
            }
            else
            {
                Color32 defaultCol = data.DefaultColor;
                int cursor = 0;

                if (_orderBuffer.Length < markers.Length)
                    _orderBuffer = new int[markers.Length];

                for (int i = 0; i < markers.Length; i++)
                    _orderBuffer[i] = i;

                Array.Sort(_orderBuffer, 0, markers.Length,
                    System.Collections.Generic.Comparer<int>.Create(
                        (a, b) => markers[a].charStart.CompareTo(markers[b].charStart)));

                for (int idx = 0; idx < markers.Length; idx++)
                {
                    int m = _orderBuffer[idx];
                    UniLyricMarker mk = markers[m];
                    if (mk.charLength <= 0 || mk.charStart < 0 || mk.charStart >= lyrics.Length)
                        continue;

                    int start = Mathf.Max(cursor, mk.charStart);
                    int end = Mathf.Min(lyrics.Length, mk.charStart + mk.charLength);
                    if (end <= start)
                        continue;

                    if (start > cursor)
                        AppendColoredSpan(_builder, lyrics, cursor, start - cursor, defaultCol);

                    AppendColoredSpan(_builder, lyrics, start, end - start, _wordColors[m]);
                    cursor = end;
                }

                if (cursor < lyrics.Length)
                    AppendColoredSpan(_builder, lyrics, cursor, lyrics.Length - cursor, defaultCol);
            }

            _tempContent.text = _builder.ToString();
            float contentWidth = Mathf.Max(120f, windowWidth - 16f);
            float neededHeight = _previewStyle.CalcHeight(_tempContent, contentWidth);
            float boxHeight = Mathf.Clamp(neededHeight + 10f, 52f, 112f);

            Rect rect = GUILayoutUtility.GetRect(10f, boxHeight, GUILayout.ExpandWidth(true));
            rect.x += 4f;
            rect.width -= 8f;

            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, new Color(0.08f, 0.09f, 0.11f, 1f));
                GUI.color = new Color(0.45f, 0.48f, 0.52f);
                GUI.Label(new Rect(rect.x + 6f, rect.y + 2f, 160f, 14f), "Preview — TextMeshPro", EditorStyles.miniLabel);
                GUI.color = Color.white;
            }

            Rect textRect = new Rect(rect.x, rect.y + 12f, rect.width, rect.height - 12f);
            GUI.Label(textRect, _tempContent, _previewStyle);
        }

        private void EnsureStyle()
        {
            if (_previewStyle != null)
                return;

            _previewStyle = new GUIStyle(EditorStyles.label)
            {
                richText = true,
                wordWrap = true,
                fontSize = 17,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(10, 10, 4, 6)
            };
        }

        private static void AppendColoredSpan(StringBuilder sb, string text, int start, int length, Color32 color)
        {
            sb.Append("<color=#");
            sb.Append(color.r.ToString("X2"));
            sb.Append(color.g.ToString("X2"));
            sb.Append(color.b.ToString("X2"));
            sb.Append(color.a.ToString("X2"));
            sb.Append('>');
            sb.Append(text, start, length);
            sb.Append("</color>");
        }
    }
}
