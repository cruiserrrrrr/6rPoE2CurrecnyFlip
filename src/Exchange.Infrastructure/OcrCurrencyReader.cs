namespace Exchange.Infrastructure;

public static class OcrCurrencyReader
{
    public static string FromWords(IEnumerable<OcrWordBox> words, ScreenRegion region)
    {
        // Reuse the name from the full-screen pass if OCR of the small crop
        // loses it. Never take a name from the other side of the exchange.
        var inside = words.Where(w => w.X >= region.X && w.X + w.Width <= region.X + region.Width &&
            w.Y + w.Height / 2 >= region.Y && w.Y + w.Height / 2 < region.Y + region.Height);
        return CleanName(OcrLayoutReader.ReconstructRows(inside));
    }

    public static string CleanName(string text)
    {
        var rows = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .Where(s => s.Any(char.IsLetter) && !s.StartsWith("Owned", StringComparison.OrdinalIgnoreCase) &&
                !s.Equals("I Have", StringComparison.OrdinalIgnoreCase) && !s.Equals("I Want", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        // Join wrapped tier names before catalog lookup: "Perfect\nChaos Orb"
        // is not the ordinary Chaos Orb. Mixed numeric text is not a name.
        var name = string.Join(" ", rows);
        // A gem's level is part of its identity. Bare quantities appended by
        // OCR remain invalid and must not become a new currency ID.
        var withoutLevel = System.Text.RegularExpressions.Regex.Replace(name,
            @"\s*\(Level\s+\d{1,2}\)$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (withoutLevel.Any(char.IsDigit) || name.Length > 120 || name is "I" or "l") return "";
        // A clipped family name must not create a new currency ID such as
        // "omen-of". Require the actual item name from a later OCR pass.
        if (name.EndsWith(" of", StringComparison.OrdinalIgnoreCase) ||
            new[] { "Omen", "Essence", "Orb", "Perfect", "Greater", "Lesser" }.Contains(name, StringComparer.OrdinalIgnoreCase)) return "";
        return name;
    }

    public static string Resolve(IEnumerable<string> candidates)
    {
        var ranked = candidates.Select(CleanName).Where(s => s.Length > 0)
            .Select(CurrencyNameVocabulary.Canonicalize).Where(s => s.Length > 0)
            .GroupBy(s => s, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).ToArray();
        if (ranked.Length == 0 || ranked.Length > 1 && ranked[0].Count() == ranked[1].Count()) return "";
        if (ranked[0].Count() < 2 && !CurrencyCatalog.IsKnown(ranked[0].Key)) return "";
        return CurrencyCatalog.FromRecognizedName(ranked[0].Key).Name;
    }
}
