using System.Globalization;

namespace Exchange.Infrastructure.Items;

public static class PriceDisplay
{
    public static string Full(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    public static string Format(decimal value)
    {
        var magnitude = Math.Abs(value);
        var scale = magnitude >= 1_000_000m ? 1_000_000m : magnitude >= 1_000m ? 1_000m : 1m;
        var rounded = decimal.Round(value / scale, 2, MidpointRounding.AwayFromZero);
        if (scale < 1_000_000m && Math.Abs(rounded) >= 1_000m)
        {
            scale *= 1_000m;
            rounded = decimal.Round(value / scale, 2, MidpointRounding.AwayFromZero);
        }
        // A small positive price must never become a misleading zero.
        if (rounded == 0 && value != 0) return Full(value);
        return rounded.ToString("0.##", CultureInfo.InvariantCulture) + (scale == 1_000m ? "K" : scale == 1_000_000m ? "M" : "");
    }
}
