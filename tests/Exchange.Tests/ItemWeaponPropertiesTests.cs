using Exchange.Infrastructure.Items;

namespace Exchange.Tests;

public sealed class ItemWeaponPropertiesTests
{
    private static string Text(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ItemFixtures", name + ".txt"));
    private static decimal Value(ParsedItem item, string id) => item.Properties.Single(p => p.Id == id).Value;

    [Fact] public void UserKhandaIncludesAllFiveWeaponPropertiesFromFinalDamage()
    {
        var item = ItemTextParser.Parse(Text("khanda"));
        Assert.Equal(679.2m, Value(item, "dps"));
        Assert.Equal(592.8m, Value(item, "pdps"));
        Assert.Equal(86.4m, Value(item, "edps"));
        Assert.Equal(5, Value(item, "crit"));
        Assert.Equal(1.2m, Value(item, "aps"));
        // The displayed ranges already include 152% physical damage and the rune.
        Assert.Equal(Value(item, "dps"), Value(item, "pdps") + Value(item, "edps"));
    }

    [Fact] public void PurePhysicalWeaponStillShowsZeroElementalDps()
    {
        var item = ItemTextParser.Parse(Text("shyaba"));
        Assert.Equal(189.9m, Value(item, "dps"));
        Assert.Equal(189.9m, Value(item, "pdps"));
        Assert.Equal(0, Value(item, "edps"));
        Assert.Equal(1.8m, Value(item, "aps"));
    }

    [Theory]
    [InlineData("Elemental Damage: 10-20 (fire), 20-30 (cold), 30-40 (lightning)")]
    [InlineData("Fire Damage: 10-20 (fire)\nCold Damage: 20-30 (cold)\nLightning Damage: 30-40 (lightning)")]
    public void EveryElementalRangeContributesExactlyOnce(string damage)
    {
        var text = Text("khanda").Replace("Fire Damage: 57-87 (fire)", damage);
        var item = ItemTextParser.Parse(text);
        Assert.Equal(90m, Value(item, "edps"));
        Assert.Equal(682.8m, Value(item, "dps"));
        Assert.Equal(592.8m, Value(item, "pdps"));
    }

    [Fact] public void ChaosDamageIsPartOfTotalButNotElementalDamage()
    {
        var text = Text("khanda").Replace("Fire Damage: 57-87 (fire)", "Chaos Damage: 1000-2000 (chaos)");
        var item = ItemTextParser.Parse(text);
        Assert.Equal(2392.8m, Value(item, "dps"));
        Assert.Equal(592.8m, Value(item, "pdps"));
        Assert.Equal(0, Value(item, "edps"));
        Assert.Equal(new[] { "equipment_filters.dps" }, ItemInitialSelection.Select(item, TradeCatalog.Bundled).Properties);
    }

    [Fact] public void MissingAttackSpeedDoesNotCreateInventedDps()
    {
        var item = ItemTextParser.Parse(Text("khanda").Replace("Attacks per Second: 1.20", ""));
        Assert.DoesNotContain(item.Properties, p => p.Id is "dps" or "pdps" or "edps" or "aps");
    }
}
