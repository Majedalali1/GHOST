using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameHUD;

public partial class App
{
    /// <summary>--greettest &lt;folder&gt;: checks what's said, and draws the welcome picture by picture. --greetlive: shows it once and measures what it costs.</summary>
    async Task GreetTest(string dir, bool live)
    {
        Directory.CreateDirectory(dir);
        using var o = new StreamWriter(Path.Combine(dir, live ? "live.txt" : "log.txt")) { AutoFlush = true };
        int ok = 0, bad = 0;
        void Is(string what, bool good, object? got = null) { if (good) ok++; else bad++; o.WriteLine($"{(good ? "ok  " : "FAIL")} {what}{(got == null ? "" : "  → " + got)}"); }
        try
        {
            var games = GameLibrary.Scan(_settings).Where(g => !g.Missing).OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue).ToList();
            var g = games.FirstOrDefault(x => x.Name.Contains("Phantom Blade", StringComparison.OrdinalIgnoreCase)) ?? games.FirstOrDefault(x => x.Cover != null);
            var art = GameLibrary.Picture(g, g?.Exe);
            var (a, b) = Greetings.ColorsOf(art, Shade("Accent"), Shade("Accent2"));
            if (live)
            {
                using var me = Process.GetCurrentProcess();
                await Task.Delay(1500);
                me.Refresh();
                var was = me.TotalProcessorTime;
                var e = new Greeting(g?.Name ?? "GameHUD", "استمتع باللعبة يا غالي", art, a, b, 7);
                var w = new GreetWindow(e, Wallpapers.Screens()[0].Rect, true);
                var over = new TaskCompletionSource();
                w.Closed += (_, _) => over.SetResult();
                var front = Native.GetForegroundWindow();
                var clock = Stopwatch.StartNew();
                w.Show();
                await Task.Delay(1000);
                Is("doesn't take the keyboard", Native.GetForegroundWindow() == front || Native.GetForegroundWindow() != new System.Windows.Interop.WindowInteropHelper(w).Handle);
                var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                Native.GetWindowRect(h, out var r);
                var s = Wallpapers.Screens()[0].Rect;
                Is("at the top, in the middle", r.Top == s.Top && Math.Abs((r.Left + r.Right) - (s.Left + s.Right)) <= 2, $"{r.Left},{r.Top} {r.Width}×{r.Height}");
                Is("clicks go through", (Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64() & Native.WS_EX_TRANSPARENT) != 0);
                await over.Task;
                me.Refresh();
                double cpu = (me.TotalProcessorTime - was).TotalSeconds;
                Is("closes by itself", Math.Abs(clock.Elapsed.TotalSeconds - Greeting.Seconds) < 0.6, $"{clock.Elapsed.TotalSeconds:0.0} s");
                Is("costs little", cpu / clock.Elapsed.TotalSeconds / Environment.ProcessorCount < 0.08, $"{cpu:0.00} s of processor time, {100 * cpu / clock.Elapsed.TotalSeconds / Environment.ProcessorCount:0.0}% of it, {e.Drawn / Greeting.Seconds:0} pictures a second");

                // The way it goes when a game really starts: this program plays the game.
                async Task<bool> Comes(double sec)
                {
                    for (var k = Stopwatch.StartNew(); k.Elapsed.TotalSeconds < sec; await Task.Delay(100))
                        if (Windows.OfType<GreetWindow>().FirstOrDefault() is { } it) { await Task.Delay(300); it.Close(); return true; }
                    return false;
                }
                void Game(string title, bool front = true) { _gamePid = me.Id; _fg = new ForegroundInfo(front ? me.Id : 4, "game", title, s, true, front); Greet(me.Id); }
                int said = _settings.GreetSaid.Count;
                _testRun = false; // nothing is saved: Settings.NoSave
                (_settings.GreetGame, _settings.AlertsOff) = (true, true); // welcomed all the same
                Game("Some Game");
                Is("a game starts: welcomed", await Comes(6) && _settings.GreetSaid.Count >= Math.Min(12, said + 1), _settings.GreetSaid.LastOrDefault());
                Game("Some Game");
                Is("the same one again right away: not twice", !await Comes(3));
                Game("Another", front: false);
                Is("not in front yet: waits", !await Comes(2.5));
                _fg = _fg! with { Pid = me.Id, IsGame = true };
                Is("in front now: welcomed", await Comes(3));
                _settings.GreetGame = false; Game("Third");
                Is("switched off: nothing", !await Comes(2.5));
                _settings.GreetGame = true; _ = TryGreeting(s);
                Is("“try it” shows it", await Comes(6), _settings.GreetSaid.LastOrDefault());
                _testRun = true;
            }
            else
            {
                var now = new DateTime(2026, 12, 22, 21, 0, 0);
                string All(double min, DateTime? last) => string.Join(" | ", Greetings.About(min, last, now));
                Is("not in the play log: nothing claimed", All(0, null).Contains("رحلة حلوة") && !All(0, null).Contains("أول"), All(0, null));
                Is("away for 5 days", All(60, now.AddDays(-5)).Contains("5 أيام"), All(60, now.AddDays(-5)));
                Is("away for 12 days", All(60, now.AddDays(-12)).Contains("12 يوم"), All(60, now.AddDays(-12)));
                Is("away for long", All(60, now.AddDays(-80)).Contains("وينك"));
                Is("yesterday", All(60, now.AddDays(-1)).Contains("مبارح"));
                Is("just now", All(60, now.AddHours(-1)).Contains("رجعت بسرعة"));
                Is("hours", All(10 * 60 + 5, now.AddDays(-2)).Contains("10 ساعات") && All(47 * 60, now.AddDays(-2)).Contains("47 ساعة"), All(47 * 60, now.AddDays(-2)));
                var said = new List<string>();
                var rnd = new Random(1);
                bool twice = false;
                for (int i = 0; i < 400; i++) { string x = Greetings.Pick(700, now.AddDays(-4), now.AddHours(i), said, rnd); twice |= said.Contains(x); said.Add(x); if (said.Count > 12) said.RemoveAt(0); }
                Is("never the same soon", !twice);
                var log = new Dictionary<string, (double, DateTime)> { ["Phantom Blade Zero  "] = (120, now.AddDays(-3)), ["Phantom Blade Zero"] = (30, now.AddDays(-1)), ["Other"] = (5, now) };
                Is("finds the time played", GameLibrary.Played(log, "Phantom Blade Zero", "x") is { Minutes: 150 } p && p.Last == now.AddDays(-1));
                Is("a game's picture and colours", art != null, $"{g?.Name}: {art?.PixelWidth}×{art?.PixelHeight}, {Hex(a)} {Hex(b)}");

                var shows = new List<(string Name, string Line, BitmapSource? Art)> { (g?.Name ?? "GameHUD", "استمتع باللعبة يا غالي", art) };
                foreach (var other in games.Where(x => x != g).Take(1)) shows.Add((other.Name, "اشتقنالك، إلك 5 أيام ما لعبتها", GameLibrary.Picture(other, other.Exe)));
                shows.Add(("لعبة اسمها طويل كتير كتير لدرجة ما بتوسع باللوحة أبداً مهما صغّرناها", "الليل طويل، خود راحتك", null));
                for (int k = 0; k < shows.Count; k++)
                {
                    var (ca, cb) = Greetings.ColorsOf(shows[k].Art, Shade("Accent"), Shade("Accent2"));
                    var e = new Greeting(shows[k].Name, shows[k].Line, shows[k].Art, ca, cb, 7 + k);
                    string to = Path.Combine(dir, "g" + k);
                    Directory.CreateDirectory(to);
                    const double z = 1.5;
                    var size = new Size(Greeting.W, Greeting.H);
                    var saving = new List<Task>();
                    double fps = k == shows.Count - 1 ? 2 : 60;
                    for (int f = 0; f < Greeting.Seconds * fps; f++)
                    {
                        e.T = f / fps;
                        e.Measure(size); e.Arrange(new Rect(size)); e.UpdateLayout();
                        var pic = new RenderTargetBitmap((int)(size.Width * z), (int)(size.Height * z), 96 * z, 96 * z, PixelFormats.Pbgra32);
                        pic.Render(e);
                        pic.Freeze();
                        string file = Path.Combine(to, $"{f:0000}.png");
                        saving.Add(Task.Run(() => { var enc = new PngBitmapEncoder { Interlace = PngInterlaceOption.Off }; enc.Frames.Add(BitmapFrame.Create(pic)); using var s = File.Create(file); enc.Save(s); }));
                        if (saving.Count >= 24) { await Task.WhenAll(saving); saving.Clear(); }
                    }
                    await Task.WhenAll(saving);
                }
            }
        }
        catch (Exception ex) { bad++; o.WriteLine("FAIL " + ex); }
        o.WriteLine($"{ok} ok, {bad} FAIL");
        ExitApp();
    }
}
