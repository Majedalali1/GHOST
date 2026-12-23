using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GameHUD;

/// <summary>The panel in liquid glass: what's behind it, which colours become see-through, and the settings for it.</summary>
public partial class ControlPanel
{
    bool _glass;
    GlassPicture? _pic;
    double _backBy;
    int _band = -1;
    static (string Key, WeakReference<GlassPicture> Pic)? _last; // the panel is often opened again soon

    /// <summary>For --glasstest. An empty picture: as if there were none.</summary>
    public static string? TestPicture;
    public int GlassPieces => SideGlass.Count + PageGlass.Count;
    public string? GlassFrom { get; private set; }

    void InitGlass()
    {
        _glass = S.Glass && Glass.Can;
        if (!_glass) return;
        bool dark = App.IsDark;
        SolidColorBrush B(Color c, double a) { var b = new SolidColorBrush(Color.FromArgb((byte)Math.Round(a * 255), c.R, c.G, c.B)); b.Freeze(); return b; }
        LinearGradientBrush G(Point to, params (Color C, double A, double At)[] stops)
        {
            var g = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = to };
            foreach (var (c, a, at) in stops) g.GradientStops.Add(new(Color.FromArgb((byte)Math.Round(a * 255), c.R, c.G, c.B), at));
            g.Freeze();
            return g;
        }
        Color white = Colors.White, text = App.Shade("Text"), a1 = App.Shade("Accent2"), a2 = App.Shade("Accent"), a3 = App.Shade("Accent3");
        var r = Resources;
        // The faint text is a little stronger on glass: the more it stands out, the clearer the glass may be.
        r["Dim"] = B(GlassDim, 1);
        r["Card"] = Brushes.Transparent; r["CardRim"] = Brushes.Transparent; r["NavBar"] = Brushes.Transparent;
        r["Card2"] = dark ? B(white, .10) : B(white, .52);
        r["Hover"] = dark ? B(white, .19) : B(text, .13);
        r["Stroke"] = dark ? B(white, .15) : B(text, .16);
        r["Edge"] = dark ? B(white, .38) : B(text, .42);
        r["PickFill"] = dark ? G(new(0, 1), (white, .24, 0), (white, .11, 1)) : G(new(0, 1), (white, .85, 0), (white, .55, 1));
        r["BtnRim"] = dark ? G(new(1, 1), (white, .62, 0), (white, .10, .45), (white, .30, 1)) : G(new(1, 1), (white, 1, 0), (text, .10, .5), (white, .8, 1));
        // The liquid of the icon. It keeps the colour the text on it was picked for.
        r["MainFill"] = G(new(0, 1), (App.Mix(a2, a1, dark ? .8 : .25), 1, 0), (a2, 1, .55), (App.Mix(a2, a3, dark ? .35 : .5), 1, 1));
        r["RoundCard"] = new CornerRadius(20); r["RoundBtn"] = new CornerRadius(15); r["RoundGroup"] = new CornerRadius(15); r["RoundSeg"] = new CornerRadius(14);

        SideBar.Background = Brushes.Transparent;
        SideBar.BorderThickness = new(0);
        SideBar.Margin = new(12, 4, 0, 12);
        Glass.SetKind(SideBar, "nav");
        ((Grid)SideBar.Parent).ColumnDefinitions[0].Width = new GridLength(228);

