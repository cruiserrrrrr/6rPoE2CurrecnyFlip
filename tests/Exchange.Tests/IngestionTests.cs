using System.Net;
using Exchange.Core;
using Exchange.Infrastructure;

namespace Exchange.Tests;

public sealed class IngestionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
    private const string ScreenshotText = """
        Available Trades
        Ratio Stock
        22.48 : 1 562
        22.45 : 1 494
        22.40 : 1 2 464
        22.38 : 1 179
        22.30 : 1 6 244
        < 22.30 : 1 550 728
        Competing Trades
        22.60 : 1 587
        22.67 : 1 264
        22.70 : 1 1 290
        22.75 : 1 1 272
        22.80 : 1 990
        > 22.80 : 1 54 057
        """;

    [Fact]
    public void ReadsBothSidesAndPreservesAggregateTails()
    {
        var snapshot = BookTextParser.Parse(ScreenshotText, "divine", "chaos", "Test", Now);
        Assert.Equal(6, snapshot.Available.Count);
        Assert.Equal(6, snapshot.Competing.Count);
        Assert.Equal(2464, snapshot.Available[2].Stock);
        Assert.Equal(550728, snapshot.Available[5].Stock);
        Assert.True(snapshot.Available[^1].Aggregate);
        Assert.True(snapshot.Competing[^1].Aggregate);
        Assert.Equal(.01m, snapshot.Available[0].RatioUncertainty);
        Assert.Equal(SnapshotSource.Manual, snapshot.Source);
    }

    [Theory]
    [InlineData("Available Trades\n1 : 2 10")]
    [InlineData("Available Trades\n1 : 0 10\nCompeting Trades")]
    [InlineData("Available Trades\n1 : 2\nCompeting Trades")]
    [InlineData("Available Trades\n? : 2 10\nCompeting Trades")]
    public void InvalidInputFailsClosed(string text) =>
        Assert.Throws<FormatException>(() => BookTextParser.Parse(text, "a", "b", "Test", Now));

    [Fact]
    public void AcceptsDecimalCommaAndNonbreakingThousandsSpaces()
    {
        var s = BookTextParser.Parse("Available Trades\n1 : 22,40 1\u202f000\nCompeting Trades\n1 : 22,10 200", "a", "b", "Test", Now);
        Assert.Equal(1000, s.Available[0].Stock);
        Assert.True(s.Available[0].RatioUncertainty > 0);
    }

    [Fact]
    public void RoundedPricesAreConservativeInBothDirections()
    {
        var snapshot = BookTextParser.Parse(ScreenshotText, "divine", "chaos", "Test", Now);
        var q = QuoteBuilder.Build(snapshot, new() { SlippageBasisPoints = 0 });
        Assert.Equal(22.47m, q.First(x => x.From == "divine").Levels[0].Rate);
        Assert.Equal(1 / 22.61m, q.First(x => x.From == "chaos").Levels[0].Rate);
    }

    [Fact]
    public async Task WorkspaceRoundTripPreservesTimestampsAndSource()
    {
        var directory = Path.Combine(Path.GetTempPath(), "6rflip-tests-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "workspace.json");
        try
        {
            var demo = DemoData.Create(Now);
            await WorkspaceStore.WriteAsync(path, demo);
            var restored = await WorkspaceStore.ReadAsync(path);
            Assert.Equal(demo.Snapshots.Count, restored.Snapshots.Count);
            Assert.All(restored.Snapshots, s => { Assert.Equal(Now, s.CapturedAt); Assert.Equal(SnapshotSource.Demo, s.Source); });
            Assert.Single(Directory.GetFiles(directory));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void RealAndDemoCannotBeMixed()
    {
        var demo = DemoData.Create(Now);
        var mixed = demo with { Snapshots = [demo.Snapshots[0], demo.Snapshots[1] with { Source = SnapshotSource.Manual }] };
        Assert.Throws<ArgumentException>(() => mixed.Validate());
    }

    [Fact]
    public void LeagueMixingIsRejected()
    {
        var demo = DemoData.Create(Now);
        Assert.Throws<ArgumentException>(() => (demo with { Snapshots = [demo.Snapshots[0] with { League = "Hardcore" }] }).Validate());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000000001)]
    public void InvalidBudgetIsRejected(long value) => Assert.Throws<ArgumentException>(() => (new SearchOptions { StartCurrency = "chaos", Budget = value }).Validate());

    [Fact]
    public async Task HistoryCannotRequestCurrentHour()
    {
        using var http = new HttpClient(new StubHandler("{}"));
        await Assert.ThrowsAsync<ArgumentException>(() => new HistoryClient(http).ReadHourAsync(Now, Now));
    }

    [Fact]
    public async Task ReadsPublicHistoricalSchemaWithoutTurningItIntoABook()
    {
        const string body = """
            {"next_change_id":1798459200,"markets":[{"league":"Conquerors of Wraeclast","market_id":"a|b",
            "market_pair":["a","b"],"volume_traded":{"a":25,"b":50},"lowest_stock":{"a":1},
            "highest_stock":{"a":200},"lowest_ratio":{"a":0.125},"highest_ratio":{"a":0.25}}]}
            """;
        var handler = new StubHandler(body);
        using var http = new HttpClient(handler);
        var page = await new HistoryClient(http).ReadHourAsync(Now.AddHours(-1), Now);
        Assert.Equal(25, page.Markets[0].Volume["a"]);
        Assert.Equal("web.poecdn.com", handler.Request!.Host);
        Assert.EndsWith(Now.AddHours(-1).ToUnixTimeSeconds().ToString(), handler.Request.AbsolutePath);
    }

    private sealed class StubHandler(string body) : HttpMessageHandler
    {
        public Uri? Request { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Request = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}
