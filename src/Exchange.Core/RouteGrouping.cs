namespace Exchange.Core;

public sealed record RouteGroup(string Key, IReadOnlyList<RouteResult> Variants)
{
    public RouteResult Preferred => Variants[0];
}

public static class RouteGrouping
{
    // Rotating the start of a cycle or changing execution does not create
    // another currency chain. Preserve those choices inside the same group.
    public static IReadOnlyList<RouteGroup> Create(IEnumerable<RouteResult> routes) => routes
        .GroupBy(CycleKey)
        .Select(group => new RouteGroup(group.Key, group
            .GroupBy(r => r.Key, StringComparer.Ordinal)
            .Select(g => g.OrderByDescending(r => r.OldestCapture).First())
            .OrderByDescending(r => r.ProfitPercent)
            .ThenBy(r => r.Legs.Count(l => l.Execution == LegExecution.Passive))
            .ThenBy(r => r.Key, StringComparer.Ordinal).ToArray()))
        .OrderByDescending(g => g.Preferred.ProfitPercent)
        .ThenBy(g => g.Key, StringComparer.Ordinal).ToArray();

    private static string CycleKey(RouteResult route)
    {
        var ids = route.Legs.Select(l => l.From).ToArray();
        // Length prefixes avoid collisions even for user-defined currency IDs.
        return Enumerable.Range(0, ids.Length)
            .Select(offset => string.Concat(Enumerable.Range(0, ids.Length)
                .Select(i => ids[(offset + i) % ids.Length])
                .Select(id => $"{id.Length}:{id}")))
            .Min(StringComparer.Ordinal)!;
    }
}
