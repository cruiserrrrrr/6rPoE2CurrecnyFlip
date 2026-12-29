using Exchange.Infrastructure;

namespace Exchange.Tests;

public sealed class OcrLayoutTests
{
    [Fact]
    public void ReassemblesColumnsByCoordinates()
    {
        OcrWordBox[] words =
        [
            new("Available", 0, 0, 80, 14), new("Trades", 90, 0, 50, 14),
            new("22.48", 0, 25, 50, 12), new(":", 55, 25, 5, 12), new("1", 65, 25, 8, 12),
            new("22.45", 0, 50, 50, 12), new(":", 55, 50, 5, 12), new("1", 65, 50, 8, 12),
            new("562", 170, 26, 30, 12), new("494", 170, 51, 30, 12),
            new("Competing", 0, 75, 80, 14), new("Trades", 90, 75, 50, 14),
            new("22.60", 0, 100, 50, 12), new(":", 55, 100, 5, 12), new("1", 65, 100, 8, 12),
            new("587", 170, 101, 30, 12)
        ];
        var text = OcrLayoutReader.ReconstructRows(words);
        var book = BookTextParser.Parse(text, "divine", "chaos", "Test", DateTimeOffset.UtcNow);
        Assert.Equal(562, book.Available[0].Stock);
        Assert.Equal(494, book.Available[1].Stock);
        Assert.Equal(587, book.Competing[0].Stock);
    }

    [Theory]
    [InlineData("Chaos Orb", "chaos", 160)]
    [InlineData("Perfect Chaos Orb", "perfect-chaos", 1500)]
    [InlineData("Greater Chaos Orb", "greater-chaos", 500)]
    [InlineData("Divine  Orb", "divine", 800)]
    public void CurrencyTierNamesAreNotConfused(string text, string expected, long gold)
    {
        var currency = CurrencyCatalog.FromRecognizedName(text);
        Assert.Equal(expected, currency.Id);
        Assert.Equal(gold, currency.GoldPerUnit);
    }

    [Fact]
    public void UnknownNameDoesNotGuessGoldOrSimilarTier()
    {
        var currency = CurrencyCatalog.FromRecognizedName("Periect Chaos Orb");
        Assert.Null(currency.GoldPerUnit);
        Assert.NotEqual("chaos", currency.Id);
    }
}
