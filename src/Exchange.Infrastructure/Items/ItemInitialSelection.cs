using System.Text.RegularExpressions;

namespace Exchange.Infrastructure.Items;

public sealed record ItemSelection(IReadOnlySet<int> Modifiers, IReadOnlySet<string> Pseudos,
    IReadOnlySet<string> Properties);

// Slot/key/filler rules adapted from Manu-Zaser/poe2-price-check (MIT).
// Copyright (c) 2026 Manuel Zatschkowitsch. See licenses/PoE2-Price-Check-MIT.txt.
// Selection is deliberately separate from pricing and runs only for a newly captured item.
public static class ItemInitialSelection
{
    private static readonly (string Slot, string Text)[] KeyRules =
    [
        ("melee", "to Level of all Melee Skills"), ("ranged", "to Level of all Projectile Skills"),
        ("weapon", "Critical Damage Bonus"), ("weapon", "Elemental Damage with Attacks"),
        ("bow", "additional Arrow"), ("crossbow", "additional bolt"),
        ("caster", "Spell Skills"), ("caster", "increased Cast Speed"),
        ("caster", "Critical Hit Chance for Spells"), ("caster", "increased Spell Damage"),
        ("amulet", "to Level of all"), ("amulet", "to Spirit"),
        ("ring", "Damage to Attacks"), ("ring", "Rarity of Items found"),
        ("boots", "increased Movement Speed"), ("gloves", "increased Attack Speed"),
        ("gloves", "Damage to Attacks"), ("gloves", "to Level of all Melee Skills"),
        ("gloves", "to Level of all Projectile Skills"),
        ("helmet", "to Level of all Minion Skills"), ("helmet", "Critical Hit Chance"),
        ("helmet", "to Spirit"), ("body", "to Spirit"), ("body", "Deflection"),
        ("body", "Maximum Elemental Resistances"),
        ("quiver", "Damage with Bow Skills"), ("quiver", "Damage to Attacks"),
        ("quiver", "Critical Hit Chance for Attacks"), ("quiver", "Critical Damage Bonus for Attack"),
        ("quiver", "increased Attack Speed"), ("quiver", "to Level of all Projectile Skills"),
        ("jewel", "Critical Hit Chance"), ("jewel", "Critical Damage Bonus"),
        ("jewel", "maximum Energy Shield")
    ];
    private static readonly string[] Filler =
    ["Light Radius", "Attribute Requirements", "per enemy killed", "per Enemy Hit",
        "Stun Threshold", "Thorns", "Knockback"];

    public static ItemSelection Select(ParsedItem item, TradeCatalog catalog, string mode = "important")
    {
        var mods = new HashSet<int>(); var pseudos = new HashSet<string>(); var properties = new HashSet<string>();
        var selection = new ItemSelection(mods, pseudos, properties);
        var known = Enumerable.Range(0, item.Modifiers.Count).Where(i => item.Modifiers[i].Matches.Count > 0).ToArray();
        if (mode == "manual") return selection;
        if (mode == "all") { mods.UnionWith(known); return selection; }
        if (mode != "important") throw new ArgumentOutOfRangeException(nameof(mode));

        // A unique's identity is already a useful first comparison. Do not require
        // every roll of that unique; the user can enable its valuable rolls manually.
        if (item.Rarity == "unique") return selection;
        if (item.Rarity is not ("rare" or "magic")) return selection;
        var slot = Slot(item.ItemClass);
        var availablePseudos = ItemPseudoStats.Calculate(item, catalog).Where(p => p.Value > 0).Select(p => p.Id).ToHashSet();
        void Pseudo(string suffix)
        { var id = "pseudo.pseudo_" + suffix; if (availablePseudos.Contains(id)) pseudos.Add(id); }
        void Property(string id)
        {
            var value = item.Properties.FirstOrDefault(p => p.Id == id && p.Value > 0);
            if (value is not null && catalog.PropertyKeys.Contains(value.Group + "." + id)) properties.Add(value.Group + "." + id);
        }

        // Equipment totals allow equivalent explicit, implicit and hybrid rolls.
        if (slot is "boots" or "gloves" or "helmet" or "body" or "shield" or "amulet" or "ring" or "belt" or "caster")
        {
            Pseudo("total_life"); Pseudo("total_elemental_resistance"); Pseudo("total_chaos_resistance");
        }
        if (slot == "weapon")
        {
            // Choose the dominant damage type, rather than simultaneously requiring
            // total DPS, physical DPS and every component of local damage.
            var pdps = item.Properties.FirstOrDefault(p => p.Id == "pdps")?.Value ?? 0;
            var edps = item.Properties.FirstOrDefault(p => p.Id == "edps")?.Value ?? 0;
            var total = item.Properties.FirstOrDefault(p => p.Id == "dps")?.Value ?? pdps + edps;
            Property(pdps > 0 && pdps >= (total - pdps) * 2 ? "pdps" : edps > 0 && edps >= (total - edps) * 2 ? "edps" : "dps");
        }
        if (slot is "body" or "helmet" or "shield" || item.ItemClass is "Foci" or "Focuses")
        {
            // Only substantial local defence affixes trigger this extra constraint.
            // Plain base armour/quality does not automatically narrow every search.
            var defence = item.Properties.Where(p => p.Id is "ar" or "ev" or "es" && p.Value > 0).OrderByDescending(p => p.Value).FirstOrDefault();
            if (defence is not null && item.Modifiers.Any(m => m.Tier is <= 2 && m.Family is "explicit" or "fractured" && LocalDefence(m, defence.Id)))
                Property(defence.Id);
        }
        for (var i = 0; i < item.Modifiers.Count; i++)
        {
            var mod = item.Modifiers[i];
            if (mod.Matches.Count == 0) continue;
            // Exact fracture identity is independent of totals and must survive deduplication.
            if (mod.Family == "fractured") { mods.Add(i); continue; }
            if (mod.Family is "rune" or "implicit" or "enchant" or "skill") continue;
            if (Covered(mod, pseudos, properties)) continue;
            if (mod.Matches.All(m => m.Value is <= 0)) continue;
            var key = KeyRules.Any(r => Applies(r.Slot, slot, item.ItemClass) && Contains(mod.Text, r.Text));
            // A small added-damage roll should not constrain an otherwise valuable
            // pair of gloves/ring. Missing tier information does not imply a bad roll.
            if (key && Contains(mod.Text, "Damage to Attacks") && mod.Tier is > 3) key = false;
            // Preserve the user's armour/elemental mitigation combination on armour bases.
            if (Contains(mod.Text, "Armour also applies to Elemental Damage") && item.Properties.Any(p => p.Id == "ar" && p.Value > 0)) key = true;
            if (key || mod.Family == "crafted" && !LowValue(mod, slot)) mods.Add(i);
        }
        // Unsupported slots retain a useful manual starting point. Known filler is
        // excluded, but a novel mod is never deleted from the visible filter list.
        if (mods.Count == 0 && pseudos.Count == 0 && properties.Count == 0)
            mods.UnionWith(known.Where(i => item.Modifiers[i].Family is "explicit" or "crafted" or "desecrated"
                && !LowValue(item.Modifiers[i], slot) && !item.Modifiers[i].Matches.All(m => m.Value is <= 0)));
        return selection;
    }

