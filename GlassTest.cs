using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace GameHUD;

public partial class App
{
    /// <summary>
    /// --glasstest folder [pages]: opens the panel behind all other windows, photographs that one window as the graphics card
    /// drew it (pictures made by WPF itself leave the glass out), and checks what the glass costs. Nothing is saved.
    /// GAMEHUD_GLASS: another picture to look through, "none" for the painted one.
    /// </summary>
    async Task GlassTest(string dir, string[] pages)
    {
        Directory.CreateDirectory(dir);
        var log = new List<string>();
        int bad = 0;
        void Is(string what, bool ok, object? more = null) { if (!ok) bad++; log.Add($"{(ok ? "ok  " : "FAIL")} {what}  {more}"); }
        try
        {
            Is("the graphics card can draw it", Glass.Can);
            // The icon by the clock: eleven levels, each with more liquid than the one before.
            var icons = LoadTrayLevels();
            int Liquid(Drawing.Icon i) { using var b = i.ToBitmap(); int n = 0; for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) { var c = b.GetPixel(x, y); if (c.A > 120 && c.G > 150 && c.G > c.R + 40) n++; } return n; }
            var much = icons.Select(Liquid).ToList();
            Is("tray icon fills up", much.Count == 11 && much[10] > much[0] + 20 && much.Zip(much.Skip(1)).All(p => p.Second >= p.First - 1), string.Join(" ", much));
            Is("level from the busier of the two", LevelOf(new HwSnapshot { CpuLoad = 12, GpuLoad = 97 }) == 10 && LevelOf(new HwSnapshot { CpuLoad = 52 }) == 5 && LevelOf(new HwSnapshot()) == 0);
            HomeRules(Is);
            if (Environment.GetEnvironmentVariable("GAMEHUD_GLASS") is { Length: > 0 } other) ControlPanel.TestPicture = other == "none" ? "" : other;
            using var gpu = new VideoGpu(Dx.Cards().First().Luid);
            foreach (bool dark in new[] { true, false })
            {
                string look = dark ? "dark" : "light";
                _settings.Theme = look; _settings.Glass = true;
                ApplyTheme();
                var p = await Open();
                await Till(() => p.GlassPieces > 1, 9);
                Is($"{look}: glass behind the cards", p.GlassPieces > 1, $"{p.GlassPieces} pieces, picture {(p.GlassFrom ?? "painted")}");
                foreach (var page in pages)
                {
                    p.ShowPage(page);
                    await Task.Delay(900);
                    var shot = await WindowShot(gpu, p);
                    double sheet = shot == null ? 1 : OneColour(shot);
                    Is($"{look}: {page}", sheet < .5, shot == null ? "no picture" : $"{shot.PixelWidth}x{shot.PixelHeight}{(sheet < .5 ? "" : ", empty. Is the screen asleep?")}");
                    if (shot != null) SaveShot(shot, Path.Combine(dir, $"{page}-{look}.png"));
                }
                if (dark) await Costs(gpu, p, "with glass");
                p.Close();
                _panel = null;
            }
            if (Environment.GetEnvironmentVariable("GAMEHUD_STATES") == "1") await HomeStates(gpu, dir, Is);
            _settings.Theme = "dark"; _settings.Glass = false;
            ApplyTheme();
            var flat = await Open();
            await Task.Delay(1200);
            Is("switched off: no glass", flat.GlassPieces == 0);
            if (await WindowShot(gpu, flat) is { } f) SaveShot(f, Path.Combine(dir, "flat.png"));
            await Idle(gpu, flat, "without glass"); // dragging it draws nothing at all: Windows moves the finished picture
            flat.Close();
            _panel = null;
        }
        catch (Exception ex) { bad++; log.Add("FAIL " + ex); }
        log.Add($"{log.Count(l => l.StartsWith("ok"))} ok, {bad} FAIL");
        File.WriteAllLines(Path.Combine(dir, "glass.txt"), log);
        ExitApp();

