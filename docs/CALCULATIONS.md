# Trade calculations

**English** · [Русский](CALCULATIONS.ru.md)

## Route type and execution

Route types are a two-step spread A→B→A, a triangle A→B→C→A, and cycles of four or five exchanges. Open conversion A→…→B is a future feature: it would compare against a direct conversion rather than measure closed-cycle profit.

Execution can use existing orders, your own orders, or a mixture. Each leg retains its execution method. Mixed mode permits both methods, including routes that use only one; an optional filter limits the number of legs that require waiting.

## Normalizing the Alt order book

The ratio r always means `I Want / I Have`. Available creates the Have→Want direction at rate r, with stock measured in Want. Competing creates the reverse Want→Have direction at rate 1/r, with stock measured in Have. The reverse market rate must not be derived by inverting Available.

The final `<`/`>` row aggregates unknown prices and cannot be treated as one price level. Rows with unknown stock are also excluded from execution.

Snapshots retain the league, both currencies, timestamp, source and recognition confidence. Only the newest snapshot of a pair is selected, regardless of orientation. If it fails the enabled filters, the app does not silently fall back to an older snapshot. Demonstration and real data are kept separate. API history uses a separate model entirely.

## Rounding and costs

The amount received at each level is rounded down to whole units; the required payment is rounded up. Execution consumes levels from best to worst. This is a conservative model, not an exact reproduction of GGG server matching: the aggregated interface does not expose individual order sizes or exact fractional ratios.

Text imports allow an absolute error of one unit in the last displayed decimal place of each non-integer value. The integer anchor of a ratio is treated as exact; a fraction hidden entirely by the game needs separate verification. JSON imports specify uncertainty explicitly with `ratioUncertainty`. A user-selected rate buffer can also apply to each leg using existing orders.

Currency profit = final starting currency + unspent starting-currency balance − starting capital. Intermediate balances are shown separately without market revaluation. Gold cost is the sum of “amount received × fee for the received currency” across all legs. Unknown fees remain unknown. The preview does not model gold spent on cancelling or replacing orders.

## Your own orders

For a two-sided book with a positive spread, own orders use the best displayed prices by default, without an implicit price improvement. A historical example: buy one Mirror for 2,962 Divine, sell it for 2,988 Divine, and gain 26 Divine if both orders fill. Competing stock is not guaranteed demand, and wait time is not predicted. A technical cap limits the amount received through an own order. Queue estimates and placing orders ahead of a price wall are future work.

## Search and trade size

The search enumerates simple cycles over all currencies in the graph, with no repeated currency except the return to the start, and up to five legs. Starting currency, budget, gold, minimum profit, freshness, snapshot time gap and rate buffer do not restrict the search by default. Zero and negative results are also shown, with profitable routes ranked first.

Without a budget, trade size grows at whole-unit output changes until the first profitable complete trade is found, so small-trade rounding does not hide a flip. If no profitable size is found, the result is the smallest complete trade that passes the enabled filters. Computational limits explicitly mark an incomplete search. With a budget, the search selects the highest profit among tested sizes, breaking ties in favour of less capital. Sizes up to 1,000 are checked exhaustively. Above that, it checks 1–128, 256 evenly spaced points, the smallest complete size and its first 512 multiples; a global optimum is not guaranteed.

Original ratio operands are retained: 2,962 × (1 : 2,962) produces exactly one unit, without decimal rounding loss. For older JSON data, an exact integer reverse price is recovered only when its decimal representation matches the stored rate.

Each currency cycle has one card. Starting currency and execution variants are selected within its steps. Reverse directions of triangles and longer cycles remain separate routes. Routes starting in different currencies are ranked by percentage return. Capital, profit and steps show their currencies; gold is not converted into currency profit. GGG history refreshes automatically and helps rank pairs to scan. It does not replace confirmed order books in profit calculations.

Results are alternatives, not a portfolio to execute simultaneously: several routes may share the same order book. Reserving liquidity and capital across a set of trades is planned separately.

## Mechanics references

- [GGG Currency Exchange API](https://www.pathofexile.com/developer/docs/reference#currencyexchange): hourly aggregates; the current hour is unavailable. An hour’s low/high are not simultaneous bid/ask prices.
- [GGG third-party policy](https://www.pathofexile.com/developer/docs#policy): capture follows a manual key press.
- [PoE2DB Currency Exchange](https://poe2db.tw/us/Currency_Exchange): gold fees, to be checked against the current game.
- [Competing Trades explanation](https://www.answersforgamers.com/competing-trades-path-of-exile/): stock units; verify reverse pair orientation on Windows when integrating changes.
