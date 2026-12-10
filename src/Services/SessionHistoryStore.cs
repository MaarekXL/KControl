using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using PmnMinerApp.Models;

namespace PmnMinerApp.Services;

internal sealed class SessionHistoryStore(string directory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private string RatePath => Path.Combine(directory, "electricity-rate.json");
    private string SessionPath(Guid id) => Path.Combine(directory, $"{id:N}.session.json");
    private string DeletedPath(Guid id) => Path.Combine(directory, $"{id:N}.deleted.json");

    internal async Task<MiningSession[]> LoadAsync(Action<string> warn)
    {
        var sessions = await LoadFilesAsync<MiningSession>("*.session.json", (record, path) => record.Gpus is not null
            && record.Payouts is not null && record.EscrowClaims is not null && SamePath(path, SessionPath(record.Id)), warn);
        return sessions.Where(record => !File.Exists(DeletedPath(record.Id)))
            .Select(record => record.Ended is null ? record with { Ended = record.Updated, Interrupted = true } : record).ToArray();
    }

    internal Task<WalletActivity[]> LoadDeletedWalletActivityAsync(Action<string> warn) =>
        LoadFilesAsync<WalletActivity>("*.deleted.json", (record, path) => record.Payouts is not null
            && record.EscrowClaims is not null && SamePath(path, DeletedPath(record.SessionId)), warn);

    private async Task<T[]> LoadFilesAsync<T>(string pattern, Func<T, string, bool> validate, Action<string> warn) where T : class
    {
        if (!Directory.Exists(directory)) return [];
        var records = new List<T>();
        foreach (var path in Directory.EnumerateFiles(directory, pattern))
        {
            try
            {
                await using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                var record = await JsonSerializer.DeserializeAsync<T>(stream, Json);
                if (record is null || !validate(record, path)) throw new InvalidDataException("History record is incomplete.");
                records.Add(record);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                warn($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }
        return records.ToArray();
    }

    private static bool SamePath(string path, string expected) =>
        string.Equals(Path.GetFileName(path), Path.GetFileName(expected), StringComparison.OrdinalIgnoreCase);

    internal async Task<decimal?> LoadRateAsync()
    {
        if (!File.Exists(RatePath)) return null;
        await using var stream = File.Open(RatePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var rate = await JsonSerializer.DeserializeAsync<decimal?>(stream, Json);
        return ValidRate(rate) ? rate : null;
    }

    internal static bool TryParseRate(string text, out decimal? rate)
    {
        rate = null;
        var normalized = text.Trim().Replace(',', '.');
        if (normalized.Length == 0) return true;
        if (!decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            || !ValidRate(value)) return false;

        rate = value;
        return true;
    }

    private static bool ValidRate(decimal? rate) => rate is null or (>= 0 and <= 1000);

    internal Task SaveRateAsync(decimal? rate) => WriteAsync(RatePath, rate);

    internal Task SaveAsync(MiningSession session) =>
        File.Exists(DeletedPath(session.Id)) ? Task.CompletedTask : WriteAsync(SessionPath(session.Id), session);

    internal async Task DeleteAsync(WalletActivity activity, Action<string> warn)
    {
        // Persist the wallet data and deletion together before removing the session record.
        await WriteAsync(DeletedPath(activity.SessionId), activity);
        try { File.Delete(SessionPath(activity.SessionId)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { warn(ex.Message); }
    }

    private async Task WriteAsync<T>(string path, T data)
    {
        Directory.CreateDirectory(directory);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = File.Create(temporary))
                await JsonSerializer.SerializeAsync(stream, data, Json);
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    internal static async Task ExportCsvAsync(string path, IReadOnlyList<MiningSession> sessions, IEnumerable<WalletActivity> deletedWalletActivity)
    {
        await using var writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await Row("type", "session_id", "source", "wallet", "started_at", "ended_at", "duration_seconds", "status",
            "average_mh_s", "gpu", "accepted", "rejected", "kwh", "eur_per_kwh", "cost_eur",
            "credited_krx", "paid_krx", "paid_at", "transaction_id");
        foreach (var session in sessions)
        {
            await Row("session", session.Id, session.Source, session.Address, session.Started, session.Ended,
                session.Duration.TotalSeconds, session.Interrupted ? "interrupted" : session.Ended is null ? "running" : "ended",
                session.AverageHashrateMh, null, null, null, session.Kwh, session.Rate, session.Cost, session.Credited, session.Paid);
            foreach (var gpu in session.Gpus)
                await Row("gpu", session.Id, session.Source, session.Address, null, null, null, null, null,
                    gpu.Name, gpu.Accepted, gpu.Rejected, gpu.Kwh, session.Rate, gpu.Kwh is double kwh ? (decimal)kwh * session.Rate : null);
        }
        foreach (var payout in WalletPayouts(sessions.Select(session => session.WalletActivity).Concat(deletedWalletActivity)))
            await Row("payout", null, payout.Source, payout.Address, null, null, null, null, null, null, null, null,
                null, null, null, null, payout.Entry.Krx, payout.Entry.At, payout.Entry.TransactionId);

        Task Row(params object?[] values) => writer.WriteLineAsync(string.Join(",",
            Enumerable.Range(0, 19).Select(index => Csv(index < values.Length ? values[index] : null))));
    }

    internal static (RewardSource Source, string Address, RewardEntry Entry)[] WalletPayouts(IEnumerable<WalletActivity> activity) =>
        activity.SelectMany(wallet => wallet.Payouts.Select(entry => (wallet.Source, wallet.Address, Entry: entry)))
            .DistinctBy(payout => (payout.Source, payout.Address.ToLowerInvariant(), payout.Entry.TransactionId?.ToLowerInvariant()))
            .OrderByDescending(payout => payout.Entry.At).ToArray();

    private static string Csv(object? value)
    {
        var formatted = value switch
        {
            DateTimeOffset at => at.ToString("O", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value?.ToString() ?? ""
        };
        if (value is string && formatted.TrimStart() is ['=' or '+' or '-' or '@', ..]) formatted = "'" + formatted;
        return "\"" + formatted.Replace("\"", "\"\"") + "\"";
    }
}
