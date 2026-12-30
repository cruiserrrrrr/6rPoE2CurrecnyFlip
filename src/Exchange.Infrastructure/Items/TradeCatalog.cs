using Exchange.Core.Localization;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Exchange.Infrastructure.Items;

public sealed class TradeCatalog
{
    private static readonly Lazy<TradeCatalog> bundled = new(() =>
    {
        using var resource = typeof(TradeCatalog).Assembly.GetManifestResourceStream("trade-catalog.json.gz")!;
        using var unzip = new GZipStream(resource, CompressionMode.Decompress);
        using var json = JsonDocument.Parse(unzip);
        return new(json.RootElement);
    });
    public static TradeCatalog Bundled => bundled.Value;
    public IReadOnlyList<TradeStat> Stats { get; }
    public IReadOnlyList<TradeBase> Items { get; }
    public IReadOnlyList<string> Leagues { get; }
    public IReadOnlyDictionary<string, IReadOnlyList<TradeOption>> Options { get; }
    public IReadOnlySet<string> PropertyKeys { get; }
    private readonly Dictionary<string, List<Matcher>> matches = new(StringComparer.Ordinal);
    private sealed record Matcher(TradeStat Stat, Lazy<Regex> Pattern, string? Option, string Display, bool Range);

    public TradeCatalog(JsonElement root)
    {
        var stats = new List<TradeStat>(); var items = new List<TradeBase>();
        foreach (var group in root.GetProperty("stats").EnumerateArray())
        foreach (var entry in group.GetProperty("entries").EnumerateArray())
        {
            var stat = new TradeStat(entry.GetProperty("id").GetString()!, entry.GetProperty("text").GetString()!, group.GetProperty("id").GetString()!, ReadOptions(entry));
            if (!Regex.IsMatch(stat.Id, @"^[a-z_]+\.[a-zA-Z0-9_]+(?:\|[0-9]+)?$")) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.TradeStatInvalid", stat.Id);
            stats.Add(stat);
            if (stat.Family == "pseudo") continue;
            if (stat.Options.Count > 0)
            {
                foreach (var option in stat.Options)
                    Add(stat, stat.Text.Replace("#", option.Text, StringComparison.Ordinal), option.Id);
            }
            else Add(stat, stat.Text, null);
        }
        foreach (var group in root.GetProperty("items").EnumerateArray())
        foreach (var entry in group.GetProperty("entries").EnumerateArray())
            items.Add(new(entry.GetProperty("type").GetString()!, entry.TryGetProperty("name", out var name) ? name.GetString() : null, group.GetProperty("id").GetString()!));
        Stats = stats; Items = items;
        Leagues = root.GetProperty("leagues").EnumerateArray().Where(e => e.GetProperty("realm").GetString() == "poe2").Select(e => e.GetProperty("id").GetString()!).ToArray();
        var options = new Dictionary<string, IReadOnlyList<TradeOption>>(); var keys = new HashSet<string>();
        foreach (var group in root.GetProperty("filters").EnumerateArray())
        foreach (var filter in group.GetProperty("filters").EnumerateArray())
        {
            var key = group.GetProperty("id").GetString() + "." + filter.GetProperty("id").GetString();
            keys.Add(key); options[key] = ReadOptions(filter);
        }
        Options = options; PropertyKeys = keys;
        if (Stats.Count < 100 || Items.Count < 100 || Leagues.Count == 0) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.TradeCatalogIncomplete");
    }

    private static IReadOnlyList<TradeOption> ReadOptions(JsonElement entry) => entry.TryGetProperty("option", out var option) && option.TryGetProperty("options", out var values)
        ? values.EnumerateArray().Where(v => v.GetProperty("id").ValueKind != JsonValueKind.Null)
            .Select(v => new TradeOption(v.GetProperty("id").ToString(), v.GetProperty("text").GetString()!)).ToArray() : [];

