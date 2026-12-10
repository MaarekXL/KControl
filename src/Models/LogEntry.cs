namespace KeryxControl.Models;

public enum LogSeverity { Info, Warning, Error }

public sealed record LogEntry(DateTime Timestamp, string Message, LogSeverity Severity)
{
    public string DisplayText => $"[{Timestamp:HH:mm:ss}] {Message}";
    public string Foreground => Severity switch
    {
        LogSeverity.Error => "#FF8493",
        LogSeverity.Warning => "#F2C66D",
        _ => "#B6C5DE"
    };
}
