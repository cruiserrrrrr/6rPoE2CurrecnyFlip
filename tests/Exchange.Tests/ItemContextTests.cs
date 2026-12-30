using System.Text.Json;
using Exchange.Infrastructure;
using Exchange.Infrastructure.Items;

namespace Exchange.Tests;

public sealed class ItemContextTests
{
    [Theory]
    [InlineData("shyaba")]
    [InlineData("gloves")]
    [InlineData("helmet")]
    [InlineData("khanda")]
    [InlineData("headhunter")]
    [InlineData("ring")]
    [InlineData("quality-ring")]
    [InlineData("flask")]
    public void EveryProvidedItemModifierCanBeUsedAsATradeFilter(string name)
    {
        var item = ItemTextParser.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ItemFixtures", name + ".txt")));
        Assert.All(item.Modifiers, modifier => Assert.True(modifier.Matches.Count > 0, name + ": " + modifier.Text));
        if (name == "headhunter")
        {
            var slots = Assert.Single(item.Modifiers.Single(m => m.Text == "Has 2 Charm Slots").Matches);
            Assert.Equal("implicit.stat_1416292992", slots.Id);
            Assert.Equal(2, slots.Value);
        }
    }
    [Theory]
    [InlineData("15% increased Attack Speed", "Two Hand Maces", "210067635", "681332047")]
    [InlineData("20% increased Critical Hit Chance", "Two Hand Maces", "2375316951", "587431675")]
    [InlineData("10 to all Attributes", "Two Hand Maces", "2897413282", "1379411836")]
    [InlineData("100 to Accuracy Rating", "Two Hand Maces", "691932474", "803737631")]
    [InlineData("100 to Armour", "Helmets", "3484657501", "809229260")]
    [InlineData("100% increased Armour", "Boots", "1062208444", "2866361420")]
    [InlineData("100 to Evasion Rating", "Gloves", "53045048", "2144192055")]
    [InlineData("100% increased Evasion Rating", "Body Armours", "124859000", "2106365538")]
    [InlineData("100 to maximum Energy Shield", "Foci", "4052037485", "3489782002")]
    [InlineData("20% increased Block chance", "Shields", "2481353198", "4147897060")]
    [InlineData("20% increased Spirit", "Sceptres", "3984865854", "1416406066")]
    public void SameTextResolvesAccordingToEquipment(string text, string itemClass, string localId, string globalId)
    {
        var matches = TradeCatalog.Bundled.Match(text, "explicit");
        Assert.True(matches.Count > 1);
        var equipment = ItemStatContext.Resolve(matches, itemClass, [new("equipment_filters", "aps", "APS", 1), new("equipment_filters", "block", "Block", 20)]);
        var ring = ItemStatContext.Resolve(matches, "Rings", []);
        Assert.Equal("explicit.stat_" + localId, Assert.Single(equipment).Id);
        Assert.Equal("explicit.stat_" + globalId, Assert.Single(ring).Id);
    }
    [Fact] public void UserWeaponSpeedAndHelmetArmourHaveOneAutomaticMatch()
    {
        ParsedItem Read(string name) => ItemTextParser.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ItemFixtures", name + ".txt")));
        Assert.Equal("explicit.stat_210067635", Assert.Single(Read("shyaba").Modifiers.Single(m => m.Text == "50% increased Attack Speed").Matches).Id);
        Assert.Equal("explicit.stat_1062208444", Assert.Single(Read("helmet").Modifiers.Single(m => m.Text == "100% increased Armour").Matches).Id);
        Assert.Equal("explicit.stat_4015621042", Assert.Single(TradeCatalog.Bundled.Match("50% increased Energy Shield", "explicit")).Id);
        Assert.Equal("explicit.stat_2482852589", Assert.Single(TradeCatalog.Bundled.Match("50% increased maximum Energy Shield", "explicit")).Id);
        Assert.Equal("explicit.stat_1177404658", Assert.Single(TradeCatalog.Bundled.Match("50% increased Global Armour, Evasion and Energy Shield", "explicit")).Id);
    }
    [Fact] public void EquivalentCatalogEncodingsRequireAnyAliasAndAllOtherSelectedMods()
    {
        var aliases = TradeCatalog.Bundled.Match("10 to all Attributes", "explicit"); Assert.True(aliases.Count > 1);
        var stats = new TradeStatFilter(aliases[0].Id, new(8,12), Alternatives: aliases.Skip(1).Select(a => new TradeStatFilter(a.Id,new(8,12))).ToArray());
        var query = new ItemSearch(TradeCatalog.Bundled.Leagues[0],null,"Sapphire Ring",null,[stats,new("pseudo.pseudo_total_life",new(100))],[],new Dictionary<string,bool>(),"securable");
        using var json = JsonDocument.Parse(TradeQuery.Build(query,TradeCatalog.Bundled));
        var groups = json.RootElement.GetProperty("query").GetProperty("stats");
        Assert.Equal("and", groups[0].GetProperty("type").GetString());
        Assert.Equal("pseudo.pseudo_total_life",groups[0].GetProperty("filters")[0].GetProperty("id").GetString());
        Assert.Equal("count", groups[1].GetProperty("type").GetString());
        Assert.Equal(1,groups[1].GetProperty("value").GetProperty("min").GetInt32());
        Assert.Equal(aliases.Count,groups[1].GetProperty("filters").GetArrayLength());
        using var unfiltered = JsonDocument.Parse(TradeQuery.Build(query with { BaseType=null, Rarity=null, Stats=[] },TradeCatalog.Bundled));
        Assert.False(unfiltered.RootElement.GetProperty("query").TryGetProperty("type",out _));
        Assert.False(unfiltered.RootElement.GetProperty("query").GetProperty("filters").TryGetProperty("type_filters",out _));
    }
    [Fact] public void ListingPreviewUsesFetchedStatsAndDamageIncludingElements()
    {
        using var json=JsonDocument.Parse("""
        {"name":"Greentusk","baseType":"Sanctuary Sword","frameType":3,"ilvl":80,"sockets":[{},{}],"corrupted":true,
         "requirements":[{"name":"Level","values":[["10",0]]},{"name":"Str","values":[["11",0]]}],
         "properties":[{"name":"Quality","values":[["+20%",1]]},{"name":"Physical Damage","values":[["20-40",1]]},{"name":"Elemental Damage","values":[["3-7",4],["2-8",5]]},{"name":"Attacks per Second","values":[["1.5",1]]}],
         "implicitMods":["Attacks with this Weapon have 20% chance to inflict [Exposure]"],"explicitMods":[{"description":"12% increased [AttackSpeed|Attack Speed]"}],"fracturedMods":["19 to Dexterity"]}
        """);
        var item=ListedItemParser.Parse(json.RootElement);
        Assert.Equal("Unique",item.Rarity); Assert.Equal(10,item.RequiredLevel); Assert.Equal(20,item.Quality); Assert.Equal(60,item.Dps); Assert.Equal(2,item.Sockets);
        Assert.Contains(item.Modifiers,m=>m.Kind=="explicitMods"&&m.Text=="12% increased Attack Speed");
        Assert.Contains(item.Modifiers,m=>m.Kind=="fracturedMods"); Assert.Contains("Corrupted",item.Flags);
        Assert.Contains("Str: 11",ListedItemParser.Details(item));
    }
    [Fact] public void InstantBuyoutDefaultAndPreferenceSurviveRestart()
    {
        var directory=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")); var path=Path.Combine(directory,"price-check.json");
        try
        {
            Assert.Equal("securable",PriceCheckPreferences.Load(path).Availability);
            new PriceCheckPreferences("online").Save(path); Assert.Equal("online",PriceCheckPreferences.Load(path).Availability);
            File.WriteAllText(path,"{\"Availability\":\"invalid\"}"); Assert.Equal("securable",PriceCheckPreferences.Load(path).Availability);
        }
        finally { if(Directory.Exists(directory)) Directory.Delete(directory,true); }
    }
    [Fact] public void CurrencyIconsResolveTradeIdentifiersAsWellAsDisplayNames()
    {
        foreach(var asset in CurrencyAssets.All.Where(a=>!string.IsNullOrEmpty(a.TradeId)).GroupBy(a=>a.TradeId).Where(g=>g.Select(a=>a.Icon).Distinct().Count()==1).Select(g=>g.First()))
            Assert.Equal(asset.Icon,CurrencyAssets.Find(asset.TradeId)?.Icon);
        Assert.Equal(CurrencyAssets.Find("Mirror of Kalandra")?.Icon,CurrencyAssets.Find("mirror")?.Icon);
        Assert.Null(CurrencyAssets.Find("not-a-currency"));
    }
}
