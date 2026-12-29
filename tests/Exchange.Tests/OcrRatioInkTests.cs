using Exchange.Infrastructure;

namespace Exchange.Tests;

public sealed class OcrRatioInkTests
{
    [Theory]
    [InlineData("1:6.33", true)]
    [InlineData("1:633", false)]
    [InlineData("1:66.33", false)]
    [InlineData("1.6:33", false)]
    public void ChecksVisibleDecimalAndDigitCount(string text, bool expected)
    {
        var ink = Ratio(decimalPoint: true, threeRightDigits: true);
        Assert.Equal(expected, OcrRatioInk.IsConsistent(text, ink, 100, 40));
    }

    [Theory]
    [InlineData("7:1", true)]
    [InlineData("7:21", false)]
    public void ColonCannotBecomeAnExtraDigit(string text, bool expected)
    {
        Assert.Equal(expected, OcrRatioInk.IsConsistent(text, Ratio(false, false), 100, 40));
    }

    [Fact]
    public void ErasedDecimalOrUnclearSeparatorDoesNotSupplyAValue()
    {
        var ink = Ratio(false, true);
        Assert.True(OcrRatioInk.IsConsistent("1:6.33", ink, 100, 40));
        Assert.True(OcrRatioInk.IsConsistent("1:633", ink, 100, 40));
        Assert.True(OcrRatioInk.IsConsistent("28", ink, 100, 40));
        Assert.True(OcrRatioInk.IsConsistent("1:633", new bool[4000], 100, 40));
    }

    private static bool[] Ratio(bool decimalPoint, bool threeRightDigits)
    {
        var ink = new bool[4000];
        Fill(10, 8, 5, 24);
        Fill(30, 17, 3, 3); Fill(30, 27, 3, 3);
        Fill(45, 8, 9, 24);
        if (threeRightDigits) { Fill(65, 8, 9, 24); Fill(80, 8, 9, 24); }
        if (decimalPoint) Fill(58, 28, 3, 4);
        return ink;
        void Fill(int left, int top, int width, int height)
        {
            for (var y = top; y < top + height; y++)
            for (var x = left; x < left + width; x++) ink[y * 100 + x] = true;
        }
    }
}