        LocationChanged += (_, _) => GlassMoved();
        SizeChanged += (_, _) => GlassMoved();
        PageScroll.ScrollChanged += (_, _) => PageGlass.Moved();
        MouseMove += (_, e) => GlassLight(e);
        MouseLeave += (_, _) => { SideGlass.Light(null); PageGlass.Light(null); };
    }

    static Color GlassDim => App.Mix(App.Shade("Dim"), App.Shade("Text"), .3);

    void GlassLight(MouseEventArgs e)
    {
        bool side = SideBar.IsMouseOver;
        SideGlass.Light(side ? e.GetPosition(SideGlass) : null);
        PageGlass.Light(!side && PageScroll.IsMouseOver ? e.GetPosition(PageGlass) : null);
    }

    void GlassMoved()
    {
        if (_pic == null) return;
        BackGlass.InvalidateVisual();
        SideGlass.Moved();
        PageGlass.Moved();
        int band = Band();
        if (band != _band) { _band = band; PaintCaption(); }
    }

    /// <summary>Which strip of the picture the title bar lies on.</summary>
    int Band()
    {
        var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (h == 0 || !Native.GetWindowRect(h, out var w)) return 0;
        var m = Native.MonitorRect(Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST));
        return Math.Clamp((w.Top + 16 - m.Top) * 16 / Math.Max(1, m.Bottom - m.Top), 0, 15);
    }

    Color CaptionColor() => _pic is { Bands.Length: 16 } p ? App.Mix(p.Bands[Band()], App.Shade("Bg"), _backBy) : App.Shade("Bg");

    /// <summary>
    /// How strongly the glass has to be tinted so that the faint text still reads on the brightest (or, on the light look,
    /// the darkest) part of the picture. The user's own wish counts as long as that holds.
    /// </summary>
    static double TintBy(Color tint, double wish, GlassPicture p)
    {
        var text = GlassDim;
        double dim = GlassPicture.Lum(text.R, text.G, text.B), worst = App.IsDark ? p.High : p.Low;
        // Mixed as the screen mixes: on the coded values, not on light.
        double v = worst <= 0.0031308 ? worst * 12.92 : 1.055 * Math.Pow(worst, 1 / 2.4) - 0.055;
        for (double a = wish; a < .92; a += .02)
        {
            double M(byte t) => (v * (1 - a) + t / 255.0 * a) * 255;
            double bg = GlassPicture.Lum(M(tint.R), M(tint.G), M(tint.B));
            if ((Math.Max(dim, bg) + .05) / (Math.Min(dim, bg) + .05) >= (App.IsDark ? 5.4 : 4.8)) return a;
        }
        return .92;
    }

    async Task LoadGlass()
    {
        if (!_glass) return;
        try
        {
            var m = Native.MonitorRect(Native.MonitorFromWindow(new System.Windows.Interop.WindowInteropHelper(this).Handle, Native.MONITOR_DEFAULTTONEAREST));
            double aspect = Math.Max(1, m.Width) / (double)Math.Max(1, m.Bottom - m.Top);
            string? file = TestPicture ?? await _host.Walls.Still() ?? GlassPicture.WindowsWallpaper();
            if (file == "") file = null;
            GlassFrom = file;
            string key = file == null ? $"{App.Hex("Bg")}{App.Hex("Accent")}{App.Hex("Accent3")}|{aspect:0.000}" : $"{file}|{File.GetLastWriteTimeUtc(file).Ticks}|{App.Hex("Accent")}{App.IsDark}|{aspect:0.000}";
            var hue = App.Mix(Colors.White, App.Shade("Accent"), App.IsDark ? .24 : .09); // so that it belongs to the theme
            if (_last is not { } l || l.Key != key || !l.Pic.TryGetTarget(out var pic))
            {
                pic = file == null ? null : await Task.Run(() => GlassPicture.FromFile(file, aspect, hue));
                pic ??= GlassPicture.Painted(App.Shade("Bg"), App.Shade("Accent"), App.Shade("Accent3"), aspect);
                _last = (key, new(pic));
            }
            if (!IsLoaded) return;
            _pic = pic;
            UseGlass();
        }
        catch (Exception ex) { App.Note(ex); }
    }

    void UseGlass()
    {
        if (_pic is not { } p) return;
        bool dark = App.IsDark;
        double wish = .78 - .5 * S.GlassClear;
        Color bg = App.Shade("Bg"), card = App.Shade("Card"), side = App.Shade("Side");
        _backBy = TintBy(bg, wish, p);
        var looks = new Dictionary<string, GlassLook>
        {
            ["card"] = new(20, 17, 28, card, TintBy(card, wish, p), dark ? .42 : .55, dark ? .50 : .9, .12, dark ? .35 : .20, 1.15),
            ["nav"] = new(24, 24, 42, side, TintBy(side, wish, p), dark ? .55 : .5, dark ? .62 : .9, .16, dark ? .5 : .28, 1.15),
        };
        BackGlass.Use(p, bg, _backBy);
        SideGlass.Use(p, looks);
        PageGlass.Use(p, looks);
        _band = Band();
        PaintCaption();
    }

    void BuildGlass()
    {
        GlassBody.Children.Clear();
        var on = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = S.Glass, IsEnabled = Glass.Can };
        var what = new StackPanel();
        what.Children.Add(new TextBlock { Text = Tr("واجهة زجاجية"), FontWeight = FontWeights.SemiBold });
        what.Children.Add(Dim(Glass.Can ? Tr("خلفية سطح مكتبك بتبين من ورا البرنامج، وحوافه بتكسر الضو متل الزجاج. بتشتغل بس وهالنافذة مفتوحة.") : Tr("كرت الشاشة هون ما بيرسم الزجاج، فالشكل العادي شغّال.")));
        on.Content = what;
        on.Click += (_, _) => { S.Glass = on.IsChecked == true; S.Save(); _host.ReopenPanel(); };
        GlassBody.Children.Add(on);
        if (!_glass) return;
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0), MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left };
        var name = new TextBlock { Text = Tr("صفاء الزجاج"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        DockPanel.SetDock(name, Dock.Left);
        row.Children.Add(name);
        var clear = new Slider { Minimum = 0, Maximum = 1, Value = S.GlassClear, Width = 240 };
        clear.ValueChanged += (_, e) => { S.GlassClear = e.NewValue; UseGlass(); };
        clear.PreviewMouseUp += (_, _) => S.Save();
        clear.LostKeyboardFocus += (_, _) => S.Save();
        row.Children.Add(clear);
        GlassBody.Children.Add(row);
        GlassBody.Children.Add(Dim(Tr("إذا خلفيتك فاتحة، البرنامج بيغمّق الزجاج لحاله لتضل الكتابة واضحة.")));
    }
}
