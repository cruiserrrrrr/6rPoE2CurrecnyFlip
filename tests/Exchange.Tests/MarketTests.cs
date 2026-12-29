using Exchange.Core;
using Exchange.Infrastructure;

namespace Exchange.Tests;

public sealed class MarketTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
    private static SearchOptions Options => new() { StartCurrency = "chaos", Budget = 100, MaximumHops = 5, MaximumPassiveLegs = 2,
        Mode = ExecutionMode.Immediate, MinimumProfit = 1, MinimumProfitPercent = 0,
        MaximumGold = 1_000_000, RequireKnownGold = true, MaximumAge = TimeSpan.FromMinutes(3),
        MaximumCaptureGap = TimeSpan.FromMinutes(2), MinimumConfidence = .95m, SlippageBasisPoints = 0 };
    private static BookSnapshot Book(string from, string to, decimal rate, long stock = 10000,
        IReadOnlyList<BookRow>? competing = null) => new(Guid.NewGuid().ToString("N"), "Test", from, to,
            Now, SnapshotSource.Manual, [new(rate, stock)], competing ?? []);
    private static WorkspaceDocument Market(params BookSnapshot[] books) => new(1, "Test",
        [new("chaos", "Chaos Orb", 160), new("a", "A", 100), new("b", "B", 200), new("c", "C", 300)], books);

    [Fact]
    public void CompetingStockIsReverseReceivingCurrency()
    {
        var quotes = QuoteBuilder.Build(Book("chaos", "a", 0.1m, 25, [new(0.125m, 80)]), Options);
        var reverse = Assert.Single(quotes, q => q.From == "a" && q.Execution == LegExecution.Immediate);
        Assert.Equal(8m, reverse.Levels[0].Rate);
        var fill = FillSimulator.Simulate(reverse, 100, 160, 1000);
        Assert.Equal(80, fill.Received);
        Assert.Equal(10, fill.Spent);
        Assert.Equal(12800, fill.Gold);
    }

    [Fact]
    public void CrossingSamePairTwiceCannotMakeSpreadProfit()
    {
        var report = new RouteSearch().Find(Market(Book("chaos", "a", 0.1m, 25, [new(0.125m, 1000)])),
            Options with { Kind = RouteKind.Spread }, Now);
        Assert.Empty(report.Routes);
    }

    [Fact]
    public void SpreadOrdersAreConditionalAndHaveNoAssumedExecutableStock()
    {
        var market = Market(Book("chaos", "a", 0.1m, 25, [new(0.125m, 1000)]));
        var options = Options with { Kind = RouteKind.Spread, Mode = ExecutionMode.Passive };
        var result = Assert.Single(new RouteSearch().Find(market, options, Now).Routes);
        Assert.True(result.Conditional);
        Assert.True(result.Profit > 0);
        Assert.All(result.Legs, leg => Assert.Equal(LegExecution.Passive, leg.Execution));
        Assert.All(QuoteBuilder.Build(market.Snapshots[0], options).Where(q => q.Execution == LegExecution.Passive),
            q => Assert.Null(q.Levels[0].ReceiveStock));
    }

    [Fact]
    public void TriangleComputesGoldOnEveryReceivingLeg()
    {
        var result = Assert.Single(new RouteSearch().Find(Market(Book("chaos", "a", 0.1m),
            Book("a", "b", 0.5m), Book("b", "chaos", 24)), Options, Now).Routes);
        Assert.Equal(100, result.StartingAmount);
        Assert.Equal(120, result.ReturnedAmount);
        Assert.Equal(20, result.Profit);
        Assert.Equal(21200, result.Gold); // 10*100 + 5*200 + 120*160
        Assert.Equal(RouteKind.Triangle, result.Kind);
    }

    [Fact]
    public void LongChainIsFound()
    {
        var market = Market(Book("chaos", "a", 1), Book("a", "b", 1), Book("b", "c", 1), Book("c", "chaos", 1.1m));
        var result = Assert.Single(new RouteSearch().Find(market, Options with { Kind = RouteKind.Chain }, Now).Routes);
        Assert.Equal(4, result.Legs.Count);
        Assert.Equal(10, result.Profit);
        Assert.Empty(new RouteSearch().Find(market, Options with { MaximumHops = 3 }, Now).Routes);
    }

    [Fact]
    public void DepthDeteriorationChangesBestSize()
    {
        var first = Book("chaos", "a", 2, 20) with { Available = [new(2, 20), new(0.5m, 1000)] };
        var result = Assert.Single(new RouteSearch().Find(Market(first, Book("a", "b", 1), Book("b", "chaos", 1)), Options, Now).Routes);
        Assert.Equal(10, result.StartingAmount);
        Assert.Equal(10, result.Profit);
    }

    [Fact]
    public void ResidualIntermediateCurrencyIsNotValuedAsProfit()
    {
        var market = Market(Book("chaos", "a", 1.5m), Book("a", "b", 0.5m), Book("b", "chaos", 3));
        var result = Assert.Single(new RouteSearch().Find(market, Options with { Budget = 2 }, Now).Routes);
        Assert.Equal(1, result.Profit);
        Assert.Equal(1, result.Residuals["a"]);
        var noProfit = Market(Book("chaos", "a", 1.5m), Book("a", "b", 0.5m), Book("b", "chaos", 2));
        Assert.Empty(new RouteSearch().Find(noProfit, Options with { Budget = 2 }, Now).Routes);
    }

    [Fact]
    public void AggregatedTailIsNeverExecuted()
    {
        var q = QuoteBuilder.Build(Book("chaos", "a", 2) with { Available = [new(2, 10), new(2, 999999, true)] }, Options)
            .Single(q => q.Execution == LegExecution.Immediate);
        var fill = FillSimulator.Simulate(q, 100, 100, 1000);
        Assert.Equal(10, fill.Received);
        Assert.Equal(95, fill.Unspent);
    }

    [Fact]
    public void UnknownStockCannotBeExecuted()
    {
        var q = QuoteBuilder.Build(Book("chaos", "a", 2) with { Available = [new(2, null)] }, Options);
        Assert.Empty(q);
    }

    [Fact]
    public void UnknownGoldDoesNotBecomeFree()
    {
        var market = Market(Book("chaos", "a", 2), Book("a", "b", 1), Book("b", "chaos", 1));
        market = market with { Currencies = market.Currencies.Select(c => c.Id == "a" ? c with { GoldPerUnit = null } : c).ToArray() };
        Assert.Empty(new RouteSearch().Find(market, Options, Now).Routes);
        var result = Assert.Single(new RouteSearch().Find(market, Options with { RequireKnownGold = false, MaximumGold = null }, Now).Routes);
        Assert.Null(result.Gold);
    }

    [Fact]
    public void GoldBudgetLimitsPositionSize()
    {
        var market = Market(Book("chaos", "a", 2), Book("a", "b", 1), Book("b", "chaos", 1));
        var result = Assert.Single(new RouteSearch().Find(market, Options with { MaximumGold = 1000 }, Now).Routes);
        Assert.True(result.Gold <= 1000);
        Assert.Equal(1, result.StartingAmount);
    }

    [Theory]
    [InlineData(-181)]
    [InlineData(1)]
    public void StaleAndFutureBooksAreExcluded(int seconds)
    {
        var market = Market(Book("chaos", "a", 2) with { CapturedAt = Now.AddSeconds(seconds) }, Book("a", "b", 1), Book("b", "chaos", 1));
        Assert.Empty(new RouteSearch().Find(market, Options, Now).Routes);
    }

    [Fact]
    public void ExcessiveCaptureGapIsExcluded()
    {
        var market = Market(Book("chaos", "a", 2) with { CapturedAt = Now.AddSeconds(-121) }, Book("a", "b", 1), Book("b", "chaos", 1));
        Assert.Empty(new RouteSearch().Find(market, Options, Now).Routes);
    }

    [Fact]
    public void LowConfidenceIsExcluded()
    {
        var market = Market(Book("chaos", "a", 2) with { Confidence = .5m }, Book("a", "b", 1), Book("b", "chaos", 1));
        Assert.Empty(new RouteSearch().Find(market, Options, Now).Routes);
    }

    [Fact]
    public void LatestSnapshotReplacesPairEvenWhenOrientationChanges()
    {
        var old = Book("chaos", "a", 2) with { CapturedAt = Now.AddSeconds(-5) };
        var latest = Book("a", "chaos", 2);
        var market = Market(old, latest, Book("a", "b", 1), Book("b", "chaos", 1));
        Assert.Empty(new RouteSearch().Find(market, Options, Now).Routes);
    }

    [Fact]
    public void SlippageCanRemoveApparentProfit()
    {
        var market = Market(Book("chaos", "a", 1), Book("a", "b", 1), Book("b", "chaos", 1.02m));
        Assert.NotEmpty(new RouteSearch().Find(market, Options, Now).Routes);
        Assert.Empty(new RouteSearch().Find(market, Options with { SlippageBasisPoints = 100 }, Now).Routes);
    }

    [Fact]
    public void ExcludedCurrenciesRemoveRoutes()
    {
        var market = Market(Book("chaos", "a", 2), Book("a", "b", 1), Book("b", "chaos", 1));
        Assert.Empty(new RouteSearch().Find(market, Options with { ExcludedCurrencies = new HashSet<string> { "a" } }, Now).Routes);
        Assert.Empty(new RouteSearch().Find(market, Options with { RequiredCurrency = "c" }, Now).Routes);
    }

    [Fact]
    public void SearchLimitIsVisible()
    {
        var report = new RouteSearch().Find(DemoData.Create(Now), Options with { MaximumExpansions = 1 }, Now);
        Assert.True(report.Truncated);
    }

    [Fact]
    public void IntegerFillsNeverOverspend()
    {
        foreach (var rate in new[] { .03m, .333m, .7m, 1.01m, 22.48m, 123.456m })
        for (var budget = 1; budget <= 100; budget++)
        {
            var q = new DirectedQuote("a", "b", LegExecution.Immediate, [new(rate, 100000)], "x", Now, SnapshotSource.Manual, false);
            var f = FillSimulator.Simulate(q, budget, 160, 1000);
            Assert.InRange(f.Spent, 0, budget);
            Assert.Equal(budget, f.Spent + f.Unspent);
            Assert.True(f.Received <= f.Spent * rate);
        }
    }
}
