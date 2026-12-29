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
        // These class-specific twins are not labelled "Local" by trade2.
        foreach (var (first, second, useFirst) in new[]
        {
            ("2375316951", "587431675", weapon), // Weapon critical hit chance / global.
            ("2897413282", "1379411836", weapon), // Weapon attributes / other equipment.
        })
        {
            if (candidates.Any(c => c.Id.EndsWith(".stat_" + first, StringComparison.Ordinal)) && candidates.Any(c => c.Id.EndsWith(".stat_" + second, StringComparison.Ordinal)))
                return candidates.Where(c => c.Id.EndsWith(".stat_" + (useFirst ? first : second), StringComparison.Ordinal)).ToArray();
        }
        // Body-armour rune Spirit has its own encoding; explicit Spirit can be
        // encoded by either ID and is therefore retained as an alias group.
        if (candidates.All(c => c.Family == "rune") && candidates.Any(c => c.Id.EndsWith(".stat_2704225257", StringComparison.Ordinal)) && candidates.Any(c => c.Id.EndsWith(".stat_3981240776", StringComparison.Ordinal)))
            return candidates.Where(c => c.Id.EndsWith(itemClass == "Body Armours" ? ".stat_2704225257" : ".stat_3981240776", StringComparison.Ordinal)).ToArray();
        // Local Spirit scaling belongs to the base Spirit supplied by a sceptre.
        if (candidates.Any(c => c.Id.EndsWith(".stat_3984865854", StringComparison.Ordinal)) && candidates.Any(c => c.Id.EndsWith(".stat_1416406066", StringComparison.Ordinal)))
            return candidates.Where(c => c.Id.EndsWith(itemClass == "Sceptres" ? ".stat_3984865854" : ".stat_1416406066", StringComparison.Ordinal)).ToArray();
        return candidates;
    }
}
