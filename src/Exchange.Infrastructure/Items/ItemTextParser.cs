using Exchange.Core.Localization;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Exchange.Infrastructure.Items;

public static class ItemTextParser
{
    private static readonly Dictionary<string, (string Group, string Id)> PropertyMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Item Level"] = ("type_filters", "ilvl"), ["Quality"] = ("type_filters", "quality"),
        ["Armour"] = ("equipment_filters", "ar"), ["Evasion Rating"] = ("equipment_filters", "ev"),
        ["Energy Shield"] = ("equipment_filters", "es"), ["Spirit"] = ("equipment_filters", "spirit"),
        ["Block chance"] = ("equipment_filters", "block"), ["Critical Hit Chance"] = ("equipment_filters", "crit"),
        ["Attacks per Second"] = ("equipment_filters", "aps"), ["Level"] = ("misc_filters", "gem_level"),
        ["Waystone Tier"] = ("map_filters", "map_tier"), ["Area Level"] = ("misc_filters", "area_level")
    };
    private static readonly Dictionary<string, string> FlagMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Corrupted"] = "corrupted", ["Mirrored"] = "mirrored", ["Fractured Item"] = "fractured_item",
        ["Unidentified"] = "identified", ["Sanctified"] = "sanctified", ["Twice Corrupted"] = "twice_corrupted",
        ["Cultivated Vaal Unique"] = "mutated"
    };

    public static ParsedItem Parse(string raw, TradeCatalog? catalog = null)
    {
        catalog ??= TradeCatalog.Bundled;
        if (raw.Length is < 20 or > 100_000 || raw.Contains('\0')) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.ClipboardNotItem");
        var lines = raw.Replace("\r", "").Split('\n').Select(l => l.Trim()).ToArray();
        if (!lines[0].StartsWith("Item Class: ", StringComparison.Ordinal) || !lines.Any(l => l.StartsWith("Rarity: ", StringComparison.Ordinal)))
            throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.ItemNotFound");
        var itemClass = lines[0][12..];
        var rarityIndex = Array.FindIndex(lines, l => l.StartsWith("Rarity: ", StringComparison.Ordinal));
        var rarity = lines[rarityIndex][8..].ToLowerInvariant();
        if (rarity is not ("normal" or "magic" or "rare" or "unique" or "gem" or "currency" or "divination card"))
            throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.RarityUnknown", rarity);
        var title = new List<string>();
        var start = rarityIndex + 1;
        while (start < lines.Length && (lines[start].Length == 0 || lines[start] == "--------" || lines[start].StartsWith("You cannot use this item.", StringComparison.Ordinal))) start++;
        while (start < lines.Length && lines[start] != "--------") title.Add(lines[start++]);
        if (title.Count is < 1 or > 3) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.ItemNameUnknown");
        var baseText = title[^1];
        var baseType = catalog.ResolveBase(baseText, rarity) ?? baseText;
        var name = rarity is "unique" or "rare" && title.Count > 1 ? title[0] : rarity == "magic" ? title[0] : baseType;
        var props = new List<ItemProperty>(); var mods = new List<ItemModifier>(); var other = new List<string>();
        var flags = new Dictionary<string, bool> { ["corrupted"] = false, ["identified"] = true, ["mirrored"] = false };
        var group = 0;
        foreach (var block in string.Join('\n', lines.Skip(start)).Split("--------", StringSplitOptions.RemoveEmptyEntries))
        {
            var content = block.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
            string? header = null; var pending = new List<string>();
            void Flush()
            {
                if (pending.Count == 0) return;
                var family = Family(header ?? string.Join(' ', pending));
                var magnitude = header is null ? Match.Empty : Regex.Match(header, @"—\s*(\d+(?:\.\d+)?)%\s+(Increased|Reduced)\s*}$", RegexOptions.IgnoreCase);
                var increase = magnitude.Success ? decimal.Parse(magnitude.Groups[1].Value, CultureInfo.InvariantCulture)
                    * (magnitude.Groups[2].Value.Equals("Reduced", StringComparison.OrdinalIgnoreCase) ? -1 : 1) : 0;
                var whole = catalog.ApplyModifierMagnitude(string.Join('\n', pending), family, increase);
                var matching = catalog.Match(whole, family);
                var affix = header?.Contains("Prefix Modifier", StringComparison.Ordinal) == true ? "prefix" : header?.Contains("Suffix Modifier", StringComparison.Ordinal) == true ? "suffix" : null;
                var tierText = header is null ? "" : Regex.Match(header, @"Tier: (\d+)").Groups[1].Value;
                int? tier = int.TryParse(tierText, out var tierValue) ? tierValue : null;
                var crafted = family == "crafted" || header is not null && HeaderFamily(header, "crafted");
                group++;
                if (matching.Count > 0) mods.Add(new(TradeCatalog.Normalize(whole), family, group, affix, tier, matching) { IsCrafted = crafted });
                else foreach (var line in pending)
                {
                    var actualFamily = header is null ? Family(line) : family;
                    var scaled = catalog.ApplyModifierMagnitude(line, actualFamily, increase);
                    var found = catalog.Match(scaled, actualFamily);
                    if (header is not null || found.Count > 0 || line.Contains(" (rune)", StringComparison.Ordinal) || line.StartsWith("Grants Skill:", StringComparison.Ordinal))
                        mods.Add(new(TradeCatalog.Normalize(scaled), actualFamily, group, affix, tier, found) { IsCrafted = crafted || actualFamily == "crafted" });
                    else other.Add(line);
                }
                pending.Clear();
            }
            foreach (var line in content)
            {
                if (line.StartsWith('{') && line.EndsWith('}')) { Flush(); header = line; continue; }
                if (FlagMap.TryGetValue(line, out var flag)) { Flush(); header = null; flags[flag] = flag != "identified"; continue; }
                if (header is null && line.StartsWith("Sockets: ", StringComparison.Ordinal))
                {
                    Flush(); var count = Regex.Matches(line[9..], @"[A-Z]").Count;
                    props.Add(new("equipment_filters", "total_augment_sockets", "Rune sockets", count)); continue;
                }
                var separator = line.IndexOf(':');
                var propertyName = separator > 0 ? line[..separator] : "";
                var propertyKey = IsQualityProperty(propertyName) ? "Quality" : propertyName;
                if (header is null && separator > 0 && PropertyMap.TryGetValue(propertyKey, out var property))
                {
                    Flush(); var value = Number(line[(separator + 1)..]);
                    if (value is not null) props.Add(new(property.Group, property.Id, line[..separator], value.Value));
                    continue;
                }
                if (header is null && (line.StartsWith("Requires:", StringComparison.Ordinal) || line.StartsWith("Requirements:", StringComparison.Ordinal)))
                {
                    Flush(); var level = Regex.Match(line, @"Level (\d+)");
                    if (level.Success) props.Add(new("req_filters", "lvl", "Required level", decimal.Parse(level.Groups[1].Value, CultureInfo.InvariantCulture)));
                    continue;
                }
                if (header is null && DamageKind(line) is not null)
                { other.Add(line); continue; }
                pending.Add(line);
            }
            Flush();
        }
        var attackSpeed = props.FirstOrDefault(p => p.Id == "aps")?.Value;
        if (attackSpeed is { } aps)
        {
            decimal dps = 0, pdps = 0, edps = 0;
            var hasDamage = false;
            foreach (var line in other.Where(l => DamageKind(l) is not null))
            {
                // Use the weapon's final damage lines, which already include its
                // quality, runes and local affixes. A combined elemental line may
                // contain several ranges; chaos contributes only to total DPS.
                foreach (Match range in Regex.Matches(line[(line.IndexOf(':') + 1)..], @"(\d+(?:\.\d+)?)\s*[-–]\s*(\d+(?:\.\d+)?)"))
                {
                    var minimum = decimal.Parse(range.Groups[1].Value, CultureInfo.InvariantCulture);
                    var maximum = decimal.Parse(range.Groups[2].Value, CultureInfo.InvariantCulture);
                    var amount = (minimum + maximum) / 2 * aps;
                    hasDamage = true; dps += amount;
                    if (DamageKind(line) == "physical") pdps += amount;
                    if (DamageKind(line) == "elemental") edps += amount;
                }
            }
            if (hasDamage)
            {
                props.Add(new("equipment_filters", "dps", "DPS", decimal.Round(dps, 2)));
                props.Add(new("equipment_filters", "pdps", "Physical DPS", decimal.Round(pdps, 2)));
                props.Add(new("equipment_filters", "edps", "Elemental DPS", decimal.Round(edps, 2)));
            }
        }
        return new(raw, itemClass, rarity, name, baseType, props.DistinctBy(p => (p.Group, p.Id)).ToArray(), mods.Select(m => m with { Matches = ItemStatContext.Resolve(m.Matches, itemClass, props) }).ToArray(), flags, other);
    }

    private static string? DamageKind(string line) => line.Split(':', 2)[0] switch
    {
        "Physical Damage" => "physical",
        "Fire Damage" or "Cold Damage" or "Lightning Damage" or "Elemental Damage" => "elemental",
        "Chaos Damage" => "chaos", _ => null
    };

    private static decimal? Number(string text)
    {
        var match = Regex.Match(text, @"[+-]?\d+(?:\.\d+)?");
        return match.Success && decimal.TryParse(match.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;
    }
    private static string Family(string text)
    {
        // A fracture remains a fracture even when its source is crafted/desecrated.
        if (text.StartsWith('{') && HeaderFamily(text, "fractured")) return "fractured";
        foreach (var family in new[] { "implicit", "crafted", "fractured", "desecrated", "enchant", "rune" })
            if (text.Contains(family + " Modifier", StringComparison.OrdinalIgnoreCase) || text.Contains(family + " Prefix", StringComparison.OrdinalIgnoreCase) || text.Contains(family + " Suffix", StringComparison.OrdinalIgnoreCase) || text.Contains("(" + family + ")", StringComparison.OrdinalIgnoreCase)) return family;
        return text.StartsWith("Grants Skill:", StringComparison.Ordinal) ? "skill" : "explicit";
    }

    private static bool HeaderFamily(string header, string family) =>
        Regex.IsMatch(header.Split("Modifier", 2, StringSplitOptions.None)[0], @"\b" + family + @"\b", RegexOptions.IgnoreCase);

    internal static bool IsQualityProperty(string name) =>
        name == "Quality" || Regex.IsMatch(name, @"^Quality \([^()]+\)$");
}
