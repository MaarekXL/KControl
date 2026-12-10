namespace PmnMinerApp.Models;

internal enum RewardSource { Solo, Suprnova, Unavailable }
internal enum RewardKind { Block, Escrow, PoolCredit, PoolPayout }

internal sealed record RewardEntry(string Id, RewardKind Kind, DateTimeOffset At, decimal Krx, string? TransactionId = null, bool Pending = false);

internal sealed record RewardSnapshot(decimal? Credited, decimal? Paid, IReadOnlyList<RewardEntry> Entries);

internal sealed class RewardSession(RewardSource source, string address, DateTimeOffset started)
{
    internal Guid Id { get; } = Guid.NewGuid();
    internal RewardSource Source { get; } = source;
    internal string Address { get; } = address;
    internal DateTimeOffset Started { get; } = started;
    internal DateTimeOffset? Ended { get; set; }
    internal DateTimeOffset NextRefresh { get; set; }
    internal bool Refreshing { get; set; }
    internal HashSet<string> EscrowClaims { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal long? PendingEscrowSompi { get; set; }
    internal long? ClaimedEscrowSompi { get; set; }
    internal long? AcceptedBlocks { get; set; }
}
