using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace GameHUD;

/// <summary>
/// The panel's liquid glass. Behind the window's content lies a still of the wallpaper, exactly where the wallpaper really is,
/// and every card is a piece of glass that bends it at its edges. Nothing here runs by itself: a piece is drawn anew only
/// when it moves, changes size or has the mouse on it, and nothing exists while the panel is closed.
/// </summary>
public static class Glass
{
    /// <summary>"card" or "nav" on a Border: it gets a piece of glass behind it.</summary>
    public static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached("Kind", typeof(string), typeof(Glass), new("", KindChanged));
    public static string GetKind(DependencyObject o) => (string)o.GetValue(KindProperty);
    public static void SetKind(DependencyObject o, string value) => o.SetValue(KindProperty, value);

    static void KindChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not Border b) return;
        b.Loaded -= Came; b.Unloaded -= Went;
        if ((string)e.NewValue == "") { Went(b, null!); return; }
        b.Loaded += Came; b.Unloaded += Went;
        if (b.IsLoaded) Came(b, null!);
    }

    static void Came(object sender, RoutedEventArgs e) => GlassLayer.Under((Border)sender)?.Add((Border)sender);
    static void Went(object sender, RoutedEventArgs e) => GlassLayer.Forget((Border)sender);

    /// <summary>
    /// How strongly glass has to be tinted so that a text still reads on it where what's behind is brightest (on the light look:
    /// darkest). The wish counts as long as that holds.
    /// </summary>
    public static double TintFor(Color tint, Color text, double behind, double wish, double need)
    {
        double on = GlassPicture.Lum(text.R, text.G, text.B);
        // Mixed as the screen mixes: on the coded values, not on light.
        bool Reads(double a)
        {
            double M(byte t) => (behind * (1 - a) + t / 255.0 * a) * 255;
            double bg = GlassPicture.Lum(M(tint.R), M(tint.G), M(tint.B));
            return (Math.Max(on, bg) + .05) / (Math.Min(on, bg) + .05) >= need;
        }
        const double most = .92;
        if (Reads(wish)) return wish;
        double lo = wish, hi = most;
        for (int i = 0; i < 9 && Reads(most); i++) { double a = (lo + hi) / 2; if (Reads(a)) hi = a; else lo = a; }
        return hi;
    }

    /// <summary>The graphics card can draw it. Not over remote desktop, nor on very old cards: those get the plain look.</summary>
    public static bool Can => RenderCapability.IsPixelShaderVersionSupported(3, 0) && RenderOptions.ProcessRenderMode != RenderMode.SoftwareOnly;
}

/// <summary>
/// The picture behind the glass, cut to the shape of the screen and turned down (on the light look: up) just as far as writing
/// on it needs, so that the glass itself can stay clear. Once as it is, and once as it looks through a pane.
/// </summary>
public sealed class GlassPicture
{
    public required BitmapSource Picture { get; init; }
    public required BitmapSource Through { get; init; }

    Brush? _brush, _pane;
    public Brush Brush => _brush ??= Keep(Picture);
    /// <summary>For the pieces of glass.</summary>
    public Brush Pane => _pane ??= Keep(Through);

