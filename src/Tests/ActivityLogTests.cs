using System.Net;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PmnMinerApp.Models;
using PmnMinerApp.Protocols;
using PmnMinerApp.Services;

internal static class ActivityLogTests
{
    internal static async Task RunAsync(Action<bool, string> check, int? livePort)
    {
        var time = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);
        var tracker = new NodeSyncTracker();
        tracker.Confirm(false, time);
        tracker.ObserveProgress("IBD: Processed 100 blocks (82%)");
        check(tracker.Read(time.AddSeconds(1)) == new NodeSyncSnapshot(NodeSyncState.Synchronizing, 82), "IBD logs provide phase progress");
        tracker.ObserveProgress("IBD: Processed 120 blocks (100%)");
        tracker.ObserveProgress("IBD with peer 127.0.0.1 completed successfully");
        tracker.ObserveProgress("Accepted block abc via relay");
        check(tracker.Read(time.AddSeconds(2)).State == NodeSyncState.Finalizing, "completion and relay logs never authorize mining");
        check(tracker.Read(time.AddMinutes(1)).State == NodeSyncState.Unreachable, "stale RPC status cannot unlock mining");
        tracker.Reset();
        tracker.Confirm(true, time.AddSeconds(3));
        check(tracker.Read(time.AddSeconds(3)).State == NodeSyncState.Synchronized, "a silent synchronized node unlocks mining");
        check(tracker.Read(time.AddSeconds(9)).State == NodeSyncState.Unreachable, "readiness expires");
        tracker.Confirm(false, time.AddSeconds(4));
        tracker.Confirm(true, time.AddSeconds(3));
        check(tracker.Read(time.AddSeconds(4)).State == NodeSyncState.Synchronizing, "late confirmation cannot resurrect readiness");
        tracker.Confirm(null, time.AddSeconds(5));
        check(tracker.Read(time.AddSeconds(5)).State == NodeSyncState.Unreachable, "RPC failure revokes readiness");

        var journal = new ActivityLogJournal();
        var tick = new LogEntry(time.ToLocalTime(), "Current hashrate is 1.2 Mhash/s", LogSeverity.Info, LogSource.Miner, LogStream.Stderr);
        var alert = new LogEntry(tick.Timestamp.AddSeconds(3), "Block submitted successfully!", LogSeverity.Info, LogSource.Miner, LogStream.Stdout);
        journal.Record(tick, paused: false);
        journal.Record(tick, paused: false);
        journal.Record(tick with { Timestamp = tick.Timestamp.AddSeconds(1), Message = "Current hashrate is 1.3 Mhash/s" }, paused: false);
        journal.Record(alert, paused: false);
        check(journal.Rows.Count == 2 && journal.Rows[0].CanExpand && journal.Rows[0].RepeatText == "×3"
              && journal.Rows[0].GroupText.Contains("1.2") && journal.ViewText().Contains("1.3")
              && journal.Snapshot().Length == 4, "Pruned groups periodic lines with all raw messages retained");
        journal.Mode = ActivityLogMode.Minimal;
        journal.Rebuild();
        check(journal.Rows.Count == 1 && journal.ViewText().Contains("Block submitted"), "Minimal retains a block verdict");
        var node = new LogEntry(tick.Timestamp.AddSeconds(4), "RPC timed out", LogSeverity.Warning, LogSource.Node, LogStream.Stderr);
        journal.Record(node, paused: true);
        journal.Mode = ActivityLogMode.Full;
        journal.Rebuild();
        check(journal.Rows.Count == 4 && journal.PendingCount == 1 && journal.Snapshot().Last().ExportText.Contains("[NODE/stderr]"),
            "mode switches preserve pause and export still includes the buffered raw line");
        journal.Resume();
        check(journal.Rows.Count == 5 && journal.PendingCount == 0 && journal.Rows[0].DisplayText == journal.Rows[1].DisplayText,
            "Full restores all lines including exact duplicates");

        var host = WebApplication.CreateSlimBuilder();
        host.Logging.ClearProviders();
        host.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listener => listener.Protocols = HttpProtocols.Http2));
        host.Services.AddGrpc();
        await using var app = host.Build();
        app.MapGrpcService<TestNodeRpc>();
        await app.StartAsync();
        var port = new Uri(app.Urls.Single()).Port;
        using var service = new NodeSyncService();
        check(await service.ReadAsync("127.0.0.1", port, CancellationToken.None) == true, "GetSyncStatus wire round trip accepts a synchronized node");
        TestNodeRpc.Result = new() { IsSynced = false };
        check(await service.ReadAsync("127.0.0.1", port, CancellationToken.None) == false, "GetSyncStatus false is distinguishable from unavailable");
        TestNodeRpc.Result.Error = new() { Message = "RPC failure" };
        check(await service.ReadAsync("127.0.0.1", port, CancellationToken.None) is null, "RPC payload errors cannot unlock mining");
        await app.StopAsync();
        check(await service.ReadAsync("127.0.0.1", port, CancellationToken.None) is null, "an offline RPC cannot unlock mining");

        if (livePort is int nodePort)
        {
            var liveState = await service.ReadAsync("127.0.0.1", nodePort, CancellationToken.None);
            check(liveState.HasValue, "the running Keryx node answers the real GetSyncStatus protocol");
            Console.WriteLine($"Running node GetSyncStatus: {liveState}");
        }
    }
}

public sealed class TestNodeRpc : RPC.RPCBase
{
    internal static GetSyncStatusResponseMessage Result { get; set; } = new() { IsSynced = true };

    public override async Task MessageStream(IAsyncStreamReader<KaspadRequest> requests, IServerStreamWriter<KaspadResponse> responses,
        ServerCallContext context)
    {
        if (await requests.MoveNext(context.CancellationToken) && requests.Current.GetSyncStatusRequest is not null)
            await responses.WriteAsync(new() { Id = requests.Current.Id, GetSyncStatusResponse = Result });
    }
}
