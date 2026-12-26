using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace GameHUD;

/// <summary>
/// --docshots folder: the pictures of the README. Everything on them is made up: no settings, games, playtime or programs of
/// this PC, and behind the glass is one of the program's own drawings. GAMEHUD_LANG picks the language, GAMEHUD_WALLS must be a
/// folder of its own (the small pictures of the wallpapers go there). Nothing is saved and nothing is set on the PC.
/// </summary>
public partial class App
{
    HwSnapshot? _docHw;
    NetSnapshot? _docNet;

    static Settings DocSettings()
    {
        Settings.NoSave = true;
        return new Settings { FirstRun = false, Mode = DisplayMode.Always, Details = true, GpuActive = 1, InstalledAt = DateTime.Now.AddMonths(-8),
            Prayer = new() { City = new() { Name = Tr("مكة المكرمة"), Region = Tr("السعودية"), Country = "SA", Lat = 21.4266, Lng = 39.8256, Zone = "Asia/Riyadh" } } };
    }

    async Task DocShots(string dir)
    {
        Directory.CreateDirectory(dir);
        var log = new List<string>();
        try
        {
            string walls = Environment.GetEnvironmentVariable("GAMEHUD_WALLS") is { Length: > 0 } w ? w : throw new InvalidOperationException("GAMEHUD_WALLS is not set");
            Directory.CreateDirectory(walls);
            foreach (var s in Scenes.All)
                using (var from = GetResourceStream(new Uri($"pack://application:,,,/Assets/scenes/{s.Id}.jpg")).Stream)
                using (var to = File.Create(Path.Combine(walls, s.Id + ".jpg"))) from.CopyTo(to);

            string behind = Path.Combine(walls, "big-skycity.jpg"), day = Path.Combine(walls, "big-peaks.jpg"), art = Path.Combine(walls, "big-moonblade.jpg");
            foreach (var (scene, to) in new[] { ("skycity", behind), ("peaks", day), ("moonblade", art) })
                if (!File.Exists(to))
                    await Task.Run(() =>
                    {
                        using var card = new VideoGpu(Dx.Cards().First().Luid);
                        using var frames = WallFiles.Open(Scenes.Prefix + scene, card, 1920, 1080, default);
                        frames.Seek(Scenes.Find(scene)!.Seconds * .25);
                        frames.Read(out _);
                        WallFiles.Save(card, frames, 1920, 1080, to);
                    });

            var now = DateTime.Now;
            _docHw = new HwSnapshot
            {
                GpuName = "RTX 5070", GpuTemp = 64, GpuHotspot = 76, GpuLoad = 97, GpuPower = 221, GpuClock = 2790, GpuMemClock = 14201, VramUsedMB = 9318, VramTotalMB = 12227, GpuFanRpm = 1650, GpuFanPct = 52,
                CpuName = "Ryzen 5 9600X", CpuTemp = 71, CpuLoad = 38, CpuMaxCore = 74, CpuPower = 82, CpuClock = 5390, RamUsedGB = 14.2, RamTotalGB = 31.1, RamLoad = 46,
            };
            var pings = Enumerable.Range(0, 60).Select(i => (double?)Math.Round(36 + 4 * Math.Sin(i / 4.0) + i % 3)).ToList();
            _docNet = new NetSnapshot { PingMs = 38, AvgPingMs = 37, GatewayPingMs = 1, Jitter = 3, DownBps = 2.4e6, UpBps = 310e3, PingHost = "1.1.1.1", Recent = pings };

            string[] games = { "Battlefield 6", "Counter-Strike 2", "Cyberpunk 2077" };
            var rnd = new Random(7);
            var played = _sessions!.History;
            played.Clear();
            for (int k = 0; k < 16; k++)
                played.Add(new SessionStats
                {
                    Game = games[k % 3], Exe = "x" + k % 3, Start = now.AddDays(-1 - 3.5 * k), End = now.AddDays(-1 - 3.5 * k).AddMinutes(60 + rnd.Next(60)),
                    AvgFps = 140 + rnd.Next(-10, 10), Low1 = 92 + rnd.Next(-8, 8), Stutters = rnd.Next(0, 4), MaxGpuTemp = 70, MaxCpuTemp = 80, AvgGpuLoad = 96, AvgCpuLoad = 44, AvgPing = 38, MaxPing = 71,
                    GpuTempAtLoad = 65 - k * .15 + rnd.NextDouble(), CpuTempAvg = 69 - k * .1 + rnd.NextDouble(), GpuBoundPct = 62, CpuBoundPct = 24, CappedPct = 10, VramPeakPct = 81, RamPeakPct = 60, RefreshHz = 180,
                });
            _play = new PlayLog(played.OrderBy(s => s.Start).Select(s => new PlayLog.Entry { G = s.Game, S = s.Start, E = s.End })
                .Concat(new[] { (2, 48), (3, 131), (5, 74), (6, 35) }.Select(d => new PlayLog.Entry { G = "Cyberpunk 2077", S = now.Date.AddHours(20).AddDays(-d.Item1), E = now.Date.AddHours(20).AddDays(-d.Item1).AddMinutes(d.Item2) }))
                .Append(new PlayLog.Entry { G = "Cyberpunk 2077", S = now.AddMinutes(-83), E = now.AddMinutes(-4) }).ToList());
            for (int i = 0; i < 60; i++)
            {
                double warm = 1 - Math.Pow(1 - i / 59.0, 1.6), wave = Math.Sin(i / 5.0) + .5 * Math.Sin(i / 2.1);
                Trend.Add(46 + 18 * warm + wave, 57 + 14 * warm - wave, 37 + 9 * warm + wave * .5, i == 59 ? 38 : pings[i]);
            }
            _batteries.Sample = new[] { new BatteryInfo("Wireless mouse", "mouse", 82, null, false, false, "Bluetooth"), new BatteryInfo("Xbox", "pad", 24, null, false, false, "Xbox") };
            _lab.History.Clear();
            _lab.History.Add(new LabResult { Game = "Battlefield 6", Label = Lang.Rtl ? "الظلال Ultra ← High" : "Shadows: Ultra → High", At = now.AddHours(-2), A = new() { AvgFps = 124, Low1 = 81, Stutters = 2 }, B = new() { AvgFps = 142, Low1 = 96, Stutters = 1 } });
            _lab.History.Add(new LabResult { Game = "Cyberpunk 2077", Label = Lang.Rtl ? "DLSS Quality ← Balanced" : "DLSS: Quality → Balanced", At = now.AddDays(-1), A = new() { AvgFps = 98, Low1 = 71, Stutters = 1 }, B = new() { AvgFps = 117, Low1 = 84, Stutters = 1 } });
            _lab.History.Add(new LabResult { Game = "Counter-Strike 2", Label = Lang.Rtl ? "كثافة العشب" : "Grass density", At = now.AddDays(-3), A = new() { AvgFps = 311, Low1 = 188, Stutters = 0 }, B = new() { AvgFps = 314, Low1 = 190, Stutters = 0 } });

            var wl = _settings.Wall;
            foreach (var id in new[] { "aurora", "synth", "skycity", "forest", "ocean", "space" })
            {
                var s = Scenes.Find(id)!;
                wl.Items.Add(new WallItem { Id = id, Name = s.Name, File = Path.Combine(walls, id + ".jpg"), W = 2560, H = 1440, Fps = 180, Seconds = s.Seconds, Codec = "H.264", Made = "doc" });
            }
            wl.On = true;
            wl.Screens["*"] = "aurora";
            _walls!.Pretend(new() { new WallState { Id = "*", Shown = 180, Want = 180, Card = true } });

            // The HUD over a game, on its own
            _overlay!.ApplyLook(_settings);
            (_overlay.Left, _overlay.Top) = (-4000, 40);
            _overlay.Show();
            _overlay.Render(_docHw, _docNet, new FpsStats(142, 7.0, 96), "Cyberpunk 2077", _settings, null, null, null, null);
            _overlay.SavePng(Path.Combine(dir, "hud-vertical.png"));
            var low = new FpsStats(54, 18.5, 41);
            _overlay.Render(_docHw, _docNet, low, "Cyberpunk 2077", _settings, BuildFpsAdvice(54, _docHw), null, null, null);
            _overlay.SavePng(Path.Combine(dir, "hud-advice.png"));
            _settings.Layout = "Horizontal"; _settings.Details = false;
            _overlay.ApplyLook(_settings);
            _overlay.Render(_docHw, _docNet, new FpsStats(142, 7.0, 96), "Cyberpunk 2077", _settings, null, null, null, null);
            _overlay.SavePng(Path.Combine(dir, "hud-horizontal.png"));
            _overlay.Hide();
            _settings.Layout = "Vertical"; _settings.Details = true;

            ControlPanel.Sample = (new() { new LibraryGame { Source = "Steam", Id = "1", Name = Lang.Rtl ? "لعبتك" : "Your game", LastPlayed = now.AddMinutes(-4), Minutes = 3720, Hero = art } },
                new() { new("Samsung SSD 990 PRO 2TB", 97, 41, 18.4), new("WD Blue SN580 1TB", 92, 38, 26.1) });
            using var gpu = new VideoGpu(Dx.Cards().First().Luid);
            foreach (bool dark in new[] { true, false })
            {
                string look = dark ? "dark" : "light";
                _settings.Theme = look;
                ApplyTheme();
                ControlPanel.TestPicture = dark ? behind : day;
                var p = _panel = new ControlPanel(this) { Left = 140, Top = 70, Width = 1100, Height = 760, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
                p.SourceInitialized += (_, _) => Native.SetWindowPos(new System.Windows.Interop.WindowInteropHelper(p).Handle, 1 /* behind everything */, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                p.Show();
                for (int i = 0; i < 180 && p.GlassPieces < 2; i++) await Task.Delay(50);
                foreach (var page in new[] { "home", "wall", "look", "lab", "health", "sessions" })
                {
                    p.ShowPage(page);
                    await Task.Delay(700);
                    var shot = await WindowShot(gpu, p);
                    log.Add($"{look} {page}: {(shot == null ? "no picture" : OneColour(shot) > .5 ? "empty, is the screen asleep?" : "ok")}");
                    if (shot != null) SaveShot(shot, Path.Combine(dir, $"{page}-{look}.png"));
                }
                if (dark)
                {
                    var end = new SessionStats
                    {
                        Game = "Battlefield 6", Exe = "bf6", Start = now.AddMinutes(-94), End = now, AvgFps = 142, Low1 = 61, Stutters = 7, MaxGpuTemp = 71, MaxCpuTemp = 83, AvgGpuLoad = 97, AvgCpuLoad = 46, AvgPing = 38, MaxPing = 240, PingSpikes = 2, GamePing = true,
                        StutterCauses = new() { [Tf($"الهارد كان مشغول ({91.0:0}%) — غالباً اللعبة عم تحمّل")] = 4 },
                    };
                    var report = new SessionReportWindow(end, new SessionStats { Exe = "bf6", Start = now.AddDays(-1), AvgFps = 131, Low1 = 66 }, _settings) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -3000, Top = 40, ShowActivated = false };
                    report.Show();
                    await Task.Delay(1200);
                    SaveWindowPng(report, Path.Combine(dir, "report.png"));
                    report.Close();
                }
                p.Close();
                _panel = null;
            }
        }
        catch (Exception ex) { log.Add("FAIL " + ex); }
        // The phone's page is photographed by a browser: it's served until the file "done" turns up, for a minute at most.
        _settings.PhoneToken = Settings.NewToken();
        if (!_phone!.Start()) log.Add("phone: " + _phone.Error);
        File.WriteAllLines(Path.Combine(dir, "log.txt"), log);
        File.WriteAllText(Path.Combine(dir, "phone.txt"), $"http://localhost:{_settings.PhonePort}/{_settings.PhoneToken}/");
        for (int i = 0; i < 120 && !File.Exists(Path.Combine(dir, "done")); i++) await Task.Delay(500);
        ExitApp();
    }
}

public partial class ControlPanel
{
    /// <summary>Made-up games and drives for the pictures of the README: with these, a new panel doesn't look for the real ones.</summary>
    internal static (List<LibraryGame> Games, List<Insights.Disk> Disks)? Sample;
}
