using System;
using TMPro;
using UnityEngine;

namespace UniLyricSync
{
    /// <summary>
    /// Layer 3 Runtime player. Plays a <see cref="UniLyricData"/> asset through an <see cref="AudioSource"/>
    /// and highlights words smoothly on a <see cref="TMP_Text"/> component.
    /// Zero references to UnityEditor; safe for Windows, Android, and iOS builds.
    /// </summary>
    [AddComponentMenu("UniLyricSync/Lyric Player")]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(AudioSource))]
    public sealed class UniLyricPlayer : MonoBehaviour
    {
        [Header("Data")]
        [SerializeField] private UniLyricData data;
        [SerializeField] private TMP_Text tmpText;
        [SerializeField] private AudioSource audioSource;

        [Header("Playback")]
        [SerializeField] private bool playOnStart = true;
        [SerializeField] private bool loop = false;

        /// <summary>Invoked when the active word changes to a valid marker index.</summary>
        public event Action<int, UniLyricMarker> OnWordHighlighted;

        /// <summary>Invoked once when the track finishes playing.</summary>
        public event Action OnPlaybackComplete;

        private Color32[] _wordColors = Array.Empty<Color32>();
        private int[] _charToMarkerMap = Array.Empty<int>();
        private int _currentWordIndex = -1;
        private float _currentTime;
        private float _trackDuration;
        private bool _isPlaying;
        private bool _isPaused;
        private bool _isAppPaused;
        private bool _hasCompleted;
        private bool _isBound;

        public UniLyricData Data => data;
        public TMP_Text TmpText => tmpText;
        public AudioSource AudioSource => audioSource;
        public bool Loop { get => loop; set => loop = value; }
        public bool IsPlaying => _isPlaying && !_isPaused;
        public bool IsPaused => _isPlaying && _isPaused;
        public float CurrentTime => _currentTime;
        public float Duration => _trackDuration;
        public int CurrentWordIndex => _currentWordIndex;

        private void Awake()
        {
            if (audioSource == null)
                audioSource = GetComponent<AudioSource>();

            BindData();
        }

        private void Start()
        {
            if (playOnStart && data != null)
                Play();
        }

        private void Update()
        {
            if (!_isPlaying || _isPaused || _isAppPaused || data == null)
                return;

            AudioClip clip = data.AudioClip;
            bool clipEnded = false;

            if (clip != null && audioSource != null)
            {
                if (audioSource.isPlaying)
                {
                    _currentTime = clip.frequency > 0
                        ? audioSource.timeSamples / (float)clip.frequency
                        : audioSource.time;
                }
                else
                {
                    _currentTime = _trackDuration;
                    clipEnded = true;
                }
            }
            else
            {
                _currentTime += Time.deltaTime;
                if (_trackDuration > 0f && _currentTime >= _trackDuration)
                {
                    _currentTime = _trackDuration;
                    clipEnded = true;
                }
            }

            EvaluateAtTime(_currentTime);

            if (clipEnded)
                CompletePlayback();
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            _isAppPaused = pauseStatus;
        }

        /// <summary>
        /// Assigns a new <see cref="UniLyricData"/> asset and resets playback state.
        /// </summary>
        public void SetData(UniLyricData newData)
        {
            Stop();
            data = newData;
            _isBound = false;
            BindData();
        }

        /// <summary>
        /// Assigns a new <see cref="TMP_Text"/> target and binds the current track to it.
        /// </summary>
        public void SetTargetText(TMP_Text text)
        {
            tmpText = text;
            _isBound = false;
            BindData();
        }

        /// <summary>
        /// Starts playback from the beginning of the track.
        /// </summary>
        public void Play()
        {
            if (data == null)
            {
                Debug.LogWarning("[UniLyricPlayer] No UniLyricData assigned.", this);
                return;
            }

            if (!_isBound)
                BindData();

            _currentTime = 0f;
            _currentWordIndex = -1;
            _hasCompleted = false;
            _isPaused = false;
            _isPlaying = true;

            if (audioSource != null && data.AudioClip != null)
            {
                audioSource.clip = data.AudioClip;
                audioSource.loop = false;
                audioSource.time = 0f;
                audioSource.Play();
            }

            EvaluateAtTime(0f);
        }

        public void Pause()
        {
            if (!_isPlaying || _isPaused)
                return;

            _isPaused = true;
            if (audioSource != null && audioSource.isPlaying)
                audioSource.Pause();
        }

        public void Resume()
        {
            if (!_isPlaying || !_isPaused)
                return;

            _isPaused = false;
            if (audioSource != null && data != null && data.AudioClip != null)
                audioSource.UnPause();
        }

        public void Stop()
        {
            _isPlaying = false;
            _isPaused = false;
            _currentTime = 0f;
            _currentWordIndex = -1;
            _hasCompleted = false;

            if (audioSource != null && audioSource.isPlaying)
                audioSource.Stop();

            if (data != null && _isBound)
                EvaluateAtTime(0f, fireEvents: false);
        }

        /// <summary>
        /// Seeks playback and highlight state to <paramref name="timeSeconds"/>.
        /// </summary>
        public void Seek(float timeSeconds)
        {
            if (data == null)
                return;

            if (!_isBound)
                BindData();

            float clamped = Mathf.Max(0f, timeSeconds);
            if (_trackDuration > 0f && clamped > _trackDuration)
                clamped = _trackDuration;

            _currentTime = clamped;
            _hasCompleted = false;

            if (audioSource != null && data.AudioClip != null)
            {
                audioSource.clip = data.AudioClip;
                int maxSamples = Mathf.Max(0, data.AudioClip.samples - 1);
                int targetSample = Mathf.Clamp(Mathf.RoundToInt(clamped * data.AudioClip.frequency), 0, maxSamples);
                audioSource.timeSamples = targetSample;
            }

            EvaluateAtTime(clamped);
        }

        /// <summary>
        /// Deterministically evaluates highlight colours and word events at <paramref name="timeSeconds"/>.
        /// Can be called directly in tests without audio hardware.
        /// </summary>
        public void EvaluateAtTime(float timeSeconds, bool fireEvents = true)
        {
            if (data == null)
                return;

            if (!_isBound)
                BindData();

            _currentTime = timeSeconds;

            UniLyricMarker[] markers = data.Markers;
            EnsureWordColorBuffer(markers.Length);

            UniLyricEvaluator.EvaluateAllWordColors(data, timeSeconds, _wordColors, out int activeIndex);

            if (tmpText != null)
                UniLyricEvaluator.ApplyColorsToTMP(tmpText, data.DefaultColor, _wordColors, _charToMarkerMap);

            if (fireEvents && activeIndex != _currentWordIndex)
            {
                _currentWordIndex = activeIndex;
                if (activeIndex >= 0 && activeIndex < markers.Length)
                    OnWordHighlighted?.Invoke(activeIndex, markers[activeIndex]);
            }
        }

        /// <summary>
        /// Binds the current track's lyrics and lookup buffers to <see cref="tmpText"/>.
        /// </summary>
        public void BindData()
        {
            if (data == null)
            {
                _wordColors = Array.Empty<Color32>();
                _charToMarkerMap = Array.Empty<int>();
                _trackDuration = 0f;
                _isBound = false;
                return;
            }

            data.MigrateIfNeeded();
            _trackDuration = UniLyricEvaluator.GetTrackDuration(data);

            UniLyricMarker[] markers = data.Markers;
            EnsureWordColorBuffer(markers.Length);
            UniLyricEvaluator.BuildCharToMarkerMap(data, ref _charToMarkerMap);

            if (tmpText != null)
            {
                tmpText.text = data.LyricsText;
                tmpText.ForceMeshUpdate(true, true);
            }

            _isBound = true;
            EvaluateAtTime(_currentTime, fireEvents: false);
        }

        private void EnsureWordColorBuffer(int count)
        {
            if (_wordColors == null || _wordColors.Length < count)
                _wordColors = count > 0 ? new Color32[count] : Array.Empty<Color32>();
        }

        private void CompletePlayback()
        {
            _isPlaying = false;
            _isPaused = false;
            if (!_hasCompleted)
            {
                _hasCompleted = true;
                OnPlaybackComplete?.Invoke();
            }

            if (loop)
                Play();
        }
    }
}
