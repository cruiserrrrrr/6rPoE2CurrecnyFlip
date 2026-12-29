using System.Text.RegularExpressions;
using Exchange.Core;

namespace Exchange.Infrastructure;

public static partial class CurrencyCatalog
{
    // Small initial catalog. Unknown items keep an unknown gold tariff and require
    // manual confirmation. Never substitute the price of a similarly named tier.
    private static readonly Currency[] Known =
    [
        new("chaos", "Chaos Orb", 160), new("divine", "Divine Orb", 800),
        new("exalted", "Exalted Orb", 120), new("regal", "Regal Orb", 120),
        new("alchemy", "Orb of Alchemy", 200), new("annulment", "Orb of Annulment", 1000),
        new("greater-chaos", "Greater Chaos Orb", 500), new("perfect-chaos", "Perfect Chaos Orb", 1500),
        new("greater-exalted", "Greater Exalted Orb", 360), new("perfect-exalted", "Perfect Exalted Orb", 1000)
    ];

    public static Currency FromRecognizedName(string text)
    {
        var normalized = Spaces().Replace(text.Trim(), " ");
        var known = Known.FirstOrDefault(c => c.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
            c.Id.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        return known ?? new(Slug().Replace(normalized.ToLowerInvariant(), "-").Trim('-'), normalized, null);
    }

    internal static bool IsKnown(string text)
    {
        var normalized = Spaces().Replace(text.Trim(), " ");
        return Known.Any(c => c.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
            c.Id.Equals(normalized, StringComparison.OrdinalIgnoreCase));
    }

    public static (Currency Have, Currency Want) ReadPair(string haveText, string wantText)
    {
        var have = FromRecognizedName(haveText);
        var want = FromRecognizedName(wantText);
        if (have.Id.Length == 0)
            throw new FormatException("Не указана валюта I Have. Введи её английское название с игрового окна, например Divine Orb, или ID: divine. Стакан сохранён в форме.");
        if (want.Id.Length == 0)
            throw new FormatException("Не указана валюта I Want. Введи её английское название с игрового окна, например Chaos Orb, или ID: chaos. Стакан сохранён в форме.");
        if (have.Id == want.Id)
            throw new FormatException("I Have и I Want должны быть разными валютами. Сверь обе стороны со снимком.");
        return (have, want);
    }
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"[^\p{L}\p{Nd}]+")] private static partial Regex Slug();
}