    /// <summary>For the window's own thread. It's kept on the graphics card once and whole, for all the pieces of glass together.</summary>
    static Brush Keep(BitmapSource pic)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) dc.DrawImage(pic, new Rect(0, 0, pic.PixelWidth, pic.PixelHeight));
        return new BitmapCacheBrush(v) { BitmapCache = new BitmapCache(1) };
    }

    /// <summary>Average colour of each of 16 bands from the top down, for the title bar.</summary>
    public Color[] Bands { get; init; } = Array.Empty<Color>();

    /// <summary>How bright it is as the eye measures it, in coarse squares.</summary>
    readonly byte[] _light;
    readonly int _lw, _lh;
    GlassPicture(byte[] light, int lw, int lh) => (_light, _lw, _lh) = (light, lw, lh);

    /// <summary>The darkest and the lightest larger spots (0–1, coded like a colour) in a part of it; the whole picture is 0,0,1,1.</summary>
    public (double Low, double High) Range(Rect part)
    {
        int x0 = Math.Clamp((int)(part.X * _lw), 0, _lw - 1), x1 = Math.Clamp((int)Math.Ceiling(part.Right * _lw), x0 + 1, _lw);
        int y0 = Math.Clamp((int)(part.Y * _lh), 0, _lh - 1), y1 = Math.Clamp((int)Math.Ceiling(part.Bottom * _lh), y0 + 1, _lh);
        Span<int> many = stackalloc int[256];
        many.Clear();
        for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) many[_light[y * _lw + x]]++;
        int n = (x1 - x0) * (y1 - y0), few = n * 3 / 100, low = 0, high = 255;
        for (int sum = many[0]; sum <= few && low < 255; sum += many[++low]) { }
        for (int sum = many[255]; sum <= few && high > 0; sum += many[--high]) { }
        return (low / 255.0, high / 255.0);
    }

    /// <summary>How much of what's behind a pane stays sharp.</summary>
    public const double Sharp = .62;
    const int W = 1920, SoftW = 320;

    public static GlassPicture? FromFile(string file, double aspect, bool dark, double sharp = Sharp)
    {
        try
        {
            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var d = BitmapDecoder.Create(f, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            int pw = d.Frames[0].PixelWidth, ph = d.Frames[0].PixelHeight;
            if (pw < 8 || ph < 8) return null;
            f.Position = 0;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            b.StreamSource = f;
            // Large enough to fill the screen's shape, never enlarged.
            b.DecodePixelWidth = Math.Min(pw, (int)Math.Ceiling(Math.Max(W, W / aspect * pw / ph)));
            b.EndInit();
            return From(b, aspect, dark, sharp);
        }
        catch (Exception) { return null; } // not a picture, or gone: the caller has another one
    }

    public static GlassPicture From(BitmapSource pic, double aspect, bool dark, double sharp = Sharp)
    {
        int w = pic.PixelWidth, h = pic.PixelHeight;
        // Like Windows' "Fill": the middle, in the shape of the screen.
        int cw = Math.Min(w, (int)Math.Round(h * aspect)), ch = Math.Min(h, (int)Math.Round(w / aspect));
        BitmapSource part = new CroppedBitmap(pic, new Int32Rect((w - cw) / 2, (h - ch) / 2, cw, ch));
        bool small = cw < 1000; // enlarged as it is it would show its squares
        if (small) { part = new TransformedBitmap(part, new ScaleTransform(1280.0 / cw, 1280.0 / cw)); cw = part.PixelWidth; ch = part.PixelHeight; }
        var cut = new FormatConvertedBitmap(part, PixelFormats.Bgr32, null, 0);
        var px = new byte[cw * ch * 4];
        cut.CopyPixels(px, cw * 4, 0);

        int sw = Math.Min(SoftW, cw), sh = Math.Max(1, (int)Math.Round(sw / aspect));
        var soft = Shrink(px, cw, ch, sw, sh);
        var grey = new double[sw * sh];
        for (int i = 0; i < grey.Length; i++) grey[i] = (soft[i * 3 + 2] * .3 + soft[i * 3 + 1] * .59 + soft[i * 3] * .11) / 255;
        Array.Sort(grey);
        double At(double q) => grey[(int)(grey.Length * q)];
        // One that's nearly the same all over would only be a grey sheet behind the glass: its light and dark are pulled apart.
        double lo = At(.02), wide = Math.Max(.02, At(.98) - lo), now = wide < .3 ? Math.Min(.57, wide * 1.9) : wide, from = (1 - now) * lo / Math.Max(.01, 1 - wide);
        double Pull(double v) => wide < .3 ? Math.Clamp(from + (v - lo) * now / wide, 0, 1) : v;
        double by = dark ? Math.Min(1, .33 / Math.Max(.02, Pull(At(.95)))) : Math.Min(1, .34 / Math.Max(.02, 1 - Pull(At(.05))));
        double Tone(double v) => (dark ? Pull(v / 255) * by : 1 - (1 - Pull(v / 255)) * by) * 255;
        var tone = new byte[256];
        for (int v = 0; v < 256; v++) tone[v] = (byte)Math.Round(Tone(v));
        for (int i = 0; i < px.Length; i += 4) { px[i] = tone[px[i]]; px[i + 1] = tone[px[i + 1]]; px[i + 2] = tone[px[i + 2]]; }
        for (int i = 0; i < soft.Length; i++) soft[i] = (float)Tone(soft[i]);

        for (int i = 0; i < 2; i++) soft = Blur(soft, sw, sh, 2);
        var bands = new Color[16];
        for (int b = 0; b < 16; b++)
        {
            int y0 = b * sh / 16, y1 = Math.Max(y0 + 1, (b + 1) * sh / 16);
            double r = 0, g = 0, bl = 0; int n = 0;
            for (int y = y0; y < Math.Min(y1, sh); y++) for (int x = 0; x < sw; x++, n++) { int o = (y * sw + x) * 3; bl += soft[o]; g += soft[o + 1]; r += soft[o + 2]; }
            if (n > 0) bands[b] = Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(bl / n));
        }
        int lw = Math.Max(1, sw / 2), lh = Math.Max(1, sh / 2);
        var light = new byte[lw * lh];
        for (int y = 0; y < lh; y++)
            for (int x = 0; x < lw; x++)
            {
                double r = 0, g = 0, b = 0; int n = 0;
                for (int yy = y * 2; yy < Math.Min(sh, y * 2 + 2); yy++) for (int xx = x * 2; xx < Math.Min(sw, x * 2 + 2); xx++, n++) { int o = (yy * sw + xx) * 3; b += soft[o]; g += soft[o + 1]; r += soft[o + 2]; }
                light[y * lw + x] = (byte)Math.Round(Coded(Lum(r / n, g / n, b / n)) * 255);
            }
        BitmapSource Made(byte[] p) { var m = BitmapSource.Create(cw, ch, 96, 96, PixelFormats.Bgr32, null, p, cw * 4); m.Freeze(); return m; }
        if (small) Mix(px, cw, ch, soft, sw, sh, .35f);
        var pane = (byte[])px.Clone();
        Mix(pane, cw, ch, soft, sw, sh, (float)Math.Clamp(sharp, 0, 1));
        return new(light, lw, lh) { Picture = Made(px), Through = Made(pane), Bands = bands };
    }

    static void Mix(byte[] px, int w, int h, float[] soft, int sw, int sh, float clear)
    {
        Parallel.For(0, h, new() { MaxDegreeOfParallelism = 4 }, y =>
        {
            float fy = Math.Clamp((y + .5f) * sh / h - .5f, 0, sh - 1); int y0 = (int)fy, y1 = Math.Min(y0 + 1, sh - 1); fy -= y0;
            for (int x = 0; x < w; x++)
            {
                float fx = Math.Clamp((x + .5f) * sw / w - .5f, 0, sw - 1); int x0 = (int)fx, x1 = Math.Min(x0 + 1, sw - 1); fx -= x0;
                int a = (y0 * sw + x0) * 3, b = (y0 * sw + x1) * 3, c = (y1 * sw + x0) * 3, d = (y1 * sw + x1) * 3, at = (y * w + x) * 4;
                for (int k = 0; k < 3; k++)
                {
                    float top = soft[a + k] + (soft[b + k] - soft[a + k]) * fx, low = soft[c + k] + (soft[d + k] - soft[c + k]) * fx;
                    px[at + k] = (byte)((top + (low - top) * fy) * (1 - clear) + px[at + k] * clear + .5f);
                }
            }
        });
    }

    public static double Lum(double r, double g, double b)
    {
        static double L(double v) { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(r) + 0.7152 * L(g) + 0.0722 * L(b);
    }

    /// <summary>Light as the screen's numbers have it.</summary>
    public static double Coded(double light) => light <= 0.0031308 ? light * 12.92 : 1.055 * Math.Pow(light, 1 / 2.4) - 0.055;

    static float[] Shrink(byte[] px, int w, int h, int sw, int sh)
    {
        var o = new float[sw * sh * 3];
        for (int y = 0; y < sh; y++)
            for (int x = 0; x < sw; x++)
            {
                int x0 = x * w / sw, x1 = Math.Max(x0 + 1, (x + 1) * w / sw), y0 = y * h / sh, y1 = Math.Max(y0 + 1, (y + 1) * h / sh);
                int b = 0, g = 0, r = 0, n = (x1 - x0) * (y1 - y0);
                for (int yy = y0; yy < y1; yy++) for (int i = (yy * w + x0) * 4, e = (yy * w + x1) * 4; i < e; i += 4) { b += px[i]; g += px[i + 1]; r += px[i + 2]; }
                int at = (y * sw + x) * 3;
                o[at] = (float)b / n; o[at + 1] = (float)g / n; o[at + 2] = (float)r / n;
            }
        return o;
    }

    static float[] Blur(float[] a, int w, int h, int r)
    {
        var t = new float[a.Length]; var o = new float[a.Length];
        float k = 1f / (2 * r + 1);
        for (int y = 0; y < h; y++) for (int c = 0; c < 3; c++)
        {
            float s = 0; int row = y * w;
            for (int i = -r; i <= r; i++) s += a[(row + Math.Clamp(i, 0, w - 1)) * 3 + c];
            for (int x = 0; x < w; x++) { t[(row + x) * 3 + c] = s * k; s += a[(row + Math.Min(x + r + 1, w - 1)) * 3 + c] - a[(row + Math.Max(x - r, 0)) * 3 + c]; }
        }
        for (int x = 0; x < w; x++) for (int c = 0; c < 3; c++)
        {
            float s = 0;
            for (int i = -r; i <= r; i++) s += t[(Math.Clamp(i, 0, h - 1) * w + x) * 3 + c];
            for (int y = 0; y < h; y++) { o[(y * w + x) * 3 + c] = s * k; s += t[(Math.Min(y + r + 1, h - 1) * w + x) * 3 + c] - t[(Math.Max(y - r, 0) * w + x) * 3 + c]; }
        }
        return o;
    }

    /// <summary>With no wallpaper to look through: soft light in the theme's own colours.</summary>
    public static GlassPicture Painted(Color bg, Color a, Color b, double aspect, bool dark, double sharp = Sharp)
    {
        const int w = 960; int h = (int)Math.Round(w / aspect);
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(bg), null, new Rect(0, 0, w, h));
            void Glow(double x, double y, double rx, double ry, Color c, byte alpha) =>
                dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(alpha, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B)), null, new Point(x * w, y * h), rx * w, ry * h);
            Glow(.82, .12, .50, .62, a, 120); Glow(.12, .85, .55, .65, b, 90); Glow(.45, .45, .30, .30, a, 46);
            for (int i = 0; i < 9; i++) // fine bands, so there's something to bend
            {
                var g = new StreamGeometry();
                using (var c = g.Open()) { c.BeginFigure(new Point(-20, h * (.30 + i * .075)), false, false); c.BezierTo(new Point(w * .3, h * (.05 + i * .09)), new Point(w * .6, h * (.75 + i * .03)), new Point(w + 20, h * (.18 + i * .085)), true, false); }
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(34 - i * 2), a.R, a.G, a.B)), 3 + i), g);
            }
        }
        var r = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        r.Render(v);
        return From(r, aspect, dark, sharp);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfoW(uint action, uint size, System.Text.StringBuilder text, uint flags);

    /// <summary>The picture Windows shows on the desktop, or null when it's a plain colour.</summary>
    public static string? WindowsWallpaper()
    {
        var s = new System.Text.StringBuilder(520);
        return SystemParametersInfoW(0x73, 520, s, 0) && s.Length > 0 && File.Exists(s.ToString()) ? s.ToString() : null;
    }
}

