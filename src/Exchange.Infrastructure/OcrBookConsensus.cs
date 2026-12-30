using Exchange.Core.Localization;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Exchange.Infrastructure;

public sealed record UnresolvedOcrRow(int Index, double Center, bool NeedsRatio, bool NeedsStock);

// Combine observations of the same physical cell, never digits from adjacent
// cells. A value needs agreement from at least two separately named passes.
public sealed partial class OcrBookConsensus
{
    private readonly TableLayout layout;
    private readonly double[] centers;
    private readonly Dictionary<string, string>[] ratios;
    private readonly Dictionary<string, string>[] ratioSpellings;
    private readonly Dictionary<string, string>[] stocks;
    private readonly List<OcrWordBox> markers = [];

    public OcrBookConsensus(TableLayout layout, IReadOnlyList<IReadOnlyList<OcrWordBox>> rows)
    {
        this.layout = layout;
        centers = rows.Select(r => r.Average(w => w.Y + w.Height / 2)).ToArray();
        ratios = centers.Select(_ => new Dictionary<string, string>()).ToArray();
        ratioSpellings = centers.Select(_ => new Dictionary<string, string>()).ToArray();
        stocks = centers.Select(_ => new Dictionary<string, string>()).ToArray();
    }

    public void Add(string pass, IEnumerable<OcrWordBox> ratioWords, IEnumerable<OcrWordBox> stockWords)
    {
        // A tall OCR box can contain digits from two physical rows. It cannot
        // vote for either value, even if multiple scales repeat the same text.
        bool SingleRow(OcrWordBox word) => centers.Count(y => y >= word.Y && y <= word.Y + word.Height) <= 1;
        bool InData(OcrWordBox word)
        {
            var y = word.Y + word.Height / 2;
            return y >= layout.DataTop && y < layout.Bounds.Y + layout.Bounds.Height &&
                (y < layout.CompetingTop || y >= layout.CompetingBottom);
        }
        var left = OcrLayoutReader.GroupRows(ratioWords.Where(InData).Where(SingleRow));
        var right = OcrLayoutReader.GroupRows(stockWords.Where(InData).Where(SingleRow));
        for (var i = 0; i < centers.Length; i++)
        {
            var ratio = Match(left, centers[i]);
            if (ratio is not null)
            {
                try
                {
                    var value = OcrBookReader.NormalizeRatioCell(ratio, out _).Replace(" ", "").Replace(',', '.');
                    var unsigned = value.TrimStart('<', '>');
                    var operands = unsigned.Split(':');
                    var a = decimal.Parse(operands[0], CultureInfo.InvariantCulture);
                    var b = decimal.Parse(operands[1], CultureInfo.InvariantCulture);
                    if (a > 0 && b > 0)
                    {
                        ratios[i][pass] = a.ToString("G29", CultureInfo.InvariantCulture) + ":" + b.ToString("G29", CultureInfo.InvariantCulture);
                        ratioSpellings[i][pass] = unsigned;
                        if (value.StartsWith('<') || value.StartsWith('>'))
                            markers.Add(new(value[..1], layout.Bounds.X, centers[i] - layout.FontHeight / 2, layout.FontHeight / 2, layout.FontHeight));
                    }
                }
                catch (Exception ex) when (ex is FormatException or OverflowException) { }
            }
            var stock = Match(right, centers[i]);
            if (stock is not null && StockCell().IsMatch(stock))
            {
                var digits = stock.Replace(" ", "").Replace(",", "").Replace("\u00a0", "").Replace("\u202f", "");
                if (long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
                    stocks[i][pass] = value.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    public OcrBookRead Read(IEnumerable<OcrWordBox> knownMarkers)
    {
        if (centers.Length == 0) throw LocalizedError.Create(text => new FormatException(text), "Engine.OcrRowsMissing");
        var evidence = knownMarkers.Concat(markers).ToArray();
        var left = new List<OcrWordBox>();
        var right = new List<OcrWordBox>();
        for (var i = 0; i < centers.Length; i++)
        {
            var winner = Winner(ratios[i], i, L10n.Get("Engine.RatioField"));
            var spellings = ratios[i].Where(p => p.Value == winner).Select(p => ratioSpellings[i][p.Key].Split(':')).ToArray();
            // Equivalent numbers vote together, but retain the least precise
            // observed decimal spelling so downstream uncertainty cannot shrink.
            var ratio = LeastPrecise(spellings.Select(p => p[0])) + ":" + LeastPrecise(spellings.Select(p => p[1]));
            var stock = Winner(stocks[i], i, "Stock");
            ratio = OcrBookReader.PreserveAggregateMarker(ratio,
                evidence.Where(w => Math.Abs(w.Y + w.Height / 2 - centers[i]) <= layout.FontHeight * .7));
            left.Add(new(ratio, layout.Bounds.X, centers[i] - layout.FontHeight / 2,
                layout.SplitX - layout.Bounds.X, layout.FontHeight));
            right.Add(new(stock, layout.SplitX, centers[i] - layout.FontHeight / 2,
                layout.Bounds.X + layout.Bounds.Width - layout.SplitX, layout.FontHeight));
        }
        var read = OcrBookReader.Read(layout, left, right);
        if (read.Text.Split('\n').Length - 2 != centers.Length)
            throw LocalizedError.Create(text => new FormatException(text), "Engine.OcrRowLost");
        return read;
    }

    public IReadOnlyList<UnresolvedOcrRow> UnresolvedRows() => centers.Select((y, i) =>
        new UnresolvedOcrRow(i, y, TryWinner(ratios[i]) is null, TryWinner(stocks[i]) is null))
        .Where(r => r.NeedsRatio || r.NeedsStock).ToArray();

    // Keep corroborated fields when another cell fails. Question marks are
    // deliberately not valid import syntax: a partial book cannot set prices.
    public string ReadDraft(IEnumerable<OcrWordBox> knownMarkers)
    {
        var evidence = knownMarkers.Concat(markers).ToArray();
        var output = new List<string>();
        Append("Available Trades", layout.DataTop, layout.CompetingTop);
        Append("Competing Trades", layout.CompetingBottom, layout.Bounds.Y + layout.Bounds.Height);
        if (!output.Any(s => s.Contains('?'))) output.Add("?");
        return string.Join(Environment.NewLine, output);

        void Append(string title, double top, double bottom)
        {
            output.Add(title);
            for (var i = 0; i < centers.Length; i++)
            {
                if (centers[i] < top || centers[i] >= bottom) continue;
                var winner = TryWinner(ratios[i]);
                var ratio = "?";
                if (winner is not null)
                {
                    var spellings = ratios[i].Where(p => p.Value == winner).Select(p => ratioSpellings[i][p.Key].Split(':')).ToArray();
                    ratio = LeastPrecise(spellings.Select(p => p[0])) + ":" + LeastPrecise(spellings.Select(p => p[1]));
                }
                try
                {
                    ratio = OcrBookReader.PreserveAggregateMarker(ratio,
                        evidence.Where(w => Math.Abs(w.Y + w.Height / 2 - centers[i]) <= layout.FontHeight * .7));
                }
                catch (FormatException) { ratio = "?"; }
                output.Add(ratio + " " + (TryWinner(stocks[i]) ?? "?"));
            }
        }
    }

    private string? Match(IReadOnlyList<IReadOnlyList<OcrWordBox>> rows, double y)
    {
        var matches = rows.Where(r =>
        {
            var center = r.Average(w => w.Y + w.Height / 2);
            var distance = Math.Abs(center - y);
            // Each observation belongs to exactly one nearest physical row.
            return distance <= layout.FontHeight * .8 &&
                centers.Count(other => Math.Abs(center - other) <= distance + .01) == 1;
        }).ToArray();
        return matches.Length == 1 ? string.Join(" ", matches[0].Select(w => w.Text)).Trim() : null;
    }

    private static string Winner(Dictionary<string, string> observations, int row, string field)
    {
        return TryWinner(observations) ?? throw LocalizedError.Create(text => new FormatException(text), "Engine.OcrNoConsensus", field, row + 1);
    }

    private static string? TryWinner(Dictionary<string, string> observations)
    {
        var ranked = observations.Values.GroupBy(v => v).OrderByDescending(g => g.Count()).ToArray();
        if (ranked.Length == 0 || ranked[0].Count() < 2 || ranked[0].Count() * 2 <= observations.Count)
            return null;
        return ranked[0].Key;
    }

    private static string LeastPrecise(IEnumerable<string> values) => values.OrderBy(v =>
        v.IndexOf('.') is var dot && dot >= 0 ? v.Length - dot - 1 : int.MaxValue).First();

    [GeneratedRegex(@"^\d[\d ,\u00a0\u202f]*$")] private static partial Regex StockCell();
}
