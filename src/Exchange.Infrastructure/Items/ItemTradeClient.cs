using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Exchange.Infrastructure.Items;

public sealed class TradeRateLimitException(DateTimeOffset retryAt) : Exception("Трейд ограничил запросы. Следующая попытка в " + retryAt.LocalDateTime.ToString("HH:mm:ss"))
{
    public DateTimeOffset RetryAt { get; } = retryAt;
}

// Isolated adapter for the trade website, not the supported OAuth API. No account
// cookies or private sessions. A blocked request is shown to the user, never bypassed.
public sealed class ItemTradeClient(HttpClient http, Func<DateTimeOffset>? clock = null)
{
    private const string Api = "https://www.pathofexile.com/api/trade2/";
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, DateTimeOffset> blocked = [];
    private readonly Dictionary<string, TradeSearchResult> cache = [];
    private DateTimeOffset lastSearch;
    private DateTimeOffset Now => clock?.Invoke() ?? DateTimeOffset.UtcNow;

    public async Task<TradeCatalog> LoadCatalogAsync(string? cachePath, CancellationToken token = default)
    {
        TradeCatalog fallback = TradeCatalog.Bundled;
        if (cachePath is not null)
            try
            {
                if (File.Exists(cachePath) && new FileInfo(cachePath).Length <= 12_000_000)
                {
                    using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(cachePath, token));
                    fallback = new(saved.RootElement);
                    if (File.GetLastWriteTimeUtc(cachePath) > Now.AddDays(-1).UtcDateTime) return fallback;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException) { }
        try
        {
            var data = new Dictionary<string, JsonElement>();
            foreach (var name in new[] { "stats", "items", "filters", "leagues" })
            {
                using var json = await SendAsync("data", HttpMethod.Get, "data/" + name, null, token);
                data[name] = json.RootElement.GetProperty("result").Clone();
            }
            var content = JsonSerializer.Serialize(data);
            using var merged = JsonDocument.Parse(content);
            var catalog = new TradeCatalog(merged.RootElement);
            if (cachePath is not null)
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
                    var temporary = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try { await File.WriteAllTextAsync(temporary, content, token); File.Move(temporary, cachePath, true); }
                    finally { if (File.Exists(temporary)) File.Delete(temporary); }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return catalog;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException or TradeRateLimitException) { return fallback; }
    }

    public async Task<TradeSearchResult> SearchAsync(ItemSearch query, TradeCatalog catalog, CancellationToken token = default)
    {
        var body = TradeQuery.Build(query, catalog);
        var cacheKey = query.League + "\n" + body;
        await gate.WaitAsync(token);
        try
        {
            if (cache.TryGetValue(cacheKey, out var saved) && Now - saved.RetrievedAt < TimeSpan.FromSeconds(30)) return saved;
            CheckBlocked("search");
            var pause = lastSearch.AddSeconds(2) - Now;
            if (pause > TimeSpan.Zero) await Task.Delay(pause, token);
            lastSearch = Now;
            using var search = await SendAsync("search", HttpMethod.Post, "search/poe2/" + Uri.EscapeDataString(query.League), body, token);
            var root = search.RootElement;
            var id = root.GetProperty("id").GetString();
            if (string.IsNullOrEmpty(id) || id.Length > 8192) throw new InvalidDataException("Трейд вернул некорректный поиск.");
            var total = root.GetProperty("total").GetInt32();
            var ids = root.GetProperty("result").EnumerateArray().Take(10).Select(e => e.GetString()!).ToArray();
            if (ids.Any(v => v.Length != 64 || !v.All(char.IsAsciiHexDigit))) throw new InvalidDataException("Трейд вернул некорректные идентификаторы лотов.");
            var listings = new List<TradeListing>();
            if (ids.Length > 0)
            {
                using var fetch = await SendAsync("fetch", HttpMethod.Get, "fetch/" + string.Join(',', ids) + "?realm=poe2&query=" + Uri.EscapeDataString(id), null, token);
                foreach (var entry in fetch.RootElement.GetProperty("result").EnumerateArray())
                {
                    if (entry.ValueKind == JsonValueKind.Null) continue; // withdrawn between search and fetch
                    if (!entry.TryGetProperty("listing", out var listing) || !listing.TryGetProperty("price", out var price) || price.ValueKind != JsonValueKind.Object) continue;
                    if (!price.TryGetProperty("amount", out var amount) || !amount.TryGetDecimal(out var value) || value <= 0 || value > 1_000_000_000_000) continue;
                    var currency = price.GetProperty("currency").GetString();
                    if (string.IsNullOrWhiteSpace(currency)) continue;
                    var item = entry.GetProperty("item");
                    var account = listing.TryGetProperty("account", out var seller) && seller.TryGetProperty("name", out var accountName) ? accountName.GetString() ?? "" : "";
                    DateTimeOffset? indexed = listing.TryGetProperty("indexed", out var date) && DateTimeOffset.TryParse(date.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;
                    var name = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    var type = item.TryGetProperty("baseType", out var b) ? b.GetString() ?? "" : item.TryGetProperty("typeLine", out b) ? b.GetString() ?? "" : "";
                    int? level = item.TryGetProperty("ilvl", out var ilvl) && ilvl.TryGetInt32(out var number) ? number : null;
                    listings.Add(new(entry.GetProperty("id").GetString()!, name, type, value, currency, account, indexed, level, ItemDetails(item)));
                }
            }
            var result = new TradeSearchResult(id, query.League, total, listings, TradeQuery.Summarize(listings), Now);
            if (cache.Count > 64) cache.Clear();
            cache[cacheKey] = result;
            return result;
        }
        finally { gate.Release(); }
    }

    private void CheckBlocked(string policy)
    {
        var until = new[] { blocked.GetValueOrDefault(policy), blocked.GetValueOrDefault("all") }.Max();
        if (until > Now) throw new TradeRateLimitException(until);
    }

    private async Task<JsonDocument> SendAsync(string policy, HttpMethod method, string path, string? body, CancellationToken token)
    {
        CheckBlocked(policy);
        using var request = new HttpRequestMessage(method, Api + path);
        request.Headers.UserAgent.ParseAdd("6rFlip/0.1.16 (+https://github.com/cruiserrrrrr/6rPoE2CurrecnyFlip)");
        request.Headers.Accept.ParseAdd("application/json");
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        ApplyLimits(response, policy);
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
        {
            var retry = response.Headers.RetryAfter?.Date ?? Now + (response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(60));
            if (retry < Now.AddSeconds(1)) retry = Now.AddSeconds(1);
            blocked["all"] = retry;
            throw new TradeRateLimitException(retry);
        }
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized || (int)response.StatusCode is >= 300 and < 400)
            throw new HttpRequestException("Трейд требует проверку или вход. Открой официальный сайт; автоматический обход проверки не выполняется.");
        using var buffer = new MemoryStream();
        if (response.Content.Headers.ContentLength > 12_000_000) throw new InvalidDataException("Слишком большой ответ трейда.");
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        var bytes = new byte[81920]; int read;
        while ((read = await stream.ReadAsync(bytes, token)) != 0)
        {
            if (buffer.Length + read > 12_000_000) throw new InvalidDataException("Слишком большой ответ трейда.");
            buffer.Write(bytes, 0, read);
        }
        buffer.Position = 0;
        if (response.Content.Headers.ContentType?.MediaType != "application/json") throw new HttpRequestException("Трейд вернул страницу проверки вместо данных. Открой поиск в браузере.");
        var json = await JsonDocument.ParseAsync(buffer, cancellationToken: token);
        if (!response.IsSuccessStatusCode || json.RootElement.TryGetProperty("error", out _))
        {
            var message = json.RootElement.TryGetProperty("error", out var error) && error.TryGetProperty("message", out var text) ? text.GetString() : "HTTP " + (int)response.StatusCode;
            json.Dispose(); throw new HttpRequestException("Поиск трейда: " + message);
        }
        return json;
    }

