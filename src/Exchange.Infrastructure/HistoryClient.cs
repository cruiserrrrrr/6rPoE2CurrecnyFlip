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

public sealed class HistoryClient(HttpClient client)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static DateTimeOffset LatestCompletedHour(DateTimeOffset now) =>
        DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds() / 3600 * 3600 - 3600);

    public async Task<HistoryPage> ReadHourAsync(DateTimeOffset hour, DateTimeOffset now,
        CancellationToken token = default)
    {
        if (hour.ToUnixTimeSeconds() % 3600 != 0 || hour > LatestCompletedHour(now))
            throw new ArgumentException("Only completed, UTC-aligned hours can be requested.");
        var url = $"https://web.poecdn.com/api/currency-exchange/poe2/{hour.ToUnixTimeSeconds()}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("6rFlip/0.1.9");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        return await JsonSerializer.DeserializeAsync<HistoryPage>(stream, Json, token)
            ?? throw new InvalidDataException("Empty GGG history response.");
    }
}
