using Exchange.Core;
using Exchange.Infrastructure;

namespace Exchange.Tests;

public sealed class DiscoveryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 1, 0, 0, TimeSpan.Zero);
    private static WorkspaceDocument MirrorMarket(bool reversed = false) => new(1, "Test",
        [new("chaos", "Chaos Orb", 160), new("divine", "Divine Orb", 800), new("mirror", "Mirror of Kalandra", null)],
        [BookTextParser.Parse(reversed
            ? "Available Trades\n2962:1 2962\nCompeting Trades\n2988:1 1"
            : "Available Trades\n1:2988 1\nCompeting Trades\n1:2962 2962",
            reversed ? "mirror" : "divine", reversed ? "divine" : "mirror", "Test", Now)]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DiscoveryFindsMirrorFlipWithoutChoosingCurrencyBudgetOrGold(bool reversed)
    {
        var report = new RouteSearch().Find(MirrorMarket(reversed), new() { Mode = ExecutionMode.Passive }, Now);
        var route = Assert.Single(report.Routes, r => r.Legs[0].From == "divine");
        Assert.Equal(2962, route.StartingAmount);
        Assert.Equal(2988, route.ReturnedAmount);
        Assert.Equal(26, route.Profit);
        Assert.Equal(1, route.Legs[0].Received);
        Assert.Null(route.Gold);
        Assert.True(route.Conditional);
    }

    [Fact]
    public void BudgetIsOptInAndStillEnforcedWhenSelected()
    {
        var report = new RouteSearch().Find(MirrorMarket(), new()
        {
            StartCurrency = "divine", Budget = 2961, Mode = ExecutionMode.Passive
        }, Now);
        Assert.Empty(report.Routes);
        Assert.Contains(report.Notices, n => n.Contains("2962") && n.Contains("бюджет", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GoldIsOptInAndUnknownTariffIsExplainedWhenRequired()
    {
        var report = new RouteSearch().Find(MirrorMarket(), new()
        {
            Mode = ExecutionMode.Passive, MaximumGold = 1_000_000
        }, Now);
        Assert.Empty(report.Routes);
        Assert.Contains(report.Notices, n => n.Contains("Mirror of Kalandra") && n.Contains("золот", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GoldDoesNotHideKnownExpensiveFlipByDefault()
    {
        var market = MirrorMarket();
        market = market with { Currencies = market.Currencies.Select(c => c.Id == "mirror" ? c with { GoldPerUnit = 1000 } : c).ToArray() };
        var route = Assert.Single(new RouteSearch().Find(market, new() { Mode = ExecutionMode.Passive }, Now).Routes, r => r.Legs[0].From == "divine");
        Assert.Equal(26, route.Profit);
        Assert.Equal(2_391_400, route.Gold);
    }

    [Fact]
    public void DisabledFreshnessDoesNotSilentlyHideStoredBooks()
    {
        var market = MirrorMarket();
        market = market with { Snapshots = market.Snapshots.Select(s => s with { CapturedAt = Now.AddHours(-1) }).ToArray() };
        Assert.NotEmpty(new RouteSearch().Find(market, new() { Mode = ExecutionMode.Passive }, Now).Routes);
        var filtered = new RouteSearch().Find(market, new() { Mode = ExecutionMode.Passive, MaximumAge = TimeSpan.FromMinutes(3) }, Now);
        Assert.Empty(filtered.Routes);
        Assert.Contains(filtered.Notices, n => n.Contains("свеж", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ExactRatioSurvivesIntegerPurchaseBoundary()
    {
        var row = BookTextParser.Parse("Available Trades\n1:2962 1\nCompeting Trades", "divine", "mirror", "Test", Now);
        var quote = Assert.Single(QuoteBuilder.Build(row, new() { SlippageBasisPoints = 0 }));
        var fill = FillSimulator.Simulate(quote, 2962, null, 1_000_000_000);
        Assert.Equal(2962, fill.Spent);
        Assert.Equal(1, fill.Received);
        Assert.Equal(0, fill.Unspent);
    }
    [Fact]
    public void Budget9999AndTwoHopsFindThreeMirrorFlip()
    {
        var report = new RouteSearch().Find(MirrorMarket(), new()
        {
            StartCurrency = "divine", Budget = 9999, MaximumHops = 2, Mode = ExecutionMode.Passive
        }, Now);
        var result = Assert.Single(report.Routes);
        Assert.Equal(8886, result.StartingAmount);
        Assert.Equal(8964, result.ReturnedAmount);
        Assert.Equal(78, result.Profit);
    }

    [Fact]
    public void ThirteenPairsAreDiscoveredWithoutASelectedStartingCurrency()
    {
        var names = Enumerable.Range(1, 13).Select(i => "item-" + i).ToArray();
        var currencies = names.Select(n => new Currency(n, n, null)).Append(new("divine", "Divine Orb", 800)).ToArray();
        var books = names.Select((n, i) => BookTextParser.Parse(
            $"Available Trades\n1:{2988 + i} 1\nCompeting Trades\n1:{2962 + i} {2962 + i}",
            "divine", n, "Test", Now.AddMinutes(-30))).ToArray();
        var report = new RouteSearch().Find(new(1, "Test", currencies, books), new(), Now);
        var profitable = report.Routes.Where(r => r.Legs[0].From == "divine" && r.Legs.All(l => l.Execution == LegExecution.Passive)).ToArray();
        Assert.Equal(13, profitable.Length);
        Assert.All(profitable, r => Assert.Equal(26, r.Profit));
        Assert.Equal(14, report.Routes.Select(r => r.Legs[0].From).Distinct().Count());
        Assert.Contains(report.Routes, r => r.Profit < 0);
        Assert.Contains(report.Routes, r => r.Profit == 0);
        Assert.False(report.Truncated);
    }

    [Fact]
    public void FivePassiveLegsAreNotHiddenByDefault()
    {
        var ids = new[] { "a", "b", "c", "d", "e" };
        var books = ids.Select((n, i) => BookTextParser.Parse("Available Trades\n1:2 100\nCompeting Trades\n1:1 100",
            n, ids[(i + 1) % ids.Length], "Test", Now)).ToArray();
        var report = new RouteSearch().Find(new(1, "Test", ids.Select(id => new Currency(id, id, null)).ToArray(), books), new(), Now);
        Assert.Contains(report.Routes, r => r.Legs.Count == 5 && r.Legs.All(l => l.Execution == LegExecution.Passive));
    }

    [Fact]
    public void RequiredSpendMatchesForwardFillsAcrossDepthAndRounding()
    {
        foreach (var first in new[] { new QuoteLevel(3m / 2, 4, 3, 2), new QuoteLevel(2m / 3, 5, 2, 3), new QuoteLevel(1m / 2962, 2, 1, 2962) })
        {
            var second = new QuoteLevel(first.Rate / 2, 8, first.ReceiveUnits, first.PayUnits * 2);
            var quote = new DirectedQuote("a", "b", LegExecution.Immediate, [first, second], "x", Now, SnapshotSource.Manual, false);
            for (var target = 1L; target <= first.ReceiveStock + second.ReceiveStock; target++)
            {
                var needed = FillSimulator.RequiredSpend(quote, target, 1_000_000_000);
                Assert.NotNull(needed);
                Assert.True(FillSimulator.Simulate(quote, needed.Value, null, 1_000_000_000).Received >= target);
                Assert.True(FillSimulator.Simulate(quote, needed.Value - 1, null, 1_000_000_000).Received < target);
            }
        }
    }

    [Fact]
    public async Task OriginalRatioOperandsSurviveWorkspaceStorage()
    {
        var path = Path.Combine(Path.GetTempPath(), "6rflip-exact-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await WorkspaceStore.WriteAsync(path, MirrorMarket());
            var restored = await WorkspaceStore.ReadAsync(path);
            var route = Assert.Single(new RouteSearch().Find(restored, new() { Mode = ExecutionMode.Passive }, Now).Routes,
                r => r.Legs[0].From == "divine");
            Assert.Equal(26, route.Profit);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void PreviouslySavedDecimalOnlyRatiosStillFindMirrorFlip()
    {
        var market = MirrorMarket();
        market = market with { Snapshots = market.Snapshots.Select(s => s with
        {
            Available = s.Available.Select(r => r with { RatioNumerator = null, RatioDenominator = null }).ToArray(),
            Competing = s.Competing.Select(r => r with { RatioNumerator = null, RatioDenominator = null }).ToArray()
        }).ToArray() };
        var route = Assert.Single(new RouteSearch().Find(market, new() { Mode = ExecutionMode.Passive }, Now).Routes,
            r => r.Legs[0].From == "divine");
        Assert.Equal(2962, route.StartingAmount);
        Assert.Equal(26, route.Profit);
    }

    [Fact]
    public void DiscoveryGrowsPastUnprofitableIntegerRounding()
    {
        var book = BookTextParser.Parse("Available Trades\n41:2 10000\nCompeting Trades\n21:1 10000",
            "divine", "chaos", "Test", Now);
        var market = new WorkspaceDocument(1, "Test",
            [new("divine", "Divine Orb", null), new("chaos", "Chaos Orb", null)], [book]);
        var route = Assert.Single(new RouteSearch().Find(market,
            new() { StartCurrency = "divine", Mode = ExecutionMode.Passive }, Now).Routes);
        Assert.Equal(41, route.StartingAmount);
        Assert.Equal(42, route.ReturnedAmount);
        Assert.Equal(1, route.Profit);
    }

    [Fact]
    public void OnePairProducesOneCardWithAllExecutionAndStartingCurrencyChoices()
    {
        var report = new RouteSearch().Find(MirrorMarket(), new(), Now);
        var group = Assert.Single(RouteGrouping.Create(report.Routes));
        Assert.Equal(report.Routes.Count, group.Variants.Count);
        // Four Divine starts, three Mirror starts: there is not enough bid
        // depth for an immediate Mirror → Divine → Mirror round trip.
        Assert.Equal(7, group.Variants.Count);
        Assert.Equal(26, group.Preferred.Profit);
        Assert.Contains(group.Variants, r => r.Legs.All(l => l.Execution == LegExecution.Immediate));
        Assert.Contains(group.Variants, r => r.Legs[0].Execution != r.Legs[1].Execution);
        Assert.Contains(group.Variants, r => r.Legs[0].From == "mirror");
        Assert.Single(RouteGrouping.Create(report.Routes.Concat(report.Routes)));
        Assert.Equal(7, RouteGrouping.Create(report.Routes.Concat(report.Routes))[0].Variants.Count);
    }

    [Fact]
    public void GroupingKeepsOppositeTriangleDirectionsDistinct()
    {
        RouteResult Route(string[] ids) => new(string.Join('/', ids), RouteKind.Triangle,
            ids.Select((id, i) => new RouteLeg(id, ids[(i + 1) % ids.Length], LegExecution.Immediate,
                1, 1, null, "book")).ToArray(), 1, 1, 0, 0, null, new Dictionary<string, long>(), Now, false, false);
        var groups = RouteGrouping.Create([Route(["a", "b", "c"]), Route(["b", "c", "a"]), Route(["a", "c", "b"])]);
        Assert.Equal(2, groups.Count);
        Assert.Equal(new[] { 1, 2 }, groups.Select(g => g.Variants.Count).Order().ToArray());
    }

}
