using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Exchange.Infrastructure.Items;

public static class ListedItemParser
{
    public static ListedItem Parse(JsonElement item)
    {
        var properties = new List<ListedItemLine>(); var modifiers = new List<ListedItemLine>(); var flags = new List<string>();
        decimal? quality = null, aps = null; decimal damage = 0;
        int? required = null;
        foreach (var group in new[] { "properties", "requirements" })
        {
            if (!item.TryGetProperty(group, out var rows) || rows.ValueKind != JsonValueKind.Array) continue;
            foreach (var row in rows.EnumerateArray())
            {
                var name = TradeCatalog.Normalize(Text(row, "name"));
                var values = row.TryGetProperty("values", out var cells) && cells.ValueKind == JsonValueKind.Array
                    ? string.Join(", ", cells.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.Array && a.GetArrayLength() > 0).Select(a => a[0].ToString())) : "";
                properties.Add(new(name + (values.Length > 0 ? ": " + values : ""), group));
                if (group == "requirements" && name == "Level") required = (int?)Number(values);
                if (group != "properties") continue;
                if (ItemTextParser.IsQualityProperty(name)) quality = Number(values);
                if (name == "Attacks per Second") aps = Number(values);
                if (name is "Physical Damage" or "Elemental Damage" or "Fire Damage" or "Cold Damage" or "Lightning Damage" or "Chaos Damage")
                    foreach (Match range in Regex.Matches(values, @"(\d+(?:\.\d+)?)\s*-\s*(\d+(?:\.\d+)?)"))
                        damage += (decimal.Parse(range.Groups[1].Value, CultureInfo.InvariantCulture) + decimal.Parse(range.Groups[2].Value, CultureInfo.InvariantCulture)) / 2;
            }
        }
        foreach (var kind in new[] { "enchantMods", "runeMods", "implicitMods", "explicitMods", "craftedMods", "fracturedMods", "desecratedMods" })
            if (item.TryGetProperty(kind, out var mods) && mods.ValueKind == JsonValueKind.Array)
                foreach (var mod in mods.EnumerateArray())
                {
                    var text = mod.ValueKind == JsonValueKind.String ? mod.GetString() : mod.ValueKind == JsonValueKind.Object ? Text(mod, "description") : null;
                    if (!string.IsNullOrEmpty(text)) modifiers.Add(new(TradeCatalog.Normalize(text), kind));
                }
        foreach (var (key, label) in new[] { ("corrupted", "Corrupted"), ("mirrored", "Mirrored"), ("fractured", "Fractured item"), ("sanctified", "Sanctified") })
            if (item.TryGetProperty(key, out var flag) && flag.ValueKind == JsonValueKind.True) flags.Add(label);
        if (item.TryGetProperty("identified", out var identified) && identified.ValueKind == JsonValueKind.False) flags.Add("Unidentified");
        var rarity = Integer(item, "frameType") switch { 0 => "Normal", 1 => "Magic", 2 => "Rare", 3 => "Unique", 4 => "Gem", 5 => "Currency", _ => "" };
        int? sockets = item.TryGetProperty("sockets", out var socketList) && socketList.ValueKind == JsonValueKind.Array ? socketList.GetArrayLength() : null;
        var type = Text(item, "baseType"); if (type.Length == 0) type = Text(item, "typeLine");
        return new(Text(item, "name"), type, rarity, Integer(item, "ilvl"), required, quality,
            aps is { } speed && damage > 0 ? decimal.Round(damage * speed, 2) : null, sockets, properties, modifiers, flags);
    }
    public static string Details(ListedItem item) => string.Join('\n', item.Properties.Select(p => p.Text).Concat(item.Modifiers.Select(p => p.Text)).Concat(item.Flags));
    private static string Text(JsonElement item, string key) => item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    private static int? Integer(JsonElement item, string key) => item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
    private static decimal? Number(string value) => decimal.TryParse(Regex.Match(value, @"[+-]?\d+(?:\.\d+)?").Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number : null;
}
