using Exchange.Core.Localization;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Exchange.Infrastructure;

public sealed record OcrBookRead(string Text, IReadOnlyList<string> Repairs);

public static partial class OcrBookReader
{
    public static OcrBookRead Read(TableLayout layout, IReadOnlyList<OcrWordBox> ratioWords,
        IReadOnlyList<OcrWordBox> stockWords, IReadOnlyList<OcrWordBox>? knownMarkers = null)
    {
        var output = new List<string>();
        var repairs = new List<string>();
        AppendSection("Available Trades", layout.DataTop, layout.CompetingTop);
        AppendSection("Competing Trades", layout.CompetingBottom, layout.Bounds.Y + layout.Bounds.Height);
        return new(string.Join(Environment.NewLine, output), repairs);

        void AppendSection(string title, double top, double bottom)
        {
            output.Add(title);
            var leftRows = OcrLayoutReader.GroupRows(ratioWords.Where(w => CenterY(w) >= top && CenterY(w) < bottom));
            var rightRows = OcrLayoutReader.GroupRows(stockWords.Where(w => CenterY(w) >= top && CenterY(w) < bottom));
            var usedStocks = new HashSet<int>();
            var count = 0;
            var tailSeen = false;
            double? previousY = null;
            foreach (var left in leftRows)
            {
                var text = string.Join(" ", left.Select(w => w.Text)).Trim();
                if (text.Equals("Ratio", StringComparison.OrdinalIgnoreCase)) continue;
                var y = left.Average(CenterY);
                // Content outside the tooltip is not an additional price level.
                if (count > 0 && (tailSeen || count == 6 || y - previousY > layout.FontHeight * 3)) break;
                var numeric = text.Any(char.IsDigit) || text.StartsWith('<') || text.StartsWith('>');
                if (!numeric) { if (count > 0) break; continue; }
                var candidates = rightRows.Select((r, i) => (Row: r, Index: i, Distance: Math.Abs(r.Average(CenterY) - y)))
                    .Where(r => !usedStocks.Contains(r.Index) && r.Distance <= layout.FontHeight * .8)
                    .OrderBy(r => r.Distance).ToArray();
                if (candidates.Length != 1)
                    throw LocalizedError.Create(text => new FormatException(text), "Engine.StockAlignment", text);
                usedStocks.Add(candidates[0].Index);
                var stock = string.Join(" ", candidates[0].Row.Select(w => w.Text)).Trim();
                if (!Stock().IsMatch(stock)) throw LocalizedError.Create(text => new FormatException(text), "Engine.StockUnrecognized", stock);
                var ratio = NormalizeRatioCell(text, out var repaired);
                ratio = PreserveAggregateMarker(ratio, (knownMarkers ?? [])
                    .Where(w => Math.Abs(CenterY(w) - y) <= layout.FontHeight * .7));
                if (repaired) repairs.Add(L10n.Get("Engine.SeparatorRepaired", text, ratio));
                output.Add($"{ratio} {stock}");
                count++;
                previousY = y;
                tailSeen = ratio.StartsWith('<') || ratio.StartsWith('>');
            }
            // A stock-only row means OCR lost a ratio, not that that level is absent.
            if (count == 0 && rightRows.Any(r => string.Join("", r.Select(w => w.Text)).Any(char.IsDigit)))
                throw LocalizedError.Create(text => new FormatException(text), "Engine.RatiosMissing", title);
            if (count > 0 && rightRows.Select((r, i) => (r, i)).Any(x => !usedStocks.Contains(x.i) &&
                x.r.Average(CenterY) <= previousY + (tailSeen ? 0 : layout.FontHeight * 3) && string.Join("", x.r.Select(w => w.Text)).Any(char.IsDigit)))
                throw LocalizedError.Create(text => new FormatException(text), "Engine.RatioRowMissing", title);
        }
    }

    public static string NormalizeRatioCell(string cell, out bool repaired)
    {
        var text = Spaces().Replace(cell.Trim().Replace('：', ':').Replace('∶', ':').Replace('‹', '<').Replace('›', '>'), " ");
        repaired = false;
        if (Ratio().IsMatch(text)) return text;
        var missing = MissingColon().Match(text);
        if (missing.Success && (Number(missing.Groups[2].Value) == 1 || Number(missing.Groups[3].Value) == 1))
        {
            repaired = true;
            return $"{missing.Groups[1].Value}{missing.Groups[2].Value} : {missing.Groups[3].Value}";
        }
        throw LocalizedError.Create(text => new FormatException(text), "Engine.RatioAmbiguous", cell);
    }

    public static string PreserveAggregateMarker(string ratio, IEnumerable<OcrWordBox> originalCell)
    {
        // A narrow aggregate chevron is sometimes read as a parenthesis, or
        // dropped by numeric-only OCR. Keep the separately located source glyph;
        // never infer an aggregate from row number, repeated price or stock size.
        var words = originalCell.OrderBy(w => w.X).ToArray();
        var markers = AggregateMarkers(words).Select(w => w.Text).Distinct().ToArray();
        if (markers.Length > 1) throw LocalizedError.Create(text => new FormatException(text), "Engine.AggregateDisagreement");
        var marker = markers.SingleOrDefault() ?? "";
        if (marker.Length == 0) return ratio;
        var text = ratio.Trim();
        if (text.StartsWith('<') || text.StartsWith('>'))
        {
            if (!text.StartsWith(marker, StringComparison.Ordinal))
                throw LocalizedError.Create(text => new FormatException(text), "Engine.AggregateDisagreement");
            return text;
        }
        return marker + text;
    }

    public static IEnumerable<OcrWordBox> AggregateMarkers(IEnumerable<OcrWordBox> words)
    {
        foreach (var row in OcrLayoutReader.GroupRows(words))
        foreach (var word in row)
        {
            // A misread colon inside the ratio is not a leading aggregate sign.
            if (row.Any(before => before.X < word.X && before.Text.Any(char.IsDigit))) continue;
            var text = word.Text.Trim();
            if (text.Length == 0) continue;
            var marker = text[0] switch { '<' or '‹' or '(' => "<", '>' or '›' or ')' => ">", _ => "" };
            var remainder = text[1..].TrimStart();
            if (marker.Length > 0 && (remainder.Length == 0 || char.IsDigit(remainder[0])))
                yield return word with { Text = marker, Width = Math.Min(word.Width, word.Height * .6) };
        }
    }

    private static decimal Number(string value) => decimal.Parse(value.Replace(',', '.'), CultureInfo.InvariantCulture);
    private static double CenterY(OcrWordBox w) => w.Y + w.Height / 2;
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"^[<>]?\s*\d+(?:[.,]\d+)?\s*:\s*\d+(?:[.,]\d+)?$")] private static partial Regex Ratio();
    [GeneratedRegex(@"^([<>]?)\s*(\d+(?:[.,]\d+)?)\s+(\d+(?:[.,]\d+)?)$")] private static partial Regex MissingColon();
    [GeneratedRegex(@"^\d[\d ,\u00a0\u202f]*$")] private static partial Regex Stock();
}
