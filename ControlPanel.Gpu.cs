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
    Line? _curveNow;
    string _gpuReport = "";
    TextBlock? _stressText;
    Button? _stressBtn;
    ProgressBar? _stressBar;
    int _stressMinutes = 5;
    bool _stressCpu, _stressHeavy;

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
        _curveNow = null;
        var g = _host.Gpu;
        if (!g.Available)
        {
            GpuPage.Children.Add(Card(new TextBlock { Text = g.Error ?? Tr("مو متاح على هالجهاز"), TextWrapping = TextWrapping.Wrap }));
            return;
        }
        bool was = _loading;
        _loading = true;

        // Warnings (another tuning app, no admin rights)
        _gpuWarn = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Warn") };
        _gpuWarnCard = Card(_gpuWarn);
        _gpuWarnCard.BorderBrush = OverlayWindow.B("#66FBBF24");
        GpuPage.Children.Add(_gpuWarnCard);

        // Live readings
        var live = new StackPanel();
        live.Children.Add(H2(g.Name));
        var tiles = new UniformGrid { Columns = 5 };
        foreach (var label in new[] { Tr("تردد الكرت"), Tr("تردد الذاكرة"), Tr("الاستهلاك"), Tr("الحرارة"), Tr("المراوح") })
        {
            var val = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = NumSide };
            var box = new StackPanel();
            box.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("DimText") });
            box.Children.Add(val);
            tiles.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8, 12, 10), Margin = new Thickness(0, 0, 8, 0), Child = box });
            _gpuTiles.Add(val);
        }
        live.Children.Add(tiles);
        var nowRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var nowLabel = new TextBlock { Text = Tr("على الكرت هلق:"), Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 3, 8, 0) };
        DockPanel.SetDock(nowLabel, Dock.Left);
        nowRow.Children.Add(nowLabel);
        _gpuNow = new WrapPanel();
        nowRow.Children.Add(_gpuNow);
        live.Children.Add(nowRow);
        GpuPage.Children.Add(Card(live));

        // Profiles
        var prof = new StackPanel();
        prof.Children.Add(H2(Tr("البروفايلات")));
        var segs = new UniformGrid { Columns = 3, Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
        for (int i = 0; i < S.GpuProfiles.Count; i++)
        {
            int idx = i;
            string name = Tr(S.GpuProfiles[i].Name) + (S.GpuActive == i ? "  ●" : "");
            var rb = SegButton(name, "gprof", S.GpuSelected == i, () => { S.GpuSelected = idx; S.Save(); BuildGpu(); });
            segs.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb });
        }
        prof.Children.Add(segs);
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var apply = new Button { Style = (Style)FindResource("Primary"), Content = Tf($"طبّق «{Tr(GP.Name)}» على الكرت"), Padding = new Thickness(14, 7, 14, 7) };
        apply.Click += (_, _) => { _gpuReport = _host.ApplyGpu(S.GpuSelected); BuildGpu(); };
        var reset = new Button { Style = (Style)FindResource("Btn"), Content = Tr("رجّع الكرت للأصلي"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 7, 14, 7) };
        reset.Click += (_, _) => { _gpuReport = _host.ResetGpu(); BuildGpu(); };
        btns.Children.Add(apply); btns.Children.Add(reset);
        prof.Children.Add(btns);
        prof.Children.Add(new TextBlock
        {
            Text = S.GpuActive >= 0 ? Tf($"المطبّق هلق: «{Tr(S.GpuProfiles[S.GpuActive].Name)}»") : Tr("المطبّق هلق: إعدادات الكرت الأصلية"),
            Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 10, 0, 0),
        });
        _gpuResult = new TextBlock { Text = _gpuReport, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = _gpuReport == "" ? Visibility.Collapsed : Visibility.Visible };
        prof.Children.Add(_gpuResult);
        GpuPage.Children.Add(Card(prof));

        // Editor
        var p = GP;
        var ed = new StackPanel();
        ed.Children.Add(H2(Tf($"إعدادات «{Tr(p.Name)}»")));
        ed.Children.Add(new TextBlock { Text = Tr("التعديل هون بينحفظ بالبروفايل، وما بيوصل للكرت إلا لما تضغط «طبّق»."), Style = (Style)FindResource("DimText"), Margin = new Thickness(0, -4, 0, 12) });
        var grid = new UniformGrid { Columns = 2 };
        if (g.PowerDefaultW > 0)
        {
            int minPct = (int)Math.Ceiling(g.PowerMinW * 100.0 / g.PowerDefaultW), maxPct = (int)Math.Floor(g.PowerMaxW * 100.0 / g.PowerDefaultW);
            grid.Children.Add(GpuSlider(Tr("حد الاستهلاك"), minPct, Math.Max(minPct + 1, maxPct), 1, Math.Clamp(p.PowerPct, minPct, maxPct),
                v => $"{v:0}%  ({g.PowerDefaultW * v / 100:0} W)", v => p.PowerPct = (int)v,
                Tr("أقل = حرارة وصوت أقل، مع نزول بسيط بالفريمات")));
        }
        if (g.CoreMax > g.CoreMin)
            grid.Children.Add(GpuSlider(Tr("تردد الكرت"), Math.Max(g.CoreMin, -500), Math.Min(g.CoreMax, 500), 5, p.CoreOffset,
                v => GpuTuner.Signed((int)v) + " MHz", v => p.CoreOffset = (int)v, Tr("زيد 15–30 كل مرة وجرّب لعبة ربع ساعة")));
        if (g.MemMax > g.MemMin)
            grid.Children.Add(GpuSlider(Tr("تردد الذاكرة"), Math.Max(g.MemMin, -1000), Math.Min(g.MemMax, 3000), 50, p.MemOffset,
                v => GpuTuner.Signed((int)v) + " MHz", v => p.MemOffset = (int)v, Tr("زيد 100–200 كل مرة؛ إذا نزلت الفريمات، رجّع")));
        if (g.MaxCoreClock > 1300)
            grid.Children.Add(GpuSlider(Tr("أقصى تردد للكرت"), 1200, g.MaxCoreClock, 15, p.MaxClock == 0 ? g.MaxCoreClock : p.MaxClock,
                v => v >= g.MaxCoreClock - 1 ? Tr("بلا حد") : $"{v:0} MHz", v => p.MaxClock = v >= g.MaxCoreClock - 1 ? 0 : (int)v,
                Tr("تحديده بيخلّي الكرت يشتغل على فولت أقل: أبرد وأهدى")));
        ed.Children.Add(grid);

        // Fans
        ed.Children.Add(H2(Tr("المراوح"), 16));
        var fanSegs = new UniformGrid { Columns = 3, Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (id, name) in new[] { ("Auto", Tr("تلقائي (الكرت)")), ("Fixed", Tr("سرعة ثابتة")), ("Curve", Tr("منحنى")) })
        {
            var mode = id;
            var rb = SegButton(name, "gfan", p.FanMode == mode, () => { p.FanMode = mode; S.Save(); FansLive(p); BuildGpu(); });
            fanSegs.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb });
        }
        ed.Children.Add(fanSegs);
        if (g.Fans == 0)
            ed.Children.Add(new TextBlock { Text = Tr("هالكرت ما بيسمح بالتحكم بالمراوح من التعريف."), Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 8, 0, 0) });
        else if (p.FanMode == "Fixed")
        {
            var fixedBox = GpuSlider(Tr("سرعة المراوح"), g.FanMin, g.FanMax, 1, Math.Clamp(p.FanFixed, (int)g.FanMin, (int)g.FanMax), v => $"{v:0}%", v => p.FanFixed = (int)v,
                S.GpuActive == S.GpuSelected ? Tr("هالبروفايل مطبّق: السرعة بتتغير فوراً لما تترك المؤشر") : Tr("بتوصل للكرت لما تضغط «طبّق»"), () => FansLive(p));
            fixedBox.Margin = new Thickness(0, 12, 0, 0);
            fixedBox.Width = 300; fixedBox.HorizontalAlignment = HorizontalAlignment.Left;
            ed.Children.Add(fixedBox);
        }
        else if (p.FanMode == "Curve")
        {
            ed.Children.Add(new TextBlock
            {
                Text = Tf($"اسحب النقاط لفوق ولتحت. تحت {g.FanMin}% (أقل سرعة للمراوح) والحرارة تحت 50° بترجع المراوح للكرت، وهو بيوقّفها إذا كان بارد."),
                Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 6),
            });
            ed.Children.Add(CurveEditor(p, g));
        }
        GpuPage.Children.Add(Card(ed));

        // Automatic
        var auto = new StackPanel();
        auto.Children.Add(H2(Tr("تلقائي")));
        var atStart = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = S.GpuApplyAtStart, Content = Tr("رجّع البروفايل المطبّق كل ما يشتغل الجهاز") };
        atStart.Click += (_, _) => { S.GpuApplyAtStart = atStart.IsChecked == true; S.Save(); };
        auto.Children.Add(atStart);
        auto.Children.Add(new TextBlock { Text = Tr("وقت اللعب حوّل لـ:"), Margin = new Thickness(0, 12, 0, 6) });
        var gameSegs = new UniformGrid { Columns = 4, Width = 520, HorizontalAlignment = HorizontalAlignment.Left };
        for (int i = -1; i < S.GpuProfiles.Count; i++)
        {
            int idx = i;
            var rb = SegButton(i < 0 ? Tr("ما في") : Tr(S.GpuProfiles[i].Name), "ggame", S.GpuGameProfile == i, () => { S.GpuGameProfile = idx; S.Save(); });
            gameSegs.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb });
        }
        auto.Children.Add(gameSegs);
        auto.Children.Add(new TextBlock
        {
            Text = Tr("حماية: إذا علّق الجهاز أو انطفى خلال 3 دقايق من تطبيق أوفركلوك، بالإقلاع الجاي ما منطبّق شي ومنوقّف التطبيق التلقائي."),
            Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0),
        });
        GpuPage.Children.Add(Card(auto));
        GpuPage.Children.Add(Card(StressCard()));

        _loading = was;
        UpdateGpuLive();
    }

    FrameworkElement StressCard()
    {
        var st = new StackPanel();
        st.Children.Add(H2(Tr("اختبار ثبات")));
        st.Children.Add(new TextBlock
        {
            Text = Tr("بعد أي أوفركلوك: بيشغّل الكرت على آخره وبيفحص نتايج حساباته كل 3 ثواني. الكرت الثابت بيعطي نفس الأرقام كل مرة؛ إذا طلع ولا غلط أو عمل التعريف ريست، الأوفركلوك مو ثابت. سكّر الألعاب قبل ما تبلّش."),
            Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -4, 0, 12),
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var m in new[] { 1, 5, 15, 30 })
        {
            int mins = m;
            var rb = SegButton(Tf($"{m} دقيقة"), "stressdur", _stressMinutes == m, () => _stressMinutes = mins);
            row.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb, Width = 90 });
        }
        var cpu = new CheckBox { Style = (Style)FindResource("Switch"), Content = Tr("ومعه المعالج (كل الأنوية)"), IsChecked = _stressCpu, Margin = new Thickness(16, 4, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        cpu.Click += (_, _) => _stressCpu = cpu.IsChecked == true;
        row.Children.Add(cpu);
        st.Children.Add(row);
        var kind = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (heavy, name) in new[] { (false, Tr("عادي")), (true, Tr("تقيل (مع ذاكرة الكرت)")) })
        {
            bool h = heavy;
            var rb = SegButton(name, "stresskind", _stressHeavy == h, () => _stressHeavy = h);
            kind.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb, Width = h ? 184 : 90 });
        }
        kind.Children.Add(new TextBlock { Text = Tr("التقيل بيسحب واط أكتر وبيفحص أوفركلوك الذاكرة كمان"), Style = (Style)FindResource("DimText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
        st.Children.Add(kind);
        _stressBtn = new Button { Style = (Style)FindResource("Primary"), Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        _stressBtn.Click += (_, _) =>
        {
            var t = _host.Stress;
            if (t.Running) t.Stop();
            else t.Start(TimeSpan.FromMinutes(_stressMinutes), true, _stressCpu, _stressHeavy);
            UpdateStress();
        };
        st.Children.Add(_stressBtn);
        _stressBar = new ProgressBar { Height = 6, Maximum = 1, Margin = new Thickness(0, 12, 0, 0), Foreground = (Brush)FindResource("Accent"), Background = (Brush)FindResource("Card2"), BorderThickness = new Thickness(0) };
        st.Children.Add(_stressBar);
        _stressText = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        st.Children.Add(_stressText);
        UpdateStress();
        return st;
    }

    void UpdateStress()
    {
        if (_stressText == null || _stressBtn == null || _stressBar == null) return;
        var t = _host.Stress;
        _stressBtn.Content = t.Running ? Tr("وقّف الاختبار") : Tr("ابدأ الاختبار");
        if (t.Running)
        {
            var el = t.Elapsed;
            _stressBar.Value = Math.Clamp(el.TotalSeconds / Math.Max(1, t.Duration.TotalSeconds), 0, 1);
            _stressBar.Visibility = Visibility.Visible;
            var hw = _host.Hw;
            _stressText.Text = Tf($"{t.Status} · {StressTest.Fmt(el)} من {StressTest.Fmt(t.Duration)} · جولات الفحص: {t.Passes:N0} · أخطاء: {t.Errors:N0}")
                + (hw.GpuTemp is { } gt ? Tf($" · الكرت {gt:0}°") : "") + (hw.GpuPower is { } gw ? $" {gw:0}W" : "") + (t.WithCpu && hw.CpuTemp is { } ct ? Tf($" · المعالج {ct:0}°") : "");
            _stressText.Foreground = t.Errors > 0 ? (Brush)FindResource("Danger") : (Brush)FindResource("Text");
        }
        else
        {
            _stressBar.Visibility = t.Status == "" ? Visibility.Collapsed : Visibility.Visible;
            _stressBar.Value = t.Status == "" ? 0 : 1;
            _stressText.Text = t.Status;
            _stressText.Foreground = t.Status.StartsWith("✗") ? (Brush)FindResource("Danger") : t.Status.StartsWith("✓") ? (Brush)FindResource("Accent") : (Brush)FindResource("Text");
        }
    }

    void UpdateGpuLive()
    {
        UpdateStress();
        var g = _host.Gpu;
        if (!g.Available || _gpuTiles.Count < 5) return;
        var warn = new List<string>();
        if (GpuTuner.AfterburnerRunning())
            warn.Add(Tr("⚠ MSI Afterburner شغّال، وهو كمان بيتحكم بالكرت والمراوح. سكّره (ومن إعداداته شيل تشغيله مع ويندوز) قبل ما تطبّق من هون، وإلا رح يتعاركوا."));
        if (!IsAdmin())
            warn.Add(Tr("⚠ البرنامج مو شغّال كأدمن، فما بيقدر يغيّر شي بالكرت (بيقرأ بس)."));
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
                sp.Children.Add(new TextBlock { Text = value, FlowDirection = ltr ? FlowDirection.LeftToRight : Dir });
                _gpuNow.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(0, 0, 6, 6), Child = sp });
            }
            Chip(Tr("تردد الكرت"), GpuTuner.Signed(st.CoreOffset) + " MHz");
            Chip(Tr("الذاكرة"), GpuTuner.Signed(st.MemOffset) + " MHz");
            Chip(Tr("حد الاستهلاك"), $"{st.PowerLimitW} W" + (st.PowerLimitW != g.PowerDefaultW ? $" / {g.PowerDefaultW}" : ""));
            Chip(Tr("المراوح"), g.CurveProfile != null ? Tr("منحنى Vitrio") : st.FansManual ? Tr("يدوي (برنامج تاني)") : Tr("تلقائي"), ltr: false);
        }
        if (_curveNow != null)
        {
            double x = CL + CW * Math.Clamp((st.Temp - 30) / 60.0, 0, 1);
            _curveNow.X1 = _curveNow.X2 = x;
            _curveNow.Visibility = Visibility.Visible;
            _curveNow.ToolTip = Tf($"الحرارة هلق {st.Temp}°");
        }
    }

    // ---------- fan curve ----------

    FrameworkElement CurveEditor(GpuProfile p, GpuTuner g) =>
        CurveCanvas(p.Curve, (int)g.FanMin, () => { S.Save(); FansLive(p); }, l => _curveNow = l);

    // ---------- small builders ----------

    Border Card(UIElement child) => new() { Style = (Style)FindResource("CardBox"), Child = child };

    TextBlock H2(string text, double top = 0) => new() { Text = text, Style = (Style)FindResource("H2"), Margin = new Thickness(0, top, 0, 10) };

    /// <summary>Fan changes on the profile that's on reach the card at once (no need to press apply again).</summary>
    void FansLive(GpuProfile p)
    {
        if (S.GpuActive < 0 || S.GpuProfiles[S.GpuActive] != p) return;
        if (GpuTuner.AfterburnerRunning()) { _gpuReport = Tr("✗ سكّر MSI Afterburner أول."); return; }
        _gpuReport = _host.Gpu.ApplyFans(p);
        if (_gpuResult != null) { _gpuResult.Text = _gpuReport; _gpuResult.Visibility = Visibility.Visible; }
    }

    FrameworkElement GpuSlider(string label, double min, double max, double step, double value, Func<double, string> fmt, Action<double> set, string? hint, Action? done = null)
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
        s.PreviewMouseLeftButtonUp += (_, _) => { S.Save(); done?.Invoke(); };
        s.LostKeyboardFocus += (_, _) => S.Save();
        p.Children.Add(s);
        if (hint != null) p.Children.Add(new TextBlock { Text = hint, Style = (Style)FindResource("DimText"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        return p;
    }
}
