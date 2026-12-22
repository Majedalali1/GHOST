using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace GameHUD;

/// <summary>
/// Every colour at once: the hue around a disc, its strength from the middle outwards, a bar for how bright, and a
/// box for the exact code. <see cref="Picking"/> comes while dragging, <see cref="Picked"/> once it's let go.
/// </summary>
public sealed class ColorWheel : StackPanel
{
    readonly double _size;
    readonly Grid _disc;
    readonly Ellipse _shade, _spot;
    readonly Border _bar, _barSpot;
    readonly TextBox _hex;
    readonly Border _sample;
    double _h, _s, _v = 1;
    bool _writing;

    public event Action<Color>? Picking, Picked;

    public Color Color => Hsv.To(_h, _s, _v);

    public ColorWheel(double size = 210)
    {
        _size = size;
        Width = size;
        FlowDirection = FlowDirection.LeftToRight; // a mirrored disc would pick the colour across from the pointer

        _disc = new Grid { Width = size, Height = size, Cursor = Cursors.Cross, Background = Brushes.Transparent };
        _disc.Children.Add(new Ellipse { Fill = new ImageBrush(Disc), IsHitTestVisible = false });
        _shade = new Ellipse { Fill = Brushes.Black, IsHitTestVisible = false };
        _disc.Children.Add(_shade);
        _spot = new Ellipse { Width = 18, Height = 18, Stroke = Brushes.White, StrokeThickness = 3, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Effect = Glow() };
        _disc.Children.Add(_spot);
        Children.Add(_disc);

        _barSpot = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderBrush = Brushes.White, BorderThickness = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Effect = Glow() };
        _bar = new Border { Height = 16, CornerRadius = new CornerRadius(8) };
        var barBox = new Grid { Height = 22, Margin = new Thickness(0, 12, 0, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = Tr("الفاتح والغامق") };
        barBox.Children.Add(_bar);
        barBox.Children.Add(_barSpot);
        Children.Add(barBox);

        _sample = new Border { Width = 30, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 8, 0), BorderThickness = new Thickness(1) };
        _sample.SetResourceReference(Border.BorderBrushProperty, "Edge");
        _hex = new TextBox { MaxLength = 7 };
        var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        row.Children.Add(_sample);
        row.Children.Add(_hex);
        Children.Add(row);

        Drag(_disc, PickDisc);
        Drag(barBox, p => PickBar(p.X));
        _hex.TextChanged += (_, _) =>
        {
            if (_writing || Read(_hex.Text) is not { } c) return;
            Set(c, keepText: true);
            Picked?.Invoke(c);
        };
        _hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Show(); } };
        _hex.LostKeyboardFocus += (_, _) => Show(); // half a code goes back to the colour in use
        Show();
    }

    static System.Windows.Media.Effects.DropShadowEffect Glow() => new() { BlurRadius = 5, ShadowDepth = 0, Opacity = 0.8 };

    void Drag(FrameworkElement on, Action<Point> pick)
    {
        bool down = false;
        void Pick(MouseEventArgs e) { pick(e.GetPosition(on)); Picking?.Invoke(Color); }
        on.MouseLeftButtonDown += (_, e) => { down = true; on.CaptureMouse(); Pick(e); e.Handled = true; };
        on.MouseMove += (_, e) => { if (down) Pick(e); };
        on.MouseLeftButtonUp += (_, e) => { on.ReleaseMouseCapture(); e.Handled = true; };
        on.LostMouseCapture += (_, _) => { if (down) { down = false; Picked?.Invoke(Color); } };
    }

    /// <summary>Hue and strength at a point of the disc; outside it, the nearest point of the edge.</summary>
    public void PickDisc(Point p)
    {
        double r = _size / 2, dx = p.X - r, dy = p.Y - r;
        _s = Math.Min(1, Math.Sqrt(dx * dx + dy * dy) / r);
        if (_s > 0.001) _h = (Math.Atan2(-dy, dx) * 180 / Math.PI + 360) % 360;
        if (_v < 0.02) _v = 1; // from black nothing would change: start bright
        Show();
    }

    /// <summary>Test runs only: a drag to a point of the disc or the bar, let go at the end or not.</summary>
    internal void Drive(Point? disc, double? bar, bool letGo)
    {
        if (disc is { } p) PickDisc(p);
        if (bar is { } x) PickBar(x);
        Picking?.Invoke(Color);
        if (letGo) Picked?.Invoke(Color);
    }

    internal TextBox Box => _hex;

    public void PickBar(double x)
    {
        _v = Math.Clamp((x - 9) / (_size - 18), 0, 1);
        Show();
    }

    public void Set(Color c) => Set(c, false);

    void Set(Color c, bool keepText)
    {
        var (h, s, v) = Hsv.From(c);
        if (s > 0 && v > 0) _h = h; // grey has no hue and black no strength: keep where the pointer was
        if (v > 0) _s = s;
        _v = v;
        Show(keepText);
    }

    void Show(bool keepText = false)
    {
        double r = _size / 2, a = _h * Math.PI / 180;
        _spot.Margin = new Thickness(r + Math.Cos(a) * _s * r - 9, r - Math.Sin(a) * _s * r - 9, 0, 0);
        _spot.Fill = new SolidColorBrush(Color);
        _shade.Opacity = 1 - _v;
        _bar.Background = new LinearGradientBrush(Colors.Black, Hsv.To(_h, _s, 1), 0);
        _barSpot.Margin = new Thickness(_v * (_size - 18), 0, 0, 0);
        _barSpot.Background = _spot.Fill;
        _sample.Background = _spot.Fill;
        if (keepText) return;
        _writing = true;
        _hex.Text = App.Hex(Color);
        _writing = false;
    }

    static Color? Read(string text)
    {
        text = text.Trim().TrimStart('#');
        return text.Length == 6 && int.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out int v)
            ? Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v) : null;
    }

    static BitmapSource? _discImage;

    /// <summary>The disc at full brightness, drawn once.</summary>
    static BitmapSource Disc
    {
        get
        {
            if (_discImage != null) return _discImage;
            const int n = 420;
            var px = new byte[n * n * 4];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double dx = (x + 0.5) / n * 2 - 1, dy = (y + 0.5) / n * 2 - 1;
                    var c = Hsv.To(Math.Atan2(-dy, dx) * 180 / Math.PI, Math.Sqrt(dx * dx + dy * dy), 1);
                    int i = (y * n + x) * 4;
                    px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = 255;
                }
            var bmp = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgra32, null, px, n * 4);
            bmp.Freeze();
            return _discImage = bmp;
        }
    }
}
