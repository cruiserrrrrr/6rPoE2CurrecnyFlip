using Exchange.Core;

namespace Exchange.Infrastructure;

public sealed record ScanPair(Currency Have, Currency Want)
{
    public string Key => ScanPlanner.PairKey(Have.Id, Want.Id);
}
public sealed record ScanCandidate(string Id, IReadOnlyList<Currency> Path, IReadOnlyList<ScanPair> Steps,
    int CheckedPairs, int TotalPairs, string Reason, double Priority, DateTimeOffset HistoryHour);
public sealed record ScanPlan(IReadOnlyList<ScanCandidate> Candidates, int ActiveMarkets, int UnmappedMarkets);

/// <summary>Historical leads, not executable routes. No historical prices enter RouteSearch.</summary>
public static class ScanPlanner
{
    public static readonly TimeSpan ScanFreshness = TimeSpan.FromMinutes(10);
    public static string PairKey(string a, string b) => string.CompareOrdinal(a, b) < 0 ? $"{a.Length}:{a}{b.Length}:{b}" : $"{b.Length}:{b}{a.Length}:{a}";
    private sealed record Edge(Currency A, Currency B, long VolumeA, long VolumeB, double Dispersion, int Hours)
    {
        public string Key => PairKey(A.Id, B.Id);
        public double Liquidity => Math.Log10(1d + Math.Min(VolumeA, VolumeB));
        public double LogRate(string from) => from == A.Id ? Math.Log((double)VolumeB / VolumeA) : Math.Log((double)VolumeA / VolumeB);
    }

    public static ScanPlan Build(IReadOnlyList<HistoryHour> history, WorkspaceDocument? document, string league,
        DateTimeOffset now, CancellationToken token = default)
    {
        var pages = history.Where(h => h.Hour <= HistoryClient.LatestCompletedHour(now) && now - h.Hour <= TimeSpan.FromHours(6))
            .OrderByDescending(h => h.Hour).Take(3).ToArray();
        if (pages.Length == 0) return new([], 0, 0);
        var latest = pages[0];
        var live = document is { } d && d.League == league && d.Snapshots.All(s => s.Source != SnapshotSource.Demo) ? d : null;
        var edges = new Dictionary<string, Edge>(StringComparer.Ordinal);
        var unmapped = 0;
        foreach (var m in latest.Page.Markets.Where(m => m.League == league))
        {
            token.ThrowIfCancellationRequested();
            if (m.Pair.Length != 2 || !m.Volume.TryGetValue(m.Pair[0], out var va) || !m.Volume.TryGetValue(m.Pair[1], out var vb) || va <= 0 || vb <= 0) continue;
            var a = CurrencyAssets.Resolve(m.Pair[0], live?.Currencies);
            var b = CurrencyAssets.Resolve(m.Pair[1], live?.Currencies);
            if (a is null || b is null || a.Id == b.Id) { unmapped++; continue; }
            var persistence = pages.Count(h => h.Page.Markets.Any(x => x.League == league && x.MarketId == m.MarketId &&
                x.Volume.TryGetValue(m.Pair[0], out var xva) && xva > 0 && x.Volume.TryGetValue(m.Pair[1], out var xvb) && xvb > 0));
            var edge = new Edge(a, b, va, vb, Dispersion(m), persistence);
            edges.TryAdd(edge.Key, edge);
        }
        var recent = (live?.Snapshots ?? []).GroupBy(s => PairKey(s.Have, s.Want))
            .Select(g => g.MaxBy(s => s.CapturedAt)!).Where(s => s.CapturedAt <= now && now - s.CapturedAt < ScanFreshness &&
                s.Confidence >= .8m && (s.Available.Count > 0 || s.Competing.Count > 0)).ToDictionary(s => PairKey(s.Have, s.Want));
        // A fresh one-sided book is a completed check too, but cannot establish a full flip/chain.
        var oneSided = recent.Where(kv => kv.Value.Available.Count == 0 || kv.Value.Competing.Count == 0).Select(kv => kv.Key).ToHashSet();
        var names = edges.Values.SelectMany(e => new[] { e.A, e.B }).Concat(live?.Currencies ?? [])
            .GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
        var candidates = new List<ScanCandidate>();
        foreach (var edge in edges.Values)
        {
            if (recent.ContainsKey(edge.Key)) continue;
            // Prefer a familiar payment currency on the right side of the game's exchange.
            var have = PaymentPriority(edge.A) >= PaymentPriority(edge.B) ? edge.A : edge.B;
            var want = have == edge.A ? edge.B : edge.A;
            var reason = $"За час: {edge.VolumeA:N0} {edge.A.Name} / {edge.VolumeB:N0} {edge.B.Name}. " +
                $"Разброс курса: {(Math.Exp(Math.Min(edge.Dispersion, 7)) - 1) * 100:F1}%. Активна {edge.Hours} из {pages.Length} ч.";
            candidates.Add(new("pair:" + edge.Key, [have, want, have], [new(have, want)], 0, 1, reason,
                edge.Liquidity * (1 + Math.Min(edge.Dispersion, Math.Log(2))) * (1 + .15 * edge.Hours), latest.Hour));
        }
        var graph = new Dictionary<string, HashSet<string>>();
        foreach (var edge in edges.Values) { Connect(graph, edge.A.Id, edge.B.Id); Connect(graph, edge.B.Id, edge.A.Id); }
        // All triangles in the active historical graph; reciprocal volume ratios form one reference per edge.
        foreach (var a in graph.Keys.Order(StringComparer.Ordinal))
            foreach (var b in graph[a].Where(b => string.CompareOrdinal(a, b) < 0))
                foreach (var c in graph[a].Intersect(graph[b]).Where(c => string.CompareOrdinal(b, c) < 0))
                {
                    token.ThrowIfCancellationRequested();
                    AddCycle([a, b, c]);
                }
        // Longer chains are suggested when confirmed books already provide the intermediate path.
        var confirmedGraph = new Dictionary<string, HashSet<string>>();
        foreach (var (key, book) in recent.Where(kv => !oneSided.Contains(kv.Key)))
        {
            Connect(confirmedGraph, book.Have, book.Want); Connect(confirmedGraph, book.Want, book.Have);
        }
        foreach (var edge in edges.Values.Where(e => !recent.ContainsKey(e.Key)))
        {
            token.ThrowIfCancellationRequested();
            var path = ShortPath(confirmedGraph, edge.A.Id, edge.B.Id);
            if (path is { Length: >= 3 and <= 5 }) AddCycle(path);
        }
        // Multiple leads asking for exactly the same next screenshot become one task.
        var ranked = candidates.OrderByDescending(c => c.Priority).ThenBy(c => c.Id, StringComparer.Ordinal)
            .DistinctBy(c => c.Steps[0].Key).Take(60).ToArray();
        return new(ranked, edges.Count, unmapped);

        void AddCycle(string[] path)
        {
            var pairs = path.Select((id, i) => new ScanPair(names[id], names[path[(i + 1) % path.Length]])).ToArray();
            if (pairs.Any(p => oneSided.Contains(p.Key))) return;
            var missing = pairs.Where(p => !recent.ContainsKey(p.Key)).ToArray();
            if (missing.Length == 0) return;
            var historical = pairs.Where(p => edges.ContainsKey(p.Key)).Select(p => edges[p.Key]).ToArray();
            if (historical.Length == 0) return;
            var completeReference = historical.Length == pairs.Length;
            var discrepancy = completeReference ? Math.Abs(pairs.Sum(p => edges[p.Key].LogRate(p.Have.Id))) : 0;
            var covered = pairs.Length - missing.Length;
            // Cold cycles require evidence of a deviation. A nearly complete confirmed chain is useful regardless.
            if (covered == 0 && discrepancy < Math.Log(1.02)) return;
            var signal = Math.Min(discrepancy / Math.Log(1.25), 1);
            var score = historical.Min(e => e.Liquidity) * (1 + signal) * (1 + 2d * covered) / missing.Length;
            var reason = $"Цепочка из {pairs.Length} обменов: проверено {covered}, осталось {missing.Length}. " +
                (completeReference ? "Средние курсы за час расходятся между рынками; нужна проверка стаканов." : "Осталось проверить замыкающую пару.");
            var key = string.Join('|', pairs.Select(p => p.Key).Order(StringComparer.Ordinal));
            candidates.Add(new("cycle:" + key, path.Select(id => names[id]).Append(names[path[0]]).ToArray(), missing,
                covered, pairs.Length, reason, score, latest.Hour));
        }
    }

