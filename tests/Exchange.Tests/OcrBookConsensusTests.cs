using Exchange.Infrastructure;

namespace Exchange.Tests;

public sealed class OcrBookConsensusTests
{
    [Fact]
    public void NearbyColumnHeadingsDoNotCompeteWithTheFirstDataRow()
    {
        var layout = new TableLayout(new(0, 0, 200, 200), 100, 25, 200, 200, 24);
        var reader = new OcrBookConsensus(layout, [new[] { W("1:1", 0, 22), W("365", 100, 22) }]);
        for (var i = 0; i < 2; i++)
            reader.Add("pass-" + i, [W("Ratio", 0, 4), W("1:1", 0, 22)],
                [W("Stock", 100, 4), W("365", 100, 22)]);
        Assert.Empty(reader.UnresolvedRows());
        Assert.Contains("1:1 365", reader.Read([]).Text);
    }

    [Theory]
    [InlineData(30, 25)]
    [InlineData(41.5, 2)]
    public void OneStockObservationCannotVoteForTwoPhysicalRows(double y, double height)
    {
        var reader = new OcrBookConsensus(Layout,
            [new[] { W("1:71.50", 0, 30) }, new[] { W("1:72", 0, 45) }]);
        for (var i = 0; i < 2; i++)
            reader.Add("pass-" + i, [W("1:71.50", 0, 30), W("1:72", 0, 45)],
                [new("429", 100, y, 80, height)]);
        Assert.Throws<FormatException>(() => reader.Read([]));
    }

    private static readonly TableLayout Layout = new(new(0, 0, 200, 200), 100, 20, 100, 120, 10);
    private static OcrWordBox W(string text, int x, int y) => new(text, x, y, 80, 10);
    private static OcrBookConsensus Create() => new(Layout,
        [new[] { W("6 1", 0, 30), W("726", 100, 30) }, new[] { W("8 : 1", 0, 140), W("3", 100, 140) }]);

    [Fact]
    public void ComplementsFailedPassesWithoutInventingDigits()
    {
        var reader = Create();
        reader.Add("windows-2x", [W("6 1", 0, 30), W("8", 0, 140)], [W("726", 100, 30), W("3", 100, 140)]);
        reader.Add("windows-3x", [W("6 : 1", 0, 30), W("8", 0, 140)], [W("726", 100, 30), W("3", 100, 140)]);
        reader.Add("numeric-3x", [W("6", 0, 30), W("8 : 1", 0, 140)], [W("726", 100, 30), W("", 100, 140)]);
        reader.Add("numeric-4x", [W("6", 0, 30), W("8 : 1", 0, 140)], [W("726", 100, 30), W("", 100, 140)]);
        var book = BookTextParser.Parse(reader.Read([]).Text, "a", "b", "Test", DateTimeOffset.UtcNow);
        Assert.Equal(6, Assert.Single(book.Available).Ratio);
        Assert.Equal(726, book.Available[0].Stock);
        Assert.Equal(8, Assert.Single(book.Competing).Ratio);
        Assert.Equal(3, book.Competing[0].Stock);
    }

    [Fact]
    public void DuplicatePassIsNotIndependentConfirmation()
    {
        var reader = Create();
        for (var i = 0; i < 3; i++) reader.Add("same", [W("6:1", 0, 30), W("8:1", 0, 140)], [W("726", 100, 30), W("3", 100, 140)]);
        Assert.Throws<FormatException>(() => reader.Read([]));
    }

    [Fact]
    public void TiedNumbersRequireManualReview()
    {
        var reader = Create();
        for (var i = 0; i < 4; i++) reader.Add($"pass-{i}", [W("6:1", 0, 30), W("8:1", 0, 140)],
            [W("726", 100, 30), W(i < 2 ? "3" : "8", 100, 140)]);
        Assert.Throws<FormatException>(() => reader.Read([]));
    }

    [Fact]
    public void MissingDenominatorIsNotRecoveredFromOtherRows()
    {
        var reader = Create();
        for (var i = 0; i < 3; i++) reader.Add($"pass-{i}", [W("6", 0, 30), W("8:1", 0, 140)],
            [W("726", 100, 30), W("3", 100, 140)]);
        Assert.Throws<FormatException>(() => reader.Read([]));
    }

    [Fact]
    public void PluralityWithoutMajorityRequiresManualReview()
    {
        var reader = Create();
        var values = new[] { "3", "3", "8", "5" };
        for (var i = 0; i < values.Length; i++) reader.Add($"pass-{i}", [W("6:1", 0, 30), W("8:1", 0, 140)],
            [W("726", 100, 30), W(values[i], 100, 140)]);
        Assert.Throws<FormatException>(() => reader.Read([]));
    }

    [Fact]
    public void KeepsAggregateMarkersAndRejectsConflictingDirections()
    {
        var reader = Create();
        for (var i = 0; i < 2; i++) reader.Add($"pass-{i}", [W("<6:1", 0, 30), W(">8:1", 0, 140)],
            [W("726", 100, 30), W("3", 100, 140)]);
        var text = reader.Read([]).Text;
        Assert.Contains("<6:1 726", text);
        Assert.Contains(">8:1 3", text);
        Assert.Throws<FormatException>(() => reader.Read([W("<", 0, 140)]));
    }

    [Fact]
    public void EquivalentNumericSpellingsAgreeWithoutIncreasingPrecision()
    {
        var reader = Create();
        reader.Add("one", [W("6.50:1", 0, 30), W("08:1.00", 0, 140)], [W("726", 100, 30), W("3", 100, 140)]);
        reader.Add("two", [W("6,5:01", 0, 30), W("8:1", 0, 140)], [W("726", 100, 30), W("3", 100, 140)]);
        var text = reader.Read([]).Text;
        Assert.Contains("6.5:1", text);
        Assert.Contains(":1.00", text);
        var book = BookTextParser.Parse(text, "a", "b", "Test", DateTimeOffset.UtcNow);
        Assert.Equal(6.5m, book.Available[0].Ratio);
        Assert.Equal(.1m, book.Available[0].RatioUncertainty);
        Assert.True(book.Competing[0].RatioUncertainty > 0);
    }

    [Fact]
    public void ACompleteButUncorroboratedPassDoesNotSetThePrice()
    {
        var reader = Create();
        OcrWordBox[] wrong = [W("633:1", 0, 30), W("8:1", 0, 140)];
        OcrWordBox[] stock = [W("726", 100, 30), W("3", 100, 140)];
        // All fields parse, but that alone does not establish OCR agreement.
        Assert.NotEmpty(OcrBookReader.Read(Layout, wrong, stock).Text);
        reader.Add("first-complete", wrong, stock);
        Assert.Throws<FormatException>(() => reader.Read([]));
        reader.Add("second", [W("6.33:1", 0, 30), W("8:1", 0, 140)], stock);
        Assert.Throws<FormatException>(() => reader.Read([]));
        reader.Add("third", [W("6.33:1", 0, 30), W("8:1", 0, 140)], stock);
        var book = BookTextParser.Parse(reader.Read([]).Text, "a", "b", "Test", DateTimeOffset.UtcNow);
        Assert.Equal(6.33m, book.Available[0].Ratio);
    }
}
