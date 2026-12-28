using System;

namespace UniLyricSync
{
    /// <summary>
    /// Timing and character-span contract for a single word inside <see cref="UniLyricData.LyricsText"/>.
    /// </summary>
    [Serializable]
    public struct UniLyricMarker : IEquatable<UniLyricMarker>
    {
        /// <summary>Start time in seconds from the beginning of the AudioClip (>= 0).</summary>
        public float startTime;

        /// <summary>End time in seconds from the beginning of the AudioClip (>= startTime).</summary>
        public float endTime;

        /// <summary>0-based UTF-16 character index in <see cref="UniLyricData.LyricsText"/> (>= 0).</summary>
        public int charStart;

        /// <summary>Character count in <see cref="UniLyricData.LyricsText"/> (>= 1).</summary>
        public int charLength;

        public UniLyricMarker(float startTime, float endTime, int charStart, int charLength)
        {
            this.startTime = startTime;
            this.endTime = endTime;
            this.charStart = charStart;
            this.charLength = charLength;
        }

        public float Duration => endTime > startTime ? endTime - startTime : 0f;

        public int CharEnd => charStart + charLength;

        public bool ContainsCharIndex(int charIndex)
        {
            return charIndex >= charStart && charIndex < charStart + charLength;
        }

        public bool Equals(UniLyricMarker other)
        {
            return startTime.Equals(other.startTime)
                && endTime.Equals(other.endTime)
                && charStart == other.charStart
                && charLength == other.charLength;
        }

        public override bool Equals(object obj)
        {
            return obj is UniLyricMarker other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(startTime, endTime, charStart, charLength);
        }
    }
}
