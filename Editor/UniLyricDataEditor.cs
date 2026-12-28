using UnityEditor;
using UnityEngine;

namespace UniLyricSync.Editor
{
    [CustomEditor(typeof(UniLyricData))]
    public class UniLyricDataEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            UniLyricData data = (UniLyricData)target;

            GUILayout.Space(6);
            GUI.backgroundColor = new Color(0.25f, 0.55f, 0.85f);
            if (GUILayout.Button("Open in UniLyricSync", GUILayout.Height(30)))
                UniLyricSyncWindow.OpenWithData(data);
            GUI.backgroundColor = Color.white;
            GUILayout.Space(6);

            DrawDefaultInspector();
        }
    }
}
