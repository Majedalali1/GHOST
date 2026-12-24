using System.Windows;
using System.Windows.Media;

namespace GameHUD;

/// <summary>Temperatures, memory and ping of the last ten minutes, one value every ten seconds. Kept in memory only.</summary>
public sealed class Trend
{
    const int Keep = 60;
    readonly List<double>[] _all = { new(), new(), new(), new() };

    public IReadOnlyList<double> this[int what] => _all[what];
    /// <summary>Goes up with every value, so that whoever draws it knows there's something new.</summary>
    public int Count { get; private set; }

    public void Add(HwSnapshot hw, NetSnapshot net) => Add(hw.GpuTemp, hw.CpuTemp, hw.RamTotalGB > 0 ? hw.RamLoad : null, net.PingMs);

    /// <summary>A value that isn't known leaves its line as it is.</summary>
    public void Add(params double?[] now)
    {
        for (int i = 0; i < _all.Length; i++)
        {
            if (now[i] is not { } v || !double.IsFinite(v)) continue;
            _all[i].Add(v);
            if (_all[i].Count > Keep) _all[i].RemoveAt(0);
        }
        Count++;
    }
}

/// <summary>A small calm line with a dot on "now". Its newest value is always on the right.</summary>
public sealed class Spark : FrameworkElement
{
    public static readonly DependencyProperty LineProperty = DependencyProperty.Register("Line", typeof(Brush), typeof(Spark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DotProperty = DependencyProperty.Register("Dot", typeof(Brush), typeof(Spark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Changes smaller than this stay small on the line too.</summary>
    public double Least { get; init; } = 10;
    IReadOnlyList<double> _v = Array.Empty<double>();

    public Spark() { FlowDirection = FlowDirection.LeftToRight; Height = 30; IsHitTestVisible = false; }

    public void Show(IReadOnlyList<double> values) { _v = values.ToArray(); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth - 5, h = ActualHeight - 6;
        if (_v.Count < 2 || w < 10 || h < 4 || GetValue(LineProperty) is not Brush line) return;
        double lo = _v.Min(), hi = _v.Max(), span = Math.Max(Least, hi - lo), mid = (lo + hi) / 2;
        Point P(int i) => new(i * w / (_v.Count - 1), 3 + h * (.5 - (_v[i] - mid) / span));
        StreamGeometry G(bool area)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(area ? new(0, ActualHeight) : P(0), area, area);
                for (int i = area ? 0 : 1; i < _v.Count; i++) c.LineTo(P(i), true, true);
                if (area) c.LineTo(new(w, ActualHeight), true, true);
            }
            g.Freeze();
            return g;
        }
        dc.PushOpacityMask(new LinearGradientBrush(Color.FromArgb(38, 0, 0, 0), Colors.Transparent, 90));
        dc.DrawGeometry(line, null, G(true));
        dc.Pop();
        dc.PushOpacity(.75);
        dc.DrawGeometry(null, new Pen(line, 1.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round }, G(false));
        dc.Pop();
        dc.DrawEllipse(GetValue(DotProperty) as Brush, null, P(_v.Count - 1), 3, 3);
    }
}