/// <summary>How a kind of glass looks. TintBy: at least; it takes more where the text on it needs that. Near: how much it lights up under the mouse.</summary>
public sealed record GlassLook(double Radius, double Edge, double Bend, Color Tint, double TintBy, double Clear, double Rim, double Glow, double Shadow, double Vivid, double Near);

public sealed class GlassEffect : ShaderEffect
{
    static readonly PixelShader Code = Load();

    static PixelShader Load()
    {
        PixelShader.InvalidPixelShaderEncountered += (_, _) => { }; // without a listener WPF throws; the plain look is there then
        var p = new PixelShader { ShaderRenderMode = ShaderRenderMode.HardwareOnly };
        using var s = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/glass.ps")).Stream;
        p.SetStreamSource(s);
        p.Freeze();
        return p;
    }

    /// <summary>Light from above, a little from the left, and none from the mouse.</summary>
    public static Point4D Off => new(.5, .87, 0, 110);

    static DependencyProperty C(string name, int at) => DependencyProperty.Register(name, typeof(Point4D), typeof(GlassEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(at)));
    // What's behind a piece is drawn into the piece itself. As a brush of its own WPF would first shrink the whole screen's
    // picture to the size of the piece, and a narrow piece got a coarse one.
    static readonly DependencyProperty PictureProperty = RegisterPixelShaderSamplerProperty("Picture", typeof(GlassEffect), 0, SamplingMode.Bilinear);
    static readonly DependencyProperty SizeProperty = C("Size", 0), ShapeProperty = C("Shape", 2),
        TintProperty = C("Tint", 3), LookProperty = C("Look", 4), LampProperty = C("Lamp", 5), MouseProperty = C("Mouse", 6);

