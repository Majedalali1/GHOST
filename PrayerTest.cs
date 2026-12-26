using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace GameHUD;

public partial class App
{
    /// <summary>--praytest &lt;folder&gt;: chooses cities on the Alerts page as a person would, with pictures. Nothing is saved, and the PC's own place isn't written down.</summary>
    async Task PrayerTest(string dir)
    {
        Directory.CreateDirectory(dir);
        using var o = new StreamWriter(Path.Combine(dir, "log.txt")) { AutoFlush = true };
        int bad = 0;
        void Is(string what, bool good, object? got = null) { if (!good) bad++; o.WriteLine($"{(good ? "ok  " : "FAIL")} {what}{(got == null ? "" : "  → " + got)}"); }
        try
        {
            // settings of before, of someone new, and broken ones
            bool here = TimeZoneInfo.Local.Id == "Syria Standard Time";
            Is("who had Daraa's times keeps them", (Settings.Migrate(JsonSerializer.Deserialize<Settings>("{\"FirstRun\":false}")!).Prayer!.City?.Country == "SY") == here);
            Is("someone new has no city", Settings.Migrate(new Settings()).Prayer!.City == null);
            var wrong = Settings.Migrate(JsonSerializer.Deserialize<Settings>("{\"FirstRun\":false,\"Prayer\":{\"City\":{\"Name\":\"x\",\"Lat\":500},\"Way\":\"?\",\"Asr\":9,\"Shift\":[1]}}")!).Prayer!;
            Is("broken ones are put right", wrong.City == null && wrong.Way == "" && wrong.Asr == 0 && wrong.Shift.Length == 6);
            var kept = JsonSerializer.Deserialize<PrayerSettings>(JsonSerializer.Serialize(new PrayerSettings { City = PrayerCity.Daraa(), Way = "egypt", Asr = 2, Shift = new[] { 1, 0, -2, 0, 0, 3 } }))!.Clean();
            Is("they come back from the file as they were", kept.City!.Zone == "Asia/Damascus" && kept.Way == "egypt" && kept.Asr == 2 && kept.Shift[2] == -2);

            _settings.Prayer = new();
            PrayerTimes.Use(_settings.Prayer);
            Is("no reminders without a city", !PrayerTimes.Ready);
            var panel = new ControlPanel(this) { Left = -4000, Top = 40, ShowActivated = false };
            panel.Show();
            panel.ShowPage("alerts");
            await Task.Delay(1500);
            await panel.PrayerWalk(Is, (e, name) => SaveElementPng(e, Path.Combine(dir, name + ".png")));

            // every minute of a year, in places where it can go wrong: always a next one, never far, and in order
            foreach (var (name, lat, lng, zone) in new[] { ("Berlin", 52.52, 13.4, "Europe/Berlin"), ("Reykjavik", 64.14, -21.9, "Atlantic/Reykjavik"), ("Tromsø", 69.65, 18.96, "Europe/Oslo"), ("Apia", -13.83, -171.77, "Pacific/Apia"), ("Longyearbyen", 78.2, 15.6, "Europe/Oslo"), ("Sydney", -33.87, 151.2, "Australia/Sydney") })
            {
                PrayerTimes.Use(new PrayerSettings { City = new() { Name = name, Lat = lat, Lng = lng, Zone = zone } });
                int odd = 0; double gap = 0; DateTime last = default;
                for (var d = new DateTime(2026, 1, 1); d.Year < 2028; d = d.AddDays(1))
                {
                    var t = PrayerTimes.For(d);
                    for (int i = 1; i < 6; i++) if (t[i] < t[i - 1]) odd++;
                    if (t[0] <= last) odd++;
                    if (last != default) gap = Math.Max(gap, (t[0] - last).TotalHours);
                    last = t[5];
                }
                Is($"{name}: two years in order", odd == 0 && gap is > 0 and < 20, $"{odd} out of order, longest night {gap:0.0} h");
            }

            // the reminders of forty days, looked at every five seconds: ten a day, none twice, each at its minute
            foreach (var (name, lat, lng, zone) in new[] { ("Daraa", 32.62, 36.1, "Asia/Damascus"), ("Auckland", -36.85, 174.76, "Pacific/Auckland"), ("Los Angeles", 34.05, -118.24, "America/Los_Angeles"), ("Oslo in June", 59.91, 10.75, "Europe/Oslo") })
            {
                PrayerTimes.Use(new PrayerSettings { City = new() { Name = name, Lat = lat, Lng = lng, Zone = zone } });
                var said = new HashSet<string>(); var got = new List<(int, DateTime, int)>();
                var from = new DateTime(2026, name == "Oslo in June" ? 6 : 3, 1, 12, 30, 0);
                await Task.Run(() => { for (var t = from; t < from.AddDays(40); t = t.AddSeconds(5)) foreach (var d in PrayerTimes.Due(t, said)) got.Add(d); });
                Is($"{name}: reminders", Math.Abs(got.Count - 400) <= 2 && got.Distinct().Count() == got.Count && got.All(g => g.Item3 is 0 or 10) && got.All(g => g.Item1 != 1), $"{got.Count} in 40 days, {got.Count - got.Distinct().Count()} twice");
            }

            // widgets with a city and without
            var data = new WidgetData(new HwSnapshot { GpuName = "RTX 5070", GpuTemp = 64, GpuLoad = 97, CpuTemp = 71, CpuLoad = 38, RamUsedGB = 14.2, RamTotalGB = 32, RamLoad = 44 }, new NetSnapshot { PingMs = 38, DownBps = 9.4e6 }, Array.Empty<BatteryInfo>(), null);
            foreach (bool city in new[] { true, false })
            {
                PrayerTimes.Use(new PrayerSettings { City = city ? new() { Name = "كوالالمبور", Country = "MY", Lat = 3.14, Lng = 101.69, Zone = "Asia/Kuala_Lumpur" } : null });
                foreach (string kind in new[] { "Prayer", "Dashboard", "Clock", "Pill" })
                {
                    if (WidgetKinds.All.All(k => k.Id != kind)) { o.WriteLine("no kind " + kind); continue; }
                    var c = WidgetConfig.Create(kind);
                    if (kind == "Clock") c.Items = new() { "date", "prayer" };
                    var w = new WidgetView(c);
                    w.Update(data);
                    var root = new Border { Child = w, Background = System.Windows.Media.Brushes.DarkSlateGray, Padding = new Thickness(20) };
                    root.Measure(new Size(900, 900)); root.Arrange(new Rect(root.DesiredSize)); root.UpdateLayout();
                    SaveElementPng(root, Path.Combine(dir, $"w-{(city ? "city" : "none")}-{kind}.png"));
                }
            }
            panel.Close();
        }
        catch (Exception ex) { bad++; o.WriteLine("FAIL " + ex); }
        o.WriteLine(bad == 0 ? "all good" : bad + " bad");
        ExitApp();
    }
}

