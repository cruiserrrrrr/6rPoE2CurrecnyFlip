using System.Text.Json;

namespace Exchange.Infrastructure;

// Offline item names only. This vocabulary neither supplies market prices nor
// changes IDs/tariffs. Unknown future items can still be confirmed by two reads.
internal static class CurrencyNameVocabulary
{
    private static readonly string[] Names = Load();
    private static readonly Dictionary<string, string[]> Groups = Names.GroupBy(Key)
        .ToDictionary(g => g.Key, g => g.ToArray());

    public static string Canonicalize(string name)
    {
        var exact = Names.FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        if (!Groups.TryGetValue(Key(name), out var candidates)) return name;
        return candidates.Length == 1 ? candidates[0] : "";
    }

    private static string Key(string name) => string.Concat(name
        .Where(c => !char.IsWhiteSpace(c) && c is not '\'' and not '’' and not '‘')
        .Select(c => char.ToLowerInvariant(c) is 'l' ? 'i' : char.ToLowerInvariant(c)));

    private static string[] Load()
    {
        using var stream = typeof(CurrencyNameVocabulary).Assembly.GetManifestResourceStream("currency-names.json")
            ?? throw new InvalidDataException("Missing offline currency vocabulary.");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.GetProperty("names").EnumerateArray().Select(e => e.GetString()!)
            .Concat(CurrencyAssets.All.Select(a => a.Name)).Distinct(StringComparer.Ordinal).ToArray();
    }
}
