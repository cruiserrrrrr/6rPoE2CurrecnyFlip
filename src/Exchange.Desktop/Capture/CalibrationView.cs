using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Exchange.Desktop.Capture;

internal sealed class CalibrationView : UserControl
{
    private readonly Canvas canvas;
    private readonly TextBlock instruction;
    private readonly List<CaptureRegion> regions = [];
    private readonly List<Rectangle> boxes = [];
    private readonly BitmapSource image;
    private Point start;
    private Rectangle? active;
    public event EventHandler? Completed;
    public CaptureProfile? Profile { get; private set; }

    public CalibrationView(BitmapSource image)
    {
        this.image = image;
        var grid = new Grid { Margin = new Thickness(24) };
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        instruction = new TextBlock { FontSize = 16, Margin = new Thickness(0, 0, 0, 16) };
        grid.Children.Add(instruction);
        canvas = new Canvas { Width = image.PixelWidth, Height = image.PixelHeight, Background = Brushes.Black };
        canvas.Children.Add(new Image { Source = image, Width = image.PixelWidth, Height = image.PixelHeight });
        var view = new Viewbox { Child = canvas, Stretch = Stretch.Uniform };
        Grid.SetRow(view, 1); grid.Children.Add(view);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        var reset = new Button { Content = "Выделить заново", Margin = new Thickness(0, 0, 12, 0) };
        reset.Click += (_, _) => { foreach (var box in boxes) canvas.Children.Remove(box); boxes.Clear(); regions.Clear(); UpdateInstruction(); };
        var save = new Button { Content = "Применить области", Style = (Style)FindResource("PrimaryButton") };
        save.Click += (_, _) =>
        {
            if (regions.Count != 3) { instruction.Text = "Нужно выделить все три области."; return; }
            Profile = new(image.PixelWidth, image.PixelHeight, regions[0], regions[1], regions[2]);
            Completed?.Invoke(this, EventArgs.Empty);
        };
        var cancel = new Button { Content = "Отмена", Margin = new Thickness(12, 0, 0, 0) };
        cancel.Click += (_, _) => Completed?.Invoke(this, EventArgs.Empty);
        buttons.Children.Add(reset); buttons.Children.Add(save); buttons.Children.Add(cancel);
        Grid.SetRow(buttons, 2); grid.Children.Add(buttons); Content = grid;
        canvas.MouseLeftButtonDown += StartDrag;
        canvas.MouseMove += Drag;
        canvas.MouseLeftButtonUp += EndDrag;
        UpdateInstruction();
    }
    private void UpdateInstruction() => instruction.Text = regions.Count switch
    {
        0 => "1/3. Выдели мышью только название валюты I Have (что отдаёшь).",
        1 => "2/3. Выдели только название валюты I Want (что получаешь).",
        2 => "3/3. Выдели весь Alt-стакан: Available + Competing, заголовки и обе колонки.",
        _ => "Области готовы. Применить — и распознать этот же снимок."
    };
    private Point Position(MouseEventArgs e)
    {
        var p = e.GetPosition(canvas);
        return new(Math.Clamp(p.X, 0, image.PixelWidth), Math.Clamp(p.Y, 0, image.PixelHeight));
    }
    private void StartDrag(object sender, MouseButtonEventArgs e)
    {
        if (regions.Count >= 3) return;
        start = Position(e);
        active = new Rectangle { Stroke = (Brush)FindResource("Accent"), StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(30, 197, 235, 119)) };
        Canvas.SetLeft(active, start.X); Canvas.SetTop(active, start.Y);
        canvas.Children.Add(active); canvas.CaptureMouse();
    }
    private void Drag(object sender, MouseEventArgs e)
    {
        if (active is null) return;
        var p = Position(e);
        Canvas.SetLeft(active, Math.Min(start.X, p.X)); Canvas.SetTop(active, Math.Min(start.Y, p.Y));
        active.Width = Math.Abs(p.X - start.X); active.Height = Math.Abs(p.Y - start.Y);
    }
    private void EndDrag(object sender, MouseButtonEventArgs e)
    {
        if (active is null) return;
        Drag(sender, e); canvas.ReleaseMouseCapture();
        if (active.Width >= 20 && active.Height >= 12)
        {
            regions.Add(new((int)Canvas.GetLeft(active), (int)Canvas.GetTop(active), (int)active.Width, (int)active.Height));
            boxes.Add(active);
        }
        else canvas.Children.Remove(active);
        active = null; UpdateInstruction();
    }
}
