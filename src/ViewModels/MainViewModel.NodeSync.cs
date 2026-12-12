using PmnMinerApp.Services;

namespace PmnMinerApp.ViewModels;

public sealed partial class MainViewModel
{
    private readonly NodeSyncService _nodeSyncService = new();
    private NodeSyncSnapshot _nodeSyncDisplay;
    private long _nodeSyncRevision;
    private long _nodeProbeNumber;
    private long _lastAppliedNodeProbe;

    private bool NodeReady => _nodeSyncTracker.Read(DateTime.UtcNow).State == NodeSyncState.Synchronized;

    private async Task<bool> CheckNodeSyncAsync(CancellationToken ct)
    {
        if (!IsSoloMode) return false;
        var revision = _nodeSyncRevision;
        var probe = ++_nodeProbeNumber;
        var synced = await _nodeSyncService.ReadAsync(NodeAddress.Trim(), NodePort, ct);
        if (!IsSoloMode || revision != _nodeSyncRevision || _shutdownStarted)
            return false;

        if (probe < _lastAppliedNodeProbe) return synced == true && NodeReady;
        _lastAppliedNodeProbe = probe;
        _nodeSyncTracker.Confirm(synced, DateTime.UtcNow);
        _nodeReachable = synced.HasValue;
        ApplyNodeSyncDisplay();
        RefreshCommands();
        return synced == true;
    }

    private void ResetNodeSync()
    {
        _nodeSyncRevision++;
        _nodeSyncTracker.Reset();
        _nodeReachable = false;
        _nodeSyncDisplay = default;
        RefreshNodeSyncText();
        RefreshCommands();
    }

    private void ApplyNodeSyncDisplay()
    {
        var snapshot = _nodeSyncTracker.Read(DateTime.UtcNow);
        var changed = _nodeSyncDisplay != snapshot;
        if (changed)
        {
            _nodeSyncDisplay = snapshot;
            RefreshNodeSyncText();
        }
        if (!IsSoloMode || _miner.IsRunning || _activeBlockers.Count > 0
            || _statusKey is "StatusInitializing" or "StatusDetecting" or "StatusStopping" or "StatusNvidiaUnavailable" or "StatusNoGpu")
            return;

        var status = snapshot.State switch
        {
            NodeSyncState.Synchronized => "StatusNodeSynchronized",
            NodeSyncState.Finalizing => "StatusNodeFinalizing",
            NodeSyncState.Synchronizing => "StatusNodeSynchronizing",
            _ when changed && _statusKey != "StatusStartingNode" => "StatusNodeUnavailable",
            _ => _statusKey
        };
        if (status != _statusKey) SetStatus(status);
    }
}
