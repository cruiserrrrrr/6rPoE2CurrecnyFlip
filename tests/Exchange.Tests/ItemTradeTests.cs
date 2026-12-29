using System.Net;
using System.Text;
using System.Text.Json;
using Exchange.Infrastructure.Items;

namespace Exchange.Tests;

public sealed class ItemTradeTests
{
    private static ItemSearch Query => new(TradeCatalog.Bundled.Leagues[0], "Headhunter", "Heavy Belt", "unique", [], [], new Dictionary<string, bool>());
    private static readonly string Id = new('a', 64);
    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token); }

    [Fact] public async Task SearchFetchAndCacheUsePublicRequestsAndParseModernMods()
    {
        var paths = new List<string>(); string? posted = null;
        using var http = new HttpClient(new Handler(async (request, token) =>
        {
            Assert.False(request.Headers.Contains("Cookie")); Assert.Null(request.Headers.Authorization);
            paths.Add(request.RequestUri!.PathAndQuery);
            if (request.Method == HttpMethod.Post)
            {
                posted = await request.Content!.ReadAsStringAsync(token);
                return Json(JsonSerializer.Serialize(new { id = "query+/=", total = 2, result = new[] { Id } }));
            }
            return Json(JsonSerializer.Serialize(new { result = new object?[] { null, new { id = Id,
                listing = new { price = new { amount = 5.5, currency = "divine" }, account = new { name = "seller" }, indexed = "2026-12-29T00:00:00Z" },
                item = new { name = "Headhunter", baseType = "Heavy Belt", ilvl = 70, explicitMods = new[] { new { description = "+43 to maximum [Life|Life]" } }, implicitMods = new[] { "27% increased Stun Threshold" } } } } }));
        }));
        var client = new ItemTradeClient(http);
        var result = await client.SearchAsync(Query, TradeCatalog.Bundled);
        Assert.Same(result, await client.SearchAsync(Query, TradeCatalog.Bundled));
        Assert.Equal(2, paths.Count); Assert.Contains("realm=poe2&query=query%2B%2F%3D", paths[1]);
        Assert.Contains("\"name\":\"Headhunter\"", posted);
        var listing = Assert.Single(result.Listings);
        Assert.Equal(5.5m, listing.Price); Assert.Contains("+43 to maximum Life", listing.Details);
        Assert.Contains("27% increased Stun Threshold", listing.Details); Assert.Null(Assert.Single(result.Prices).Median);
        Assert.StartsWith("https://www.pathofexile.com/trade2/search/poe2/", result.Url.AbsoluteUri);
    }

    [Fact] public async Task RetryAfterBlocksFurtherCallsWithoutRepeatedNetworkRequests()
    {
        var calls = 0; var now = DateTimeOffset.UtcNow;
        using var http = new HttpClient(new Handler((_, _) =>
        {
            calls++; var response = Json("{}", HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(90)); return Task.FromResult(response);
        }));
        var client = new ItemTradeClient(http, () => now);
        var first = await Assert.ThrowsAsync<TradeRateLimitException>(() => client.SearchAsync(Query, TradeCatalog.Bundled));
        Assert.Equal(now.AddSeconds(90), first.RetryAt);
        await Assert.ThrowsAsync<TradeRateLimitException>(() => client.SearchAsync(Query with { Currency = "chaos" }, TradeCatalog.Bundled));
        Assert.Equal(1, calls);
    }

    [Fact] public async Task SuccessfulResponsesAlsoEnforceAdvertisedRateWindows()
    {
        var calls = 0;
        using var http = new HttpClient(new Handler((_, _) =>
        {
            calls++; var response = Json("{\"id\":\"q\",\"total\":0,\"result\":[]}");
            response.Headers.Add("X-Rate-Limit-Rules", "Ip");
            response.Headers.Add("X-Rate-Limit-Ip", "5:10:60,15:60:300");
            response.Headers.Add("X-Rate-Limit-Ip-State", "5:10:0,5:60:0");
            return Task.FromResult(response);
        }));
        var client = new ItemTradeClient(http);
        await client.SearchAsync(Query, TradeCatalog.Bundled);
        await Assert.ThrowsAsync<TradeRateLimitException>(() => client.SearchAsync(Query with { Currency = "chaos" }, TradeCatalog.Bundled));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(403)] [InlineData(401)] [InlineData(302)]
    public async Task BlockedTradeDoesNotTryAlternateHostsOrAuthentication(int status)
    {
        var calls = 0;
        using var http = new HttpClient(new Handler((_, _) => { calls++; return Task.FromResult(Json("{}", (HttpStatusCode)status)); }));
        await Assert.ThrowsAsync<HttpRequestException>(() => new ItemTradeClient(http).SearchAsync(Query, TradeCatalog.Bundled));
        Assert.Equal(1, calls);
    }

    [Fact] public async Task HtmlChallengeIsNotParsedAsSearchResults()
    {
        using var http = new HttpClient(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>verify</html>") })));
        await Assert.ThrowsAsync<HttpRequestException>(() => new ItemTradeClient(http).SearchAsync(Query, TradeCatalog.Bundled));
    }

    [Fact] public async Task InvalidListingIdsAreRejectedBeforeFetch()
    {
        var calls = 0;
        using var http = new HttpClient(new Handler((_, _) => { calls++; return Task.FromResult(Json("{\"id\":\"q\",\"total\":1,\"result\":[\"../wrong\"]}")); }));
        await Assert.ThrowsAsync<InvalidDataException>(() => new ItemTradeClient(http).SearchAsync(Query, TradeCatalog.Bundled));
        Assert.Equal(1, calls);
    }

    [Fact] public async Task CatalogUsesBundledDefinitionsWhenOffline()
    {
        using var http = new HttpClient(new Handler((_, _) => throw new HttpRequestException("offline")));
        Assert.Same(TradeCatalog.Bundled, await new ItemTradeClient(http).LoadCatalogAsync(null));
    }

    [Fact] public async Task CancellationIsPropagatedAndDoesNotTriggerFallbackSearch()
    {
        var calls = 0; using var cancellation = new CancellationTokenSource();
        using var http = new HttpClient(new Handler(async (_, token) => { calls++; cancellation.Cancel(); await Task.Delay(1, token); return Json("{}"); }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ItemTradeClient(http).SearchAsync(Query, TradeCatalog.Bundled, cancellation.Token));
        Assert.Equal(1, calls);
    }
}
