using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Exchange.Core.Localization;
using Exchange.Desktop.Localization;
using Exchange.Infrastructure.Items;

namespace Exchange.Desktop;

public sealed class ListedItemView : Border
{
    public ListedItemView()
    {
        Width = 400; Padding = new(12); CornerRadius = new(10); BorderThickness = new(1);
        Background = Brush("Page"); BorderBrush = Brush("Hairline");
    }
    public void Show(TradeListing listing)
    {
        var stack = new StackPanel(); Child = stack;
        void Line(string text, string colour = "TextPrimary", double size = 12, double gap = 2)
        {
            if (string.IsNullOrEmpty(text)) return;
            stack.Children.Add(new TextBlock { Text = text, Foreground = Brush(colour), FontSize = size, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new(0, gap, 0, gap) });
        }
        void LocalizedLine(Func<string> text)
        {
            var line = new TextBlock { Foreground = Brush("TextSecondary"), FontSize = 11, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new(0, 2, 0, 2) };
            Loc.Text(line, text); stack.Children.Add(line);
        }
        void Rule() => stack.Children.Add(new Border { Height = 1, Background = Brush("Hairline"), Margin = new(12, 8, 12, 8) });
        if (string.Equals(listing.Item?.Rarity, "Unique", StringComparison.OrdinalIgnoreCase)) Line(listing.Name, "Accent", 16);
        Line(listing.BaseType, "Accent", 16); Rule();
        if (listing.Item is { } item)
        {
            Line(item.Rarity, "TextSecondary", 11);
            if (item.ItemLevel is { } level) LocalizedLine(() => L10n.Get("Price.Property.ilvl") + ": " + level.ToString(CultureInfo.InvariantCulture));
            if (item.Sockets is { } sockets) LocalizedLine(() => L10n.Get("Price.Property.total_augment_sockets") + ": " + sockets.ToString(CultureInfo.InvariantCulture));
            foreach (var property in item.Properties) Line(property.Text, "TextSecondary", 11);
            if (item.Dps is { } dps) Line("DPS: " + dps.ToString("0.##", CultureInfo.InvariantCulture), "TextPrimary", 12);
            Rule();
            foreach (var mod in item.Modifiers) Line(mod.Text, mod.Kind == "fracturedMods" ? "Fractured" : "ItemMod");
            if (item.Flags.Count > 0) { Rule(); foreach (var flag in item.Flags) Line(flag, flag == "Corrupted" ? "Corrupted" : flag == "Sanctified" ? "Fractured" : "TextSecondary"); }
        }
        else Line(listing.Details);
        ToolTip = null;
    }
    private static Brush Brush(string name) => (Brush)Application.Current.FindResource(name);
}
