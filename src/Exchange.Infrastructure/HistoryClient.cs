using Exchange.Core.Localization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Exchange.Infrastructure;

// Historical data is intentionally NOT convertible to an executable BookSnapshot.
public sealed record HistoricalMarket(
    string League,
    [property: JsonPropertyName("market_id")] string MarketId,
    [property: JsonPropertyName("market_pair")] string[] Pair,
    [property: JsonPropertyName("volume_traded")] Dictionary<string, long> Volume,
    [property: JsonPropertyName("lowest_stock")] Dictionary<string, decimal> LowestStock,
    [property: JsonPropertyName("highest_stock")] Dictionary<string, decimal> HighestStock,
    [property: JsonPropertyName("lowest_ratio")] Dictionary<string, decimal> LowestRatio,
    [property: JsonPropertyName("highest_ratio")] Dictionary<string, decimal> HighestRatio);

public sealed record HistoryPage(
    [property: JsonPropertyName("next_change_id")] long NextChangeId,
    HistoricalMarket[] Markets);

public sealed class HistoryRateLimitException(TimeSpan delay) : HttpRequestException(L10n.Get("Engine.HistoryRateLimited"))
{
    public TimeSpan Delay { get; } = delay;
}

public sealed class HistoryClient(HttpClient client)
{
    public const int MaximumBytes = 32 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static DateTimeOffset LatestCompletedHour(DateTimeOffset now) =>
        DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds() / 3600 * 3600 - 3600);

    public async Task<HistoryPage> ReadHourAsync(DateTimeOffset hour, DateTimeOffset now,
        CancellationToken token = default)
    {
        if (hour.ToUnixTimeSeconds() % 3600 != 0 || hour > LatestCompletedHour(now))
            throw LocalizedError.Create(text => new ArgumentException(text), "Engine.HistoryHourInvalid");
        var url = $"https://web.poecdn.com/api/currency-exchange/poe2/{hour.ToUnixTimeSeconds()}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("6rFlip/0.1.15");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode is System.Net.HttpStatusCode.TooManyRequests or System.Net.HttpStatusCode.ServiceUnavailable)
        {
            var delay = response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date - now) ?? TimeSpan.FromMinutes(5);
            throw new HistoryRateLimitException(delay < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : delay);
        }
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaximumBytes) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.HistoryTooLarge");
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var buffer = new MemoryStream();
        var bytes = new byte[65536];
        int read;
        while ((read = await stream.ReadAsync(bytes, token)) > 0)
        {
            if (buffer.Length + read > MaximumBytes) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.HistoryTooLarge");
            buffer.Write(bytes, 0, read);
        }
        var page = JsonSerializer.Deserialize<HistoryPage>(buffer.ToArray(), Json);
        if (page is null || !IsValid(page)) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.HistoryResponseInvalid");
        return page;
    }
    internal static bool IsValid(HistoryPage page) => page.Markets is not null && page.Markets.All(m =>
        m is not null && !string.IsNullOrWhiteSpace(m.League) && m.Pair is { Length: 2 } &&
        m.Pair.All(p => !string.IsNullOrWhiteSpace(p)) && m.Pair[0] != m.Pair[1] &&
        m.Volume is not null && m.LowestRatio is not null && m.HighestRatio is not null &&
        m.LowestStock is not null && m.HighestStock is not null);

}
