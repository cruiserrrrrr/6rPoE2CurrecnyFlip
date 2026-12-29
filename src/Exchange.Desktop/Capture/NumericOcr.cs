using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tesseract;
using Exchange.Infrastructure;

namespace Exchange.Desktop.Capture;

internal static class NumericOcr
{
    private static readonly Lazy<TesseractEngine> Engine = new(() =>
    {
        TesseractEnviornment.CustomSearchPath = AppContext.BaseDirectory;
        var engine = new TesseractEngine(Path.Combine(AppContext.BaseDirectory, "tessdata"), "eng", EngineMode.LstmOnly);
        engine.SetVariable("tessedit_char_whitelist", "0123456789.,:<>");
        engine.SetVariable("user_defined_dpi", "300");
        return engine;
    });

    public static string ReadCell(BitmapSource source, CaptureRegion region, int threshold, bool grayscale = false, bool smooth = false, int scale = 3, bool trimNoise = false, bool focus = false, bool stock = false)
    {
        var raster = smooth
            ? EnlargeCell(WindowsOcr.Prepare(source, region, 1, lightText: false), threshold, scale)
            : WindowsOcr.Prepare(source, region, scale, lightText: !grayscale, lightThreshold: threshold);
        if (grayscale) NormalizeGrayscale(raster.Pixels);
        if (trimNoise && !grayscale) TrimVerticalNoise(raster);
        var glyphCount = stock && !grayscale ? CountDigitColumns(raster) : 0;
        // Keep the uncropped geometry: focus removes the margins needed to
        // distinguish clipped components from complete digit strokes.
        var ratioRaster = raster;
        if (focus) raster = CropToInk(raster);
        const int border = 12;
        var width = raster.Width + border * 2;
        var height = raster.Height + border * 2;
        var pixels = new byte[width * height * 4];
        Array.Fill(pixels, (byte)255);
        for (var y = 0; y < raster.Height; y++)
            Buffer.BlockCopy(raster.Pixels, y * raster.Width * 4, pixels, ((y + border) * width + border) * 4, raster.Width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        if (smooth && WindowsOcr.DiagnosticDirectory is { } folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, $"cell-x{region.X}-y{region.Y}-w{region.Width}-h{region.Height}-s{scale}-t{threshold}-f{focus}.png"), buffer.ToArray());
        }
        // Establish the native search directory before Pix initializes Leptonica.
        var engine = Engine.Value;
        using var pix = Pix.LoadFromMemory(buffer.ToArray());
        using var page = engine.Process(pix, focus && !stock ? PageSegMode.SingleWord : PageSegMode.SingleLine);
        var text = page.GetText().Trim();
        if (!stock && !grayscale && !OcrRatioInk.IsConsistent(text,
                Enumerable.Range(0, ratioRaster.Width * ratioRaster.Height).Select(i => ratioRaster.Pixels[i * 4] == 0).ToArray(),
                ratioRaster.Width, ratioRaster.Height)) return "";
        // Repeated thin digits can collapse (11 -> 1). Do not accept a reading
        // that accounts for fewer/more digits than the visible tall ink columns.
        return glyphCount > 0 && text.Count(char.IsDigit) != glyphCount ? "" : text;
    }

    private static int CountDigitColumns(PreparedOcrImage raster)
    {
        var ink = Enumerable.Range(0, raster.Width * raster.Height).Select(i => raster.Pixels[i * 4] == 0).ToArray();
        return OcrPixelRows.CountDigitColumns(ink, raster.Width, raster.Height);
    }

    private static PreparedOcrImage CropToInk(PreparedOcrImage source)
    {
        var left = source.Width; var right = 0; var top = source.Height; var bottom = 0;
        for (var y = 0; y < source.Height; y++)
        for (var x = 0; x < source.Width; x++)
        {
            if (source.Pixels[(y * source.Width + x) * 4] != 0) continue;
            left = Math.Min(left, x); right = Math.Max(right, x + 1);
            top = Math.Min(top, y); bottom = Math.Max(bottom, y + 1);
        }
        if (right <= left || bottom <= top) return source;
        var width = right - left; var height = bottom - top;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            Buffer.BlockCopy(source.Pixels, ((y + top) * source.Width + left) * 4, pixels, y * width * 4, width * 4);
        return new(width, height, pixels);
    }

    private static PreparedOcrImage EnlargeCell(PreparedOcrImage source, int threshold, int scale)
    {
        // Explicit bilinear interpolation keeps the tiny colon and digit strokes
        // stable across WPF rendering modes. Threshold only after interpolation.
        var width = source.Width * scale;
        var height = source.Height * scale;
        var pixels = new byte[width * height * 4];
        var lightBackground = 0;
        for (var i = 0; i < source.Pixels.Length; i += 4)
            if ((source.Pixels[i + 2] * 299 + source.Pixels[i + 1] * 587 + source.Pixels[i] * 114) / 1000 > 160) lightBackground++;
        var darkInk = lightBackground > source.Width * source.Height / 2;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var sx = Math.Clamp((x + .5) / scale - .5, 0, source.Width - 1);
            var sy = Math.Clamp((y + .5) / scale - .5, 0, source.Height - 1);
            var x0 = (int)sx; var y0 = (int)sy;
            var x1 = Math.Min(x0 + 1, source.Width - 1);
            var y1 = Math.Min(y0 + 1, source.Height - 1);
            var wx = sx - x0; var wy = sy - y0;
            int Channel(int c)
            {
                double P(int px, int py) => source.Pixels[(py * source.Width + px) * 4 + c];
                return (int)Math.Floor((P(x0, y0) * (1 - wx) + P(x1, y0) * wx) * (1 - wy) +
                    (P(x0, y1) * (1 - wx) + P(x1, y1) * wx) * wy + .5);
            }
            var luma = (Channel(2) * 299 + Channel(1) * 587 + Channel(0) * 114) / 1000;
            var foreground = darkInk ? luma < threshold : luma >= threshold;
            var value = (byte)(foreground ? 0 : 255);
            var offset = (y * width + x) * 4;
            pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = value;
            pixels[offset + 3] = 255;
        }
        return new(width, height, pixels);
    }

    private static void TrimVerticalNoise(PreparedOcrImage raster)
    {
        // Isolated remnants of the heading or row texture above the digits can
        // make a short ratio unreadable. Keep every mark within the tall glyphs'
        // vertical span (including decimal points, colons and chevrons).
        var w = raster.Width; var h = raster.Height;
        var visited = new bool[w * h];
        var components = new List<(int Top, int Bottom)>();
        var stack = new Stack<int>();
        for (var start = 0; start < visited.Length; start++)
        {
            if (visited[start] || raster.Pixels[start * 4] != 0) continue;
            stack.Push(start); visited[start] = true;
            var top = h; var bottom = 0;
            while (stack.TryPop(out var pixel))
            {
                var x = pixel % w; var y = pixel / w;
                top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var nx = x + dx; var ny = y + dy;
                    if (nx < 0 || nx >= w || ny < 0 || ny >= h) continue;
                    var next = ny * w + nx;
                    if (!visited[next] && raster.Pixels[next * 4] == 0)
                    { visited[next] = true; stack.Push(next); }
                }
            }
            if (top > 0 && bottom < h - 1 && bottom - top + 1 >= h * .3) components.Add((top, bottom));
        }
        if (components.Count == 0) return;
        var tallest = components.Max(c => c.Bottom - c.Top + 1);
        var glyphs = components.Where(c => c.Bottom - c.Top + 1 >= tallest * .65).ToArray();
        var first = Math.Max(0, glyphs.Min(c => c.Top) - 2);
        var last = Math.Min(h, glyphs.Max(c => c.Bottom) + 3);
        Array.Fill(raster.Pixels, (byte)255, 0, first * w * 4);
        Array.Fill(raster.Pixels, (byte)255, last * w * 4, (h - last) * w * 4);
    }

    private static void NormalizeGrayscale(byte[] pixels)
    {
        // Thresholding erases the antialiased cores of small game glyphs. Keep
        // their gray levels, invert to dark-on-light, and normalize per cell.
        var histogram = new int[256];
        int Luma(int i) => (pixels[i + 2] * 299 + pixels[i + 1] * 587 + pixels[i] * 114) / 1000;
        for (var i = 0; i < pixels.Length; i += 4) histogram[Luma(i)]++;
        int Percentile(double fraction)
        {
            var target = (int)Math.Ceiling(pixels.Length / 4d * fraction);
            var total = 0;
            for (var value = 0; value < 256; value++)
                if ((total += histogram[value]) >= target) return value;
            return 255;
        }
        var low = Percentile(.4);
        var high = Percentile(.99);
        var range = Math.Max(20, high - low);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var value = (byte)(255 - Math.Clamp((Luma(i) - low) * 255 / range, 0, 255));
            pixels[i] = pixels[i + 1] = pixels[i + 2] = value;
            pixels[i + 3] = 255;
        }
    }

    public static void Dispose()
    {
        if (Engine.IsValueCreated) Engine.Value.Dispose();
    }
}
