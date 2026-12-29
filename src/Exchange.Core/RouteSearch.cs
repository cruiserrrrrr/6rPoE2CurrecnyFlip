namespace Exchange.Core;

public sealed class RouteSearch
{
    public SearchReport Find(WorkspaceDocument document, SearchOptions options, DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        document.Validate();
        options.Validate();
        var currencies = document.Currencies.ToDictionary(c => c.Id);
        if (options.StartCurrency is { } selected && !currencies.ContainsKey(selected))
            throw new ArgumentException("Выбранной валюты нет в загруженных стаканах.");
        var notices = new HashSet<string>();
        var latest = document.Snapshots.GroupBy(s => string.CompareOrdinal(s.Have, s.Want) < 0
            ? (s.Have, s.Want) : (s.Want, s.Have)).Select(g => g.OrderByDescending(s => s.CapturedAt).First()).ToArray();
        var eligible = latest.Where(s => (options.MaximumAge is null || now - s.CapturedAt <= options.MaximumAge) &&
            s.CapturedAt <= now && s.Confidence >= options.MinimumConfidence &&
            !options.ExcludedCurrencies.Contains(s.Have) && !options.ExcludedCurrencies.Contains(s.Want)).ToArray();
        if (eligible.Length < latest.Length)
            notices.Add($"Исключено стаканов: {latest.Length - eligible.Length}. Проверь включённые ограничения свежести/валют, время снимков и подтверждение данных.");
        if (eligible.Any(s => s.Available.Concat(s.Competing).Any(r => r.Aggregate || r.Stock is null)))
            notices.Add("Суммарные хвосты < / > и неизвестные объёмы не используются как доступная ликвидность.");
        var quotes = eligible.SelectMany(s => QuoteBuilder.Build(s, options))
            .Where(q => options.Mode == ExecutionMode.Mixed ||
                (q.Execution == LegExecution.Immediate) == (options.Mode == ExecutionMode.Immediate))
            .GroupBy(q => q.From).ToDictionary(g => g.Key, g => g.OrderBy(q => q.To).ThenBy(q => q.Execution).ToArray());
        var results = new List<RouteResult>();
        var path = new List<DirectedQuote>();
        var visited = new HashSet<string>();
        var roots = options.StartCurrency is { } start ? new[] { start } : currencies.Keys.Order().ToArray();
        var expansions = 0;
        var evaluations = 0;
        var cycles = 0;
        var truncated = false;
        var sizingTruncated = false;
        foreach (var root in roots.Where(r => !options.ExcludedCurrencies.Contains(r)))
        {
            visited.Clear(); visited.Add(root);
            Walk(root, root, 0);
            if (truncated) break;
        }
        if (cycles == 0) notices.Add("Нет замкнутой связки для выбранного типа/исполнения. Нужны данные для каждого обмена и возврата в начальную валюту.");
        if (truncated || sizingTruncated) notices.Add("Поиск частичный: достигнут вычислительный лимит. Уже найденные связки показаны; сузь тип маршрута для продолжения.");
        if (options.Budget > 1000) notices.Add("При включённом большом бюджете объём подбирается выборочно; показан лучший из проверенных размеров.");
        if (results.Any(r => r.Conditional)) notices.Add("Свои заявки: прибыль при исполнении, время ожидания не прогнозируется.");
        if (results.Any(r => r.Gold is null)) notices.Add("Для части валют тариф золота неизвестен. Это не скрывает связки, пока ограничение золота выключено.");
        // Raw profits in different currencies are not comparable. Percentage is.
        return new(results.OrderByDescending(r => r.ProfitPercent).ThenBy(r => r.Legs[0].From)
            .ThenBy(r => r.StartingAmount).ToArray(), notices.ToArray(), truncated || sizingTruncated);

        void Walk(string root, string current, int passiveLegs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!quotes.TryGetValue(current, out var edges)) return;
            foreach (var edge in edges)
            {
                if (++expansions > options.MaximumExpansions) { truncated = true; return; }
                var waits = passiveLegs + (edge.Execution == LegExecution.Passive ? 1 : 0);
                if (waits > options.MaximumPassiveLegs) { notices.Add("Часть связок исключена ограничением количества заявок с ожиданием."); continue; }
                path.Add(edge);
                if (edge.To == root && path.Count >= 2)
                {
                    if (MatchesKind(path.Count, options.Kind) &&
                        (options.RequiredCurrency is null || path.Any(q => q.From == options.RequiredCurrency || q.To == options.RequiredCurrency)))
                    {
                        if (options.MaximumCaptureGap is { } gap && path.Max(q => q.CapturedAt) - path.Min(q => q.CapturedAt) > gap)
                            notices.Add("Часть связок исключена ограничением разрыва времени снимков.");
                        else { cycles++; FindSize(); }
                    }
                }
                else if (path.Count < options.MaximumHops && visited.Add(edge.To))
                {
                    Walk(root, edge.To, waits);
                    visited.Remove(edge.To);
                }
                path.RemoveAt(path.Count - 1);
                if (truncated) return;
            }
        }

