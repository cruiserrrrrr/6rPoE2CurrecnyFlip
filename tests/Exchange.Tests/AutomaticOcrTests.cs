using Exchange.Core;
using Exchange.Infrastructure;

namespace Exchange.Tests;

public sealed class AutomaticOcrTests
{
    private static OcrWordBox W(string text, double x, double y, double width = 60) => new(text, x, y, width, 20);
    private static OcrWordBox[] Screen() =>
    [
        W("I Want", 180, 60, 90), W("I Have", 1300, 60, 90),
        W("Divine Orb", 180, 110, 150), W("Chaos Orb", 1280, 110, 150),
        W("Available Trades", 660, 220, 210), W("Ratio", 620, 265, 50), W("Stock", 850, 265, 50),
        W("28.1", 610, 310, 45), W("1", 685, 310, 10), W("1", 850, 310, 10), W("200", 870, 310, 35),
        W("28.0", 610, 355, 45), W(":", 668, 355, 5), W("1", 685, 355, 10), W("200", 870, 355, 35),
        W("Competing Trades", 660, 415, 210), W("Ratio", 620, 460, 50), W("Stock", 850, 460, 50),
        W("28.3", 610, 505, 45), W(":", 668, 505, 5), W("1", 685, 505, 10), W("587", 850, 505, 35),
        W(">", 590, 550, 10), W("28.4", 610, 550, 45), W(":", 668, 550, 5), W("1", 685, 550, 10), W("5 000", 850, 550, 70)
    ];

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(.75, 120, 25)]
    [InlineData(1.5, 50, 30)]
    [InlineData(2, 0, 0)]
    public void FindsMovedAndScaledExchangeWithoutSavedCalibration(double scale, double dx, double dy)
    {
        var words = Screen().Select(w => w with { X = w.X * scale + dx, Y = w.Y * scale + dy, Width = w.Width * scale, Height = w.Height * scale }).ToArray();
        var layout = ExchangeScreenLocator.Locate(words, (int)(1600 * scale + dx), (int)(900 * scale + dy));
        Assert.NotNull(layout);
        Assert.True(layout.Have.X > layout.Want.X);
        Assert.True(layout.Table.SplitX > 695 * scale + dx);
        Assert.True(layout.Table.SplitX < 850 * scale + dx);
    }

    [Fact]
    public void SeparatesReportedCollapsedRowUsingActualColumns()
    {
        var words = Screen();
        var layout = ExchangeScreenLocator.Locate(words, 1600, 900)!.Table;
        var read = Read(layout, words);
        var book = BookTextParser.Parse(read.Text, "divine", "chaos", "Test", DateTimeOffset.UtcNow, SnapshotSource.Ocr);
        Assert.Equal(28.1m, book.Available[0].Ratio);
        Assert.Equal(1200, book.Available[0].Stock);
        Assert.Single(read.Repairs);
        Assert.True(book.Competing[^1].Aggregate);
    }

    [Fact]
    public void AmbiguousElevenIsNotChangedToOne()
    {
        var words = Screen().Select(w => w.Y == 310 && w.X == 685 ? w with { Text = "11", Width = 20 } : w).ToArray();
        var layout = ExchangeScreenLocator.Locate(words, 1600, 900)!.Table;
        Assert.Throws<FormatException>(() => Read(layout, words));
        Assert.Throws<FormatException>(() => BookTextParser.Parse("Available Trades\n28.1 11 200\nCompeting Trades", "a", "b", "Test", DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData("28.1 1", "28.1 : 1")]
    [InlineData("1 28.1", "1 : 28.1")]
    [InlineData("< 28.1 1", "<28.1 : 1")]
    public void MissingColonIsRestoredOnlyWithinIsolatedRatioCell(string raw, string expected)
    {
        Assert.Equal(expected, OcrBookReader.NormalizeRatioCell(raw, out var repaired));
        Assert.True(repaired);
    }

    [Theory]
    [InlineData("28.1 11")]
    [InlineData("28.1 11 200")]
    [InlineData("28.1 I")]
    [InlineData("2811")]
    public void DoesNotGuessDigitsOrSplitStocksIntoPrices(string raw) =>
        Assert.Throws<FormatException>(() => OcrBookReader.NormalizeRatioCell(raw, out _));

    [Theory]
    [InlineData("(", "<")]
    [InlineData("<", "<")]
    [InlineData(")", ">")]
    [InlineData(">", ">")]
    public void NumericRetryKeepsAggregateGlyphFromOriginalCell(string glyph, string expected)
    {
        var cell = new[] { W(glyph, 500, 350, 4), W("19.71", 517, 350, 31), W("1", 565, 350, 4) };
        Assert.Equal(expected + "19.71:1", OcrBookReader.PreserveAggregateMarker("19.71:1", cell));
    }

    [Fact]
    public void AggregateIsNotInferredFromDigitsOrAConflictingGlyph()
    {
        var cell = new[] { W("19.71", 517, 350, 31), W("1", 565, 350, 4) };
        Assert.Equal("19.71:1", OcrBookReader.PreserveAggregateMarker("19.71:1", cell));
        Assert.Throws<FormatException>(() => OcrBookReader.PreserveAggregateMarker(">19.71:1",
            cell.Prepend(W("<", 500, 350, 4))));
    }

    [Fact]
    public void AggregateEvidenceMayBeAttachedToADigitButNotAHeading()
    {
        Assert.Equal("<1:6.25", OcrBookReader.PreserveAggregateMarker("1:6.25", [W("(1", 511, 350, 16)]));
        Assert.Empty(OcrBookReader.AggregateMarkers([W("(COMPETING", 500, 385, 99)]));
        Assert.Empty(OcrBookReader.AggregateMarkers([W("9.09", 521, 350, 29), W(">", 557, 350, 3), W("1", 566, 350, 4)]));
        Assert.Throws<FormatException>(() => OcrBookReader.PreserveAggregateMarker("1:6.25",
            [W("<", 511, 350, 4), W(">", 512, 350, 4)]));
    }

    [Fact]
    public void MissingPriceRowIsNotSilentlyDropped()
    {
        var words = Screen().Where(w => !(w.Y == 355 && w.X < 800)).ToArray();
        var layout = ExchangeScreenLocator.Locate(words, 1600, 900)!.Table;
        Assert.Throws<FormatException>(() => Read(layout, words));
    }

    [Fact]
    public void CompletePassKeepsPreviouslyObservedAggregateTail()
    {
        var original = Screen();
        var words = original.Where(w => w.Text != ">").ToArray();
        var layout = ExchangeScreenLocator.Locate(words, 1600, 900)!.Table;
        var read = OcrBookReader.Read(layout,
            words.Where(w => w.X >= layout.Bounds.X && w.X + w.Width <= layout.SplitX).ToArray(),
            words.Where(w => w.X >= layout.SplitX && w.X + w.Width <= layout.Bounds.X + layout.Bounds.Width).ToArray(),
            OcrBookReader.AggregateMarkers(original).ToArray());
        var book = BookTextParser.Parse(read.Text, "a", "b", "Test", DateTimeOffset.UtcNow);
        Assert.True(book.Competing[^1].Aggregate);
        var quotes = QuoteBuilder.Build(book, new SearchOptions { SlippageBasisPoints = 0 });
        Assert.DoesNotContain(quotes.SelectMany(q => q.Levels), l => l.ReceiveStock == 5000);
    }

    [Fact]
    public void FallbackLocatesRowsEvenWhenAllTheirDigitsWereMisreadAsLetters()
    {
        var layout = new TableLayout(new(500, 205, 180, 370), 590, 248, 385, 400, 12.5);
        OcrWordBox[] words =
        [
            new("Ratio", 526, 233, 37, 12), new("Stock", 605, 232, 38, 14),
            new("28", 616, 252, 15, 12), new("is", 613, 268, 19, 17),
            new("6.36", 521, 289, 29, 17), new("70", 616, 294, 16, 12),
            new("Ratio", 526, 409, 37, 12), new("Stock", 605, 408, 38, 14),
            new("340", 611, 428, 25, 12)
        ];
        var rows = OcrLayoutReader.TableRows(layout, words);
        Assert.Equal(4, rows.Count);
        Assert.Equal("is", Assert.Single(rows[1]).Text);
        Assert.DoesNotContain(rows.SelectMany(r => r), w => w.Text is "Ratio" or "Stock");
    }

    [Theory]
    [InlineData("7:1", 7, "28", 28)]
    [InlineData("1:8", .125, "1 234 567", 1234567)]
    [InlineData("1:2.50", .4, "11", 11)]
    [InlineData("2.50:1.25", 2, "84 688", 84688)]
    [InlineData("1,25:1", 1.25, "42", 42)]
    public void RatioOperandsAndStockAreKeptSeparateAcrossFormats(string raw, double expected, string stock, long expectedStock)
    {
        var normalized = OcrBookReader.NormalizeRatioCell(raw, out _);
        var book = BookTextParser.Parse($"Available Trades\n{normalized} {stock}\nCompeting Trades", "a", "b", "Test", DateTimeOffset.UtcNow);
        Assert.Equal((decimal)expected, Assert.Single(book.Available).Ratio);
        Assert.Equal(expectedStock, book.Available[0].Stock);
    }

    [Fact]
    public void MissingStockCannotAttachToNextRow()
    {
        var words = Screen().Where(w => !(w.Y == 310 && w.X >= 850)).ToArray();
        var layout = ExchangeScreenLocator.Locate(words, 1600, 900)!.Table;
        Assert.Throws<FormatException>(() => Read(layout, words));
    }

    [Fact]
    public void BothPairLabelsAreRequiredForAutomaticIdentification()
    {
        var words = Screen().Where(w => w.Text != "I Have").ToArray();
        Assert.Null(ExchangeScreenLocator.Locate(words, 1600, 900));
    }

    [Fact]
    public void MissingHighlightedTabGetsOnlyASearchRegionNotAnInferredPair()
    {
        var words = Screen().Where(w => w.Text != "I Want").ToArray();
        Assert.Null(ExchangeScreenLocator.Locate(words, 1600, 900));
        var search = ExchangeScreenLocator.MissingPairHeaderRegion(words, 1600, 900);
        Assert.NotNull(search);
        Assert.InRange(225, search.X, search.X + search.Width);
        Assert.InRange(70, search.Y, search.Y + search.Height);
    }

    [Fact]
    public void CurrencyNameRegionExcludesAdjacentQuantityInput()
    {
        var words = Screen().Where(w => w.Text is not "I Want" and not "I Have" and not "Divine Orb" and not "Chaos Orb")
            .Concat([W("I Want", 346, 190, 61), W("I Have", 851, 190, 52), W("319", 503, 236, 23)]).ToArray();
        var layout = ExchangeScreenLocator.Locate(words, 1920, 1080)!;
        Assert.True(layout.Want.X + layout.Want.Width < 503);
        Assert.InRange(350, layout.Want.X, layout.Want.X + layout.Want.Width);
    }

    private static OcrBookRead Read(TableLayout layout, OcrWordBox[] words) => OcrBookReader.Read(layout,
        words.Where(w => w.X >= layout.Bounds.X && w.X + w.Width <= layout.SplitX).ToArray(),
        words.Where(w => w.X >= layout.SplitX && w.X + w.Width <= layout.Bounds.X + layout.Bounds.Width).ToArray());

    [Fact]
    public void ShortHaveHeaderDoesNotClipTheCurrencyName()
    {
        var words = Screen().Select(w => w.Text == "I Have" ? w with { Height = 7 } : w).ToArray();
        var layout = ExchangeScreenLocator.Locate(words, 1600, 900)!;
        Assert.Equal("Chaos Orb", OcrCurrencyReader.FromWords(words, layout.Have));
        Assert.True(layout.Have.Y + layout.Have.Height >= 130);
    }

    [Fact]
    public void HeaderSplitIntoThreeWordsIsStillRecognized()
    {
        var words = Screen().Where(w => w.Text != "I Have").Concat([
            W("I", 1300, 60, 3), W("H", 1310, 60, 10), W("AVE", 1322, 60, 30)]).ToArray();
        Assert.NotNull(ExchangeScreenLocator.Locate(words, 1600, 900));
        var withoutWant = words.Where(w => w.Text != "I Want").ToArray();
        Assert.NotNull(ExchangeScreenLocator.MissingPairHeaderRegion(withoutWant, 1600, 900));
    }

    [Fact]
    public void TableProvidesHeaderSearchBoundsButCannotInventThePair()
    {
        var words = Screen().Where(w => w.Text is not "I Have" and not "I Want").ToArray();
        Assert.Null(ExchangeScreenLocator.Locate(words, 1600, 900));
        var table = ExchangeScreenLocator.LocateTable(words, 1600, 900)!;
        var regions = ExchangeScreenLocator.PairHeaderSearchRegions(table, 1600, 900);
        Assert.Equal(2, regions.Count);
        Assert.All(regions, r => Assert.Equal(0, r.Y));
        Assert.All(regions, r => Assert.True(r.Y + r.Height >= table.CompetingBottom));
    }

    [Theory]
    [InlineData(120)]
    [InlineData(220)]
    [InlineData(400)]
    public void HeaderSearchDoesNotDependOnTooltipBeingBelowCurrencyTabs(int tooltipY)
    {
        var table = new TableLayout(new(505, tooltipY, 190, 350), 600, tooltipY + 40,
            tooltipY + 180, tooltipY + 200, 13);
        var regions = ExchangeScreenLocator.PairHeaderSearchRegions(table, 1795, 1008);
        Assert.All(regions, r => Assert.InRange(182, r.Y, r.Y + r.Height));
        Assert.InRange(350, regions[0].X, regions[0].X + regions[0].Width);
        Assert.InRange(827, regions[1].X, regions[1].X + regions[1].Width);
    }
}
