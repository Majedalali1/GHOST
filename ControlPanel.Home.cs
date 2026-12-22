using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace GameHUD;

/// <summary>The home page: the PC at a glance, the last game, the card's profile, and anything that needs you.</summary>
public partial class ControlPanel
{
    readonly List<TextBlock> _homeTiles = new();
    TextBlock? _homeGpuLine, _homeGpuResult;
    StackPanel? _homeAlerts;
    int _homeJunk = -1;

    void BuildHome()
    {
        HomePage.Children.Clear();
        _homeTiles.Clear();
        bool was = _loading;
        _loading = true;

        int h = DateTime.Now.Hour;
        HomePage.Children.Add(new TextBlock { Text = h < 12 ? Tr("صباح الخير") : h < 18 ? Tr("أهلين") : Tr("مسا الخير"), Style = (Style)FindResource("H1") });
        var sum = _host.Play.Summarize();
        double today = sum.Buckets.FirstOrDefault(b => b.Label == Tr("اليوم"))?.Minutes ?? 0, week = sum.Buckets.FirstOrDefault(b => b.Label == Tr("آخر 7 أيام"))?.Minutes ?? 0;
        HomePage.Children.Add(new TextBlock
        {
            Text = (today >= 1 ? Tf($"لعبت اليوم {Insights.Hours(today)}") : Tr("ما لعبت شي اليوم لسا")) + (week >= 1 ? Tf($"، وهالأسبوع {Insights.Hours(week)}.") : "."),
            Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 0, 0, 16),
        });

