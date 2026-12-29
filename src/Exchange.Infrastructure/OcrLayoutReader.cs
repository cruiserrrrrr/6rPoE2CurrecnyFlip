namespace Exchange.Infrastructure;

public sealed record OcrWordBox(string Text, double X, double Y, double Width, double Height);

public static class OcrLayoutReader
{
    public static IReadOnlyList<IReadOnlyList<OcrWordBox>> TableRows(TableLayout layout, IEnumerable<OcrWordBox> input)
    {
        var words = input.Where(w => w.X >= layout.Bounds.X &&
            w.X + w.Width <= layout.Bounds.X + layout.Bounds.Width).ToArray();
        var heights = words.Where(w => w.Text.Any(char.IsDigit) && w.Height > 0 &&
            w.Y + w.Height / 2 >= layout.DataTop &&
            (w.Y + w.Height / 2 < layout.CompetingTop || w.Y + w.Height / 2 >= layout.CompetingBottom))
            .Select(w => w.Height).Order().ToArray();
        var typicalHeight = heights.Length > 0 ? heights[(heights.Length - 1) / 2] : layout.FontHeight;
        // A vertically merged stock box is not a physical row halfway between
        // its neighbours. Locate rows using normal-height text; pixel recovery
        // can still locate a row whose separate text boxes were all lost.
        var rows = GroupRows(words.Where(w => w.Height <= typicalHeight * 1.6));
        IEnumerable<IReadOnlyList<OcrWordBox>> Section(double top, double bottom) => rows.Where(row =>
            row.Average(w => w.Y + w.Height / 2) >= top && row.Average(w => w.Y + w.Height / 2) < bottom &&
            !row.Any(w => w.Text.Equals("Ratio", StringComparison.OrdinalIgnoreCase) ||
                w.Text.Equals("Stock", StringComparison.OrdinalIgnoreCase))).Take(6);
        // "78" can initially look like "is". Text inside a data row still
        // provides its position; requiring a recognized digit would erase it.
        return Section(layout.DataTop, layout.CompetingTop)
            .Concat(Section(layout.CompetingBottom, layout.Bounds.Y + layout.Bounds.Height)).ToArray();
    }

    // Windows OCR may return whole columns as separate lines. Reconstruct physical
    // rows from word boxes so a stock cannot silently attach to the wrong ratio.
    public static string ReconstructRows(IEnumerable<OcrWordBox> input)
        => string.Join(Environment.NewLine, GroupRows(input).Select(row => string.Join(" ", row.Select(w => w.Text))));

    public static IReadOnlyList<IReadOnlyList<OcrWordBox>> GroupRows(IEnumerable<OcrWordBox> input)
    {
        var words = input.Where(w => !string.IsNullOrWhiteSpace(w.Text) && w.Height > 0).ToArray();
        if (words.Length == 0) return [];
        var heights = words.Select(w => w.Height).Order().ToArray();
        var tolerance = Math.Max(2, heights[heights.Length / 2] * .6);
        var rows = new List<List<OcrWordBox>>();
        foreach (var word in words.OrderBy(w => w.Y + w.Height / 2))
        {
            var center = word.Y + word.Height / 2;
            var row = rows.LastOrDefault();
            if (row is null || Math.Abs(row.Average(w => w.Y + w.Height / 2) - center) > tolerance)
                rows.Add([word]);
            else row.Add(word);
        }
        return rows.Select(row => (IReadOnlyList<OcrWordBox>)row.OrderBy(w => w.X).ToArray()).ToArray();
    }
}
