using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Exchange.Infrastructure.Items;

namespace Exchange.Desktop;

public partial class PriceCheckWindow : Window
{
    private readonly Func<ItemSearch, TradeCatalog, CancellationToken, Task<TradeSearchResult>> fetch;
    private readonly bool diagnostics;
    private readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(850) };
    private CancellationTokenSource? search;
    private OverlayWindowController? overlay;
    private TradeCatalog? catalog;
    private ParsedItem? item;
    private TradeSearchResult? result;
    private bool building;
    private long revision;
    internal readonly List<ItemFilterRow> FilterRows = [];
    internal event Action? ReturnToExchange;

    internal PriceCheckWindow(Func<ItemSearch, TradeCatalog, CancellationToken, Task<TradeSearchResult>> fetch, bool diagnostics = false)
    {
        this.fetch = fetch; this.diagnostics = diagnostics;
        InitializeComponent();
        SourceInitialized += (_, _) => overlay = new(this);
        Loaded += (_, _) => overlay?.KeepOnScreen();
        IsVisibleChanged += (_, _) => { if (!IsVisible) { debounce.Stop(); search?.Cancel(); revision++; } };
        Closed += (_, _) => { debounce.Stop(); search?.Cancel(); overlay?.Dispose(); };
        debounce.Tick += async (_, _) => { debounce.Stop(); await SearchAsync(); };
    }

    internal void Present()
    { if (overlay is null) Show(); else overlay.ShowWithoutActivation(); overlay?.KeepOnScreen(); }

    internal void Loading(string message)
    {
        building = true; revision++; search?.Cancel(); debounce.Stop();
        item = null; result = null; RowsHost.Children.Clear(); FilterRows.Clear(); Listings.ItemsSource = null; SetListingsVisible(false);
        ItemName.Text = "Цена предмета"; ItemBase.Text = ""; Estimate.Text = ""; PriceNote.Text = ""; PriceMethod.Visibility = Visibility.Collapsed;
        Status.Text = message; SearchButton.IsEnabled = false; building = false;
    }

    internal void LoadItem(ParsedItem value, TradeCatalog data, string? league)
    {
        Loading(""); building = true; item = value; catalog = data;
        ItemName.Text = value.Name.Length > 0 ? value.Name : value.BaseType; ItemBase.Text = value.BaseType + " · " + value.Rarity + (value.Properties.FirstOrDefault(p => p.Id == "ilvl") is { } level ? " · ilvl " + Format(level.Value) : "");
        League.ItemsSource = data.Leagues;
        League.SelectedItem = data.Leagues.Contains(league ?? "") ? league : data.Leagues.FirstOrDefault(l => l != "Standard" && !l.Contains("Hardcore", StringComparison.OrdinalIgnoreCase)) ?? data.Leagues.First();
        TradeStatus.ItemsSource = new[] { new TradeOption("available", "Все доступные"), new("securable", "Мгновенный выкуп"), new("online", "Онлайн"), new("any", "Любой статус") }.Where(o => data.Options["status_filters.status"].Any(s => s.Id == o.Id)).ToArray();
        TradeStatus.SelectedValue = "available";
        PriceCurrency.ItemsSource = new[] { new TradeOption("", "Любая валюта") }.Concat(data.Options["trade_filters.price"].Where(o => o.Id.Length > 0)).ToArray();
        PriceCurrency.SelectedValue = "";
        Add("base", "type", "", "База предмета", null, true, options: data.Items.Select(i => i.Type).Distinct().Order().Select(t => new TradeOption(t, t)).ToArray(), selected: value.BaseType);
        if (value.Rarity == "unique")
            Add("name", "name", "", "Уникальное название", null, true, options: data.Items.Where(i => i.Name is not null).Select(i => i.Name!).Distinct().Order().Select(n => new TradeOption(n, n)).ToArray(), selected: value.Name);
        Add("rarity", "rarity", "", "Редкость", null, true, options: data.Options["type_filters.rarity"], selected: value.Rarity.ToLowerInvariant());
        foreach (var property in value.Properties.Where(p => data.PropertyKeys.Contains(p.Group + "." + p.Id)))
            Add("property", property.Id, property.Group, property.Label + ": " + Format(property.Value), property.Value, false);
        foreach (var flag in value.Flags.Where(f => data.PropertyKeys.Contains("misc_filters." + f.Key)))
            Add("flag", flag.Key, "misc_filters", FlagLabel(flag.Key), null, flag.Key == "corrupted", options: [new("true", "Да"), new("false", "Нет")], selected: flag.Value ? "true" : "false");
        var propertyRows = RowsHost.Children.Cast<UIElement>().ToArray();
        RowsHost.Children.Clear();
        var properties = new StackPanel { Visibility = Visibility.Collapsed };
        foreach (var row in propertyRows) properties.Children.Add(row);
        var propertyToggle = new Button { Content = "▸ Свойства · база, качество, сокеты", HorizontalAlignment = HorizontalAlignment.Left, Margin = new(16, 2, 0, 4), Padding = new(0, 4, 8, 4), MinHeight = 28, FontSize = 12, Background = Brushes.Transparent, BorderThickness = new(0) };
        propertyToggle.Click += (_, _) => { var open = properties.Visibility != Visibility.Visible; properties.Visibility = open ? Visibility.Visible : Visibility.Collapsed; propertyToggle.Content = (open ? "▾" : "▸") + " Свойства · база, качество, сокеты"; };
        RowsHost.Children.Add(propertyToggle); RowsHost.Children.Add(properties);
        Heading("Моды предмета");
        foreach (var mod in value.Modifiers)
        {
            var label = mod.Text + (mod.Affix is { } affix ? $"  · {(affix == "prefix" ? "P" : "S")}{mod.Tier}" : "") + (mod.Family == "explicit" ? "" : "  · " + mod.Family);
            Add("stat", "", mod.Family, label, mod.Matches.Count == 1 ? mod.Matches[0].Value : null,
                value.Rarity != "unique" && mod.Matches.Count == 1, matches: mod.Matches);
        }
        var pseudo = ItemPseudoStats.Calculate(value, data);
        if (pseudo.Count > 0) Heading("Псевдо · суммы и аффиксы");
        foreach (var stat in pseudo) Add("stat", stat.Id, "pseudo", stat.Text.Replace("#", Format(stat.Value)), stat.Value, false, matches: [stat]);
        RowsHost.Children.Add(new Expander { Header = "Текст предмета", Margin = new(16, 12, 160, 12), Content = new TextBox { Text = value.Raw, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 11, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        var unknown = value.Modifiers.Count(m => m.Matches.Count == 0);
        var ambiguous = value.Modifiers.Count(m => m.Matches.Count > 1);
        Status.Text = unknown + ambiguous == 0 ? "Фильтры обновляют поиск автоматически." : $"Не включены: {unknown} нераспознанных, {ambiguous} неоднозначных модов. Выбери вариант для неоднозначных строк.";
        building = false; SearchButton.IsEnabled = true; PropertyScroll.ScrollToTop();
        Schedule();
    }

    private void Add(string kind, string id, string group, string label, decimal? value, bool enabled,
        IReadOnlyList<StatMatch>? matches = null, IReadOnlyList<TradeOption>? options = null, string? selected = null)
    {
        var row = new ItemFilterRow(kind, id, group, label, value, enabled, Schedule, matches, options, selected);
        FilterRows.Add(row); RowsHost.Children.Add(row.View);
    }
    private void Heading(string text) => RowsHost.Children.Add(new TextBlock { Text = text, Margin = new(16, 14, 160, 6), FontWeight = FontWeights.SemiBold, FontSize = 12 });
    private void FilterChanged(object sender, SelectionChangedEventArgs e) => Schedule();
    private void Schedule()
    {
        if (building || item is null) return;
        revision++; search?.Cancel(); debounce.Stop(); result = null;
        Listings.ItemsSource = null; SetListingsVisible(false); Estimate.Text = ""; PriceNote.Text = ""; PriceMethod.Visibility = Visibility.Collapsed;
        try { _ = ReadSearch(); }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException) { Status.Text = ex.Message; return; }
        Status.Text = "Фильтры изменены · обновляю поиск…";
        debounce.Interval = TimeSpan.FromMilliseconds(850);
        if (!diagnostics && IsVisible) debounce.Start();
    }
    internal ItemSearch ReadSearch()
    {
        if (catalog is null || item is null) throw new InvalidOperationException("Сначала скопируй предмет в игре.");
        var enabled = FilterRows.Where(r => r.Enabled).ToArray();
        string? Selected(string kind) => enabled.FirstOrDefault(r => r.Kind == kind)?.Selected;
        var stats = enabled.Where(r => r.Kind == "stat").Select(r =>
        {
            var stat = r.SelectedMatch ?? throw new InvalidDataException("Выбери вариант для включённого неоднозначного мода.");
            return new TradeStatFilter(stat.Id, stat.Value is null ? new() : r.Range(), stat.Option);
        }).ToArray();
        var request = new ItemSearch(League.SelectedItem as string ?? "", Selected("name"), Selected("base"), Selected("rarity"), stats,
            enabled.Where(r => r.Kind == "property").Select(r => new TradePropertyFilter(r.Group, r.Id, r.Range())).ToArray(),
            enabled.Where(r => r.Kind == "flag").ToDictionary(r => r.Id, r => r.Selected == "true"),
            TradeStatus.SelectedValue as string ?? "available", PriceCurrency.SelectedValue is string { Length: > 0 } currency ? currency : null);
        _ = TradeQuery.Build(request, catalog);
        return request;
    }
    internal async Task SearchAsync()
    {
        debounce.Stop(); search?.Cancel();
        var current = new CancellationTokenSource(); search = current; var version = ++revision;
        try
        {
            var request = ReadSearch(); Status.Text = "Ищу объявления…";
            var found = await fetch(request, catalog!, current.Token);
            if (version != revision || current.IsCancellationRequested) return;
            result = found; SetListingsVisible(found.Listings.Count > 0); Listings.ItemsSource = found.Listings.Select(l => new ListingRow(l)).ToArray();
            Estimate.Text = found.Prices.Count == 0 ? "Нет объявлений" : string.Join(" · ", found.Prices.Select(p => p.Median is { } median ? $"≈ {Format(median)} {Currency(p.Currency)}" : $"от {Format(p.Minimum)} {Currency(p.Currency)}"));
            PriceNote.Text = found.Prices.Count == 0 ? "Попробуй отключить часть модов или расширить диапазон." : string.Join("\n", found.Prices.Select(p => $"{Format(p.Minimum)}–{Format(p.Maximum)} {Currency(p.Currency)} · продавцов: {p.Sellers}"));
            PriceMethod.Text = found.Prices.Any(p => p.Median is not null) ? "Медиана нижней выборки · цены объявлений" : "Мало объявлений для оценки";
            PriceMethod.Visibility = found.Prices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Status.Text = $"Показано {found.Listings.Count} из {found.Total} · {found.RetrievedAt.LocalDateTime:HH:mm:ss}";
            var excluded = FilterRows.Count(r => r.Kind == "stat" && r.Group != "pseudo" && r.Matches.Count != 1 && !r.Enabled);
            if (excluded > 0) Status.Text += $" · без {excluded} модов, требующих проверки";
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (TradeRateLimitException ex)
        {
            if (version != revision) return;
            Status.Text = ex.Message;
            debounce.Interval = TimeSpan.FromSeconds(Math.Max(1, (ex.RetryAt - DateTimeOffset.UtcNow).TotalSeconds + 1));
            if (!diagnostics && IsVisible) debounce.Start();
        }
        catch (Exception ex) { if (version == revision) Status.Text = ex.Message; }
        finally { if (ReferenceEquals(search, current)) search = null; current.Dispose(); }
    }
    internal void ShowError(string message) { Loading(message); Present(); }
    private async void SearchClick(object sender, RoutedEventArgs e) => await SearchAsync();
    private void BaseClick(object sender, RoutedEventArgs e) => ApplyProfile(0);
    private void ExactClick(object sender, RoutedEventArgs e) => ApplyProfile(1);
    private void RangeClick(object sender, RoutedEventArgs e) => ApplyProfile(2);
    internal void ApplyProfile(int profile)
    {
        building = true;
        foreach (var row in FilterRows.Where(r => r.Kind == "stat"))
        {
            if (profile == 0) row.Toggle.IsChecked = false;
            if (profile == 1) row.Toggle.IsChecked = row.Group != "pseudo" && row.SelectedMatch is not null;
            if (row.SelectedMatch?.Value is { } value && (profile == 1 || profile == 2 && row.Enabled))
            { var delta = profile == 2 ? Math.Abs(value) * .1m : 0; row.SetRange(value - delta, value + delta); }
        }
        building = false; Schedule();
    }
    private void SetListingsVisible(bool visible)
    {
        Listings.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        Surface.RowDefinitions[4].MinHeight = visible ? 86 : 0;
        Surface.RowDefinitions[4].Height = visible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
    }
    private void BrowserClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var url = result?.Url ?? new Uri("https://www.pathofexile.com/trade2/search/poe2/" + Uri.EscapeDataString(League.SelectedItem as string ?? "Standard"));
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }
    private void BackClick(object sender, RoutedEventArgs e) { Hide(); ReturnToExchange?.Invoke(); }
    private void HideClick(object sender, RoutedEventArgs e) => Hide();
    private void OnKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { Hide(); e.Handled = true; } }
    private void DragPanel(object sender, MouseButtonEventArgs e)
    { var opacity = Opacity; Opacity = .55; try { DragMove(); } catch (InvalidOperationException) { } finally { Opacity = opacity; overlay?.KeepOnScreen(); } }
    private void ResizePanel(object sender, DragDeltaEventArgs e)
    { Width = Math.Max(MinWidth, Width + e.HorizontalChange); Height = Math.Max(MinHeight, Height + e.VerticalChange); overlay?.KeepOnScreen(); }
    private static string FlagLabel(string key) => key switch { "corrupted" => "Corrupted", "identified" => "Identified", "mirrored" => "Mirrored", "fractured_item" => "Fractured item", _ => key };
    private static string Format(decimal? number) => number?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
    private static string Currency(string id) => id switch { "divine" => "div", "exalted" => "ex", "chaos" => "chaos", _ => id };
    private sealed record ListingRow(TradeListing Listing)
    {
        public string Title => string.Join(" · ", new[] { Listing.Name, Listing.BaseType }.Where(s => s.Length > 0));
        public ImageSource? PriceIcon => CurrencyBadge.Icon(Listing.Currency);
        public string PriceText => Format(Listing.Price) + " " + Currency(Listing.Currency);
        public string SellerInfo => Listing.Seller + (Listing.ItemLevel is { } level ? " · ilvl " + level : "") + (Listing.Indexed is { } time ? " · " + time.LocalDateTime.ToString("dd.MM HH:mm") : "");
        public string Details => Listing.Details;
    }
}
