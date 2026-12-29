using Exchange.Core;
using Exchange.Infrastructure;

namespace Exchange.Tests;

public sealed class StructuredOcrTests
{
    public static IEnumerable<object[]> Formats()
    {
        foreach (var scale in new[] { .75, 1d, 2d })
        foreach (var labelY in new[] { 60, 260 })
        foreach (var rate in new[] { "7:1", "1:362", "2.50:3.75", "0,75:1", "1250:1" })
        yield return [scale, labelY, rate];
    }

    [Theory, MemberData(nameof(Formats))]
    public async Task SameReaderKeepsOperandsAndStocksAcrossScaleAndPlacement(double scale, int labelY, string rate)
    {
        var words = Screen(rate, "37.485", labelY).Select(w => w with
        { X = w.X * scale, Y = w.Y * scale, Width = w.Width * scale, Height = w.Height * scale }).ToArray();
        var result = await StructuredExchangeReader.TryReadAsync((int)(1600 * scale), (int)(900 * scale),
            (region, _) => Task.FromResult<IReadOnlyList<OcrWordBox>>(Inside(words, region)));
        Assert.NotNull(result);
        Assert.Equal("Chaos Orb", result.Have);
        Assert.Equal("Omen of Light", result.Want);
        var book = Parse(result.Table);
        var expected = Parse($"Available Trades\n{rate} 37485\nCompeting Trades");
        Assert.Equal(expected.Available[0].Ratio, book.Available[0].Ratio);
        Assert.Equal(37485, book.Available[0].Stock);
        Assert.Equal(5, book.Competing[0].Stock);
        Assert.True(book.Competing[^1].Aggregate);
    }

    [Fact]
    public async Task MissingStockDoesNotBorrowDigitsFromAnotherRow()
    {
        var words = Screen("1:362", "", 60);
        var read = await StructuredExchangeReader.TryReadAsync(1600, 900,
            (region, _) => Task.FromResult<IReadOnlyList<OcrWordBox>>(Inside(words, region)));
        AssertUnconfirmed(read);
        Assert.Equal("Chaos Orb", read!.Have);
        Assert.Equal("Omen of Light", read.Want);
        Assert.Contains("1:362 ?", read.Table);
        Assert.Contains("1:361 5", read.Table);
    }

