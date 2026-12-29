using Exchange.Infrastructure;

namespace Exchange.Tests;

public sealed class OcrPixelRowsTests
{
    private static readonly TableLayout Layout = new(new(0, 0, 120, 200), 60, 25, 100, 120, 12);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecoversUnrecognizedRowsFromBothColumns(bool whiteBackground)
    {
        var pixels = Raster(whiteBackground);
        DrawRow(pixels, 35, whiteBackground);
        DrawRow(pixels, 145, whiteBackground);
        DrawRow(pixels, 170, whiteBackground);
        var rows = OcrPixelRows.Recover(Layout, [new("6:1", 10, 35, 40, 10), new("20", 80, 35, 10, 10)], pixels);
        Assert.Equal(3, rows.Count);
        Assert.All(rows.Skip(1), row => Assert.All(row, word => Assert.Equal("?", word.Text)));
        Assert.InRange(rows[2].Average(w => w.Y + w.Height / 2), 174, 176);
    }

    [Fact]
    public void DoesNotExtrapolateBlankRowsOrTreatOneSidedNoiseAsData()
    {
        var pixels = Raster(false);
        Draw(pixels, 10, 145, false); Draw(pixels, 30, 145, false);
        Draw(pixels, 80, 170, false);
        Assert.Empty(OcrPixelRows.Recover(Layout, [], pixels));
    }

    [Fact]
    public void ExcludesRecognizedColumnHeaders()
    {
        var pixels = Raster(false);
        DrawRow(pixels, 125, false);
        DrawRow(pixels, 150, false);
        var rows = OcrPixelRows.Recover(Layout, [new("Ratio", 10, 125, 40, 10), new("Stock", 80, 125, 25, 10)], pixels);
        Assert.Single(rows);
        Assert.InRange(rows[0].Average(w => w.Y + w.Height / 2), 154, 156);
    }

    private static byte[] Raster(bool white)
    {
        var result = new byte[120 * 200 * 4];
        Array.Fill(result, white ? (byte)255 : (byte)40);
        return result;
    }

    [Fact]
    public void JoinsDisconnectedStrokesBeforeCountingDigits()
    {
        var ink = new bool[150 * 60];
        Fill(71, 16, 21, 34); // Complete first digit.
        Fill(97, 16, 16, 20); // Upper and lower strokes of the second digit.
        Fill(96, 38, 19, 9);
        Fill(130, 10, 2, 2); // Background grain.
        Assert.Equal(2, OcrPixelRows.CountDigitColumns(ink, 150, 60));
        void Fill(int left, int top, int width, int height)
        {
            for (var y = top; y < top + height; y++)
            for (var x = left; x < left + width; x++) ink[y * 150 + x] = true;
        }
    }

    [Fact]
    public void KeepsRepeatedThinDigitsSeparate()
    {
        var ink = new bool[50 * 40];
        for (var y = 8; y < 32; y++)
        {
            for (var x = 10; x < 14; x++) ink[y * 50 + x] = true;
            for (var x = 17; x < 21; x++) ink[y * 50 + x] = true;
        }
        Assert.Equal(2, OcrPixelRows.CountDigitColumns(ink, 50, 40));
    }

    private static void DrawRow(byte[] pixels, int y, bool white)
    {
        Draw(pixels, 10, y, white); Draw(pixels, 30, y, white); Draw(pixels, 80, y, white);
    }

    private static void Draw(byte[] pixels, int left, int top, bool white)
    {
        for (var y = top; y < top + 10; y++)
        for (var x = left; x < left + 4; x++)
        for (var channel = 0; channel < 3; channel++)
            pixels[(y * 120 + x) * 4 + channel] = white ? (byte)0 : (byte)200;
    }
}
