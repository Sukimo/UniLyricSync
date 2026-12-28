// Editor-only. Will NOT be included in player builds.
using UnityEditor;
using UnityEngine;

namespace UniLyricSync.Editor
{
    /// <summary>
    /// Renders the TMP-style lyric preview panel using reusable GUIContent (zero per-word GUIContent alloc)
    /// and UniLyricData's configured highlight/default/done colors.
    /// </summary>
    internal sealed class LyricPreviewView
    {
        private static readonly GUIContent TempContent = new GUIContent();

        private GUIStyle _wordStyle;
        private GUIStyle _wordActiveStyle;
        private GUIStyle _wordDoneStyle;
        private bool _stylesInitialised;

        public Rect Draw(
            Rect initialRect,
            float windowWidth,
            float labelWidth,
            float minHeight,
            UniLyricData data,
            float playheadTime)
        {
            InitStyles();

            bool isRepaint = Event.current.type == EventType.Repaint;

            if (isRepaint)
            {
                EditorGUI.DrawRect(initialRect, new Color(0.07f, 0.07f, 0.07f, 1f));
                EditorGUI.DrawRect(new Rect(0f, initialRect.y, windowWidth, 0.5f),
                                   new Color(0f, 0f, 0f, 0.6f));

                GUI.color = new Color(0.5f, 0.5f, 0.5f);
                GUI.Label(new Rect(8f, initialRect.y + 4f, 160f, 14f),
                          "scene preview — TextMeshPro", EditorStyles.miniLabel);
                GUI.color = Color.white;
            }

            if (data == null || string.IsNullOrWhiteSpace(data.lyricsText))
                return initialRect;

            string[] words = data.Words;
            if (words.Length == 0)
                return initialRect;

            float startX = labelWidth + 12f;
            const float wordH = 26f;
            const float padding = 6f;

            int totalRows = CountPreviewRows(words, startX, windowWidth, padding);
            float neededH = 20f + totalRows * wordH + 8f;
            float actualH = Mathf.Max(minHeight, neededH);

            Rect finalRect = initialRect;
            if (Mathf.Abs(actualH - initialRect.height) > 0.5f)
            {
                finalRect = new Rect(initialRect.x, initialRect.y, initialRect.width, actualH);
                if (isRepaint)
                {
                    EditorGUI.DrawRect(finalRect, new Color(0.07f, 0.07f, 0.07f, 1f));
                    GUI.color = new Color(0.5f, 0.5f, 0.5f);
                    GUI.Label(new Rect(8f, finalRect.y + 4f, 160f, 14f),
                              "scene preview — TextMeshPro", EditorStyles.miniLabel);
                    GUI.color = Color.white;
                }
            }

            if (!isRepaint)
                return finalRect;

            _wordStyle.normal.textColor = data.defaultColor;
            _wordActiveStyle.normal.textColor = data.highlightColor;
            _wordDoneStyle.normal.textColor = data.doneColor;

            int activeIndex = data.GetActiveWordIndex(playheadTime);
            float cx = startX;
            float cy = finalRect.y + 20f;
            float maxX = windowWidth - 16f;

            for (int i = 0; i < words.Length; i++)
            {
                GUIStyle style;
                if (i == activeIndex)
                    style = _wordActiveStyle;
                else if (i < activeIndex)
                    style = _wordDoneStyle;
                else
                    style = _wordStyle;

                TempContent.text = words[i];
                float wordW = style.CalcSize(TempContent).x + padding;

                if (cx + wordW > maxX)
                {
                    cx = startX;
                    cy += wordH;
                }

                GUI.Label(new Rect(cx, cy, wordW, wordH), TempContent, style);
                cx += wordW + 4f;
            }

            return finalRect;
        }

        private int CountPreviewRows(string[] words, float startX, float windowWidth, float padding)
        {
            float cx = startX;
            int rows = 1;
            float maxX = windowWidth - 16f;

            for (int i = 0; i < words.Length; i++)
            {
                TempContent.text = words[i];
                float wordW = _wordStyle.CalcSize(TempContent).x + padding;

                if (cx + wordW > maxX)
                {
                    cx = startX;
                    rows++;
                }
                cx += wordW + 4f;
            }

            return rows;
        }

        private void InitStyles()
        {
            if (_stylesInitialised) return;
            _stylesInitialised = true;

            _wordStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 18,
                normal = { textColor = new Color(0.55f, 0.55f, 0.55f) },
                alignment = TextAnchor.MiddleLeft
            };

            _wordActiveStyle = new GUIStyle(_wordStyle)
            {
                normal = { textColor = Color.white },
                fontSize = 20
            };

            _wordDoneStyle = new GUIStyle(_wordStyle)
            {
                normal = { textColor = new Color(0.35f, 0.35f, 0.35f) }
            };
        }
    }
}
