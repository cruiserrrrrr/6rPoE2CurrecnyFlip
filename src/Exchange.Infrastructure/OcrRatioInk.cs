namespace Exchange.Infrastructure;

// Veto OCR readings that contradict clearly separated ink. This never supplies
// a missing digit or decimal point: ambiguous geometry leaves OCR unchanged.
public static class OcrRatioInk
{
    public static bool IsConsistent(string text, bool[] ink, int width, int height)
    {
        string normalized;
        try { normalized = OcrBookReader.NormalizeRatioCell(text, out _).Replace(" ", "").Replace(',', '.'); }
        catch (FormatException) { return true; }
        // Aggregate rows are excluded from executable depth; their chevrons can
        // be as tall as digits and must not be counted as part of an operand.
        if (normalized.StartsWith('<') || normalized.StartsWith('>')) return true;
        var operands = normalized.Split(':');
        var columns = new List<List<ScreenRegion>>();
        foreach (var component in OcrPixelRows.Components(ink, width, height)
                     .Where(c => c.Y > 0 && c.Y + c.Height < height).OrderBy(c => c.X))
        {
            if (columns.Count == 0 || component.X >= columns[^1].Max(c => c.X + c.Width)) columns.Add([]);
            columns[^1].Add(component);
        }
        var boxes = columns.Select(Bounds).ToArray();
        var tall = boxes.Where(c => c.Height >= height * .3).Select(c => c.Height).DefaultIfEmpty().Max();
        if (tall == 0) return true;
        var colons = Enumerable.Range(0, columns.Count).Where(i =>
        {
            var parts = columns[i].Where(c => c.Width * c.Height >= 2).ToArray();
            return parts.Length == 2 && parts.All(c => c.Height <= tall * .3) &&
                   boxes[i].Height >= tall * .3 && boxes[i].Height < tall * .7;
        }).ToArray();
        if (colons.Length != 1) return true;
        var separator = colons[0];
        return Check(0, separator, operands[0]) && Check(separator + 1, boxes.Length, operands[1]);

        bool Check(int start, int end, string operand)
        {
            var digits = Enumerable.Range(start, end - start).Where(i => boxes[i].Height >= tall * .7).ToArray();
            if (digits.Length == 0) return true;
            var top = digits.Min(i => boxes[i].Y);
            var bottom = digits.Max(i => boxes[i].Y + boxes[i].Height);
            if (digits.Any(i => boxes[i].Y > top + tall * .3 || boxes[i].Y + boxes[i].Height < bottom - tall * .3)) return true;
            var points = new List<int>();
            for (var i = digits[0] + 1; i < digits[^1]; i++)
            {
                if (digits.Contains(i)) continue;
                var b = boxes[i];
                if (b.Y + b.Height <= top + tall * .65) continue; // Speck above the baseline.
                if (b.Height > tall * .35 || b.Width > tall * .35) return true;
                if (b.Width >= tall * .06 && b.Height >= tall * .06 && b.Y >= top + tall * .65)
                    points.Add(digits.Count(d => d < i));
            }
            if (points.Count > 1) return true;
            if (operand.Count(char.IsDigit) != digits.Length) return false;
            // A missing ink point is inconclusive (thresholding can erase it).
            // A visible baseline point between digits must be present in OCR.
            return points.Count == 0 || operand.IndexOf('.') == points[0];
        }
    }

    private static ScreenRegion Bounds(List<ScreenRegion> parts)
    {
        var left = parts.Min(c => c.X); var top = parts.Min(c => c.Y);
        return new(left, top, parts.Max(c => c.X + c.Width) - left, parts.Max(c => c.Y + c.Height) - top);
    }
}
