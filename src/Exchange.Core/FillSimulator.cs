namespace Exchange.Core;

public static class FillSimulator
{
    public static Fill Simulate(DirectedQuote quote, long budget, long? goldPerUnit, long passiveLimit)
    {
        long remaining = budget, received = 0;
        foreach (var level in quote.Levels)
        {
            if (level.Rate <= 0) continue;
            var stock = quote.Execution == LegExecution.Passive ? passiveLimit : level.ReceiveStock ?? 0;
            var take = Math.Min(stock, Math.Min(QuantityMath.Receive(remaining, level), 1_000_000_000));
            if (take <= 0) continue;
            var pay = QuantityMath.Pay(take, level);
            if (pay > remaining) continue;
            remaining -= pay;
            received = checked(received + take);
            if (remaining == 0) break;
        }
        return new(budget - remaining, received, remaining,
            goldPerUnit is { } gold ? checked(received * gold) : null);
    }

    // Invert the same depth/rounding model to find a viable starting amount.
    // This lets discovery find expensive single items without a wallet budget.
    public static long? RequiredSpend(DirectedQuote quote, long receive, long passiveLimit)
    {
        long remaining = receive, cost = 0;
        foreach (var level in quote.Levels)
        {
            if (level.Rate <= 0) continue;
            var stock = quote.Execution == LegExecution.Passive ? passiveLimit : level.ReceiveStock ?? 0;
            var take = Math.Min(remaining, stock);
            if (take <= 0) continue;
            var pay = QuantityMath.Pay(take, level);
            if (pay > long.MaxValue - cost) return null;
            cost += pay;
            remaining -= take;
            if (remaining == 0) return cost;
        }
        return null;
    }
}
