using System.Text.Json;
using Exchange.Infrastructure.Items;

namespace Exchange.Tests;

public sealed class ItemTests
{
    private static ParsedItem Read(string name) => ItemTextParser.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ItemFixtures", name + ".txt")));
    [Theory]
    [InlineData("shyaba", "Shyaba", "Temple Maul", 6)]
    [InlineData("gloves", "Woe Hand", "Steelmail Gauntlets", 8)]
    [InlineData("helmet", "Oblivion Glance", "Masked Greathelm", 7)]
    [InlineData("khanda", "Honour Thirst", "Khanda", 10)]
    [InlineData("headhunter", "Headhunter", "Heavy Belt", 6)]
    [InlineData("ring", "Phoenix Grasp", "Sapphire Ring", 7)]
    [InlineData("quality-ring", "Carrion Loop", "Pearl Ring", 7)]
    [InlineData("flask", "Substantial Transcendent Life Flask of the Constant", "Transcendent Life Flask", 2)]
    public void ReadsAllUserItems(string fixture, string name, string type, int modifiers)
    {
        var item = Read(fixture);
        Assert.Equal(name, item.Name); Assert.Equal(type, item.BaseType); Assert.Equal(modifiers, item.Modifiers.Count);
        Assert.All(item.Modifiers, m => Assert.DoesNotContain("Unscalable Value", m.Text));
    }
    [Fact] public void RollsAreNotConfusedWithTiersRangesOrLiteralConstants()
    {
        var shyaba = Read("shyaba");
        var damage = Assert.Single(shyaba.Modifiers, m => m.Text.Contains("115%"));
        Assert.Contains(damage.Matches, m => m.Value == 115);
        Assert.Equal(3, shyaba.Properties.Single(p => p.Id == "total_augment_sockets").Value);
        var headhunter = Read("headhunter");
        var staticMod = Assert.Single(headhunter.Modifiers, m => m.Text.Contains("60 seconds"));
        Assert.All(staticMod.Matches, m => Assert.Null(m.Value));
        Assert.Empty(TradeCatalog.Bundled.Match("When you kill a Rare monster, you gain its Modifiers for 61 seconds", "explicit"));
    }
    [Fact] public void PreservesFamiliesHybridGroupsAndDamageRanges()
    {
        var item = Read("gloves");
        var hybrid = item.Modifiers.Where(m => m.Family == "desecrated").ToArray();
        Assert.Equal(2, hybrid.Length); Assert.Equal(hybrid[0].Group, hybrid[1].Group);
        Assert.Contains(item.Modifiers.First().Matches, m => m.Family == "rune");
        Assert.Contains(item.Modifiers.Single(m => m.Text.StartsWith("Adds")).Matches, m => m.Value == 20.5m);
        var pseudo = ItemPseudoStats.Calculate(item);
        Assert.Contains(pseudo, p => p.Id == "pseudo.pseudo_total_life" && p.Value == 172);
        Assert.Contains(pseudo, p => p.Id == "pseudo.pseudo_number_of_affix_mods" && p.Value == 6);
    }
    [Fact] public void PseudoResistancesIncludeImplicitAndAllElementsOnceEach()
    {
        var p = ItemPseudoStats.Calculate(Read("ring")).ToDictionary(s => s.Id, s => s.Value);
        Assert.Equal(40m, p["pseudo.pseudo_total_cold_resistance"]);
        Assert.Equal(16m, p["pseudo.pseudo_total_fire_resistance"]);
        Assert.Equal(50m, p["pseudo.pseudo_total_lightning_resistance"]);
        Assert.Equal(106m, p["pseudo.pseudo_total_elemental_resistance"]);
        Assert.Equal(129m, p["pseudo.pseudo_total_resistance"]);
        Assert.Equal(105m, p["pseudo.pseudo_total_life"]);
    }
    [Fact] public void ReductionSignIsMappedToTradeTemplate()
    {
        var value = Assert.Single(TradeCatalog.Bundled.Match("1% reduced Experience gained per 5 Player levels", "explicit"));
        Assert.Equal(-1m, value.Value); Assert.Equal("explicit.stat_1465017524", value.Id);
    }
    [Fact] public void QueryUsesRealFilterGroupsAndNoRareRandomName()
    {
        var catalog = TradeCatalog.Bundled;
        var query = new ItemSearch(catalog.Leagues[0], null, "Sapphire Ring", "rare",
            [new("pseudo.pseudo_total_elemental_resistance", new(106))],
            [new("type_filters", "quality", new(20)), new("equipment_filters", "total_augment_sockets", new(2, 2))], new Dictionary<string, bool> { ["corrupted"] = false });
        using var json = JsonDocument.Parse(TradeQuery.Build(query, catalog));
        var q = json.RootElement.GetProperty("query");
        Assert.False(q.TryGetProperty("name", out _));
        Assert.Equal(2, q.GetProperty("filters").GetProperty("equipment_filters").GetProperty("filters").GetProperty("total_augment_sockets").GetProperty("min").GetInt32());
        Assert.Equal("false", q.GetProperty("filters").GetProperty("misc_filters").GetProperty("filters").GetProperty("corrupted").GetProperty("option").GetString());
        Assert.Throws<InvalidDataException>(() => TradeQuery.Build(query with { Name = "Phoenix Grasp" }, catalog));
        Assert.Throws<InvalidDataException>(() => TradeQuery.Build(query with { Properties = [new("type_filters", "quality", new(30, 20))] }, catalog));
    }
    [Fact] public void ListingSummaryNeverMixesCurrenciesOrCountsOneSellerTwice()
    {
        TradeListing Listing(string account, decimal amount, string currency = "divine") => new(account + amount, "", "", amount, currency, account, null, null, "");
        var result = TradeQuery.Summarize([Listing("a", 2), Listing("a", 100), Listing("b", 3), Listing("c", 4), Listing("d", 50, "chaos")]);
        Assert.Equal(3m, result.Single(r => r.Currency == "divine").Median);
        Assert.Null(result.Single(r => r.Currency == "chaos").Median);
    }
}
