using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GameHUD;

/// <summary>The graphics card page: live readings, three profiles (power, clocks, max clock, fans) and the fan curve editor.</summary>
public partial class ControlPanel
{
    readonly List<TextBlock> _gpuTiles = new();
    WrapPanel? _gpuNow;
    TextBlock? _gpuResult;
    Border? _gpuWarnCard;
    TextBlock? _gpuWarn;
    Canvas? _curve;
    Line? _curveNow;
    int _dragPoint = -1;
    string _gpuReport = "";

    const double CW = 520, CH = 170, CL = 40, CB = 24, CT = 18;

    GpuProfile GP => S.GpuProfiles[Math.Clamp(S.GpuSelected, 0, S.GpuProfiles.Count - 1)];

    static bool IsAdmin()
    {
        try { using var id = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
        catch { return false; }
    }

    void BuildGpu()
    {
        GpuPage.Children.Clear();
        _gpuTiles.Clear();
        _curve = null; _curveNow = null;
        var g = _host.Gpu;
        if (!g.Available)
        {
            GpuPage.Children.Add(Card(new TextBlock { Text = g.Error ?? "مو متاح على هالجهاز", TextWrapping = TextWrapping.Wrap }));
            return;
        }
        bool was = _loading;
        _loading = true;

        // Warnings (another tuning app, no admin rights)
        _gpuWarn = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = OverlayWindow.B("#FBBF24") };
        _gpuWarnCard = Card(_gpuWarn);
        _gpuWarnCard.BorderBrush = OverlayWindow.B("#66FBBF24");
        GpuPage.Children.Add(_gpuWarnCard);

        // Live readings
        var live = new StackPanel();
        live.Children.Add(H2(g.Name));
        var tiles = new UniformGrid { Columns = 5 };
        foreach (var label in new[] { "تردد الكرت", "تردد الذاكرة", "الاستهلاك", "الحرارة", "المراوح" })
        {
            var val = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Right };
            var box = new StackPanel();
            box.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("DimText") });
            box.Children.Add(val);
            tiles.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8, 12, 10), Margin = new Thickness(0, 0, 8, 0), Child = box });
            _gpuTiles.Add(val);
        }
        live.Children.Add(tiles);
        var nowRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var nowLabel = new TextBlock { Text = "على الكرت هلق:", Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 3, 8, 0) };
        DockPanel.SetDock(nowLabel, Dock.Left);
        nowRow.Children.Add(nowLabel);
        _gpuNow = new WrapPanel();
        nowRow.Children.Add(_gpuNow);
        live.Children.Add(nowRow);
        GpuPage.Children.Add(Card(live));

        // Profiles
        var prof = new StackPanel();
        prof.Children.Add(H2("البروفايلات"));
        var segs = new UniformGrid { Columns = 3, Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
        for (int i = 0; i < S.GpuProfiles.Count; i++)
        {
            int idx = i;
            string name = S.GpuProfiles[i].Name + (S.GpuActive == i ? "  ●" : "");
            var rb = SegButton(name, "gprof", S.GpuSelected == i, () => { S.GpuSelected = idx; S.Save(); BuildGpu(); });
            segs.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = new CornerRadius(8), Margin = new Thickness(2), Child = rb });
        }
        prof.Children.Add(segs);
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var apply = new Button { Style = (Style)FindResource("Primary"), Content = $"طبّق «{GP.Name}» على الكرت", Padding = new Thickness(14, 7, 14, 7) };
        apply.Click += (_, _) => { _gpuReport = _host.ApplyGpu(S.GpuSelected); BuildGpu(); };
        var reset = new Button { Style = (Style)FindResource("Btn"), Content = "رجّع الكرت للأصلي", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 7, 14, 7) };
        reset.Click += (_, _) => { _gpuReport = _host.ResetGpu(); BuildGpu(); };
        btns.Children.Add(apply); btns.Children.Add(reset);
        prof.Children.Add(btns);
        prof.Children.Add(new TextBlock
        {
            Text = S.GpuActive >= 0 ? $"المطبّق هلق: «{S.GpuProfiles[S.GpuActive].Name}»" : "المطبّق هلق: إعدادات الكرت الأصلية",
            Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 10, 0, 0),
        });
        _gpuResult = new TextBlock { Text = _gpuReport, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = _gpuReport == "" ? Visibility.Collapsed : Visibility.Visible };
        prof.Children.Add(_gpuResult);
        GpuPage.Children.Add(Card(prof));

        // Editor
        var p = GP;
        var ed = new StackPanel();
        ed.Children.Add(H2($"إعدادات «{p.Name}»"));
        ed.Children.Add(new TextBlock { Text = "التعديل هون بينحفظ بالبروفايل، وما بيوصل للكرت إلا لما تضغط «طبّق».", Style = (Style)FindResource("DimText"), Margin = new Thickness(0, -4, 0, 12) });
        var grid = new UniformGrid { Columns = 2 };
        if (g.PowerDefaultW > 0)
        {
            int minPct = (int)Math.Ceiling(g.PowerMinW * 100.0 / g.PowerDefaultW), maxPct = (int)Math.Floor(g.PowerMaxW * 100.0 / g.PowerDefaultW);
            grid.Children.Add(GpuSlider("حد الاستهلاك", minPct, Math.Max(minPct + 1, maxPct), 1, Math.Clamp(p.PowerPct, minPct, maxPct),
                v => $"{v:0}%  ({g.PowerDefaultW * v / 100:0} W)", v => p.PowerPct = (int)v,
                "أقل = حرارة وصوت أقل، مع نزول بسيط بالفريمات"));
        }
        if (g.CoreMax > g.CoreMin)
            grid.Children.Add(GpuSlider("تردد الكرت", Math.Max(g.CoreMin, -500), Math.Min(g.CoreMax, 500), 5, p.CoreOffset,
                v => GpuTuner.Signed((int)v) + " MHz", v => p.CoreOffset = (int)v, "زيد 15–30 كل مرة وجرّب لعبة ربع ساعة"));
        if (g.MemMax > g.MemMin)
            grid.Children.Add(GpuSlider("تردد الذاكرة", Math.Max(g.MemMin, -1000), Math.Min(g.MemMax, 3000), 50, p.MemOffset,
                v => GpuTuner.Signed((int)v) + " MHz", v => p.MemOffset = (int)v, "زيد 100–200 كل مرة؛ إذا نزلت الفريمات، رجّع"));
        if (g.MaxCoreClock > 1300)
            grid.Children.Add(GpuSlider("أقصى تردد للكرت", 1200, g.MaxCoreClock, 15, p.MaxClock == 0 ? g.MaxCoreClock : p.MaxClock,
                v => v >= g.MaxCoreClock - 1 ? "بلا حد" : $"{v:0} MHz", v => p.MaxClock = v >= g.MaxCoreClock - 1 ? 0 : (int)v,
                "تحديده بيخلّي الكرت يشتغل على فولت أقل: أبرد وأهدى"));
        ed.Children.Add(grid);

        // Fans
        ed.Children.Add(H2("المراوح", 16));
        var fanSegs = new UniformGrid { Columns = 3, Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (id, name) in new[] { ("Auto", "تلقائي (الكرت)"), ("Fixed", "سرعة ثابتة"), ("Curve", "منحنى") })
        {
            var mode = id;
            var rb = SegButton(name, "gfan", p.FanMode == mode, () => { p.FanMode = mode; S.Save(); BuildGpu(); });
            fanSegs.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = new CornerRadius(8), Margin = new Thickness(2), Child = rb });
        }
        ed.Children.Add(fanSegs);
        if (g.Fans == 0)
            ed.Children.Add(new TextBlock { Text = "هالكرت ما بيسمح بالتحكم بالمراوح من التعريف.", Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 8, 0, 0) });
        else if (p.FanMode == "Fixed")
        {
            var fixedBox = GpuSlider("سرعة المراوح", g.FanMin, g.FanMax, 1, Math.Clamp(p.FanFixed, (int)g.FanMin, (int)g.FanMax), v => $"{v:0}%", v => p.FanFixed = (int)v, null);
            fixedBox.Margin = new Thickness(0, 12, 0, 0);
            fixedBox.Width = 300; fixedBox.HorizontalAlignment = HorizontalAlignment.Left;
            ed.Children.Add(fixedBox);
        }
        else if (p.FanMode == "Curve")
        {
            ed.Children.Add(new TextBlock
            {
                Text = $"اسحب النقاط لفوق ولتحت. تحت {g.FanMin}% (أقل سرعة للمراوح) والحرارة تحت 50° بترجع المراوح للكرت، وهو بيوقّفها إذا كان بارد.",
                Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 6),
            });
            ed.Children.Add(CurveEditor(p, g));
        }
        GpuPage.Children.Add(Card(ed));

        // Automatic
        var auto = new StackPanel();
        auto.Children.Add(H2("تلقائي"));
        var atStart = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = S.GpuApplyAtStart, Content = "رجّع البروفايل المطبّق كل ما يشتغل الجهاز" };
        atStart.Click += (_, _) => { S.GpuApplyAtStart = atStart.IsChecked == true; S.Save(); };
        auto.Children.Add(atStart);
        auto.Children.Add(new TextBlock { Text = "وقت اللعب حوّل لـ:", Margin = new Thickness(0, 12, 0, 6) });
        var gameSegs = new UniformGrid { Columns = 4, Width = 520, HorizontalAlignment = HorizontalAlignment.Left };
        for (int i = -1; i < S.GpuProfiles.Count; i++)
        {
            int idx = i;
            var rb = SegButton(i < 0 ? "ما في" : S.GpuProfiles[i].Name, "ggame", S.GpuGameProfile == i, () => { S.GpuGameProfile = idx; S.Save(); });
            gameSegs.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = new CornerRadius(8), Margin = new Thickness(2), Child = rb });
        }
        auto.Children.Add(gameSegs);
        auto.Children.Add(new TextBlock
        {
            Text = "حماية: إذا علّق الجهاز أو انطفى خلال 3 دقايق من تطبيق أوفركلوك، بالإقلاع الجاي ما منطبّق شي ومنوقّف التطبيق التلقائي.",
            Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0),
        });
        GpuPage.Children.Add(Card(auto));

        _loading = was;
        UpdateGpuLive();
    }

    void UpdateGpuLive()
    {
        var g = _host.Gpu;
        if (!g.Available || _gpuTiles.Count < 5) return;
        var warn = new List<string>();
        if (GpuTuner.AfterburnerRunning())
            warn.Add("⚠ MSI Afterburner شغّال، وهو كمان بيتحكم بالكرت والمراوح. سكّره (ومن إعداداته شيل تشغيله مع ويندوز) قبل ما تطبّق من هون، وإلا رح يتعاركوا.");
        if (!IsAdmin())
            warn.Add("⚠ البرنامج مو شغّال كأدمن، فما بيقدر يغيّر شي بالكرت (بيقرأ بس).");
        if (_gpuWarn != null && _gpuWarnCard != null)
        {
            _gpuWarn.Text = string.Join("\n", warn);
            _gpuWarnCard.Visibility = warn.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        var st = g.Read();
        if (st == null) return;
        _gpuTiles[0].Text = $"{st.CoreClock} MHz";
        _gpuTiles[1].Text = $"{st.MemClock} MHz";
        _gpuTiles[2].Text = $"{st.PowerDrawW} / {st.PowerLimitW} W";
        _gpuTiles[3].Text = $"{st.Temp}°C";
        _gpuTiles[4].Text = st.Fans.Length == 0 ? "—" : string.Join(" · ", st.Fans.Select(f => f + "%"));
        if (_gpuNow != null)
        {
            _gpuNow.Children.Clear();
            void Chip(string label, string value, bool ltr = true)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 0, 6, 0) });
                sp.Children.Add(new TextBlock { Text = value, FlowDirection = ltr ? FlowDirection.LeftToRight : FlowDirection.RightToLeft });
                _gpuNow.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(0, 0, 6, 6), Child = sp });
            }
            Chip("تردد الكرت", GpuTuner.Signed(st.CoreOffset) + " MHz");
            Chip("الذاكرة", GpuTuner.Signed(st.MemOffset) + " MHz");
            Chip("حد الاستهلاك", $"{st.PowerLimitW} W" + (st.PowerLimitW != g.PowerDefaultW ? $" / {g.PowerDefaultW}" : ""));
            Chip("المراوح", g.CurveProfile != null ? "منحنى GameHUD" : st.FansManual ? "يدوي (برنامج تاني)" : "تلقائي", ltr: false);
        }
        if (_curveNow != null)
        {
            double x = CL + CW * Math.Clamp((st.Temp - 30) / 60.0, 0, 1);
            _curveNow.X1 = _curveNow.X2 = x;
            _curveNow.Visibility = Visibility.Visible;
            _curveNow.ToolTip = $"الحرارة هلق {st.Temp}°";
        }
    }

    // ---------- fan curve ----------

    FrameworkElement CurveEditor(GpuProfile p, GpuTuner g)
    {
        var c = new Canvas { Width = CL + CW + 16, Height = CT + CH + CB, FlowDirection = FlowDirection.LeftToRight, Background = Brushes.Transparent, ClipToBounds = false };
        _curve = c;
        var dim = (Brush)FindResource("Dim");
        var stroke = (Brush)FindResource("Stroke");
        double Y(double pct) => CT + CH * (1 - pct / 100);
        double X(int i) => CL + CW * i / (GpuProfile.CurveTemps.Length - 1);

        // Below the fans' lowest speed
        var low = new Rectangle { Width = CW, Height = CH * g.FanMin / 100.0, Fill = new SolidColorBrush(Color.FromArgb(0x18, 0xFB, 0xBF, 0x24)) };
        Canvas.SetLeft(low, CL); Canvas.SetTop(low, Y(g.FanMin));
        c.Children.Add(low);
        foreach (var pct in new[] { 0, 25, 50, 75, 100 })
        {
            c.Children.Add(new Line { X1 = CL, X2 = CL + CW, Y1 = Y(pct), Y2 = Y(pct), Stroke = stroke, StrokeThickness = 1 });
            var t = new TextBlock { Text = pct + "%", Foreground = dim, FontSize = 11 };
            Canvas.SetLeft(t, 0); Canvas.SetTop(t, Y(pct) - 8);
            c.Children.Add(t);
        }
        for (int i = 0; i < GpuProfile.CurveTemps.Length; i++)
        {
            var t = new TextBlock { Text = GpuProfile.CurveTemps[i] + "°", Foreground = dim, FontSize = 11 };
            Canvas.SetLeft(t, X(i) - 9); Canvas.SetTop(t, CT + CH + 5);
            c.Children.Add(t);
        }
        _curveNow = new Line { Y1 = CT, Y2 = CT + CH, Stroke = (Brush)FindResource("Accent2"), StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 3 }, Visibility = Visibility.Collapsed };
        c.Children.Add(_curveNow);

        var accent = (Brush)FindResource("Accent");
        var line = new Polyline { Stroke = accent, StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round };
        c.Children.Add(line);
        var dots = new List<Ellipse>();
        var labels = new List<TextBlock>();
        void Redraw()
        {
            var pts = new PointCollection();
            for (int i = 0; i < p.Curve.Count; i++)
            {
                pts.Add(new Point(X(i), Y(p.Curve[i])));
                Canvas.SetLeft(dots[i], X(i) - 7); Canvas.SetTop(dots[i], Y(p.Curve[i]) - 7);
                labels[i].Text = p.Curve[i] + "%";
                Canvas.SetLeft(labels[i], X(i) - 12); Canvas.SetTop(labels[i], Y(p.Curve[i]) - 24);
            }
            line.Points = pts;
        }
        for (int i = 0; i < p.Curve.Count; i++)
        {
            var dot = new Ellipse { Width = 14, Height = 14, Fill = accent, Stroke = Brushes.White, StrokeThickness = 2, Cursor = Cursors.SizeNS };
            int idx = i;
            dot.MouseLeftButtonDown += (_, e) => { _dragPoint = idx; c.CaptureMouse(); e.Handled = true; };
            var lab = new TextBlock { FontSize = 11, Foreground = (Brush)FindResource("Text"), IsHitTestVisible = false };
            dots.Add(dot); labels.Add(lab);
            c.Children.Add(dot); c.Children.Add(lab);
        }
        c.MouseMove += (_, e) =>
        {
            if (_dragPoint < 0) return;
            double pct = Math.Round((1 - (e.GetPosition(c).Y - CT) / CH) * 100);
            int i = _dragPoint;
            // A fan curve only goes up: keep each point between its neighbours.
            double lo = i > 0 ? p.Curve[i - 1] : 0, hi = i < p.Curve.Count - 1 ? p.Curve[i + 1] : 100;
            p.Curve[i] = (int)Math.Clamp(pct, lo, hi);
            Redraw();
        };
        c.MouseLeftButtonUp += (_, _) =>
        {
            if (_dragPoint < 0) return;
            _dragPoint = -1;
            c.ReleaseMouseCapture();
            S.Save();
        };
        c.LostMouseCapture += (_, _) => _dragPoint = -1;
        Redraw();
        return new Border { Child = c, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
    }

    // ---------- small builders ----------

    Border Card(UIElement child) => new() { Style = (Style)FindResource("CardBox"), Child = child };

    TextBlock H2(string text, double top = 0) => new() { Text = text, Style = (Style)FindResource("H2"), Margin = new Thickness(0, top, 0, 10) };

    FrameworkElement GpuSlider(string label, double min, double max, double step, double value, Func<double, string> fmt, Action<double> set, string? hint)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 28, 14) };
        var d = new DockPanel();
        var val = new TextBlock { Text = fmt(value), Foreground = (Brush)FindResource("Text"), FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight };
        DockPanel.SetDock(val, Dock.Right);
        d.Children.Add(val);
        d.Children.Add(new TextBlock { Text = label });
        p.Children.Add(d);
        var s = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step * 5, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 6, 0, 0) };
        s.ValueChanged += (_, e) =>
        {
            val.Text = fmt(e.NewValue);
            if (_loading) return;
            set(e.NewValue);
        };
        s.PreviewMouseLeftButtonUp += (_, _) => S.Save();
        s.LostKeyboardFocus += (_, _) => S.Save();
        p.Children.Add(s);
        if (hint != null) p.Children.Add(new TextBlock { Text = hint, Style = (Style)FindResource("DimText"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        return p;
    }
}
