using System.Text.Json;
using Exchange.Core;

namespace Exchange.Infrastructure;

public sealed record CurrencyAsset(string Name, string TradeId, string[] Metadata, string Icon);

// Identity mapping is offline and independent of executable quotes and gold tariffs.
public static class CurrencyAssets
{
    private sealed record Catalog(CurrencyAsset[] Items);
    public static IReadOnlyList<CurrencyAsset> All { get; } = Load();
    private static readonly Dictionary<string, CurrencyAsset> ByName = All.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, CurrencyAsset> ByMetadata = All.SelectMany(a => a.Metadata.Select(m => (m, a)))
        .GroupBy(x => x.m, StringComparer.Ordinal).Where(g => g.Select(x => x.a.Name).Distinct().Count() == 1)
        .ToDictionary(g => g.Key, g => g.First().a, StringComparer.Ordinal);

    private static readonly Dictionary<string, CurrencyAsset> ByTradeId = All.Where(a => !string.IsNullOrWhiteSpace(a.TradeId))
        .GroupBy(a => a.TradeId, StringComparer.OrdinalIgnoreCase).Where(g => g.Select(a => a.Icon).Distinct().Count() == 1)
        .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
    public static CurrencyAsset? Find(string name) => ByName.GetValueOrDefault(name) ?? ByTradeId.GetValueOrDefault(name);
    public static Currency? Resolve(string metadata, IReadOnlyList<Currency>? currencies = null)
    {
        if (!ByMetadata.TryGetValue(metadata, out var item)) return null;
        var matches = currencies?.Where(c => c.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
        // Never join two ambiguous user currencies into one graph vertex.
        if (matches is { Length: > 1 }) return null;
        return matches is { Length: 1 } ? matches[0] : CurrencyCatalog.FromRecognizedName(item.Name);
    }

    private static CurrencyAsset[] Load()
    {
        using var stream = typeof(CurrencyAssets).Assembly.GetManifestResourceStream("currency-assets.json")!;
        return JsonSerializer.Deserialize<Catalog>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!.Items;
    }
}
