using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using PmnMinerApp.Infrastructure;
using PmnMinerApp.Models;

namespace PmnMinerApp.Services;

public sealed class ActivityLogRow(LogEntry first) : ObservableObject
{
    private List<LogEntry>? _group;
    public string DisplayText => (_group is null ? first : _group[^1]).DisplayText;
    public string Foreground => first.Foreground;
    public bool CanExpand => _group is not null;
    public string RepeatText => _group is null ? "" : $"×{_group.Count}";
    internal DateTime FirstAt => first.Timestamp;
    internal string GroupText => string.Join(Environment.NewLine, (_group ?? [first]).Select(entry => entry.DisplayText));

    internal void Append(LogEntry entry)
    {
        _group ??= [first];
        _group.Add(entry);
        Raise(nameof(DisplayText));
        Raise(nameof(CanExpand));
        Raise(nameof(RepeatText));
    }

    public override string ToString() => CanExpand ? $"{DisplayText}  {RepeatText}" : DisplayText;
}

internal sealed partial class ActivityLogJournal
{
    private static readonly TimeSpan GroupWindow = TimeSpan.FromSeconds(30);
    private readonly List<LogEntry> _entries = [];
    private readonly Dictionary<(LogSource, LogSeverity, string), ActivityLogRow> _groups = [];
    private int _projectedCount;
    internal ActivityLogMode Mode { get; set; } = ActivityLogMode.Pruned;
    internal ObservableCollection<ActivityLogRow> Rows { get; } = [];
    internal int PendingCount => _entries.Count - _projectedCount;

    internal void Record(LogEntry entry, bool paused)
    {
        _entries.Add(entry);
        if (!paused) Resume();
    }

    internal void Rebuild()
    {
        Rows.Clear();
        _groups.Clear();
        for (var index = 0; index < _projectedCount; index++) Project(_entries[index]);
    }

    internal void Resume()
    {
        for (; _projectedCount < _entries.Count; _projectedCount++) Project(_entries[_projectedCount]);
    }

    internal string ViewText() => string.Join(Environment.NewLine, Rows);
    internal LogEntry[] Snapshot() => _entries.ToArray();

    private void Project(LogEntry entry)
    {
        if (Mode == ActivityLogMode.Full)
        {
            Rows.Add(new(entry));
            return;
        }

        var group = GroupKey(entry);
        if (Mode == ActivityLogMode.Minimal && (group is not null || !IsMilestone(entry))) return;
        if (group is null)
        {
            _groups.Clear();
            Rows.Add(new(entry));
            return;
        }

        var key = (entry.Source, entry.Severity, group);
        if (_groups.TryGetValue(key, out var row) && entry.Timestamp - row.FirstAt < GroupWindow)
        {
            row.Append(entry);
            return;
        }

        row = new(entry);
        _groups[key] = row;
        Rows.Add(row);
    }

    private static string? GroupKey(LogEntry entry)
    {
        var line = entry.Message;
        if (entry.Source == LogSource.Node)
        {
            var relay = RelayWarning().Match(line);
            if (relay.Success) return relay.Value.ToLowerInvariant();
            if (entry.Severity != LogSeverity.Info) return null;
            var match = NodeRoutine().Match(line);
            if (match.Success) return match.Groups["family"].Value.ToLowerInvariant();
        }
        if (entry.Source == LogSource.Miner && entry.Severity == LogSeverity.Info)
        {
            var device = DeviceTick().Match(line);
            if (device.Success) return "device " + device.Groups["id"].Value;
            if (line.Contains("Current hashrate is", StringComparison.OrdinalIgnoreCase)) return "hashrate";
            if (line.Contains("Shares:", StringComparison.OrdinalIgnoreCase) && line.Contains("Pending:", StringComparison.OrdinalIgnoreCase))
                return "shares";
            if (ModelProgress().IsMatch(line)) return "download";
        }
        return null;
    }

    private static bool IsMilestone(LogEntry entry) => entry.Source == LogSource.Pmn
        || entry.Severity != LogSeverity.Info || Milestone().IsMatch(entry.Message);

    [GeneratedRegex(@"(?i)\b(?:HandleRelayBlockRequests|HandleRelayInvsFlow) flow error\b")]
    private static partial Regex RelayWarning();

    [GeneratedRegex(@"(?i)\b(?<family>IBD:\s*Processed|Accepted(?=\s+(?:block\b|\d+ blocks?\b))|Orphaned|Unorphaned|Processed(?=\s+\d+ blocks?)|Received(?=\s+\d+ UTXO)|Virtual-index cache|Tx throughput stats|P2P health|Connection manager|P2P Connected|Querying DNS seeder|Retrieved(?=\s+\d+ addresses))\b")]
    private static partial Regex NodeRoutine();

    [GeneratedRegex(@"(?i)\bDevice\s*#?\s*(?<id>\d+)\b[^\r\n]*?\b(?:hash(?:rate)?|[KMGT]?H(?:ash)?/s)\b")]
    private static partial Regex DeviceTick();

    [GeneratedRegex(@"(?i)\d+(?:[.,]\d+)?/\d+(?:[.,]\d+)?\s*(?:MB|GB)\s*\(\d{1,3}%\)")]
    private static partial Regex ModelProgress();

    [GeneratedRegex(@"(?i)\b(?:IBD started|IBD with peer .* completed|solver armed|model loaded|model .* ready|block submitted successfully|failed submitting block|claim accepted|IPFS daemon ready|GRPC Server start|GRPC Server stopp|GPU inference verified|TLS session established)")]
    private static partial Regex Milestone();
}
