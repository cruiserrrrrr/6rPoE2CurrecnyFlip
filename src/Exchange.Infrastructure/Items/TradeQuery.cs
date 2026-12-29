using System.Globalization;
using System.Text.Json;

namespace Exchange.Infrastructure.Items;

public static class TradeQuery
{
    public static string Build(ItemSearch search, TradeCatalog catalog)
    {
        if (!catalog.Leagues.Contains(search.League)) throw new InvalidDataException("Выбери доступную лигу трейда.");
        
        if (search.BaseType is { } type && !catalog.Items.Any(i => i.Type == type)) throw new InvalidDataException("База не найдена в каталоге трейда: " + type);
        if (search.Name is { } name && !catalog.Items.Any(i => i.Name == name && (search.BaseType is null || i.Type == search.BaseType))) throw new InvalidDataException("Название не найдено у этой базы. Для редких предметов используй базу, а не случайное имя.");
        var query = new Dictionary<string, object> { ["status"] = new { option = search.Status } };
        if (search.Name is not null) query["name"] = search.Name;
        if (search.BaseType is not null) query["type"] = search.BaseType;
        ValidateOption("status_filters.status", search.Status);
        var groups = new Dictionary<string, Dictionary<string, object>>();
        void Set(string group, string id, object value)
        {
            if (!catalog.PropertyKeys.Contains(group + "." + id)) throw new InvalidDataException("Фильтр отсутствует в текущем трейде: " + id);
            if (!groups.TryGetValue(group, out var filters)) groups[group] = filters = [];
            filters[id] = value;
        }
        if (search.Category is not null) { ValidateOption("type_filters.category", search.Category); Set("type_filters", "category", new { option = search.Category }); }
        if (search.Rarity is not null) { ValidateOption("type_filters.rarity", search.Rarity); Set("type_filters", "rarity", new { option = search.Rarity }); }
        foreach (var filter in search.Properties)
        {
            if (filter.Range.Min is null && filter.Range.Max is null) throw new InvalidDataException("Укажи минимум или максимум включённого свойства.");
            Set(filter.Group, filter.Id, Range(filter.Range));
        }
        foreach (var flag in search.Flags) Set("misc_filters", flag.Key, new { option = flag.Value ? "true" : "false" });
        var price = new Dictionary<string, object> { ["min"] = .000000001m };
        if (search.Currency is not null) { ValidateOption("trade_filters.price", search.Currency); price["option"] = search.Currency; }
        Set("trade_filters", "price", price);
        if (search.Indexed is not null) { ValidateOption("trade_filters.indexed", search.Indexed); Set("trade_filters", "indexed", new { option = search.Indexed }); }
        Set("trade_filters", "collapse", new { option = "true" });
        var stats = new List<object>();
        var statGroups = new List<object>();
        if (search.Stats.Count > 32) throw new InvalidDataException("Оставь не больше 32 модов за один поиск.");
        object Filter(TradeStatFilter filter)
        {
            var definition = catalog.Stats.FirstOrDefault(s => s.Id == filter.Id) ?? throw new InvalidDataException("Неизвестный мод трейда.");
            var value = Range(filter.Range);
            if (filter.Option is { } option)
            {
                if (!definition.Options.Any(o => o.Id == option)) throw new InvalidDataException("Неизвестный вариант мода.");
                value["option"] = long.TryParse(option, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric) ? numeric : option;
            }
            return new { id = filter.Id, value };
        }
        foreach (var filter in search.Stats)
        {
            if (filter.Alternatives is { Count: > 0 } alternatives)
            {
                if (alternatives.Count > 16 || alternatives.Any(a => a.Alternatives is not null)) throw new InvalidDataException("Слишком много вариантов мода.");
                statGroups.Add(new { type = "count", value = new { min = 1 }, filters = new[] { filter }.Concat(alternatives).Select(Filter).ToArray() });
            }
            else stats.Add(Filter(filter));
        }
        statGroups.Insert(0, new { type = "and", filters = stats });
        query["stats"] = statGroups;
        query["filters"] = groups.ToDictionary(g => g.Key, g => new { filters = g.Value });
        return JsonSerializer.Serialize(new { query, sort = new { price = "asc" } });

        void ValidateOption(string key, string value)
        {
            if (!catalog.Options.TryGetValue(key, out var options) || !options.Any(o => o.Id == value)) throw new InvalidDataException("Недоступное значение фильтра: " + value);
        }
    }

    private static Dictionary<string, object> Range(TradeRange range)
    {
        if (range.Min is < -1_000_000_000 or > 1_000_000_000 || range.Max is < -1_000_000_000 or > 1_000_000_000 || range.Min > range.Max)
            throw new InvalidDataException("Проверь диапазон: минимум не должен превышать максимум.");
        var result = new Dictionary<string, object>();
        if (range.Min is { } min) result["min"] = min;
        if (range.Max is { } max) result["max"] = max;
        return result;
    }

    public static IReadOnlyList<PriceSummary> Summarize(IEnumerable<TradeListing> source) => source
        .Where(l => l.Price > 0 && l.Seller.Length > 0)
        .GroupBy(l => l.Currency).Select(g =>
        {
            var prices = g.GroupBy(l => l.Seller, StringComparer.OrdinalIgnoreCase).Select(s => s.Min(l => l.Price)).Order().ToArray();
            var middle = prices.Length / 2;
            decimal? median = prices.Length < 3 ? null : prices.Length % 2 == 0 ? prices[middle - 1] / 2 + prices[middle] / 2 : prices[middle];
            return new PriceSummary(g.Key, prices.Length, median, prices[0], prices[^1]);
        }).OrderByDescending(p => p.Sellers).ToArray();
}