    [Fact]
    public async Task ConflictingCellReadingsAreNotResolvedByPriceOrder()
    {
        var read = await StructuredExchangeReader.TryReadAsync(1600, 900, (region, scale) =>
            Task.FromResult<IReadOnlyList<OcrWordBox>>(Inside(Screen("1:" + (360 + scale), "5", 60), region)));
        AssertUnconfirmed(read);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TailGlyphNeedsTwoLocalReadingsAndNeverChangesDigits(bool bothPasses)
    {
        var words = Screen("1:362", "5", 60);
        var read = await StructuredExchangeReader.TryReadAsync(1600, 900, (region, scale) =>
        {
            var localTail = region.Height < 100 && region.Y > 490;
            var observed = words.Select(w => w.Text.StartsWith('>') && !(localTail && (bothPasses || scale == 2))
                ? w with { Text = w.Text.TrimStart('>') } : w).ToArray();
            return Task.FromResult<IReadOnlyList<OcrWordBox>>(Inside(observed, region));
        });
        if (!bothPasses) { AssertUnconfirmed(read); return; }
        Assert.NotNull(read);
        var book = Parse(read.Table);
        Assert.True(book.Competing[^1].Aggregate);
        Assert.Equal(1m / 350, book.Competing[^1].Ratio);
        Assert.Equal(111, book.Competing[^1].Stock);
        Assert.False(book.Available[0].Aggregate);
    }

    [Theory]
    [InlineData("37.485", "37485")]
    [InlineData("1.234.567", "1234567")]
    [InlineData("37.48", "37.48")]
    [InlineData("1234.567", "1234.567")]
    public void StockGroupingNeverRepairsMissingDigits(string input, string expected) =>
        Assert.Equal(expected, StructuredExchangeReader.NormalizeStock(input));

    [Theory]
    [InlineData("Available Trades", false)]
    [InlineData("Competing Trades", true)]
    [InlineData("", false)]
    public async Task SingleSideDoesNotInventTheOppositeBook(string title, bool competing)
    {
        var words = Screen("1:20", "4", 60).Where(w => w.Y < 400)
            .Select(w => w.Text == "Available Trades" ? w with { Text = title } : w).ToArray();
        var result = await StructuredExchangeReader.TryReadAsync(1600, 900,
            (r, _) => Task.FromResult<IReadOnlyList<OcrWordBox>>(Inside(words, r)));
        Assert.NotNull(result);
        var book = Parse(result.Table);
        Assert.Empty(competing ? book.Available : book.Competing);
        var row = Assert.Single(competing ? book.Competing : book.Available);
        Assert.Equal(.05m, row.Ratio);
        Assert.Equal(4, row.Stock);
        Assert.False(row.Aggregate);
    }

    [Fact]
    public void MissingTitleDoesNotMergeTwoTables()
    {
        var words = Screen("1:20", "4", 60).Where(w => w.Text != "Competing Trades").ToArray();
        Assert.Null(ExchangeScreenLocator.LocateTable(words, 1600, 900));
        var unrelated = words.Where(w => w.Text is not "I Have" and not "I Want" and not "Available Trades").ToArray();
        Assert.Null(ExchangeScreenLocator.LocateTable(unrelated, 1600, 900));
    }

    [Fact]
    public async Task MergedNumericBoxesAreReadAgainFromSeparateColumns()
    {
        var words = Screen("1:362", "5", 60);
        var result = await StructuredExchangeReader.TryReadAsync(1600, 900, (r, _) =>
        {
            var observed = words;
            if (r.X < 600 && r.X + r.Width > 885)
                observed = words.Where(w => w.Y != 520).Append(new(">1:350 111", 600, 520, 285, 20)).ToArray();
            if (r.X > 700 && r.Width < 400 && r.Height > 100)
                observed = observed.Select(w => w.X == 850 && w.Y == 280 ? w with { Text = "999" } : w).ToArray();
            return Task.FromResult<IReadOnlyList<OcrWordBox>>(Inside(observed, r));
        });
        Assert.NotNull(result);
        var book = Parse(result.Table);
        Assert.Equal(5, book.Available[0].Stock);
        var row = book.Competing[^1];
        Assert.True(row.Aggregate);
        Assert.Equal(111, row.Stock);
        Assert.Equal(1m / 350, row.Ratio);
    }

    [Theory]
    [InlineData(.75)]
    [InlineData(1d)]
    [InlineData(2d)]
    public async Task VerticallyMergedStocksAreRereadInsideTheirOwnRows(double scale)
    {
        var source = Screen("1:362", "37", 60);
        OcrWordBox[] Transform(IEnumerable<OcrWordBox> input) => input.Select(w => w with
            { X = w.X * scale, Y = w.Y * scale, Width = w.Width * scale, Height = w.Height * scale }).ToArray();
        var rowCrops = new List<ScreenRegion>();
        var result = await StructuredExchangeReader.TryReadAsync((int)(1600 * scale), (int)(900 * scale), (r, _) =>
        {
            var input = source;
            if (r.Height > 100 * scale)
                input = source.Where(w => !(w.X == 850 && w.Y >= 480))
                    .Append(new("5111", 850, 480, 35, 60)).ToArray();
            else if (r.Y >= 450 * scale && r.Width > 200 * scale)
            {
                rowCrops.Add(r);
                // A retry must not replace the independently confirmed ratio.
                input = source.Select(w => w.X < 800 && w.Y >= 480 ? w with { Text = "1:999" } : w).ToArray();
            }
            return Task.FromResult<IReadOnlyList<OcrWordBox>>(Inside(Transform(input), r));
        });
        Assert.NotNull(result);
        Assert.Null(result.Warning);
        Assert.NotEmpty(rowCrops);
        var book = Parse(result.Table);
        Assert.Equal(new long?[] { 5, 111 }, book.Competing.Select(r => r.Stock));
        Assert.Equal(1m / 361, book.Competing[0].Ratio);
        Assert.True(book.Competing[^1].Aggregate);
    }

    [Fact]
    public async Task MissingCurrencyDoesNotDiscardConfirmedBook()
    {
        var words = Screen("1:362", "5", 60).Where(w => w.Text != "Omen of Light").ToArray();
        var result = await StructuredExchangeReader.TryReadAsync(1600, 900,
            (r, _) => Task.FromResult<IReadOnlyList<OcrWordBox>>(Inside(words, r)));
        Assert.NotNull(result);
        Assert.Equal("Chaos Orb", result.Have);
        Assert.Equal("", result.Want);
        Assert.NotNull(result.Warning);
        Assert.Equal(5, Parse(result.Table).Available[0].Stock);
    }

    private static void AssertUnconfirmed(StructuredExchangeRead? read)
    {
        Assert.NotNull(read);
        Assert.NotNull(read.Warning);
        Assert.Contains('?', read.Table);
        Assert.Throws<FormatException>(() => Parse(read.Table));
    }

    private static BookSnapshot Parse(string text) => BookTextParser.Parse(text, "a", "b", "Test", DateTimeOffset.UtcNow);
    private static OcrWordBox[] Inside(OcrWordBox[] words, ScreenRegion r) => words.Where(w =>
        w.X >= r.X && w.X + w.Width <= r.X + r.Width && w.Y >= r.Y && w.Y + w.Height <= r.Y + r.Height).ToArray();
    private static OcrWordBox[] Screen(string rate, string stock, int labelY)
    {
        OcrWordBox W(string text, double x, double y, double width = 90) => new(text, x, y, width, 20);
        return [W("I Want", 180, labelY), W("I Have", 1300, labelY),
            W("Omen of Light", 180, labelY + 50, 180), W("Chaos Orb", 1280, labelY + 50, 150),
            W("Available Trades", 660, 200, 210), W("Ratio", 620, 240, 50), W("Stock", 850, 240, 50),
            W(rate, 610, 280), W(stock, 850, 280, 100),
            W("Competing Trades", 660, 400, 210), W("Ratio", 620, 440, 50), W("Stock", 850, 440, 50),
            W("1:361", 610, 480), W("5", 850, 480, 12), W(">1:350", 600, 520, 100), W("111", 850, 520, 35)];
    }
}
