using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using PmnMinerApp.Models;
using PmnMinerApp.Services;

internal static class RewardsTests
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        const string address = "keryx:example-address";
        var start = DateTimeOffset.UtcNow.AddMinutes(-60);
        var end = start.AddMinutes(45);
        var confirmed = start.AddMinutes(15);
        var before = start.AddMinutes(-1);
        var after = end.AddSeconds(1);
        var coinbase = new string('a', 64);
        var escrow = new string('b', 64);
        var transfer = new string('c', 64);
        var late = new string('d', 64);
        var block = new string('e', 64);
        var paid = new string('f', 64);

        var rows = new[]
        {
            Row(coinbase, true), Row(coinbase, true), Row(transfer, false), Row(late, true)
        };
        var fixture = new FixtureHandler(uri =>
        {
            var path = uri.AbsolutePath;
            if (path.StartsWith("/api/v1/addresses/", StringComparison.Ordinal))
                return new { transactions = rows };
            if (path == $"/api/v1/blocks/{block}")
                return new { timestamp_ms = confirmed.ToUnixTimeMilliseconds() };
            if (path == $"/api/v1/transactions/{coinbase}")
                return Transaction(confirmed, true, true, 200_000_000, 25);
            if (path == $"/api/v1/transactions/{escrow}")
                return Transaction(confirmed, true, false, 40_000_000);
            if (path == $"/api/v1/transactions/{late}")
                return Transaction(after, true, true, 3_000_000_000);
            if (path == $"/api/v1/transactions/{paid}")
                return Transaction(confirmed, true, false, 910_000_000);
            if (path.EndsWith("/payments", StringComparison.Ordinal) && uri.Query.Contains("type=Credit", StringComparison.Ordinal))
                return new[] { Payment(1, "Credit", confirmed, 4.25m, "pending"), Payment(1, "Credit", confirmed, 4.25m, "pending"),
                    Payment(2, "Credit", before, 9m, "confirmed"), Payment(3, "Credit", confirmed, 40m, "reverted") };
            if (path.EndsWith("/payments", StringComparison.Ordinal) && uri.Query.Contains("type=Debit", StringComparison.Ordinal))
                return new[] { Payment(4, "Debit", before, 9.40m, "paid", paid), Payment(5, "Debit", confirmed, 1m, "pending") };
            throw new InvalidOperationException($"Unexpected request: {uri}");
        });
        using var rewards = new RewardService(fixture);

        check(RewardService.SelectSource(MinerConnection.Solo("127.0.0.1", 22110)) == RewardSource.Solo, "solo reward source");
        check(RewardService.SelectSource(MinerConnection.Pool("stratum+ssl://krx.suprnova.cc:4405")) == RewardSource.Suprnova, "Suprnova reward source");
        check(RewardService.SelectSource(MinerConnection.Pool("stratum+tcp://krx.suprnova.cc.example:4404")) == RewardSource.Unavailable, "unrelated pools do not disclose the payout address");
        var solo = await rewards.ReadAsync(RewardSource.Solo, address, start, end, [escrow, escrow], CancellationToken.None);
        check(solo.Credited == 2.00000025m && solo.Paid == 2.40000025m && solo.Entries.Count == 2,
            "solo sums wallet outputs once, excludes unrelated transfers and post-session rewards, includes escrow payouts only under Paid");

        var pool = await rewards.ReadAsync(RewardSource.Suprnova, address, start, end, [], CancellationToken.None);
        check(pool.Credited == 4.25m && pool.Paid == 9.10m && pool.Entries.Count == 2 && pool.Entries.Any(entry => entry.Pending),
            "Suprnova uses round credits and net on-chain payouts, excludes historical credits and unsettled payouts");
        check(RewardService.TransactionLink(paid)?.AbsoluteUri.EndsWith(paid, StringComparison.Ordinal) == true
            && RewardService.TransactionLink("../bogus") is null, "transaction links require a valid ID");

        using var healthy = new RewardService(new FixtureHandler(uri => uri.Host == "krx.suprnova.cc"
            ? Array.Empty<object>() : new { transactions = Array.Empty<object>() }));
        var empty = await healthy.ReadAsync(RewardSource.Suprnova, address, start, end, [], CancellationToken.None);
        check(empty.Credited == 0 && empty.Paid == 0, "observed empty ledger returns zero");
        using var failed = new RewardService(new FixtureHandler(_ => throw new HttpRequestException("Temporary outage")));
        var unavailable = await failed.ReadAsync(RewardSource.Suprnova, address, start, end, [], CancellationToken.None);
        check(unavailable.Credited is null && unavailable.Paid is null, "source errors are not displayed as zero");

        object Row(string id, bool isCoinbase) => new { tx_id = id, block_hash = block, is_coinbase = isCoinbase, is_spend = false };
        object Transaction(DateTimeOffset at, bool accepted, bool isCoinbase, params long[] amounts) => new
        {
            is_accepted = accepted, is_coinbase = isCoinbase, block = new { timestamp_ms = at.ToUnixTimeMilliseconds() },
            outputs = amounts.Select(amount => new { address, amount_sompi = amount })
                .Append(new { address = "keryx:unrelated", amount_sompi = 9_000_000_000L })
        };
        object Payment(int id, string type, DateTimeOffset created, decimal amount, string status, string? tx = null) =>
            new { id, type, created, amount = amount.ToString(System.Globalization.CultureInfo.InvariantCulture), status, transactionConfirmationData = tx };
    }

    private sealed class FixtureHandler(Func<Uri, object> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(response(request.RequestUri!)), Encoding.UTF8, "application/json")
            });
    }
}
