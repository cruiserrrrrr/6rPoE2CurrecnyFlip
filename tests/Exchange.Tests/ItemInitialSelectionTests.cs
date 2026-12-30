using System.Text.Json;
using Exchange.Infrastructure.Items;

namespace Exchange.Tests;

public sealed class ItemInitialSelectionTests
{
    private static readonly TradeCatalog Catalog = TradeCatalog.Bundled;
    private static ParsedItem Read(string name) => ItemTextParser.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ItemFixtures", name + ".txt")));
    private static string[] SelectedText(ParsedItem item, ItemSelection selection) => selection.Modifiers.Select(i => item.Modifiers[i].Text).Order().ToArray();
    private static string[] Pseudos(params string[] suffixes) => suffixes.Select(s => "pseudo.pseudo_" + s).Order().ToArray();

    [Fact] public void UserGlovesStartWithHybridLifeSkillsAndArmourMitigation()
    {
        var item = Read("gloves"); var selected = ItemInitialSelection.Select(item, Catalog);
        Assert.Equal(new[] { "+2 to Level of all Melee Skills", "+35% of Armour also applies to Elemental Damage" }, SelectedText(item, selected));
        Assert.Equal(Pseudos("total_life"), selected.Pseudos.Order());
        Assert.Equal(172, ItemPseudoStats.Calculate(item).Single(p => p.Id == selected.Pseudos.Single()).Value);
        Assert.Empty(selected.Properties);
    }

    [Fact] public void UserRingUsesCombinedResistancesWithoutRequiringIndividualRolls()
    {
        var item = Read("ring"); var selected = ItemInitialSelection.Select(item, Catalog);
        Assert.Empty(selected.Modifiers);
        Assert.Equal(Pseudos("total_life", "total_elemental_resistance", "total_chaos_resistance"), selected.Pseudos.Order());
        var values = ItemPseudoStats.Calculate(item).Where(p => selected.Pseudos.Contains(p.Id)).ToDictionary(p => p.Id, p => p.Value);
        Assert.Equal(105, values["pseudo.pseudo_total_life"]);
        Assert.Equal(106, values["pseudo.pseudo_total_elemental_resistance"]);
        Assert.Equal(23, values["pseudo.pseudo_total_chaos_resistance"]);
    }

    [Fact] public void UserHelmetKeepsExactFractureAndTotalArmourInsteadOfItsComponents()
    {
        var item = Read("helmet"); var selected = ItemInitialSelection.Select(item, Catalog);
        var fracture = item.Modifiers[Assert.Single(selected.Modifiers)];
        Assert.Equal("+33% of Armour also applies to Elemental Damage", fracture.Text);
        Assert.All(fracture.Matches, m => Assert.StartsWith("fractured.", m.Id));
        Assert.Equal(new[] { "equipment_filters.ar" }, selected.Properties);
        Assert.Equal(Pseudos("total_life", "total_elemental_resistance"), selected.Pseudos.Order());
    }

    [Fact] public void UserWeaponUsesPhysicalDpsAndRetainsBothLinesOfTheFracturedAffix()
    {
        var item = Read("khanda"); var selected = ItemInitialSelection.Select(item, Catalog);
        Assert.Equal(new[] { "equipment_filters.pdps" }, selected.Properties);
        Assert.Empty(selected.Pseudos);
        Assert.Equal(new[] { "+4 to Level of all Melee Skills", "Trigger Blood Pool when your Sand Disks expire", "Your Sand Disks are Vampiric" }, SelectedText(item, selected));
        Assert.Equal(2, selected.Modifiers.Count(i => item.Modifiers[i].Family == "fractured"));
    }

    [Theory]
    [InlineData("shyaba")]
    [InlineData("headhunter")]
    public void UniqueStartsWithIdentityAndAllowsAllOrManualRollSelection(string name)
    {
        var item = Read(name);
        var important = ItemInitialSelection.Select(item, Catalog);
        Assert.Empty(important.Modifiers); Assert.Empty(important.Pseudos); Assert.Empty(important.Properties);
        Assert.Equal(item.Modifiers.Count, ItemInitialSelection.Select(item, Catalog, "all").Modifiers.Count);
        Assert.Empty(ItemInitialSelection.Select(item, Catalog, "manual").Modifiers);
    }

    [Fact] public void FlaskFallbackKeepsUsefulRecoveryAndCharges()
    {
        var item = Read("flask"); var selected = ItemInitialSelection.Select(item, Catalog);
        Assert.Equal(new[] { "25% increased Charges gained", "64% increased Amount Recovered" }, SelectedText(item, selected));
    }

    [Fact] public void ArmourBootsKeepMovementMitigationAndResistsButNotLightRadius()
    {
        var item = ItemTextParser.Parse("""
            Item Class: Boots
            Rarity: Rare
            Test Stride
            Iron Greaves
            --------
            Armour: 250
            --------
            { Prefix Modifier "Speed" (Tier: 1) }
            35% increased Movement Speed
            { Suffix Modifier "Padding" (Tier: 2) }
            +35% of Armour also applies to Elemental Damage
            { Suffix Modifier "Fire" (Tier: 2) }
            +35% to Fire Resistance
            { Suffix Modifier "Cold" (Tier: 2) }
            +35% to Cold Resistance
            { Suffix Modifier "Light" (Tier: 1) }
            25% increased Light Radius
            """);
        var selected = ItemInitialSelection.Select(item, Catalog);
        Assert.Equal(new[] { "+35% of Armour also applies to Elemental Damage", "35% increased Movement Speed" }, SelectedText(item, selected));
        Assert.Equal(Pseudos("total_elemental_resistance"), selected.Pseudos.Order());
        Assert.Empty(selected.Properties);
    }

