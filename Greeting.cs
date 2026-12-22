using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace GameHUD;

/// <summary>What is said to the user when a game starts: something else every time, now and then something about them and this game.</summary>
public static class Greetings
{
    static readonly string[] Any =
    {
        Tr("استمتع باللعبة يا غالي"), Tr("يلا، ورجيهم مين المعلّم"), Tr("وقتك إلك، انبسط"), Tr("الجهاز جاهز، والباقي عليك"), Tr("لعب موفّق يا بطل"), Tr("ركّز، خود نفَس، والعب"),
        Tr("اليوم يومك"), Tr("خلّي الهمّ برّا والعب"), Tr("الساحة إلك"), Tr("كاسة شاي وانطلق"), Tr("ادخلها بقوة"), Tr("ما في مستحيل، في محاولة كمان"), Tr("انسى الدنيا شوي"), Tr("يلا نبلّش"),
        Tr("بالتوفيق يا وحش"), Tr("كل شي تمام، انطلق"), Tr("حظ حلو وفريمات أحلى"), Tr("هاد وقت المتعة"), Tr("عيش الجو"), Tr("خليها جلسة ما بتنتسى"),
    };
    static readonly string[] Morning = { Tr("صباح اللعب يا غالي"), Tr("أحلى بداية يوم") }, Evening = { Tr("سهرة حلوة يا غالي"), Tr("المسا إلك، انبسط") }, Night = { Tr("الليل طويل، خود راحتك"), Tr("سهران؟ أحلى وقت للعب") };

    static bool Few(int n) => n % 100 is >= 3 and <= 10; // Arabic: 3 أيام, but 11 يوم

    /// <summary>What there is to say about the user and this game ("minutes" before today's start, "last" = when they stopped playing it).</summary>
    public static List<string> About(double minutes, DateTime? last, DateTime now)
    {
        var l = new List<string>();
        if (last is not { } was) { l.Add(Tr("رحلة حلوة يا غالي")); l.Add(Tr("يلا نشوف شو مخبّيتلنا")); return l; } // new to GameHUD, maybe not to them
        int days = (now.Date - was.Date).Days, hours = (int)(minutes / 60);
        if (days >= 30) l.Add(Tr("وينك من زمان؟ اشتقنالك"));
        else if (days >= 3) l.Add(Few(days) ? Tf($"اشتقنالك، إلك {days} أيام ما لعبتها") : Tf($"اشتقنالك، إلك {days} يوم ما لعبتها"));
        else if (days == 1) l.Add(Tr("منكمّل من وين ما وقفنا مبارح"));
        else if (now - was < TimeSpan.FromHours(3)) l.Add(Tr("رجعت بسرعة، شكلها عجبتك"));
        if (hours >= 10) l.Add(Few(hours) ? Tf($"صار إلك {hours} ساعات فيها، يا خبير") : Tf($"صار إلك {hours} ساعة فيها، يا خبير"));
        return l;
    }

    public static string Pick(double minutes, DateTime? last, DateTime now, IReadOnlyCollection<string> said, Random r)
    {
        var about = About(minutes, last, now).Where(x => !said.Contains(x)).ToList();
        if (about.Count > 0 && r.NextDouble() < 0.45) return about[r.Next(about.Count)];
        var pool = Any.Concat(now.Hour switch { >= 5 and < 11 => Morning, >= 18 => Evening, < 4 => Night, _ => Array.Empty<string>() }).Where(x => !said.Contains(x)).ToList();
        return pool.Count > 0 ? pool[r.Next(pool.Count)] : Any[r.Next(Any.Length)];
    }

