using System.Text.Json;
using Exchange.Core;
using Exchange.Infrastructure;

try
{
    var now = DateTimeOffset.UtcNow;
    if (args is ["history", ..])
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var hour = HistoryClient.LatestCompletedHour(now);
        var page = await new HistoryClient(http).ReadHourAsync(hour, now);
        var markets = page.Markets.Where(m => m.League == "Conquerors of Wraeclast").ToArray();
        Console.WriteLine($"Historical hour {hour:u}: {markets.Length} markets; next cursor {page.NextChangeId}. Not live quotes.");
        return 0;
    }
    if (args is ["export-demo", var path])
    {
        await WorkspaceStore.WriteAsync(path, DemoData.Create(now));
        Console.WriteLine($"Synthetic demo written to {path}");
        return 0;
    }
    var demo = args.Length == 0 || args[0] == "demo";
    var document = demo ? DemoData.Create(now) : await WorkspaceStore.ReadAsync(args[0]);
    var mode = args.Length > 1 ? Enum.Parse<ExecutionMode>(args[1], ignoreCase: true) : ExecutionMode.Immediate;
    var options = new SearchOptions { StartCurrency = "chaos", Budget = 100, MinimumProfit = 1, Mode = mode, MaximumHops = 5, MaximumPassiveLegs = 5 };
    var report = new RouteSearch().Find(document, options, now);
    Console.WriteLine(demo ? "DEMO ONLY — synthetic prices, not trading advice or current quotes." : $"League: {document.League}");
    foreach (var route in report.Routes.Take(15))
    {
        var chain = string.Join(" → ", route.Legs.Select(l => l.From).Append(route.Legs[^1].To));
        Console.WriteLine($"{chain}: {route.StartingAmount} → {route.ReturnedAmount}; +{route.Profit} ({route.ProfitPercent:F2}%); gold {route.Gold?.ToString() ?? "unknown"}; {(route.Conditional ? "CONDITIONAL" : "snapshot estimate")}");
    }
    foreach (var notice in report.Notices) Console.WriteLine(notice);
    return 0;
}
catch (Exception error) when (error is ArgumentException or IOException or JsonException or HttpRequestException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
