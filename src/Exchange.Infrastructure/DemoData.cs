using Exchange.Core;

namespace Exchange.Infrastructure;

public static class DemoData
{
    // Synthetic prices only. Not a current market feed or profit recommendation.
    public static WorkspaceDocument Create(DateTimeOffset now)
    {
        return new(1, "DEMO — synthetic market",
        [new("chaos", "Chaos Orb", 160), new("divine", "Divine Orb", 800),
         new("omen", "Учебный Omen", 1000), new("exalted", "Exalted Orb", 120)],
        [Book("chaos", "omen", 0.1m, 0.12m, 25, 1000),
         Book("omen", "divine", 0.5m, 0.6m, 20, 200),
         Book("divine", "chaos", 24m, 25m, 2000, 100),
         Book("omen", "exalted", 100m, 110m, 2000, 100),
         Book("exalted", "divine", 0.006m, 0.007m, 100, 10000)]);

        BookSnapshot Book(string have, string want, decimal bid, decimal ask, long offerStock, long competingStock) =>
            new(Guid.NewGuid().ToString("N"), "DEMO — synthetic market", have, want, now, SnapshotSource.Demo,
                [new(bid, offerStock), new(bid * 0.8m, offerStock * 2), new(bid * 0.8m, 999999, true)],
                [new(ask, competingStock)]);
    }
}
