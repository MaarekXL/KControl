namespace PmnMinerApp.Models;

public enum LogSeverity { Info, Warning, Error }
public enum LogSource { Pmn, Miner, Node }
public enum LogStream { Application, Stdout, Stderr }
public enum ActivityLogMode { Full, Pruned, Minimal }

public sealed record LogEntry(DateTime Timestamp, string Message, LogSeverity Severity,
    LogSource Source = LogSource.Pmn, LogStream Stream = LogStream.Application)
{
    public string DisplayText => $"[{Timestamp:HH:mm:ss}] [{SourceLabel}] {Message}";
    public string ExportText => $"[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz}] [{SourceLabel}/{Stream.ToString().ToLowerInvariant()}] {Message}";

    private string SourceLabel => Source switch { LogSource.Miner => "MINER", LogSource.Node => "NODE", _ => "PMN" };
    public string Foreground => Severity switch
    {
        LogSeverity.Error => "#FF8493",
        LogSeverity.Warning => "#F2C66D",
        _ => "#B6C5DE"
    };
}
