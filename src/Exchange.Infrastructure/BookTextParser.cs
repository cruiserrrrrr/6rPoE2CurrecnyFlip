using Exchange.Core.Localization;
using System.Globalization;
using System.Text.RegularExpressions;
using Exchange.Core;

namespace Exchange.Infrastructure;

public static partial class BookTextParser
{
    // Text import is usable now. This is also the boundary for a future OCR adapter.
    // Missing headers/columns fail closed; never silently repair an uncertain price.
    public static BookSnapshot Parse(string text, string have, string want, string league,
        DateTimeOffset capturedAt, SnapshotSource source = SnapshotSource.Manual)
    {
        var available = new List<BookRow>();
        var competing = new List<BookRow>();
        List<BookRow>? section = null;
        var sawAvailable = false;
        var sawCompeting = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().Replace('\u00a0', ' ').Replace('\u202f', ' ');
            if (line.Length == 0) continue;
            if (line.Equals("Available Trades", StringComparison.OrdinalIgnoreCase))
            { section = available; sawAvailable = true; continue; }
            if (line.Equals("Competing Trades", StringComparison.OrdinalIgnoreCase))
            { section = competing; sawCompeting = true; continue; }
            if (Regex.Replace(line, @"\s+", " ").Equals("Ratio Stock", StringComparison.OrdinalIgnoreCase) ||
                line.Equals("Ratio", StringComparison.OrdinalIgnoreCase) || line.Equals("Stock", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.Contains('?')) throw LocalizedError.Create(text => new FormatException(text), "Engine.FieldUnconfirmed", line);
            var match = Row().Match(line);
            if (section is null || !match.Success) throw LocalizedError.Create(text => new FormatException(text), "Engine.BookLineInvalid", line);
            var a = Number(match.Groups[2].Value);
            var b = Number(match.Groups[3].Value);
            if (a <= 0 || b <= 0) throw LocalizedError.Create(text => new FormatException(text), "Engine.RatioPositive");
            var stock = long.Parse(match.Groups[4].Value.Replace(" ", "").Replace(",", ""), CultureInfo.InvariantCulture);
            // Screen decimals are rounded. Bound each printed number by one last digit.
            // Integer sides (usually 1) are treated as the exact UI normalization anchor.
            var da = Precision(match.Groups[2].Value);
            var db = Precision(match.Groups[3].Value);
            if (a <= da || b <= db) throw LocalizedError.Create(text => new FormatException(text), "Engine.RatioPrecision");
            var rate = a / b;
            var low = (a - da) / (b + db);
            var high = (a + da) / (b - db);
            section.Add(new(rate, stock, match.Groups[1].Length > 0, Math.Max(rate - low, high - rate), a, b));
        }
        if (!sawAvailable || !sawCompeting) throw LocalizedError.Create(text => new FormatException(text), "Engine.BookHeaders");
        return new(Guid.NewGuid().ToString("N"), league, have, want, capturedAt, source, available, competing);
    }

    private static decimal Number(string value) => decimal.Parse(value.Replace(',', '.'), CultureInfo.InvariantCulture);
    private static decimal Precision(string value)
    {
        var dot = Math.Max(value.IndexOf('.'), value.IndexOf(','));
        if (dot < 0) return 0;
        var unit = 1m;
        for (var i = 0; i < value.Length - dot - 1; i++) unit /= 10;
        return unit;
    }

    [GeneratedRegex(@"^([<>]?)\s*(\d+(?:[.,]\d+)?)\s*:\s*(\d+(?:[.,]\d+)?)\s+([\d][\d ,]*)$")]
    private static partial Regex Row();
}