    /// <summary>The two colours a game's picture is remembered by.</summary>
    public static (Color A, Color B) ColorsOf(BitmapSource? art, Color plainA, Color plainB)
    {
        if (art == null) return (plainA, plainB);
        var small = new FormatConvertedBitmap(new TransformedBitmap(art, new ScaleTransform(Math.Min(1, 48.0 / art.PixelWidth), Math.Min(1, 48.0 / art.PixelHeight))), PixelFormats.Bgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight;
        var px = new byte[w * h * 4];
        small.CopyPixels(px, w * 4, 0);
        var much = new double[36];
        for (int i = 0; i < px.Length; i += 4)
        {
            var (hue, s, v) = Hsv.From(Color.FromRgb(px[i + 2], px[i + 1], px[i]));
            much[(int)(hue / 10) % 36] += s * s * v * px[i + 3] / 255.0;
        }
        double Near(int k) => much[k] + 0.6 * (much[(k + 1) % 36] + much[(k + 35) % 36]);
        int a = Enumerable.Range(0, 36).MaxBy(Near);
        if (Near(a) < w * h * 0.0025) return (plainA, plainB); // black and white
        int Apart(int k) => Math.Min((k - a + 36) % 36, (a - k + 36) % 36);
        int b = Enumerable.Range(0, 36).Where(k => Apart(k) is >= 3 and <= 14).MaxBy(Near);
        double hueB = Near(b) > Near(a) * 0.12 ? b * 10 + 5 : a * 10 + 35;
        return (Hsv.To(a * 10 + 5, 0.72, 1), Hsv.To(hueB, 0.62, 1));
    }
}

/// <summary>
/// The welcome itself. A drop of light falls from the top edge, bursts, opens into a panel with the game's picture and name, and later closes and flies off.
/// Everything is worked out from the time alone, so any moment of it can be drawn (and checked) by itself.
/// </summary>
public sealed class Greeting : FrameworkElement
{
    public const double W = 940, H = 340, Seconds = 6.7;
    const double Cx = W / 2, Cy = 152, Tall = 118, Hit = 0.44, Leave = 5.55;

