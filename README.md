# UniLyricSync
**Unity 6.0+ · TextMeshPro · Editor Tool (v2.0.0)**

Word-by-word lyric colour highlighting synced to an `AudioClip`.
Author word timing ranges on a Timeline EditorWindow (`Editor → Data → Runtime` 3-layer split), and play back smooth deterministic `TMP_Text` vertex colour transitions at runtime.

> Demo project → [UniLyricSync-demo](https://github.com/Sukimo/UniLyricSync-demo)

---

## Install

**Option A — UPM git URL**
```
Window → Package Manager → + → Add package from git URL
https://github.com/Sukimo/UniLyricSync.git
```

**Option B — Local disk**
`Window → Package Manager → + → Add package from disk...` → select `package.json`

---

## Quick Start

1. Right-click in Project → **Create → UniLyricSync → Lyric Data** (or click **Create New Lyric Data Asset** inside the Editor Window)
2. Open **Window → UniLyricSync** — or click **Open in UniLyricSync** in the asset Inspector
3. Assign an **AudioClip** and type/paste your **Lyrics** in the bottom-left panel
4. Click **Auto-Split Words** or click directly on the **Triggers** track to place word markers
5. Drag markers to move, or drag left/right edges to resize each word's start/end time
6. Click **Ruler** or **Audio Track** to scrub, or `Alt + Click` the ruler to set a green **Start Pin**
7. Add **UniLyricPlayer** to a GameObject in your scene, assign `UniLyricData` and `TMP_Text`, and press Play

---

## Editor Window

| Control | Description |
|---------|-------------|
| Play / Pause (`Space`) | Preview audio & live highlight from playhead |
| From Pin | Play immediately from the green Start Pin |
| Stop | Stop preview and return playhead to the Start Pin |
| Auto-Split Words | Distribute all whitespace-separated words evenly across the track |
| `+ Marker` | Add the next unmapped word at the playhead |
| Click Trigger Track | Select/move/resize marker, or click empty space to add next word |
| Right-click Marker / `Delete` | Delete marker |
| Scroll wheel / `Alt + Scroll` | Zoom toward mouse / Pan timeline |
| `Alt + Click` Ruler | Move the green Start Pin (right-click ruler for pin menu) |
| Bottom Panel | Edit AudioClip, Lyrics, Colours, Transition, Selected Marker, and view Validation |

> **Note:** `Auto-Split Words` splits on whitespace and is designed/tested for English and whitespace-delimited text.

---

## UniLyricData — Inspector Fields

| Field | Description |
|-------|-------------|
| Audio Clip | AudioClip to play (nullable — advances with `Time.deltaTime` when unassigned) |
| Lyrics Text | Full text displayed on `TMP_Text` |
| Markers | Ordered non-overlapping `UniLyricMarker` ranges (`startTime`, `endTime`, `charStart`, `charLength`) |
| Default Color | Words not yet reached |
| Highlight Color | Active word colour |
| Done Color | Words already passed |
| Transition Duration | SmoothStep blend duration in seconds (`0` = instant switch) |

---

## Runtime API

```csharp
UniLyricPlayer player = GetComponent<UniLyricPlayer>();

// Playback
player.Play();
player.Pause();
player.Resume();
player.Stop();
player.Seek(2.5f);

// Dynamic assignment
player.SetData(myLyricData);
player.SetTargetText(myTmpText);

// State
bool  playing = player.IsPlaying;
int   index   = player.CurrentWordIndex;
float time    = player.CurrentTime;

// Events
player.OnWordHighlighted  += (index, marker) => Debug.Log($"Word #{index}: {marker.startTime:F2}s–{marker.endTime:F2}s");
player.OnPlaybackComplete += () => Debug.Log("Done");
```

---

## TMP Setup

```
TextMeshProUGUI Inspector:
  Override Color Tags  →  must be OFF (false)
  Overflow             →  Overflow or Truncate (not Linked)
```

---

## Architecture (3-Layer Split)

```
UniLyricSync/
├── Runtime/                        ← Layer 2 (Data) & Layer 3 (Runtime)
│   ├── UniLyricData.cs             ← ScriptableObject data contract + Validate()
│   ├── UniLyricMarker.cs           ← Range + char-span marker struct
│   ├── UniLyricValidationIssue.cs  ← Shared validation issue struct
│   ├── UniLyricEvaluator.cs        ← Stateless evaluator shared by Runtime & Editor Preview
│   ├── UniLyricPlayer.cs           ← MonoBehaviour runtime player
│   └── UniLyricSync.Runtime.asmdef
├── Editor/                         ← Layer 1 (Editor-only, excluded from builds)
│   ├── UniLyricSyncWindow.cs       ← Main EditorWindow orchestrator
│   ├── TimelineTracksView.cs       ← Ruler, Audio Track, Trigger Track (range markers)
│   ├── TimelineViewport.cs         ← Zoom/scroll math
│   ├── LyricPreviewView.cs         ← WYSIWYG preview via UniLyricEvaluator
│   ├── UniLyricWaveformBaker.cs    ← RAM + Library/ disk waveform cache
│   ├── EditorAudioPreview.cs       ← Isolated UnityEditor.AudioUtil wrapper
│   ├── UniLyricEditorState.cs      ← SessionState / EditorPrefs UI state
│   ├── UniLyricDataEditor.cs       ← Custom Inspector + Validation display
│   └── UniLyricSync.Editor.asmdef
├── Tests/Runtime/                  ← NUnit runtime tests
│   └── UniLyricEvaluatorTests.cs
├── package.json
└── README.md
```

---

MIT License · Unity 6.0+