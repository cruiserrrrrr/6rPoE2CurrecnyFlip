using Exchange.Core.Localization;
namespace Exchange.Infrastructure;

public sealed record StructuredExchangeRead(string Have, string Want, string Table,
    ExchangeScreenLayout Layout, IReadOnlyList<OcrWordBox> Words, string Engine = "RapidOCR / PP-OCRv4",
    string? Warning = null);

// Layout and validation are independent of the recognition engine. No currency
// names, prices, row values or screenshot coordinates live in this pipeline.
public static class StructuredExchangeReader
{
    public static async Task<StructuredExchangeRead?> TryReadAsync(int width, int height,
        Func<ScreenRegion, double, Task<IReadOnlyList<OcrWordBox>>> read,
        Action<IReadOnlyList<OcrWordBox>>? inspect = null,
        Func<TableLayout, IReadOnlyList<OcrWordBox>, IReadOnlyList<IReadOnlyList<OcrWordBox>>>? recoverRows = null,
        Func<ScreenRegion, double, Task<IReadOnlyList<OcrWordBox>>>? readSymbols = null)
    {
        var words = await read(new(0, 0, width, height), 1);
        inspect?.Invoke(words);
        var layout = ExchangeScreenLocator.Locate(words, width, height);
        if (layout is null && ExchangeScreenLocator.LocateTable(words, width, height) is { } table)
        {
            foreach (var region in ExchangeScreenLocator.PairHeaderSearchRegions(table, width, height))
                words = words.Concat(await read(region, 2)).ToArray();
            layout = ExchangeScreenLocator.Locate(words, width, height);
        }
        if (layout is null) return null;
        var have = await Name(layout.Have);
        var want = await Name(layout.Want);
        var passes = new List<IReadOnlyList<OcrWordBox>>();
        var columns = new Dictionary<(int Pass, ScreenRegion Region), IReadOnlyList<OcrWordBox>>();
        // Crop the table independently of the currency controls. Two scales
        // corroborate each cell; a third is used only if agreement is missing.
        foreach (var scale in new[] { 2d, 3d, 1d })
        {
            passes.Add(await read(layout.Table.Bounds, scale));
            if (passes.Count < 2) continue;
            var combined = passes.SelectMany(p => p).ToArray();
            var refined = ExchangeScreenLocator.LocateTable(combined, width, height) ?? layout.Table;
            var rows = recoverRows?.Invoke(refined, combined) ?? OcrLayoutReader.TableRows(refined, combined);
            var agreement = new OcrBookConsensus(refined, rows);
            var markers = OcrBookReader.AggregateMarkers(words.Concat(combined)
                .Where(w => w.X >= refined.Bounds.X && w.X + w.Width <= refined.SplitX)).ToList();
            for (var n = 0; n < passes.Count; n++)
            {
                var observed = passes[n];
                // A detector may merge the two numeric columns into one box.
                // Re-read their pixels separately instead of splitting digits.
                var merged = observed.Where(w => w.Text.Any(char.IsDigit) && w.X < refined.SplitX &&
                    w.X + w.Width > refined.SplitX && w.Y + w.Height / 2 >= refined.DataTop).ToArray();
                var affected = rows.Select(Center).Where(y => merged.Any(w =>
                    Math.Abs(w.Y + w.Height / 2 - y) <= refined.FontHeight * .8)).ToArray();
                if (affected.Length > 0)
                {
                    var split = (int)Math.Round(refined.SplitX);
                    var left = refined.Bounds with { Width = split - refined.Bounds.X };
                    var right = refined.Bounds with { X = split, Width = refined.Bounds.X + refined.Bounds.Width - split };
                    var pieces = new List<OcrWordBox>();
                    foreach (var region in new[] { left, right })
                    {
                        if (!columns.TryGetValue((n, region), out var column))
                            columns[(n, region)] = column = await read(region, new[] { 2d, 3d, 1d }[n]);
                        pieces.AddRange(column);
                    }
                    // A retry for one merged row must not replace good cells
                    // elsewhere in the table: column OCR can merge vertically.
                    bool Affected(OcrWordBox w) => affected.Any(y =>
                        Math.Abs(w.Y + w.Height / 2 - y) <= refined.FontHeight * .8);
                    observed = observed.Where(w => !Affected(w)).Concat(pieces.Where(Affected)).ToArray();
                }
                agreement.Add("rapid-" + n,
                    observed.Where(w => w.X >= refined.Bounds.X && w.X + w.Width <= refined.SplitX)
                        .Select(w => w with { Text = NormalizeMarker(w.Text) }),
                    observed.Where(w => w.X >= refined.SplitX && w.X + w.Width <= refined.Bounds.X + refined.Bounds.Width)
                        .Select(w => w with { Text = NormalizeStock(w.Text) }));
            }
            if (passes.Count == 3)
            {
                // A detector can merge a whole vertical run of short stocks.
                // Isolate only unresolved physical rows, keeping the complete
                // row width as detection context and excluding neighbour ink.
                var centers = rows.Select(Center).Order().ToArray();
                foreach (var pending in agreement.UnresolvedRows())
                {
                    var y = pending.Center;
                    var gap = centers.Where(c => c != y).Select(c => Math.Abs(c - y)).DefaultIfEmpty(refined.FontHeight * 2).Min();
                    var previous = centers.Where(c => c < y).DefaultIfEmpty(y - gap).Max();
                    var next = centers.Where(c => c > y).DefaultIfEmpty(y + gap).Min();
                    // DataTop is a center-line classification boundary, not a
                    // pixel crop boundary. Clipping there can turn 365 into 305.
                    var top = (int)Math.Ceiling(Math.Max(0, Math.Max((previous + y) / 2, y - refined.FontHeight * .8)));
                    var bottom = (int)Math.Floor(Math.Min(height, Math.Min((next + y) / 2, y + refined.FontHeight * .8)));
                    if (bottom <= top) continue;
                    var region = new ScreenRegion(refined.Bounds.X, top, refined.Bounds.Width, bottom - top);
                    foreach (var rowScale in new[] { 2d, 3d })
                    {
                        var cells = await read(region, rowScale);
                        agreement.Add($"row-{pending.Index}-{rowScale}",
                            cells.Where(w => pending.NeedsRatio && w.X >= refined.Bounds.X && w.X + w.Width <= refined.SplitX)
                                .Select(w => w with { Text = NormalizeMarker(w.Text) }),
                            cells.Where(w => pending.NeedsStock && w.X >= refined.SplitX && w.X + w.Width <= refined.Bounds.X + refined.Bounds.Width)
                                .Select(w => w with { Text = NormalizeStock(w.Text) }));
                    }
                }
            }
            try
            {
                // A tiny leading chevron can disappear from an otherwise
                // perfect table pass. Read the actual final ratio cell of each
                // side separately; never infer aggregation from its position,
                // price, or stock. Only the glyph is taken from these retries.
                foreach (var tail in rows.GroupBy(r => Center(r) < refined.CompetingTop)
                             .Select(g => g.OrderBy(Center).Last()))
                {
                    var y = Center(tail);
                    if (markers.Any(w => Math.Abs(w.Y + w.Height / 2 - y) <= refined.FontHeight * .8)) continue;
                    var gap = rows.Where(r => !ReferenceEquals(r, tail)).Select(r => Math.Abs(Center(r) - y))
                        .DefaultIfEmpty(refined.FontHeight * 2).Min();
                    // The detector needs vertical context around a small glyph.
                    // Crop with padding, then reject observations on other rows.
                    var half = refined.FontHeight * 1.2;
                    var top = Math.Max(0, (int)Math.Floor(y - half));
                    var bottom = Math.Min(height, (int)Math.Ceiling(y + half));
                    var cell = new ScreenRegion(refined.Bounds.X, top,
                        (int)Math.Ceiling(refined.SplitX) - refined.Bounds.X, bottom - top);
                    var observations = new List<string>();
                    var readers = readSymbols is null ? new[] { read } : new[] { read, readSymbols };
                    foreach (var reader in readers)
                    {
                        foreach (var size in new[] { 2d, 3d })
                        {
                            var cellWords = (await reader(cell, size))
                                .Where(w => Math.Abs(w.Y + w.Height / 2 - y) < Math.Min(gap / 2, refined.FontHeight))
                                .Select(w => w with { Text = NormalizeMarker(w.Text) });
                            var marked = OcrBookReader.PreserveAggregateMarker("1:1", OcrBookReader.AggregateMarkers(cellWords));
                            // No glyph from the detector is not evidence that a
                            // dim glyph is absent. Only actual signs can vote.
                            if (marked[0] is '<' or '>') observations.Add(marked[..1]);
                        }
                        if (observations.Distinct().Count() > 1) throw LocalizedError.Create(text => new FormatException(text), "Engine.AggregateConflict");
                        if (observations.Count >= 2) break;
                    }
                    if (observations.Count == 1) throw LocalizedError.Create(text => new FormatException(text), "Engine.AggregateUnconfirmed");
                    if (observations.Count >= 2)
                        markers.Add(new(observations[0], cell.X, y - refined.FontHeight / 2, 1, refined.FontHeight));
                }
                var result = agreement.Read(markers);
                return new(have, want, result.Text, layout with { Table = refined }, combined,
                    Warning: have.Length == 0 || want.Length == 0 ? L10n.Get("Engine.CurrencyUnconfirmed") : null);
            }
            catch (FormatException error)
            {
                if (passes.Count == 3)
                    return new(have, want, agreement.ReadDraft(markers), layout with { Table = refined }, combined,
                        Warning: error.Message + L10n.Get("Engine.FieldsKept"));
            }
        }
        return null;

        async Task<string> Name(ScreenRegion region)
        {
            var initial = await read(region, 2);
            // Locate the text's own left edge. Currency icons can contain tier
            // numerals that the detector joins to the second line of a name.
            var firstRow = OcrLayoutReader.GroupRows(initial)
                .FirstOrDefault(r => r.Any(w => w.Text.Count(char.IsLetter) >= 3));
            var firstText = firstRow?.FirstOrDefault(w => w.Text.Count(char.IsLetter) >= 3);
            if (firstText is not null)
            {
                var left = Math.Max(region.X, (int)Math.Floor(firstText.X) - 2);
                region = region with { X = left, Width = region.X + region.Width - left };
            }
            var candidates = new List<string>();
            foreach (var scale in new[] { 2d, 3d })
                candidates.Add(OcrCurrencyReader.FromWords(await read(region, scale), region));
            return OcrCurrencyReader.Resolve(candidates);
        }
    }

    private static double Center(IReadOnlyList<OcrWordBox> row) => row.Average(w => w.Y + w.Height / 2);

    public static string NormalizeMarker(string text)
    {
        var t = text.Trim();
        return t.StartsWith('(') ? "<" + t[1..] : t.StartsWith(')') ? ">" + t[1..] : t;
    }

    public static string NormalizeStock(string text)
    {
        // Stock is an integer column. Only complete three-digit grouping is
        // normalized; decimal-looking fragments and missing digits stay invalid.
        var t = text.Trim();
        return System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d{1,3}(?:\.\d{3})+$") ? t.Replace(".", "") : t;
    }
}