    readonly Geometry _name, _line;
    readonly double _panel, _artW, _artH;
    readonly ImageSource? _art;
    readonly Color _a, _b;
    readonly (double Angle, double Speed, double Life, double Size, bool B)[] _sparks;
    readonly (double X, double Phase, double Speed, double Size)[] _embers;
    public static readonly DependencyProperty TProperty = DependencyProperty.Register(nameof(T), typeof(double), typeof(Greeting), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>The moment shown, in seconds from its start.</summary>
    public double T { get => (double)GetValue(TProperty); set => SetValue(TProperty, value); }
    public int Drawn { get; private set; }

    static bool Arabic(string s) => s.Any(c => c is >= '\u0600' and <= '\u06FF');
    static Geometry Text(string s, double size, double max, FontWeight weight, string font, double least)
    {
        FormattedText F(string x, double z) => new(x, CultureInfo.InvariantCulture, Arabic(x) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, new Typeface(new FontFamily(font), FontStyles.Normal, weight, FontStretches.Normal), z, Brushes.White, 1.25);
        while (size > least && F(s, size).WidthIncludingTrailingWhitespace > max) size -= 1;
        string cut = s;
        while (cut.Length > 4 && F(cut == s ? s : cut + "…", size).WidthIncludingTrailingWhitespace > max) cut = cut[..^1].TrimEnd();
        var g = F(cut == s ? s : cut + "…", size).BuildGeometry(default);
        var box = g.Bounds;
        var middle = Geometry.Combine(g, Geometry.Empty, GeometryCombineMode.Union, box.IsEmpty ? null : new TranslateTransform(-box.X - box.Width / 2, 0));
        middle.Freeze();
        return middle;
    }

    public Greeting(string name, string line, BitmapSource? art, Color a, Color b, int seed)
    {
        (Width, Height, FlowDirection, IsHitTestVisible) = (W, H, FlowDirection.LeftToRight, false);
        (_a, _b, _art) = (a, b, art);
        if (art != null)
        {
            bool card = art.PixelHeight > art.PixelWidth * 1.15;
            (_artW, _artH) = card ? (94, 138) : (84, 84);
        }
        _name = Text(string.Concat(name.Where(c => c is not ('™' or '®' or '©'))).Trim(), 40, 540, FontWeights.Black, "Segoe UI Black, Segoe UI", 22);
        _line = Text(line, 19, 540, FontWeights.SemiBold, "Segoe UI", 13);
        double text = Math.Max(_name.Bounds.Width, _line.Bounds.Width);
        _panel = Math.Clamp(text + 76 + (art != null ? _artW + 28 : 0), 360, 780);
        var r = new Random(seed);
        _sparks = Enumerable.Range(0, 110).Select(_ => (r.NextDouble() * Math.PI * 2, 190 + 820 * r.NextDouble() * r.NextDouble(), 0.55 + 0.95 * r.NextDouble(), 1.1 + 2.0 * r.NextDouble(), r.NextDouble() < 0.4)).ToArray();
        _embers = Enumerable.Range(0, 44).Select(_ => (r.NextDouble(), r.NextDouble(), 0.16 + 0.24 * r.NextDouble(), 0.9 + 1.7 * r.NextDouble())).ToArray();
    }

    static double Part(double t, double from, double to) => Math.Clamp((t - from) / (to - from), 0, 1);
    static double Out(double u) => 1 - Math.Pow(1 - u, 3);
    static double Back(double u, double s = 1.9) { u -= 1; return u * u * ((s + 1) * u + s) + 1; }
    static double Mix(double a, double b, double u) => a + (b - a) * u;
    static Color C(Color c, double alpha) => Color.FromArgb((byte)(Math.Clamp(alpha, 0, 1) * 255), c.R, c.G, c.B);
    static Color Light(Color c, double white) => Color.FromRgb((byte)Mix(c.R, 255, white), (byte)Mix(c.G, 255, white), (byte)Mix(c.B, 255, white));

    static Color Deep(Color c) { var (h, s, v) = Hsv.From(c); return h is > 34 and < 80 ? Hsv.To(h - 16, s, v) : c; } // dark yellow looks like mud, dark amber like gold

    readonly Dictionary<(Color, int), RadialGradientBrush> Glows = new();
    void Glow(DrawingContext dc, double x, double y, double rx, double ry, Color c, double alpha)
    {
        if (alpha < 0.004 || rx < 0.5) return;
        int step = Math.Clamp((int)Math.Round(alpha * 60), 1, 60); // few enough to be kept: making a brush costs more than drawing with it
        if (!Glows.TryGetValue((c, step), out var g))
        {
            alpha = step / 60.0;
            g = new RadialGradientBrush { GradientStops = { new(C(c, alpha), 0), new(C(c, alpha * 0.52), 0.28), new(C(c, alpha * 0.16), 0.60), new(C(c, 0), 1) } };
            g.Freeze();
            Glows[(c, step)] = g;
        }
        dc.DrawEllipse(g, null, new Point(x, y), rx, ry);
    }

    void Drop(DrawingContext dc, double y, double speed, double size) // the drop of light, its tail behind it
    {
        double tail = Math.Min(150, Math.Abs(speed) * 0.17), up = speed > 0 ? y - tail : y;
        if (tail > 2)
        {
            var g = new LinearGradientBrush { StartPoint = new(0, speed > 0 ? 0 : 1), EndPoint = new(0, speed > 0 ? 1 : 0), GradientStops = { new(C(_a, 0), 0), new(C(_a, 0.55), 0.7), new(C(Light(_a, 0.8), 0.95), 1) } };
            dc.DrawRoundedRectangle(g, null, new Rect(Cx - 2.4 * size, up, 4.8 * size, tail), 2.4, 2.4);
        }
        Glow(dc, Cx, y, 62 * size, 62 * size, _a, 0.75);
        Glow(dc, Cx, y, 24 * size, 24 * size, Colors.White, 0.9);
        dc.DrawEllipse(Brushes.White, null, new Point(Cx, y), 6.2 * size, 6.2 * size);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double t = T;
        Drawn++;
        if (t <= 0 || t >= Seconds) return;
        double cy = Cy + 1.8 * Math.Sin(t * 1.9) * Part(t, 1.2, 2.0) * (1 - Part(t, 5.0, Leave));

        // down it comes
        if (t < Hit) { double u = t / Hit; Drop(dc, Mix(-20, Cy, Math.Pow(u, 2.3)), 2.3 * Math.Pow(u, 1.3) * (Cy + 20) / Hit, 1); return; }
        // and off again
        const double Shut = Leave + 0.46;
        if (t > Shut) { double u = Part(t, Shut, Seconds - 0.12); if (u < 1) Drop(dc, Mix(Cy, -60, Math.Pow(u, 2.6)), -2.6 * Math.Pow(u, 1.6) * 700, Mix(1, 0.7, u)); return; }

        double since = t - Hit, closing = Part(t, Leave + 0.16, Shut);
        double wide = Mix(14, _panel, Back(Part(t, Hit, Hit + 0.50), 1.5)), high = Mix(5, Tall, Back(Part(t, Hit + 0.20, Hit + 0.62), 2.1));
        if (closing > 0) { high = Mix(Tall, 5, Out(Part(closing, 0, 0.62))); wide = Mix(_panel, 13, Math.Pow(Part(closing, 0.35, 1), 1.7)); }
        double open = Math.Clamp((high - 5) / (Tall - 5), 0, 1), inside = Part(t, Hit + 0.34, Hit + 0.60) * (1 - Part(t, Leave, Leave + 0.18));

        // the burst: a shaft of light from the edge it came from, a ring, a flash
        double burst = Math.Exp(-since * 5.5);
        if (burst > 0.01)
        {
            var shaft = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0), GradientStops = { new(C(_a, 0), 0), new(C(_a, 0.30 * burst), 0.42), new(C(Colors.White, 0.75 * burst), 0.5), new(C(_a, 0.30 * burst), 0.58), new(C(_a, 0), 1) } };
            dc.DrawRectangle(shaft, null, new Rect(Cx - 46, 0, 92, Cy));
            Glow(dc, Cx, Cy, 330, 150, Light(_a, 0.45), 0.85 * burst);
        }
        for (int k = 0; k < 2; k++)
        {
            double u = Part(since, k * 0.09, 0.62 + k * 0.16);
            if (u is > 0 and < 1) dc.DrawEllipse(null, new Pen(new SolidColorBrush(C(k == 0 ? Light(_a, 0.5) : _b, 0.75 * (1 - u) * (1 - u))), Mix(5, 0.6, u)), new Point(Cx, Cy), Mix(10, 420 - 70 * k, Out(u)), Mix(5, 128 - 26 * k, Out(u)));
        }

