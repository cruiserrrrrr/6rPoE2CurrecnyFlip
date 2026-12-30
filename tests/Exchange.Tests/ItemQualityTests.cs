using System.Text.Json;
using Exchange.Infrastructure.Items;

namespace Exchange.Tests;

public sealed class ItemQualityTests
{
    private static readonly TradeCatalog Catalog = TradeCatalog.Bundled;
    private static string UserRing => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ItemFixtures", "quality-ring.txt"));
    private static ParsedItem Ring(string modifiers, string quality = "Quality (Minion Modifiers): +40% (augmented)") =>
        ItemTextParser.Parse("Item Class: Rings\nRarity: Rare\nTest Ring\nPearl Ring\n--------\n" + quality +
            "\n--------\nItem Level: 80\n--------\n" + modifiers);

    [Fact]
    public void UserMinionRingUsesEffectiveValuesAndKeepsUnrelatedStats()
    {
        var item = ItemTextParser.Parse(UserRing);
        Assert.Equal(UserRing, item.Raw);
        Assert.Equal(40, Assert.Single(item.Properties, p => p.Id == "quality").Value);
        Assert.DoesNotContain(item.OtherLines, l => l.StartsWith("Quality"));
        var expected = new Dictionary<string, decimal>
        {
            ["8% increased Cast Speed"] = 8,
            ["+20% to Maximum Quality"] = 20,
            ["+177 to Evasion Rating"] = 177,
            ["Minions deal 35% increased Damage if you've Hit Recently"] = 35,
            ["Minions have 47% increased Critical Damage Bonus"] = 47,
            ["Minions have +30% to all Elemental Resistances"] = 30,
            ["Minions have 50% increased Critical Hit Chance"] = 50
        };
        Assert.Equal(expected.Count, item.Modifiers.Count);
        foreach (var (text, value) in expected)
            Assert.All(Assert.Single(item.Modifiers, m => m.Text == text).Matches, m => Assert.Equal(value, m.Value));
    }

    [Fact]
    public void FracturedCraftedModifierKeepsBothIdentitiesAndExactInitialFilter()
    {
        var item = ItemTextParser.Parse(UserRing);
        var fracture = Assert.Single(item.Modifiers, m => m.Family == "fractured");
        Assert.True(fracture.IsCrafted);
        Assert.Equal("fractured.stat_2039822488", Assert.Single(fracture.Matches).Id);
        Assert.Contains(Catalog.Match(fracture.Text, "explicit"), m => m.Id == "explicit.stat_2039822488" && m.Value == 20);
        Assert.Contains(1, ItemInitialSelection.Select(item, Catalog).Modifiers);
        var pseudos = ItemPseudoStats.Calculate(item).ToDictionary(p => p.Id, p => p.Value);
        Assert.Equal(1, pseudos["pseudo.pseudo_number_of_fractured_mods"]);
        Assert.Equal(1, pseudos["pseudo.pseudo_number_of_crafted_mods"]);
        Assert.Equal(6, pseudos["pseudo.pseudo_number_of_affix_mods"]);
    }

    [Fact]
    public void PlainCopiedFinalValuesAreNotBoostedAgain()
    {
        var item = Ring("Minions have 47% increased Critical Damage Bonus\nMinions have +30% to all Elemental Resistances");
        Assert.Equal(new decimal?[] { 47, 30 }, item.Modifiers.Select(m => Assert.Single(m.Matches).Value));
        var noMagnitude = Ring("{ Suffix Modifier — Minion, Critical }\nMinions have 34(31-35)% increased Critical Damage Bonus");
        Assert.Equal(34, Assert.Single(Assert.Single(noMagnitude.Modifiers).Matches).Value);
    }

    [Theory]
    [InlineData("20", "40")]
    [InlineData("40", "47")]
    [InlineData("0", "34")]
    public void MagnitudeComesFromTheModifierHeader(string percent, string expected)
    {
        var item = Ring("{ Suffix Modifier — Minion, Critical — " + percent + "% Increased }\nMinions have 34(31-35)% increased Critical Damage Bonus");
        Assert.Equal("Minions have " + expected + "% increased Critical Damage Bonus", Assert.Single(item.Modifiers).Text);
    }

