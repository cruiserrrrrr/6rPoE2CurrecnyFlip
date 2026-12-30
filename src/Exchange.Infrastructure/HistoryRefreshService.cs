using Exchange.Core.Localization;
using System.Text.Json;

namespace Exchange.Infrastructure;

public sealed record HistoryHour(DateTimeOffset Hour, HistoryPage Page);
public sealed record HistoryRefresh(IReadOnlyList<HistoryHour> Hours, LocalizedMessage? ErrorMessage, DateTimeOffset NextCheck)
{
    public string? Error => ErrorMessage?.Text;
}

/// <summary>One request stream for startup, timer and manual refresh; last good data survives outages.</summary>
public sealed class HistoryRefreshService(HistoryClient client, string directory)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly object gate = new();
    private Task<HistoryRefresh>? pending;
    private DateTimeOffset retryAfter;
    private LocalizedMessage? lastError;
    private readonly SortedDictionary<DateTimeOffset, HistoryHour> hours = new();
    private bool loaded;

    public Task<HistoryRefresh> RefreshAsync(DateTimeOffset now, CancellationToken token = default)
    {
        lock (gate)
        {
            if (pending is { IsCompleted: false }) return pending;
            return pending = RefreshCore(now, token);
        }
    }

    private async Task<HistoryRefresh> RefreshCore(DateTimeOffset now, CancellationToken token)
    {
        if (!loaded)
        {
            loaded = true;
            if (Directory.Exists(directory))
                foreach (var file in Directory.EnumerateFiles(directory, "*.json").OrderDescending().Take(24))
                {
                    token.ThrowIfCancellationRequested();
                    if (!long.TryParse(Path.GetFileNameWithoutExtension(file), out var seconds) || seconds < 0 || seconds % 3600 != 0) continue;
                    try
                    {
                        var hour = DateTimeOffset.FromUnixTimeSeconds(seconds);
                        if (hour > HistoryClient.LatestCompletedHour(now) || new FileInfo(file).Length > HistoryClient.MaximumBytes) continue;
                        await using var stream = File.OpenRead(file);
                        var page = await JsonSerializer.DeserializeAsync<HistoryPage>(stream, Json, token);
                        if (page is not null && page.NextChangeId > seconds && HistoryClient.IsValid(page)) hours[hour] = new(hour, page);
                    }
                    catch (Exception ex) when (ex is IOException or JsonException or ArgumentOutOfRangeException or UnauthorizedAccessException) { }
                }
        }
        if (now < retryAfter) return Result();
        lastError = null;
        try
        {
            var latest = HistoryClient.LatestCompletedHour(now);
            for (var offset = 0; offset < 3; offset++)
            {
                var hour = latest.AddHours(-offset);
                if (hours.ContainsKey(hour)) continue;
                var page = await client.ReadHourAsync(hour, now, token);
                // The end marker is not a permanent cache entry. GGG asks us to wait for the next hour.
                if (page.NextChangeId <= hour.ToUnixTimeSeconds())
                {
                    retryAfter = latest.AddHours(2);
                    continue;
                }
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, $"{hour.ToUnixTimeSeconds()}.json");
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(page, Json), token);
                    File.Move(temporary, path, true);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
                hours[hour] = new(hour, page);
            }
            while (hours.Count > 24) hours.Remove(hours.Keys.First());
            // Expired pages are not needed for ranking; only remove files created by this cache.
            if (Directory.Exists(directory))
                foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
                    if (long.TryParse(Path.GetFileNameWithoutExtension(file), out var seconds) && seconds < latest.AddDays(-7).ToUnixTimeSeconds())
                        try { File.Delete(file); } catch (IOException) { }
            if (retryAfter <= now) retryAfter = new[] { now.AddMinutes(30), latest.AddHours(2) }.Min();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or JsonException or TaskCanceledException or UnauthorizedAccessException)
        {
            lastError = new(ex is HistoryRateLimitException ? "Engine.HistoryRateLimited" : "Engine.HistoryUnavailable");
            retryAfter = ex is HistoryRateLimitException limited ? now + limited.Delay : now.AddMinutes(5);
        }
        return Result();
        HistoryRefresh Result() => new(hours.Values.OrderByDescending(x => x.Hour).ToArray(), lastError, retryAfter);
    }
}
