using System.Net;
using System.Text.Json;
using Exchange.Core;
using Exchange.Infrastructure;

namespace Exchange.Tests;

public sealed class AutomationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 13, 10, 0, TimeSpan.Zero);
    private const string Divine = "Metadata/Items/Currency/CurrencyModValues";
    private const string Chaos = "Metadata/Items/Currency/CurrencyRerollRare";
    private const string Mirror = "Metadata/Items/Currency/CurrencyDuplicate";
    private const string Exalted = "Metadata/Items/Currency/CurrencyAddModToRare";
    private static readonly DateTimeOffset Hour = HistoryClient.LatestCompletedHour(Now);
    private static HistoricalMarket Market(string a = Divine, string b = Chaos, long va = 100, long vb = 2000, string league = "Test") =>
        new(league, a + "|" + b, [a, b], new() { [a] = va, [b] = vb }, new(), new(),
            new() { [a] = 1, [b] = 20 }, new() { [a] = 1, [b] = 22 });
    private static HistoryHour History(params HistoricalMarket[] markets) => new(Hour, new(Hour.AddHours(1).ToUnixTimeSeconds(), markets));
    private static WorkspaceDocument Books(params (string A, string B)[] pairs)
    {
        var currencies = new[] { new Currency("divine", "Divine Orb", null), new("chaos", "Chaos Orb", null), new("mirror", "Mirror of Kalandra", null), new("exalted", "Exalted Orb", null) };
        return new(1, "Test", currencies, pairs.Select(p => BookTextParser.Parse("Available Trades\n1:2 100\nCompeting Trades\n1:1 100", p.A, p.B, "Test", Now)).ToArray());
    }

    [Fact]
    public void OfflineIdentityMapsLevelsAndPreservesLegacyIds()
    {
        Assert.Equal("alchemy", CurrencyAssets.Resolve("Metadata/Items/Currency/CurrencyUpgradeToRare")!.Id);
        Assert.Equal("Uncut Skill Gem (Level 8)", CurrencyAssets.Resolve("Metadata/Items/Gems/SkillGemUncut8")!.Name);
        Assert.Equal("mirror", CurrencyAssets.Resolve(Mirror, Books().Currencies)!.Id);
        Assert.NotNull(CurrencyAssets.Find("Greater Orb of Transmutation"));
        Assert.Null(CurrencyAssets.Resolve("unknown"));
        Assert.Null(CurrencyAssets.Resolve(Mirror, [new("a", "Mirror of Kalandra", null), new("b", "Mirror of Kalandra", null)]));
        Assert.True(CurrencyAssets.All.Count >= 650);
    }

    [Fact]
    public void BothOperandsDefineHistoricalDispersionInEitherOrientation()
    {
        var m = Market() with { LowestRatio = new() { [Divine] = 2, [Chaos] = 40 }, HighestRatio = new() { [Divine] = 4, [Chaos] = 88 } };
        Assert.Equal(Math.Log(1.1), ScanPlanner.Dispersion(m), 10);
        Assert.Equal(ScanPlanner.Dispersion(m), ScanPlanner.Dispersion(m with { Pair = [Chaos, Divine] }), 10);
        Assert.Equal(0, ScanPlanner.Dispersion(m with { LowestRatio = new() }));
    }

    [Fact]
    public void OnlyActiveMappedMarketsInSelectedLeagueBecomeLeads()
    {
        var markets = new[] { Market(), Market(Divine, Mirror, 0, 100), Market(Divine, Exalted, league: "Other"), Market(Divine, "unknown") };
        var result = ScanPlanner.Build([History(markets)], null, "Test", Now);
        Assert.Single(result.Candidates); Assert.Equal(1, result.ActiveMarkets); Assert.Equal(1, result.UnmappedMarkets);
        Assert.Equal("Divine Orb", result.Candidates[0].Steps[0].Have.Name);
        Assert.Single(ScanPlanner.Build([History(markets)], null, "Other", Now).Candidates);
    }

    [Fact]
    public void ConfirmationSuppressesBothDirectionsAndDoesNotMutateBooks()
    {
        var doc = Books(("chaos", "divine"));
        var before = JsonSerializer.Serialize(doc);
        Assert.Empty(ScanPlanner.Build([History(Market())], doc, "Test", Now).Candidates);
        Assert.Equal(before, JsonSerializer.Serialize(doc));
        Assert.Single(ScanPlanner.Build([History(Market())], doc, "Test", Now.AddMinutes(11)).Candidates);
    }

    [Fact]
    public void FreshOneSidedBookIsCheckedAndDoesNotAskForSameScanAgain()
    {
        var doc = Books(("chaos", "divine"));
        doc = doc with { Snapshots = [doc.Snapshots[0] with { Competing = [] }] };
        Assert.Empty(ScanPlanner.Build([History(Market())], doc, "Test", Now).Candidates);
    }

    [Fact]
    public void DemoAndWrongLeagueAndUncertainBooksDoNotCompleteLiveScan()
    {
        var doc = Books(("divine", "chaos"));
        foreach (var changed in new[]
        {
            doc with { Snapshots = [doc.Snapshots[0] with { Source = SnapshotSource.Demo }] },
            doc with { League = "Other" },
            doc with { Snapshots = [doc.Snapshots[0] with { Confidence = .3m }] }
        }) Assert.Single(ScanPlanner.Build([History(Market())], changed, "Test", Now).Candidates);
    }

    [Fact]
    public void FinalTrianglePairRanksFirstAndSharedScanIsDeduplicated()
    {
        var doc = Books(("divine", "chaos"), ("chaos", "mirror"));
        var page = History(Market(), Market(Chaos, Mirror), Market(Divine, Mirror), Market(Divine, Exalted, 20, 200));
        var result = ScanPlanner.Build([page], doc, "Test", Now);
        var lead = result.Candidates[0];
        Assert.Equal(2, lead.CheckedPairs); Assert.Equal(3, lead.TotalPairs);
        Assert.Single(lead.Steps); Assert.Equal(ScanPlanner.PairKey("divine", "mirror"), lead.Steps[0].Key);
        Assert.Equal(result.Candidates.Count, result.Candidates.Select(c => c.Steps[0].Key).Distinct().Count());
        var finished = Books(("divine", "chaos"), ("chaos", "mirror"), ("mirror", "divine"));
        Assert.DoesNotContain(ScanPlanner.Build([page], finished, "Test", Now).Candidates, c => c.Id == lead.Id);
    }

    [Fact]
    public void ConfirmedIntermediatePathSuggestsFourLegClosure()
    {
        var doc = Books(("divine", "chaos"), ("chaos", "mirror"), ("mirror", "exalted"));
        var lead = ScanPlanner.Build([History(Market(Divine, Exalted))], doc, "Test", Now).Candidates[0];
        Assert.Equal(4, lead.TotalPairs); Assert.Equal(3, lead.CheckedPairs); Assert.Single(lead.Steps);
    }

    [Fact]
    public void StaleHistoryNeverLooksLikeCurrentOpportunity()
    {
        Assert.Empty(ScanPlanner.Build([History(Market())], null, "Test", Now.AddHours(7)).Candidates);
        Assert.Empty(ScanPlanner.Build([History(Market())], null, "Test", Now.AddHours(-2)).Candidates);
    }

    [Fact]
    public void LargeVolumesAndRatiosStayFiniteAndOrderingStable()
    {
        var m = Market(va: long.MaxValue, vb: 1) with { LowestRatio = new() { [Divine] = decimal.MaxValue, [Chaos] = .00000000000001m } };
        var a = ScanPlanner.Build([History(m)], null, "Test", Now);
        Assert.True(double.IsFinite(a.Candidates[0].Priority));
        Assert.Equal(a.Candidates.Select(c => c.Id), ScanPlanner.Build([History(m)], null, "Test", Now).Candidates.Select(c => c.Id));
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { Interlocked.Increment(ref Calls); return send(request, token); }
    }
    private static HttpResponseMessage Page(HttpRequestMessage request, bool terminal = false)
    {
        var hour = long.Parse(request.RequestUri!.Segments[^1]);
        return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new HistoryPage(hour + (terminal ? 0 : 3600), [Market()]))) };
    }
    private sealed class Cache : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "6rflip-history-test-" + Guid.NewGuid().ToString("N"));
        public void Dispose() { if (Directory.Exists(Path)) Directory.Delete(Path, true); }
    }

    [Fact]
    public async Task ConcurrentStartupAndManualRefreshShareRequestsAndCompletedHoursStayCached()
    {
        using var cache = new Cache();
        var ready = new TaskCompletionSource();
        using var handler = new Handler(async (r, t) => { await ready.Task.WaitAsync(t); return Page(r); });
        using var http = new HttpClient(handler);
        var service = new HistoryRefreshService(new(http), cache.Path);
        var first = service.RefreshAsync(Now); var second = service.RefreshAsync(Now);
        Assert.Same(first, second); ready.SetResult();
        Assert.Equal(3, (await first).Hours.Count); Assert.Equal(3, handler.Calls);
        await service.RefreshAsync(Now.AddMinutes(31)); Assert.Equal(3, handler.Calls);
        await service.RefreshAsync(Now.AddHours(1)); Assert.Equal(4, handler.Calls);
    }

    [Fact]
    public async Task RestartOfflineKeepsLastGoodCacheAndCorruptFileIsIgnored()
    {
        using var cache = new Cache();
        using var good = new HttpClient(new Handler((r, _) => Task.FromResult(Page(r))));
        await new HistoryRefreshService(new(good), cache.Path).RefreshAsync(Now);
        await File.WriteAllTextAsync(System.IO.Path.Combine(cache.Path, Hour.AddHours(1).ToUnixTimeSeconds() + ".json"), "broken");
        using var bad = new Handler((_, _) => throw new HttpRequestException("offline"));
        using var offline = new HttpClient(bad);
        var service = new HistoryRefreshService(new(offline), cache.Path);
        var result = await service.RefreshAsync(Now.AddHours(1));
        Assert.Equal(3, result.Hours.Count); Assert.NotNull(result.Error);
        Assert.Equal(Hour, result.Hours[0].Hour);
        await service.RefreshAsync(Now.AddHours(1).AddMinutes(1)); Assert.Equal(1, bad.Calls);
    }

    [Fact]
    public async Task EndMarkerWaitsUntilBoundaryAndDoesNotPoisonDiskCache()
    {
        using var cache = new Cache();
        using var handler = new Handler((r, _) => Task.FromResult(Page(r, terminal: true)));
        using var http = new HttpClient(handler);
        var service = new HistoryRefreshService(new(http), cache.Path);
        var result = await service.RefreshAsync(Now);
        Assert.Empty(result.Hours); Assert.Equal(Hour.AddHours(2), result.NextCheck);
        var calls = handler.Calls;
        await service.RefreshAsync(Now.AddMinutes(30)); Assert.Equal(calls, handler.Calls);
        Assert.False(Directory.Exists(cache.Path));
    }

    [Fact]
    public async Task RateLimitHonorsRetryAfterEvenForManualClicks()
    {
        using var cache = new Cache();
        using var handler = new Handler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new(TimeSpan.FromMinutes(45));
            return Task.FromResult(response);
        });
        using var http = new HttpClient(handler);
        var service = new HistoryRefreshService(new(http), cache.Path);
        var result = await service.RefreshAsync(Now); Assert.Equal(Now.AddMinutes(45), result.NextCheck);
        await service.RefreshAsync(Now.AddMinutes(30)); Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task ShutdownCancelsPendingRequestsWithoutSavingPartialPage()
    {
        using var cache = new Cache(); using var stop = new CancellationTokenSource();
        using var handler = new Handler(async (r, t) => { await Task.Delay(Timeout.Infinite, t); return Page(r); });
        using var http = new HttpClient(handler);
        var pending = new HistoryRefreshService(new(http), cache.Path).RefreshAsync(Now, stop.Token);
        stop.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(Directory.Exists(cache.Path));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"next_change_id\":1,\"markets\":[null]}")]
    [InlineData("{\"next_change_id\":1,\"markets\":[{\"league\":\"Test\"}]}")]
    public async Task MalformedPayloadIsNotCached(string json)
    {
        using var cache = new Cache();
        using var http = new HttpClient(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) })));
        var result = await new HistoryRefreshService(new(http), cache.Path).RefreshAsync(Now);
        Assert.Empty(result.Hours); Assert.NotNull(result.Error); Assert.False(Directory.Exists(cache.Path));
    }
}
