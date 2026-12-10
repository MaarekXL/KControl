using System.Globalization;
using System.Text.RegularExpressions;
using PmnMinerApp.Models;
using PmnMinerApp.Services;

namespace PmnMinerApp.ViewModels;

public sealed partial class MainViewModel
{
    private readonly RewardService _rewardService = new();
    private RewardSession? _rewardSession;
    private RewardSnapshot? _rewardSnapshot;

    public string RewardsCredited => FormatKrx(_rewardSnapshot?.Credited);
    public string RewardsPaid => FormatKrx(_rewardSnapshot?.Paid);
    public string RewardsScope => T(_rewardSession?.Source switch
    {
        RewardSource.Solo => "RewardsSoloScope",
        RewardSource.Suprnova => "RewardsPoolScope",
        RewardSource.Unavailable => "RewardsUnsupported",
        _ => "RewardsNoSession"
    });

    public string RewardsStatus
    {
        get
        {
            if (_rewardSession is not { Source: RewardSource.Solo or RewardSource.Suprnova } session) return "";
            if (_rewardSnapshot is null || session.Ended is not null && session.Refreshing) return T("RewardsReading");
            if (_rewardSnapshot.Credited is null || _rewardSnapshot.Paid is null) return T("RewardsUnavailable");
            return session.Ended is not null ? T("RewardsFinished") : T("RewardsLive");
        }
    }

    public string RewardsEscrow
    {
        get
        {
            if (_rewardSession is not { Source: RewardSource.Solo } session) return "";
            return string.Format(RewardsCulture, T("RewardsSoloStats"), session.AcceptedBlocks?.ToString(RewardsCulture) ?? "—",
                FormatKrx(session.PendingEscrowSompi is long pending ? RewardService.InKrx(pending) : null),
                FormatKrx(session.ClaimedEscrowSompi is long claimed ? RewardService.InKrx(claimed) : null));
        }
    }

    public bool CanShowRewardDetails => _rewardSnapshot?.Entries.Count > 0;
    internal IReadOnlyList<RewardEntry> RewardEntries => _rewardSnapshot?.Entries ?? [];

    internal string RewardDescription(RewardEntry entry) => T(entry.Kind switch
    {
        RewardKind.Block => "RewardBlock",
        RewardKind.Escrow => "RewardEscrow",
        RewardKind.PoolCredit => entry.Pending ? "RewardPoolPending" : "RewardPoolCredit",
        RewardKind.PoolPayout => "RewardPoolPayment",
        _ => throw new ArgumentOutOfRangeException(nameof(entry))
    });

    internal CultureInfo RewardsCulture => CultureInfo.GetCultureInfo(Language == "en" ? "en-US" : "fr-FR");
    internal string FormatKrx(decimal? amount) => amount is decimal value ? $"{value.ToString("0.########", RewardsCulture)} KRX" : "—";

    private void StartRewardSession(MinerConnection connection, string address)
    {
        _rewardSession = new(RewardService.SelectSource(connection), address, new DateTimeOffset(_minerStartedAtUtc));
        StartHistorySession(_rewardSession);
        _rewardSnapshot = null;
        NotifyRewards();
        QueueRewardRefresh();
    }

    private void FinishRewardSession(bool interrupted = false)
    {
        if (_rewardSession is not { Ended: null } session) return;
        session.Ended = DateTimeOffset.UtcNow;
        FinishHistorySession(session, session.Ended.Value, interrupted);
        session.NextRefresh = DateTimeOffset.MinValue;
        NotifyRewards();
        QueueRewardRefresh();
    }

    private void ObserveRewardStats(MinerApiStats? api)
    {
        if (_rewardSession is not { Source: RewardSource.Solo, Ended: null } session || api is null
            || api.MiningAddress is not null && !string.Equals(api.MiningAddress, session.Address, StringComparison.OrdinalIgnoreCase)
            || api.StartedEpochSeconds is long started && started < session.Started.ToUnixTimeSeconds() - 1)
            return;

        if (session.AcceptedBlocks == api.AcceptedBlocks && session.PendingEscrowSompi == api.EscrowPendingSompi
            && session.ClaimedEscrowSompi == api.ClaimedSompi) return;
        session.AcceptedBlocks = api.AcceptedBlocks;
        session.PendingEscrowSompi = api.EscrowPendingSompi;
        session.ClaimedEscrowSompi = api.ClaimedSompi;
        Raise(nameof(RewardsEscrow));
    }

    private void ObserveEscrowClaim(string line)
    {
        if (_rewardSession is not { Source: RewardSource.Solo } session
            || !line.Contains("EscrowWatcher: claim accepted", StringComparison.OrdinalIgnoreCase))
            return;

        var match = EscrowClaim().Match(line);
        if (!match.Success || !session.EscrowClaims.Add(match.Groups["tx"].Value)) return;
        SaveHistoryClaim(session);
        session.NextRefresh = DateTimeOffset.MinValue;
        QueueRewardRefresh();
    }

    [GeneratedRegex(@"\btxid=(?<tx>[a-fA-F0-9]{64})\b")]
    private static partial Regex EscrowClaim();

    private void QueueRewardRefresh(RewardSession? target = null)
    {
        if (_shutdownStarted || (target ?? _rewardSession) is not { Source: RewardSource.Solo or RewardSource.Suprnova, Refreshing: false } session)
            return;
        var now = DateTimeOffset.UtcNow;
        if (now < session.NextRefresh) return;

        var end = session.Ended;
        session.Refreshing = true;
        session.NextRefresh = end.HasValue ? DateTimeOffset.MaxValue : now.AddSeconds(35);
        _ = RefreshRewardsAsync(session, end ?? now, session.EscrowClaims.ToArray(), _lifetime.Token);
    }

    private async Task RefreshRewardsAsync(RewardSession session, DateTimeOffset end, string[] claims, CancellationToken ct)
    {
        try
        {
            var snapshot = await _rewardService.ReadAsync(session.Source, session.Address, session.Started, end, claims, ct);
            if (!_shutdownStarted)
            {
                SaveHistoryRewards(session, snapshot);
                if (ReferenceEquals(_rewardSession, session)) _rewardSnapshot = snapshot;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            session.Refreshing = false;
            if (ReferenceEquals(_rewardSession, session) && !_shutdownStarted) NotifyRewards();
            if (session.Ended is not null) QueueRewardRefresh(session);
        }
    }

    private async Task SaveClosingRewardsAsync(RewardSession session)
    {
        if (session.Source == RewardSource.Unavailable || session.Ended is not DateTimeOffset ended) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try
        {
            var snapshot = await _rewardService.ReadAsync(session.Source, session.Address, session.Started, ended,
                session.EscrowClaims.ToArray(), timeout.Token);
            SaveHistoryRewards(session, snapshot);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
    }

    private void NotifyRewards()
    {
        Raise(nameof(RewardsCredited));
        Raise(nameof(RewardsPaid));
        Raise(nameof(RewardsScope));
        Raise(nameof(RewardsStatus));
        Raise(nameof(RewardsEscrow));
        Raise(nameof(CanShowRewardDetails));
    }
}