        // At a glance
        var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 14) };
        foreach (var label in new[] { Tr("حرارة الكرت"), Tr("حرارة المعالج"), Tr("الرام"), Tr("البنق") })
        {
            var val = new TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = NumSide, Text = "—" };
            var box = new StackPanel();
            box.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("DimText") });
            box.Children.Add(val);
            tiles.Children.Add(new Border { Background = (Brush)FindResource("Card"), BorderBrush = (Brush)FindResource("Stroke"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 0, 10, 0), Child = box });
            _homeTiles.Add(val);
        }
        HomePage.Children.Add(tiles);

        var cols = new UniformGrid { Columns = 2 };
        cols.Children.Add(HomeLastGame());
        cols.Children.Add(HomeGpu());
        HomePage.Children.Add(cols);

        // Things that need you
        var alerts = new StackPanel();
        alerts.Children.Add(H2(Tr("شو في جديد")));
        _homeAlerts = new StackPanel();
        alerts.Children.Add(_homeAlerts);
        HomePage.Children.Add(Card(alerts));
        FillHomeAlerts();
        if (_homeJunk < 0)
            Task.Run(() => StartupApps.List().Count(i => i.Broken)).ContinueWith(t => Dispatcher.Invoke(() =>
            {
                _homeJunk = t.IsCompletedSuccessfully ? t.Result : 0;
                FillHomeAlerts();
            }));

        _loading = was;
        UpdateHome();
    }

    FrameworkElement HomeLastGame()
    {
        var box = new StackPanel();
        box.Children.Add(H2(Tr("آخر لعبة")));
        var body = new StackPanel();
        box.Children.Add(body);
        void Fill()
        {
            body.Children.Clear();
            var g = _games?.Where(x => !x.Missing && x.LastPlayed != null).OrderByDescending(x => x.LastPlayed).FirstOrDefault();
            if (g == null)
            {
                body.Children.Add(new TextBlock { Text = _games == null ? Tr("عم دوّر على الألعاب…") : Tr("ما في ألعاب لسا."), Style = (Style)FindResource("DimText") });
                return;
            }
            var row = new DockPanel();
            var art = LoadArt(g.Cover, 160);
            if (art != null)
            {
                var img = new Border { Width = 64, Height = 96, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 12, 0), Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill } };
                DockPanel.SetDock(img, Dock.Left);
                row.Children.Add(img);
            }
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = g.Name, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock { Text = Tr(g.Source) + (g.Minutes >= 1 ? $" · {(g.Minutes >= 60 ? Tf($"{g.Minutes / 60:0.#} ساعة") : Tf($"{g.Minutes:0} د"))}" : "") + (g.LastPlayed != null ? " · " + Ago(g.LastPlayed.Value) : ""), Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 2, 0, 10) });
            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            var play = new Button { Style = (Style)FindResource("Primary"), Content = Tr("▶  العب"), Padding = new Thickness(16, 6, 16, 6) };
            play.Click += (_, _) => { try { GameLibrary.Launch(g); play.Content = Tr("عم تفتح…"); } catch { } };
            var lib = new Button { Style = (Style)FindResource("Btn"), Content = Tr("المكتبة"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
            lib.Click += (_, _) => ShowPage("library");
            btns.Children.Add(play); btns.Children.Add(lib);
            info.Children.Add(btns);
            row.Children.Add(info);
            body.Children.Add(row);
        }
        Fill();
        if (_games == null && !_scanning)
        {
            _scanning = true;
            var play = _host.Play;
            Task.Run(() => { var g = GameLibrary.Scan(S, play); return (g, GameLibrary.Running(g)); }).ContinueWith(t => Dispatcher.Invoke(() =>
            {
                _scanning = false;
                if (t.IsCompletedSuccessfully) { _games = t.Result.Item1; _runningGames = t.Result.Item2; } else _games ??= new();
                Fill();
            }));
        }
        var card = Card(box);
        card.Margin = new Thickness(0, 0, 10, 14);
        return card;
    }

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
            segs.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = new CornerRadius(8), Margin = new Thickness(2), Child = rb });
        }
        box.Children.Add(segs);
        _homeGpuResult = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FontSize = 12 };
        box.Children.Add(_homeGpuResult);
        var more = new Button { Style = (Style)FindResource("Btn"), Content = Tr("كل إعدادات الكرت"), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        more.Click += (_, _) => ShowPage("gpu");
        box.Children.Add(more);
        var card = Card(box);
        card.Margin = new Thickness(0, 0, 0, 14);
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
        if (_host.AvailableUpdate is { } upd && upd.Tag != S.SkipVersion) { Row(Tf($"⬆ في نسخة جديدة من GameHUD ({upd.Tag})"), Tr("شو الجديد"), "general"); n++; }
        if (!_host.PawnIoInstalled) { Row(Tr("⚠ تعريف PawnIO مو مثبّت: حرارة المعالج ومراوح البورد ما بينقروا"), Tr("شوف"), "apps"); n++; }
        if (GpuTuner.AfterburnerRunning()) { Row(Tr("⚠ MSI Afterburner شغّال وعم يتحكم بالكرت"), Tr("شوف"), "gpu"); n++; }
        if (_homeJunk > 0) { Row(Tf($"🗑 {_homeJunk} زبالة بتشتغل مع ويندوز وبرنامجها انمسح"), Tr("نظّف"), "tools"); n++; }
        if (!S.SaveAuto) { Row(Tr("💾 النسخ التلقائي لملفات الحفظ مطفي"), Tr("شغّله"), "saves"); n++; }
        if (_host.Stress.Running) { Row(Tr("🔥 اختبار الثبات شغّال"), Tr("شوف"), "gpu", false); n++; }
        if (n == 0) Row(_homeJunk < 0 ? Tr("عم شيّك…") : Tr("✓ كل شي تمام"), null, null, false);
    }

    void UpdateHome()
    {
        if (_homeTiles.Count < 4) return;
        var hw = _host.Hw;
        var net = _host.Net;
        _homeTiles[0].Text = hw.GpuTemp is { } gt ? $"{gt:0}°" : "—";
        _homeTiles[1].Text = hw.CpuTemp is { } ct ? $"{ct:0}°" : "—";
        _homeTiles[2].Text = hw.RamTotalGB > 0 ? $"{hw.RamLoad}%" : "—";
        _homeTiles[3].Text = net.PingMs is { } p ? $"{p:0} ms" : "—";
        if (_homeGpuLine != null)
        {
            string prof = S.GpuActive >= 0 ? Tf($"المطبّق: «{Tr(S.GpuProfiles[S.GpuActive].Name)}»") : Tr("على إعداداته الأصلية");
            _homeGpuLine.Text = prof + (hw.GpuFanPct is { } f ? Tf($" · المراوح {f:0}%") : "") + (hw.GpuPower is { } w ? $" · {w:0} W" : "");
        }
    }
}