        double breath = 0.85 + 0.15 * Math.Sin(t * 2.6);
        Glow(dc, Cx, cy, wide * 0.66, Mix(26, 128, open), _a, 0.42 * breath * Math.Max(open, 0.25));
        Glow(dc, Cx + wide * 0.30, cy + 14, wide * 0.40, Mix(18, 100, open), _b, 0.26 * breath * open);

        // embers rising around it
        foreach (var e in _embers)
        {
            double life = (t * e.Speed + e.Phase) % 1, fade = Math.Sin(Math.PI * life) * open * 0.9;
            if (fade < 0.02) continue;
            var at = new Point(Cx + (e.X - 0.5) * _panel * 1.14 + 9 * Math.Sin(t * 2 + e.Phase * 30), cy + 78 - 165 * life);
            Glow(dc, at.X, at.Y, e.Size * 5, e.Size * 5, e.X < 0.5 ? _a : _b, 0.40 * fade);
            dc.DrawEllipse(new SolidColorBrush(C(Light(e.X < 0.5 ? _a : _b, 0.6), fade)), null, at, e.Size, e.Size);
        }

        // the panel: dark glass, lit by the game's colours
        var box = new Rect(Cx - wide / 2, cy - high / 2, wide, high);
        double round = Math.Min(30, high / 2);
        for (int k = 10; k > 0; k--) dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(C(_a, 0.034 * (0.5 + 0.5 * open))), k * 3.4), box, round, round);
        dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromArgb(246, 24, 25, 33), Color.FromArgb(246, 9, 9, 14), 90), null, box, round, round);
        dc.DrawRoundedRectangle(new LinearGradientBrush { StartPoint = new(0, 0.2), EndPoint = new(1, 0.8), GradientStops = { new(C(Deep(_a), 0.30), 0), new(C(Deep(_a), 0.05), 0.45), new(C(Deep(_b), 0.26), 1) } }, null, box, round, round);
        double white = Math.Max(0, 1 - since * 2.1) + Part(closing, 0.3, 0.9);
        if (white > 0) dc.DrawRoundedRectangle(new SolidColorBrush(C(Light(_a, 0.75), white)), null, box, round, round);

        // what's inside
        if (inside > 0)
        {
            dc.PushClip(new RectangleGeometry(box, round, round));
            dc.PushOpacity(inside);
            double text = Cx - (_art != null ? (_artW + 28) / 2 : 0), nameY = cy - 43, lineY = cy + 17;
            // the name is uncovered from its middle outwards, two edges of light run ahead
            double show = Out(Part(t, Hit + 0.42, Hit + 1.05)), half = _name.Bounds.Width / 2 + 8, big = Mix(1.16, 1, show);
            dc.PushTransform(new TransformGroup { Children = { new ScaleTransform(big, big, 0, 20), new TranslateTransform(text, nameY) } });
            dc.PushClip(new RectangleGeometry(new Rect(-half * show, -20, 2 * half * show, 90)));
            var nb = _name.Bounds;
            dc.PushTransform(new TranslateTransform(0, 2.5)); dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), null, _name); dc.Pop();
            dc.DrawGeometry(new LinearGradientBrush(Colors.White, Light(_a, 0.62), 90), null, _name);
            foreach (var (s, e) in new[] { (1.55, 2.45), (3.8, 4.7) })
            {
                double u = Part(t, s, e);
                if (u is <= 0 or >= 1) continue;
                double x = Mix(-0.25, 1.25, u);
                dc.DrawGeometry(new LinearGradientBrush { StartPoint = new(x - 0.16, 0), EndPoint = new(x + 0.16, 0.25), GradientStops = { new(C(_a, 0), 0), new(C(_a, 0.95), 0.32), new(Colors.White, 0.5), new(C(_b, 0.95), 0.68), new(C(_b, 0), 1) } }, null, _name);
            }
            dc.Pop();
            if (show < 1) foreach (int side in new[] { -1, 1 }) { Glow(dc, side * half * show, nb.Y + nb.Height / 2, 26, 34, Light(_a, 0.5), 0.95 * (1 - show * show)); }
            dc.Pop();

            double say = Out(Part(t, Hit + 0.85, Hit + 1.30));
            if (say > 0)
            {
                dc.PushOpacity(say);
                dc.PushTransform(new TranslateTransform(text, lineY + 12 * (1 - say)));
                dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0xD3, 0xD7, 0xE2)), null, _line);
                dc.Pop();
                dc.Pop();
            }
            dc.Pop();
            dc.Pop();
        }

        // its edge, with a light that keeps running round
        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)), 1.2), box, round, round);
        var run = new LinearGradientBrush { StartPoint = new(0, 0.5), EndPoint = new(1, 0.5), RelativeTransform = new RotateTransform(t * 165, 0.5, 0.5), GradientStops = { new(C(_b, 0.9), 0), new(C(_b, 0), 0.30), new(C(_a, 0), 0.62), new(C(_a, 1), 0.88), new(Colors.White, 1) } };
        dc.DrawRoundedRectangle(null, new Pen(run, 2.1), box, round, round);

        if (_art != null && inside > 0)
        {
            dc.PushOpacity(inside);
            double u = Part(t, Hit + 0.40, Hit + 0.95), z = Mix(0.25, 1, Back(u, 2.4)) * Mix(1, 0.6, Part(t, Leave, Leave + 0.18));
            var mid = new Point(Cx + _panel / 2 - 28 - _artW / 2, cy);
            dc.PushTransform(new TransformGroup { Children = { new ScaleTransform(z, z, mid.X, mid.Y), new RotateTransform(3 + 24 * (1 - Out(u)), mid.X, mid.Y) } });
            var frame = new Rect(mid.X - _artW / 2, mid.Y - _artH / 2, _artW, _artH);
            Glow(dc, mid.X, mid.Y, _artW * 1.25, _artH * 0.95, _b, 0.55 * breath);
            for (int k = 3; k > 0; k--) dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(46, 0, 0, 0)), null, new Rect(frame.X - k * 1.6, frame.Y + 3 - k * 1.2, frame.Width + k * 3.2, frame.Height + k * 3.6), 12 + k, 12 + k);
            double fit = Math.Max(_artW / _art.Width, _artH / _art.Height), iw = _art.Width * fit, ih = _art.Height * fit;
            dc.PushClip(new RectangleGeometry(frame, 11, 11));
            dc.DrawImage(_art, new Rect(mid.X - iw / 2, mid.Y - ih / 2, iw, ih));
            Shine(dc, frame, Part(t, 1.75, 2.45));
            Shine(dc, frame, Part(t, 4.0, 4.7));
            dc.Pop();
            dc.DrawRoundedRectangle(null, new Pen(new LinearGradientBrush(Color.FromArgb(190, 255, 255, 255), C(_b, 0.55), 90), 1.6), frame, 11, 11);
            dc.Pop();
            dc.Pop();
        }

        // sparks of the burst fly over everything
        foreach (var s in _sparks)
        {
            double u = since / s.Life;
            if (u >= 1) continue;
            Point At(double x) { double way = s.Speed * (1 - Math.Exp(-3.2 * x)) / 3.2; return new(Cx + Math.Cos(s.Angle) * way * 1.55, Cy + Math.Sin(s.Angle) * way * 0.62 + 120 * x * x); }
            var c = s.B ? _b : _a;
            dc.DrawLine(new Pen(new SolidColorBrush(C(Light(c, 0.55), (1 - u) * 0.95)), s.Size * (1 - 0.5 * u)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, At(Math.Max(0, since - 0.05)), At(since));
        }
    }

    static void Shine(DrawingContext dc, Rect r, double u)
    {
        if (u is <= 0 or >= 1) return;
        double x = Mix(-0.6, 1.6, u);
        dc.DrawRectangle(new LinearGradientBrush { StartPoint = new(x - 0.35, 0), EndPoint = new(x + 0.35, 0.5), GradientStops = { new(Color.FromArgb(0, 255, 255, 255), 0), new(Color.FromArgb(150, 255, 255, 255), 0.5), new(Color.FromArgb(0, 255, 255, 255), 1) } }, null, r);
    }
}