public partial class ControlPanel
{
    internal async Task PrayerWalk(Action<string, bool, object?> Is, Action<FrameworkElement, string> shot)
    {
        void Click(ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        IEnumerable<T> All<T>(DependencyObject from) where T : DependencyObject => LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>().SelectMany(c => (c is T t ? new[] { t } : Array.Empty<T>()).Concat(All<T>(c)));
        Button Find(string text) => All<Button>(PrayerBox).First(b => b.Content as string == text);
        async Task Wait(string what) { for (int i = 0; i < 300 && _prayNote!.Text == Tr("عم دوّر…"); i++) await Task.Delay(100); Is(what + ": answered", _prayNote!.Text != Tr("عم دوّر…"), null); await Task.Delay(200); }
        string Row() => string.Join(" ", _prayTimes!.Children.OfType<StackPanel>().Select(s => ((TextBlock)s.Children[1]).Text));

        Is("no times without a city", _prayTimes!.Visibility == Visibility.Collapsed && _prayFind!.Visibility == Visibility.Visible, null);
        shot(PageAlerts, "1-none");

        _prayName!.Text = "برل";
        Click(Find(Tr("ابحث")));
        _prayName.Text = "القاهره"; // the second search ends the first
        Click(Find(Tr("ابحث")));
        await Wait("search");
        var hits = _prayHits!.Children.OfType<Button>().ToList();
        Is("Cairo comes first", hits.Count > 1 && ((TextBlock)hits[0].Content).Text is var first && (first.Contains("القاهرة") || first.Contains("Cairo")), hits.Count);
        shot(PageAlerts, "2-hits");
        Click(hits[0]);
        await Task.Delay(300);
        Is("the city is set, with its country's way", S.Prayer!.City?.Zone == "Africa/Cairo" && PrayerTimes.Current.Id == "egypt" && _prayTimes.Children.Count == 6, Row());
        shot(PageAlerts, "3-city");

        Click(_prayMore!);
        await Task.Delay(300);
        shot(PageAlerts, "4-ways");
        string was = Row();
        All<RadioButton>(_prayWays!).First(r => r.Content as string == Tr("السعودية (أم القرى)")).IsChecked = true;
        await Task.Delay(200);
        Is("another way changes the times", S.Prayer.Way == "makkah" && Row() != was, was + "  →  " + Row());
        var before = PrayerTimes.For(PrayerTimes.Now.Date);
        All<RadioButton>(_prayWays!).First(r => r.Content as string == Tr("الحنفي (الظل قد الشي مرتين)")).IsChecked = true;
        await Task.Delay(200);
        var after = PrayerTimes.For(PrayerTimes.Now.Date);
        Is("the Hanafi Asr is later, the rest stays", (after[3] - before[3]).TotalMinutes is > 25 and < 90 && Enumerable.Range(0, 6).All(i => i == 3 || after[i] == before[i]), (after[3] - before[3]).TotalMinutes);
        var plus = All<Button>(_prayWays!).Where(b => b.Content as string == "+").ToList();
        var minus = All<Button>(_prayWays!).Where(b => b.Content as string == "−").ToList();
        for (int k = 0; k < 40; k++) Click(plus[5]);
        Click(minus[0]); Click(minus[0]);
        await Task.Delay(200);
        var moved = PrayerTimes.For(PrayerTimes.Now.Date);
        Is("minutes are added and taken off, up to 30", (moved[5] - after[5]).TotalMinutes == 30 && (moved[0] - after[0]).TotalMinutes == -2, string.Join(",", S.Prayer.Shift));
        shot(PageAlerts, "5-changed");

        Click(_prayChange!);
        _prayName.Text = "zzqqxx";
        Click(Find(Tr("ابحث")));
        await Wait("no such place");
        Is("nothing found is said", _prayHits.Children.Count == 0 && S.Prayer.City != null, _prayNote!.Text);
        _prayName.Text = "-8.65, 115.22";
        Click(Find(Tr("ابحث")));
        await Wait("coordinates");
        Is("a point on the map", _prayHits.Children.Count == 1, ((_prayHits.Children.OfType<Button>().FirstOrDefault())?.Content as TextBlock)?.Text);
        Click(_prayHits.Children.OfType<Button>().First());
        Is("a new city starts clean", S.Prayer.Way == "" && S.Prayer.Asr == 0 && S.Prayer.Shift.All(m => m == 0) && PrayerTimes.Current.Id == "asia", Row());

        Click(_prayChange!);
        Click(Find(Tr("📍 حدّد موقعي")));
        await Wait("where the PC is");
        Is("a place is offered, or it says why not", _prayHits.Children.Count == 1 || _prayNote!.Text != "", $"{_prayHits.Children.Count} offered");
        Is("nothing changes before it's clicked", S.Prayer.City?.Zone == "Asia/Makassar", S.Prayer.City?.Zone);

        Click(_prayMore!);
        Click(Find(Tr("شيل المدينة ووقّف تنبيهات الصلاة")));
        Is("without a city again", S.Prayer.City == null && !PrayerTimes.Ready && _prayTimes.Visibility == Visibility.Collapsed && _prayWays!.Visibility == Visibility.Collapsed, null);
    }
}
