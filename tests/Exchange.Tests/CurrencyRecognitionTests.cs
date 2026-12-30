using Exchange.Infrastructure;

namespace Exchange.Tests;

public sealed class CurrencyRecognitionTests
{
    [Fact]
    public void EmptyCropKeepsNameReadFromSameSideOfFullScreen()
    {
        OcrWordBox[] words =
        [
            new("Chaos Orb", 311, 233, 80, 14),
            new("Divine", 811, 233, 45, 14), new("Orb", 860, 233, 30, 14),
            new("319", 1003, 236, 23, 14), new("Owned: 5", 811, 265, 70, 14)
        ];
        var screenName = OcrCurrencyReader.FromWords(words, new(762, 210, 230, 60));
        var name = OcrCurrencyReader.Resolve([screenName, "", "  "]);
        Assert.Equal("Divine Orb", name);
        Assert.Equal("divine", CurrencyCatalog.ReadPair(name, "Chaos Orb").Have.Id);
        Assert.Equal("", OcrCurrencyReader.FromWords(words, new(1100, 210, 100, 60)));
    }

    [Theory]
    [InlineData("Perfect\nChaos Orb\nOwned: 10", "Perfect Chaos Orb")]
    [InlineData("I Have\nGreater Chaos Orb\n319", "Greater Chaos Orb")]
    [InlineData("  Orb   of Alchemy  ", "Orb of Alchemy")]
    [InlineData("319", "")]
    [InlineData("I Have\nOwned: 319", "")]
    [InlineData("Divine Orb 319", "")]
    [InlineData("Omen of", "")]
    [InlineData("Greater Essence of", "")]
    [InlineData("Omen", "")]
    [InlineData("Perfect", "")]
    [InlineData("Uncut Skill Gem\n(Level 1)", "Uncut Skill Gem (Level 1)")]
    [InlineData("Uncut Skill Gem (Level 20)", "Uncut Skill Gem (Level 20)")]
    [InlineData("Uncut Skill Gem (Level 1) 319", "")]
    public void NameCleaningPreservesTierAndRejectsControls(string input, string expected) =>
        Assert.Equal(expected, OcrCurrencyReader.CleanName(input));

    [Fact]
    public void ConflictingNamesNeedAnAdditionalReading()
    {
        Assert.Equal("", OcrCurrencyReader.Resolve(["Chaos Orb", "Perfect Chaos Orb"]));
        Assert.Equal("Perfect Chaos Orb", OcrCurrencyReader.Resolve(["Chaos Orb", "Perfect Chaos Orb", "Perfect Chaos Orb"]));
        Assert.Equal("", OcrCurrencyReader.Resolve(["", "  "]));
    }

    [Fact]
    public void UnknownNameRequiresAgreementAndCannotBeReplacedByClippedFamily()
    {
        Assert.Equal("", OcrCurrencyReader.Resolve(["Omen of Light"]));
        Assert.Equal("", OcrCurrencyReader.Resolve(["Omen of", "Omen of"]));
        Assert.Equal("Omen of Light", OcrCurrencyReader.Resolve(["Omen of", "Omen of", "Omen of Light", "Omen of Light"]));
        Assert.Equal("", OcrCurrencyReader.Resolve(["Omen of Light", "Omen of Whittling"]));
        Assert.Equal("Transcendent Alloy", OcrCurrencyReader.Resolve(["Transcendent Alloy", "Transcendent Alloy"]));
    }

    [Theory]
    [InlineData("", "chaos", "I Have")]
    [InlineData("  ", "chaos", "I Have")]
    [InlineData("--", "chaos", "I Have")]
    [InlineData("divine", "", "I Want")]
    [InlineData("chaos", "Chaos Orb", "different")]
    public void PairValidationExplainsMissingOrDuplicateCurrency(string have, string want, string message) =>
        Assert.Contains(message, Assert.Throws<FormatException>(() => CurrencyCatalog.ReadPair(have, want)).Message);

    [Fact]
    public void ManualNameAndIdResolveToSameCurrency()
    {
        var pair = CurrencyCatalog.ReadPair("DIVINE", "Perfect Chaos Orb");
        Assert.Equal("Divine Orb", pair.Have.Name);
        Assert.Equal("divine", pair.Have.Id);
        Assert.Equal("perfect-chaos", pair.Want.Id);
        Assert.Equal(800, pair.Have.GoldPerUnit);
        Assert.Equal(1500, pair.Want.GoldPerUnit);
    }

    [Theory]
    [InlineData("Concentrated Liquid lsolation", "Concentrated Liquid Isolation")]
    [InlineData("GreaterOrbofTransmutation", "Greater Orb of Transmutation")]
    [InlineData("Hinekora’s Lock", "Hinekora's Lock")]
    [InlineData("Unknown New Orb", "Unknown New Orb")]
    [InlineData("Periect Chaos Orb", "Periect Chaos Orb")]
    public void VocabularyCorrectsOnlyUnambiguousGlyphsAndSpacing(string seen, string expected) =>
        Assert.Equal(expected, OcrCurrencyReader.Resolve([seen, seen]));
}
