using Exchange.Desktop.Localization;
using Exchange.Core.Localization;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Exchange.Core;

namespace Exchange.Desktop;

public partial class MainWindow
{
    private bool searchDirty;
    private sealed class SearchFieldException(TextBox field, Func<string> message) : FormatException
    {
        public TextBox Field { get; } = field;
        public override string Message => message();
    }

    private void InitializeSearchFilters()
    {
        foreach (var box in new[] { BudgetBox, GoldBox, ProfitBox, PercentBox, AgeBox, GapBox, HopsBox, WaitsBox, SlippageBox })
            box.TextChanged += (_, _) => FiltersChanged();
        foreach (var box in new[] { StartCurrency, KindBox, ModeBox }) box.SelectionChanged += (_, _) => FiltersChanged();
        foreach (var box in new[] { UseStartCurrency, UseBudget, UseGold, UseProfit, UsePercent, UseFreshness, UseHopLimits, UseSlippage })
        {
            box.Checked += (_, _) => FiltersChanged();
            box.Unchecked += (_, _) => FiltersChanged();
        }
        UseStartCurrency.Unchecked += (_, _) => { UseBudget.IsChecked = false; UseProfit.IsChecked = false; };
    }

    private void FiltersChanged()
    {
        if (changingDocument) return;
        searchDirty = true;
        search?.Cancel();
        FilterError.Text = "";
        if (document is null) return;
        ResultsGrid.ItemsSource = null;
        Loc.Text(EmptyTitle, () => L10n.Get("Shell.ParametersChanged"));
        Loc.Text(EmptyHint, () => L10n.Get("Shell.RoutesRecalculateShort"));
        ResetDetails(() => "");
        NoticesText.Text = "";
        if (!captureBusy) SetOverlayStatus(() => L10n.Get("Shell.Calculating"), () => L10n.Get("Shell.ApplyingFilters"));
        ScheduleCalculation();
    }

    private SearchOptions ReadSearchOptions() => new()
    {
        StartCurrency = UseStartCurrency.IsChecked == true ? StartCurrency.SelectedValue as string : null,
        Budget = UseBudget.IsChecked == true && UseStartCurrency.IsChecked == true ? Integer(BudgetBox, "Shell.Budget", 1, 1_000_000_000) : null,
        MaximumGold = UseGold.IsChecked == true ? Integer(GoldBox, "Shell.GoldLimit", 0, long.MaxValue) : null,
        MinimumProfit = UseProfit.IsChecked == true && UseStartCurrency.IsChecked == true ? Decimal(ProfitBox, "Shell.Profit", 0, 1_000_000_000) : null,
        MinimumProfitPercent = UsePercent.IsChecked == true ? Decimal(PercentBox, "Shell.Return", 0, 1_000_000_000) : null,
        MaximumAge = UseFreshness.IsChecked == true ? TimeSpan.FromSeconds((double)Decimal(AgeBox, "Shell.CaptureAge", 1, 315_360_000)) : null,
        MaximumCaptureGap = UseFreshness.IsChecked == true ? TimeSpan.FromSeconds((double)Decimal(GapBox, "Shell.CaptureGap", 0, 315_360_000)) : null,
        MaximumHops = UseHopLimits.IsChecked == true ? (int)Integer(HopsBox, "Shell.TradeCount", 2, 5) : 5,
        MaximumPassiveLegs = UseHopLimits.IsChecked == true ? (int)Integer(WaitsBox, "Shell.WaitingOrders", 0, 5) : 5,
        SlippageBasisPoints = UseSlippage.IsChecked == true ? Decimal(SlippageBox, "Shell.RateBuffer", 0, 99) * 100 : 0,
        Kind = (RouteKind)KindBox.SelectedIndex,
        Mode = (ExecutionMode)ModeBox.SelectedIndex
    };

    private static long Integer(TextBox field, string name, long minimum, long maximum)
    {
        if (!long.TryParse(CleanNumber(field.Text), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < minimum || value > maximum)
            throw new SearchFieldException(field, () => L10n.Get("Shell.IntegerError", L10n.Get(name)) +
                (maximum <= 1_000_000_000 ? L10n.Get("Shell.IntegerRange", minimum, maximum) : ""));
        return value;
    }

    private static decimal Decimal(TextBox field, string name, decimal minimum, decimal maximum)
    {
        if (!decimal.TryParse(CleanNumber(field.Text).Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out var value) || value < minimum || value > maximum)
            throw new SearchFieldException(field, () => L10n.Get("Shell.DecimalError", L10n.Get(name), minimum, maximum));
        return value;
    }

    private static string CleanNumber(string text) => text.Trim().Replace(" ", "").Replace("\u00a0", "").Replace("\u202f", "");
}
