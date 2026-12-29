using System.Text.RegularExpressions;

namespace Exchange.Infrastructure;

public sealed record ScreenRegion(int X, int Y, int Width, int Height);
public sealed record TableLayout(ScreenRegion Bounds, double SplitX, double DataTop,
    double CompetingTop, double CompetingBottom, double FontHeight);
public sealed record ExchangeScreenLayout(ScreenRegion Have, ScreenRegion Want, TableLayout Table);

public static partial class ExchangeScreenLocator
{
    public static ExchangeScreenLayout? Locate(IReadOnlyList<OcrWordBox> words, int width, int height)
    {
        var have = Anchor(words, "ihave", "have");
        var want = Anchor(words, "iwant", "want");
        var table = LocateTable(words, width, height);
        if (have is null || want is null || table is null) return null;
        var separation = CenterX(have) - CenterX(want);
        if (separation < Math.Max(have.Height, want.Height) * 5 ||
            Math.Abs(CenterY(have) - CenterY(want)) > Math.Max(have.Height, want.Height) * 2) return null;

        ScreenRegion NameRegion(OcrWordBox label)
        {
            // Stop before the neighbouring quantity input, which shares the
            // currency name's baseline and must not become part of its name.
            var half = separation * .23;
            // A dim tab may be read as a short fragment. Its measured glyph
            // height must not shrink the name crop to an empty strip.
            var font = Math.Max(Math.Max(have.Height, want.Height), table.FontHeight);
            var top = CenterY(label) + font * .4;
            return Clamp(CenterX(label) - half, top, half * 2, font * 4, width, height);
        }
        return new(NameRegion(have), NameRegion(want), table);
    }

    public static ScreenRegion? MissingPairHeaderRegion(IReadOnlyList<OcrWordBox> words, int width, int height)
    {
        var have = Anchor(words, "ihave", "have");
        var want = Anchor(words, "iwant", "want");
        var available = Anchor(words, "availabletrades");
        if ((have is null) == (want is null) || available is null) return null;
        var known = (have ?? want)!;
        if (Math.Abs(CenterX(known) - CenterX(available)) < known.Height * 5) return null;
        // Only a search region: the missing label still has to be read by OCR.
        // Do not infer the selected currency from this mirror position.
        var target = CenterX(available) * 2 - CenterX(known);
        var font = Math.Max(known.Height, available.Height);
        return Clamp(target - font * 7, known.Y - font * .7, font * 14, font * 3, width, height);
    }

    public static TableLayout? LocateTable(IReadOnlyList<OcrWordBox> words, int width, int height)
    {
        var available = Anchor(words, "availabletrades");
        if (available is null) return LocateSingleTable(words, width, height);
        var competing = Anchor(words.Where(w => w.Y > available.Y + available.Height).ToArray(), "competingtrades");
        if (competing is null) return LocateSingleTable(words, width, height);
        if (Math.Abs(CenterX(competing) - CenterX(available)) > available.Width) return null;
        var font = Math.Max(available.Height, competing.Height);
        var headers = words.Where(w => w.Y >= available.Y + available.Height * .6 &&
            w.Y < competing.Y && Math.Abs(CenterX(w) - CenterX(available)) < available.Width).ToArray();
        var ratio = Anchor(headers, "ratio");
        var stock = Anchor(headers, "stock");
        if (ratio is null || stock is null || stock.X <= ratio.X ||
            Math.Abs(CenterY(ratio) - CenterY(stock)) > font) return null;
        // Include the leading < / > on the aggregated final level as well.
        var left = Math.Min(available.X, ratio.X - font * 2);
        var right = Math.Max(available.X + available.Width, stock.X + stock.Width + font * 2.5);
        var dataTop = Math.Max(ratio.Y + ratio.Height, stock.Y + stock.Height) + font * .15;
        // Prefer the actual whitespace between numeric cells. Centered column
        // headings alone can put a cut through the trailing 1 or a long Stock.
        var gaps = OcrLayoutReader.GroupRows(words.Where(w => CenterY(w) > dataTop && CenterY(w) < competing.Y &&
            w.X >= left && w.X + w.Width <= right)).Select(row => row.Zip(row.Skip(1))
                .Where(p => p.Second.X - p.First.X - p.First.Width > font * .6 &&
                    p.First.Text.Any(char.IsDigit) && p.Second.Text.Any(char.IsDigit))
                .Select(p => (Size: p.Second.X - p.First.X - p.First.Width,
                    Mid: (p.Second.X + p.First.X + p.First.Width) / 2))
                .Where(g => g.Mid > CenterX(ratio) && g.Mid < CenterX(stock) + font * .5)
                .OrderByDescending(g => g.Size).FirstOrDefault())
            .Where(g => g.Size > 0).Select(g => g.Mid).Order().ToArray();
        var split = gaps.Length > 0 ? gaps[gaps.Length / 2] : stock.X - font * .5;
        // The visible order book has up to six levels per side. Section extraction
        // below stops at the last actual row/tail; this is only an OCR search bound.
        var bottom = competing.Y + competing.Height + font * 14;
        var bounds = Clamp(left, available.Y - font * .3, right - left, bottom - available.Y + font * .3, width, height);
        return new(bounds, split, dataTop,
            competing.Y - font * .15, competing.Y + competing.Height + font * .15, font);
    }