        void FindSize()
        {
            var minimum = StartingAmountForOutput(path, 1, options.MaximumPassiveReceive);
            if (minimum is null) { notices.Add("Для части связок не хватает доступного объёма хотя бы на одну целую единицу результата."); return; }
            if (options.Budget is { } budget && minimum > budget)
            {
                notices.Add($"Нужен бюджет от {minimum} {currencies[path[0].From].Name}; выбран бюджет {budget}.");
                return;
            }
            if (options.Budget is { } limit)
            {
                RouteResult? best = null;
                string? reason = null;
                foreach (var amount in SizingCandidates(limit, minimum.Value))
                {
                    if (++evaluations > 100_000) { truncated = true; break; }
                    cancellationToken.ThrowIfCancellationRequested();
                    var evaluation = Evaluate(path, amount, currencies, options);
                    reason ??= evaluation.Reason;
                    if (evaluation.Result is { } result && (best is null || result.Profit > best.Profit ||
                        (result.Profit == best.Profit && result.StartingAmount < best.StartingAmount))) best = result;
                }
                if (best is not null) results.Add(best);
                else if (reason is not null) notices.Add(reason);
                return;
            }
            // A tiny complete trade can lose money to integer rounding even
            // when a larger position is profitable. Prefer the first profitable
            // size; retain the smallest complete trade if no such size is found.
            var candidate = minimum.Value;
            RouteResult? fallback = null;
            var canImprove = path.Aggregate(1d, (rate, quote) => rate * (double)quote.Levels.Max(l => l.Rate)) > 1d;
            for (var attempt = 0; attempt < 4096; attempt++)
            {
                if (++evaluations > 100_000) { truncated = true; return; }
                cancellationToken.ThrowIfCancellationRequested();
                var evaluation = Evaluate(path, candidate, currencies, options);
                if (evaluation.Result is { } result)
                {
                    if (result.Profit > 0 || !canImprove) { results.Add(result); return; }
                    fallback ??= result;
                }
                if (evaluation.StopGrowing || !canImprove)
                {
                    if (fallback is not null) results.Add(fallback);
                    else if (evaluation.Reason is { } reason) notices.Add(reason);
                    return;
                }
                if (evaluation.Received == long.MaxValue) { if (fallback is not null) results.Add(fallback); return; }
                var next = StartingAmountForOutput(path, evaluation.Received + 1, options.MaximumPassiveReceive);
                if (next is null)
                {
                    if (fallback is not null) results.Add(fallback);
                    else if (evaluation.Reason is { } reason) notices.Add(reason);
                    return;
                }
                candidate = Math.Max(candidate + 1, next.Value);
            }
            if (fallback is not null) results.Add(fallback);
            notices.Add("Для части связок подбор минимального объёма остановлен по вычислительному лимиту; результат поиска неполный.");
            sizingTruncated = true;
        }
    }

    private static bool MatchesKind(int hops, RouteKind kind) => kind switch
    {
        RouteKind.Spread => hops == 2,
        RouteKind.Triangle => hops == 3,
        RouteKind.Chain => hops >= 4,
        _ => true
    };

    private static long? StartingAmountForOutput(IReadOnlyList<DirectedQuote> quotes, long output, long passiveLimit)
    {
        long? amount = output;
        for (var i = quotes.Count - 1; i >= 0 && amount.HasValue; i--)
            amount = FillSimulator.RequiredSpend(quotes[i], amount.Value, passiveLimit);
        return amount > long.MaxValue - 1_000_000_000 ? null : amount;
    }

    private static IEnumerable<long> SizingCandidates(long budget, long minimum)
    {
        if (budget <= 1000) return Enumerable.Range(1, (int)budget).Select(i => (long)i);
        var values = Enumerable.Range(1, 128).Select(i => (long)i).ToHashSet();
        values.Add(minimum);
        for (var i = 1; i <= 256; i++) values.Add(Math.Max(1, budget * i / 256));
        for (var i = 1L; i <= 512 && minimum <= budget / i; i++) values.Add(minimum * i);
        return values.Where(i => i <= budget).Order();
    }

    private sealed record Evaluation(RouteResult? Result, long Received, string? Reason = null, bool StopGrowing = false);

    private static Evaluation Evaluate(List<DirectedQuote> quotes, long initial,
        Dictionary<string, Currency> currencies, SearchOptions options)
    {
        var current = initial;
        long? totalGold = 0;
        var residuals = new Dictionary<string, long>();
        var unknownGold = new HashSet<string>();
        var legs = new List<RouteLeg>();
        foreach (var quote in quotes)
        {
            var fill = FillSimulator.Simulate(quote, current, currencies[quote.To].GoldPerUnit, options.MaximumPassiveReceive);
            if (fill.Received == 0) return new(null, 0, "Недостаточно объёма для целого обмена.");
            if (fill.Unspent > 0) residuals[quote.From] = residuals.GetValueOrDefault(quote.From) + fill.Unspent;
            if (fill.Gold is null) unknownGold.Add(currencies[quote.To].Name);
            totalGold = totalGold is { } previous && fill.Gold is { } gold ? checked(previous + gold) : null;
            legs.Add(new(quote.From, quote.To, quote.Execution, fill.Spent, fill.Received, fill.Gold, quote.SnapshotId));
            current = fill.Received;
        }
        if ((options.RequireKnownGold || options.MaximumGold.HasValue) && totalGold is null)
            return new(null, current, "Для ограничения золота укажи тариф: " + string.Join(", ", unknownGold) + ".", true);
        if (totalGold > options.MaximumGold)
            return new(null, current, $"Нужен расход золота {totalGold:N0}; включён лимит {options.MaximumGold:N0}.", true);
        var start = quotes[0].From;
        var returned = checked(current + residuals.GetValueOrDefault(start));
        residuals.Remove(start);
        var profit = returned - initial;
        var percent = profit * 100m / initial;
        if (profit < options.MinimumProfit || percent < options.MinimumProfitPercent)
            return new(null, current, "Часть связок не проходит включённое ограничение прибыли.");
        var kind = quotes.Count == 2 ? RouteKind.Spread : quotes.Count == 3 ? RouteKind.Triangle : RouteKind.Chain;
        var key = string.Join("/", quotes.Select(q => $"{q.From}:{q.Execution}")) + "/" + start;
        return new(new(key, kind, legs, initial, returned, profit, percent, totalGold, residuals,
            quotes.Min(q => q.CapturedAt), quotes.Any(q => q.Execution == LegExecution.Passive),
            quotes.All(q => q.Source == SnapshotSource.Demo)), current);
    }
}