    [Theory]
    [InlineData(100, 300, "edps")]
    [InlineData(300, 100, "pdps")]
    [InlineData(200, 200, "dps")]
    public void WeaponSelectsOneDamageMeasure(decimal physical, decimal elemental, string expected)
    {
        var item = Read("khanda") with { Properties = [new("equipment_filters", "pdps", "Physical DPS", physical), new("equipment_filters", "edps", "Elemental DPS", elemental), new("equipment_filters", "dps", "DPS", physical + elemental)] };
        Assert.Equal(new[] { "equipment_filters." + expected }, ItemInitialSelection.Select(item, Catalog).Properties);
    }

    [Fact] public void CraftedKeyRollAndFracturedLifeAreNotLostBehindTotals()
    {
        var item = Read("gloves");
        var speed = new ItemModifier("15% increased Attack Speed", "crafted", 10, "suffix", 1, Catalog.Match("15% increased Attack Speed", "crafted"));
        var life = new ItemModifier("+100 to maximum Life", "fractured", 11, "prefix", 1, Catalog.Match("+100 to maximum Life", "fractured"));
        Assert.NotEmpty(speed.Matches); Assert.NotEmpty(life.Matches);
        item = item with { Modifiers = [speed, life] };
        var selected = ItemInitialSelection.Select(item, Catalog);
        Assert.Equal(new[] { 0, 1 }, selected.Modifiers.Order());
        Assert.Contains("pseudo.pseudo_total_life", selected.Pseudos);
    }

    [Fact] public void UnknownModifiersAndFillerAreVisibleButNotInitiallySelected()
    {
        var item = Read("flask");
        var unknown = new ItemModifier("A new unknown effect", "explicit", 3, null, null, []);
        var light = new ItemModifier("25% increased Light Radius", "explicit", 4, "suffix", 1, Catalog.Match("25% increased Light Radius", "explicit"));
        item = item with { Modifiers = [.. item.Modifiers, unknown, light] };
        var selected = ItemInitialSelection.Select(item, Catalog);
        Assert.Equal(2, selected.Modifiers.Count);
        Assert.Equal(4, item.Modifiers.Count);
        Assert.Equal(3, ItemInitialSelection.Select(item, Catalog, "all").Modifiers.Count);
    }

    [Theory]
    [InlineData("shyaba")]
    [InlineData("gloves")]
    [InlineData("helmet")]
    [InlineData("khanda")]
    [InlineData("headhunter")]
    [InlineData("ring")]
    [InlineData("flask")]
    public void SelectedUserFiltersBuildARealTradeQueryWithOnlyLowerBounds(string fixture)
    {
        var item = Read(fixture);
        foreach (var mode in new[] { "important", "all", "manual" })
        {
            var selection = ItemInitialSelection.Select(item, Catalog, mode);
            var stats = selection.Modifiers.Select(i => item.Modifiers[i].Matches[0])
                .Concat(ItemPseudoStats.Calculate(item).Where(s => selection.Pseudos.Contains(s.Id)))
                .Select(s => new TradeStatFilter(s.Id, new(s.Value), s.Option)).ToArray();
            var properties = item.Properties.Where(p => selection.Properties.Contains(p.Group + "." + p.Id)).Select(p => new TradePropertyFilter(p.Group, p.Id, new(p.Value))).ToArray();
            var query = new ItemSearch(Catalog.Leagues[0], item.Rarity == "unique" ? item.Name : null, item.BaseType, item.Rarity, stats, properties, new Dictionary<string, bool>(), "securable");
            using var json = JsonDocument.Parse(TradeQuery.Build(query, Catalog));
            Assert.DoesNotContain("\"max\"", json.RootElement.GetRawText());
            if (mode == "manual") { Assert.Empty(stats); Assert.Empty(properties); }
        }
    }

    [Fact] public void SelectionPreferenceMigratesOldSettingsAndPersistsIndependently()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "price-check.json");
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(path, "{\"Availability\":\"online\"}");
            Assert.Equal(new PriceCheckPreferences("online", "important"), PriceCheckPreferences.Load(path));
            foreach (var mode in new[] { "important", "all", "manual" })
            {
                new PriceCheckPreferences("available", mode).Save(path);
                Assert.Equal(new PriceCheckPreferences("available", mode), PriceCheckPreferences.Load(path));
            }
            File.WriteAllText(path, "{\"Availability\":\"invalid\",\"InitialSelection\":\"manual\"}");
            Assert.Equal(new PriceCheckPreferences("securable", "manual"), PriceCheckPreferences.Load(path));
            File.WriteAllText(path, "{\"Availability\":\"online\",\"InitialSelection\":\"invalid\"}");
            Assert.Equal(new PriceCheckPreferences("online", "important"), PriceCheckPreferences.Load(path));
            Assert.Throws<InvalidDataException>(() => new PriceCheckPreferences("online", "invalid").Save(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
