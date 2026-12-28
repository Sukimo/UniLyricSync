using System;
using TMPro;
using UnityEngine;

namespace UniLyricSync
{
    [AddComponentMenu("UniLyricSync/Lyric Player")]
    [RequireComponent(typeof(AudioSource))]
    public class UniLyricPlayer : MonoBehaviour
    {
        private const float ColorSnapEpsilonSqr = 0.00001f;

        // ── Inspector ─────────────────────────────────────────────────────────
        [Header("Data")]
        public UniLyricData data;
        public TMP_Text tmpText;

        [Header("Playback")]
        public bool playOnStart = true;
        public bool loop = false;

        [Header("Advanced")]
        [Tooltip("Disable to drive TMP vertex colours yourself via OnWordHighlighted.")]
        public bool useBuiltInEffect = true;

        // ── Events ────────────────────────────────────────────────────────────
        public event Action<int, string> OnWordHighlighted;
        public event Action OnPlaybackComplete;

        // ── Public read-only ──────────────────────────────────────────────────
        public bool IsPlaying => _audioSource != null && _audioSource.isPlaying;
        public int CurrentWordIndex => _currentWordIndex;
        public float CurrentTime => _audioSource != null && _audioSource.clip != null
                                        ? (float)_audioSource.timeSamples
                                          / Mathf.Max(1, _audioSource.clip.frequency)
                                        : 0f;

        // ── Private ───────────────────────────────────────────────────────────
        private AudioSource _audioSource;
        private int _currentWordIndex = -1;
        private int _nextMarkerIndex = 0;
        private bool _finished = false;
        private bool _endMarkerTriggered = false;
        private bool _colorsSettled = true;

        // Per-word current colours (lerp state)
        private Color[] _currentColors;

        // _charToWordIndex[i] = which word index character i belongs to (-1 = space/newline)
        private int[] _charToWordIndex;

        // ── Unity ─────────────────────────────────────────────────────────────
        private void Awake() => _audioSource = GetComponent<AudioSource>();

        private void Start()
        {
            if (playOnStart) Play();
        }

        private void Update()
        {
            if (data == null || tmpText == null) return;

            bool isPlaying = IsPlaying;
            if (!isPlaying && _colorsSettled && (_finished || _currentWordIndex < 0))
                return;

            // End marker check (runs BEFORE end-of-clip so it wins over loop)
            if (!_endMarkerTriggered && isPlaying && data.endMarkerTime > 0f
                && CurrentTime >= data.endMarkerTime)
            {
                _endMarkerTriggered = true;
                _currentWordIndex = -2; // fade all words to doneColor
                _colorsSettled = false;

                _audioSource.Stop();

                _finished = true;
                OnPlaybackComplete?.Invoke();
                if (loop)
                {
                    Play();
                    return;
                }
                if (useBuiltInEffect) ApplyVertexColors();
                return;
            }

            // Natural end-of-clip detection
            if (!_finished && !isPlaying && _audioSource.clip != null
                && _audioSource.timeSamples == 0 && _currentWordIndex >= 0)
            {
                _finished = true;
                OnPlaybackComplete?.Invoke();
                if (loop)
                {
                    Play();
                    return;
                }
            }

            if (isPlaying)
                AdvanceMarkers();

            if (useBuiltInEffect && !_colorsSettled)
                ApplyVertexColors();
        }

        // ── Public API ────────────────────────────────────────────────────────
        public void Play()
        {
            if (data == null)
            { Debug.LogWarning("[UniLyricPlayer] No UniLyricData assigned.", this); return; }
            if (data.audioClip == null)
            { Debug.LogWarning("[UniLyricPlayer] UniLyricData has no AudioClip.", this); return; }
            if (tmpText == null)
            { Debug.LogWarning("[UniLyricPlayer] No TMP_Text assigned.", this); return; }

            data.ValidateAndNormalize();

            tmpText.text = data.lyricsText;
            tmpText.ForceMeshUpdate();

            BuildCharToWordMap();
            InitColorArrays();

            _currentWordIndex = -1;
            _nextMarkerIndex = 0;
            _finished = false;
            _endMarkerTriggered = false;
            _colorsSettled = false;

            if (useBuiltInEffect)
                ApplyVertexColors();

            _audioSource.clip = data.audioClip;
            _audioSource.loop = false;
            _audioSource.Play();
        }

        public void Stop()
        {
            _audioSource?.Stop();
            _currentWordIndex = -1;
            _nextMarkerIndex = 0;
            _finished = false;
            _endMarkerTriggered = false;
            _colorsSettled = true;
            ResetAllColors();
        }

        public void Pause()
        {
            if (_audioSource == null) return;
            if (_audioSource.isPlaying) _audioSource.Pause();
            else _audioSource.UnPause();
        }

        public void SeekTo(float seconds)
        {
            if (data?.audioClip == null) return;
            seconds = Mathf.Clamp(seconds, 0f, data.audioClip.length);
            _audioSource.timeSamples = Mathf.RoundToInt(seconds * data.audioClip.frequency);

            _nextMarkerIndex = 0;
            _currentWordIndex = data.GetActiveWordIndex(seconds);
            _colorsSettled = false;
            _endMarkerTriggered = data.endMarkerTime > 0f && seconds >= data.endMarkerTime;

            for (int i = 0; i < data.markers.Count; i++)
            {
                if (data.markers[i].time <= seconds) _nextMarkerIndex = i + 1;
                else break;
            }
        }