    public Point4D Size { get => (Point4D)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public Point4D Shape { get => (Point4D)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }
    public Point4D Lamp { get => (Point4D)GetValue(LampProperty); set => SetValue(LampProperty, value); }
    public Point4D Mouse { get => (Point4D)GetValue(MouseProperty); set => SetValue(MouseProperty, value); }

    double _tinted;
    public void TintBy(double a)
    {
        if (Math.Abs(a - _tinted) < .004) return;
        _tinted = a;
        var t = (Point4D)GetValue(TintProperty);
        SetValue(TintProperty, new Point4D(t.X, t.Y, t.Z, a));
    }

    public GlassEffect(GlassLook k)
    {
        PixelShader = Code;
        _tinted = k.TintBy;
        SetValue(TintProperty, new Point4D(k.Tint.R / 255.0, k.Tint.G / 255.0, k.Tint.B / 255.0, k.TintBy));
        SetValue(LookProperty, new Point4D(k.Rim, k.Glow, k.Shadow, k.Vivid));
        Lamp = Off;
        foreach (var p in new[] { PictureProperty, SizeProperty, ShapeProperty, TintProperty, LookProperty, LampProperty, MouseProperty }) UpdateShaderValue(p);
    }
}

/// <summary>Lies behind the content of a panel and holds the glass of the cards in it.</summary>
public sealed class GlassLayer : FrameworkElement
{
    /// <summary>Room around a piece for its shadow.</summary>
    const double Margin_ = 20;

