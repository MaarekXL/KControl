using PmnMinerApp.Models;
using PmnMinerApp.Services;

internal static class SessionHistoryTests
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        check(SessionHistoryStore.TryParseRate(" 0,2001 ", out var commaRate) && commaRate == 0.2001m
            && SessionHistoryStore.TryParseRate("0.2001", out var pointRate) && pointRate == commaRate,
            "both decimal separators preserve the electricity rate");
        check(SessionHistoryStore.TryParseRate(" ", out var blankRate) && blankRate is null
            && SessionHistoryStore.TryParseRate("0", out var zeroRate) && zeroRate == 0
            && !SessionHistoryStore.TryParseRate("1,000.20", out _)
            && !SessionHistoryStore.TryParseRate("-0,2001", out _)
            && !SessionHistoryStore.TryParseRate("1000,01", out _),
            "blank and zero rates are valid, while ambiguous or out-of-range input is rejected");

        var start = DateTimeOffset.Parse("2026-09-02T08:00:00Z");
        SessionGpu[] gpus = [new(0, "GPU 0", 3, 1), new(3, "GPU 3")];
        var measurements = new SessionMeasurement(gpus);
        Dictionary<int, GpuMetrics> Power(double first, double second) =>
            new() { [0] = new(0, 0, first, 0, 0, 0, 0), [3] = new(3, 0, second, 0, 0, 0, 0) };

        measurements.Observe(start, Power(100, 200), 2);
        check(measurements.Kwh(0) is null && measurements.AverageHashrateMh is null, "one sample represents no duration");
        measurements.Observe(start.AddSeconds(2), Power(200, 200), 4);
        measurements.Observe(start.AddSeconds(5), Power(100, 0), 8);
        measurements.Observe(start.AddSeconds(25), Power(250, double.NaN), null);
        measurements.Observe(start.AddSeconds(27), Power(250, 300), 0);
        measurements.Observe(start.AddSeconds(26), Power(300, 300), 3);
        check(Math.Abs(measurements.Kwh(0)!.Value - 1250d / 3_600_000) < 1e-12, "energy integrates valid irregular samples and skips long gaps");
        check(Math.Abs(measurements.Kwh(3)!.Value - 400d / 3_600_000) < 1e-12, "per-GPU missing readings do not bridge intervals");
        check(Math.Abs(measurements.AverageHashrateMh!.Value - 4.8) < 1e-12, "average hashrate is weighted by measured time");

        var paidAt = start.AddHours(18);
        var payout = new RewardEntry("first", RewardKind.PoolPayout, paidAt, 2.3m, new string('a', 64));
        var active = new MiningSession(Guid.NewGuid(), RewardSource.Suprnova, "keryx:wallet", start, start.AddMinutes(1), null, false,
            measurements.AverageHashrateMh, 0.25m, null, null, gpus.Select(gpu => gpu with { Kwh = measurements.Kwh(gpu.Index) }).ToArray(),
            [], []);
        var closed = active with { Id = Guid.NewGuid(), Ended = active.Updated };
        closed = closed.WithRewards(new(0.7m, 0, [payout])).WithRewards(new(null, null, [payout]));
        check(closed.Paid == 0 && closed.Credited == 0.7m && closed.Payouts.Length == 1, "partial reward reads preserve totals and deduplicate late wallet payouts");
        check(closed.Cost == (decimal)closed.Kwh!.Value * 0.25m, "cost uses the session's saved tariff");

        var directory = Path.Combine(Path.GetTempPath(), $"pmn-history-{Guid.NewGuid():N}");
        try
        {
            var store = new SessionHistoryStore(directory);
            await Task.WhenAll(store.SaveAsync(active), store.SaveAsync(closed), store.SaveRateAsync(commaRate));
            var warnings = new List<string>();
            var loaded = await store.LoadAsync(warnings.Add);
            var recovered = loaded.Single(session => session.Id == active.Id);
            var completed = loaded.Single(session => session.Id == closed.Id);
            check(warnings.Count == 0 && loaded.Length == 2, "independent records reload from disk");
            check(recovered.Interrupted && recovered.Ended == active.Updated, "an abandoned session ends at its last saved checkpoint");
            check(completed.Gpus[0].Accepted == 3 && completed.Gpus[1].Accepted is null && completed.Payouts.Single().At == paidAt,
                "known and missing per-GPU counters and the actual payout timestamp survive reload");
            check(await store.LoadRateAsync() == 0.2001m && completed.Rate == 0.25m,
                "the default rate reloads with four decimals and preserves past costs");
            var csv = Path.Combine(directory, "export.csv");
            await SessionHistoryStore.ExportCsvAsync(csv, [completed, recovered with { Payouts = [payout] }], []);
            var lines = await File.ReadAllLinesAsync(csv);
            check(lines.Length == 8 && lines.Count(line => line.StartsWith("\"payout\"")) == 1 && lines[^1].Contains(paidAt.ToString("O")),
                "CSV exports each duplicate wallet payout once with its on-chain timestamp");
            var savedPath = Path.Combine(directory, $"{completed.Id:N}.session.json");
            var original = await File.ReadAllTextAsync(savedPath);
            await store.DeleteAsync(completed.WalletActivity, warnings.Add);
            await store.SaveAsync(completed);
            check(!File.Exists(savedPath), "deleted session data is removed and a stale save cannot recreate it");

            // Simulate a writer crossing the delete on another app instance.
            await File.WriteAllTextAsync(savedPath, original);
            var remaining = await store.LoadAsync(warnings.Add);
            var retained = await store.LoadDeletedWalletActivityAsync(warnings.Add);
            check(remaining.Length == 1 && remaining[0].Id == recovered.Id && retained.Single().Payouts.Single().At == paidAt,
                "a deleted session stays hidden after reload while its wallet payment is retained");

            await SessionHistoryStore.ExportCsvAsync(csv, remaining, retained);
            lines = await File.ReadAllLinesAsync(csv);
            check(lines.Length == 5 && lines.All(line => !line.Contains(completed.Id.ToString()))
                && lines[^1].StartsWith("\"payout\"") && lines[^1].Contains(paidAt.ToString("O")),
                "the CSV omits deleted session statistics and still includes recorded wallet payments");
            await File.WriteAllTextAsync(Path.Combine(directory, "damaged.session.json"), "{");
            check((await store.LoadAsync(warnings.Add)).Length == 1 && warnings.Count == 1,
                "one damaged history file does not prevent reading intact records");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
