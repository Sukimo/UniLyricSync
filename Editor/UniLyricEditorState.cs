using UnityEditor;

namespace UniLyricSync.Editor
{
    /// <summary>
    /// Stores per-user Editor UI state in <see cref="SessionState"/> and <see cref="EditorPrefs"/>.
    /// Keeps all authoring preferences outside shipped <see cref="UniLyricData"/> assets.
    /// </summary>
    internal static class UniLyricEditorState
    {
        private const string PrefPrefix = "UniLyricSync.Editor.";
        private const string LastDataGuidKey = PrefPrefix + "LastDataGuid";
        private const string ZoomKey = PrefPrefix + "Zoom";
        private const string ScrollXKey = PrefPrefix + "ScrollX";
        private const string SelectedMarkerKey = PrefPrefix + "SelectedMarker";
        private const string StartPinTimeKey = PrefPrefix + "StartPinTime";

        public static string LastDataGuid
        {
            get => EditorPrefs.GetString(LastDataGuidKey, string.Empty);
            set => EditorPrefs.SetString(LastDataGuidKey, value ?? string.Empty);
        }

        public static float Zoom
        {
            get => SessionState.GetFloat(ZoomKey, 120f);
            set => SessionState.SetFloat(ZoomKey, value);
        }

        public static float ScrollX
        {
            get => SessionState.GetFloat(ScrollXKey, 0f);
            set => SessionState.SetFloat(ScrollXKey, value);
        }

        public static int SelectedMarkerIndex
        {
            get => SessionState.GetInt(SelectedMarkerKey, -1);
            set => SessionState.SetInt(SelectedMarkerKey, value);
        }

        public static float StartPinTime
        {
            get => SessionState.GetFloat(StartPinTimeKey, 0f);
            set => SessionState.SetFloat(StartPinTimeKey, value);
        }
    }
}
