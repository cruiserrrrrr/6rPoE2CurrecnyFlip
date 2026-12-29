using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Exchange.Desktop;

internal static class InterfaceMotion
{
    public static bool Enabled => SystemParameters.ClientAreaAnimation;
    public static void Move(Animatable target, DependencyProperty property, double value, int milliseconds = 180, Action? completed = null)
    {
        var from = (double)target.GetValue(property);
        target.BeginAnimation(property, null);
        target.SetValue(property, value);
        if (!Enabled || !double.IsFinite(from) || Math.Abs(from - value) < .01) { completed?.Invoke(); return; }
        var animation = new DoubleAnimation(from, value, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        };
        if (completed is not null) animation.Completed += (_, _) => completed();
        target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    public static void FadeIn(UIElement element)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = 1;
        if (!Enabled) return;
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.35, 1, TimeSpan.FromMilliseconds(160))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }
}

public sealed class SmoothTabs : TabControl
{
    private FrameworkElement? track;
    private Border? selection;
    private ContentPresenter? presenter;
    private readonly TranslateTransform position = new();
    private readonly TranslateTransform contentPosition = new();
    private bool positioned;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        track = GetTemplateChild("PART_TabTrack") as FrameworkElement;
        selection = GetTemplateChild("PART_Selection") as Border;
        presenter = GetTemplateChild("PART_SelectedContentHost") as ContentPresenter;
        if (selection is not null) selection.RenderTransform = position;
        if (presenter is not null) presenter.RenderTransform = contentPosition;
        positioned = false;
        Loaded += (_, _) => UpdateSelection(false);
        if (track is not null) track.SizeChanged += (_, _) => UpdateSelection(false);
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        base.OnSelectionChanged(e);
        if (!ReferenceEquals(e.Source, this)) return;
        Dispatcher.BeginInvoke(() =>
        {
            UpdateSelection(true);
            if (presenter is null) return;
            InterfaceMotion.FadeIn(presenter);
            contentPosition.BeginAnimation(TranslateTransform.YProperty, null);
            contentPosition.Y = InterfaceMotion.Enabled ? 5 : 0;
            InterfaceMotion.Move(contentPosition, TranslateTransform.YProperty, 0, 160);
        }, DispatcherPriority.Loaded);
    }

    private void UpdateSelection(bool animate)
    {
        if (selection is null || track is null || !IsLoaded ||
            ItemContainerGenerator.ContainerFromIndex(SelectedIndex) is not TabItem item || item.ActualWidth <= 0) return;
        var x = item.TransformToAncestor(track).Transform(new Point()).X;
        if (!positioned || !animate || !InterfaceMotion.Enabled)
        {
            position.BeginAnimation(TranslateTransform.XProperty, null);
            selection.BeginAnimation(WidthProperty, null);
            position.X = x; selection.Width = item.ActualWidth;
        }
        else
        {
            InterfaceMotion.Move(position, TranslateTransform.XProperty, x);
            // Only the three-tab selection surface changes width; content doesn't reflow.
            var from = selection.ActualWidth;
            selection.Width = item.ActualWidth;
            selection.BeginAnimation(WidthProperty, new DoubleAnimation(from, item.ActualWidth, TimeSpan.FromMilliseconds(180))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        }
        positioned = true;
    }

    internal double SelectionX => position.X;
}
