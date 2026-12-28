using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using UniLyricSync;

namespace UniLyricSync.Demo
{
    [RequireComponent(typeof(UIDocument))]
    public class UniLyricUIController : MonoBehaviour
    {
        [Header("Player")]
        public UniLyricPlayer player;

        [Header("Catalog")]
        public List<UniLyricData> catalogEntries = new List<UniLyricData>();

        // ── UI elements ───────────────────────────────────────────────────────
        private Button _btnPlay, _btnPause, _btnStop;
        private Toggle _toggleLoop;
        private Slider _sliderTransition;
        private Label _labelTransition;
        private ListView _catalogList;

        private int _selectedIndex = -1;
        private bool _ignoreCallbacks = false;

        // Runtime-created instances so the demo slider never mutates shipped assets
        private readonly List<UniLyricData> _runtimeInstances = new List<UniLyricData>();
        private UniLyricData _activeSource;
        private float _overrideTransition = -1f;

        // ══════════════════════════════════════════════════════════════════════
        private void OnEnable()
        {
            if (player != null && player.Data != null)
            {
                _activeSource = player.Data;
                _overrideTransition = _activeSource.TransitionDuration;
            }

            var root = GetComponent<UIDocument>().rootVisualElement;
            Bind(root);
            RegisterCallbacks();
            BuildCatalog();
            SyncUIToData();
        }

        private void OnDisable()
        {
            for (int i = 0; i < _runtimeInstances.Count; i++)
            {
                if (_runtimeInstances[i] != null)
                    Destroy(_runtimeInstances[i]);
            }
            _runtimeInstances.Clear();
        }

        // ══════════════════════════════════════════════════════════════════════
        // BIND
        // ══════════════════════════════════════════════════════════════════════
        private void Bind(VisualElement root)
        {
            _btnPlay = root.Q<Button>("btn-play");
            _btnPause = root.Q<Button>("btn-pause");
            _btnStop = root.Q<Button>("btn-stop");
            _toggleLoop = root.Q<Toggle>("toggle-loop");

            _sliderTransition = root.Q<Slider>("slider-transition");
            _labelTransition = root.Q<Label>("label-transition");

            _catalogList = root.Q<ListView>("catalog-list");
        }

