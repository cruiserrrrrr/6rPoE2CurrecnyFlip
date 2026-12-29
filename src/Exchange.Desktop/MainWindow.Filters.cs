using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Exchange.Core;

namespace Exchange.Desktop;

public partial class MainWindow
{
    private bool searchDirty;
    private sealed class SearchFieldException(TextBox field, string message) : FormatException(message)
    {
        public TextBox Field { get; } = field;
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
        EmptyTitle.Text = "Параметры изменены";
        EmptyHint.Text = "Связки пересчитываются автоматически";
        Details.Text = "";
        NoticesText.Text = "";
        if (!captureBusy) SetOverlayStatus("Считаю…", "Применяю параметры поиска");
        ScheduleCalculation();
    }

    private SearchOptions ReadSearchOptions() => new()
    {
        StartCurrency = UseStartCurrency.IsChecked == true ? StartCurrency.SelectedValue as string : null,
        Budget = UseBudget.IsChecked == true && UseStartCurrency.IsChecked == true ? Integer(BudgetBox, "Бюджет", 1, 1_000_000_000) : null,
        MaximumGold = UseGold.IsChecked == true ? Integer(GoldBox, "Лимит золота", 0, long.MaxValue) : null,
        MinimumProfit = UseProfit.IsChecked == true && UseStartCurrency.IsChecked == true ? Decimal(ProfitBox, "Прибыль", 0, 1_000_000_000) : null,
        MinimumProfitPercent = UsePercent.IsChecked == true ? Decimal(PercentBox, "Доходность", 0, 1_000_000_000) : null,
        MaximumAge = UseFreshness.IsChecked == true ? TimeSpan.FromSeconds((double)Decimal(AgeBox, "Возраст снимка", 1, 315_360_000)) : null,
        MaximumCaptureGap = UseFreshness.IsChecked == true ? TimeSpan.FromSeconds((double)Decimal(GapBox, "Разрыв снимков", 0, 315_360_000)) : null,
        MaximumHops = UseHopLimits.IsChecked == true ? (int)Integer(HopsBox, "Число обменов", 2, 5) : 5,
        MaximumPassiveLegs = UseHopLimits.IsChecked == true ? (int)Integer(WaitsBox, "Заявки с ожиданием", 0, 5) : 5,
        SlippageBasisPoints = UseSlippage.IsChecked == true ? Decimal(SlippageBox, "Запас курса", 0, 99) * 100 : 0,
        Kind = (RouteKind)KindBox.SelectedIndex,
        Mode = (ExecutionMode)ModeBox.SelectedIndex
    };

    private static long Integer(TextBox field, string name, long minimum, long maximum)
    {
        if (!long.TryParse(CleanNumber(field.Text), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < minimum || value > maximum)
            throw new SearchFieldException(field, $"{name}: введи допустимое целое число или выключи это ограничение." +
                (maximum <= 1_000_000_000 ? $" Диапазон: {minimum:N0}–{maximum:N0}." : ""));
        return value;
    }

    private static decimal Decimal(TextBox field, string name, decimal minimum, decimal maximum)
    {
        if (!decimal.TryParse(CleanNumber(field.Text).Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out var value) || value < minimum || value > maximum)
            throw new SearchFieldException(field, $"{name}: введи число от {minimum} до {maximum} или выключи это ограничение.");
        return value;
    }

    private static string CleanNumber(string text) => text.Trim().Replace(" ", "").Replace("\u00a0", "").Replace("\u202f", "");
}
