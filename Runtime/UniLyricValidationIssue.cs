namespace UniLyricSync
{
    public enum UniLyricValidationSeverity
    {
        Warning = 0,
        Error = 1
    }

    public readonly struct UniLyricValidationIssue
    {
        public readonly UniLyricValidationSeverity Severity;
        public readonly int MarkerIndex;
        public readonly string Message;

        public UniLyricValidationIssue(UniLyricValidationSeverity severity, int markerIndex, string message)
        {
            Severity = severity;
            MarkerIndex = markerIndex;
            Message = message;
        }

        public override string ToString()
        {
            return MarkerIndex >= 0
                ? $"[{Severity}] Marker #{MarkerIndex}: {Message}"
                : $"[{Severity}] {Message}";
        }
    }
}
