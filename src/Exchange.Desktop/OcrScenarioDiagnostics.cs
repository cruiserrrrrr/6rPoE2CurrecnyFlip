using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Exchange.Core;
using Exchange.Desktop.Capture;
using Exchange.Infrastructure;

namespace Exchange.Desktop;

// Test-only entry point: generated quotes are never added to the user's market.
internal static class OcrScenarioDiagnostics
{
    private sealed record Scenario(string Name, string[] Available, string[] Competing,
        string Have = "Chaos Orb", string Want = "Divine Orb", double Scale = 1, double LabelY = 60,
        double TableY = 200, bool Dark = false);

    public static async Task<int> RunAsync(string folder, string gameFixture)
    {
        Directory.CreateDirectory(folder);
        Scenario[] cases =
        [
            new("single-digit", ["7 : 1 28"], ["9 : 1 648"]),
            new("inverse", ["1 : 7 28", "1 : 8 78", "<1 : 9 84000"],
                ["1 : 6 340", "1 : 5 648", ">1 : 4 996"]),
            new("decimal-denominators", ["1 : 7.25 28", "1 : 8.50 1200", "<1 : 9.75 84000"],
                ["1 : 6.50 340", "1 : 5.25 648", ">1 : 4.75 996"]),
            new("both-operands", ["2.50 : 3.75 1 200", "2 : 3 900", "<4 : 7 70 000"],
                ["3.75 : 2.50 340", "5 : 3 648", ">7 : 4 996"]),
            new("large-stock", ["1250 : 1 1 234 567", "1249 : 1 50 000", "1248 : 1 250", "1247 : 1 19", "1246 : 1 5", "<1246 : 1 9 876 543"],
                ["1251 : 1 1 000", "1252 : 1 900", "1253 : 1 12 345", "1254 : 1 20", "1255 : 1 7", ">1255 : 1 800 000"]),
            new("unequal-sides", ["7 : 1 28", "6.50 : 1 78", "6.36 : 1 70", "6.33 : 1 19", "6.25 : 1 300", "<6.25 : 1 84 688"],
                ["9 : 1 11"], "Greater Chaos Orb", "Perfect Chaos Orb"),
            new("empty-available", [], ["7 : 1 28", "8 : 1 78", ">9 : 1 84000"]),
            new("scaled-decimals", ["0.75 : 1 28", "0.50 : 1 78", "<0.25 : 1 84000"],
                ["1.25 : 1 340", "1.50 : 1 648", ">1.75 : 1 996"], Scale: 1.25),
            new("tooltip-above-tabs", ["1 : 362 1", "1 : 363 5", "<1 : 366 190"],
                ["1 : 361 361", "1 : 357 37 485", ">1 : 333 2724"], Want: "Omen of Light", LabelY: 260, TableY: 100),
            new("empty-competing", ["3 : 1 11", "2 : 1 1"], []),
            new("long-currency-name", ["1 : 10 5", "1 : 11 8"], ["1 : 9 108", "1 : 8 88"],
                Have: "Omen of Sinistral Necromancy", Want: "Perfect Orb of Augmentation"),
            new("repeated-digits", ["111 : 1 1111", "110 : 1 111", "101 : 1 11", "100 : 1 1"],
                ["112 : 1 777", "113 : 1 888", "114 : 1 999"]),
            new("decimal-comma", ["2,86 : 1 20", "2,75 : 1 11"], ["3,60 : 1 5", "3,67 : 1 9"]),
            new("dark-table", ["1 : 362 1", "1 : 363 5", "<1 : 366 190"],
                ["1 : 361 361", "1 : 357 37 485", ">1 : 333 2724"], Dark: true),
            new("reduced-layout", ["2.50 : 3.75 1 200", "2 : 3 900"],
                ["3.75 : 2.50 340", "5 : 3 648"], Scale: .75),
            new("double-size", ["2.86 : 1 20", "2.75 : 1 11"], ["3.60 : 1 5", "3.67 : 1 9"], Scale: 2)
        ];
        var reports = new List<object>();
        var failures = 0;
        foreach (var test in cases) await Check(test, Render(test));

        // These are explicitly labelled fixture variants, made with the actual
        // game pixels. They test positions/scale/operand order, not real prices.
        var fixture = new BitmapImage(new Uri(Path.GetFullPath(gameFixture)));
        string[] available = ["7 : 1 28", "6.50 : 1 78", "6.36 : 1 70", "6.33 : 1 19", "6.25 : 1 300", "<6.25 : 1 84 688"];
        string[] competing = ["8.90 : 1 340", "9 : 1 648", "9.09 : 1 11", "9.10 : 1 42", "9.30 : 1 20", ">9.30 : 1 996"];
        await Check(new("game-moved", available, competing, Want: "Armourer's Scrap"), Move(fixture, 120, 55, 1));
        await Check(new("game-enlarged", available, competing, Want: "Armourer's Scrap"), Move(fixture, 0, 0, 1.25));
        string Invert(string row)
        {
            var parts = row.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var sign = parts[0][0] is '<' or '>' ? parts[0][..1] : "";
            return $"{sign}{parts[2]} : {parts[0].TrimStart('<', '>')} {string.Join(' ', parts.Skip(3))}";
        }
        await Check(new("game-inverse-glyphs", available.Select(Invert).ToArray(), competing.Select(Invert).ToArray(),
            Want: "Armourer's Scrap"), ReverseGameOperands(fixture));
        await File.WriteAllTextAsync(Path.Combine(folder, "result.json"), JsonSerializer.Serialize(new
        {
            status = failures == 0 ? "passed" : "failed", total = reports.Count, failures, cases = reports
        }));
        return failures == 0 ? 0 : 1;

        async Task Check(Scenario test, BitmapSource bitmap)
        {
            var directory = Path.Combine(folder, test.Name);
            Directory.CreateDirectory(directory);
            WindowsOcr.DiagnosticDirectory = directory;
            Save(bitmap, Path.Combine(directory, "input.png"));
            try
            {
                var scans = new List<IReadOnlyList<OcrWordBox>>();
                var read = await AutomaticExchangeReader.TryReadAsync(bitmap, scans.Add);
                await File.WriteAllTextAsync(Path.Combine(directory, "detection.json"), JsonSerializer.Serialize(scans));
                await File.WriteAllTextAsync(Path.Combine(directory, "read.json"), JsonSerializer.Serialize(read));
                if (read is null) throw new InvalidDataException("Exchange not located.");
                if (read.Have != test.Have || read.Want != test.Want)
                    throw new InvalidDataException($"Incorrect pair: {read.Have} / {read.Want}");
                var expected = Parse("Available Trades\n" + string.Join('\n', test.Available) +
                    "\nCompeting Trades\n" + string.Join('\n', test.Competing));
                var actual = Parse(read.Table);
                static object[] Values(IEnumerable<BookRow> rows) => rows.Select(r => (object)(r.Ratio, r.Stock, r.Aggregate)).ToArray();
                if (!Values(actual.Available).SequenceEqual(Values(expected.Available)) ||
                    !Values(actual.Competing).SequenceEqual(Values(expected.Competing)))
                    throw new InvalidDataException("Numbers or aggregate markers changed: " + read.Table);
                reports.Add(new { test.Name, status = "passed", rows = test.Available.Length + test.Competing.Length, read.Note });
            }
            catch (Exception ex)
            {
                failures++;
                reports.Add(new { test.Name, status = "failed", error = ex.ToString() });
            }
        }
    }

