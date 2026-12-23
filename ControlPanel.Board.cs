using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GameHUD;

/// <summary>Motherboard fan headers (CPU fan, pump, case fans): what FAN XPERT / Armoury Crate do, through the board's own chip.</summary>
public partial class ControlPanel
{
    readonly List<(string Key, TextBlock Live, Line? Now, string Source)> _boardLive = new();
    TextBlock? _boardWarn;
    Border? _boardWarnCard;
    int _boardCount = -1;

    const string AsusFanService = "AsusFanControlService";

    /// <summary>A water pump: named so, or spinning faster than fans do (the AIO pump runs ~3000–6000 RPM).</summary>
    static bool IsPump(BoardFan f) => f.Pump || f.Name.Contains("PUMP", StringComparison.OrdinalIgnoreCase) || f.Name.Contains("AIO", StringComparison.OrdinalIgnoreCase) || f.Name.Contains("W_", StringComparison.OrdinalIgnoreCase);

    /// <summary>Nothing plugged in: no speed, and left to the BIOS.</summary>
    bool IsEmptyHeader(BoardFan f) => f.Rpm is null or <= 0 && !IsPump(f) && (S.BoardFans.FirstOrDefault(x => x.Key == f.Key)?.Mode ?? "Auto") == "Auto";

    BoardFanConfig BoardCfg(BoardFan f)
    {
        var c = S.BoardFans.FirstOrDefault(x => x.Key == f.Key);
        if (c != null) return c;
        c = new BoardFanConfig { Key = f.Key };
        if (IsPump(f)) PumpDefaults(c);
        S.BoardFans.Add(c);
        return c;
    }

    static void PumpDefaults(BoardFanConfig c) { c.Floor = Math.Max(c.Floor, HardwareService.PumpFloor); c.Fixed = Math.Max(c.Fixed, 80); c.Curve = c.Curve.Select(v => Math.Max(v, HardwareService.PumpFloor)).ToList(); }

    void BoardChanged() { S.Save(); _host.BoardFansChanged(); }

    void BuildBoard()
    {
        BoardPage.Children.Clear();
        _boardLive.Clear();
        bool was = _loading;
        _loading = true;
        var fans = _host.BoardFans;
        _boardCount = fans.Count;

        _boardWarn = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Warn") };
        var warnBox = new StackPanel();
        warnBox.Children.Add(_boardWarn);
        if (AsusServiceState() is { } st && st.State == "Running")
        {
            var stop = new Button { Style = (Style)FindResource("Btn"), Content = Tr("وقّف خدمة مراوح ASUS"), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            stop.Click += (_, _) => { SetAsusService(false); BuildBoard(); };
            warnBox.Children.Add(stop);
        }
        _boardWarnCard = Card(warnBox);
        _boardWarnCard.BorderBrush = (Brush)FindResource("Warn");
        BoardPage.Children.Add(_boardWarnCard);

        var top = new StackPanel();
        var master = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = S.BoardFanControl };
        var ml = new StackPanel();
        ml.Children.Add(new TextBlock { Text = Tr("خلّي Vitrio يتحكّم بمراوح البورد"), FontWeight = FontWeights.SemiBold });
        ml.Children.Add(new TextBlock { Text = Tr("طفّيه وكل المراوح بترجع للبيوس متل ما كانت. ولما يتسكّر البرنامج كمان بيرجعوا للبيوس."), Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap });
        master.Content = ml;
        master.Click += (_, _) => { S.BoardFanControl = master.IsChecked == true; BoardChanged(); };
        top.Children.Add(master);
        top.Children.Add(new TextBlock
        {
            Text = Tr("فانات Lian Li اللاسلكية (SL V3) مو موصولة عالبورد، سرعتها بتضل من L-Connect 3. هون: فان المعالج، المضخة، وأي فان موصول على البورد بشريط."),
            Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0),
        });
        top.Children.Add(new TextBlock
        {
            Text = Tr("حماية: إذا المعالج وصل 90° أو الكرت 85°، كل المراوح بتروح 100% مهما كان الإعداد. وإذا انقطعت قراءة الحرارة بيعتبرها 80°."),
            Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
        });
        BoardPage.Children.Add(Card(top));