    private void Add(TradeStat stat, string text, string? option)
    {
        var template = Normalize(text.Replace(" (Local)", "", StringComparison.Ordinal));
        var pattern = "^" + Regex.Escape(template).Replace(@"\#", "([+-]?[0-9]+(?:[.,][0-9]+)?)").Replace("#", "([+-]?[0-9]+(?:[.,][0-9]+)?)") + "$";
        var key = Skeleton(template);
        if (!matches.TryGetValue(key, out var list)) matches[key] = list = [];
        list.Add(new(stat, new Lazy<Regex>(() => new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(50))), option, text,
            template.StartsWith("Adds # to # ", StringComparison.OrdinalIgnoreCase)));
    }

    public IReadOnlyList<StatMatch> Match(string text, string family)
    {
        var normalized = Normalize(text);
        // The catalogue uses the singular even when the copied item has 2+ slots.
        // Keep the original display text; only canonicalize the matching input.
        normalized = Regex.Replace(normalized, @"\bCharm Slots\b", "Charm Slot", RegexOptions.IgnoreCase);
        var result = MatchCore(normalized, family, 1);
        if (result.Count > 0) return result;
        // The website encodes reduced rolls as negative increased rolls (and less as negative more).
        foreach (var (from, to) in new[] { (" reduced ", " increased "), (" less ", " more ") })
            if (normalized.Contains(from, StringComparison.OrdinalIgnoreCase))
            {
                result = MatchCore(Regex.Replace(normalized, Regex.Escape(from), to, RegexOptions.IgnoreCase), family, -1);
                if (result.Count > 0) return result;
            }
        return [];
    }

    private IReadOnlyList<StatMatch> MatchCore(string text, string family, decimal sign)
    {
        if (!matches.TryGetValue(Skeleton(text), out var candidates)) return [];
        var result = new List<StatMatch>();
        foreach (var candidate in candidates.Where(c => c.Stat.Family == family))
        {
            var match = candidate.Pattern.Value.Match(text);
            if (!match.Success) continue;
            var numbers = match.Groups.Cast<Group>().Skip(1).Select(g => decimal.Parse(g.Value.Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)).ToArray();
            decimal? value = numbers.Length == 1 ? numbers[0] * sign : candidate.Range && numbers.Length == 2 ? numbers.Average() : null;
            result.Add(new(candidate.Stat.Id, candidate.Display, family, value, candidate.Option,
                numbers.Length > 1 ? new LocalizedMessage(candidate.Range ? "Engine.AverageDamageHint" : "Engine.MultiValueHint") : null));
        }
        return result.DistinctBy(m => (m.Id, m.Option)).ToArray();
    }

    internal string ApplyModifierMagnitude(string text, string family, decimal increase)
    {
        var normalized = Normalize(text);
        if (increase == 0) return normalized;
        var candidates = Match(text, family);
        if (candidates.Count == 0) return normalized;
        const string numberPattern = @"[+-]?\d+(?:[.,]\d+)?";
        bool[] VariableNumbers(StatMatch candidate) => Regex.Matches(Normalize(candidate.Text), "#|" + numberPattern)
            .Select(m => m.Value == "#").ToArray();
        var variables = VariableNumbers(candidates[0]);
        // Catalogue placeholders distinguish rolls from literal numbers such as
        // "per 5 Player levels". Ambiguous templates must not change constants.
        if (variables.Length != Regex.Matches(normalized, numberPattern).Count ||
            candidates.Skip(1).Any(c => !VariableNumbers(c).SequenceEqual(variables))) return normalized;
        var index = 0;
        var rollPattern = "(?<value>" + numberPattern + @")(?:\([+-]?\d+(?:\.\d+)?(?:-[+-]?\d+(?:\.\d+)?)?\))?";
        return string.Join('\n', text.Split('\n').Select(line =>
        {
            var unscalable = line.Contains("Unscalable Value", StringComparison.OrdinalIgnoreCase);
            return Regex.Replace(Normalize(line, removeRollRanges: false), rollPattern, match =>
            {
                var variable = variables[index++];
                var source = match.Groups["value"].Value.Replace(',', '.');
                if (!variable || unscalable) return source;
                var value = decimal.Parse(source, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
                // Fractional stats use hundredths even when the copied roll has
                // trailing zeroes omitted. Ranges also identify a fractional roll
                // whose current value happens to be an integer.
                var precision = Regex.Matches(match.Value, @"[.,](\d+)").Select(m => m.Groups[1].Length).DefaultIfEmpty(0).Max();
                if (precision > 0) precision = Math.Min(28, Math.Max(2, precision));
                var scaled = decimal.Round(value * (1 + increase / 100m), precision, MidpointRounding.ToZero);
                return (source.StartsWith('+') && scaled >= 0 ? "+" : "") + PriceDisplay.Full(scaled);
            });
        }));
    }

    public string? ResolveBase(string text, string rarity)
    {
        var exact = Items.Where(i => i.Type.Equals(text, StringComparison.OrdinalIgnoreCase)).Select(i => i.Type).Distinct().ToArray();
        if (exact.Length == 1) return exact[0];
        if (rarity != "magic") return null;
        var found = Items.Where(i => i.Name is null && Regex.IsMatch(text, @"(?<!\p{L})" + Regex.Escape(i.Type) + @"(?!\p{L})", RegexOptions.IgnoreCase))
            .Select(i => i.Type).Distinct().OrderByDescending(t => t.Length).ToArray();
        return found.Length > 0 && (found.Length == 1 || found[0].Length > found[1].Length) ? found[0] : null;
    }

    public static string Normalize(string text) => Normalize(text, removeRollRanges: true);

    private static string Normalize(string text, bool removeRollRanges)
    {
        text = Regex.Replace(text, @"\[([^\]|]+)\|([^\]]+)\]", "$2");
        text = Regex.Replace(text, @"\[([^\]]+)\]", "$1");
        if (removeRollRanges) text = Regex.Replace(text, @"(?<=\d)\([+-]?\d+(?:\.\d+)?(?:-[+-]?\d+(?:\.\d+)?)?\)", "");
        text = Regex.Replace(text, @"\s*—\s*Unscalable Value", "", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\s*\((?:implicit|enchant|rune|augment|crafted|fractured|desecrated|augmented)\)", "", RegexOptions.IgnoreCase);
        return Regex.Replace(text.Replace('−', '-'), @"\s+", " ").Trim();
    }
    private static string Skeleton(string text) => Regex.Replace(text.ToLowerInvariant(), @"[+\-#0-9.,]", "");
}