        // ══════════════════════════════════════════════════════════════════════
        // CALLBACKS
        // ══════════════════════════════════════════════════════════════════════
        private void RegisterCallbacks()
        {
            _btnPlay?.RegisterCallback<ClickEvent>(_ => player?.Play());
            _btnPause?.RegisterCallback<ClickEvent>(_ =>
            {
                if (player == null) return;
                if (player.IsPaused) player.Resume();
                else player.Pause();
            });
            _btnStop?.RegisterCallback<ClickEvent>(_ => player?.Stop());

            _toggleLoop?.RegisterValueChangedCallback(e =>
            {
                if (player != null) player.Loop = e.newValue;
            });

            if (_sliderTransition != null)
            {
                _sliderTransition.RegisterValueChangedCallback(e =>
                {
                    if (_ignoreCallbacks) return;
                    _overrideTransition = e.newValue;
                    if (_labelTransition != null) _labelTransition.text = e.newValue.ToString("F2");
                    ApplyRuntimeDataWithTransition(_overrideTransition);
                });
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        // CATALOG
        // ══════════════════════════════════════════════════════════════════════
        private void BuildCatalog()
        {
            if (_catalogList == null) return;

            _catalogList.makeItem = () =>
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.paddingLeft = 6;
                row.style.paddingRight = 6;
                row.style.height = 56;
                row.style.borderBottomWidth = 1;
                row.style.borderBottomColor = new Color(0.18f, 0.18f, 0.18f);

                var nameLabel = new Label { name = "row-name" };
                nameLabel.style.flexGrow = 1;
                nameLabel.style.fontSize = 15;
                nameLabel.style.color = new Color(0.85f, 0.85f, 0.85f);
                nameLabel.style.overflow = Overflow.Hidden;

                var metaCol = new VisualElement();
                metaCol.style.flexDirection = FlexDirection.Column;
                metaCol.style.alignItems = Align.FlexEnd;
                metaCol.style.width = 52;

                var durLabel = new Label { name = "row-dur" };
                durLabel.style.fontSize = 13;
                durLabel.style.color = new Color(0.6f, 0.6f, 0.6f);

                var wordsLabel = new Label { name = "row-words" };
                wordsLabel.style.fontSize = 12;
                wordsLabel.style.color = new Color(0.4f, 0.4f, 0.4f);

                metaCol.Add(durLabel);
                metaCol.Add(wordsLabel);
                row.Add(nameLabel);
                row.Add(metaCol);
                return row;
            };

            _catalogList.bindItem = (element, index) =>
            {
                if (index >= catalogEntries.Count) return;
                var entry = catalogEntries[index];

                element.Q<Label>("row-name").text = entry != null ? entry.name : "—";
                element.Q<Label>("row-dur").text = entry?.AudioClip != null
                    ? FormatDuration(entry.AudioClip.length) : "--:--";
                element.Q<Label>("row-words").text = entry != null
                    ? $"{entry.Markers.Length} words" : "";

                element.style.backgroundColor = index == _selectedIndex
                    ? new Color(0.22f, 0.40f, 0.70f)
                    : new Color(0.13f, 0.13f, 0.13f);
            };

            _catalogList.itemsSource = catalogEntries;
            _catalogList.fixedItemHeight = 56;
            _catalogList.selectionType = SelectionType.Single;

            _catalogList.selectedIndicesChanged += OnSelectionChanged;
        }

        private void OnSelectionChanged(IEnumerable<int> indices)
        {
            _selectedIndex = _catalogList.selectedIndex;
            if (_selectedIndex < 0 || _selectedIndex >= catalogEntries.Count) return;

            var entry = catalogEntries[_selectedIndex];
            if (entry == null || player == null) return;

            _activeSource = entry;
            _overrideTransition = entry.TransitionDuration;
            player.SetData(entry);
            SyncUIToData();
            _catalogList.RefreshItems();
        }

        private void ApplyRuntimeDataWithTransition(float transitionSeconds)
        {
            if (player == null || _activeSource == null) return;

            bool wasPlaying = player.IsPlaying;
            float savedTime = player.CurrentTime;

            var runtimeCopy = UniLyricData.CreateRuntimeInstance(
                _activeSource.AudioClip,
                _activeSource.LyricsText,
                _activeSource.Markers,
                _activeSource.DefaultColor,
                _activeSource.HighlightColor,
                _activeSource.DoneColor,
                transitionSeconds);
            _runtimeInstances.Add(runtimeCopy);

            player.SetData(runtimeCopy);
            if (wasPlaying)
            {
                player.Play();
                player.Seek(savedTime);
            }
            else
            {
                player.EvaluateAtTime(savedTime, fireEvents: false);
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        // SYNC UI ← DATA
        // ══════════════════════════════════════════════════════════════════════
        private void SyncUIToData()
        {
            if (player?.Data == null) return;
            var d = player.Data;

            _ignoreCallbacks = true;

            if (_sliderTransition != null) _sliderTransition.value = d.TransitionDuration;
            if (_labelTransition != null) _labelTransition.text = d.TransitionDuration.ToString("F2");
            if (_toggleLoop != null) _toggleLoop.value = player.Loop;

            _ignoreCallbacks = false;
        }

        // ── Public API ────────────────────────────────────────────────────────
        public void LoadEntry(int index)
        {
            if (_catalogList == null) return;
            _catalogList.selectedIndex = index;
        }

        public void RefreshCatalog() => _catalogList?.RefreshItems();

        private static string FormatDuration(float s)
        {
            int m = Mathf.FloorToInt(s / 60f);
            int sec = Mathf.FloorToInt(s % 60f);
            return $"{m}:{sec:00}";
        }
    }
}