    private void ApplyLimits(HttpResponseMessage response, string policy)
    {
        if (!response.Headers.TryGetValues("X-Rate-Limit-Rules", out var rules)) return;
        foreach (var rule in string.Join(',', rules).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!response.Headers.TryGetValues("X-Rate-Limit-" + rule, out var limits) || !response.Headers.TryGetValues("X-Rate-Limit-" + rule + "-State", out var states)) continue;
            var ceilings = string.Join(',', limits).Split(','); var counts = string.Join(',', states).Split(',');
            foreach (var (ceiling, count) in ceilings.Zip(counts))
            {
                var c = ceiling.Split(':'); var s = count.Split(':');
                if (c.Length != 3 || s.Length != 3 || !int.TryParse(c[0], out var maximum) || !int.TryParse(s[0], out var used) || !int.TryParse(s[1], out var window) || !int.TryParse(s[2], out var timeout)) continue;
                var seconds = timeout > 0 ? timeout : used >= maximum ? window : 0;
                if (seconds > 0)
                {
                    var until = Now.AddSeconds(Math.Clamp(seconds, 1, 86400));
                    if (until > blocked.GetValueOrDefault(policy)) blocked[policy] = until;
                }
            }
        }
    }

    private static string ItemDetails(JsonElement item)
    {
        var lines = new List<string>();
        if (item.TryGetProperty("properties", out var properties))
            foreach (var property in properties.EnumerateArray())
            {
                var name = property.TryGetProperty("name", out var n) ? n.GetString() : "";
                var values = property.TryGetProperty("values", out var v) ? string.Join(", ", v.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.Array && a.GetArrayLength() > 0).Select(a => a[0].ToString())) : "";
                lines.Add(TradeCatalog.Normalize(name + (values.Length > 0 ? ": " + values : "")));
            }
        foreach (var kind in new[] { "implicitMods", "explicitMods", "enchantMods", "runeMods", "craftedMods", "fracturedMods", "desecratedMods" })
            if (item.TryGetProperty(kind, out var mods) && mods.ValueKind == JsonValueKind.Array)
                foreach (var mod in mods.EnumerateArray())
                {
                    var text = mod.ValueKind == JsonValueKind.String ? mod.GetString() : mod.TryGetProperty("description", out var description) ? description.GetString() : null;
                    if (text is not null) lines.Add(TradeCatalog.Normalize(text));
                }
        if (item.TryGetProperty("corrupted", out var corrupted) && corrupted.ValueKind == JsonValueKind.True) lines.Add("Corrupted");
        return string.Join('\n', lines);
    }
}