    [Theory]
    [InlineData("14% reduced Experience gained per 5 Player levels", "19% reduced Experience gained per 5 Player levels", "-19")]
    [InlineData("Adds 9(6-10) to 15(10-16) Fire Damage to Attacks", "Adds 12 to 21 Fire Damage to Attacks", "16.5")]
    [InlineData("+34(31-35)% to Fire Resistance", "+47% to Fire Resistance", "47")]
    [InlineData("Regenerate 1.25(1.00-1.50)% of maximum Life per second", "Regenerate 1.75% of maximum Life per second", "1.75")]
    [InlineData("Regenerate 1.2(1.0-1.5)% of maximum Life per second", "Regenerate 1.68% of maximum Life per second", "1.68")]
    [InlineData("Regenerate 1(0.80-1.20)% of maximum Life per second", "Regenerate 1.4% of maximum Life per second", "1.4")]
    [InlineData("-34(-35--31)% to Fire Resistance", "-47% to Fire Resistance", "-47")]
    [InlineData("+20% to Maximum Quality — Unscalable Value", "+20% to Maximum Quality", "20")]
    public void OnlyScalableRollsChangeBeforeRangeAveraging(string source, string expected, string number)
    {
        var item = Ring("{ Prefix Modifier — 40% Increased }\n" + source);
        var mod = Assert.Single(item.Modifiers);
        Assert.Equal(expected, mod.Text);
        Assert.NotEmpty(mod.Matches);
        Assert.All(mod.Matches, m => Assert.Equal(decimal.Parse(number, System.Globalization.CultureInfo.InvariantCulture), m.Value));
    }

    [Fact]
    public void StaticNumbersAndPerLineUnscalableMarkersSurviveHybridGroups()
    {
        var item = Ring("{ Unique Modifier — 40% Increased }\nWhen you kill a Rare monster, you gain its Modifiers for 60 seconds\n" +
            "+20% to Maximum Quality — Unscalable Value\n+34% to Fire Resistance");
        Assert.Equal("When you kill a Rare monster, you gain its Modifiers for 60 seconds", item.Modifiers[0].Text);
        Assert.All(item.Modifiers[0].Matches, m => Assert.Null(m.Value));
        Assert.Equal("+20% to Maximum Quality", item.Modifiers[1].Text);
        Assert.Equal("+47% to Fire Resistance", item.Modifiers[2].Text);
        Assert.Single(item.Modifiers.Select(m => m.Group).Distinct());
    }

    [Fact]
    public void PseudosUseBoostedValuesAndHybridGroupsStayOneAffix()
    {
        var item = Ring("{ Implicit Modifier — 40% Increased }\n+24(20-30)% to Cold Resistance\n" +
            "{ Suffix Modifier — 40% Increased }\n+22(20-22)% to all Elemental Resistances\n" +
            "{ Desecrated Prefix Modifier — 40% Increased }\n36(33-38)% increased Armour and Evasion\n+40(33-41) to maximum Life");
        var pseudos = ItemPseudoStats.Calculate(item).ToDictionary(p => p.Id, p => p.Value);
        Assert.Equal(123, pseudos["pseudo.pseudo_total_elemental_resistance"]);
        Assert.Equal(63, pseudos["pseudo.pseudo_total_cold_resistance"]);
        Assert.Equal(56, pseudos["pseudo.pseudo_total_life"]);
        Assert.Equal(2, pseudos["pseudo.pseudo_number_of_affix_mods"]);
        Assert.Equal(1, pseudos["pseudo.pseudo_number_of_desecrated_mods"]);
    }

    [Fact]
    public void ReducedMagnitudeAndFracturedDesecratedHeadersAreUnderstood()
    {
        var item = Ring("{ Fractured Desecrated Suffix Modifier — 10% Reduced }\n+34(31-35)% to Fire Resistance");
        var mod = Assert.Single(item.Modifiers);
        Assert.Equal("fractured", mod.Family);
        Assert.Equal("+30% to Fire Resistance", mod.Text);
        Assert.All(mod.Matches, m => Assert.Equal(30, m.Value));
    }

    [Theory]
    [InlineData("Quality")]
    [InlineData("Quality (Minion Modifiers)")]
    [InlineData("Quality (Life and Mana Modifiers)")]
    public void TradeListingsReadQualityButKeepAlreadyFinalModifierValues(string name)
    {
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            name = "Carrion Loop", baseType = "Pearl Ring", frameType = 2,
            properties = new[] { new { name, values = new object[][] { ["+40%", 1] } } },
            explicitMods = new[] { "Minions have 47% increased Critical Damage Bonus" }
        }));
        var item = ListedItemParser.Parse(json.RootElement);
        Assert.Equal(40, item.Quality);
        Assert.Equal("Minions have 47% increased Critical Damage Bonus", Assert.Single(item.Modifiers).Text);
    }
}
