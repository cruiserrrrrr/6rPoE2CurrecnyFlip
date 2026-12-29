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

namespace Exchange.Desktop;

internal static class UiDiagnostics
{
    public static async Task<int> RunAsync(string directory)
    {
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        try
        {
            // No hotkeys, workspace reads/writes, API requests or game capture.
            // A second test window represents the game and owns input focus.
            var game = new Window { Title = "Overlay focus test", Width = 900, Height = 720, Background = Brushes.DarkSlateGray };
            game.Show(); game.Activate();
            await Idle(game);
            var foreground = OverlayWindowController.GetForegroundWindow();
            var main = new MainWindow(diagnosticMode: true) { Left = game.Left + 40, Top = game.Top + 40 };
            main.Show();
            await Idle(main);
            if (OverlayWindowController.GetForegroundWindow() != foreground)
                throw new InvalidOperationException("Showing the overlay stole foreground focus.");
            if (main.WindowStyle != WindowStyle.None || !main.AllowsTransparency || main.ShowActivated || !main.Topmost)
                throw new InvalidOperationException("Overlay window contract was lost.");
            AssertVisible(main.SettingsButton, main);
            AssertVisible(main.StatusLabel, main);
            await CaptureAsync(main, Path.Combine(directory, "overlay-empty.png"));
            await main.LoadDiagnosticMarketAsync();
            await CaptureAsync(main, Path.Combine(directory, "overlay-pairs.png"));
            main.OverlayTabs.SelectedItem = main.RoutesTab;
            await CaptureAsync(main, Path.Combine(directory, "overlay-routes.png"));
            AssertVisible(main.SearchButton, main);
            main.SetSettingsOpen(true);
            await CaptureAsync(main, Path.Combine(directory, "overlay-settings.png"));
            main.KindBox.IsDropDownOpen = true;
            await Idle(main);
            if (main.KindBox.Template.FindName("PART_Popup", main.KindBox) is Popup { Child: FrameworkElement menu })
                await CaptureAsync(menu, Path.Combine(directory, "route-menu.png"));
            else throw new InvalidOperationException("Route selector popup did not open.");
            main.KindBox.IsDropDownOpen = false;
            main.SetSettingsOpen(false);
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
            if (book.Result is not null || !book.ErrorLabel.Text.Contains("I Have") || Application.Current.Windows.Count != 2)
                throw new InvalidOperationException("Inline validation did not preserve the review pane.");
            var before = book.BookText.Text;
            main.Left = SystemParameters.WorkArea.Right - main.Width - 8;
            var compactPosition = new Point(main.Left, main.Top);
            main.SetSettingsOpen(true); main.SetSettingsOpen(false);
            await Idle(main);
            if (Math.Abs(main.Left - compactPosition.X) > 1 || Math.Abs(main.Top - compactPosition.Y) > 1)
                throw new InvalidOperationException("Opening settings moved the compact overlay permanently.");
            main.SetCollapsed(true);
            await CaptureAsync(main, Path.Combine(directory, "overlay-collapsed.png"));
            if (main.ActualHeight > 52 || main.OverlayBody.IsVisible) throw new InvalidOperationException("Collapsed overlay still covers the game.");
            main.SetCollapsed(false);
            await Idle(main);
            if (book.BookText.Text != before) throw new InvalidOperationException("Draft was lost while changing overlay view.");
            AssertVisible(book.ConfirmButton, main);
            // The preview test needs an image, not a private full-screen capture.
            var fixture = new BitmapImage(new Uri(Path.GetFullPath("tests/Fixtures/alt-order-book.png")));
            book.ApplyOcr("Divine Orb", "Chaos Orb", before, DateTimeOffset.UtcNow, fixture);
            book.PreviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await CaptureAsync(main, Path.Combine(directory, "overlay-source.png"));
            if (!book.PreviewPane.IsVisible || Application.Current.Windows.Count != 2)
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
            if (ReferenceEquals(main.ReviewHost.Content, book) || main.PairsList.Items.Count != 1 || Application.Current.Windows.Count != 2)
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
            if (InterfaceMotion.Enabled && !(main.Height > 50 && main.Height < expanded))
                throw new InvalidOperationException("Overlay collapse jumped instead of animating.");
            main.SetCollapsed(false); main.SetCollapsed(true); main.SetCollapsed(false);
            await Task.Delay(250); await Idle(main);
            if (Math.Abs(main.Height - expanded) > 1 || !main.OverlayBody.IsVisible || main.OverlayBody.Opacity < .99)
                throw new InvalidOperationException("Interrupted collapse did not restore the panel.");
            await CheckSearchFilters(main, directory);
            main.SetSettingsOpen(true);
            main.InstallZipButton.BringIntoView();
            await CaptureAsync(main, Path.Combine(directory, "overlay-updates.png"));
            AssertVisible(main.CheckUpdateButton, main);
            AssertVisible(main.InstallZipButton, main);
            main.Close(); game.Close();
            await File.WriteAllTextAsync(Path.Combine(directory, "result.json"), JsonSerializer.Serialize(new
            {
                status = "passed", checks = new[] { "nonactivating-show", "overlay-chrome", "compact-controls", "inline-validation", "draft-preservation", "collapse", "capture-focus", "inline-preview", "inline-confirmation", "minimized-restore", "capture-error-restore", "settings-position-restore", "optional-filter-defaults", "disabled-filter-values-ignored", "mirror-profit-26", "one-card-per-cycle", "execution-variant-details", "budget-9999-hops-2", "specific-filter-validation", "update-controls", "sliding-active-tab", "smooth-collapse", "interrupted-transition", "tab-content-contrast" }
            }));
            return 0;
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "result.json"), JsonSerializer.Serialize(new { status = "failed", error = ex.ToString() }));
            return 1;
        }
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
            if (!main.Details.Text.Contains("1. Отдать") || !main.Details.Text.Contains("2. Отдать"))
                throw new InvalidOperationException("Execution alternative has no trade instructions.");
            variantDetails.Add(main.Details.Text);
        }
        if (variantDetails.Count != main.ExecutionVariants.Items.Count)
            throw new InvalidOperationException("Selecting execution alternatives does not change trade instructions.");
        main.ExecutionVariants.SelectedIndex = 0;
        main.SetSettingsOpen(false);
        main.OverlayTabs.SelectedItem = main.RoutesTab;
        await Idle(main);
        if (((SolidColorBrush)main.ResultsLabel.Foreground).Color != ((SolidColorBrush)main.FindResource("TextPrimary")).Color)
            throw new InvalidOperationException("Selected tab text color leaked into its content.");
        main.Height = 692;
        main.RouteSteps.IsExpanded = true;
        await CaptureAsync(main, Path.Combine(directory, "overlay-mirror-routes.png"));
        main.RouteSteps.IsExpanded = false;
        main.SetSettingsOpen(true);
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
        if (!main.FilterError.Text.StartsWith("Лимит золота:") || main.DiagnosticRoutes.Count != 0)
            throw new InvalidOperationException("Invalid gold limit was not attributed to the gold field.");
        await CaptureAsync(main, Path.Combine(directory, "overlay-filter-error.png"));
        main.UseGold.IsChecked = false;
        main.BudgetBox.Text = "9999999999999999999999999999999";
        await main.RunSearch();
        if (!main.FilterError.Text.StartsWith("Бюджет:") || main.DiagnosticRoutes.Count != 0)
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

    private static Task Idle(FrameworkElement element) => element.Dispatcher.InvokeAsync(() => element.UpdateLayout(), DispatcherPriority.ApplicationIdle).Task;

    private static void AssertVisible(FrameworkElement element, Window window)
    {
        var bounds = element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
        if (!element.IsVisible || bounds.Width < 1 || bounds.Height < 1 || bounds.Top < 0 || bounds.Bottom > window.ActualHeight || bounds.Right > window.ActualWidth)
            throw new InvalidOperationException("Required control is clipped: " + element.Name);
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
