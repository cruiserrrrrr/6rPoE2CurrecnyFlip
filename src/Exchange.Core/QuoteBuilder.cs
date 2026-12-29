namespace Exchange.Core;

public static class QuoteBuilder
{
    public static IReadOnlyList<DirectedQuote> Build(BookSnapshot s, SearchOptions options)
    {
        var quotes = new List<DirectedQuote>();
        var available = s.Available.Where(r => !r.Aggregate).ToArray();
        var competing = s.Competing.Where(r => !r.Aggregate).ToArray();
        var haircut = 1 - options.SlippageBasisPoints / 10_000m;
        AddImmediate(s.Have, s.Want, available, false);
        AddImmediate(s.Want, s.Have, competing, true);

        var ask = available.Where(r => r.Stock > 0).OrderByDescending(r => r.Ratio + r.RatioUncertainty).FirstOrDefault();
        var bid = competing.Where(r => r.Stock > 0).OrderBy(r => r.Ratio - r.RatioUncertainty).FirstOrDefault();
        if (ask is not null && bid is not null && bid.Ratio - bid.RatioUncertainty > ask.Ratio + ask.RatioUncertainty)
        {
            // Default limit orders join the displayed best prices. Improving them
            // is explicit; competitor stock is never treated as fillable demand.
            var step = options.ImprovePassiveBasisPoints / 10_000m;
            var buy = Level(bid, upper: false, reverse: false, 1 - step, 1, null);
            var sell = Level(ask, upper: true, reverse: true, 1, 1 + step, null);
            if (buy.Rate > ask.Ratio + ask.RatioUncertainty) AddPassive(s.Have, s.Want, buy);
            if (1 / sell.Rate < bid.Ratio - bid.RatioUncertainty) AddPassive(s.Want, s.Have, sell);
        }
        return quotes;

        void AddImmediate(string from, string to, BookRow[] rows, bool reverse)
        {
            var levels = rows.Where(r => r.Stock > 0).Select(r => Level(r, reverse, reverse, haircut, 1, r.Stock))
                .OrderByDescending(l => l.Rate).ToArray();
            if (levels.Length > 0)
                quotes.Add(new(from, to, LegExecution.Immediate, levels, s.Id, s.CapturedAt, s.Source,
                    rows.Any(r => r.Stock is null)));
        }
        void AddPassive(string from, string to, QuoteLevel level) => quotes.Add(new(from, to,
            LegExecution.Passive, [level], s.Id, s.CapturedAt, s.Source, true));
    }

    private static QuoteLevel Level(BookRow row, bool upper, bool reverse, decimal receiveFactor, decimal payFactor, long? stock)
    {
        var exact = row.RatioUncertainty == 0 && row.RatioNumerator.HasValue && row.RatioDenominator.HasValue;
        var n = exact ? row.RatioNumerator!.Value : row.Ratio + (upper ? row.RatioUncertainty : -row.RatioUncertainty);
        var d = exact ? row.RatioDenominator!.Value : 1;
        // Workspaces written before original operands were stored contain only
        // decimal(1 / price). Recover an integer denominator only when its
        // decimal representation exactly matches the saved ratio.
        if (!exact && row.RatioUncertainty == 0 && n is > 0 and < 1)
        {
            var denominator = decimal.Round(1 / n);
            if (denominator is > 0 and <= 1_000_000_000 && 1m / denominator == n)
                (n, d) = (1, denominator);
        }
        if (reverse) (n, d) = (d, n);
        n *= receiveFactor;
        d *= payFactor;
        return new(n / d, stock, n, d);
    }
}
