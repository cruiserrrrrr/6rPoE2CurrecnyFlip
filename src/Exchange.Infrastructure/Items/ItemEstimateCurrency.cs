using Exchange.Core.Localization;
using Exchange.Core;

namespace Exchange.Infrastructure.Items;

public sealed record ConvertedEstimate(IReadOnlyList<PriceSummary> Prices, string? Notice);

/// <summary>Display-only valuation. Never feeds historical prices into executable currency routes.</summary>
public static class ItemEstimateCurrency
{
    public static readonly TimeSpan BookFreshness = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan HistoryFreshness = TimeSpan.FromHours(6);
    private sealed record Rate(string From, string To, decimal Value);

    public static ConvertedEstimate Convert(TradeSearchResult result, string target, IReadOnlyList<HistoryHour> history,
        WorkspaceDocument? document, DateTimeOffset now)
    {
        target = Canonical(target);
        if (result.Listings.Count == 0) return new(result.Prices, null);
        var rates = BuildRates(result.League, history, document, now).GroupBy(r => r.From)
            .ToDictionary(g => g.Key, g => g.OrderBy(r => r.To, StringComparer.Ordinal).ToArray());
        var conversions = new Dictionary<string, decimal?> { [target] = 1m };
        var converted = new List<TradeListing>();
        var usedConversion = false;
        foreach (var listing in result.Listings)
        {
            var from = Canonical(listing.Currency);
            if (!conversions.TryGetValue(from, out var rate)) conversions[from] = rate = FindRate(rates, from, target);
            if (rate is null) return Missing(result, target);
            try
            {
                var price = listing.Price * rate.Value;
                if (price <= 0) return Missing(result, target);
                converted.Add(listing with { Price = price, Currency = target });
                usedConversion |= from != target;
            }
            catch (OverflowException) { return Missing(result, target); }
        }
        return new(TradeQuery.Summarize(converted), usedConversion ? L10n.Get("Engine.EstimateConverted") : null);
    }

    private static ConvertedEstimate Missing(TradeSearchResult result, string target) =>
        new(result.Prices, L10n.Get("Engine.EstimateRateMissing", CurrencyAssets.Find(target)?.Name ?? target));

    private static string Canonical(string name) => CurrencyAssets.Find(name)?.TradeId is { Length: > 0 } id ? id : name;

    private static IReadOnlyList<Rate> BuildRates(string league, IReadOnlyList<HistoryHour> history, WorkspaceDocument? document, DateTimeOffset now)
    {
        var rates = new Dictionary<(string, string), Rate>();
        void Add(string from, string to, decimal value)
        {
            from = Canonical(from); to = Canonical(to);
            if (value <= 0 || from == to || rates.ContainsKey((from, to))) return;
            try
            {
                var reverse = 1m / value;
                if (reverse <= 0) return;
                rates[(from, to)] = new(from, to, value);
                rates[(to, from)] = new(to, from, reverse);
            }
            catch (OverflowException) { }
        }
        // Confirmed, confident books take priority over hourly references for the same pair.
        if (document is not null && document.League == league)
        {
            var currencies = document.Currencies.GroupBy(c => c.Id).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
            foreach (var book in document.Snapshots.Where(s => s.League == league && s.Source != SnapshotSource.Demo && s.Confidence >= .8m &&
                         s.CapturedAt <= now && now - s.CapturedAt <= BookFreshness).OrderByDescending(s => s.CapturedAt))
            {
                if (!currencies.TryGetValue(book.Have, out var have) || !currencies.TryGetValue(book.Want, out var want)) continue;
                var asks = book.Available.Where(r => !r.Aggregate && r.Ratio > 0 && r.Stock is > 0).Select(r => (decimal?)r.Ratio).Max();
                var bids = book.Competing.Where(r => !r.Aggregate && r.Ratio > 0 && r.Stock is > 0).Select(r => (decimal?)r.Ratio).Min();
                // Both sections use I Want / I Have. Midpoint is a display reference, not an executable quote.
                var reference = asks is { } a && bids is { } b ? a / 2 + b / 2 : asks ?? bids;
                if (reference is { } value) Add(have.Name, want.Name, value);
            }
        }
        foreach (var hour in history.Where(h => h.Hour <= HistoryClient.LatestCompletedHour(now) && now - h.Hour <= HistoryFreshness)
                     .OrderByDescending(h => h.Hour))
        {
            foreach (var market in hour.Page.Markets.Where(m => m.League == league && m.Pair.Length == 2))
            {
                if (!market.Volume.TryGetValue(market.Pair[0], out var first) || first <= 0 ||
                    !market.Volume.TryGetValue(market.Pair[1], out var second) || second <= 0) continue;
                var from = CurrencyAssets.Resolve(market.Pair[0]);
                var to = CurrencyAssets.Resolve(market.Pair[1]);
                if (from is not null && to is not null) Add(from.Name, to.Name, (decimal)second / first);
            }
        }
        return rates.Values.ToArray();
    }

    private static decimal? FindRate(IReadOnlyDictionary<string, Rate[]> rates, string from, string target)
    {
        // Prefer a direct pair, then at most two intermediary currencies. No best-profit path selection.
        var queue = new Queue<(string Currency, decimal Rate, int Hops)>();
        queue.Enqueue((from, 1m, 0));
        var seen = new HashSet<string>(StringComparer.Ordinal) { from };
        while (queue.TryDequeue(out var path))
        {
            if (path.Hops >= 3 || !rates.TryGetValue(path.Currency, out var neighbors)) continue;
            foreach (var edge in neighbors)
            {
                decimal value;
                try { value = path.Rate * edge.Value; }
                catch (OverflowException) { continue; }
                if (value <= 0) continue;
                if (edge.To == target) return value;
                if (seen.Add(edge.To)) queue.Enqueue((edge.To, value, path.Hops + 1));
            }
        }
        return null;
    }
}