    private static bool Covered(ItemModifier mod, HashSet<string> pseudos, HashSet<string> properties)
    {
        bool Has(string suffix) => pseudos.Contains("pseudo.pseudo_" + suffix);
        if (Has("total_life") && Regex.IsMatch(mod.Text, @"^\+?\d+(?:\.\d+)? to maximum Life$", RegexOptions.IgnoreCase)) return true;
        if (Regex.IsMatch(mod.Text, @"^\+?\d+(?:\.\d+)?% to (Fire|Cold|Lightning|all Elemental) Resistances?$", RegexOptions.IgnoreCase) && Has("total_elemental_resistance")) return true;
        if (Regex.IsMatch(mod.Text, @"^\+?\d+(?:\.\d+)?% to Chaos Resistance$", RegexOptions.IgnoreCase) && Has("total_chaos_resistance")) return true;
        if (properties.Any(p => p is "equipment_filters.dps" or "equipment_filters.pdps" or "equipment_filters.edps") &&
            (Regex.IsMatch(mod.Text, @"^Adds \d+(?:\.\d+)? to \d+(?:\.\d+)? (Physical|Fire|Cold|Lightning) Damage$", RegexOptions.IgnoreCase)
             || Regex.IsMatch(mod.Text, @"^\d+(?:\.\d+)?% increased (Physical Damage|Attack Speed)$", RegexOptions.IgnoreCase))) return true;
        return new[] { "ar", "ev", "es" }.Any(id => properties.Contains("equipment_filters." + id) && LocalDefence(mod, id));
    }
    private static bool LocalDefence(ItemModifier mod, string id)
    {
        var label = id switch { "ar" => "Armour", "ev" => "Evasion Rating", _ => "Energy Shield" };
        return mod.Matches.Any(m => Contains(m.Text, "(Local)") && Contains(m.Text, label))
            || Regex.IsMatch(mod.Text, @"^\+?\d+(?:\.\d+)?%? (?:increased |to (?:maximum )?)" + Regex.Escape(label) + "$", RegexOptions.IgnoreCase);
    }
    private static bool LowValue(ItemModifier mod, string? slot) => Filler.Any(f => Contains(mod.Text, f))
        || slot == "weapon" && (Contains(mod.Text, "Stun Duration") || Contains(mod.Text, "Stun Buildup"))
        || slot == "helmet" && Contains(mod.Text, "Accuracy Rating");
    private static bool Contains(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);
    private static bool Applies(string rule, string? slot, string itemClass) => rule == slot || slot == "weapon" && rule switch
    {
        "melee" => itemClass is not ("Bows" or "Crossbows"),
        "ranged" => itemClass is "Bows" or "Crossbows" or "Spears",
        "bow" => itemClass == "Bows", "crossbow" => itemClass == "Crossbows", _ => false
    };
    private static string? Slot(string itemClass) => itemClass switch
    {
        "Wands" or "Staves" or "Sceptres" or "Foci" or "Focuses" => "caster",
        "Bows" or "Crossbows" or "Quarterstaves" or "Claws" or "Daggers" or "Spears" or "Flails" or "Talismans" => "weapon",
        "Amulets" => "amulet", "Rings" => "ring", "Belts" => "belt", "Boots" => "boots",
        "Gloves" => "gloves", "Helmets" => "helmet", "Body Armours" => "body",
        "Shields" or "Bucklers" or "Tower Shields" or "Targes" => "shield", "Quivers" => "quiver",
        _ when itemClass.StartsWith("One Hand ", StringComparison.Ordinal) || itemClass.StartsWith("Two Hand ", StringComparison.Ordinal) => "weapon",
        _ when Contains(itemClass, "Jewel") => "jewel", _ => null
    };
}