    public static double Dispersion(HistoricalMarket m)
    {
        if (m.Pair.Length != 2) return 0;
        var a = m.Pair[0]; var b = m.Pair[1];
        if (!m.LowestRatio.TryGetValue(a, out var la) || !m.LowestRatio.TryGetValue(b, out var lb) ||
            !m.HighestRatio.TryGetValue(a, out var ha) || !m.HighestRatio.TryGetValue(b, out var hb) || la <= 0 || lb <= 0 || ha <= 0 || hb <= 0) return 0;
        return Math.Abs(Math.Log((double)hb) - Math.Log((double)ha) - Math.Log((double)lb) + Math.Log((double)la));
    }
    private static int PaymentPriority(Currency c) => c.Name switch { "Divine Orb" => 3, "Chaos Orb" => 2, "Exalted Orb" => 1, _ => 0 };
    private static void Connect(Dictionary<string, HashSet<string>> graph, string a, string b)
    {
        if (!graph.TryGetValue(a, out var list)) graph[a] = list = [];
        list.Add(b);
    }
    private static string[]? ShortPath(Dictionary<string, HashSet<string>> graph, string start, string end)
    {
        var queue = new Queue<string[]>(); queue.Enqueue([start]);
        var seen = new HashSet<string> { start };
        while (queue.TryDequeue(out var path))
        {
            if (path.Length >= 5 || !graph.TryGetValue(path[^1], out var neighbors)) continue;
            foreach (var next in neighbors.Order(StringComparer.Ordinal))
            {
                if (next == end) return [.. path, end];
                if (seen.Add(next)) queue.Enqueue([.. path, next]);
            }
        }
        return null;
    }
}
