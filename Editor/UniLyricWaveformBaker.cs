// This file is inside the Editor folder — it will NOT be included in player builds.
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace UniLyricSync.Editor
{
    /// <summary>
    /// Bakes an AudioClip's sample data into a Texture2D waveform preview for the Timeline Editor.
    ///
    /// Editor-only cache architecture:
    ///   1. RAM cache: Dictionary&lt;AudioClip, Texture2D&gt; (HideFlags.HideAndDontSave, disposed on reload)
    ///   2. Disk cache: Library/UniLyricSync/Waveforms/&lt;clipGuid&gt;_&lt;dependencyHash&gt;.png
    ///
    /// Never writes textures or sub-assets into shipped UniLyricData .asset files.
    /// </summary>
    public static class UniLyricWaveformBaker
    {
        private const int TexWidth = 1024;
        private const int TexHeight = 64;
        private const int ChunkFrames = 65536;
        private const string CacheDir = "Library/UniLyricSync/Waveforms";

        private static readonly Color32 BackgroundColor = new Color(0.10f, 0.15f, 0.22f, 1f);
        private static readonly Color WaveColor = new Color(0.22f, 0.62f, 0.87f, 1f);
        private static readonly Color WaveEdgeColor = WaveColor * 0.7f;
        private static readonly Color32 MidLineColor = new Color(0.20f, 0.30f, 0.38f, 1f);

        private static readonly Dictionary<AudioClip, Texture2D> MemoryCache = new Dictionary<AudioClip, Texture2D>();
        private static bool _cleanupRegistered;

        /// <summary>
        /// Zero-alloc lookup for OnGUI. Returns the in-memory cached waveform texture if ready, or null.
        /// </summary>
        public static Texture2D GetCached(AudioClip clip)
        {
            if (clip == null) return null;
            if (MemoryCache.TryGetValue(clip, out Texture2D tex) && tex != null)
                return tex;
            return null;
        }

        /// <summary>
        /// Returns the waveform texture from RAM cache, disk cache (Library/), or bakes it on demand.
        /// Call outside OnGUI (e.g. via EditorApplication.delayCall).
        /// </summary>
        public static Texture2D GetOrBake(AudioClip clip)
        {
            if (clip == null) return null;

            Texture2D cached = GetCached(clip);
            if (cached != null) return cached;

            string diskPath = GetDiskCachePath(clip);
            if (!string.IsNullOrEmpty(diskPath) && File.Exists(diskPath))
            {
                Texture2D loaded = TryLoadFromDisk(diskPath);
                if (loaded != null)
                {
                    StoreInMemoryCache(clip, loaded);
                    return loaded;
                }
            }

            Texture2D baked = BakeTexture(clip);
            StoreInMemoryCache(clip, baked);

            if (!string.IsNullOrEmpty(diskPath))
                TrySaveToDisk(baked, diskPath);

            return baked;
        }

        /// <summary>
        /// Disposes all in-memory waveform textures. Automatically called before assembly reload.
        /// </summary>
        public static void DisposeMemoryCache()
        {
            foreach (var kvp in MemoryCache)
            {
                if (kvp.Value != null)
                    Object.DestroyImmediate(kvp.Value);
            }
            MemoryCache.Clear();
        }

        private static Texture2D BakeTexture(AudioClip clip)
        {
            if (clip.samples <= 0 || clip.channels <= 0)
            {
                Debug.LogWarning($"[UniLyricSync] '{clip.name}' has no readable audio samples.");
                return MakeErrorTexture();
            }

            string assetPath = AssetDatabase.GetAssetPath(clip);
            if (!string.IsNullOrEmpty(assetPath))
            {
                AudioImporter importer = AssetImporter.GetAtPath(assetPath) as AudioImporter;
                if (importer != null && importer.defaultSampleSettings.loadType == AudioClipLoadType.Streaming)
                {
                    Debug.LogWarning(
                        $"[UniLyricSync] '{clip.name}' Load Type is Streaming — " +
                        "GetData() will return zeros. Change Load Type to " +
                        "'Compressed In Memory' or 'Decompress On Load' in the AudioClip Inspector.");
                    return MakeErrorTexture();
                }
            }

            float[] peaks = new float[TexWidth];
            if (!TryComputePeaksChunked(clip, peaks))
            {
                Debug.LogWarning(
                    $"[UniLyricSync] GetData() failed for '{clip.name}'. " +
                    "Make sure Load Type is not Streaming.");
                return MakeErrorTexture();
            }

            return BuildWaveformTexture(peaks);
        }

        private static void StoreInMemoryCache(AudioClip clip, Texture2D tex)
        {
            if (!_cleanupRegistered)
            {
                _cleanupRegistered = true;
                AssemblyReloadEvents.beforeAssemblyReload += DisposeMemoryCache;
            }

            if (MemoryCache.TryGetValue(clip, out Texture2D existing) && existing != null && existing != tex)
                Object.DestroyImmediate(existing);

            MemoryCache[clip] = tex;
        }

        private static string GetDiskCachePath(AudioClip clip)
        {
            string assetPath = AssetDatabase.GetAssetPath(clip);
            if (string.IsNullOrEmpty(assetPath)) return null;

            string guid = AssetDatabase.AssetPathToGUID(assetPath);
            if (string.IsNullOrEmpty(guid)) return null;

            Hash128 depHash = AssetDatabase.GetAssetDependencyHash(assetPath);
            return Path.Combine(CacheDir, $"{guid}_{depHash}.png");
        }

        private static Texture2D TryLoadFromDisk(string diskPath)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(diskPath);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                if (tex.LoadImage(bytes, markNonReadable: true))
                    return tex;

                Object.DestroyImmediate(tex);
            }
            catch
            {
                // Corrupt or inaccessible cache file — fall through and re-bake.
            }
            return null;
        }

        private static void TrySaveToDisk(Texture2D tex, string diskPath)
        {
            try
            {
                string dir = Path.GetDirectoryName(diskPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                byte[] png = tex.EncodeToPNG();
                if (png != null && png.Length > 0)
                    File.WriteAllBytes(diskPath, png);
            }
            catch
            {
                // Non-fatal: RAM cache still works even if disk write fails.
            }
        }

        private static bool TryComputePeaksChunked(AudioClip clip, float[] peaks)
        {
            int totalFrames = clip.samples;
            int channels = clip.channels;
            float invChannels = 1f / channels;

            if (totalFrames < TexWidth)
            {
                float[] samples = new float[totalFrames * channels];
                if (!clip.GetData(samples, 0)) return false;

                for (int px = 0; px < TexWidth; px++)
                {
                    int frame = (int)((long)px * totalFrames / TexWidth);
                    int baseIdx = frame * channels;
                    float sum = 0f;
                    for (int c = 0; c < channels; c++)
                        sum += Mathf.Abs(samples[baseIdx + c]);
                    peaks[px] = sum * invChannels;
                }
                return true;
            }

            int bufferFrames = Mathf.Min(ChunkFrames, totalFrames);
            float[] chunk = new float[bufferFrames * channels];

            for (int offsetFrames = 0; offsetFrames < totalFrames; offsetFrames += bufferFrames)
            {
                int framesToRead = Mathf.Min(bufferFrames, totalFrames - offsetFrames);

                float[] targetBuf = framesToRead == bufferFrames
                    ? chunk
                    : new float[framesToRead * channels];

                if (!clip.GetData(targetBuf, offsetFrames))
                    return false;

                for (int f = 0; f < framesToRead; f++)
                {
                    int baseIdx = f * channels;
                    float sum = 0f;
                    for (int c = 0; c < channels; c++)
                        sum += Mathf.Abs(targetBuf[baseIdx + c]);

                    float mono = sum * invChannels;
                    int px = (int)((long)(offsetFrames + f) * TexWidth / totalFrames);
                    if (px >= TexWidth) px = TexWidth - 1;
                    if (mono > peaks[px]) peaks[px] = mono;
                }
            }

            return true;
        }

        private static Texture2D BuildWaveformTexture(float[] peaks)
        {
            Texture2D tex = new Texture2D(TexWidth, TexHeight, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            Color32[] pixels = new Color32[TexWidth * TexHeight];

            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = BackgroundColor;

            int midY = TexHeight / 2;
            int midRowOffset = midY * TexWidth;
            for (int px = 0; px < TexWidth; px++)
                pixels[midRowOffset + px] = MidLineColor;

            for (int px = 0; px < TexWidth; px++)
            {
                int halfHeight = Mathf.RoundToInt(peaks[px] * (TexHeight * 0.5f - 1));
                float invDenom = 1f / (halfHeight + 1);

                for (int dy = -halfHeight; dy <= halfHeight; dy++)
                {
                    int y = midY + dy;
                    if (y >= 0 && y < TexHeight)
                    {
                        float edge = 1f - Mathf.Abs(dy) * invDenom;
                        Color32 barCol = Color.Lerp(WaveEdgeColor, WaveColor, edge);
                        pixels[y * TexWidth + px] = barCol;
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeErrorTexture()
        {
            Texture2D t = new Texture2D(TexWidth, TexHeight, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            Color32[] px = new Color32[TexWidth * TexHeight];
            Color32 bg = new Color(0.3f, 0.05f, 0.05f, 1f);
            Color32 err = new Color(0.8f, 0.15f, 0.15f, 1f);

            for (int i = 0; i < px.Length; i++) px[i] = bg;

            int minDim = Mathf.Min(TexWidth, TexHeight);
            for (int i = 0; i < minDim; i++)
            {
                int y1 = Mathf.RoundToInt(i * (TexHeight / (float)minDim));
                int x1 = Mathf.RoundToInt(i * (TexWidth / (float)minDim));
                int x2 = TexWidth - 1 - x1;
                if (x1 < TexWidth && y1 < TexHeight) px[y1 * TexWidth + x1] = err;
                if (x2 >= 0 && y1 < TexHeight) px[y1 * TexWidth + x2] = err;
            }

            t.SetPixels32(px);
            t.Apply();
            return t;
        }
    }
}
