using System.Globalization;

namespace Exchange.Infrastructure.Items;

public static class PriceDisplay
{
    public static string Full(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    public static string Format(decimal value)
    {
        var magnitude = Math.Abs(value);
        if (magnitude is > 0 and < 0.01m)
        {
            // Keep three significant digits for tiny prices without displaying zero
            // or exposing the full precision of a currency conversion.
            var decimalPlaces = 0;
            for (var significant = magnitude; significant < 1m; significant *= 10m)
                decimalPlaces++;
            return Full(decimal.Round(value, Math.Min(28, decimalPlaces + 2), MidpointRounding.AwayFromZero));
        }
        var scale = magnitude >= 1_000_000m ? 1_000_000m : magnitude >= 1_000m ? 1_000m : 1m;
        var rounded = decimal.Round(value / scale, 2, MidpointRounding.AwayFromZero);
        if (scale < 1_000_000m && Math.Abs(rounded) >= 1_000m)
        {
            scale *= 1_000m;
            rounded = decimal.Round(value / scale, 2, MidpointRounding.AwayFromZero);
        }
        return rounded.ToString("0.##", CultureInfo.InvariantCulture) + (scale == 1_000m ? "K" : scale == 1_000_000m ? "M" : "");
    }
}