    private static BookSnapshot Parse(string text) => BookTextParser.Parse(text, "test-have", "test-want", "OCR test", DateTimeOffset.UtcNow);

    private static BitmapSource Render(Scenario test)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(test.Dark ? Brushes.Black : Brushes.White, null, new Rect(0, 0, 2000, 1050));
            void Text(string text, double x, double y) => context.DrawText(new FormattedText(text,
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Arial"), 26,
                test.Dark ? Brushes.Wheat : Brushes.Black, 1), new Point(x, y));
            Text("I Want", 180, test.LabelY); Text("I Have", 1550, test.LabelY);
            Text(test.Want, 100, test.LabelY + 50); Text(test.Have, 1400, test.LabelY + 50);
            void Section(string title, double y, string[] rows)
            {
                Text(title, 640, y); Text("Ratio", 620, y + 40); Text("Stock", 850, y + 40);
                for (var n = 0; n < rows.Length; n++)
                {
                    var parts = rows[n].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    Text(string.Join(' ', parts.Take(3)), 600, y + 80 + n * 40);
                    Text(string.Join(' ', parts.Skip(3)), 850, y + 80 + n * 40);
                }
            }
            Section("Available Trades", test.TableY, test.Available);
            Section("Competing Trades", test.TableY + 340, test.Competing);
        }
        return Move(Bitmap(visual, 2000, 1050), 0, 0, test.Scale);
    }

    private static BitmapSource Move(BitmapSource source, int x, int y, double scale)
    {
        var width = (int)Math.Ceiling(source.PixelWidth * scale) + x;
        var height = (int)Math.Ceiling(source.PixelHeight * scale) + y;
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(Brushes.Black, null, new Rect(0, 0, width, height));
            context.DrawImage(source, new Rect(x, y, source.PixelWidth * scale, source.PixelHeight * scale));
        }
        return Bitmap(visual, width, height);
    }

    private static BitmapSource ReverseGameOperands(BitmapSource source)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawImage(source, new Rect(0, 0, source.PixelWidth, source.PixelHeight));
            foreach (var center in new[] { 258, 279, 299, 320, 341, 361, 434, 455, 476, 497, 518, 539 })
            {
                var y = center - 9;
                // Clear only the operands using a neighbouring blank strip;
                // preserve the chevrons, stock, headers and original game font.
                context.DrawImage(new CroppedBitmap(source, new(576, y, 12, 18)), new Rect(518, y, 62, 18));
                context.DrawImage(new CroppedBitmap(source, new(564, y, 11, 18)), new Rect(520, y, 11, 18));
                context.DrawImage(new CroppedBitmap(source, new(554, y, 9, 18)), new Rect(533, y, 9, 18));
                context.DrawImage(new CroppedBitmap(source, new(519, y, 35, 18)), new Rect(545, y, 35, 18));
            }
        }
        return Bitmap(visual, source.PixelWidth, source.PixelHeight);
    }

    private static BitmapSource Bitmap(DrawingVisual visual, int width, int height)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual); bitmap.Freeze();
        return bitmap;
    }

    private static void Save(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path); encoder.Save(stream);
    }
}