        async Task<ControlPanel> Open()
        {
            var p = _panel = new ControlPanel(this) { Left = 140, Top = 70, Width = 1100, Height = 760, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            p.SourceInitialized += (_, _) => Native.SetWindowPos(new WindowInteropHelper(p).Handle, 1 /* behind everything */, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            p.Show();
            await Task.Delay(400);
            return p;
        }

        static async Task<bool> Till(Func<bool> what, double seconds)
        {
            for (int i = 0; i < seconds * 20; i++) { if (what()) return true; await Task.Delay(50); }
            return what();
        }

        async Task Costs(VideoGpu gpu, ControlPanel p, string how)
        {
            p.ShowPage("home");
            await Task.Delay(1500);
            await Idle(gpu, p, how);
            // Dragged about: every step moves the picture under all of it.
            using var tap = new WindowTap(gpu, new WindowInteropHelper(p).Handle);
            await Task.Delay(300);
            while (tap.Next(0, out _)) { }
            var me = System.Diagnostics.Process.GetCurrentProcess();
            var cpu = me.TotalProcessorTime; var sw = System.Diagnostics.Stopwatch.StartNew();
            int steps = 0, frames = 0;
            EventHandler step = (_, _) => { p.Left = 140 + steps % 120; steps++; while (tap.Next(0, out _)) frames++; };
            CompositionTarget.Rendering += step;
            await Task.Delay(2500);
            CompositionTarget.Rendering -= step;
            me.Refresh();
            double s = sw.Elapsed.TotalSeconds, load = (me.TotalProcessorTime - cpu).TotalSeconds / s * 100;
            Is($"dragging {how} stays smooth", frames / s > 45, $"{frames / s:0} pictures and {steps / s:0} steps a second, {load:0}% of one core");
        }

        async Task Idle(VideoGpu gpu, ControlPanel p, string how)
        {
            using var tap = new WindowTap(gpu, new WindowInteropHelper(p).Handle);
            await Task.Delay(400);
            while (tap.Next(0, out _)) { }
            var me = System.Diagnostics.Process.GetCurrentProcess();
            var cpu = me.TotalProcessorTime; var sw = System.Diagnostics.Stopwatch.StartNew();
            int frames = 0; string when = "";
            while (sw.Elapsed.TotalSeconds < 5)
            {
                await Task.Delay(30);
                int n = 0;
                while (tap.Next(0, out _)) n++;
                if (n > 0) when += $" {sw.Elapsed.TotalSeconds:0.00}:{n}";
                frames += n;
            }
            me.Refresh();
            double s = sw.Elapsed.TotalSeconds;
            Is($"left alone, {how}: hardly draws", frames / s < 6, $"{frames / s:0.0} pictures a second, {(me.TotalProcessorTime - cpu).TotalSeconds / s * 100:0.0}% of one core, {me.PrivateMemorySize64 >> 20} MB{(frames / s < 6 ? "" : ", at" + when)}");
        }
    }

    /// <summary>The home page in its rarer states, a picture of each: GAMEHUD_STATES=1.</summary>
    async Task HomeStates(VideoGpu gpu, string dir, Action<string, bool, object?> Is)
    {
        var now = DateTime.Now;
        string me = Environment.ProcessPath ?? "", art = Path.Combine(dir, "art.png");
        var drawn = new System.Windows.Media.DrawingVisual();
        using (var dc = drawn.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(230, 120, 40), Color.FromRgb(40, 20, 90), 20), null, new Rect(0, 0, 960, 310));
            for (int i = 0; i < 9; i++) dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(90, 255, 240, 200)), null, new Point(80 + i * 100, 60 + i * 22), 40, 40);
        }
        var bmp = new RenderTargetBitmap(960, 310, 96, 96, PixelFormats.Pbgra32); bmp.Render(drawn);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
        using (var f = File.Create(art)) png.Save(f);

        LibraryGame G(string name, string source, string? hero, double? played, double? came, string? icon) => new() { Source = source, Id = name, Name = name, Hero = hero, Icon = icon, LastPlayed = played is { } p ? now.AddDays(-p) : null, Installed = came is { } c ? now.AddDays(-c) : null, Minutes = played == null ? 0 : 3720 };
        var states = new (string Name, double Wide, bool Dark, List<LibraryGame> Games)[]
        {
            ("new", 1100, true, new() { G("Old One", "Epic", null, 3, 90, me), G("A Brand New Game: The Very Long Subtitle Edition", "Steam", art, null, .01, null) }),
            ("noart", 1100, true, new() { G("Old One", "Epic", null, 3, 90, me) }),
            ("noart-light", 1100, false, new() { G("لعبة باسم عربي", "GOG", null, 3, 90, me) }),
            ("nothing", 1100, true, new()),
            ("narrow", 800, true, new() { G("A Brand New Game: The Very Long Subtitle Edition", "Steam", art, 1, 9, null) }),
        };
        foreach (var (name, wide, dark, games) in states)
        {
            _settings.Theme = dark ? "dark" : "light"; _settings.Glass = true;
            ApplyTheme();
            ControlPanel.Sample = (games, new());
            var p = _panel = new ControlPanel(this) { Left = 140, Top = 70, Width = wide, Height = 800, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            p.SourceInitialized += (_, _) => Native.SetWindowPos(new WindowInteropHelper(p).Handle, 1, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            p.Show();
            for (int i = 0; i < 120 && p.GlassPieces < 2; i++) await Task.Delay(50);
            await Task.Delay(700);
            var shot = await WindowShot(gpu, p);
            Is("home " + name, shot != null && OneColour(shot) < .5, null);
            if (shot != null) SaveShot(shot, Path.Combine(dir, $"state-{name}.png"));
            p.Close();
            _panel = null;
        }
        ControlPanel.Sample = null;
    }

    /// <summary>What the home page and the glass work out by themselves: which game, the last minutes, and whether text reads on any wallpaper.</summary>
    void HomeRules(Action<string, bool, object?> Is)
    {
        var now = DateTime.Now;
        LibraryGame G(string id, double? played, double? came, bool missing = false) => new() { Source = "Steam", Id = id, Name = id, LastPlayed = played is { } p ? now.AddHours(-p) : null, Installed = came is { } c ? now.AddHours(-c) : null, Missing = missing };
        string? Now(string[] running, params LibraryGame[] all) => GameLibrary.Current(all, running.Select(r => "Steam:" + r).ToHashSet())?.Id;
        var old = G("old", 5, 900); var fresh = G("fresh", null, 1); var gone = G("gone", .1, 1, true);
        Is("home: the game played last", Now(Array.Empty<string>(), G("a", 50, 900), old) == "old", null);
        Is("home: a new one comes first, until another is played", Now(Array.Empty<string>(), old, fresh) == "fresh" && fresh.New && !old.New && !G("again", 900, 1).New && Now(Array.Empty<string>(), G("old", .5, 900), fresh) == "old", null);
        Is("home: the running one before all", Now(new[] { "old" }, old, fresh) == "old", null);
        Is("home: not one whose drive is away, nor one never touched", Now(Array.Empty<string>(), gone, old) == "old" && Now(Array.Empty<string>(), G("x", null, null)) == null && Now(Array.Empty<string>()) == null, null);

        LibraryGame N(string name, string? exe = null) => new() { Source = "Steam", Id = name, Name = name, Exe = exe };
        var all = new List<LibraryGame> { N("ELDEN RING NIGHTREIGN"), N("ELDEN RING"), N("Battlefield™ 6"), N("Sekiro™: Shadows Die Twice"), N("Odd", @"C:\g\other.exe") };
        GameLibrary.Credit(all, new()
        {
            ["ELDEN RING™"] = (30, now), ["Battlefield"] = (10, now), ["Sekiro"] = (20, now), ["other"] = (7, now), ["ELDEN RING NIGHTREIGN (EAC)"] = (5, now.AddDays(-1)), ["Nobody"] = (99, now), ["6"] = (99, now),
        });
        Is("library: play time goes to the right game only", all.Select(g => (int)g.Minutes).SequenceEqual(new[] { 5, 30, 10, 20, 7 }) && all[0].LastPlayed == now.AddDays(-1), string.Join(" ", all.Select(g => $"{g.Name}={g.Minutes}")));
        var me = GameLibrary.Running(new[] { new LibraryGame { Source = "x", Id = "me", Name = "me", Dir = AppContext.BaseDirectory }, new LibraryGame { Source = "x", Id = "no", Name = "no", Dir = @"C:\no such folder" } });
        Is("library: sees what runs", me.SetEquals(new[] { "x:me" }), string.Join(" ", me));

        var t = new Trend();
        for (int i = 0; i < 100; i++) t.Add(i, i == 50 ? null : 7, double.NaN, 1);
        Is("trend: ten minutes, gaps left out", t[0].Count == 60 && t[0][0] == 40 && t[0][^1] == 99 && t[1].Count == 60 && t[2].Count == 0 && t.Count == 100, null);

        var night = new DateTime(2026, 3, 10, 23, 0, 0);
        var log = new PlayLog(new List<PlayLog.Entry> { new() { G = "g", S = night, E = night.AddHours(3) }, new() { G = "g", S = night.AddHours(20), E = night.AddHours(21) } });
        Is("play: a night is split at midnight", log.On(night.Date) == 60 && log.On(night.Date.AddDays(1)) == 180 && log.On(night.Date.AddDays(2)) == 0, $"{log.On(night.Date)} {log.On(night.Date.AddDays(1))}");

        static BitmapSource Made(int w, int h, Func<int, int, (int R, int G, int B)> at)
        {
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { var (r, g, b) = at(x, y); int o = (y * w + x) * 4; px[o] = (byte)b; px[o + 1] = (byte)g; px[o + 2] = (byte)r; }
            return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
        }
        var pictures = new (string Name, BitmapSource Pic)[]
        {
            ("white", Made(640, 360, (_, _) => (255, 255, 255))), ("black", Made(640, 360, (_, _) => (0, 0, 0))), ("grey", Made(1600, 900, (_, _) => (128, 128, 128))),
            ("half white, half black", Made(1600, 900, (x, _) => x < 800 ? (255, 255, 255) : (0, 0, 0))), ("squares", Made(1600, 900, (x, y) => (x / 40 + y / 40) % 2 == 0 ? (255, 240, 0) : (0, 20, 160))),
            ("tall and tiny", Made(90, 400, (x, y) => (y / 2, 255 - x, 90))),
        };
        foreach (bool dark in new[] { true, false })
        {
            _settings.Theme = dark ? "dark" : "light";
            ApplyTheme();
            var text = ControlPanel.GlassDim; var tint = Shade("Bg");
            double worst = 99; string at = ""; double most = 0;
            foreach (var (name, pic) in pictures)
            {
                var p = GlassPicture.From(pic, 16 / 9.0, dark);
                foreach (var part in new[] { new Rect(0, 0, 1, 1), new Rect(.02, .1, .2, .8), new Rect(.6, .6, .3, .2), new Rect(-.5, .9, 3, 3) })
                {
                    var (low, high) = p.Range(part);
                    double behind = dark ? high : low, a = Glass.TintFor(tint, text, behind, .02, 5);
                    byte M(byte c) => (byte)Math.Round((behind * (1 - a) + c / 255.0 * a) * 255);
                    double reads = Contrast(text, Color.FromRgb(M(tint.R), M(tint.G), M(tint.B)));
                    most = Math.Max(most, a);
                    if (reads < worst) (worst, at) = (reads, name);
                }
            }
            Is($"{(dark ? "dark" : "light")}: faint text reads on any wallpaper", worst >= 4.9, $"worst {worst:0.00} on {at}, most tint {most:0.00}");
        }
    }

    // ---------- one window, as the graphics card drew it ----------

    static async Task<BitmapSource?> WindowShot(VideoGpu gpu, ControlPanel p)
    {
        using var tap = new WindowTap(gpu, new WindowInteropHelper(p).Handle);
        nint now = Dx.Texture(gpu.Device, tap.W, tap.H, 87, 0x28), read = Dx.Texture(gpu.Device, tap.W, tap.H, 87, 0, 3, 0x20000);
        try
        {
            bool any = false;
            for (int i = 0; i < 40 && !(any && i > 12); i++) { await Task.Delay(25); while (tap.Next(now, out _)) any = true; }
            return any ? ReadShot(gpu, now, read, tap.W, tap.H) : null;
        }
        finally { Dx.Release(ref now); Dx.Release(ref read); }
    }

    static unsafe BitmapSource ReadShot(VideoGpu gpu, nint now, nint read, int w, int h)
    {
        Dx.Copy(gpu.Context, read, now);
        var m = Dx.Map(gpu.Context, read, 1);
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, (nint)m.Data, (int)(m.Row * h), (int)m.Row);
        b.Freeze();
        Dx.Unmap(gpu.Context, read);
        return b;
    }

    // How much of it is one and the same colour. With the screen asleep Windows draws nothing, and that's nearly all of it.
    static double OneColour(BitmapSource b)
    {
        var px = new int[b.PixelWidth * b.PixelHeight];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        return px.GroupBy(c => c).Max(g => g.Count()) / (double)px.Length;
    }

    static void SaveShot(BitmapSource b, string file)
    {
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(b));
        using var f = File.Create(file);
        e.Save(f);
    }
}
