// Editor-only. Will NOT be included in player builds.
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace UniLyricSync.Editor
{
    /// <summary>
    /// Custom Inspector for <see cref="UniLyricData"/>.
    /// Delegates validation to Layer 2 (<see cref="UniLyricData.Validate"/>) and provides quick access
    /// to <see cref="UniLyricSyncWindow"/>.
    /// </summary>
    [CustomEditor(typeof(UniLyricData))]
    internal sealed class UniLyricDataEditor : UnityEditor.Editor
    {
        private readonly List<UniLyricValidationIssue> _issues = new List<UniLyricValidationIssue>();

        public override void OnInspectorGUI()
        {
            var data = (UniLyricData)target;

            GUILayout.Space(4f);
            GUI.backgroundColor = new Color(0.25f, 0.55f, 0.85f);
            if (GUILayout.Button("Open in UniLyricSync", GUILayout.Height(30f)))
                UniLyricSyncWindow.OpenWithData(data);
            GUI.backgroundColor = Color.white;
            GUILayout.Space(6f);

            DrawDefaultInspector();

            _issues.Clear();
            int issueCount = data.Validate(_issues);
            if (issueCount > 0)
            {
                EditorGUILayout.Space(6f);
                EditorGUILayout.LabelField($"Validation ({issueCount})", EditorStyles.boldLabel);

                int shown = Mathf.Min(_issues.Count, 8);
                for (int i = 0; i < shown; i++)
                {
                    UniLyricValidationIssue issue = _issues[i];
                    MessageType type = issue.Severity == UniLyricValidationSeverity.Error
                        ? MessageType.Error
                        : MessageType.Warning;
                    EditorGUILayout.HelpBox(issue.ToString(), type);
                }

                if (_issues.Count > shown)
                    EditorGUILayout.HelpBox($"...and {_issues.Count - shown} more issue(s).", MessageType.Info);
            }
        }
    }
}
