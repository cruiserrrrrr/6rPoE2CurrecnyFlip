namespace Exchange.Infrastructure.Items;

// The trade catalogue labels only some local stats. Resolve by the item's own
// equipment category, never by the roll or the order returned by the API.
public static class ItemStatContext
{
    public static IReadOnlyList<StatMatch> Resolve(IReadOnlyList<StatMatch> candidates, string itemClass, IReadOnlyList<ItemProperty> properties)
    {
        if (candidates.Count < 2) return candidates;
        var weapon = properties.Any(p => p.Id == "aps");
        var armour = itemClass is "Body Armours" or "Helmets" or "Gloves" or "Boots" or "Shields" or "Bucklers" or "Foci" or "Focuses";
        var local = candidates.Where(c => c.Text.Contains(" (Local)", StringComparison.Ordinal)).ToArray();
        if (local.Length > 0)
        {
            var text = local[0].Text;
            var useLocal = text.Contains("Attack Speed", StringComparison.Ordinal) || text.Contains("Accuracy Rating", StringComparison.Ordinal) ? weapon
                : text.Contains("Block chance", StringComparison.Ordinal) ? properties.Any(p => p.Id == "block")
                : armour;
            var resolved = candidates.Where(c => c.Text.Contains(" (Local)", StringComparison.Ordinal) == useLocal).ToArray();
            if (resolved.Length > 0) return resolved;
        }
        // Local Spirit scaling belongs to the base Spirit supplied by a sceptre.
        if (candidates.Any(c => c.Id.EndsWith(".stat_3984865854", StringComparison.Ordinal)) && candidates.Any(c => c.Id.EndsWith(".stat_1416406066", StringComparison.Ordinal)))
            return candidates.Where(c => c.Id.EndsWith(itemClass == "Sceptres" ? ".stat_3984865854" : ".stat_1416406066", StringComparison.Ordinal)).ToArray();
        return candidates;
    }
}