    sealed class Piece : DrawingVisual
    {
        public required Border For;
        public required GlassEffect Effect_;
        public required GlassLook Look;
        public readonly ContainerVisual Hole = new();     // cut to the piece
        public readonly DrawingVisual Picture = new();    // as large as the screen, moved to where the screen is
        public Size Screen;
        public Rect At = Rect.Empty;
        public bool Shown;
    }

    static readonly DependencyProperty PieceProperty = DependencyProperty.RegisterAttached("Piece", typeof(Piece), typeof(GlassLayer));

    readonly VisualCollection _all;
    GlassPicture? _pic;
    Dictionary<string, GlassLook> _looks = new();
    Color _text;
    double _need;
    Piece? _lit;

    public GlassLayer()
    {
        _all = new(this);
        IsHitTestVisible = false;
        FlowDirection = FlowDirection.LeftToRight; // the picture and the light aren't mirrored in Arabic
        LayoutUpdated += (_, _) => Fit();
    }

    protected override int VisualChildrenCount => _all.Count;
    protected override Visual GetVisualChild(int i) => _all[i];

    /// <summary>The layer in the nearest panel around it that has one.</summary>
    public static GlassLayer? Under(DependencyObject o)
    {
        for (var p = VisualTreeHelper.GetParent(o); p != null; p = VisualTreeHelper.GetParent(p))
            if (p is Panel panel) for (int i = 0; i < Math.Min(2, panel.Children.Count); i++) if (panel.Children[i] is GlassLayer l) return l;
        return null;
    }

