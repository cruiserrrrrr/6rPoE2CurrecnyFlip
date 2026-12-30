using Exchange.Core.Localization;
namespace Exchange.Infrastructure.Items;

public sealed record ItemProperty(string Group, string Id, string Label, decimal Value);
public sealed record StatMatch(string Id, string Text, string Family, decimal? Value, string? Option = null, LocalizedMessage? HintMessage = null)
{
    public string? Hint => HintMessage?.Text;
}
public sealed record ItemModifier(string Text, string Family, int Group, string? Affix, int? Tier, IReadOnlyList<StatMatch> Matches)
{
    public bool IsCrafted { get; init; } = Family == "crafted";
}
public sealed record ParsedItem(string Raw, string ItemClass, string Rarity, string Name, string BaseType,
    IReadOnlyList<ItemProperty> Properties, IReadOnlyList<ItemModifier> Modifiers,
    IReadOnlyDictionary<string, bool> Flags, IReadOnlyList<string> OtherLines);
public sealed record TradeOption(string Id, string Text);
public sealed record TradeStat(string Id, string Text, string Family, IReadOnlyList<TradeOption> Options);
public sealed record TradeBase(string Type, string? Name, string Group);
public sealed record TradeRange(decimal? Min = null, decimal? Max = null);
public sealed record TradeStatFilter(string Id, TradeRange Range, string? Option = null, IReadOnlyList<TradeStatFilter>? Alternatives = null);
public sealed record TradePropertyFilter(string Group, string Id, TradeRange Range);
public sealed record ItemSearch(string League, string? Name, string? BaseType, string? Rarity,
    IReadOnlyList<TradeStatFilter> Stats, IReadOnlyList<TradePropertyFilter> Properties,
    IReadOnlyDictionary<string, bool> Flags, string Status = "available", string? Currency = null, string? Indexed = null, string? Category = null);
public sealed record TradeListing(string Id, string Name, string BaseType, decimal Price, string Currency,
    string Seller, DateTimeOffset? Indexed, int? ItemLevel, string Details, ListedItem? Item = null);
public sealed record PriceSummary(string Currency, int Sellers, decimal? Median, decimal Minimum, decimal Maximum);
public sealed record TradeSearchResult(string Id, string League, int Total, IReadOnlyList<TradeListing> Listings,
    IReadOnlyList<PriceSummary> Prices, DateTimeOffset RetrievedAt)
{
    public Uri Url => new($"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(League)}/{Uri.EscapeDataString(Id)}");
}

public sealed record ListedItem(string Name, string BaseType, string Rarity, int? ItemLevel, int? RequiredLevel,
    decimal? Quality, decimal? Dps, int? Sockets, IReadOnlyList<ListedItemLine> Properties,
    IReadOnlyList<ListedItemLine> Modifiers, IReadOnlyList<string> Flags);
public sealed record ListedItemLine(string Text, string Kind);