    private static TableLayout? LocateSingleTable(IReadOnlyList<OcrWordBox> words, int width, int height)
    {
        var available = Anchor(words, "availabletrades");
        var competing = Anchor(words, "competingtrades");
        var title = available ?? competing;
        if (available is not null && competing is not null) return null;
        var have = Anchor(words, "ihave", "have");
        var want = Anchor(words, "iwant", "want");
        // PoE omits the Available title when it is the only side. Recognize
        // that layout only inside the exchange, never from an arbitrary table.
        if (title is null && (have is null || want is null)) return null;
        var candidates = words.Where(w => title is not null
            ? w.Y >= title.Y + title.Height * .6 && w.Y < title.Y + title.Height * 4
            : w.X > CenterX(want!) && w.X < CenterX(have!)).ToArray();
        var ratio = Anchor(candidates, "ratio");
        var stock = Anchor(candidates, "stock");
        if (ratio is null || stock is null || stock.X <= ratio.X) return null;
        var font = Math.Max(ratio.Height, stock.Height);
        if (Math.Abs(CenterY(ratio) - CenterY(stock)) > font) return null;
        // A second sub-header means this is not a single-side layout, even if
        // one section title was lost by OCR. Retry instead of merging both sides.
        if (words.Any(w => Key(w.Text) == "ratio" && w.Y > ratio.Y + font * 2 &&
                          Math.Abs(CenterX(w) - CenterX(ratio)) < font * 3)) return null;
        var left = Math.Min(title?.X ?? ratio.X, ratio.X - font * 2);
        var right = Math.Max(title is null ? 0 : title.X + title.Width, stock.X + stock.Width + font * 2.5);
        var top = (title?.Y ?? Math.Min(ratio.Y, stock.Y)) - font * .3;
        var dataTop = Math.Max(ratio.Y + ratio.Height, stock.Y + stock.Height) + font * .15;
        var bounds = Clamp(left, top, right - left, dataTop + font * 14 - top, width, height);
        var split = (ratio.X + ratio.Width + stock.X) / 2;
        var boundary = competing is not null ? dataTop : bounds.Y + bounds.Height;
        return new(bounds, split, dataTop, boundary, boundary, font);
    }

    public static IReadOnlyList<ScreenRegion> PairHeaderSearchRegions(TableLayout table, int width, int height)
    {
        // The tooltip moves independently of the currency controls. Search the
        // side columns over its whole vertical range, including above it; do
        // not assume that I Have / I Want sit above Available Trades. These are
        // only search bounds: both labels still have to be recognized.
        var center = table.Bounds.X + table.Bounds.Width / 2d;
        var offset = table.Bounds.Width * 1.35;
        var font = table.FontHeight;
        return new[] { center - offset, center + offset }
            .Select(x => Clamp(x - font * 8, 0,
                font * 16, table.Bounds.Y + table.Bounds.Height, width, height)).ToArray();
    }

    private static OcrWordBox? Anchor(IReadOnlyList<OcrWordBox> words, params string[] labels)
    {
        foreach (var first in words.OrderBy(w => w.Y).ThenBy(w => w.X))
        {
            var combined = first;
            var last = first;
            for (var count = 0; count < 4; count++)
            {
                if (labels.Contains(Key(combined.Text))) return combined;
                // Small game text can arrive as I / H / AVE, not only I / Have.
                var following = words.Where(w => w != last && w.X >= last.X + last.Width - 1 &&
                    w.X - last.X - last.Width <= Math.Max(last.Height, w.Height) * 2 &&
                    Math.Abs(CenterY(first) - CenterY(w)) <= Math.Max(first.Height, w.Height) * .65)
                    .OrderBy(w => w.X).FirstOrDefault();
                if (following is null) break;
                var top = Math.Min(combined.Y, following.Y);
                combined = new(combined.Text + " " + following.Text, first.X, top,
                    following.X + following.Width - first.X, Math.Max(combined.Y + combined.Height, following.Y + following.Height) - top);
                last = following;
            }
        }
        return null;
    }

    private static string Key(string value)
    {
        var key = Letters().Replace(value.ToLowerInvariant(), "");
        return key is "lhave" or "have" ? "have" : key is "lwant" or "want" ? "want" : key;
    }
    private static double CenterX(OcrWordBox word) => word.X + word.Width / 2;
    private static double CenterY(OcrWordBox word) => word.Y + word.Height / 2;
    private static ScreenRegion Clamp(double x, double y, double w, double h, int width, int height)
    {
        var left = (int)Math.Clamp(Math.Floor(x), 0, width - 1);
        var top = (int)Math.Clamp(Math.Floor(y), 0, height - 1);
        var right = (int)Math.Clamp(Math.Ceiling(x + w), left + 1, width);
        var bottom = (int)Math.Clamp(Math.Ceiling(y + h), top + 1, height);
        return new(left, top, right - left, bottom - top);
    }
    [GeneratedRegex("[^a-z]")] private static partial Regex Letters();
}
