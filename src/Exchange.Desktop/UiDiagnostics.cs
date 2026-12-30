using Exchange.Core.Localization;
using Exchange.Desktop.Localization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Exchange.Core;
using Exchange.Infrastructure;
using Exchange.Infrastructure.Items;
using Exchange.Desktop.Capture;

namespace Exchange.Desktop;

internal static class UiDiagnostics
{
    public static async Task<int> RunAsync(string directory)
    {
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        try
        {
            L10n.SetLanguage("en");
            // No workspace reads/writes, API requests or game capture.
            // Native input uses a dedicated test window and fixture clipboard only.
            // A second test window represents the game and owns input focus.
            var game = new Window { Title = "Overlay focus test", Left = 0, Top = 0, Width = SystemParameters.WorkArea.Width, Height = SystemParameters.WorkArea.Height, Background = Brushes.DarkSlateGray };
            game.Show(); game.Activate();
            await Idle(game);
            var foreground = OverlayWindowController.GetForegroundWindow();
            OverlayWindowController.GamePredicate = w => w == new System.Windows.Interop.WindowInteropHelper(game).Handle;
            var main = new MainWindow(diagnosticMode: true) { Left = game.Left + 40, Top = game.Top + 40 };
            main.Show();
            await Idle(main);
            if (OverlayWindowController.GetForegroundWindow() != foreground)
                throw new InvalidOperationException("Showing the overlay stole foreground focus.");
            if (main.WindowStyle != WindowStyle.None || !main.AllowsTransparency || main.ShowActivated || !main.Topmost)
                throw new InvalidOperationException($"Overlay contract: style={main.WindowStyle}, transparent={main.AllowsTransparency}, activate={main.ShowActivated}, topmost={main.Topmost}, visible={main.IsVisible}.");
            foreach (var weight in new[] { FontWeights.Normal, FontWeights.Medium })
            {
                var typeface = new Typeface(main.FontFamily, FontStyles.Normal, weight, FontStretches.Normal);
                if (!typeface.TryGetGlyphTypeface(out var glyph) || !glyph.FamilyNames.Values.Any(n => n.Contains("Inter")) || !glyph.CharacterToGlyphMap.ContainsKey('Ж'))
                    throw new InvalidOperationException("Embedded Inter font or Cyrillic glyphs did not resolve.");
            }
            AssertVisible(main.SettingsButton, main);
            AssertVisible(main.StatusLabel, main);
            await CaptureAsync(main, Path.Combine(directory, "overlay-empty.png"));
            await main.LoadDiagnosticMarketAsync();
            await CaptureAsync(main, Path.Combine(directory, "overlay-pairs.png"));
            main.OverlayTabs.SelectedItem = main.RoutesTab;
            await CaptureAsync(main, Path.Combine(directory, "overlay-routes.png"));
            AssertVisible(main.SearchButton, main);
            main.SetSettingsOpen(true);
            var settings = main.GlobalSettingsWindow ?? throw new InvalidOperationException("Global settings window was not created.");
            await CaptureAsync(settings, Path.Combine(directory, "overlay-settings.png"));
            AssertVisible(main.HistoryLeagueBox, settings);
            AssertVisible(main.ListingAvailability, settings);
            main.SetSettingsOpen(false);
            main.SetRouteFiltersOpen(true);
            main.KindBox.IsDropDownOpen = true;
            await Idle(main);
            if (main.KindBox.Template.FindName("PART_Popup", main.KindBox) is Popup { Child: FrameworkElement menu })
                await CaptureAsync(menu, Path.Combine(directory, "route-menu.png"));
            else throw new InvalidOperationException("Route selector popup did not open.");
            main.KindBox.IsDropDownOpen = false;
            main.SetRouteFiltersOpen(false);
            main.Width = main.MinWidth;
            main.Height = main.MinHeight;
            main.OverlayTabs.SelectedItem = main.ReviewTab;
            var book = (BookEditor)main.ReviewHost.Content;
            book.BookText.Text = "Available Trades\n22.79 : 1 319\n22.78 : 1 1116\n<22.76 : 1 732030\nCompeting Trades\n22.80 : 1 10\n22.90 : 1 100\n>23 : 1 34997";
            book.Have.Text = "";
            book.Want.Text = "Divine Orb";
            book.ErrorLabel.Text = "Не удалось прочитать I Have. Введи название из игры — строки стакана сохранены.";
            await CaptureAsync(main, Path.Combine(directory, "overlay-review-compact.png"));
            AssertVisible(book.ConfirmButton, main);
            AssertVisible(book.ErrorLabel, main);
            // Confirming invalid input must remain in this pane, with no modal window.
            book.ConfirmButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (book.Result is not null || !book.ErrorLabel.Text.Contains("I Have") || Application.Current.Windows.Cast<Window>().Count(w => w.IsVisible) != 2)
                throw new InvalidOperationException("Inline validation did not preserve the review pane.");
            var before = book.BookText.Text;
            main.Left = game.Left + game.ActualWidth - main.Width - 16;
            var compactPosition = new Point(main.Left, main.Top);
            main.SetSettingsOpen(true); main.SetSettingsOpen(false);
            await Idle(main);
            if (Math.Abs(main.Left - compactPosition.X) > 1 || Math.Abs(main.Top - compactPosition.Y) > 1)
                throw new InvalidOperationException("Opening settings moved the compact overlay permanently.");
            main.SetCollapsed(true);
            await CaptureAsync(main, Path.Combine(directory, "overlay-collapsed.png"));
            if (main.ActualHeight > 35 || main.ActualWidth > 125 || main.OverlayBody.IsVisible) throw new InvalidOperationException("Collapsed overlay still covers the game.");
            main.SetCollapsed(false);
            await Idle(main);
            if (book.BookText.Text != before) throw new InvalidOperationException("Draft was lost while changing overlay view.");
            AssertVisible(book.ConfirmButton, main);
            // The preview test needs an image, not a private full-screen capture.
            var fixture = new BitmapImage(new Uri(Path.GetFullPath("tests/Fixtures/alt-order-book.png")));
            book.ApplyOcr("Divine Orb", "Chaos Orb", before, DateTimeOffset.UtcNow, fixture);
            book.PreviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await CaptureAsync(main, Path.Combine(directory, "overlay-source.png"));
            if (!book.PreviewPane.IsVisible || Application.Current.Windows.Cast<Window>().Count(w => w.IsVisible) != 2)
                throw new InvalidOperationException("Screenshot preview opened outside the overlay.");
            book.FullFrame.IsChecked = true;
            book.PreviewZoom.Value = 1;
            book.PreviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (book.BookText.Text != before) throw new InvalidOperationException("Image preview changed book data.");
            book.ConfirmButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (ReferenceEquals(main.ReviewHost.Content, book) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(25);
                await Idle(main);
            }
            if (ReferenceEquals(main.ReviewHost.Content, book) || main.PairsList.Items.Count != 1 || Application.Current.Windows.Cast<Window>().Count(w => w.IsVisible) != 2)
                throw new InvalidOperationException("Confirmed book did not return to the same overlay: " + book.ErrorLabel.Text);
            // The same native show/hide sequence as a hotkey scan must retain focus.
            main.WindowState = WindowState.Minimized;
            game.Activate(); await Idle(game);
            foreground = OverlayWindowController.GetForegroundWindow();
            main.WithOverlayHidden(() =>
            {
                if (main.IsVisible) throw new InvalidOperationException("Overlay was visible during screen capture.");
                return true;
            });
            await Idle(main);
            if (OverlayWindowController.GetForegroundWindow() != foreground || main.WindowState != WindowState.Normal || !main.IsVisible)
                throw new InvalidOperationException("Restoring the minimized overlay after capture changed focus or visibility.");
            try { main.WithOverlayHidden<bool>(() => throw new InvalidOperationException("capture sentinel")); }
            catch (InvalidOperationException ex) when (ex.Message == "capture sentinel") { }
            if (!main.IsVisible || OverlayWindowController.GetForegroundWindow() != foreground)
                throw new InvalidOperationException("Capture failure did not restore the overlay without activation.");
            main.SetCollapsed(false);
            main.SetSettingsOpen(false);
            main.OverlayTabs.SelectedItem = main.PairsTab;
            await Task.Delay(250);
            var tabStart = main.OverlayTabs.SelectionX;
            main.OverlayTabs.SelectedItem = main.RoutesTab;
            await Idle(main); await Task.Delay(70);
            var tabMiddle = main.OverlayTabs.SelectionX;
            await Task.Delay(200);
            var tabEnd = main.OverlayTabs.SelectionX;
            if (InterfaceMotion.Enabled && !(tabMiddle > tabStart && tabMiddle < tabEnd))
                throw new InvalidOperationException("Selected tab background did not move smoothly.");
            var expanded = main.Height;
            main.SetCollapsed(true);
            await Task.Delay(70);
            if (InterfaceMotion.Enabled && !(main.Height > 34 && main.Height < expanded))
                throw new InvalidOperationException("Overlay collapse jumped instead of animating.");
            main.SetCollapsed(false); main.SetCollapsed(true); main.SetCollapsed(false);
            await Task.Delay(250); await Idle(main);
            if (Math.Abs(main.Height - expanded) > 1 || !main.OverlayBody.IsVisible || main.OverlayBody.Opacity < .99)
                throw new InvalidOperationException("Interrupted collapse did not restore the panel.");
            await CheckSearchFilters(main, directory);
            await CheckAutomation(main, game, directory);
            main.SetSettingsOpen(true);
            main.SelectSettingsTab("updates");
            main.InstallZipButton.BringIntoView();
            await CaptureAsync(settings, Path.Combine(directory, "overlay-updates.png"));
            AssertVisible(main.CheckUpdateButton, settings);
            AssertVisible(main.InstallZipButton, settings);
            main.SetSettingsOpen(false);
            await CheckLanguageSwitch(main, settings, directory);
            await CheckHotkeySettings(main, settings, game, directory);
            await NativeInputDiagnostics.CheckAsync(main, game);
            await NativeInputDiagnostics.CheckRebindingAsync(main, game);
            await CheckPriceOverlay(main, game, directory);
            await CheckIndependentPanels(main, game, directory);
            await CheckGameLifecycle(main, game);
            main.Close(); game.Close();
            await File.WriteAllTextAsync(Path.Combine(directory, "result.json"), JsonSerializer.Serialize(new
            {
                status = "passed", checks = new[] { "nonactivating-show", "overlay-chrome", "compact-controls", "inline-validation", "draft-preservation", "collapse", "capture-focus", "inline-preview", "inline-confirmation", "minimized-restore", "capture-error-restore", "settings-position-restore", "optional-filter-defaults", "disabled-filter-values-ignored", "mirror-profit-26", "one-card-per-cycle", "execution-variant-details", "budget-9999-hops-2", "specific-filter-validation", "update-controls", "sliding-active-tab", "smooth-collapse", "interrupted-transition", "tab-content-contrast", "automatic-filter-recalculation", "background-validation-no-focus", "history-diagnostics-offline", "guided-scan-progression", "local-currency-icons", "price-external-sidebar", "price-row-alignment", "price-filter-query", "price-pseudo-toggles", "price-stale-response", "price-small-estimate-rounding", "price-catalyst-quality", "price-fractured-crafted", "hotkey-recording", "hotkey-cancel", "hotkey-conflict-rollback", "hotkey-persistence", "hotkey-live-rebind", "hotkey-game-only", "hotkey-reset", "hotkey-localized-hints", "price-custom-held-modifiers", "price-held-left-control", "price-held-right-control", "price-ownerless-clipboard", "game-only-visibility", "game-minimize-restore", "overlay-toolwindow", "tray-lifecycle", "global-item-league", "original-listing-currency", "price-item-fixtures", "price-rarity-toggle", "price-global-availability", "price-no-selectors", "price-hover-preview", "price-game-click-dismissal", "price-minimum-only-defaults", "price-manual-maximum", "price-minimum-profiles", "price-initial-selection", "price-selection-modes", "price-manual-selection-preserved", "price-weapon-summary", "price-weapon-property-filters", "independent-global-settings", "settings-preserve-current-tool", "settings-game-lifecycle", "capture-hides-all-panels", "compact-header-controls", "fractured-to-ordinary-toggle", "rare-base-only-title", "embedded-inter-cyrillic", "language-persistence", "language-default-english", "language-preserves-draft", "language-preserves-route-selection", "language-preserves-price-filters", "language-preserves-results", "language-no-extra-fetch", "english-russian-layout" }
            }));
            return 0;
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "result.json"), JsonSerializer.Serialize(new { status = "failed", error = ex.ToString() }));
            return 1;
        }
        finally { OverlayWindowController.GamePredicate = GameWindow.IsGame; }
    }

    private static async Task CheckSearchFilters(MainWindow main, string directory)
    {
        var toggles = new[] { main.UseStartCurrency, main.UseBudget, main.UseGold, main.UseProfit,
            main.UsePercent, main.UseFreshness, main.UseHopLimits, main.UseSlippage };
        if (toggles.Any(c => c.IsChecked == true)) throw new InvalidOperationException("Filters are enabled by default.");
        var snapshot = BookTextParser.Parse("Available Trades\n1:2988 1\nCompeting Trades\n1:2962 2962",
            "divine", "mirror", "Test", DateTimeOffset.UtcNow.AddMinutes(-30));
        main.SetDocument(new(1, "Test", [new("divine", "Divine Orb", 800), new("mirror", "Mirror of Kalandra", null)], [snapshot]));
        main.BudgetBox.Text = "1000000000000000000000000000000";
        main.GoldBox.Text = "10000000000000000000000000000000000000000";
        main.HopsBox.Text = "invalid disabled field";
        await main.RunSearch();
        if (main.DiagnosticRoutes.All(r => r.Legs[0].From != "divine" || r.Profit != 26 || r.StartingAmount != 2962) || main.FilterError.Text.Length != 0)
            throw new InvalidOperationException("Default discovery missed Mirror flip or parsed disabled fields.");
        if (main.ResultsGrid.Items.Count != 1 || main.ExecutionVariants.Items.Count < 4)
            throw new InvalidOperationException("One currency cycle must have one card with execution alternatives.");
        var variantDetails = new HashSet<string>();
        for (var index = 0; index < main.ExecutionVariants.Items.Count; index++)
        {
            main.ExecutionVariants.SelectedIndex = index;
            var instructions = new System.Windows.Documents.TextRange(main.Details.ContentStart, main.Details.ContentEnd).Text;
            if (!instructions.Contains("1. Give") || !instructions.Contains("2. Give") ||
                !System.Windows.Automation.AutomationProperties.GetName(main.Details).Contains("2. Give"))
                throw new InvalidOperationException("Execution alternative has no rendered/accessible trade instructions: " + instructions);
            variantDetails.Add(instructions);
        }
        if (variantDetails.Count != main.ExecutionVariants.Items.Count)
            throw new InvalidOperationException("Selecting execution alternatives does not change trade instructions.");
        main.ExecutionVariants.SelectedIndex = 0;
        main.SetRouteFiltersOpen(false);
        main.OverlayTabs.SelectedItem = main.RoutesTab;
        await Idle(main);
        if (((SolidColorBrush)main.ResultsLabel.Foreground).Color != ((SolidColorBrush)main.FindResource("TextPrimary")).Color)
            throw new InvalidOperationException("Selected tab text color leaked into its content.");
        main.Height = 692;
        main.RouteSteps.IsExpanded = true;
        await CaptureAsync(main, Path.Combine(directory, "overlay-mirror-routes.png"));
        if (main.RouteDetailsScroll.ComputedVerticalScrollBarVisibility == Visibility.Visible)
            throw new InvalidOperationException("Two-step route scrolls while its result list has unused space.");
        main.Height = 520;
        main.RouteContentScroll.ScrollToTop();
        await CaptureAsync(main, Path.Combine(directory, "overlay-mirror-compact.png"));
        if (main.ResultsGrid.ItemContainerGenerator.ContainerFromIndex(0) is not ListBoxItem compactRoute || compactRoute.ActualHeight < 80)
            throw new InvalidOperationException("Compact route has no readable result card.");
        AssertInViewport(compactRoute, main.RouteContentScroll);
        AssertVisible(main.SearchButton, main);
        AssertVisible(main.NextScanButton, main);
        main.RouteContentScroll.ScrollToEnd();
        await CaptureAsync(main, Path.Combine(directory, "overlay-mirror-compact-steps.png"));
        AssertInViewport(main.ExecutionVariants, main.RouteContentScroll);
        AssertInViewport(main.Details, main.RouteContentScroll);
        if (main.RouteDetailsScroll.ComputedVerticalScrollBarVisibility == Visibility.Visible)
            throw new InvalidOperationException("Compact route has a second scrollbar for its instructions.");
        AssertVisible(main.NextScanButton, main);
        main.RouteContentScroll.ScrollToTop();
        main.Height = 692;
        main.RouteSteps.IsExpanded = false;
        main.SetRouteFiltersOpen(true);
        main.UseStartCurrency.IsChecked = true;
        main.StartCurrency.SelectedValue = "divine";
        main.UseBudget.IsChecked = true;
        main.UseHopLimits.IsChecked = true;
        main.HopsBox.Text = "2";
        main.BudgetBox.Text = "9999";
        await main.RunSearch();
        if (main.DiagnosticRoutes.All(r => r.Profit != 78 || r.StartingAmount != 8886 || r.Legs.Count != 2))
            throw new InvalidOperationException("Valid budget 9999 / two hops was rejected.");
        main.UseGold.IsChecked = true;
        await main.RunSearch();
        if (!main.FilterError.Text.StartsWith(L10n.Get("Shell.GoldLimit") + ":") || main.DiagnosticRoutes.Count != 0)
            throw new InvalidOperationException("Invalid gold limit was not attributed to the gold field.");
        await CaptureAsync(main, Path.Combine(directory, "overlay-filter-error.png"));
        main.UseGold.IsChecked = false;
        main.BudgetBox.Text = "9999999999999999999999999999999";
        await main.RunSearch();
        if (!main.FilterError.Text.StartsWith(L10n.Get("Shell.Budget") + ":") || main.DiagnosticRoutes.Count != 0)
            throw new InvalidOperationException("Oversized budget did not receive a field-specific error.");
        main.UseStartCurrency.IsChecked = false;
        if (main.UseBudget.IsChecked == true || main.UseProfit.IsChecked == true)
            throw new InvalidOperationException("Currency-dependent filters remained enabled without a currency.");
        foreach (var toggle in toggles) toggle.IsChecked = false;
        main.LimitsExpander.IsExpanded = false;
        await main.RunSearch();
        if (!main.DiagnosticRoutes.Any(r => r.Profit == 26)) throw new InvalidOperationException("Disabling filters did not restore discovery.");
        await CaptureAsync(main, Path.Combine(directory, "overlay-settings-optional.png"));
    }

    private static async Task CheckAutomation(MainWindow main, Window game, string directory)
    {
        if (main.DiagnosticHistoryStarted) throw new InvalidOperationException("Diagnostics started live history requests.");
        foreach (var asset in CurrencyAssets.All)
            if (CurrencyBadge.Icon(asset.Name) is not BitmapSource { PixelWidth: > 0, PixelHeight: > 0 })
                throw new InvalidOperationException("Missing offline currency image: " + asset.Name);
        if (CurrencyBadge.Icon("Unknown diagnostic currency") is not null)
            throw new InvalidOperationException("Unknown currencies display an unrelated icon.");
        main.SetRouteFiltersOpen(false);
        game.Activate(); await Idle(game);
        var foreground = OverlayWindowController.GetForegroundWindow();
        main.UseStartCurrency.IsChecked = true; main.StartCurrency.SelectedValue = "divine";
        main.UseBudget.IsChecked = true; main.UseHopLimits.IsChecked = true; main.HopsBox.Text = "2";
        main.BudgetBox.Text = "";
        await Task.Delay(750); await Idle(main);
        if (!main.FilterError.Text.StartsWith(L10n.Get("Shell.Budget") + ":") || main.SettingsPane.IsVisible || OverlayWindowController.GetForegroundWindow() != foreground)
            throw new InvalidOperationException("Automatic invalid input activated the settings or stole focus.");
        main.BudgetBox.Text = "100"; main.BudgetBox.Text = "9999";
        await Task.Delay(750); await Idle(main);
        if (!main.DiagnosticRoutes.Any(r => r.Profit == 78) || main.FilterError.Text.Length != 0)
            throw new InvalidOperationException("Latest filter change was not automatically recalculated.");
        main.UseStartCurrency.IsChecked = false; main.UseHopLimits.IsChecked = false;
        var now = DateTimeOffset.UtcNow;
        var hour = HistoryClient.LatestCompletedHour(now);
        const string divine = "Metadata/Items/Currency/CurrencyModValues";
        const string chaos = "Metadata/Items/Currency/CurrencyRerollRare";
        const string mirror = "Metadata/Items/Currency/CurrencyDuplicate";
        HistoricalMarket Market(string a, string b) => new("Test", a + "|" + b, [a, b],
            new() { [a] = 100, [b] = 200 }, new(), new(), new() { [a] = 1, [b] = 2 }, new() { [a] = 1, [b] = 3 });
        var currencies = new Currency[] { new("divine", "Divine Orb", 800), new("chaos", "Chaos Orb", 160), new("mirror", "Mirror of Kalandra", null) };
        var books = new[] { ("divine", "chaos"), ("chaos", "mirror") }.Select(p => BookTextParser.Parse(
            "Available Trades\n1:2 100\nCompeting Trades\n1:1 100", p.Item1, p.Item2, "Test", now)).ToArray();
        main.SetDocument(new(1, "Test", currencies, books));
        await main.LoadDiagnosticHistoryAsync([new(hour, new(hour.AddHours(1).ToUnixTimeSeconds(), [Market(divine, chaos), Market(chaos, mirror), Market(divine, mirror)]))]);
        main.OverlayTabs.SelectedItem = main.DiscoveryTab;
        await Idle(main);
        if (main.ScanQueue.Items.Count == 0) throw new InvalidOperationException("History did not generate scan tasks.");
        main.StartScanButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!main.ActiveScanPanel.IsVisible || main.ActiveScanHint.Text != L10n.Get("Shell.ScanStep", 1, 1))
            throw new InvalidOperationException("One missing pair did not become the next scan.");
        main.Height = main.MinHeight;
        await Idle(main); AssertVisible(main.StartScanButton, main);
        await CaptureAsync(main, Path.Combine(directory, "overlay-scan-compact.png"));
        main.Height = 800;
        await CaptureAsync(main, Path.Combine(directory, "overlay-scan-queue.png"));
        // A confirmed reverse-orientation screenshot completes exactly the same requested pair.
        var editor = (BookEditor)main.ReviewHost.Content;
        editor.Have.Text = "Mirror of Kalandra"; editor.Want.Text = "Divine Orb";
        editor.League.Text = "Test"; editor.CapturedAt.Text = DateTimeOffset.UtcNow.ToString("O");
        editor.BookText.Text = "Available Trades\n2962:1 2962\nCompeting Trades\n2988:1 1";
        main.OverlayTabs.SelectedItem = main.ReviewTab;
        editor.ConfirmButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (ReferenceEquals(main.ReviewHost.Content, editor) && DateTime.UtcNow < deadline) await Task.Delay(25);
        await Task.Delay(250); await Idle(main);
        if (main.ActiveScanPanel.IsVisible || !main.DiagnosticRoutes.Any(r => r.Profit == 26) || main.OverlayTabs.SelectedItem != main.RoutesTab)
            throw new InvalidOperationException("Last guided confirmation did not show calculated routes: " + editor.ErrorLabel.Text);
        if (OverlayWindowController.GetForegroundWindow() != foreground || main.DiagnosticHistoryStarted)
            throw new InvalidOperationException("History update changed focus or enabled network diagnostics.");
        main.Height = 692;
    }

    private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root,index); yield return child;
            foreach(var descendant in VisualDescendants(child)) yield return descendant;
        }
    }
    private static async Task CheckLanguageSwitch(MainWindow main, SettingsWindow settings, string directory)
    {
        var path = Path.Combine(directory, "language-preferences-test.json");
        if (ApplicationPreferences.Load(path).Language != "en") throw new InvalidOperationException("Missing language is not English.");
        new ApplicationPreferences("ru").Save(path);
        if (ApplicationPreferences.Load(path).Language != "ru") throw new InvalidOperationException("Russian language did not persist.");
        await File.WriteAllTextAsync(path, "{invalid");
        if (ApplicationPreferences.Load(path).Language != "en") throw new InvalidOperationException("Invalid settings did not recover to English.");
        File.Delete(path);
        var editor = (BookEditor)main.ReviewHost.Content;
        editor.Have.Text = "Uncut Skill Gem (Level 8)"; editor.Want.Text = "";
        editor.BookText.Text = "Available Trades\n1:1.67 ?\nCompeting Trades";
        var draft = (editor.Have.Text, editor.Want.Text, editor.BookText.Text);
        var rows = main.ResultsGrid.ItemsSource;
        var selected = main.ResultsGrid.SelectedItem;
        var variant = main.ExecutionVariants.SelectedItem;
        var options = (main.ModeBox.SelectedIndex, main.KindBox.SelectedIndex, main.ListingAvailability.SelectedValue, main.InitialModSelection.SelectedValue);
        main.SetSettingsOpen(true); main.SelectSettingsTab("general");
        foreach (var language in new[] { "ru", "en" })
        {
            main.InterfaceLanguage.SelectedValue = language; await Idle(settings); await Task.Delay(400);
            if (L10n.Language != language || !ReferenceEquals(main.ResultsGrid.ItemsSource, rows) ||
                !ReferenceEquals(main.ResultsGrid.SelectedItem, selected) || !ReferenceEquals(main.ExecutionVariants.SelectedItem, variant) ||
                !ReferenceEquals(main.ReviewHost.Content, editor) || draft != (editor.Have.Text, editor.Want.Text, editor.BookText.Text) ||
                options != (main.ModeBox.SelectedIndex, main.KindBox.SelectedIndex, main.ListingAvailability.SelectedValue, main.InitialModSelection.SelectedValue))
                throw new InvalidOperationException("Language switch changed routes, choices or unfinished book.");
            AssertVisible(main.InterfaceLanguage, settings);
            await CaptureAsync(settings, Path.Combine(directory, "settings-language-" + language + ".png"));
        }
        main.SetSettingsOpen(false);
    }

    private static async Task CheckHotkeySettings(MainWindow main, SettingsWindow settings, Window game, string directory)
    {
        var path = Path.Combine(directory, "hotkey-preferences-test.json");
        var custom = new HotkeyBindings(new(0, 0x75), new(6, 0x51));
        new ApplicationPreferences("ru", custom).Save(path);
        var loaded = ApplicationPreferences.Load(path);
        if (loaded.Language != "ru" || loaded.Bindings != custom) throw new InvalidOperationException("Hotkeys did not persist.");
        (loaded with { Language = "en" }).Save(path);
        if (ApplicationPreferences.Load(path).Bindings != custom) throw new InvalidOperationException("Changing language erased hotkeys.");
        await File.WriteAllTextAsync(path, "{\"Language\":\"ru\",\"Hotkeys\":{\"Capture\":null,\"Item\":null}}");
        if (ApplicationPreferences.Load(path).Bindings != HotkeyBindings.Default) throw new InvalidOperationException("Malformed shortcuts did not recover.");
        await File.WriteAllTextAsync(path, "{\"Language\":\"ru\"}");
        if (ApplicationPreferences.Load(path).Bindings != HotkeyBindings.Default || ApplicationPreferences.Load(path).Language != "ru")
            throw new InvalidOperationException("Old preferences were not migrated.");
        File.Delete(path);
        game.Activate(); await Idle(game);
        main.SetSettingsOpen(true); main.SelectSettingsTab("keys");
        await Idle(settings); await Task.Delay(250);
        AssertVisible(main.ItemHotkey, settings); AssertVisible(main.CaptureHotkey, settings); AssertVisible(main.ResetHotkeysButton, settings);
        var emptyPrice = new PriceCheckWindow((_, _, _) => throw new InvalidOperationException("Unexpected hotkey-test search."), diagnostics: true);
        await NativeInputDiagnostics.ClickAsync(main.ItemHotkey.PointToScreen(new Point(main.ItemHotkey.ActualWidth / 2, main.ItemHotkey.ActualHeight / 2)));
        if (!main.ItemHotkey.IsRecording) throw new InvalidOperationException("Shortcut button did not enter recording mode.");
        await NativeInputDiagnostics.Gesture(new(0, 0x1B));
        if (!settings.IsVisible || main.ItemHotkey.IsRecording || main.CurrentHotkeys != HotkeyBindings.Default)
            throw new InvalidOperationException("Esc should cancel recording without closing settings.");
        await NativeInputDiagnostics.ClickAsync(main.ItemHotkey.PointToScreen(new Point(main.ItemHotkey.ActualWidth / 2, main.ItemHotkey.ActualHeight / 2)));
        await NativeInputDiagnostics.Gesture(custom.Item);
        if (main.CurrentHotkeys.Item != custom.Item || main.ItemHotkey.IsRecording) throw new InvalidOperationException("Native shortcut recording failed.");
        main.CaptureHotkey.Submit(custom.Capture);
        main.ItemHotkey.Submit(custom.Capture);
        if (main.CurrentHotkeys != custom || string.IsNullOrEmpty(main.HotkeyStatus.Text)) throw new InvalidOperationException("Duplicate binding was not rejected.");
        main.ItemHotkey.Submit(new(0, 0x41));
        if (main.CurrentHotkeys != custom) throw new InvalidOperationException("Unmodified letter was accepted.");
        main.ApplyHotkeys(custom);
        foreach (var language in new[] { "en", "ru" })
        {
            L10n.SetLanguage(language); await Idle(settings);
            if (!emptyPrice.ItemBase.Text.Contains(custom.Item.Display) || !L10n.Get("Engine.HoverItem").Contains(custom.Item.Display) || !L10n.Get("Shell.TrayTip").Contains(custom.Capture.Display))
                throw new InvalidOperationException("Hints do not follow configured shortcuts.");
            await CaptureAsync(settings, Path.Combine(directory, "settings-hotkeys-" + language + ".png"));
        }
        emptyPrice.Close();
        main.ResetHotkeysButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (main.CurrentHotkeys != HotkeyBindings.Default) throw new InvalidOperationException("Reset shortcut button failed.");
        L10n.SetLanguage("en"); main.SetSettingsOpen(false); game.Activate(); await Idle(game);
    }

    private static async Task CheckPriceOverlay(MainWindow main, Window game, string directory)
    {
        main.Hide(); game.Activate(); await Idle(game);
        var focus = OverlayWindowController.GetForegroundWindow();
        var catalog = TradeCatalog.Bundled;
        var pending = new Queue<TaskCompletionSource<TradeSearchResult>>();
        var price = new PriceCheckWindow((_, _, _) => { var next = new TaskCompletionSource<TradeSearchResult>(); pending.Enqueue(next); return next.Task; }, diagnostics: true)
        { Left = game.Left + 20, Top = game.Top + 20 };
        price.Present();
        foreach (var name in new[] { "shyaba", "gloves", "helmet", "khanda", "headhunter", "ring", "flask", "quality-ring" })
        {
            var parsed = ItemTextParser.Parse(File.ReadAllText("tests/Fixtures/items/" + name + ".txt"));
            price.LoadItem(parsed, catalog, catalog.Leagues[0]);
            var request = price.ReadSearch();
            if (parsed.Rarity == "unique" && request.Name != parsed.Name) throw new InvalidOperationException("Unique item name is missing from query.");
            if (parsed.Rarity == "unique" && request.Stats.Count != 0) throw new InvalidOperationException("Initial unique query requires every roll.");
            if (name == "gloves" && (request.Stats.Count != 3 || !request.Stats.Any(s => s.Id == "pseudo.pseudo_total_life" && s.Range.Min == 172)))
                throw new InvalidOperationException("Initial glove search does not use the three important conditions.");
            if (name == "ring" && (request.Stats.Count != 3 || request.Stats.Any(s => !s.Id.StartsWith("pseudo."))))
                throw new InvalidOperationException("Initial ring search duplicates resistance and life totals.");
            if (name == "khanda" && (request.Properties.SingleOrDefault()?.Id != "pdps" || request.Stats.Count(s => s.Id.StartsWith("fractured.")) != 2))
                throw new InvalidOperationException("Initial weapon search lost its DPS or fractured affix.");
            if (name is "khanda" or "shyaba") CheckWeaponProperties(price, name);
            if (name == "quality-ring") CheckQualityRing(price, parsed, catalog);
            CheckFracturedFilter(price, parsed, catalog);
            if (parsed.Rarity != "unique" && price.FilterRows.Any(r => r.Kind == "name"))
                throw new InvalidOperationException("Rare random name is still exposed as a price filter.");
            foreach (var row in price.FilterRows.Where(r => r.Original is not null))
            {
                if (row.Maximum.Text.Length != 0 || row.Range() != new TradeRange(row.Original))
                    throw new InvalidOperationException("Numeric filter has an automatic upper bound: " + name + ": " + row.Toggle.Content);
                var enabled = row.Enabled;
                row.Toggle.IsChecked = false; row.Toggle.IsChecked = true;
                if (row.Maximum.Text.Length != 0 || row.Range() != new TradeRange(row.Original))
                    throw new InvalidOperationException("Enabling a filter changed its minimum-only range.");
                row.Toggle.IsChecked = enabled;
            }
            using (var json = JsonDocument.Parse(TradeQuery.Build(price.ReadSearch(), catalog)))
                AssertNoMaximum(json.RootElement);
            if (name == "gloves") CheckManualPriceMaximum(price, catalog);
            price.LoadItem(parsed, catalog, catalog.Leagues[0]);
            await Idle(price);
            foreach (var control in new FrameworkElement[] { price.SearchButton, price.BrowserButton, price.BaseProfile,
                         price.ExactProfile, price.RangeProfile, price.SettingsButton })
                AssertVisible(control, price);
            if (Math.Abs(price.MainCard.ActualHeight - price.ActualHeight) > 2)
                throw new InvalidOperationException("Price card leaves invisible window bounds: " + name);
            foreach(var row in price.FilterRows.Where(r => r.Kind == "stat" && r.Group != "pseudo"))
            {
                AssertVisible(row.Toggle, price);
                if (!row.Toggle.IsEnabled) throw new InvalidOperationException("Provided item modifier cannot be filtered: " + name + ": " + row.Toggle.Content);
            }
            await CaptureAsync(price, Path.Combine(directory, "price-fixture-" + name + ".png"));
            var rowsBefore = price.FilterRows.ToArray();
            if (name == "helmet")
            {
                var fracture = price.FilterRows.First(r => r.IsFractured);
                fracture.Toggle.IsChecked = false; fracture.Toggle.IsChecked = true;
                fracture.Minimum.Text = "30"; fracture.Maximum.Text = "36";
                price.FilterRows.First(r => r.Kind == "base").Toggle.IsChecked = false;
            }
            var profileBefore = price.SelectedProfile;
            var queryBefore = TradeQuery.Build(price.ReadSearch(), catalog);
            var fieldsBefore = JsonSerializer.Serialize(price.FilterRows.Select(r => new { r.Kind, r.Group, r.Enabled, min = r.Minimum.Text, max = r.Maximum.Text }));
            foreach (var language in new[] { "ru", "en" })
            {
                L10n.SetLanguage(language); await Idle(price);
                if (TradeQuery.Build(price.ReadSearch(), catalog) != queryBefore || price.SelectedProfile != profileBefore ||
                    !price.FilterRows.SequenceEqual(rowsBefore) || pending.Count != 0 ||
                    JsonSerializer.Serialize(price.FilterRows.Select(r => new { r.Kind, r.Group, r.Enabled, min = r.Minimum.Text, max = r.Maximum.Text })) != fieldsBefore)
                    throw new InvalidOperationException("Language switch changed item filters, profile or requested data: " + name);
                AssertVisible(price.SearchButton, price); AssertVisible(price.RangeProfile, price);
                if (language == "ru") await CaptureAsync(price, Path.Combine(directory, "price-fixture-" + name + "-ru.png"));
            }
            if (price.FilterRows.Count(r => r.Kind == "stat" && r.Group != "pseudo") != parsed.Modifiers.Count)
                throw new InvalidOperationException("Price card lost item modifiers: " + name);
        }
        var rarityRow = price.FilterRows.Single(r => r.Kind == "rarity");
        var originalRarity = price.ReadSearch().Rarity;
        rarityRow.Toggle.IsChecked = false;
        if (price.ReadSearch().Rarity is not null) throw new InvalidOperationException("Disabled rarity still restricts search.");
        rarityRow.Toggle.IsChecked = true;
        if (price.ReadSearch().Rarity != originalRarity) throw new InvalidOperationException("Rarity changed instead of being restored.");
        if (price.ReadSearch().Status != "securable") throw new InvalidOperationException("Price check does not default to instant buyout.");
        price.SetAvailability("online");
        if (price.ReadSearch().Status != "online") throw new InvalidOperationException("Global listing availability is ignored.");
        price.SetAvailability("securable");
        var ring = ItemTextParser.Parse(File.ReadAllText("tests/Fixtures/items/ring.txt"));
        price.LoadItem(ring, catalog, catalog.Leagues[0]);
        CheckPriceSelectionModes(price, ring, catalog);
        await CaptureAsync(price, Path.Combine(directory, "price-item-properties.png"));
        var edge = price.MainCard.TranslatePoint(new Point(price.MainCard.ActualWidth, 0), price).X;
        var rail = price.ValuesSidebar.TranslatePoint(new Point(0, 0), price).X;
        if (rail < edge + 7) throw new InvalidOperationException("Value sidebar is inside the main card.");
        var life = price.FilterRows.Single(r => r.Id == "pseudo.pseudo_total_life");
        life.Toggle.IsChecked = true; life.Minimum.Text = "100"; life.Maximum.Text = "120";
        var query = price.ReadSearch();
        if (!query.Stats.Any(s => s.Id == life.Id && s.Range == new TradeRange(100, 120))) throw new InvalidOperationException("Pseudo value edits were not included in query.");
        life.View.BringIntoView(); await Idle(price);
        var field = life.Minimum.TranslatePoint(new Point(0, 0), price);
        var label = life.Toggle.TranslatePoint(new Point(0, 0), price);
        if (field.X <= edge || Math.Abs(field.Y + life.Minimum.ActualHeight / 2 - label.Y - life.Toggle.ActualHeight / 2) > 3)
            throw new InvalidOperationException("Modifier and external values are not aligned.");
        await CaptureAsync(price, Path.Combine(directory, "price-pseudo-sidebar.png"));
        life.Toggle.IsChecked = false; life.Minimum.Text = "not a number";
        if (price.ReadSearch().Stats.Any(s => s.Id == life.Id)) throw new InvalidOperationException("Disabled invalid values still filter search.");
        life.Toggle.IsChecked = true;
        try { price.ReadSearch(); throw new InvalidOperationException("Invalid values were accepted."); } catch (InvalidDataException) { }
        life.Toggle.IsChecked = false; life.SetRange(105, null);
        var first = price.SearchAsync();
        var firstResponse = pending.Dequeue();
        price.ApplyProfile(0);
        var second = price.SearchAsync();
        var secondResponse = pending.Dequeue();
        TradeSearchResult Result(string id, decimal amount) => new(id, catalog.Leagues[0], 3,
            Enumerable.Range(1, 3).Select(i => new TradeListing(i.ToString(), "Phoenix Grasp", "Sapphire Ring", amount, "divine", "Seller " + i, DateTimeOffset.UtcNow, 79, "105 to maximum Life", new ListedItem("Phoenix Grasp", "Sapphire Ring", "Rare", 79, 54, null, null, null,
                [new("Requires Level: 54", "requirements")], ring.Modifiers.Select(m => new ListedItemLine(m.Text, m.Family + "Mods")).ToArray(), []))).ToArray(),
            [new("divine", 3, amount, amount, amount)], DateTimeOffset.UtcNow);
        secondResponse.SetResult(Result("current", 5)); await second;
        firstResponse.SetResult(Result("stale", 999)); await first;
        if (!price.Estimate.Text.Contains("5") || price.Estimate.Text.Contains("999")) throw new InvalidOperationException("Stale price response replaced the new result.");
        await CheckSmallPriceEstimate(price, directory);
        var listingRows = price.Listings.ItemsSource;
        var displayedPrice = price.Estimate.Text;
        L10n.SetLanguage("ru"); await Idle(price);
        if (!ReferenceEquals(price.Listings.ItemsSource, listingRows) || price.Estimate.Text != displayedPrice || pending.Count != 0)
            throw new InvalidOperationException("Language switch changed fetched listings or price.");
        await CaptureAsync(price, Path.Combine(directory, "price-results-ru.png"));
        L10n.SetLanguage("en"); await Idle(price);
        price.Height = price.MinHeight; await Idle(price);
        await File.WriteAllTextAsync(Path.Combine(directory, "price-layout-before-check.json"), JsonSerializer.Serialize(new { height=price.ActualHeight, minHeight=price.MinHeight, rows=price.RowsHost.ActualHeight, header=price.HeaderHost.ActualHeight, summary=price.PriceSummaryPanel.ActualHeight, actions=price.ActionsPanel.ActualHeight, buttonY=price.SearchButton.TranslatePoint(new Point(),price).Y, buttonHeight=price.SearchButton.ActualHeight }));
        await CaptureAsync(price, Path.Combine(directory, "price-compact-results.png"));
        AssertVisible(price.SearchButton, price); AssertVisible(price.BrowserButton, price); AssertVisible(price.Listings, price); AssertVisible(price.PriceNote, price); AssertVisible(price.PriceMethod, price);
        if (!VisualDescendants(price.Listings).OfType<TextBlock>().Any(t => t.Text == "79"))
            throw new InvalidOperationException("Listing table does not show the actual item level.");
        var methodBottom = price.PriceMethod.TranslatePoint(new Point(0, price.PriceMethod.ActualHeight), price).Y;
        if (methodBottom > price.ListingTable.TranslatePoint(new Point(), price).Y) throw new InvalidOperationException("Price method overlaps listing controls.");
        await File.WriteAllTextAsync(Path.Combine(directory, "price-layout.json"), JsonSerializer.Serialize(new { note = price.PriceNote.Text, noteHeight = price.PriceNote.ActualHeight, noteDesired = price.PriceNote.DesiredSize.Height, height = price.ActualHeight }));
        if (VisualDescendants(price.RowsHost).OfType<ScrollViewer>().Any(v => v.ComputedVerticalScrollBarVisibility == Visibility.Visible) || VisualDescendants(price.Surface).OfType<ComboBox>().Any())
            throw new InvalidOperationException("Price card still contains a selector or scrollable values rail.");
        await CaptureAsync(price, Path.Combine(directory, "price-compact-results.png"));
        if (OverlayWindowController.GetForegroundWindow() != focus || price.ShowActivated || !price.AllowsTransparency)
            throw new InvalidOperationException("Price overlay stole game focus.");
        if (price.ReadSearch().Currency is not null) throw new InvalidOperationException("Price currency is still filtering listings.");
        AssertVisible(price.BaseProfile, price); AssertVisible(price.ExactProfile, price); AssertVisible(price.RangeProfile, price);
        if (price.BaseProfile.TranslatePoint(new Point(), price).Y < price.Listings.TranslatePoint(new Point(), price).Y)
            throw new InvalidOperationException("Search profiles are not at the bottom.");
        var otherLeague = catalog.Leagues.First(l => l != price.ReadSearch().League);
        price.SetLeague(otherLeague);
        if (price.ReadSearch().League != otherLeague) throw new InvalidOperationException("Global league change was not applied.");
        var preview = Result("preview", 5).Listings[0];
        price.ShowListing(preview); await Idle(price);
        if (!price.ItemPreview.IsOpen || OverlayWindowController.GetForegroundWindow() != focus || pending.Count != 0)
            throw new InvalidOperationException("Listing preview requested data or stole focus.");
        await CaptureAsync(price.PreviewCard, Path.Combine(directory, "price-preview.png"));
        // A click in a numerical field must keep the overlay open; a real native
        // click on the game must dismiss it even if the game never lost focus.
        await NativeInputDiagnostics.ClickAsync(price.HeaderHost.PointToScreen(new Point(price.HeaderHost.ActualWidth / 2, price.HeaderHost.ActualHeight / 2)));
        if (!price.IsVisible) throw new InvalidOperationException("Clicking inside price check dismissed it.");
        price.HidePanel(); price.Present(); await Idle(price);
        price.ShowListing(preview);
        await NativeInputDiagnostics.ClickGameAsync(game);
        await Task.Delay(350);
        if (price.IsVisible || price.ItemPreview.IsOpen) throw new InvalidOperationException("Game click did not dismiss price check and preview. " + NativeInputDiagnostics.LastGameClickEvidence);
        game.Activate(); await Task.Delay(350);
        if (price.IsVisible) throw new InvalidOperationException("Dismissed price check reopened on game focus.");
        price.Close();
    }

    private static async Task CheckIndependentPanels(MainWindow main, Window game, string directory)
    {
        main.SetSettingsOpen(false); main.SetRouteFiltersOpen(false); main.SetCollapsed(false);
        game.Activate(); await Idle(game);
        var foreground = OverlayWindowController.GetForegroundWindow();
        var price = main.PriceWindow();
        var catalog = TradeCatalog.Bundled;
        var gloves = ItemTextParser.Parse(File.ReadAllText("tests/Fixtures/items/gloves.txt"));
        main.HideOverlay();
        price.LoadItem(gloves, catalog, catalog.Leagues[0]); price.Present();
        var query = TradeQuery.Build(price.ReadSearch(), catalog);
        price.SettingsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        main.SelectSettingsTab("general");
        var settings = main.GlobalSettingsWindow ?? throw new InvalidOperationException("Price settings did not create an independent window.");
        await Idle(settings); await Task.Delay(250);
        if (main.IsVisible || !price.IsVisible || !settings.IsVisible || settings.ShowInTaskbar || settings.ShowActivated)
            throw new InvalidOperationException("Settings changed the active tool or became an ordinary desktop window.");
        AssertVisible(price.SettingsButton, price);
        AssertVisible(main.EstimateCurrency, settings);
        main.EstimateCurrency.SelectedValue = "chaos";
        main.CurrencyNames.IsChecked = true;
        if (TradeQuery.Build(price.ReadSearch(), catalog) != query)
            throw new InvalidOperationException("Estimate currency or display labels changed the trade search.");
        main.SetSettingsOpen(false);
        if (!price.IsVisible || main.IsVisible || settings.IsVisible)
            throw new InvalidOperationException("Closing settings did not preserve the price-check tool.");
        main.SetSettingsOpen(true);
        await CaptureAsync(settings, Path.Combine(directory, "price-global-settings.png"));
        game.WindowState = WindowState.Minimized; await Task.Delay(350);
        if (price.IsVisible || settings.IsVisible) throw new InvalidOperationException("Independent windows remained after game minimize.");
        game.WindowState = WindowState.Normal; game.Activate(); await Task.Delay(350);
        if (!price.IsVisible || !settings.IsVisible || main.IsVisible)
            throw new InvalidOperationException("Restoring game lost independent overlay state.");
        await NativeInputDiagnostics.ClickGameAsync(game);
        await Task.Delay(350);
        if (price.IsVisible || settings.IsVisible || main.IsVisible)
            throw new InvalidOperationException("Clicking game did not dismiss settings and price check without opening flips. " + NativeInputDiagnostics.LastGameClickEvidence);
        price.Present(); main.SetSettingsOpen(true);
        main.WithOverlayHidden(() =>
        {
            if (price.IsVisible || settings.IsVisible || main.IsVisible)
                throw new InvalidOperationException("An independent overlay was visible during capture.");
            return true;
        });
        if (!main.IsVisible || price.IsVisible || settings.IsVisible || OverlayWindowController.GetForegroundWindow() != foreground)
            throw new InvalidOperationException("Capture did not restore currency overlay without activating it.");
        main.EstimateCurrency.SelectedValue = "divine"; main.CurrencyNames.IsChecked = false;
    }

    private static void CheckQualityRing(PriceCheckWindow price, ParsedItem item, TradeCatalog catalog)
    {
        var quality = price.FilterRows.Single(r => r.Kind == "property" && r.Id == "quality");
        if (quality.Original != 40) throw new InvalidOperationException("Catalyst quality is absent from the sidebar.");
        quality.Toggle.IsChecked = true;
        var expected = new Dictionary<string, decimal>
        {
            ["desecrated.stat_2337295272"] = 35, ["explicit.stat_1854213750"] = 47,
            ["explicit.stat_1423639565"] = 30, ["explicit.stat_491450213"] = 50,
            ["fractured.stat_2039822488"] = 20
        };
        foreach (var (id, value) in expected)
        {
            var row = price.FilterRows.Single(r => r.SelectedMatch?.Id == id);
            row.Toggle.IsChecked = true;
            if (row.Original != value || row.Range() != new TradeRange(value))
                throw new InvalidOperationException("Quality-adjusted modifier is not used as the sidebar minimum: " + id);
        }
        var query = price.ReadSearch();
        if (!query.Properties.Any(p => p.Id == "quality" && p.Range == new TradeRange(40)) ||
            expected.Any(pair => !query.Stats.Any(s => s.Id == pair.Key && s.Range == new TradeRange(pair.Value))))
            throw new InvalidOperationException("Trade query lost catalyst quality or boosted modifier values.");
        using (var json = JsonDocument.Parse(TradeQuery.Build(query, catalog))) AssertNoMaximum(json.RootElement);
        price.ApplyProfile(2);
        foreach (var (id, value) in expected)
            if (price.FilterRows.Single(r => r.SelectedMatch?.Id == id).Range() != new TradeRange(value * .9m))
                throw new InvalidOperationException("Broader search did not start from the quality-adjusted value.");
        price.LoadItem(item, catalog, catalog.Leagues[0]);
    }

    private static void CheckFracturedFilter(PriceCheckWindow price, ParsedItem item, TradeCatalog catalog)
    {
        var fracture = price.FilterRows.FirstOrDefault(r => r.IsFractured);
        if (fracture is null) return;
        var exact = fracture.SelectedMatch?.Id;
        if (exact is null || !exact.StartsWith("fractured.") ||
            ((SolidColorBrush)fracture.Toggle.Foreground).Color != ((SolidColorBrush)price.FindResource("Fractured")).Color)
            throw new InvalidOperationException("Fractured modifier lost its original filter or gold colour.");
        fracture.Toggle.IsChecked = false;
        if (fracture.IsFractured || fracture.Matches.Count == 0 || fracture.Matches.Any(m => m.Id.StartsWith("fractured.")))
            throw new InvalidOperationException("Unchecking fractured modifier did not select its ordinary counterpart.");
        fracture.Toggle.IsChecked = true;
        if (!price.ReadSearch().Stats.Any(s => s.Id == fracture.SelectedMatch!.Id) ||
            price.ReadSearch().Stats.Any(s => s.Id == exact) ||
            ((SolidColorBrush)fracture.Toggle.Foreground).Color != ((SolidColorBrush)price.FindResource("ItemMod")).Color)
            throw new InvalidOperationException("Re-enabled fracture did not behave as an ordinary blue modifier.");
        price.LoadItem(item, catalog, catalog.Leagues[0]);
        if (!price.FilterRows.Any(r => r.IsFractured && r.SelectedMatch?.Id == exact))
            throw new InvalidOperationException("New item did not restore its original fracture type.");
    }

    private static async Task CheckSmallPriceEstimate(PriceCheckWindow price, string directory)
    {
        const decimal amount = 0.0012312150124812m;
        var originalProvider = price.EstimateProvider;
        var originalLanguage = L10n.Language;
        var originalListings = price.Listings.ItemsSource;
        try
        {
            foreach (var language in new[] { "en", "ru" })
            foreach (var median in new decimal?[] { amount, null })
            {
                L10n.SetLanguage(language);
                price.EstimateProvider = _ => [new("divine", 3, median, 0.000012312150124812m, 0.009999m)];
                price.RefreshEstimate();
                var prefix = median is not null ? "≈ " : L10n.Get("Price.FromPrice");
                var displayed = median is not null ? "0.00123" : "0.0000123";
                var full = median is not null ? "0.0012312150124812" : "0.000012312150124812";
                if (!price.Estimate.Text.StartsWith(prefix + displayed + " ", StringComparison.Ordinal) ||
                    !price.PriceNote.Text.StartsWith("0.0000123–0.01 ", StringComparison.Ordinal) ||
                    !Equals(price.Estimate.ToolTip, full + " divine") ||
                    !Equals(price.PriceNote.ToolTip, "0.000012312150124812–0.009999 divine") ||
                    !ReferenceEquals(price.Listings.ItemsSource, originalListings))
                    throw new InvalidOperationException("Small estimates must round in the summary and range, preserve full tooltips, and leave listings unchanged.");
                if (language == "en" && median is not null)
                    await CaptureAsync(price, Path.Combine(directory, "price-small-estimate.png"));
            }
        }
        finally
        {
            price.EstimateProvider = originalProvider;
            L10n.SetLanguage(originalLanguage);
            price.RefreshEstimate();
        }
    }

    private static void AssertNoMaximum(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name == "max") throw new InvalidOperationException("Default trade request contains an upper bound.");
                AssertNoMaximum(property.Value);
            }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var child in element.EnumerateArray()) AssertNoMaximum(child);
    }

    private static void CheckManualPriceMaximum(PriceCheckWindow price, TradeCatalog catalog)
    {
        var originalSelection = price.FilterRows.Select(r => (Row: r, Enabled: r.Enabled)).ToArray();
        var armour = price.FilterRows.Single(r => Equals(r.Toggle.Content, "+35% of Armour also applies to Elemental Damage"));
        void Check(decimal min, decimal? max)
        {
            using var json = JsonDocument.Parse(TradeQuery.Build(price.ReadSearch(), catalog));
            var value = json.RootElement.GetProperty("query").GetProperty("stats").EnumerateArray()
                .SelectMany(g => g.GetProperty("filters").EnumerateArray())
                .Single(f => f.GetProperty("id").GetString() == armour.SelectedMatch!.Id).GetProperty("value");
            if (value.GetProperty("min").GetDecimal() != min ||
                (value.TryGetProperty("max", out var upper) ? upper.GetDecimal() : (decimal?)null) != max)
                throw new InvalidOperationException("Armour filter does not use the requested lower/manual upper bounds.");
        }
        Check(35, null);
        price.ApplyProfile(2); Check(31.5m, null);
        price.ApplyProfile(1); Check(35, null);
        armour.Maximum.Text = "40";
        armour.Toggle.IsChecked = false; armour.Toggle.IsChecked = true;
        Check(35, 40);
        price.ApplyProfile(2); Check(31.5m, 40);
        price.ApplyProfile(0); price.ApplyProfile(1);
        if (price.ReadSearch().Stats.Count != 0 || price.ReadSearch().Properties.Count != 0)
            throw new InvalidOperationException("Minimum profile re-enabled manually disabled filters.");
        armour.Toggle.IsChecked = true; price.ApplyProfile(1); Check(35, 40);
        armour.Maximum.Text = ""; Check(35, null);
        using var defaults = JsonDocument.Parse(TradeQuery.Build(price.ReadSearch(), catalog));
        AssertNoMaximum(defaults.RootElement);
        foreach (var state in originalSelection) state.Row.Toggle.IsChecked = state.Enabled;
    }

    private static void CheckWeaponProperties(PriceCheckWindow price, string fixture)
    {
        var ids = new[] { "dps", "pdps", "edps", "crit", "aps" };
        var rows = price.FilterRows.Where(r => r.Kind == "property" && ids.Contains(r.Id)).ToArray();
        if (!rows.Select(r => r.Id).SequenceEqual(ids))
            throw new InvalidOperationException("Weapon summary does not contain all five properties in order.");
        if (!Equals(rows[3].Toggle.Content, L10n.Get("Price.Property.crit") + ": 5.00%") ||
            !Equals(rows[4].Toggle.Content, L10n.Get("Price.Property.aps") + ": " + (fixture == "khanda" ? "1.20" : "1.80")))
            throw new InvalidOperationException("Weapon critical chance or speed is incorrectly formatted.");
        foreach (var row in rows)
        {
            var original = row.Enabled;
            row.Toggle.IsChecked = true;
            var filter = price.ReadSearch().Properties.Single(p => p.Id == row.Id);
            if (filter.Group != "equipment_filters" || filter.Range != new TradeRange(row.Original))
                throw new InvalidOperationException("Weapon property does not use a minimum-only trade filter.");
            row.Toggle.IsChecked = false;
            if (price.ReadSearch().Properties.Any(p => p.Id == row.Id))
                throw new InvalidOperationException("Disabled weapon property still filters listings.");
            row.Toggle.IsChecked = original;
        }
    }

    private static void CheckPriceSelectionModes(PriceCheckWindow price, ParsedItem ring, TradeCatalog catalog)
    {
        var life = price.FilterRows.Single(r => r.Id == "pseudo.pseudo_total_life");
        life.SetRange(90, 150);
        var resistance = price.FilterRows.Single(r => r.Id == "pseudo.pseudo_total_elemental_resistance");
        resistance.Toggle.IsChecked = false;
        var manualQuery = TradeQuery.Build(price.ReadSearch(), catalog);
        price.SetInitialSelection("all");
        if (TradeQuery.Build(price.ReadSearch(), catalog) != manualQuery)
            throw new InvalidOperationException("Changing the initial selection overwrote the current manual filters.");
        price.LoadItem(ring, catalog, catalog.Leagues[0]);
        if (price.FilterRows.Count(r => r.Kind == "stat" && r.Group != "pseudo" && r.Enabled) != ring.Modifiers.Count || price.ReadSearch().Stats.Any(s => s.Id.StartsWith("pseudo.")))
            throw new InvalidOperationException("All-mods preference did not apply to the next item.");
        price.SetInitialSelection("manual"); price.LoadItem(ring, catalog, catalog.Leagues[0]);
        if (price.ReadSearch().Stats.Count != 0 || price.ReadSearch().Properties.Count != 0 || price.ReadSearch().BaseType != ring.BaseType || price.ReadSearch().Rarity != "rare")
            throw new InvalidOperationException("Manual mode lost item identity or enabled numeric filters.");
        price.SetInitialSelection("important"); price.LoadItem(ring, catalog, catalog.Leagues[0]);
        if (price.ReadSearch().Stats.Count != 3 || price.ReadSearch().Stats.Any(s => s.Range.Max is not null))
            throw new InvalidOperationException("Initial selection was not restored for the next item.");
    }

    private static async Task CheckGameLifecycle(MainWindow main, Window game)
    {
        main.SetSettingsOpen(false); main.SetCollapsed(false);
        main.Show(); game.Activate(); await Task.Delay(350);
        if (!main.IsVisible) throw new InvalidOperationException("Overlay did not appear over game.");
        var hwnd = new System.Windows.Interop.WindowInteropHelper(main).Handle;
        var style = OverlayWindowController.GetWindowLongPtr(hwnd, -20).ToInt64();
        if (main.ShowInTaskbar || (style & 0x80) == 0 || (style & 0x40000) != 0)
            throw new InvalidOperationException("Overlay is still a taskbar/Alt+Tab application.");
        var other = new Window { Title = "Unrelated application", Width = 300, Height = 200 };
        other.Show(); other.Activate(); await Task.Delay(350);
        if (main.IsVisible) throw new InvalidOperationException("Overlay remained above another app.");
        game.Activate(); await Task.Delay(350);
        if (!main.IsVisible) throw new InvalidOperationException("Overlay did not return to game.");
        main.Activate(); await Task.Delay(350);
        if (!main.IsVisible) throw new InvalidOperationException("Overlay hid while editing its fields.");
        game.WindowState = WindowState.Minimized; await Task.Delay(350);
        if (main.IsVisible) throw new InvalidOperationException("Overlay remained after minimizing game.");
        game.WindowState = WindowState.Normal; game.Activate(); await Task.Delay(350);
        if (!main.IsVisible) throw new InvalidOperationException("Overlay did not restore with game.");
        main.HideOverlay(); other.Activate(); await Task.Delay(350); game.Activate(); await Task.Delay(350);
        if (main.IsVisible) throw new InvalidOperationException("Explicitly hidden overlay unexpectedly reopened.");
        using (var tray = new TrayIcon(main, () => { }, () => { }, () => { }))
        {
            if (!tray.Added) throw new InvalidOperationException("Tray icon was not added.");
            tray.Dispose();
            if (tray.Added) throw new InvalidOperationException("Tray icon was not removed.");
        }
        other.Close();
    }

    private static Task Idle(FrameworkElement element) => element.Dispatcher.InvokeAsync(() => element.UpdateLayout(), DispatcherPriority.ApplicationIdle).Task;

    private static void AssertVisible(FrameworkElement element, Window window)
    {
        var bounds = element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
        if (!element.IsVisible || bounds.Width < 1 || bounds.Height < 1 || bounds.Top < 0 || bounds.Bottom > window.ActualHeight || bounds.Right > window.ActualWidth)
            throw new InvalidOperationException("Required control is clipped: " + element.Name);
    }

    private static void AssertInViewport(FrameworkElement element, ScrollViewer viewport)
    {
        var bounds = element.TransformToAncestor(viewport).TransformBounds(new Rect(element.RenderSize));
        if (!element.IsVisible || bounds.Width < 1 || bounds.Height < 1 || bounds.Top < -1 || bounds.Left < -1 ||
            bounds.Bottom > viewport.ActualHeight + 1 || bounds.Right > viewport.ActualWidth + 1)
            throw new InvalidOperationException("Required route content is outside its viewport: " + element.Name + " " + bounds);
    }

    private static async Task CaptureAsync(FrameworkElement element, string path)
    {
        await Task.Delay(240);
        await Idle(element);
        if (element.ActualWidth < 1 || element.ActualHeight < 1) throw new InvalidOperationException("Empty UI layout.");
        var size = element.RenderSize;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
    }
}
