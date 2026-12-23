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
                    var shot = await Shot(gpu, p);
                    double sheet = shot == null ? 1 : OneColour(shot);
                    Is($"{look}: {page}", sheet < .5, shot == null ? "no picture" : $"{shot.PixelWidth}x{shot.PixelHeight}{(sheet < .5 ? "" : ", empty. Is the screen asleep?")}");
                    if (shot != null) Save(shot, Path.Combine(dir, $"{page}-{look}.png"));
                }
                if (dark) await Costs(gpu, p, "with glass");
                p.Close();
                _panel = null;
            }
            _settings.Theme = "dark"; _settings.Glass = false;
            ApplyTheme();
            var flat = await Open();
            await Task.Delay(1200);
            Is("switched off: no glass", flat.GlassPieces == 0);
            if (await Shot(gpu, flat) is { } f) Save(f, Path.Combine(dir, "flat.png"));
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
            int frames = 0;
            while (sw.Elapsed.TotalSeconds < 5) { await Task.Delay(30); while (tap.Next(0, out _)) frames++; }
            me.Refresh();
            double s = sw.Elapsed.TotalSeconds;
            Is($"left alone, {how}: hardly draws", frames / s < 6, $"{frames / s:0.0} pictures a second, {(me.TotalProcessorTime - cpu).TotalSeconds / s * 100:0.0}% of one core, {me.PrivateMemorySize64 >> 20} MB");
        }

        static async Task<BitmapSource?> Shot(VideoGpu gpu, ControlPanel p)
        {
            using var tap = new WindowTap(gpu, new WindowInteropHelper(p).Handle);
            nint now = Dx.Texture(gpu.Device, tap.W, tap.H, 87, 0x28), read = Dx.Texture(gpu.Device, tap.W, tap.H, 87, 0, 3, 0x20000);
            try
            {
                bool any = false;
                for (int i = 0; i < 40 && !(any && i > 12); i++) { await Task.Delay(25); while (tap.Next(now, out _)) any = true; }
                return any ? Read(gpu, now, read, tap.W, tap.H) : null;
            }
            finally { Dx.Release(ref now); Dx.Release(ref read); }
        }

        static unsafe BitmapSource Read(VideoGpu gpu, nint now, nint read, int w, int h)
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

        static void Save(BitmapSource b, string file)
        {
            var e = new PngBitmapEncoder();
            e.Frames.Add(BitmapFrame.Create(b));
            using var f = File.Create(file);
            e.Save(f);
        }
    }
}
