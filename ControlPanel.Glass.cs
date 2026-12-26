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
    GlassBehind? _behind;
    double _backBy;
    Color _caption;
    static (string Key, WeakReference<GlassPicture> Pic)? _last; // the panel is often opened again soon

    /// <summary>For --glasstest. An empty picture: as if there were none.</summary>
    public static string? TestPicture;
    public int GlassPieces => SideGlass.Count + PageGlass.Count;
    internal GlassBehind? Behind => _behind;
    internal GlassPicture? GlassNow => _pic;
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
        r["Card2"] = dark ? B(white, .075) : B(white, .52);
        r["Hover"] = dark ? B(white, .15) : B(text, .13);
        r["Stroke"] = dark ? B(white, .15) : B(text, .16);
        r["Edge"] = dark ? B(white, .38) : B(text, .42);
        r["PickFill"] = dark ? G(new(0, 1), (white, .24, 0), (white, .11, 1)) : G(new(0, 1), (white, .85, 0), (white, .55, 1));
        r["BtnRim"] = dark ? G(new(1, 1), (white, .26, 0), (white, .08, .45), (white, .15, 1)) : G(new(1, 1), (white, 1, 0), (text, .10, .5), (white, .8, 1));
        r["Bar"] = dark ? B(white, .23) : B(text, .20);
        // The liquid of the icon. It keeps the colour the text on it was picked for.
        r["MainFill"] = G(new(0, 1), (App.Mix(a2, a1, dark ? .8 : .25), 1, 0), (a2, 1, .55), (App.Mix(a2, a3, dark ? .35 : .5), 1, 1));
        r["RoundCard"] = new CornerRadius(CardRound); r["RoundBtn"] = new CornerRadius(15); r["RoundGroup"] = new CornerRadius(15); r["RoundSeg"] = new CornerRadius(14);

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
        Activated += (_, _) => _behind?.Wake();
        Closed += (_, _) => { _behind?.Dispose(); _behind = null; };
        r["MenuFill"] = Brushes.Transparent; r["MenuRim"] = Brushes.Transparent; r["RoundMenu"] = new CornerRadius(MenuRound);
        SearchPopup.Opened += (_, _) => Frost(SearchGlass);
        ColorPopup.Opened += (_, _) => Frost(ColorGlass);
    }

    // ---------- menus and what else opens over the panel ----------

    const double MenuRound = 21;

    void Frost(GlassLayer over) { if (_glass && _pic != null) over.Use(_pic, Looks(), GlassDim, App.IsDark ? 5 : 4.8); }

    /// <summary>A menu that looks like the rest of the panel: a piece of its glass, or a plain card when it isn't glass.</summary>
    ContextMenu NewMenu()
    {
        var menu = new ContextMenu { FlowDirection = Dir };
        if (!_glass) return menu;
        // It opens in a window of its own and doesn't find the panel's see-through colours by itself.
        foreach (var k in new[] { "Dim", "Hover", "Stroke", "Edge", "RoundBtn", "MenuFill", "MenuRim", "RoundMenu" }) menu.Resources[k] = Resources[k];
        menu.Loaded += (_, _) => { if (menu.Template.FindName("Pane", menu) is GlassLayer pane) Frost(pane); };
        return menu;
    }

    const double CardRound = 22;
    internal static Color GlassDim => App.Mix(App.Shade("Dim"), App.Shade("Text"), App.IsDark ? .4 : .3);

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
        FollowCaption();
    }

    /// <summary>The title bar in the colour of what lies behind it.</summary>
    Color CaptionColor()
    {
        var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (_pic == null || h == 0 || !Native.GetWindowRect(h, out var w)) return App.Shade("Bg");
        var m = Native.MonitorRect(Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST));
        double mw = Math.Max(1, m.Width), mh = Math.Max(1, m.Height);
        return App.Mix(_pic.Average(new Rect((w.Left - m.Left) / mw, (w.Top - m.Top) / mh, Math.Max(1, w.Width) / mw, 40 / mh)), App.Shade("Bg"), _backBy);
    }

    void FollowCaption()
    {
        var c = CaptionColor();
        if (Math.Abs(c.R - _caption.R) + Math.Abs(c.G - _caption.G) + Math.Abs(c.B - _caption.B) > 4) PaintCaption();
    }

    /// <summary>The slider: up to its usual place the tint goes away, beyond it the pane gets sharper too.</summary>
    const double Usual = .6;
    double PaneSharp => GlassPicture.Sharp + Math.Max(0, S.GlassClear - Usual) * .8;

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
            bool dark = App.IsDark;
            double sharp = PaneSharp;
            string key = (file == null ? $"{App.Hex("Bg")}{App.Hex("Accent")}{App.Hex("Accent3")}" : $"{file}|{File.GetLastWriteTimeUtc(file).Ticks}") + $"|{dark}|{aspect:0.000}|{sharp:0.00}";
            if (_last is not { } l || l.Key != key || !l.Pic.TryGetTarget(out var pic))
            {
                pic = file == null ? null : await Task.Run(() => GlassPicture.FromFile(file, aspect, dark, sharp));
                pic ??= GlassPicture.Painted(App.Shade("Bg"), App.Shade("Accent"), App.Shade("Accent3"), aspect, dark, sharp);
                _last = (key, new(pic));
            }
            if (!IsLoaded) return;
            _pic = pic;
            UseGlass();
            SeeBehind();
        }
        catch (Exception ex) { App.Note(ex); }
    }

    /// <summary>The windows behind the panel colour the glass too, unless that's switched off.</summary>
    void SeeBehind()
    {
        if (_pic is not { } p) return;
        if (S.GlassWindows && GlassBehind.Can)
        {
            _behind ??= new(new System.Windows.Interop.WindowInteropHelper(this).Handle, Dispatcher, l =>
            {
                if (_pic != l.Of || !IsLoaded) return;
                l.Of.Show(l);
                TintBack();
                SideGlass.Relight();
                PageGlass.Relight();
                FollowCaption();
            }) { Game = _host.GameRunning };
            _behind.Use(p);
            return;
        }
        _behind?.Dispose();
        _behind = null;
        Array.Clear(p.Over);
        var none = p.NewLayer();
        p.Fill(none);
        p.Show(none);
        UseGlass();
    }

    double Less => Math.Max(0, Usual - S.GlassClear) * 1.1; // how much more tint than usual the user wants

    void TintBack()
    {
        var (low, high) = _pic!.Range(new Rect(0, 0, 1, 1));
        double by = Glass.TintFor(App.Shade("Bg"), GlassDim, App.IsDark ? high : low, Less, 4.6);
        if (Math.Abs(by - _backBy) < .004) return;
        _backBy = by;
        BackGlass.Use(_pic, App.Shade("Bg"), by);
    }

    /// <summary>Clear glass: hardly any tint, an edge that bends what's behind it, and light only where the mouse is.</summary>
    Dictionary<string, GlassLook> Looks()
    {
        bool dark = App.IsDark;
        double less = Less;
        Color bg = App.Shade("Bg"), card = App.Shade("Card"), side = App.Shade("Side");
        return new()
        {
            ["card"] = dark ? new(CardRound, 22, 46, bg, .02 + less, .90, .62, .05, .34, 1.2, 3.4) : new(CardRound, 20, 40, card, .10 + less, .84, .90, .10, .20, 1.2, .9),
            ["nav"] = dark ? new(26, 26, 54, bg, .04 + less, .88, .62, .05, .40, 1.2, 3.4) : new(26, 26, 50, side, .12 + less, .80, .90, .12, .28, 1.2, .9),
            // It lies on top of the others: a deeper shadow, a brighter edge.
            ["menu"] = dark ? new(MenuRound, 18, 40, bg, .16 + less, .86, .85, .07, .62, 1.2, 3.4) : new(MenuRound, 18, 36, card, .22 + less, .80, 1, .10, .34, 1.2, .9),
        };
    }

    void UseGlass()
    {
        if (_pic is not { } p) return;
        var looks = Looks();
        double need = App.IsDark ? 5 : 4.8;
        _backBy = -1;
        TintBack();
        SideGlass.Use(p, looks, GlassDim, need);
        PageGlass.Use(p, looks, GlassDim, need);
        PaintCaption();
    }

    void BuildGlass()
    {
        GlassBody.Children.Clear();
        var on = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = S.Glass, IsEnabled = Glass.Can };
        var what = new StackPanel();
        what.Children.Add(new TextBlock { Text = Tr("واجهة زجاجية"), FontWeight = FontWeights.SemiBold });
        what.Children.Add(Dim(Glass.Can ? Tr("يلي ورا البرنامج بيبين منه، وحوافه بتكسر الضو متل الزجاج. بتشتغل بس وهالنافذة مفتوحة.") : Tr("كرت الشاشة هون ما بيرسم الزجاج، فالشكل العادي شغّال.")));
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
        clear.PreviewMouseUp += (_, _) => { S.Save(); _ = LoadGlass(); };
        clear.LostKeyboardFocus += (_, _) => { S.Save(); _ = LoadGlass(); };
        row.Children.Add(clear);
        GlassBody.Children.Add(row);
        GlassBody.Children.Add(Dim(Tr("إذا خلفيتك فاتحة، البرنامج بيغمّق الزجاج لحاله لتضل الكتابة واضحة.")));
        if (!GlassBehind.Can) return;
        var windows = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = S.GlassWindows, Margin = new Thickness(0, 12, 0, 0) };
        var why = new StackPanel();
        why.Children.Add(new TextBlock { Text = Tr("ياخد لون النوافذ يلي وراه"), FontWeight = FontWeights.SemiBold });
        why.Children.Add(Dim(Tr("ألوانها بس، والكتابة يلي فيها ما بتنقرا. ما بينحفظ ولا بينبعت منها شي. وإذا في لعبة شغّالة بيشوف مرة وحدة لما تفتح البرنامج وبيوقف، كرمال الأداء.")));
        windows.Content = why;
        windows.Click += (_, _) => { S.GlassWindows = windows.IsChecked == true; S.Save(); SeeBehind(); };
        GlassBody.Children.Add(windows);
    }
}