        if (fans.Count == 0)
        {
            BoardPage.Children.Add(Card(new TextBlock
            {
                Text = _host.PawnIoInstalled
                    ? Tr("عم نقرأ شريحة البورد… إذا ضل هيك، يعني البرنامج مو شغّال كأدمن أو البورد مو مدعومة.")
                    : Tr("لازم تعريف PawnIO ليقدر البرنامج يقرأ البورد (موجود بصفحة البرامج والذاكرة)."),
                TextWrapping = TextWrapping.Wrap,
            }));
            _loading = was;
            UpdateBoardLive();
            return;
        }

        foreach (var f in fans.Where(x => x.Controllable && !IsEmptyHeader(x)))
        {
            var cfg = BoardCfg(f);
            bool pump = IsPump(f);
            if (pump && cfg.Floor < HardwareService.PumpFloor) { PumpDefaults(cfg); BoardChanged(); }
            var box = new StackPanel();
            var head = new DockPanel();
            var live = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(live, Dock.Right);
            head.Children.Add(live);
            if (!pump)
            {
                var who = new Button { Style = (Style)FindResource("Btn"), Content = Tr("مين هاد؟"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = Tr("بيشغّل هالفان 100% لخمس ثواني، شوف أي واحد علّى صوته وسمّيه") };
                var key = f.Key;
                who.Click += (_, _) => { _host.IdentifyFan(key); who.Content = Tr("اسمع…"); who.IsEnabled = false; _ = Task.Delay(5500).ContinueWith(_ => Dispatcher.Invoke(() => { who.Content = Tr("مين هاد؟"); who.IsEnabled = true; })); };
                DockPanel.SetDock(who, Dock.Right);
                head.Children.Add(who);
            }
            var label = new TextBox { Text = cfg.Label != "" ? cfg.Label : pump ? Tr("المضخة (AIO)") : f.Name, Width = 220, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = Tf($"سمّيه متل ما بدك. اسمه بالبورد: {f.Name}"), VerticalAlignment = VerticalAlignment.Center };
            label.LostFocus += (_, _) => { cfg.Label = label.Text.Trim() == f.Name ? "" : label.Text.Trim(); S.Save(); };
            head.Children.Add(label);
            box.Children.Add(head);
            if (pump)
                box.Children.Add(new TextBlock
                {
                    Text = Tf($"💧 هاد مضخة التبريد المائي ({f.Rpm:0} RPM). المضخة بتشتغل أسرع بكتير من الفانات وهاد طبيعي. ما بنخليها تنزل تحت {HardwareService.PumpFloor}%: إذا وقفت المعالج بيسخن بثواني."),
                    Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
                });

            var modes = new UniformGrid { Columns = 3, Width = 420, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            foreach (var (id, name) in new[] { ("Auto", Tr("البيوس (متل ما هو)")), ("Fixed", Tr("سرعة ثابتة")), ("Curve", Tr("منحنى")) })
            {
                var mode = id;
                var rb = SegButton(name, "bmode" + f.Key, cfg.Mode == mode, () => { cfg.Mode = mode; BoardChanged(); BuildBoard(); });
                modes.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb });
            }
            box.Children.Add(modes);

            Line? now = null;
            if (cfg.Mode != "Auto")
            {
                var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 12, 0, 0) };
                if (cfg.Mode == "Fixed")
                    grid.Children.Add(GpuSlider(Tr("السرعة"), cfg.Floor, 100, 1, Math.Max(cfg.Fixed, cfg.Floor), v => $"{v:0}%", v => cfg.Fixed = (int)v, null, BoardChanged));
                grid.Children.Add(GpuSlider(Tr("أقل سرعة مسموحة"), pump ? HardwareService.PumpFloor : 0, pump ? 100 : 80, 5, cfg.Floor, v => $"{v:0}%", v => cfg.Floor = (int)v,
                    pump ? Tf($"مضخة: أقل شي {HardwareService.PumpFloor}%") : Tr("0 = الفان بيوقف إذا الحرارة منخفضة (إذا البورد بتسمح)"), () => { BoardChanged(); BuildBoard(); }));
                box.Children.Add(grid);
                if (cfg.Mode == "Curve")
                {
                    var src = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                    src.Children.Add(new TextBlock { Text = Tr("حسب حرارة:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
                    foreach (var (id, name) in new[] { ("CPU", Tr("المعالج")), ("GPU", Tr("الكرت")) })
                    {
                        var s = id;
                        var rb = SegButton(name, "bsrc" + f.Key, cfg.Source == s, () => { cfg.Source = s; BoardChanged(); BuildBoard(); });
                        src.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb, Width = 90 });
                    }
                    box.Children.Add(src);
                    box.Children.Add(CurveCanvas(cfg.Curve, cfg.Floor, BoardChanged, l => now = l));
                }
            }
            _boardLive.Add((f.Key, live, now, cfg.Source));
            BoardPage.Children.Add(Card(box));
        }
        var empty = fans.Where(x => x.Controllable && IsEmptyHeader(x)).ToList();
        if (empty.Count > 0)
            BoardPage.Children.Add(Card(new TextBlock
            {
                Text = Tf($"مداخل فاضية ({empty.Count}): {string.Join(Tr("، "), empty.Select(x => x.Name))}. ما في شي موصول عليهن، فخبّيناهن. إذا وصلت فان رح يطلع هون لحاله."),
                Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap,
            }));
        var readOnly = fans.Where(x => !x.Controllable).ToList();
        if (readOnly.Count > 0)
            BoardPage.Children.Add(Card(new TextBlock { Text = Tr("بس قراءة: ") + string.Join(Tr("، "), readOnly.Select(x => x.Name)), Style = (Style)FindResource("DimText") }));

        S.Save();
        _loading = was;
        UpdateBoardLive();
    }

    void UpdateBoardLive()
    {
        var fans = _host.BoardFans;
        if (_boardCount == 0 && fans.Count > 0) { BuildBoard(); return; } // the board's chip just finished loading
        // A header got a fan plugged in (or the pump got recognised): show it.
        if (fans.Count(x => x.Controllable && !IsEmptyHeader(x)) != _boardLive.Count && _boardCount > 0 && !_loading) { BuildBoard(); return; }
        var warn = new List<string>();
        if (!IsAdmin()) warn.Add(Tr("⚠ البرنامج مو شغّال كأدمن، فما بيقدر يغيّر سرعة المراوح."));
        if (AsusServiceState() is { State: "Running" })
            warn.Add(Tr("⚠ خدمة مراوح ASUS (FAN XPERT / AI Suite) شغّالة، وهي كمان بتكتب على نفس المراوح، فممكن ترجّع إعداداتها فوق إعداداتك. وقّفها إذا بدك Vitrio يتحكّم."));
        if (_host.BoardFanError is { } err && S.BoardFanControl) warn.Add(Tr("⚠ البورد رفضت القيمة: ") + err);
        if (_boardWarn != null && _boardWarnCard != null)
        {
            _boardWarn.Text = string.Join("\n", warn);
            _boardWarnCard.Visibility = warn.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        var hw = _host.Hw;
        foreach (var (key, live, now, source) in _boardLive)
        {
            var f = fans.FirstOrDefault(x => x.Key == key);
            if (f == null) continue;
            // Numbers wrapped in LTR marks so the Arabic line doesn't scramble them.
            const string L = "\u2066", E = "\u2069";
            live.Text = (f.Rpm is > 0 ? $"{L}{f.Rpm:0} RPM{E}" : Tr("واقف")) + (f.Pct is { } p ? $"  ·  {L}{p:0}%{E}" : "") + (f.Ours ? "  ·  Vitrio" : "");
            if (now != null)
            {
                float? t = source == "GPU" ? hw.GpuTemp : hw.CpuTemp;
                if (t is { } temp)
                {
                    now.X1 = now.X2 = CL + CW * Math.Clamp((temp - 30) / 60.0, 0, 1);
                    now.Visibility = Visibility.Visible;
                    now.ToolTip = Tf($"الحرارة هلق {temp:0}°");
                }
            }
        }
    }

    // ---------- ASUS fan service ----------

    static (string State, string StartMode)? _asusCache;
    static DateTime _asusAt;

    static (string State, string StartMode)? AsusServiceState()
    {
        if (DateTime.Now - _asusAt < TimeSpan.FromSeconds(5)) return _asusCache;
        _asusAt = DateTime.Now;
        return _asusCache = QueryAsusService();
    }

    static (string State, string StartMode)? QueryAsusService()
    {
        try
        {
            using var q = new System.Management.ManagementObjectSearcher($"SELECT State, StartMode FROM Win32_Service WHERE Name='{AsusFanService}'");
            foreach (System.Management.ManagementObject o in q.Get())
                return (o["State"]?.ToString() ?? "", o["StartMode"]?.ToString() ?? "");
        }
        catch { }
        return null;
    }

    /// <summary>Stops ASUS's fan service and keeps it from starting by itself (Manual), or puts it back to Automatic.</summary>
    void SetAsusService(bool on)
    {
        try
        {
            void Sc(string args)
            {
                using var p = Process.Start(new ProcessStartInfo("sc.exe", args) { CreateNoWindow = true, UseShellExecute = false });
                p?.WaitForExit(15000);
            }
            if (on) { Sc($"config {AsusFanService} start= auto"); Sc($"start {AsusFanService}"); }
            else { Sc($"config {AsusFanService} start= demand"); Sc($"stop {AsusFanService}"); }
        }
        catch (Exception ex) { MessageBox.Show(this, Tr("ما زبط: ") + ex.Message, "Vitrio"); }
        _asusAt = DateTime.MinValue;
    }

    // ---------- shared curve editor (GPU fans and board fans) ----------

    FrameworkElement CurveCanvas(List<int> curve, int lowBand, Action done, Action<Line> nowLine)
    {
        var c = new Canvas { Width = CL + CW + 16, Height = CT + CH + CB, FlowDirection = FlowDirection.LeftToRight, Background = Brushes.Transparent, ClipToBounds = false };
        var dim = (Brush)FindResource("Dim");
        var stroke = (Brush)FindResource("Stroke");
        double Y(double pct) => CT + CH * (1 - pct / 100);
        double X(int i) => CL + CW * i / (GpuProfile.CurveTemps.Length - 1);

        var low = new Rectangle { Width = CW, Height = CH * lowBand / 100.0, Fill = new SolidColorBrush(Color.FromArgb(0x18, 0xFB, 0xBF, 0x24)) };
        Canvas.SetLeft(low, CL); Canvas.SetTop(low, Y(lowBand));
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
        var now = new Line { Y1 = CT, Y2 = CT + CH, Stroke = (Brush)FindResource("Accent2"), StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 3 }, Visibility = Visibility.Collapsed };
        c.Children.Add(now);
        nowLine(now);

        var accent = (Brush)FindResource("Accent");
        var line = new Polyline { Stroke = accent, StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round };
        c.Children.Add(line);
        var dots = new List<Ellipse>();
        var labels = new List<TextBlock>();
        int drag = -1;
        void Redraw()
        {
            var pts = new PointCollection();
            for (int i = 0; i < curve.Count; i++)
            {
                pts.Add(new Point(X(i), Y(curve[i])));
                Canvas.SetLeft(dots[i], X(i) - 7); Canvas.SetTop(dots[i], Y(curve[i]) - 7);
                labels[i].Text = curve[i] + "%";
                Canvas.SetLeft(labels[i], X(i) - 12); Canvas.SetTop(labels[i], Y(curve[i]) - 24);
            }
            line.Points = pts;
        }
        for (int i = 0; i < curve.Count; i++)
        {
            var dot = new Ellipse { Width = 14, Height = 14, Fill = accent, Stroke = Brushes.White, StrokeThickness = 2, Cursor = Cursors.SizeNS };
            int idx = i;
            dot.MouseLeftButtonDown += (_, e) => { drag = idx; c.CaptureMouse(); e.Handled = true; };
            var lab = new TextBlock { FontSize = 11, Foreground = (Brush)FindResource("Text"), IsHitTestVisible = false };
            dots.Add(dot); labels.Add(lab);
            c.Children.Add(dot); c.Children.Add(lab);
        }
        c.MouseMove += (_, e) =>
        {
            if (drag < 0) return;
            double pct = Math.Round((1 - (e.GetPosition(c).Y - CT) / CH) * 100);
            // A fan curve only goes up: keep each point between its neighbours.
            double lo = drag > 0 ? curve[drag - 1] : 0, hi = drag < curve.Count - 1 ? curve[drag + 1] : 100;
            curve[drag] = (int)Math.Clamp(pct, lo, hi);
            Redraw();
        };
        c.MouseLeftButtonUp += (_, _) =>
        {
            if (drag < 0) return;
            drag = -1;
            c.ReleaseMouseCapture();
            done();
        };
        c.LostMouseCapture += (_, _) => drag = -1;
        Redraw();
        return new Border { Child = c, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
    }
}
