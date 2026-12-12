using System.Text.RegularExpressions;

namespace PmnMinerApp.Services;

internal enum NodeSyncState { Unreachable, Synchronizing, Finalizing, Synchronized }

internal readonly record struct NodeSyncSnapshot(NodeSyncState State, int? PhasePercent = null);

internal sealed partial class NodeSyncTracker
{
    private static readonly TimeSpan ConfirmationLifetime = TimeSpan.FromSeconds(6);
    private DateTime _confirmedAt;
    private bool? _confirmed;
    private int? _phasePercent;
    private bool _finalizing;

    internal void Reset()
    {
        _confirmed = null;
        _confirmedAt = default;
        _phasePercent = null;
        _finalizing = false;
    }

    internal void ObserveProgress(string line)
    {
        var match = IbdProgress().Match(line);
        if (match.Success && int.TryParse(match.Groups[1].Value, out var percent) && percent is >= 0 and <= 100)
        {
            _phasePercent = percent < 100 ? percent : null;
            _finalizing = percent == 100;
        }
        else if (IbdRestarted().IsMatch(line))
        {
            _phasePercent = null;
            _finalizing = false;
        }
        else if (IbdCompleted().IsMatch(line))
        {
            _phasePercent = null;
            _finalizing = true;
        }
    }

    internal void Confirm(bool? result, DateTime now)
    {
        if (now < _confirmedAt) return;
        if (_confirmed == true && result != true)
        {
            _phasePercent = null;
            _finalizing = false;
        }
        _confirmed = result;
        _confirmedAt = now;
    }

    internal NodeSyncSnapshot Read(DateTime now)
    {
        if (_confirmed is null || now < _confirmedAt || now - _confirmedAt >= ConfirmationLifetime)
            return new(NodeSyncState.Unreachable);
        if (_confirmed == true) return new(NodeSyncState.Synchronized);
        return new(_finalizing ? NodeSyncState.Finalizing : NodeSyncState.Synchronizing, _phasePercent);
    }

    [GeneratedRegex(@"(?i)\bIBD:\s*Processed.*?\((\d{1,3})%\)")]
    private static partial Regex IbdProgress();

    [GeneratedRegex(@"(?i)\b(?:IBD started with peer|syncing ahead from current pruning point|IBD with peer .* completed with error)\b")]
    private static partial Regex IbdRestarted();

    [GeneratedRegex(@"(?i)\b(?:IBD with peer .* completed successfully|IBD complete|initial block download complete)\b")]
    private static partial Regex IbdCompleted();
}