        // ── Internal ──────────────────────────────────────────────────────────
        private void AdvanceMarkers()
        {
            float t = CurrentTime;
            string[] words = data.Words;
            while (_nextMarkerIndex < data.markers.Count
                   && data.markers[_nextMarkerIndex].time <= t)
            {
                UniLyricMarker m = data.markers[_nextMarkerIndex];
                _currentWordIndex = m.wordIndex;
                _colorsSettled = false;

                string word = !string.IsNullOrEmpty(m.word)
                    ? m.word
                    : (m.wordIndex >= 0 && m.wordIndex < words.Length ? words[m.wordIndex] : string.Empty);

                OnWordHighlighted?.Invoke(m.wordIndex, word);
                _nextMarkerIndex++;
            }
        }

        private void InitColorArrays()
        {
            if (data == null) return;
            int n = data.Words.Length;
            if (_currentColors == null || _currentColors.Length != n)
                _currentColors = new Color[n];
            for (int i = 0; i < n; i++)
                _currentColors[i] = data.defaultColor;
        }

        private void BuildCharToWordMap()
        {
            TMP_TextInfo ti = tmpText.textInfo;
            int totalChars = ti.characterCount;

            if (_charToWordIndex == null || _charToWordIndex.Length != totalChars)
                _charToWordIndex = new int[totalChars];

            for (int i = 0; i < totalChars; i++)
                _charToWordIndex[i] = -1;

            string[] words = data.Words;
            if (words.Length == 0) return;

            int wordIdx = 0;
            int charsInWord = 0;

            for (int ci = 0; ci < totalChars; ci++)
            {
                TMP_CharacterInfo ch = ti.characterInfo[ci];

                if (!ch.isVisible)
                {
                    if (charsInWord > 0)
                    {
                        wordIdx++;
                        charsInWord = 0;
                        if (wordIdx >= words.Length) break;
                    }
                    continue;
                }

                if (wordIdx >= words.Length) break;

                _charToWordIndex[ci] = wordIdx;
                charsInWord++;

                if (charsInWord >= words[wordIdx].Length)
                {
                    wordIdx++;
                    charsInWord = 0;
                    if (wordIdx >= words.Length) break;
                }
            }

            if (wordIdx < words.Length)
                Debug.LogWarning(
                    $"[UniLyricPlayer] BuildCharToWordMap: only mapped {wordIdx}/{words.Length} words. " +
                    "Check that tmpText.text matches data.lyricsText exactly.");
        }

        private void ApplyVertexColors()
        {
            TMP_TextInfo textInfo = tmpText.textInfo;
            if (textInfo == null || textInfo.characterCount == 0) return;
            if (_currentColors == null || _charToWordIndex == null) return;

            float s = Mathf.Clamp01(data.transitionSmoothness);
            bool instantSnap = s <= 0.0001f;
            float lerpT = instantSnap ? 1f : 1f - Mathf.Pow(s, Time.deltaTime * 60f);

            string[] words = data.Words;
            int wordCount = Mathf.Min(words.Length, _currentColors.Length);
            bool allSettled = true;

            for (int w = 0; w < wordCount; w++)
            {
                Color target;
                if (_currentWordIndex == -2)
                    target = data.doneColor;
                else if (w == _currentWordIndex)
                    target = data.highlightColor;
                else if (w < _currentWordIndex)
                    target = data.doneColor;
                else
                    target = data.defaultColor;

                if (instantSnap)
                {
                    _currentColors[w] = target;
                }
                else
                {
                    Color next = Color.Lerp(_currentColors[w], target, lerpT);
                    if (ColorDiffSqr(next, target) <= ColorSnapEpsilonSqr)
                    {
                        _currentColors[w] = target;
                    }
                    else
                    {
                        _currentColors[w] = next;
                        allSettled = false;
                    }
                }
            }

            bool colorsDirty = false;
            int totalChars = textInfo.characterCount;
            int mapLen = _charToWordIndex.Length;

            for (int ci = 0; ci < totalChars; ci++)
            {
                TMP_CharacterInfo ch = textInfo.characterInfo[ci];
                if (!ch.isVisible) continue;

                int wIdx = ci < mapLen ? _charToWordIndex[ci] : -1;
                if (wIdx < 0 || wIdx >= wordCount) continue;

                int mi = ch.materialReferenceIndex;
                int vi = ch.vertexIndex;
                Color32[] cols = textInfo.meshInfo[mi].colors32;
                if (vi + 3 >= cols.Length) continue;

                Color32 c32 = _currentColors[wIdx];
                cols[vi] = c32;
                cols[vi + 1] = c32;
                cols[vi + 2] = c32;
                cols[vi + 3] = c32;
                colorsDirty = true;
            }

            if (colorsDirty)
                tmpText.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);

            _colorsSettled = allSettled;
        }

        private static float ColorDiffSqr(Color a, Color b)
        {
            float dr = a.r - b.r;
            float dg = a.g - b.g;
            float db = a.b - b.b;
            float da = a.a - b.a;
            return dr * dr + dg * dg + db * db + da * da;
        }

        private void ResetAllColors()
        {
            if (tmpText == null || data == null) return;
            tmpText.ForceMeshUpdate();
            TMP_TextInfo ti = tmpText.textInfo;

            Color32 def = data.defaultColor;
            for (int mi = 0; mi < ti.materialCount; mi++)
            {
                Color32[] cols = ti.meshInfo[mi].colors32;
                for (int i = 0; i < cols.Length; i++) cols[i] = def;
            }
            tmpText.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);

            if (_currentColors != null)
            {
                for (int i = 0; i < _currentColors.Length; i++)
                    _currentColors[i] = data.defaultColor;
            }
        }
    }
}
