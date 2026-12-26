using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace GameHUD;

/// <summary>The home page: the PC at a glance, the last game, the card's profile, and anything that needs you.</summary>
public partial class ControlPanel
{
    /// <summary>One number of the page: what it is, its line, and from where on it's warm or hot.</summary>
    sealed record HomeTile(TextBlock Now, TextBlock Top, FrameworkElement TopRow, Spark Line, Func<double?> Value, Func<double, string> Text, double Warm, double Hot);

    readonly List<HomeTile> _homeTiles = new();
    TextBlock? _homeGpuLine, _homeGpuResult, _homeOk;
    StackPanel? _homeAlerts;
    Border? _homeAlertCard, _homeGame;
    int _homeJunk = Sample == null ? -1 : 0, _homeTrend = -1;

    void BuildHome()
    {
        HomePage.Children.Clear();
        _homeTiles.Clear();
        _homeTrend = -1;
        bool was = _loading;
        _loading = true;
        var dim = (Style)FindResource("DimText");

        // The greeting, and one quiet word when nothing needs you
        int h = DateTime.Now.Hour;
        double today = _host.Play.On(DateTime.Now.Date);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        _homeOk = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        _homeOk.MouseLeftButtonUp += (_, _) => { if (_homeAlertCard?.Visibility == Visibility.Visible) _homeAlertCard.BringIntoView(); };
        DockPanel.SetDock(_homeOk, Dock.Right);
        head.Children.Add(_homeOk);
        var hello = new StackPanel();
        hello.Children.Add(new TextBlock { Text = h < 12 ? Tr("صباح الخير") : h < 18 ? Tr("أهلين") : Tr("مسا الخير"), Style = (Style)FindResource("H1") });
        hello.Children.Add(new TextBlock { Text = today >= 1 ? Tf($"لعبت اليوم {Insights.Hours(today)}") + "." : Tr("ما لعبت شي اليوم لسا") + ".", Style = dim });
        head.Children.Add(hello);
        HomePage.Children.Add(head);

        // The game you'd go on with, with its own picture
        _homeGame = new Border { Style = (Style)FindResource("CardBox"), Padding = new Thickness(0), Height = 236 };
        HomePage.Children.Add(_homeGame);
        FillHomeGame();
        if (Sample == null && (_games == null || (DateTime.UtcNow - _scannedAt).TotalSeconds > 60)) ScanGames(); // one may have been installed since

        // Numbers next to their names, and where they're heading
        var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, -10, 0) }; // the last one's gap isn't one
        void Tile(string label, Func<double?> value, Func<double, string> text, double least, double warm, double hot)
        {
            var now = new TextBlock { FontSize = 24, FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left, Text = "—" };
            var top = new TextBlock { Style = dim, FontSize = 11, FlowDirection = FlowDirection.LeftToRight };
            var topRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6, 0, 0, 4), ToolTip = Tr("أعلى رقم بآخر 10 دقايق"), Visibility = Visibility.Hidden };
            topRow.Children.Add(new TextBlock { Text = Tr("أعلى"), Style = dim, FontSize = 11, Margin = new Thickness(0, 0, 4, 0) });
            topRow.Children.Add(top);
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 6) };
            DockPanel.SetDock(topRow, Dock.Right);
            row.Children.Add(topRow);
            row.Children.Add(now);
            var line = new Spark { Least = least };
            line.SetResourceReference(Spark.LineProperty, "Text");
            var box = new StackPanel();
            box.Children.Add(new TextBlock { Text = label, Style = dim, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis });
            box.Children.Add(row);
            box.Children.Add(line);
            tiles.Children.Add(new Border { Style = (Style)FindResource("CardBox"), Padding = new Thickness(16, 11, 16, 11), Margin = new Thickness(0, 0, 10, 12), Child = box });
            _homeTiles.Add(new(now, top, topRow, line, value, text, warm, hot));
        }
        Tile(Tr("حرارة الكرت"), () => _host.Hw.GpuTemp, x => $"{x:0}°", 14, 75, 84);
        Tile(Tr("حرارة المعالج"), () => _host.Hw.CpuTemp, x => $"{x:0}°", 14, 80, 90);
        Tile(Tr("الرام"), () => _host.Hw.RamTotalGB > 0 ? _host.Hw.RamLoad : null, x => $"{x:0}%", 20, 85, 93);
        Tile(Tr("البنق"), () => _host.Net.PingMs, x => $"{x:0} ms", 24, 80, 150);
        HomePage.Children.Add(tiles);

        var cols = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -10, 0) };
        cols.Children.Add(HomeWeek());
        cols.Children.Add(HomeGpu());
        HomePage.Children.Add(cols);
        _homeDays = Card(new StackPanel());
        HomePage.Children.Add(_homeDays);
        FillHomeDays();

        // Things that need you: only there when something does
        var alerts = new StackPanel();
        alerts.Children.Add(H2(Tr("شو في جديد")));
        _homeAlerts = new StackPanel();
        alerts.Children.Add(_homeAlerts);
        _homeAlertCard = Card(alerts);
        HomePage.Children.Add(_homeAlertCard);
        FillHomeAlerts();
        if (_homeJunk < 0)
            Task.Run(() => StartupApps.List().Count(i => i.Broken)).ContinueWith(t => Dispatcher.Invoke(() =>
            {
                _homeJunk = t.IsCompletedSuccessfully ? t.Result : 0;
                FillHomeAlerts();
            }));

        void Room()
        {
            if (HomePage.ActualWidth < 1) return;
            bool narrow = HomePage.ActualWidth < 640;
            tiles.Columns = narrow ? 2 : 4;
            cols.Columns = narrow ? 1 : 2;
        }
        tiles.SizeChanged += (_, _) => Room();
        Room();
        _loading = was;
        UpdateHome();
    }

    /// <summary>The big card: the running game, or the one played or installed last. A new game brings its own picture along.</summary>
    void FillHomeGame()
    {
        if (_homeGame == null) return;
        var dim = (Style)FindResource("DimText");
        var all = new Grid();
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(24, 0, 20, 0) };
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        var lib = new Button { Style = (Style)FindResource("Btn"), Content = Tr("المكتبة"), Padding = new Thickness(16, 8, 16, 8) };
        lib.Click += (_, _) => ShowPage("library");
        _homeGame.ContextMenu = null;

        var g = _games == null ? null : GameLibrary.Current(_games, _runningGames);
        if (g == null)
        {
            info.Children.Add(new TextBlock { Text = _games == null ? Tr("عم دوّر على الألعاب…") : Tr("ما في ألعاب لسا."), Style = dim });
            if (_games != null) { btns.Children.Add(lib); info.Children.Add(btns); }
            all.Children.Add(info);
            _homeGame.Child = all;
            return;
        }

        var picture = LoadArt(g.Hero, 1280) ?? LoadArt(g.Cover, 640);
        if (picture != null)
        {
            // Mirrored neither in Arabic nor in English: only the side it's on changes, and it runs out towards the name.
            var art = new Border
            {
                FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RoundCard"),
                Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill, AlignmentX = Lang.Rtl ? AlignmentX.Right : AlignmentX.Center, AlignmentY = AlignmentY.Center },
                OpacityMask = new LinearGradientBrush(new GradientStopCollection { new(Colors.Black, .60), new(Color.FromArgb(130, 0, 0, 0), .80), new(Colors.Transparent, 1) }, new Point(Lang.Rtl ? 0 : 1, 0), new Point(Lang.Rtl ? 1 : 0, 0)),
            };
            void Fit() => art.Width = Math.Max(0, all.ActualWidth * .76);
            all.SizeChanged += (_, _) => Fit();
            all.Children.Add(art);
        }
        else if (GameLibrary.Picture(g, null) is { } icon)
            all.Children.Add(new Image { Source = icon, Width = 128, Height = 128, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 64, 0) });

        bool running = _runningGames.Contains(g.Key);
        info.Children.Add(new TextBlock { Text = running ? Tr("عم تلعبها هلق") : g.New ? Tr("لعبة جديدة") : Tr("كمّل لعب"), Style = dim });
        var name = new TextBlock { Text = g.Name, FontSize = g.Name.Length > 20 ? 20 : 27, FontWeight = FontWeights.SemiBold, FlowDirection = UiExt.DirectionOf(g.Name), HorizontalAlignment = HorizontalAlignment.Left, TextWrapping = TextWrapping.Wrap, MaxHeight = 58, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = g.Name, Margin = new Thickness(0, 2, 0, 2) };
        info.Children.Add(name);
        string played = g.Minutes >= 60 ? Tf($"{g.Minutes / 60:0.#} ساعة") : g.Minutes >= 1 ? Tf($"{g.Minutes:0} د") : "", store = g.Source == "يدوي" ? "" : g.Source;
        if (played + store != "") info.Children.Add(new TextBlock { Text = played == "" ? store : store == "" ? played : Tf($"{played} على {store}"), Style = dim });
        if (!running)
        {
            var play = new Button { Style = (Style)FindResource("Primary"), Content = Tr("▶  العب"), FontSize = 14, Padding = new Thickness(26, 8, 26, 8), Margin = new Thickness(0, 0, 8, 0) };
            play.Click += (_, _) => { try { GameLibrary.Launch(g); play.Content = Tr("عم تفتح…"); } catch (Exception ex) { App.Note(ex); } };
            btns.Children.Add(play);
        }
        btns.Children.Add(lib);
        if (picture == null)
        {
            var pick = new Button { Style = (Style)FindResource("Btn"), Content = Tr("حط صورة"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(16, 8, 16, 8) };
            pick.Click += (_, _) => PickPicture(g);
            btns.Children.Add(pick);
        }
        info.Children.Add(btns);
        all.Children.Add(info);
        all.SizeChanged += (_, _) => name.MaxWidth = Math.Max(180, all.ActualWidth * (picture == null ? .6 : .38)); // stays off the picture
        var menu = NewMenu();
        PictureItems(menu, g);
        _homeGame.ContextMenu = menu;
        _homeGame.Child = all;
    }

    DateTime? _homeDay;   // the day whose bar was pressed
    bool _homeDaysOpen;
    Border? _homeDays;
    TextBlock? _homeDaysArrow;
    readonly List<Border> _homeBars = new();

    static string DayName(DateTime day)
    {
        if (day == DateTime.Now.Date) return Tr("اليوم");
        return System.Globalization.CultureInfo.GetCultureInfo(Lang.Rtl ? "ar" : "en").DateTimeFormat.GetDayName(day.DayOfWeek);
    }

    /// <summary>Short enough to stand over a bar.</summary>
    static string Short(double minutes) => minutes < 1 ? "" : minutes < 60 ? Tf($"{Math.Floor(minutes):0} د") : Tf($"{minutes / 60:0.#} س");

    /// <summary>The last seven days, a bar for each with its hours over it. Pressed, it tells what was played that day.</summary>
    FrameworkElement HomeWeek()
    {
        var today = DateTime.Now.Date;
        var mins = Enumerable.Range(0, 7).Select(i => _host.Play.On(today.AddDays(i - 6))).ToArray();
        bool any = mins.Any(m => m >= 1);
        var box = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        _homeDaysArrow = null;
        _homeBars.Clear();
        if (any)
        {
            _homeDaysArrow = new TextBlock { FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 10, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var text = new StackPanel { Orientation = Orientation.Horizontal };
            text.Children.Add(new TextBlock { Text = Tr("يوم بيوم"), FontSize = 12 });
            text.Children.Add(_homeDaysArrow);
            var more = new Button { Style = (Style)FindResource("Btn"), Content = text, Padding = new Thickness(12, 4, 12, 4), VerticalAlignment = VerticalAlignment.Top };
            more.Click += (_, _) => { _homeDaysOpen = !_homeDaysOpen; _homeDay = null; FillHomeDays(true); };
            DockPanel.SetDock(more, Dock.Right);
            head.Children.Add(more);
        }
        head.Children.Add(H2(Tr("لعبك بآخر 7 أيام")).WithMargin(0, 3, 10, 0));
        head.Children.Add(new TextBlock { Text = any ? Insights.Hours(mins.Sum()) : "", Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 4, 0, 0) });
        box.Children.Add(head);
        var bars = new UniformGrid { Columns = 7, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(-6, 0, -6, 0) };
        double max = Math.Max(60, mins.Max());
        for (int i = 0; i < 7; i++)
        {
            var day = today.AddDays(i - 6);
            var one = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            one.Children.Add(new TextBlock { Text = Short(mins[i]), FontSize = 11, FontWeight = i == 6 ? FontWeights.SemiBold : FontWeights.Normal, FlowDirection = Dir, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.NoWrap });
            var bar = new Border { Height = Math.Max(3, 66 * mins[i] / max), Width = 26, CornerRadius = new CornerRadius(5) };
            bar.SetResourceReference(Border.BackgroundProperty, i == 6 ? "MainFill" : "Bar");
            one.Children.Add(bar);
            one.Children.Add(new TextBlock { Text = i == 6 || Lang.Rtl ? DayName(day) : DayName(day)[..3], Style = (Style)FindResource("DimText"), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.NoWrap });
            var spot = new Border { Child = one, Padding = new Thickness(0, 6, 0, 6), CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Tag = day };
            if (any)
            {
                spot.Cursor = System.Windows.Input.Cursors.Hand;
                spot.MouseEnter += (_, _) => spot.SetResourceReference(Border.BackgroundProperty, "Hover");
                spot.MouseLeave += (_, _) => MarkHomeDay(spot);
                spot.MouseLeftButtonUp += (_, _) =>
                {
                    bool again = _homeDaysOpen && _homeDay == day;
                    (_homeDaysOpen, _homeDay) = (!again, again ? null : day);
                    FillHomeDays(true);
                };
            }
            _homeBars.Add(spot);
            bars.Children.Add(spot);
        }
        box.Children.Add(bars);
        if (!any) box.Children.Add(Dim(Tr("بس تلعب بيطلع هون كم ساعة لعبت كل يوم.")).WithMargin(0, 8, 0, 0));
        var card = Card(box);
        card.Margin = new Thickness(0, 0, 10, 12);
        return card;
    }

    /// <summary>For tests: as if the bar of a day was pressed.</summary>
    internal void OpenHomeDay(DateTime? day) { (_homeDaysOpen, _homeDay) = (true, day); FillHomeDays(true); }

    void MarkHomeDay(Border spot)
    {
        if (_homeDaysOpen && _homeDay is { } d && (DateTime)spot.Tag == d) spot.SetResourceReference(Border.BackgroundProperty, "PickFill");
        else spot.Background = Brushes.Transparent;
    }

    /// <summary>Every one of the seven days by itself: its hours, its games, and from when to when.</summary>
    void FillHomeDays(bool show = false)
    {
        foreach (var b in _homeBars) MarkHomeDay(b);
        if (_homeDaysArrow != null) _homeDaysArrow.Text = _homeDaysOpen ? "\uE70E" : "\uE70D";
        if (_homeDays == null) return;
        _homeDays.Visibility = _homeDaysOpen ? Visibility.Visible : Visibility.Collapsed;
        _homeDays.Child = null;
        if (!_homeDaysOpen) return;
        var dim = (Style)FindResource("DimText");
        var list = new StackPanel();
        FrameworkElement? picked = null;
        for (int i = 0; i < 7; i++)
        {
            var day = DateTime.Now.Date.AddDays(-i);
            var games = _host.Play.Day(day);
            double all = _host.Play.On(day);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var name = new StackPanel();
            name.Children.Add(new TextBlock { Text = DayName(day), FontWeight = FontWeights.SemiBold });
            name.Children.Add(new TextBlock { Text = $"{day:d/M}", Style = dim, FontSize = 11, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left });
            row.Children.Add(name);
            var what = new StackPanel();
            Grid.SetColumn(what, 1);
            row.Children.Add(what);
            if (games.Count == 0) what.Children.Add(new TextBlock { Text = Tr("ما لعبت"), Style = dim });
            else if (games.Count > 1) what.Children.Add(new TextBlock { Text = Tf($"المجموع {Insights.Hours(all)}"), Style = dim, Margin = new Thickness(0, 0, 0, 4) });
            foreach (var g in games)
            {
                var one = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var long_ = new TextBlock { Text = Insights.Hours(g.Minutes), FontWeight = FontWeights.SemiBold, Margin = new Thickness(16, 0, 0, 0) };
                DockPanel.SetDock(long_, Dock.Right);
                one.Children.Add(long_);
                string title = g.Game == "" ? Tr("لعبة") : g.Game;
                var left = new StackPanel();
                left.Children.Add(new TextBlock { Text = title, FlowDirection = UiExt.DirectionOf(title), HorizontalAlignment = HorizontalAlignment.Left, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = title });
                var times = new WrapPanel();
                foreach (var (from, to) in g.Times.Where(t => (t.To - t.From).TotalMinutes >= 1))
                    times.Children.Add(new TextBlock { Text = $"{Clock(from)} – {Clock(to)}", Style = dim, FontSize = 11, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 1, 14, 0) });
                left.Children.Add(times);
                one.Children.Add(left);
                what.Children.Add(one);
            }
            var spot = new Border { Child = row, CornerRadius = (CornerRadius)FindResource("RoundBtn"), Padding = new Thickness(12, 9, 12, games.Count == 0 ? 9 : 3), Margin = new Thickness(-12, 0, -12, 2) };
            if (day == _homeDay) { spot.SetResourceReference(Border.BackgroundProperty, "PickFill"); picked = spot; }
            list.Children.Add(spot);
        }
        _homeDays.Child = list;
        if (show) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => (picked ?? _homeDays).BringIntoView());
    }

    static string Clock(DateTime t) => t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    FrameworkElement HomeGpu()
    {
        var box = new StackPanel();
        box.Children.Add(H2(Tr("الكرت")));
        if (!_host.Gpu.Available)
        {
            box.Children.Add(new TextBlock { Text = _host.Gpu.Error ?? Tr("مو متاح"), Style = (Style)FindResource("DimText") });
            return Card(box);
        }
        _homeGpuLine = new TextBlock { Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 0, 0, 10) };
        box.Children.Add(_homeGpuLine);
        var segs = new UniformGrid { Columns = S.GpuProfiles.Count };
        for (int i = 0; i < S.GpuProfiles.Count; i++)
        {
            int idx = i;
            var rb = SegButton(Tr(S.GpuProfiles[i].Name), "homegpu", S.GpuActive == i, () =>
            {
                string r = _host.ApplyGpu(idx);
                if (_homeGpuResult != null) _homeGpuResult.Text = r.Split('\n').Any(l => l.StartsWith("✗")) ? r : Tf($"✓ «{Tr(S.GpuProfiles[idx].Name)}» على الكرت");
                UpdateHome();
            });
            segs.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb });
        }
        box.Children.Add(segs);
        _homeGpuResult = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FontSize = 12 };
        box.Children.Add(_homeGpuResult);
        var more = new Button { Style = (Style)FindResource("Btn"), Content = Tr("كل إعدادات الكرت"), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        more.Click += (_, _) => ShowPage("gpu");
        box.Children.Add(more);
        var card = Card(box);
        card.Margin = new Thickness(0, 0, 10, 12);
        return card;
    }

    void FillHomeAlerts()
    {
        if (_homeAlerts == null) return;
        _homeAlerts.Children.Clear();
        void Row(string text, string? button, string? page, bool warn = true)
        {
            var d = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            if (button != null && page != null)
            {
                var b = new Button { Style = (Style)FindResource("Btn"), Content = button, Padding = new Thickness(12, 4, 12, 4) };
                string p = page;
                b.Click += (_, _) => ShowPage(p);
                DockPanel.SetDock(b, Dock.Right);
                d.Children.Add(b);
            }
            d.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = warn ? (Brush)FindResource("Warn") : (Brush)FindResource("Text") });
            _homeAlerts.Children.Add(d);
        }
        int n = 0;
        if (_host.AvailableUpdate is { } upd && upd.Tag != S.SkipVersion) { Row(Tf($"⬆ في نسخة جديدة من Vitrio ({upd.Tag})"), Tr("شو الجديد"), "general"); n++; }
        if (!_host.PawnIoInstalled) { Row(Tr("⚠ تعريف PawnIO مو مثبّت: حرارة المعالج ومراوح البورد ما بينقروا"), Tr("شوف"), "apps"); n++; }
        if (GpuTuner.AfterburnerRunning()) { Row(Tr("⚠ MSI Afterburner شغّال وعم يتحكم بالكرت"), Tr("شوف"), "gpu"); n++; }
        if (_homeJunk > 0) { Row(Tf($"🗑 {_homeJunk} زبالة بتشتغل مع ويندوز وبرنامجها انمسح"), Tr("نظّف"), "tools"); n++; }
        if (!S.SaveAuto) { Row(Tr("💾 النسخ التلقائي لملفات الحفظ مطفي"), Tr("شغّله"), "saves"); n++; }
        if (_host.Stress.Running) { Row(Tr("🔥 اختبار الثبات شغّال"), Tr("شوف"), "gpu", false); n++; }
        if (_homeAlertCard != null) _homeAlertCard.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_homeOk == null) return;
        _homeOk.Text = n > 0 ? Tf($"في {n} بدها انتباهك") : _homeJunk < 0 ? Tr("عم شيّك…") : Tr("✓ كل شي تمام");
        _homeOk.SetResourceReference(TextBlock.ForegroundProperty, n > 0 ? "Warn" : "Text");
        _homeOk.Cursor = n > 0 ? System.Windows.Input.Cursors.Hand : null;
    }

    void UpdateHome()
    {
        if (_homeTiles.Count < 4) return;
        var hw = _host.Hw;
        bool more = _homeTrend != _host.Trend.Count; // the lines only change every ten seconds
        _homeTrend = _host.Trend.Count;
        for (int i = 0; i < _homeTiles.Count; i++)
        {
            var t = _homeTiles[i];
            var v = t.Value();
            string text = v is { } x ? t.Text(x) : "—", colour = v >= t.Hot ? "Danger" : v >= t.Warm ? "Warn" : "Text";
            if (t.Now.Text != text)
            {
                t.Now.Text = text;
                t.Now.SetResourceReference(TextBlock.ForegroundProperty, colour);
                t.Line.SetResourceReference(Spark.DotProperty, colour == "Text" ? "Accent" : colour);
            }
            var line = _host.Trend[i];
            t.TopRow.Visibility = line.Count > 1 ? Visibility.Visible : Visibility.Hidden;
            if (line.Count > 1) t.Top.Text = t.Text(Math.Max(line.Max(), v ?? 0)); // never below what's shown next to it
            if (more) t.Line.Show(line);
        }
        if (_homeGpuLine != null)
        {
            string prof = S.GpuActive >= 0 ? Tf($"المطبّق: «{Tr(S.GpuProfiles[S.GpuActive].Name)}»") : Tr("على إعداداته الأصلية");
            _homeGpuLine.Text = prof + (hw.GpuFanPct is { } f ? Tf($" · المراوح {f:0}%") : "") + (hw.GpuPower is { } w ? $" · {w:0} W" : "");
        }
    }
}
