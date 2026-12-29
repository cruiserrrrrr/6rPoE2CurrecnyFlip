namespace Exchange.Infrastructure;

// Text geometry only: these components locate ink, never identify its value.
public static class OcrPixelRows
{
    public static int CountDigitColumns(bool[] ink, int width, int height)
    {
        // A faint digit may have disconnected upper/lower strokes. Merge ink
        // with overlapping x ranges before measuring the height of each glyph.
        var components = Components(ink, width, height)
            .Where(c => c.Y > 0 && c.Y + c.Height < height && c.Height >= Math.Max(2, height * .1))
            .OrderBy(c => c.X).ToArray();
        var columns = new List<ScreenRegion>();
        foreach (var component in components)
        {
            if (columns.Count == 0 || component.X >= columns[^1].X + columns[^1].Width)
            {
                columns.Add(component);
                continue;
            }
            var old = columns[^1];
            var top = Math.Min(old.Y, component.Y);
            columns[^1] = new(old.X, top,
                Math.Max(old.X + old.Width, component.X + component.Width) - old.X,
                Math.Max(old.Y + old.Height, component.Y + component.Height) - top);
        }
        var tall = columns.Where(c => c.Height >= height * .3).ToArray();
        return tall.Length == 0 ? 0 : tall.Count(c => c.Height >= tall.Max(g => g.Height) * .65);
    }

    public static IReadOnlyList<ScreenRegion> Components(bool[] ink, int width, int height)
    {
        if (ink.Length != width * height) throw new ArgumentException("Invalid raster dimensions.");
        var seen = new bool[ink.Length];
        var result = new List<ScreenRegion>();
        var stack = new Stack<int>();
        for (var start = 0; start < ink.Length; start++)
        {
            if (seen[start] || !ink[start]) continue;
            stack.Push(start); seen[start] = true;
            var left = width; var right = 0; var top = height; var bottom = 0;
            while (stack.TryPop(out var pixel))
            {
                var x = pixel % width; var y = pixel / width;
                left = Math.Min(left, x); right = Math.Max(right, x + 1);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y + 1);
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var nx = x + dx; var ny = y + dy;
                    if (nx < 0 || nx >= width || ny < 0 || ny >= height) continue;
                    var next = ny * width + nx;
                    if (!seen[next] && ink[next]) { seen[next] = true; stack.Push(next); }
                }
            }
            result.Add(new(left, top, right - left, bottom - top));
        }
        return result;
    }

    public static IReadOnlyList<IReadOnlyList<OcrWordBox>> Recover(TableLayout layout,
        IReadOnlyList<OcrWordBox> words, byte[] bgra)
    {
        var bounds = layout.Bounds;
        if (bgra.Length != bounds.Width * bounds.Height * 4) throw new ArgumentException("Invalid table raster.");
        var rows = OcrLayoutReader.TableRows(layout, words).ToList();
        var light = Enumerable.Range(0, bgra.Length / 4).Count(i => Luma(i) > 160);
        var darkInk = light > bgra.Length / 8;
        var font = layout.FontHeight;
        var headers = words.Where(w => w.Text.Equals("Ratio", StringComparison.OrdinalIgnoreCase) ||
            w.Text.Equals("Stock", StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var threshold in new[] { 100, 120 })
        {
            var ink = Enumerable.Range(0, bgra.Length / 4).Select(i => darkInk ? Luma(i) < threshold : Luma(i) >= threshold).ToArray();
            var glyphs = Components(ink, bounds.Width, bounds.Height)
                .Where(c => c.Height >= font * .55 && c.Height <= font * 1.5 && c.Width >= 2 && c.Width <= font * 2)
                .Select(c => new OcrWordBox("?", bounds.X + c.X, bounds.Y + c.Y, c.Width, c.Height)).ToArray();
            foreach (var row in OcrLayoutReader.GroupRows(glyphs))
            {
                var y = row.Average(w => w.Y + w.Height / 2);
                if (!(y >= layout.DataTop && y < layout.CompetingTop || y >= layout.CompetingBottom && y < bounds.Y + bounds.Height)) continue;
                if (headers.Any(w => Math.Abs(w.Y + w.Height / 2 - y) <= font)) continue;
                // Require visible tall glyphs in both columns, not an extrapolated
                // row pitch or a presumed six rows. A ratio needs two operands.
                if (row.Count(w => w.X + w.Width <= layout.SplitX) < 2 || !row.Any(w => w.X >= layout.SplitX)) continue;
                if (rows.Any(r => Math.Abs(r.Average(w => w.Y + w.Height / 2) - y) <= font * .8)) continue;
                rows.Add(row);
            }
        }
        return rows.Where(r => r.Average(w => w.Y + w.Height / 2) < layout.CompetingTop).OrderBy(Center).Take(6)
            .Concat(rows.Where(r => r.Average(w => w.Y + w.Height / 2) >= layout.CompetingBottom).OrderBy(Center).Take(6)).ToArray();

        int Luma(int i) => (bgra[i * 4 + 2] * 299 + bgra[i * 4 + 1] * 587 + bgra[i * 4] * 114) / 1000;
        static double Center(IReadOnlyList<OcrWordBox> r) => r.Average(w => w.Y + w.Height / 2);
    }
}
