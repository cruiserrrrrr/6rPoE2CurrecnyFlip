using System.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Exchange.Core.Localization;
using Exchange.Desktop.Localization;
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
    private string selectedLeague = "";
    private string availability = "securable";
    private string initialSelection = "important";
    private GameClickDismissal? dismissal;
    private TradeSearchResult? result;
    private bool building;
    private bool fitNewItem;
    private bool currencyNames;
    private long revision;
    internal readonly List<ItemFilterRow> FilterRows = [];
    internal event Action? ReturnToExchange;
    internal event Action? SettingsRequested;
    internal Func<TradeSearchResult, IReadOnlyList<PriceSummary>>? EstimateProvider { get; set; }
    internal Func<string?>? EstimateNoticeProvider { get; set; }
    internal int SelectedProfile { get; private set; } = -1;

    internal PriceCheckWindow(Func<ItemSearch, TradeCatalog, CancellationToken, Task<TradeSearchResult>> fetch, bool diagnostics = false)
    {
        this.fetch = fetch; this.diagnostics = diagnostics;
        InitializeComponent();
        L10n.LanguageChanged += LanguageChanged;
        SourceInitialized += (_, _) => { overlay = new(this); dismissal = new(this, HidePanel); };
        Loaded += (_, _) => overlay?.KeepOnScreen();
        IsVisibleChanged += (_, _) => { if (!IsVisible) { ItemPreview.IsOpen = false; debounce.Stop(); search?.Cancel(); revision++; } else if (item is not null && result is null) Schedule(); };
        Closed += (_, _) => { L10n.LanguageChanged -= LanguageChanged; debounce.Stop(); search?.Cancel(); overlay?.Dispose(); dismissal?.Dispose(); };
        debounce.Tick += async (_, _) => { debounce.Stop(); await SearchAsync(); };
    }

    private void LanguageChanged(object? sender, EventArgs e)
    {
        void Refresh()
        {
            // Text bindings update in place. Do not reload the item or schedule a search:
            // its chosen filters, ranges, profile and fetched results belong to the user.
            if (Listings.ItemsSource is IEnumerable<ListingRow> rows)
                foreach (var row in rows) row.RefreshLanguage();
            RefreshEstimate();
            FitContents();
        }
        if (Dispatcher.CheckAccess()) Refresh(); else Dispatcher.BeginInvoke(Refresh);
    }

    private void SetStatus(Func<string> message) => Loc.Text(Status, message);

    internal void SetLeague(string league)
    { if (selectedLeague == league) return; selectedLeague = league; Schedule(); }

    internal void HidePanel() { ItemPreview.IsOpen = false; if (overlay is null) Hide(); else overlay.Hide(); }

    internal void SetAvailability(string status)
    { if (availability == status) return; availability = status; Schedule(); }

    internal void SetInitialSelection(string mode)
    {
        if (!PriceCheckPreferences.InitialSelectionOptions.Any(o => o.Id == mode)) throw LocalizedError.Create(text => new ArgumentOutOfRangeException(nameof(mode), text), "Price.InvalidSelection");
        initialSelection = mode; // Only the next LoadItem applies this preference.
    }

    internal void Present()
    { if (overlay is null) Show(); else overlay.ShowWithoutActivation(); overlay?.KeepOnScreen(); }

    internal void Loading(string message) => Loading(() => message);
    internal void Loading(Func<string> message)
    {
        building = true; revision++; search?.Cancel(); debounce.Stop();
        item = null; result = null; RowsHost.Children.Clear(); FilterRows.Clear(); Listings.ItemsSource = null; SetListingsVisible(false);
        HeaderHost.Children.Clear(); HeaderHost.Children.Add(ItemName); HeaderHost.Children.Add(ItemBase); ItemName.Visibility = ItemBase.Visibility = Visibility.Visible;
        ItemPreview.IsOpen = false;
        Loc.Text(ItemName, () => L10n.Get("Price.ItemPrice")); ItemBase.Text = ""; Estimate.Text = ""; PriceNote.Text = ""; PriceMethod.Visibility = Visibility.Collapsed;
        SetStatus(message); SearchButton.IsEnabled = false; building = false;
    }

    internal void LoadItem(ParsedItem value, TradeCatalog data, string? league)
    {
        Loading(""); building = true; item = value; catalog = data; fitNewItem = true;
        var selection = ItemInitialSelection.Select(value, data, initialSelection);
        selectedLeague = league ?? "";
        HeaderHost.Children.Clear();
        if (value.Rarity == "unique") Header("name", value.Name, value.Name, 16);
        Header("base", value.BaseType, value.BaseType, value.Rarity == "unique" ? 13 : 16);
        Header("rarity", CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.Rarity), value.Rarity, 11);
        var properties = value.Properties.Where(p => data.PropertyKeys.Contains(p.Group + "." + p.Id)).ToArray();
        void Property(ItemProperty property) => Add("property", property.Id, property.Group, PropertyLabel(property), property.Value,
            selection.Properties.Contains(property.Group + "." + property.Id), localizedLabel: () => PropertyLabel(property));
        foreach (var property in properties.Where(p => WeaponPropertyOrder(p.Id) < 0)) Property(property);
        var weaponProperties = properties.Where(p => WeaponPropertyOrder(p.Id) >= 0).OrderBy(p => WeaponPropertyOrder(p.Id)).ToArray();
        if (weaponProperties.Length > 0)
        {
            Heading();
            foreach (var property in weaponProperties) Property(property);
        }
        Heading();
        for (var index = 0; index < value.Modifiers.Count; index++)
        {
            var mod = value.Modifiers[index];
            var row = Add("stat", "", mod.Family, mod.Text, mod.Matches.FirstOrDefault()?.Value,
                selection.Modifiers.Contains(index), matches: mod.Matches,
                ordinaryMatches: mod.Family == "fractured" ? ItemStatContext.Resolve(data.Match(mod.Text, "explicit"), value.ItemClass, value.Properties) : null);
            row.SetToolTip(() => string.Join(" · ", new[] { mod.Family, mod.Affix is { } affix ? $"{(affix == "prefix" ? "P" : "S")}{mod.Tier}" : "", row.SelectedMatch?.Hint ?? "" }.Where(t => t.Length > 0)));
        }
        var pseudo = ItemPseudoStats.Calculate(value, data).OrderByDescending(s => selection.Pseudos.Contains(s.Id)).ThenBy(s => s.Id switch
        { "pseudo.pseudo_total_life" => 0, "pseudo.pseudo_total_elemental_resistance" => 1, "pseudo.pseudo_number_of_affix_mods" => 2, _ => 3 }).ToArray();
        if (pseudo.Length > 0) Heading();
        var pseudoRows = new List<ItemFilterRow>();
        foreach (var stat in pseudo)
        {
            var row = Add("stat", stat.Id, "pseudo", stat.Text.Replace("#", Format(stat.Value)), stat.Value, selection.Pseudos.Contains(stat.Id), matches: [stat]);
            row.View.Visibility = pseudoRows.Count < 3 ? Visibility.Visible : Visibility.Collapsed;
            pseudoRows.Add(row);
        }
        if (pseudoRows.Count > 3)
        {
            var page = 0; var count = (pseudoRows.Count + 2) / 3;
            var pager = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(12, 2, 132, 2) };
            var label = new TextBlock { FontSize = 10, Foreground = (Brush)FindResource("TextSecondary"), VerticalAlignment = VerticalAlignment.Center };
            Button PageButton(string text, int direction)
            {
                var button = new Button { Style = (Style)FindResource("TextButton"), Content = text, FontSize = 12, MinHeight = 22, Padding = new(8, 2, 8, 2), Background = Brushes.Transparent, BorderThickness = new(0) };
                Loc.Set(button, ToolTipProperty, () => L10n.Get(direction < 0 ? "Price.PreviousPseudo" : "Price.NextPseudo"));
                Loc.Set(button, System.Windows.Automation.AutomationProperties.NameProperty, () => L10n.Get(direction < 0 ? "Price.PreviousPseudo" : "Price.NextPseudo"));
                button.Click += (_, _) => { page = (page + direction + count) % count; RenderPage(); };
                return button;
            }
            void RenderPage()
            {
                for (var index = 0; index < pseudoRows.Count; index++) pseudoRows[index].View.Visibility = index / 3 == page ? Visibility.Visible : Visibility.Collapsed;
                Loc.Text(label, () => L10n.Get("Price.PseudoPage", page + 1, count));
                FitContents();
            }
            pager.Children.Add(PageButton("‹", -1)); pager.Children.Add(label); pager.Children.Add(PageButton("›", 1));
            RowsHost.Children.Add(pager); Loc.Text(label, () => L10n.Get("Price.PseudoPage", page + 1, count));
        }
        foreach (var flag in value.Flags.Where(f => data.PropertyKeys.Contains("misc_filters." + f.Key) && (f.Key == "corrupted" || f.Key == "identified" && !f.Value || f.Key != "identified" && f.Value)))
            Add("flag", flag.Key, "misc_filters", (flag.Value ? "" : "Not ") + FlagLabel(flag.Key), null,
                flag.Key == "corrupted" || flag.Key == "sanctified" && flag.Value, selected: flag.Value ? "true" : "false");
        var unknown = value.Modifiers.Count(m => m.Matches.Count == 0);
        SetStatus(() => unknown == 0 ? "" : L10n.Get("Price.UnknownMods", unknown));
        building = false; SearchButton.IsEnabled = true;
        FitContents(); Schedule();
    }

    private void Header(string kind, string label, string selected, double size)
    {
        var row = new ItemFilterRow(kind, kind, "", label, null, true, Schedule, selected: selected);
        FilterRows.Add(row);
        ((Panel)row.Toggle.Parent).Children.Remove(row.Toggle);
        row.Toggle.Style = (Style)FindResource("IdentityToggle");
        row.Toggle.FontSize = size;
        if (kind is "base" or "name")
        {
            void UpdateIdentityColour() => row.Toggle.Foreground = (Brush)FindResource(row.Enabled ? "Accent" : "TextSecondary");
            row.Toggle.Checked += (_, _) => UpdateIdentityColour();
            row.Toggle.Unchecked += (_, _) => UpdateIdentityColour();
            UpdateIdentityColour();
        }
        HeaderHost.Children.Add(row.Toggle);
    }
    private ItemFilterRow Add(string kind, string id, string group, string label, decimal? value, bool enabled,
        IReadOnlyList<StatMatch>? matches = null, string? selected = null, IReadOnlyList<StatMatch>? ordinaryMatches = null, Func<string>? localizedLabel = null)
    {
        var row = new ItemFilterRow(kind, id, group, label, value, enabled, Schedule, matches, selected, ordinaryMatches, localizedLabel);
        FilterRows.Add(row); RowsHost.Children.Add(row.View); return row;
    }
    private void Heading() => RowsHost.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("Hairline"), Margin = new(24, 8, 144, 8) });
    private void FitContents()
    {
        var width = Math.Max(MinWidth, ActualWidth > 0 ? ActualWidth : Width);
        RowsHost.Measure(new Size(width, double.PositiveInfinity));
        foreach (var panel in new[] { HeaderHost, PriceSummaryPanel, ActionsPanel }) panel.Measure(new Size(width - 120, double.PositiveInfinity));
        var listingsHeight = ListingTable.Visibility == Visibility.Visible ? 112 : 0;
        MinHeight = Math.Max(360, 32 + HeaderHost.DesiredSize.Height + RowsHost.DesiredSize.Height + PriceSummaryPanel.DesiredSize.Height + ActionsPanel.DesiredSize.Height + listingsHeight + 8);
        if (fitNewItem || Height < MinHeight) Height = MinHeight;
        fitNewItem = false;
        overlay?.KeepOnScreen();
    }
    private void Schedule()
    {
        if (building || item is null) return;
        UpdateProfileState();
        revision++; search?.Cancel(); debounce.Stop(); result = null;
        ItemPreview.IsOpen = false; Listings.ItemsSource = null; SetListingsVisible(false); Estimate.Text = ""; PriceNote.Text = ""; PriceMethod.Visibility = Visibility.Collapsed;
        try { _ = ReadSearch(); }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException) { SetStatus(() => LocalizedError.Message(ex)); return; }
        SetStatus(() => L10n.Get("Price.FiltersChanged"));
        FitContents();
        debounce.Interval = TimeSpan.FromMilliseconds(850);
        if (!diagnostics && IsVisible) debounce.Start();
    }
    internal ItemSearch ReadSearch()
    {
        if (catalog is null || item is null) throw LocalizedError.Create(text => new InvalidOperationException(text), "Price.CopyFirst");
        var enabled = FilterRows.Where(r => r.Enabled).ToArray();
        string? Selected(string kind) => enabled.FirstOrDefault(r => r.Kind == kind)?.Selected;
        var stats = enabled.Where(r => r.Kind == "stat").Select(r => r.StatFilter()).ToArray();
        var request = new ItemSearch(selectedLeague, Selected("name"), Selected("base"), Selected("rarity"), stats,
            enabled.Where(r => r.Kind == "property").Select(r => new TradePropertyFilter(r.Group, r.Id, r.Range())).ToArray(),
            enabled.Where(r => r.Kind == "flag").ToDictionary(r => r.Id, r => r.Selected == "true"),
            availability, null);
        _ = TradeQuery.Build(request, catalog);
        return request;
    }
    internal async Task SearchAsync()
    {
        debounce.Stop(); search?.Cancel();
        var current = new CancellationTokenSource(); search = current; var version = ++revision;
        try
        {
            var request = ReadSearch(); SetStatus(() => L10n.Get("Price.Searching"));
            var found = await fetch(request, catalog!, current.Token);
            if (version != revision || current.IsCancellationRequested) return;
            result = found; SetListingsVisible(found.Listings.Count > 0); Listings.ItemsSource = found.Listings.Select(l => new ListingRow(l, item!.Properties.Any(p => p.Id == "aps"))).ToArray();
            MetricHeader.Text = item!.Properties.Any(p => p.Id == "aps") ? "DPS" : "Q%";
            RefreshEstimate();
            var excluded = FilterRows.Count(r => r.Kind == "stat" && r.Group != "pseudo" && r.Matches.Count == 0 && !r.Enabled);
            SetStatus(() => L10n.Get("Price.ResultStatus", found.Listings.Count, found.Total, found.RetrievedAt.LocalDateTime)
                + (excluded > 0 ? L10n.Get("Price.ExcludedMods", excluded) : ""));
            FitContents();
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (TradeRateLimitException ex)
        {
            if (version != revision) return;
            SetStatus(() => LocalizedError.Message(ex));
            debounce.Interval = TimeSpan.FromSeconds(Math.Max(1, (ex.RetryAt - DateTimeOffset.UtcNow).TotalSeconds + 1));
            if (!diagnostics && IsVisible) debounce.Start();
        }
        catch (Exception ex) { if (version == revision) SetStatus(() => LocalizedError.Message(ex)); }
        finally { if (ReferenceEquals(search, current)) search = null; current.Dispose(); if (version == revision) FitContents(); }
    }
    internal void RefreshEstimate()
    {
        if (result is not { } found) return;
        var prices = EstimateProvider?.Invoke(found) ?? found.Prices;
        Estimate.Inlines.Clear(); PriceNote.Inlines.Clear();
        var completeEstimates = new List<string>(); var completeRanges = new List<string>();
        if (prices.Count == 0) Estimate.Text = L10n.Get(found.Listings.Count == 0 ? "Price.NoListings" : "Price.NoEstimateRate");
        foreach (var price in prices)
        {
            var number = price.Median ?? price.Minimum;
            if (Estimate.Inlines.Count > 0) Estimate.Inlines.Add(" · ");
            Estimate.Inlines.Add((price.Median is not null ? "≈ " : L10n.Get("Price.FromPrice")) + PriceDisplay.Format(number) + " ");
            Estimate.Inlines.Add(new System.Windows.Documents.InlineUIContainer(new CurrencyBadge { CurrencyName = price.Currency, ShowName = false }) { BaselineAlignment = BaselineAlignment.Center });
            completeEstimates.Add(PriceDisplay.Full(number) + " " + price.Currency);
            if (PriceNote.Inlines.Count > 0) PriceNote.Inlines.Add(new System.Windows.Documents.LineBreak());
            PriceNote.Inlines.Add(PriceDisplay.Format(price.Minimum) + "–" + PriceDisplay.Format(price.Maximum) + " ");
            PriceNote.Inlines.Add(new System.Windows.Documents.InlineUIContainer(new CurrencyBadge { CurrencyName = price.Currency, ShowName = false }) { BaselineAlignment = BaselineAlignment.Center });
            PriceNote.Inlines.Add(L10n.Get("Price.Sellers", price.Sellers));
            completeRanges.Add(PriceDisplay.Full(price.Minimum) + "–" + PriceDisplay.Full(price.Maximum) + " " + price.Currency);
        }
        Estimate.ToolTip = string.Join(" · ", completeEstimates);
        PriceNote.ToolTip = string.Join("\n", completeRanges);
        if (prices.Count == 0 && found.Listings.Count == 0) PriceNote.Text = L10n.Get("Price.WidenSearch");
        var notice = EstimateNoticeProvider?.Invoke();
        PriceMethod.Text = !string.IsNullOrWhiteSpace(notice) ? notice
            : L10n.Get(prices.Any(p => p.Median is not null) ? "Price.EstimateMethod" : "Price.FewListings");
        PriceMethod.Visibility = prices.Count > 0 || !string.IsNullOrWhiteSpace(notice) ? Visibility.Visible : Visibility.Collapsed;
        FitContents();
    }

    internal void SetCurrencyNames(bool value)
    {
        if (currencyNames == value) return;
        currencyNames = value;
        Resources["ListingPriceWidth"] = new GridLength(value ? 152 : 80);
        MinWidth = value ? 624 : 552;
        Width = Math.Max(MinWidth, Width + (value ? 72 : -72));
        RefreshEstimate();
        FitContents();
    }

    private void UpdateProfileState()
    {
        var active = FilterRows.Where(r => r.Enabled && r.Kind is "stat" or "property").ToArray();
        SelectedProfile = -1;
        try
        {
            if (active.Length == 0) SelectedProfile = 0;
            else if (active.Where(r => r.Original is not null).All(r => r.Range().Min == r.Original)) SelectedProfile = 1;
            else if (active.Where(r => r.Original is not null).All(r => r.Range().Min == r.Original - Math.Abs(r.Original!.Value) * .1m)) SelectedProfile = 2;
        }
        catch (InvalidDataException) { }
        BaseProfile.IsChecked = SelectedProfile == 0;
        ExactProfile.IsChecked = SelectedProfile == 1;
        RangeProfile.IsChecked = SelectedProfile == 2;
    }

    internal void ShowError(string message) { Loading(message); Present(); }
    internal void ShowError(Func<string> message) { Loading(message); Present(); }
    private async void SearchClick(object sender, RoutedEventArgs e) => await SearchAsync();
    private void BaseClick(object sender, RoutedEventArgs e) => ApplyProfile(0);
    private void ExactClick(object sender, RoutedEventArgs e) => ApplyProfile(1);
    private void RangeClick(object sender, RoutedEventArgs e) => ApplyProfile(2);
    internal void ApplyProfile(int profile)
    {
        building = true;
        foreach (var row in FilterRows.Where(r => r.Kind is "stat" or "property"))
        {
            if (profile == 0) row.Toggle.IsChecked = false;
            if (row.Original is { } value && row.Enabled && profile is 1 or 2)
            { var delta = profile == 2 ? Math.Abs(value) * .1m : 0; row.Minimum.Text = Format(value - delta); }
        }
        building = false; Schedule();
    }
    private void SetListingsVisible(bool visible)
    {
        ListingTable.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        Surface.RowDefinitions[4].MinHeight = visible ? 86 : 0;
        // Keep the footer inside the card even when the user makes a short item taller.
        Surface.RowDefinitions[4].Height = new GridLength(1, GridUnitType.Star);
    }
    private void BrowserClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var url = result?.Url ?? new Uri("https://www.pathofexile.com/trade2/search/poe2/" + Uri.EscapeDataString(selectedLeague));
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) { SetStatus(() => LocalizedError.Message(ex)); }
    }
    internal void ReturnToCurrency() { HidePanel(); ReturnToExchange?.Invoke(); }
    private void SettingsClick(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();
    private void HideClick(object sender, RoutedEventArgs e) => HidePanel();
    private void OnKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { HidePanel(); e.Handled = true; } }
    private void DragPanel(object sender, MouseButtonEventArgs e)
    { var opacity = Opacity; Opacity = .55; try { DragMove(); } catch (InvalidOperationException) { } finally { Opacity = opacity; overlay?.KeepOnScreen(); } }
    private void ResizePanel(object sender, DragDeltaEventArgs e)
    { Width = Math.Max(MinWidth, Width + e.HorizontalChange); Height = Math.Max(MinHeight, Height + e.VerticalChange); Dispatcher.BeginInvoke(FitContents); overlay?.KeepOnScreen(); }
    private static string FlagLabel(string key) => key switch { "corrupted" => "Corrupted", "sanctified" => "Sanctified", "identified" => "Identified", "mirrored" => "Mirrored", "fractured_item" => "Fractured item", _ => key };
    private static int WeaponPropertyOrder(string id) => id switch { "dps" => 0, "pdps" => 1, "edps" => 2, "crit" => 3, "aps" => 4, _ => -1 };
    private static string PropertyLabel(ItemProperty property) => PropertyName(property) + ": " + (property.Id switch
    {
        "crit" => property.Value.ToString("0.00", CultureInfo.InvariantCulture) + "%",
        "aps" => property.Value.ToString("0.00", CultureInfo.InvariantCulture),
        "quality" => Format(property.Value) + "%",
        _ => Format(property.Value)
    });
    private static string PropertyName(ItemProperty property) => property.Id switch
    {
        "ilvl" or "quality" or "ar" or "ev" or "es" or "spirit" or "block" or "crit" or "aps" or "gem_level" or "map_tier" or "area_level" or "total_augment_sockets" or "lvl" or "dps" or "pdps" or "edps" => L10n.Get("Price.Property." + property.Id),
        _ => property.Label
    };
    private static string Format(decimal? number) => number?.ToString("0.########", CultureInfo.InvariantCulture) ?? "";
    private void ListingEnter(object sender, MouseEventArgs e)
    { if (sender is FrameworkElement { DataContext: ListingRow row }) ShowListing(row.Listing); }
    private void ListingLeave(object sender, MouseEventArgs e) => ItemPreview.IsOpen = false;
    private void ListingPreviewClick(object sender, RoutedEventArgs e)
    { if (sender is FrameworkElement { DataContext: ListingRow row }) ShowListing(row.Listing); }
    internal void ShowListing(TradeListing listing)
    {
        if (!IsVisible) return;
        PreviewCard.Width = Math.Max(320, MainCard.ActualWidth);
        PreviewCard.Show(listing); ItemPreview.IsOpen = true;
    }
    private sealed record ListingRow(TradeListing Listing, bool Weapon) : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public void RefreshLanguage() => PropertyChanged?.Invoke(this, new(nameof(Age)));
        public string PriceText => Format(Listing.Price);
        public string ItemLevel => (Listing.ItemLevel ?? Listing.Item?.ItemLevel)?.ToString(CultureInfo.InvariantCulture) ?? "—";
        public string Metric => (Weapon ? Listing.Item?.Dps : Listing.Item?.Quality) is { } number ? Format(number) : "—";
        public string Age
        {
            get
            {
                if (Listing.Indexed is not { } date) return "—";
                var age = DateTimeOffset.UtcNow - date;
                return age.TotalMinutes < 1 ? L10n.Get("Price.AgeNow") : age.TotalHours < 1 ? L10n.Get("Price.AgeMinutes", (int)age.TotalMinutes) : age.TotalDays < 1 ? L10n.Get("Price.AgeHours", (int)age.TotalHours) : L10n.Get("Price.AgeDays", (int)age.TotalDays);
            }
        }
    }
}
