using System.Globalization;
using System.Text.RegularExpressions;

namespace Exchange.Infrastructure.Items;

public static class ItemPseudoStats
{
    public static IReadOnlyList<StatMatch> Calculate(ParsedItem item, TradeCatalog? catalog = null)
    {
        catalog ??= TradeCatalog.Bundled;
        var totals = new Dictionary<string, decimal>();
        void Add(string id, decimal amount) => totals[id] = totals.GetValueOrDefault(id) + amount;
        foreach (var mod in item.Modifiers)
        {
            // Read only unconditional literal stat lines; never turn 'per level' or conditional
            // bonuses into always-on totals, and never count both a hybrid group and its rows.
            var m = Regex.Match(mod.Text, @"^([+-]?\d+(?:\.\d+)?)% to (.+) Resistances?$", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                var amount = decimal.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                var target = m.Groups[2].Value;
                foreach (var element in new[] { "fire", "cold", "lightning", "chaos" })
                    if (target.Contains(element, StringComparison.OrdinalIgnoreCase) || element != "chaos" && target.Equals("all Elemental", StringComparison.OrdinalIgnoreCase)) Add("total_" + element + "_resistance", amount);
                if (target.Equals("all Elemental", StringComparison.OrdinalIgnoreCase)) Add("total_all_elemental_resistances", amount);
            }
            m = Regex.Match(mod.Text, @"^([+-]?\d+(?:\.\d+)?) to (maximum Life|maximum Mana|maximum Energy Shield|Strength|Dexterity|Intelligence|all Attributes|Strength and Dexterity|Strength and Intelligence|Dexterity and Intelligence)$", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                var amount = decimal.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture); var target = m.Groups[2].Value;
                foreach (var (word, key) in new[] { ("Life", "life"), ("Mana", "mana"), ("Energy Shield", "energy_shield"), ("Strength", "strength"), ("Dexterity", "dexterity"), ("Intelligence", "intelligence") })
                    if (target.Contains(word, StringComparison.OrdinalIgnoreCase) || key is "strength" or "dexterity" or "intelligence" && target.Equals("all Attributes", StringComparison.OrdinalIgnoreCase)) Add("total_" + key, amount);
                if (target.Equals("all Attributes", StringComparison.OrdinalIgnoreCase)) Add("total_all_attributes", amount);
            }
            m = Regex.Match(mod.Text, @"^(\d+(?:\.\d+)?)% (increased|reduced) (Movement Speed|maximum Energy Shield)$", RegexOptions.IgnoreCase);
            if (m.Success) Add(m.Groups[3].Value.Equals("Movement Speed", StringComparison.OrdinalIgnoreCase) ? "increased_movement_speed" : "increased_energy_shield", decimal.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * (m.Groups[2].Value == "reduced" ? -1 : 1));
        }
        var elements = new[] { "fire", "cold", "lightning" }.Select(e => totals.GetValueOrDefault("total_" + e + "_resistance")).ToArray();
        Add("total_elemental_resistance", elements.Sum());
        Add("total_resistance", elements.Sum() + totals.GetValueOrDefault("total_chaos_resistance"));
        Add("total_attributes", new[] { "strength", "dexterity", "intelligence" }.Sum(a => totals.GetValueOrDefault("total_" + a)));
        // Header groups, not displayed lines: one hybrid prefix can have several lines.
        var groups = item.Modifiers.DistinctBy(m => m.Group).ToArray();
        foreach (var family in new[] { "implicit", "enchant", "crafted", "fractured", "desecrated" })
            Add("number_of_" + family + "_mods", groups.Count(m => family == "crafted" ? m.IsCrafted : m.Family == family));
        if (groups.Any(g => g.Affix is not null))
        {
            Add("number_of_prefix_mods", groups.Count(g => g.Affix == "prefix"));
            Add("number_of_suffix_mods", groups.Count(g => g.Affix == "suffix"));
            Add("number_of_affix_mods", groups.Count(g => g.Affix is not null));
            foreach (var affix in new[] { "prefix", "suffix" }) Add("number_of_desecrated_" + affix + "_mods", groups.Count(g => g.Affix == affix && g.Family == "desecrated"));
        }
        return catalog.Stats.Where(s => s.Family == "pseudo" && totals.TryGetValue(s.Id[14..], out var value) && value != 0)
            .Select(s => new StatMatch(s.Id, s.Text, "pseudo", totals[s.Id[14..]])).ToArray();
    }
}