    /// <param name="text">The faintest text on it, and how well it has to read (Need).</param>
    public void Use(GlassPicture? pic, Dictionary<string, GlassLook> looks, Color text, double need)
    {
        _pic = pic; _looks = looks; _text = text; _need = need;
        var had = _all.OfType<Piece>().Select(p => p.For).Concat(_waiting).Distinct().ToList();
        foreach (var b in had) Forget(b);
        _waiting.Clear();
        foreach (var b in had) Add(b);
        Fit();
    }

    readonly List<Border> _waiting = new(); // came before the picture did

    public void Add(Border b)
    {
        if (b.GetValue(PieceProperty) != null) return;
        if (_pic == null || !_looks.TryGetValue(Glass.GetKind(b), out var look)) { if (!_waiting.Contains(b)) _waiting.Add(b); return; }
        var e = new GlassEffect(look);
        var p = new Piece { For = b, Effect_ = e, Look = look };
        p.Effect = e;
        p.Hole.Children.Add(p.Picture);
        p.Children.Add(p.Hole);
        b.SetValue(PieceProperty, p);
        _all.Add(p);
    }

    public static void Forget(Border b)
    {
        if (b.GetValue(PieceProperty) is not Piece p) return;
        b.ClearValue(PieceProperty);
        if (VisualTreeHelper.GetParent(p) is GlassLayer l) { if (l._lit == p) l._lit = null; l._all.Remove(p); }
    }

    public int Count => _all.Count;

    /// <summary>Puts every piece where its card is now.</summary>
    void Fit()
    {
        if (_all.Count == 0) return;
        foreach (Piece p in _all)
        {
            var b = p.For;
            var at = Rect.Empty;
            if (b.IsVisible && b.ActualWidth > 1 && b.ActualHeight > 1)
                try { at = b.TransformToVisual(this).TransformBounds(new Rect(b.RenderSize)); } catch (InvalidOperationException) { }
            if (at == p.At) continue;
            bool same = !at.IsEmpty && !p.At.IsEmpty && at.Size == p.At.Size;
            p.At = at;
            if (at.IsEmpty) { using (p.RenderOpen()) { } p.Hole.Clip = Geometry.Empty; p.Shown = false; continue; }
            p.Offset = new Vector(at.X - Margin_, at.Y - Margin_);
            if (!same)
            {
                double w = at.Width + 2 * Margin_, h = at.Height + 2 * Margin_, r = Math.Min(p.Look.Radius, Math.Min(at.Width, at.Height) / 2);
                using (var dc = p.RenderOpen()) dc.DrawRectangle((Brush)b.FindResource("Solid"), null, new Rect(0, 0, w, h));
                var hole = new RectangleGeometry(new Rect(0, 0, w, h));
                hole.Freeze();
                p.Hole.Clip = hole;
                p.Effect_.Size = new(w, h, Margin_, 1 / Dpi);
                p.Effect_.Shape = new(r, Math.Min(p.Look.Edge, Math.Min(at.Width, at.Height) / 2), p.Look.Bend, p.Look.Clear);
            }
            p.Shown = false; // its place in the picture changed with it
        }
        Moved();
    }

    double Dpi => PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;

    Rect _view;
    Point _from;

