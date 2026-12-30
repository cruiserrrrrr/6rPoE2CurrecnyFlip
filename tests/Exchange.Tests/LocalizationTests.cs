using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.Json;
using System.Text.RegularExpressions;
using Exchange.Core;
using Exchange.Core.Localization;
using Exchange.Infrastructure;
using Exchange.Infrastructure.Items;

namespace Exchange.Tests;

[CollectionDefinition("Localization", DisableParallelization = true)]
public class LocalizationCollection;

[Collection("Localization")]
public sealed class LocalizationTests : IDisposable
{
    public void Dispose() => L10n.SetLanguage("en");

    [Theory]
    [InlineData("Shell")]
    [InlineData("Price")]
    [InlineData("Engine")]
    public void TranslationsHaveIdenticalKeysAndFormatArguments(string group)
    {
        var manager = new ResourceManager("Exchange.Core.Localization." + group, typeof(L10n).Assembly);
        Dictionary<string, string> Read(CultureInfo culture) => manager.GetResourceSet(culture, true, false)!
            .Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);
        var en = Read(CultureInfo.InvariantCulture);
        var ru = Read(CultureInfo.GetCultureInfo("ru"));
        Assert.NotEmpty(en); Assert.Equal(en.Keys.Order(), ru.Keys.Order());
        foreach (var (key, value) in en)
        {
            Assert.False(Regex.IsMatch(value, "[А-Яа-яЁё]"), key + " contains Russian text in English resources");
            Assert.False(string.IsNullOrWhiteSpace(ru[key]));
            string[] Arguments(string format) => Regex.Matches(format, @"\{(\d+)(?::[^}]+)?\}").Select(m => m.Groups[1].Value).Order().ToArray();
            Assert.Equal(Arguments(value), Arguments(ru[key]));
        }
    }

    [Fact]
    public void EnglishIsTheFallbackAndLanguageDoesNotChangeNumericCulture()
    {
        var current = CultureInfo.CurrentCulture;
        L10n.SetLanguage("ru");
        Assert.Equal("Бюджет", L10n.Get("Shell.Budget"));
        Assert.Same(current, CultureInfo.CurrentCulture);
        L10n.SetLanguage("unsupported");
        Assert.Equal("en", L10n.Language);
        Assert.Equal("Budget", L10n.Get("Shell.Budget"));
        Assert.Same(current, CultureInfo.CurrentCulture);
    }

    [Fact]
    public void ExistingNoticesAndErrorsTranslateWithoutLosingTheirIdentity()
    {
        L10n.SetLanguage("en");
        var message = new LocalizedMessage("Engine.BudgetNeeded", 2962L, "Divine Orb", 100L);
        var error = Assert.Throws<FormatException>(() => CurrencyCatalog.ReadPair("chaos", "Chaos Orb"));
        var first = message.Text;
        Assert.Contains("budget", first);
        Assert.Contains("different", LocalizedError.Message(error));
        L10n.SetLanguage("ru");
        Assert.Contains("бюджет", message.Text);
        Assert.Contains("разными", LocalizedError.Message(error));
        Assert.Equal("Engine.BudgetNeeded", message.Key);
        Assert.Equal(message, new LocalizedMessage("Engine.BudgetNeeded", 2962L, "Divine Orb", 100L));
    }

    [Fact]
    public void ParserAndTradeQueryAreIdenticalInBothLanguages()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ItemFixtures", "khanda.txt"));
        string? parsedBefore = null, queryBefore = null;
        foreach (var language in new[] { "en", "ru" })
        {
            L10n.SetLanguage(language);
            var item = ItemTextParser.Parse(source);
            var catalog = TradeCatalog.Bundled;
            var search = new ItemSearch(catalog.Leagues[0], null, item.BaseType, item.Rarity,
                item.Modifiers.SelectMany(m => m.Matches.Take(1)).Select(m => new TradeStatFilter(m.Id, new(m.Value), m.Option)).ToArray(),
                item.Properties.Where(p => p.Id is "pdps" or "aps").Select(p => new TradePropertyFilter(p.Group,p.Id,new(p.Value))).ToArray(),item.Flags);
            var parsed = JsonSerializer.Serialize(new { item.ItemClass, item.Rarity, item.BaseType, item.Properties,
                Mods = item.Modifiers.Select(m => new { m.Text, m.Family, m.Group, Matches = m.Matches.Select(x => new { x.Id, x.Text, x.Value }) }), item.Flags });
            var query = TradeQuery.Build(search, catalog);
            if (parsedBefore is not null) { Assert.Equal(parsedBefore, parsed); Assert.Equal(queryBefore, query); }
            parsedBefore = parsed; queryBefore = query;
        }
    }

    [Fact]
    public void CurrencyBookAndRouteCalculationAreIndependentOfLanguage()
    {
        var now = DateTimeOffset.UtcNow;
        string? before = null;
        foreach (var language in new[] { "en", "ru" })
        {
            L10n.SetLanguage(language);
            var book = BookTextParser.Parse("Available Trades\n1:2988 1\nCompeting Trades\n1:2962 2962", "divine", "mirror", "Test", now) with { Id = "fixed" };
            var data = new WorkspaceDocument(1,"Test",[new("divine","Divine Orb",800),new("mirror","Mirror of Kalandra",null)],[book]);
            var report = new RouteSearch().Find(data,new() { Mode=ExecutionMode.Passive },now);
            Assert.Contains(report.Routes, r => r.Profit == 26 && r.Legs[0].From == "divine");
            var serialized = JsonSerializer.Serialize(report.Routes);
            if (before is not null) Assert.Equal(before, serialized);
            before=serialized;
        }
    }
}
