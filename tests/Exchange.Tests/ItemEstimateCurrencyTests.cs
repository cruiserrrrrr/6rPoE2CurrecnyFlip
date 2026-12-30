using System.Text.Json;
using Exchange.Core;
using Exchange.Infrastructure;
using Exchange.Infrastructure.Items;

namespace Exchange.Tests;

public sealed class ItemEstimateCurrencyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 12, 20, 0, TimeSpan.Zero);
    private const string Divine = "Metadata/Items/Currency/CurrencyModValues";
    private const string Chaos = "Metadata/Items/Currency/CurrencyRerollRare";
    private const string Exalted = "Metadata/Items/Currency/CurrencyAddModToRare";
    private static HistoricalMarket Market(string from = Divine, string to = Chaos, long first = 10, long second = 2000, string league = "Test") =>
        new(league, from + "|" + to, [from, to], new() { [from] = first, [to] = second }, new(), new(), new(), new());
    private static HistoryHour Hour(params HistoricalMarket[] markets) =>
        new(HistoryClient.LatestCompletedHour(Now), new(Now.ToUnixTimeSeconds(), markets));
    private static TradeSearchResult Result(params (decimal Price, string Currency, string Seller)[] rows)
    {
        var listings = rows.Select((r, i) => new TradeListing(i.ToString(), "", "Steelmail Gauntlets", r.Price, r.Currency, r.Seller, Now, 82, "")).ToArray();
        return new("q", "Test", listings.Length, listings, TradeQuery.Summarize(listings), Now);
    }
    private static WorkspaceDocument Book(decimal available = 200, decimal competing = 220) => new(1, "Test",
        [new("custom-div", "Divine Orb", null), new("custom-chaos", "Chaos Orb", null)],
        [new("b", "Test", "custom-div", "custom-chaos", Now.AddMinutes(-1), SnapshotSource.Ocr, [new(available, 1000)], [new(competing, 1000)])]);

    [Fact]
    public void MixedCurrenciesAreConvertedBeforeSellerDedupAndOriginalListingsStayUnchanged()
    {
        var result = Result((4, "divine", "One"), (1000, "chaos", "Two"), (7, "divine", "Three"), (6, "divine", "one"));
        var original = JsonSerializer.Serialize(result);
        var converted = ItemEstimateCurrency.Convert(result, "chaos", [Hour(Market())], null, Now);
        var price = Assert.Single(converted.Prices);
        Assert.Equal("chaos", price.Currency);
        Assert.Equal(1000, price.Median); Assert.Equal(800, price.Minimum); Assert.Equal(1400, price.Maximum); Assert.Equal(3, price.Sellers);
        Assert.Equal(original, JsonSerializer.Serialize(result));
        Assert.Contains("hourly history", converted.Notice);
    }

    [Fact]
    public void HistoryOrientationAndIntermediateCurrencyPreserveUnits()
    {
        var result = Result((5, "divine", "A"));
        var history = new[] { Hour(Market(Chaos, Divine, 2000, 10), Market(Chaos, Exalted, 10, 250)) };
        Assert.Equal(25000, Assert.Single(ItemEstimateCurrency.Convert(result, "exalted", history, null, Now).Prices).Minimum);
        Assert.Equal(5, Assert.Single(ItemEstimateCurrency.Convert(Result((1000, "chaos", "A")), "divine", history, null, Now).Prices).Minimum);
    }

    [Fact]
    public void ConfidentFreshBookMidpointOverridesHistoryEvenWithCustomIds()
    {
        var converted = ItemEstimateCurrency.Convert(Result((5, "divine", "A")), "chaos", [Hour(Market())], Book(), Now);
        Assert.Equal(1050, Assert.Single(converted.Prices).Minimum);
        var reverse = Book() with { Snapshots = [Book().Snapshots[0] with { Have = "custom-chaos", Want = "custom-div", Available = [new(.004m, 100)], Competing = [new(.006m, 100)] }] };
        Assert.Equal(1000, Assert.Single(ItemEstimateCurrency.Convert(Result((5, "divine", "A")), "chaos", [], reverse, Now).Prices).Minimum);
    }

    [Fact]
    public void StaleDemoUncertainFutureWrongLeagueAndEmptyBooksDoNotSupplyRates()
    {
        var book = Book(); var snapshot = book.Snapshots[0];
        var invalid = new[]
        {
            book with { League = "Other" },
            book with { Snapshots = [snapshot with { League = "Other" }] },
            book with { Snapshots = [snapshot with { Source = SnapshotSource.Demo }] },
            book with { Snapshots = [snapshot with { Confidence = .7m }] },
            book with { Snapshots = [snapshot with { CapturedAt = Now.AddMinutes(-11) }] },
            book with { Snapshots = [snapshot with { CapturedAt = Now.AddMinutes(1) }] },
            book with { Snapshots = [snapshot with { Available = [], Competing = [] }] },
            book with { Snapshots = [snapshot with { Available = [new(200, 1000, true)], Competing = [] }] }
        };
        foreach (var value in invalid)
        {
            var converted = ItemEstimateCurrency.Convert(Result((5, "divine", "A")), "chaos", [], value, Now);
            Assert.Equal("divine", Assert.Single(converted.Prices).Currency);
            Assert.Contains("No recent rate", converted.Notice);
        }
    }

    [Fact]
    public void OldFutureOrOtherLeagueHistoryCannotConvertAndMissingRateDoesNotDropListings()
    {
        var result = Result((5, "divine", "A"), (2, "unmapped-currency", "B"));
        var converted = ItemEstimateCurrency.Convert(result, "chaos", [Hour(Market())], null, Now);
        Assert.Equal(result.Prices, converted.Prices); Assert.Contains("No recent rate", converted.Notice);
        foreach (var hour in new[] { Hour(Market()) with { Hour = Now.AddHours(-7) }, Hour(Market()) with { Hour = Now }, Hour(Market(league: "Other")) })
            Assert.Equal("divine", Assert.Single(ItemEstimateCurrency.Convert(Result((5, "divine", "A")), "chaos", [hour], null, Now).Prices).Currency);
    }

    [Fact]
    public void IdentityNeedsNoRatesAndOverflowFallsBackWithoutMislabeling()
    {
        var identity = ItemEstimateCurrency.Convert(Result((5, "divine", "A")), "divine", [], null, Now);
        Assert.Null(identity.Notice); Assert.Equal(5, Assert.Single(identity.Prices).Minimum);
        var result = Result((decimal.MaxValue, "divine", "A"));
        var overflow = ItemEstimateCurrency.Convert(result, "chaos", [Hour(Market())], null, Now);
        Assert.Equal(result.Prices, overflow.Prices); Assert.Contains("No recent rate", overflow.Notice);
    }

    [Theory]
    [InlineData("1000", "1K")]
    [InlineData("25000", "25K")]
    [InlineData("1400", "1.4K")]
    [InlineData("999.995", "1K")]
    [InlineData("999995", "1M")]
    [InlineData("1000000", "1M")]
    [InlineData("123.456789", "123.46")]
    [InlineData("0.123456789", "0.12")]
    [InlineData("0.01", "0.01")]
    [InlineData("0.009999", "0.01")]
    [InlineData("0.0050012312150124812", "0.005")]
    [InlineData("0.004999", "0.005")]
    [InlineData("0.0012312150124812", "0.00123")]
    [InlineData("-0.0012312150124812", "-0.00123")]
    [InlineData("0.001235", "0.00124")]
    [InlineData("-0.001235", "-0.00124")]
    [InlineData("0.000099999", "0.0001")]
    [InlineData("0.000000012312150124812", "0.0000000123")]
    [InlineData("0.00000001", "0.00000001")]
    [InlineData("0.0000000000000000000000000001", "0.0000000000000000000000000001")]
    [InlineData("0.0000000000000000000000000123", "0.0000000000000000000000000123")]
    [InlineData("-25000", "-25K")]
    [InlineData("0", "0")]
    public void CompactFormattingCarriesThresholdAndDoesNotZeroTinyValues(string input, string expected)
    {
        var value = decimal.Parse(input, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expected, PriceDisplay.Format(value));
        Assert.Equal(value, decimal.Parse(PriceDisplay.Full(value), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void NewPreferencesRoundTripAndLegacyOrInvalidCurrencyUseDefaults()
    {
        var directory = Path.Combine(Path.GetTempPath(), "6rflip-price-preferences-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "price-check.json");
        try
        {
            new PriceCheckPreferences("online", "manual", "exalted", true).Save(path);
            Assert.Equal(new PriceCheckPreferences("online", "manual", "exalted", true), PriceCheckPreferences.Load(path));
            File.WriteAllText(path, "{\"Availability\":\"available\",\"InitialSelection\":\"all\"}");
            Assert.Equal(new PriceCheckPreferences("available", "all", "divine", false), PriceCheckPreferences.Load(path));
            File.WriteAllText(path, "{\"EstimateCurrency\":\"invalid\",\"CurrencyNames\":true}");
            Assert.Equal(new PriceCheckPreferences("securable", "important", "divine", true), PriceCheckPreferences.Load(path));
            Assert.Throws<InvalidDataException>(() => new PriceCheckPreferences(EstimateCurrency: "invalid").Save(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
