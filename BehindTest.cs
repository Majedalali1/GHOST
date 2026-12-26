using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameHUD;

public partial class App
{
    /// <summary>
    /// --behindtest folder: does the glass take the colours of the windows behind the panel, how soon, and what does it cost; do the
    /// menus look like the panel; what the home page tells of each day. Only windows made here are ever looked at, never the
    /// user's, and the play time is made up. GAMEHUD_GLASS: the wallpaper to use. Nothing is saved.
    /// </summary>
    async Task BehindTest(string dir)
    {
        Directory.CreateDirectory(dir);
        var log = new List<string>();
        int bad = 0;
        void Is(string what, bool ok, object? more = null) { if (!ok) bad++; log.Add($"{(ok ? "ok  " : "FAIL")} {what}  {more}"); }
        var mine = new List<Window>();
        try
        {
            var now = DateTime.Now;
            DateTime At(int back, double hour) => now.Date.AddDays(-back).AddHours(hour);
            PlayLog.Entry P(string g, int back, double hour, double minutes) => new() { G = g, S = At(back, hour), E = At(back, hour).AddMinutes(minutes) };
            _play = new PlayLog(new() { P("Game A", 0, 0, Math.Min(38, now.TimeOfDay.TotalMinutes)), P("Game A", 1, 20.25, 131), P("Game B: The Long Name of a Second One", 1, 15, 48), P("Game A", 1, 23.5, 62), P("Game B: The Long Name of a Second One", 3, 18, 74),
                P("لعبة ثالثة", 3, 21, 35), P("Game A", 4, 16.5, 191), P("Game C", 6, 19.1, 22), P("Game A", 6, 19.6, 12), P("Game A", 6, 19.85, 25) });
            var d1 = _play.Day(At(1, 0)); var d6 = _play.Day(At(6, 0));
            Is("a day: its games, the most played first", d1.Count == 2 && d1[0].Game == "Game A" && Math.Abs(d1[0].Minutes - 161) < .01 && Math.Abs(d1.Sum(g => g.Minutes) - _play.On(At(1, 0))) < .01, string.Join(" | ", d1.Select(g => $"{g.Game} {g.Minutes:0}")));
            Is("a day: a night ends at midnight and goes on the next day", d1[0].Times.Count == 2 && d1[0].Times[1].To == At(0, 0) && _play.Day(At(0, 0))[0].Times[0].From == At(0, 0));
            Is("a day: opened again within minutes is one stretch", d6.First(g => g.Game == "Game A").Times.Count == 1 && Math.Abs(d6.First(g => g.Game == "Game A").Minutes - 37) < .01);
            Is("a day without a game is empty", _play.Day(At(2, 0)).Count == 0 && _play.Day(At(5, 0)).Count == 0);

            if (Environment.GetEnvironmentVariable("GAMEHUD_GLASS") is { Length: > 0 } wall) ControlPanel.TestPicture = wall;
            ControlPanel.Sample = (new() { new LibraryGame { Source = "Steam", Id = "1", Name = Lang.Rtl ? "لعبتك" : "Your game", LastPlayed = now.AddMinutes(-40), Minutes = 3720, Hero = ControlPanel.TestPicture } }, new());
            Is("this Windows can do it", GlassBehind.Can);
            using var gpu = new VideoGpu(Dx.Cards().First().Luid);
            foreach (bool dark in new[] { true, false })
            {
                if (Environment.GetEnvironmentVariable("GAMEHUD_LOOK") is { Length: > 0 } only && only != (dark ? "dark" : "light")) continue;
                string look = dark ? "dark" : "light";
                _settings.Theme = look; _settings.Glass = true; _settings.GlassWindows = true;
                ApplyTheme();
                GlassBehind.Only = new();
                var p = _panel = new ControlPanel(this) { Left = 140, Top = 70, Width = 1100, Height = 800, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
                p.SourceInitialized += (_, _) => Below(p);
                p.Show();
                await Till(() => p.GlassPieces > 1 && p.Behind != null, 9);
                await Task.Delay(700);
                Is($"{look}: nothing behind it, only the wallpaper", p.Behind?.Count == 0);
                var plain = await Shot("wallpaper");

                // A page as a browser shows it, over the whole panel
                var page = Open(100, 40, 1240, 900, Page());
                await Seen(1);
                var white = await Shot("page");
                Is($"{look}: takes the colours of the window behind", Off(plain, white) > 12, $"{Off(plain, white):0.0} of 255 from the wallpaper's");
                Reads($"{look}: writing reads over a white page");

                // Dark and coloured ones, partly over each other, with the wallpaper between
                page.Hide();
                var red = Open(60, 300, 560, 520, new Border { Background = B("#C81E1E") });
                var blue = Open(480, 90, 700, 420, new Border { Background = B("#1457D9") });
                await Seen(2);
                var two = await Shot("two");
                Is($"{look}: red below on the left, blue on the right", two != null && Part(two, .03, .55, .16, .4).R > Part(two, .03, .55, .16, .4).B + 25 && Part(two, .6, .15, .3, .3).B > Part(two, .6, .15, .3, .3).R + 25, two == null ? "" : $"{Part(two, .03, .55, .16, .4)} {Part(two, .6, .15, .3, .3)}");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                ((Border)blue.Content).Background = B("#12A150");
                bool turned = await Till(() => p.GlassNow!.Average(new Rect(.35, .15, .1, .1)) is var c && c.G > c.B + 15, 4);
                Is($"{look}: follows a window that changes", turned, $"after {sw.ElapsedMilliseconds} ms");
                red.Hide(); blue.Hide();
                bool none = await Till(() => p.Behind!.Count == 0, 3);
                await Settled();
                double left = Off(plain, await Shot("gone"));
                Is($"{look}: gone when they close", none && left < 3, $"{left:0.0}");

                // An old-fashioned window of another program, that's then ended from one moment to the next
                using (var other = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -Command -") { RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true, UseShellExecute = false })!)
                {
                    other.StandardInput.WriteLine("Add-Type -ReferencedAssemblies System.Windows.Forms,System.Drawing 'public class Quiet : System.Windows.Forms.Form { protected override bool ShowWithoutActivation { get { return true; } } }'; $f = New-Object Quiet; $f.FormBorderStyle = 'None'; $f.ShowInTaskbar = $false; $f.StartPosition = 'Manual'; $f.SetBounds(150, 150, 1500, 900); $f.BackColor = [System.Drawing.Color]::FromArgb(220, 120, 0); $f.Add_Shown({ [Console]::Out.WriteLine($f.Handle.ToInt64()) }); $f.SendToBack(); [System.Windows.Forms.Application]::Run($f)");
                    other.StandardInput.Close();
                    string? handle; nint h = 0;
                    while ((handle = await other.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20))) != null && !nint.TryParse(handle, out h)) { }
                    if (h != 0)
                    {
                        Native.SetWindowPos(h, 1, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                        GlassBehind.Only!.Add(h);
                        await Seen(1);
                        var c = p.GlassNow!.Average(new Rect(.15, .2, .3, .3));
                        Is($"{look}: another program's window, in its own colour", c.R > c.G + 15 && c.G > c.B + 15, c);
                    }
                    else Is($"{look}: another program's window", false, handle);
                    other.Kill();
                    Is($"{look}: gone when that program is ended", await Till(() => p.Behind!.Count == 0, 3), p.Behind!.Count);
                }

                page.Show(); Below(page);
                await Seen(1);
                if (dark)
                {
                    await Cost("a still window behind", 5);
                    var film = Open(200, 100, 900, 600, new Border { Background = B("#C81E1E") });
                    Below(page); // the film lies over the page
                    await Seen(2);
                    int n = 0;
                    EventHandler paint = (_, _) => { n++; ((Border)film.Content).Background = new SolidColorBrush(Color.FromRgb((byte)(128 + 127 * Math.Sin(n / 30.0)), 40, (byte)(128 + 127 * Math.Cos(n / 41.0)))); };
                    CompositionTarget.Rendering += paint;
                    await Cost("a film running behind", 40);
                    // A game runs: one look, and nothing after it
                    _gamePid = 4;
                    p.Behind!.Game = true;
                    await Task.Delay(1500);
                    int had = p.Behind.Shown;
                    await Task.Delay(2000);
                    Is("with a game open: it stops looking", p.Behind.Count == 0 && p.Behind.Shown == had, $"{p.Behind.Shown - had} looks in 2 s");
                    p.Behind.Wake();
                    Is("with a game open: one more look when the panel comes to the front", await Till(() => p.Behind.Shown > had, 3) && await Till(() => p.Behind.Count == 0, 3), $"{p.Behind.Shown - had}");
                    _gamePid = 0;
                    p.Behind.Game = false;
                    CompositionTarget.Rendering -= paint;
                    film.Close();
                    await Seen(1);

                    // Windows' yellow frame round a window that's looked at: a small one of our own, in front for a moment
                    var small = new Window { Left = 40, Top = 40, Width = 260, Height = 180, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, Topmost = true, Background = B("#3040A0") };
                    small.Show();
                    using (var tap = new WindowTap(gpu, new WindowInteropHelper(small).Handle, 2, true))
                    {
                        await Task.Delay(500);
                        Native.GetWindowRect(new WindowInteropHelper(small).Handle, out var r);
                        using var bmp = new System.Drawing.Bitmap(r.Width, r.Height);
                        using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(r.Left, r.Top, 0, 0, bmp.Size);
                        int yellow = 0;
                        for (int x = 0; x < r.Width; x++) for (int y = 0; y < r.Height; y++) { var c = bmp.GetPixel(x, y); if (c.R > 180 && c.G > 130 && c.B < 90) yellow++; }
                        Is("no yellow frame round it", yellow == 0, $"{yellow} points");
                    }
                    small.Close();
                }

                await Opens(p, look);

                // Day by day
                page.Hide();
                p.OpenHomeDay(At(1, 0));
                await Task.Delay(900);
                await Shot("days");
                Is($"{look}: nobody touched the panel meanwhile", !p.IsActive && !p.IsMouseOver);
                foreach (var w in mine) w.Close();
                mine.Clear();
                p.Close();
                _panel = null;

                Window Open(double x, double y, double wide, double high, UIElement what)
                {
                    var w = new Window { Left = x, Top = y, Width = wide, Height = high, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, Content = what, Background = Brushes.White };
                    w.SourceInitialized += (_, _) => { GlassBehind.Only!.Add(new WindowInteropHelper(w).Handle); Below(w); };
                    mine.Add(w);
                    w.Show();
                    Below(w);
                    return w;
                }
                async Task Seen(int n) { Is($"{look}: sees {n}", await Till(() => p.Behind!.Count == n, 4), p.Behind!.Count); await Settled(); }
                async Task<bool> Settled() { int s = -1; for (int i = 0; i < 20 && s != p.Behind!.Shown; i++) { s = p.Behind.Shown; await Task.Delay(300); } return true; }
                async Task<BitmapSource?> Shot(string? name)
                {
                    var b = await WindowShot(gpu, p);
                    if (b != null && name != null) SaveShot(b, Path.Combine(dir, $"{name}-{look}.png"));
                    return b;
                }
                void Reads(string what)
                {
                    var (low, high) = p.GlassNow!.Range(new Rect(0, 0, 1, 1));
                    var text = ControlPanel.GlassDim; var tint = Shade("Bg");
                    double behind = dark ? high : low, a = Glass.TintFor(tint, text, behind, .02, 5);
                    byte M(byte c) => (byte)Math.Round((behind * (1 - a) + c / 255.0 * a) * 255);
                    double reads = Contrast(text, Color.FromRgb(M(tint.R), M(tint.G), M(tint.B)));
                    Is(what, reads >= 4.9, $"{reads:0.00}, tint {a:0.00}");
                }
                async Task Cost(string how, double most)
                {
                    await Task.Delay(1200);
                    using var tap = new WindowTap(gpu, new WindowInteropHelper(p).Handle);
                    await Task.Delay(300);
                    while (tap.Next(0, out _)) { }
                    var me = System.Diagnostics.Process.GetCurrentProcess();
                    var cpu = me.TotalProcessorTime; var sw = System.Diagnostics.Stopwatch.StartNew();
                    int frames = 0, looks = p.Behind!.Shown;
                    while (sw.Elapsed.TotalSeconds < 4) { await Task.Delay(15); while (tap.Next(0, out _)) frames++; }
                    me.Refresh();
                    double s = sw.Elapsed.TotalSeconds, load = (me.TotalProcessorTime - cpu).TotalSeconds / s * 100;
                    Is($"cost with {how}", frames / s < most, $"{frames / s:0.0} pictures a second, {(p.Behind.Shown - looks) / s:0.0} looks, {load:0.0}% of one core, {me.PrivateMemorySize64 >> 20} MB");
                }
            }

            if (Environment.GetEnvironmentVariable("GAMEHUD_LOOK") is null or "" or "flat")
            {
                // Without glass: the same menus as plain cards, and nothing is looked at
                _settings.Theme = "dark"; _settings.Glass = false;
                ApplyTheme();
                var p = _panel = new ControlPanel(this) { Left = 140, Top = 70, Width = 860, Height = 800, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
                p.SourceInitialized += (_, _) => Below(p);
                p.Show();
                await Task.Delay(1200);
                Is("flat: looks at nothing", p.Behind == null && p.GlassPieces == 0);
                await Opens(p, "flat");
                p.OpenHomeDay(null);
                await Task.Delay(700);
                if (await WindowShot(gpu, p) is { } b) SaveShot(b, Path.Combine(dir, "days-flat.png"));
                p.Close();
                _panel = null;
            }

            async Task Opens(ControlPanel p, string look)
            {
            var menu = p.LangMenu();
            menu.StaysOpen = true;
            p.SearchPopup.StaysOpen = p.ColorPopup.StaysOpen = true;
            foreach (var (name, open, what) in new (string, Action<bool>, Visual)[]
            {
                ("menu", on => menu.IsOpen = on, menu),
                ("search", on => { p.SearchBox.Text = on ? (Lang.Rtl ? "لون" : "colour") : ""; p.SearchPopup.IsOpen = on; }, p.SearchPopup.Child),
                ("colours", on => { p.ColorPopup.PlacementTarget = p.SearchBox; p.ColorPopup.IsOpen = on; }, p.ColorPopup.Child),
            })
            {
                open(true);
                await Task.Delay(700);
                var back = await WindowShot(gpu, p);
                if (PresentationSource.FromVisual(what) is HwndSource src && back != null && await ShotOf(src.Handle) is { } over)
                {
                    Native.GetWindowRect(src.Handle, out var r); Native.GetWindowRect(new WindowInteropHelper(p).Handle, out var w);
                    int px = r.Left - w.Left - (w.Width - back.PixelWidth) / 2, py = r.Top - w.Top;
                    var v = new DrawingVisual();
                    using (var dc = v.RenderOpen()) { dc.DrawImage(back, new Rect(0, 0, back.PixelWidth, back.PixelHeight)); dc.DrawImage(over, new Rect(px, py, over.PixelWidth, over.PixelHeight)); }
                    var all = new RenderTargetBitmap(back.PixelWidth, back.PixelHeight, 96, 96, PixelFormats.Pbgra32);
                    all.Render(v);
                    SaveShot(all, Path.Combine(dir, $"{name}-{look}.png"));
                    Is($"{look}: {name} opens", over.PixelWidth > 100, $"{r.Width}x{r.Height}");
                }
                else Is($"{look}: {name} opens", false);
                open(false);
            }
            }
        }
        catch (Exception ex) { bad++; log.Add("FAIL " + ex); }
        foreach (var w in mine) try { w.Close(); } catch (Exception) { }
        log.Add($"{log.Count(l => l.StartsWith("ok"))} ok, {bad} FAIL");
        File.WriteAllLines(Path.Combine(dir, "behind.txt"), log);
        ExitApp();

        static SolidColorBrush B(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
        static void Below(Window w) => Native.SetWindowPos(new WindowInteropHelper(w).Handle, 1, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

        static async Task<bool> Till(Func<bool> what, double seconds)
        {
            for (int i = 0; i < seconds * 20; i++) { if (what()) return true; await Task.Delay(50); }
            return what();
        }

        // A made-up web page: a coloured bar, headings, lines of text and two pictures.
        static UIElement Page()
        {
            var all = new DockPanel { Background = Brushes.White };
            var bar = new Border { Background = B("#7A1FA2"), Height = 74, Child = new TextBlock { Text = "A MADE-UP PAGE", FontSize = 30, Foreground = Brushes.White, Margin = new(30, 16, 0, 0) } };
            DockPanel.SetDock(bar, Dock.Top);
            all.Children.Add(bar);
            var text = new StackPanel { Margin = new(40, 20, 40, 0) };
            for (int i = 0; i < 30; i++)
            {
                if (i == 4 || i == 15) text.Children.Add(new Border { Background = B(i == 4 ? "#FF8A00" : "#0A9BD8"), Height = 170, Width = 520, HorizontalAlignment = i == 4 ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new(0, 10, 0, 10) });
                text.Children.Add(new TextBlock { Text = $"Line {i}: words that nobody should be able to read through the glass of the panel in front of them.", FontSize = 19, Foreground = Brushes.Black, Margin = new(0, 5, 0, 5) });
            }
            all.Children.Add(text);
            return all;
        }

        static Color Part(BitmapSource b, double x, double y, double w, double h)
        {
            var r = new Int32Rect((int)(x * b.PixelWidth), (int)(y * b.PixelHeight), (int)(w * b.PixelWidth), (int)(h * b.PixelHeight));
            var px = new byte[r.Width * r.Height * 4];
            b.CopyPixels(r, px, r.Width * 4, 0);
            long R = 0, G = 0, Bl = 0; int n = px.Length / 4;
            for (int i = 0; i < px.Length; i += 4) { Bl += px[i]; G += px[i + 1]; R += px[i + 2]; }
            return Color.FromRgb((byte)(R / n), (byte)(G / n), (byte)(Bl / n));
        }

        // How far two pictures of the panel are from each other, in broad squares.
        static double Off(BitmapSource? a, BitmapSource? b)
        {
            if (a == null || b == null) return 0;
            double sum = 0;
            for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
            {
                Color c = Part(a, x / 8.0, y / 8.0, .12, .12), d = Part(b, x / 8.0, y / 8.0, .12, .12);
                sum += Math.Abs(c.R - d.R) + Math.Abs(c.G - d.G) + Math.Abs(c.B - d.B);
            }
            return sum / 192;
        }
    }

    static async Task<BitmapSource?> ShotOf(nint window)
    {
        using var gpu = new VideoGpu(Dx.Cards().First().Luid);
        using var tap = new WindowTap(gpu, window);
        nint now = Dx.Texture(gpu.Device, tap.W, tap.H, 87, 0x28), read = Dx.Texture(gpu.Device, tap.W, tap.H, 87, 0, 3, 0x20000);
        try
        {
            bool any = false;
            for (int i = 0; i < 40 && !(any && i > 12); i++) { await Task.Delay(25); while (tap.Next(now, out _)) any = true; }
            return any ? Read() : null;
        }
        finally { Dx.Release(ref now); Dx.Release(ref read); }

        unsafe BitmapSource Read()
        {
            Dx.Copy(gpu.Context, read, now);
            var m = Dx.Map(gpu.Context, read, 1);
            var b = BitmapSource.Create(tap.W, tap.H, 96, 96, PixelFormats.Pbgra32, null, (nint)m.Data, (int)(m.Row * tap.H), (int)m.Row);
            b.Freeze();
            Dx.Unmap(gpu.Context, read);
            return b;
        }
    }
}