    /// <summary>The window moved or the page scrolled: the pieces on screen look through at another part of the picture.</summary>
    public void Moved()
    {
        if (_all.Count == 0 || _pic == null || PresentationSource.FromVisual(this) is not HwndSource { Handle: not 0 } src || Window.GetWindow(this) is not { } win) return;
        var (view, from) = (_view, _from);
        try
        {
            var m = Native.MonitorRect(Native.MonitorFromWindow(src.Handle, Native.MONITOR_DEFAULTTONEAREST));
            _from = PointToScreen(new Point(0, 0));
            double mw = Math.Max(1, m.Right - m.Left), mh = Math.Max(1, m.Bottom - m.Top), k = Dpi;
            var see = win.TransformToVisual(this).TransformBounds(new Rect(0, 0, win.ActualWidth, win.ActualHeight));
            _view = see;
            bool moved = _from != from || see != view;
            foreach (Piece p in _all)
            {
                if (p.At.IsEmpty) continue;
                if (!p.At.IntersectsWith(see)) { p.Shown = false; continue; }
                if (p.Shown && !moved) continue;
                var screen = new Size(mw / k, mh / k);
                if (p.Screen != screen)
                {
                    p.Screen = screen;
                    using var dc = p.Picture.RenderOpen();
                    dc.DrawRectangle(_pic!.Pane, null, new Rect(screen));
                }
                p.Picture.Offset = new Vector((m.Left - _from.X) / k - p.Offset.X, (m.Top - _from.Y) / k - p.Offset.Y);
                // Every piece only as dark (or as light) as what lies behind it right there asks for.
                var (low, high) = _pic!.Range(new Rect(((_from.X - m.Left) / k + p.At.X) / screen.Width, ((_from.Y - m.Top) / k + p.At.Y) / screen.Height, p.At.Width / screen.Width, p.At.Height / screen.Height));
                p.Effect_.TintBy(Glass.TintFor(p.Look.Tint, _text, App.IsDark ? high : low, p.Look.TintBy, _need));
                p.Shown = true;
            }
        }
        catch (InvalidOperationException) { } // between two windows
    }

    /// <summary>The light under the mouse, on the one piece it's over. Null: it left.</summary>
    public void Light(Point? at)
    {
        Piece? on = null;
        if (at is { } q) foreach (Piece p in _all) if (!p.At.IsEmpty && p.At.Contains(q)) { on = p; break; }
        if (_lit != null && _lit != on) _lit.Effect_.Lamp = GlassEffect.Off;
        if (on != null)
        {
            on.Effect_.Mouse = new(at!.Value.X - on.Offset.X, at.Value.Y - on.Offset.Y, 0, 0);
            if (_lit != on) on.Effect_.Lamp = GlassEffect.Off with { Z = on.Look.Near, W = 190 };
        }
        _lit = on;
    }
}

/// <summary>The window's own background: the picture, calm enough to write on, standing still while the window moves over it.</summary>
public sealed class GlassBack : FrameworkElement
{
    GlassPicture? _pic;
    Brush? _tint;

    public GlassBack() { IsHitTestVisible = false; FlowDirection = FlowDirection.LeftToRight; }

    public void Use(GlassPicture? pic, Color tint, double by)
    {
        _pic = pic;
        _tint = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * by), tint.R, tint.G, tint.B));
        _tint.Freeze();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_pic == null || PresentationSource.FromVisual(this) is not HwndSource { Handle: not 0 } src) return;
        var m = Native.MonitorRect(Native.MonitorFromWindow(src.Handle, Native.MONITOR_DEFAULTTONEAREST));
        double k = src.CompositionTarget?.TransformToDevice.M11 ?? 1;
        var at = PointToScreen(new Point(0, 0));
        var all = new Rect((m.Left - at.X) / k, (m.Top - at.Y) / k, Math.Max(1, m.Right - m.Left) / k, Math.Max(1, m.Bottom - m.Top) / k);
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        dc.DrawRectangle(_pic.Brush, null, all);
        dc.DrawRectangle(_tint, null, new Rect(RenderSize));
        dc.Pop();
    }
}