/// <summary>Where it's shown: over the game, at the top in the middle. Clicks go through it and it never takes the keyboard.</summary>
public sealed class GreetWindow : Window
{
    readonly Greeting _g;
    readonly Native.RECT _on;
    readonly bool _hide;

    public GreetWindow(Greeting g, Native.RECT monitor, bool hideFromCapture)
    {
        (_on, _hide) = (monitor, hideFromCapture);
        (WindowStyle, AllowsTransparency, Background, ResizeMode) = (WindowStyle.None, true, Brushes.Transparent, ResizeMode.NoResize);
        (Topmost, ShowInTaskbar, ShowActivated, Focusable, Title) = (true, false, false, false, "GameHUD");
        (Width, Height, Content, _g) = (Greeting.W, Greeting.H, g, g);
        Loaded += (_, _) =>
        {
            var run = new DoubleAnimation(0, Greeting.Seconds, TimeSpan.FromSeconds(Greeting.Seconds));
            Timeline.SetDesiredFrameRate(run, 90); // smooth, and half the work on a fast screen
            run.Completed += (_, _) => Close();
            g.BeginAnimation(Greeting.TProperty, run);
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, new IntPtr(Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64() | Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
        Native.SetWindowDisplayAffinity(h, _hide ? Native.WDA_EXCLUDEFROMCAPTURE : Native.WDA_NONE);
        Place(h);
    }

    void Place(IntPtr h)
    {
        // The same share of any screen, whatever its resolution and Windows' scaling.
        double size = Math.Min(_on.Height, _on.Width * 9 / 16.0) / 1200, k = size / (PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1);
        _g.LayoutTransform = new ScaleTransform(k, k);
        (Width, Height) = (Greeting.W * k, Greeting.H * k);
        Native.SetWindowPos(h, Native.HWND_TOPMOST, _on.Left + (int)((_on.Width - Greeting.W * size) / 2), _on.Top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }
}
