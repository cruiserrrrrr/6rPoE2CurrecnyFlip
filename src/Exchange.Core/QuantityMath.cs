using System.Numerics;

namespace Exchange.Core;

// Keep integer exchange quantities exact at boundaries such as 2962 * (1 / 2962).
// Decimal division of the displayed ratio must not turn a whole item into zero.
internal static class QuantityMath
{
    public static long Receive(long spend, QuoteLevel level) => Divide(spend,
        level.ReceiveUnits ?? level.Rate, level.PayUnits ?? 1, roundUp: false);
    public static long Pay(long receive, QuoteLevel level) => Divide(receive,
        level.PayUnits ?? 1, level.ReceiveUnits ?? level.Rate, roundUp: true);

    private static long Divide(long amount, decimal numerator, decimal denominator, bool roundUp)
    {
        var (n, ns) = Parts(numerator);
        var (d, ds) = Parts(denominator);
        var quotient = BigInteger.DivRem(amount * n * BigInteger.Pow(10, ds), d * BigInteger.Pow(10, ns), out var remainder);
        if (roundUp && remainder != 0) quotient++;
        return quotient > long.MaxValue ? long.MaxValue : (long)quotient;
    }

    private static (BigInteger Integer, int Scale) Parts(decimal value)
    {
        var bits = decimal.GetBits(value);
        return ((BigInteger)(uint)bits[0] | ((BigInteger)(uint)bits[1] << 32) | ((BigInteger)(uint)bits[2] << 64),
            (bits[3] >> 16) & 0x7f);
    }
}
