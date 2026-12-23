using System.IO;
using System.Text.Json;

namespace GameHUD;

public partial class App
{
    /// <summary>Films some of Wallpaper Engine's wallpapers: folder, seconds, project.json…</summary>
    async Task FilmTest(string dir, string[] what)
    {
        Directory.CreateDirectory(dir);
        using var o = new StreamWriter(Path.Combine(dir, "filmtest.txt")) { AutoFlush = true };
        foreach (var project in what.Skip(1))
        {
            string to = Path.Combine(dir, Path.GetFileName(Path.GetDirectoryName(project)) + ".mp4");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var main = Wallpapers.Screens().First(s => s.Main).Rect;
                string said = await Task.Run(() => EngineFilm.Run(Wallpapers.EngineExe()!, project, to, main.Width, main.Height, double.Parse(what[0]), _ => { }, default));
                o.WriteLine($"ok   {Path.GetFileName(to)}  {(File.Exists(to) ? new FileInfo(to).Length / 1e6 : 0):0} MB  {watch.Elapsed.TotalSeconds:0.0} s  {said}");
            }
            catch (Exception ex) { o.WriteLine($"FAIL {Path.GetFileName(to)} {ex}"); }
        }
        ExitApp();
    }

    /// <summary>--wallfilm &lt;log&gt; &lt;clip&gt; &lt;project.json&gt; [&lt;already filmed.mp4&gt;]: a scene of Wallpaper Engine's into a video, then deleting. Into GAMEHUD_WALLS; the clip goes into the recycle bin as a copy.</summary>
    async void WallFilms(string log, string clip, string project, string? made)
    {
        using var o = new StreamWriter(log) { AutoFlush = true };
        int ok = 0, bad = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        void Is(string what, bool good, object? got = null) { if (good) ok++; else bad++; o.WriteLine($"{(good ? "ok  " : "FAIL")} {watch.Elapsed.TotalSeconds,5:0.0}s {what}{(got == null ? "" : "  → " + got)}"); }
        async Task<bool> Till(Func<bool> done, double seconds) { for (var end = watch.Elapsed.TotalSeconds + seconds; watch.Elapsed.TotalSeconds < end; await Task.Delay(50)) if (done()) return true; return done(); }
        var walls = new Wallpapers(_settings, a => Dispatcher.BeginInvoke(a));
        try
        {
            if (Environment.GetEnvironmentVariable("GAMEHUD_WALLS") is not { Length: > 0 }) throw new Exception("GAMEHUD_WALLS must be set: nothing goes into the user's own folders");
            var w = _settings.Wall = new WallSettings { On = true, Full = WallDo.Keep, Covered = WallDo.Keep, Open = WallDo.Keep, Sound = true, Volume = 1, OtherSound = WallDo.Keep };
            walls.FilmSeconds = double.TryParse(Environment.GetEnvironmentVariable("GAMEHUD_FILM"), out double sec) ? sec : 0;
            bool was = Wallpapers.EngineRunning();
            var pick = new WallPick("Test: a/b", project, null);
            int Files() => Directory.Exists(Wallpapers.Own) ? Directory.GetFiles(Wallpapers.Own).Length : 0;
            if (made != null)
            {
                var it = (await walls.Import(new[] { (made, (string?)pick.Name) })).Added[0];
                it.Made = "engine|" + project;
                it.Tracks = await Task.Run(() => EngineSounds.Take(project, Path.Combine(Wallpapers.Thumbs, it.Id)));
                it.Sound = it.Tracks.Count > 0;
            }
            if (made == null) using (var stop = new CancellationTokenSource())
            {
                var (none, why) = await walls.Film(pick, p => { if (p > 0.05) stop.Cancel(); }, stop.Token);
                Is("cancelled: nothing left behind", none == null && Files() == 0 && w.Items.Count == 0, why);
                Is("and Wallpaper Engine is as it was", await Till(() => Wallpapers.EngineRunning() == was, 3));
            }
            if (made == null) using (var game = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping", "-n 25 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!)
            {
                bool told = false;
                var (none, why) = await walls.Film(pick, p => { if (p > 0.05 && !told) { told = true; walls.Tell(game.Id, "Game X"); } }, default);
                Is("a game starts: over at once", told && none == null && Files() == 0 && await Till(() => Wallpapers.EngineRunning() == was, 3), why);
                Is("not during a game", (await walls.Film(pick, _ => { }, default)).Item == null);
                game.Kill();
                await game.WaitForExitAsync();
            }
            await Till(() => !walls.InGame, 3);
            double last = 0, at = watch.Elapsed.TotalSeconds;
            var (a, no) = await walls.Film(pick, p => last = p, default);
            var main = Wallpapers.Screens().Select(s => s.Rect).MaxBy(r => (long)r.Width * r.Height);
            Is("a scene becomes a video", a != null && a.W == main.Width && a.H == main.Height && a.Seconds >= (sec > 0 ? sec * 0.4 : 11) && a.Name == pick.Name, $"{watch.Elapsed.TotalSeconds - at:0} s, {a?.W}×{a?.H} @ {a?.Fps:0.##}, {a?.Seconds:0.0} s long, {(a == null ? 0 : new FileInfo(a.File).Length / 1e6):0} MB, {no} {walls.How}");
            Is("with its sounds", a!.Tracks.Count > 0 && a.Sound && a.Tracks.All(t => new FileInfo(t.File).Length > 10_000), string.Join(", ", a.Tracks.Select(t => $"{Path.GetExtension(t.File)} {t.Volume}%")));
            Is("Wallpaper Engine is as it was", Wallpapers.EngineRunning() == was);
            at = watch.Elapsed.TotalSeconds;
            Is("again: the same one, at once", (await walls.Film(pick, _ => { }, default)).Item == a && watch.Elapsed.TotalSeconds - at < 0.5);
            w.Screens["*"] = a.Id;
            walls.Begin();
            WallState? S() => walls.State.FirstOrDefault();
            Is("it plays", await Till(() => S() is { Shown: > 25 }, 8), $"{S()?.Shown:0.0} of {S()?.Want:0.0}, process {walls.Pid}, {walls.State.Count} screens, error {S()?.Error}, paused {S()?.Paused}, why: {walls.Why}, screens {string.Join(", ", w.Screens)}, id {a.Id}");
            string copy = Path.Combine(Wallpapers.Own, "delete me.mp4");
            File.Copy(clip, copy, true);
            var b = (await walls.Import(new[] { (copy, (string?)null) })).Added[0];
            w.Screens["*"] = b.Id; walls.Apply();
            await Task.Delay(1500);
            string thumb = Wallpapers.Thumb(b);
            Is("deleted while it plays", await walls.Delete(b) is null && !File.Exists(copy) && !File.Exists(thumb) && !w.Items.Contains(b), $"shown now: {w.Screens["*"] == a.Id}");
            Is("and it can come back from the bin", !w.Removed.Contains(copy));
            var tracks = a.Tracks.Select(t => t.File).ToList();
            await Task.Delay(1500);
            walls.Remove(a);
            Is("off the list only: the file stays, its sounds go", await Till(() => tracks.All(t => !File.Exists(t)), 8) && File.Exists(a.File));
            Is("Steam's own files are never deleted", !Wallpapers.CanDelete(new WallItem { File = project }));
        }
        catch (Exception ex) { bad++; o.WriteLine("FAIL " + ex); }
        walls.Dispose();
        o.WriteLine($"{ok} ok, {bad} FAIL");
        ExitApp();
    }

    /// <summary>--walllive &lt;log&gt; &lt;folder of clips&gt;: the real thing on this PC's desktop for half a minute: playing, pausing, a game coming and going, a crash.</summary>
    async void WallLive(string log, string clips)
    {
        using var o = new StreamWriter(log) { AutoFlush = true };
        int ok = 0, bad = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var walls = new Wallpapers(_settings, a => Dispatcher.BeginInvoke(a));
        void Is(string what, bool good, object? got = null) { if (good) ok++; else bad++; o.WriteLine($"{(good ? "ok  " : "FAIL")} {watch.Elapsed.TotalSeconds,5:0.0}s {what}{(got == null ? "" : "  → " + got)}"); }
        async Task<bool> Till(Func<bool> done, double seconds) { for (var end = watch.Elapsed.TotalSeconds + seconds; watch.Elapsed.TotalSeconds < end; await Task.Delay(50)) if (done()) return true; return done(); }
        int known = 0; // the last one seen, to check that it's really gone and not just forgotten
        int Mine() { if (walls!.Pid != 0) known = walls.Pid; try { using var p = System.Diagnostics.Process.GetProcessById(known); return known != 0 && !p.HasExited ? 1 : 0; } catch (ArgumentException) { return 0; } }
        try
        {
            if (Environment.GetEnvironmentVariable("GAMEHUD_WALLS") is not { Length: > 0 }) throw new Exception("GAMEHUD_WALLS must be set: nothing goes into the user's own folders"); // Gather would move the user's own videos
            string F(string n) => Path.Combine(clips, n);
            var w = _settings.Wall = new WallSettings { On = true, Full = WallDo.Keep, Covered = WallDo.Keep, Open = WallDo.Keep, Sound = true, Volume = 1, OtherSound = WallDo.Keep };
            w.Items.AddRange(new[] { "h264_1440.mp4", "t_sound.mp4", "t_20.gif", "h264_2160.mp4" }.Select((n, k) => new WallItem { Id = "i" + k, Name = n, File = F(n), Sound = n == "t_sound.mp4" }));
            w.Screens["*"] = "i0";
            WallState? S() => walls.State.FirstOrDefault();
            walls.Begin();
            Is("starts and plays", await Till(() => S() is { Shown: > 100 }, 8), S()?.Shown);
            Is("at the screen's pace", await Till(() => S() is { } s && Math.Abs(s.Shown - s.Want) < s.Want * 0.03, 4), $"{S()?.Shown:0.0} of {S()?.Want:0.0}, by the card: {S()?.Card}");
            int first = Mine();
            Is("in one process of its own", first == 1 && known != Environment.ProcessId, first);

            w.Paused = true; walls.Apply();
            Is("pause", await Till(() => S() is { Paused: true }, 3), walls.Why);
            await Task.Delay(1200);
            Is("paused means no work at all", S() is { Shown: 0 }, S()?.Shown);
            w.Paused = false; walls.Apply();
            Is("goes on", await Till(() => S() is { Paused: false, Shown: > 100 }, 4), S()?.Shown);

            Is("next one", walls.Turn(true) && w.Screens["*"] == "i1"); walls.Apply();
            Is("the one with sound plays", await Till(() => S() is { Shown: > 50 and < 70 }, 6), S()?.Shown);
            async Task<int> Heard(int without) { int n = 0; for (int k = 0; k < 14; k++, await Task.Delay(60)) if (Loudness.Others(without)) n++; return n; }
            bool others = await Heard(walls.Pid) > 0;
            int loud = 0;
            w.Volume = 12; walls.Apply(); // just loud enough for the meter
            Is("its sound is heard", others || await Till(() => S() is { Shown: > 50 }, 3) && (loud = await Heard(0)) > 10, others ? "not checked: something else is playing" : $"{loud} of 14 looks");
            w.Paused = true; walls.Apply();
            Is("frozen: silent too", others || await Till(() => !Loudness.Others(0), 4) && (loud = await Heard(0)) == 0, $"{loud} of 14 looks");
            w.Paused = false; walls.Apply();
            Is("and heard again after it", others || await Till(() => S() is { Shown: > 50 }, 4) && (loud = await Heard(0)) > 10, $"{loud} of 14 looks");
            w.Sound = false; walls.Apply();
            Is("and can be turned off", others || await Till(() => !Loudness.Others(0), 4) && (loud = await Heard(0)) == 0, $"{loud} of 14 looks");

            nint window = FindWall(walls.Pid);
            PostMessageW(window, 0x10, 0, 0); // what happens to it when Explorer restarts
            Is("its window is lost: comes back", window != 0 && await Till(() => FindWall(walls.Pid) is not 0 and var now && now != window, 8) && await Till(() => S() is { Shown: > 50 }, 5), S()?.Shown);
            w.Screens["*"] = "i2"; walls.Apply();
            Is("a GIF", await Till(() => S() is { Shown: > 18 and < 22 }, 6), S()?.Shown);
            w.Screens["*"] = "i3"; walls.Apply();
            Is("4K at 120", await Till(() => S() is { Shown: > 115 and < 125 }, 6), S()?.Shown);
            w.Limit = 60; walls.Apply();
            Is("limited to 60", await Till(() => S() is { Shown: > 57 and < 62 }, 5), S()?.Shown);

            using (var game = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping", "-n 6 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!)
            {
                walls.Tell(game.Id, "Game X");
                double at = watch.Elapsed.TotalSeconds;
                Is("a game starts: the process is gone", await Till(() => Mine() == 0, 4), $"after {watch.Elapsed.TotalSeconds - at:0.00} s, {walls.Why}");
                Is("and says so", await Till(() => walls.HeldByGame && walls.Why.Contains("Game X"), 2), walls.Why);
                walls.ShowAnyway();
                Is("“show it anyway” brings it back", await Till(() => walls.Pid != 0 && S() is { Shown: > 50 }, 6), S()?.Shown);
                await game.WaitForExitAsync();
            }
            Is("the game is over: plays", await Till(() => S() is { Shown: > 50 } && !walls.HeldByGame, 8), S()?.Shown);

            int old = walls.Pid;
            using (var p = System.Diagnostics.Process.GetProcessById(old)) p.Kill(); // the one this test started
            Is("it crashes: starts again", await Till(() => walls.Pid != 0 && walls.Pid != old && S() is { Shown: > 50 }, 12), $"{Mine()} process(es)");
            walls.Locked(true);
            Is("screen locked: off", await Till(() => Mine() == 0, 4), walls.Why);
            walls.Locked(false);
            Is("unlocked: back", await Till(() => Mine() == 1, 6));
            // Frozen while any program is open. What's open now is the user's own business: it only has to agree with that.
            w.Open = WallDo.Pause; w.Limit = 0; walls.Apply();
            await Task.Delay(1500);
            string open = Wallpapers.OpenNow();
            Is("any program open: frozen, else playing", await Till(() => S() is { } s && s.Paused == ((open = Wallpapers.OpenNow()) != "") && (s.Paused ? s.Shown == 0 : s.Shown > 50), 5), open == "" ? "nothing open, playing" : "something is open, frozen");
            w.Open = WallDo.Keep; walls.Apply();
            Is("and goes on after it", await Till(() => S() is { Paused: false, Shown: > 50 }, 5), S()?.Shown);

            // Moved to another folder while it's playing.
            string from = Path.Combine(Wallpapers.Thumbs, "a", "GameHUD"), into = Path.Combine(Wallpapers.Thumbs, "b");
            Directory.CreateDirectory(from); Directory.CreateDirectory(into);
            string was = Path.Combine(from, "Playing (2560x1440 180).mp4");
            File.Copy(F("h264_1440.mp4"), was, true);
            w.Items.Add(new WallItem { Id = "mv", Name = "Playing", File = was });
            w.Screens["*"] = "mv"; w.Limit = 0; walls.Apply();
            Is("one of the HUD's own plays", await Till(() => S() is { Shown: > 100 }, 8), S()?.Shown);
            string? no = walls.Settle(into);
            Is("another folder: always one of its own inside it", no == null && Wallpapers.Own == Path.Combine(into, "GameHUD") && walls.Elsewhere().Count == 1, $"{Wallpapers.Own} {no}");
            var (moved, why) = await walls.Gather((_, _, _) => { }, default);
            Is("moved while playing: the old file is gone", moved == 1 && why == null && !File.Exists(was) && File.Exists(w.Find("mv")!.File) && w.Find("mv")!.File.StartsWith(into) && !w.Removed.Contains(was), $"{moved} {why}");
            await Task.Delay(1500);
            Is("and it still plays", await Till(() => S() is { Shown: > 100 }, 6), S()?.Shown);
            walls.Settle("");
            w.On = false; walls.Apply();
            Is("switched off: nothing left", await Till(() => Mine() == 0, 4));
        }
        catch (Exception ex) { bad++; o.WriteLine("FAIL " + ex); }
        walls.Dispose();
        Is("nothing left running", await Till(() => Mine() == 0, 5), Mine());
        o.WriteLine($"{ok} ok, {bad} FAIL");
        ExitApp();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern nint FindWindowExW(nint parent, nint after, string? cls, string? title);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    /// <summary>The wallpaper's window, wherever Windows keeps its desktop.</summary>
    static nint FindWall(int pid)
    {
        bool Ours(nint h) { GetWindowThreadProcessId(h, out int p); return h != 0 && p == pid; }
        for (nint top = 0; (top = FindWindowExW(0, top, null, null)) != 0;)
        {
            if (FindWindowExW(top, 0, "GameHUDWallpaper", null) is var a && Ours(a)) return a;
            for (nint sub = 0; (sub = FindWindowExW(top, sub, "WorkerW", null)) != 0;) if (FindWindowExW(sub, 0, "GameHUDWallpaper", null) is var b && Ours(b)) return b;
        }
        return 0;
    }

    /// <summary>--walljobs &lt;log&gt; &lt;folder of clips&gt;: importing, measuring, making a lighter copy, Wallpaper Engine's list. Nothing on the desktop.</summary>
    async void WallJobs(string log, string clips)
    {
        using var o = new StreamWriter(log) { AutoFlush = true };
        int ok = 0, bad = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        void Is(string what, bool good, object? got = null) { if (good) ok++; else bad++; o.WriteLine($"{(good ? "ok  " : "FAIL")} {watch.Elapsed.TotalSeconds,5:0.0}s {what}{(got == null ? "" : "  → " + got)}"); }
        var walls = new Wallpapers(_settings, a => Dispatcher.BeginInvoke(a)) { Quiet = true };
        try
        {
            if (Environment.GetEnvironmentVariable("GAMEHUD_WALLS") is not { Length: > 0 }) throw new Exception("GAMEHUD_WALLS must be set: nothing goes into the user's own folders");
            var w = _settings.Wall = new WallSettings();
            var names = new[] { "t_144.mkv", "t_sound.mp4", "t_20.gif", "t_4k.png", "hevc_4320.mp4", "t_bad.mp4", "t_vp9.webm" };
            var (added, refused, had) = await walls.Import(names.Select(n => (Path.Combine(clips, n), (string?)null)).ToList());
            Is("import: six taken, the broken one refused", added.Count == 6 && refused.Count == 1 && had == 0, $"{added.Count}, {string.Join(" / ", refused)}");
            foreach (var i in added) o.WriteLine($"       {i.Name}: {i.W}×{i.H} @ {i.Fps:0.##}, {i.Codec}, {i.Seconds:0.0} s, sound {i.Sound}, picture {File.Exists(Wallpapers.Thumb(i))}");
            Is("each with a small picture", added.All(i => new FileInfo(Wallpapers.Thumb(i)) is { Exists: true, Length: > 1000 }));
            Is("the same again: nothing twice", (await walls.Import(new[] { (Path.Combine(clips, "t_144.mkv"), (string?)null) })) is { Added.Count: 0, Had: 1 });

            var big = added.First(i => i.W == 7680);
            string? error = await walls.Measure(big);
            Is("measured on every card", error == null && big.Cards.Count == w.Cards.Count && w.Cards.Count > 0, string.Join(", ", big.Cards.Select(c => $"{c.Key} {c.Value:0}")) + error);
            foreach (var g in w.Cards) o.WriteLine($"       {g.Name}: integrated {g.Integrated}, {g.MemoryMB} MB, {g.Vendor}");

            double last = 0; int steps = 0;
            var (copy, failed) = await walls.Lighter(big, 60, p => { last = p; steps++; }, default);
            Is("8K → a lighter copy", copy is { W: 2560, H: 1440 } && Math.Abs(copy.Fps - 60) < 0.1 && Math.Abs(copy.Seconds - big.Seconds) < 0.1, $"{copy?.W}×{copy?.H} @ {copy?.Fps}, {copy?.Seconds:0.00} of {big.Seconds:0.00} s, {(copy == null ? 0 : new FileInfo(copy.File).Length / 1e6):0.0} MB from {new FileInfo(big.File).Length / 1e6:0.0}, {steps} steps, {failed}");
            var (withSound, failed2) = await walls.Lighter(added.First(i => i.Name.StartsWith("t_sound")), 30, _ => { }, default);
            Is("a copy keeps its sound", withSound is { Sound: true } && Math.Abs(withSound.Fps - 30) < 0.1, $"{withSound?.W}×{withSound?.H} @ {withSound?.Fps}, sound {withSound?.Sound}, {failed2}");
            var (webm, failed3) = await walls.Lighter(added.First(i => i.Codec == "VP9"), 30, _ => { }, default);
            Is("also from webm", webm is { Sound: true }, $"sound {webm?.Sound}, {webm?.Fps}, {failed3}");
            using (var stop = new CancellationTokenSource())
            {
                int before = Directory.GetFiles(Wallpapers.Own).Length;
                var (none, why) = await walls.Lighter(big, 59, p => stop.Cancel(), stop.Token);
                Is("cancelled: nothing left behind", none == null && Directory.GetFiles(Wallpapers.Own).Length == before, why);
            }

            var (videos, _) = Wallpapers.FromEngine();
            var some = videos.Take(4).ToList();
            await walls.MakePreviews(some);
            Is("Wallpaper Engine's previews", some.All(p => File.Exists(walls.PreviewFile(p))), $"{some.Count(p => File.Exists(walls.PreviewFile(p)))} of {some.Count}");
            Is("listening for other sound works", new Func<bool>(() => { Loudness.Others(0); return true; })());
        }
        catch (Exception ex) { bad++; o.WriteLine("FAIL " + ex); }
        walls.Dispose();
        o.WriteLine($"{ok} ok, {bad} FAIL");
        ExitApp();
    }

    /// <summary>--wallmake &lt;log&gt; &lt;picture&gt;…: the ready-made ones and living pictures, on the real card, into GAMEHUD_WALLS.</summary>
    async void WallMakes(string log, string[] pictures)
    {
        using var o = new StreamWriter(log) { AutoFlush = true };
        int ok = 0, bad = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        void Is(string what, bool good, object? got = null) { if (good) ok++; else bad++; o.WriteLine($"{(good ? "ok  " : "FAIL")} {watch.Elapsed.TotalSeconds,5:0.0}s {what}{(got == null ? "" : "  → " + got)}"); }
        var walls = new Wallpapers(_settings, a => Dispatcher.BeginInvoke(a)) { Quiet = true };
        try
        {
            if (Environment.GetEnvironmentVariable("GAMEHUD_WALLS") is not { Length: > 0 }) throw new Exception("GAMEHUD_WALLS must be set: nothing goes into the user's own folders");
            var w = _settings.Wall = new WallSettings();
            var hex = Scenes.Find("hex")!;
            double last = -1; bool forward = true;
            var (a, no) = await walls.Make(hex, 720, 60, p => { forward &= p >= last; last = p; }, default);
            var (sw, sh) = Wallpapers.SceneSize(720, "same", Wallpapers.Screens());
            Is("a ready-made one", a != null && a.W == sw && a.H == sh && Math.Abs(a.Fps - 60) < 0.1 && Math.Abs(a.Seconds - hex.Seconds) < 0.05, $"{a?.W}×{a?.H} @ {a?.Fps}, {a?.Seconds} s, {(a == null ? 0 : new FileInfo(a.File).Length / 1e6):0.0} MB, {no}");
            Is("says how far it is", forward && last > 0.7, last);
            double was = watch.Elapsed.TotalSeconds;
            var (again, _) = await walls.Make(hex, 720, 60, _ => { }, default);
            Is("the second time it's there at once", again == a && watch.Elapsed.TotalSeconds - was < 0.3);
            walls.Remove(a!);
            Is("off the list, not off the disk", !w.Items.Contains(a!) && File.Exists(a!.File));
            Is("and doesn't come back by itself", await walls.Rescan() == 0 && w.Items.Count == 0, w.Items.Count);
            was = watch.Elapsed.TotalSeconds;
            var (back, _) = await walls.Make(hex, 720, 60, _ => { }, default);
            Is("asked for again: taken from the disk", back != null && back.File == a!.File && w.Items.Count == 1, $"{watch.Elapsed.TotalSeconds - was:0.0} s");
            using (var stop = new CancellationTokenSource())
            {
                int before = Directory.GetFiles(Wallpapers.Own).Length;
                was = watch.Elapsed.TotalSeconds;
                var (none, why) = await walls.Make(Scenes.Find("ocean")!, 1440, 120, p => { if (p > 0.05) stop.Cancel(); }, stop.Token);
                Is("cancelled: nothing left behind", none == null && Directory.GetFiles(Wallpapers.Own).Length == before, $"{why} {watch.Elapsed.TotalSeconds - was:0.0} s");
            }
            foreach (var p in pictures)
            {
                was = watch.Elapsed.TotalSeconds;
                var (file, error) = await walls.Try(LiveArt.Of(p, LiveArt.Usual, 1), default);
                Is($"a look at {Path.GetFileName(p)}", file != null && new FileInfo(file).Length > 50_000, $"{watch.Elapsed.TotalSeconds - was:0.0} s, {(file == null ? 0 : new FileInfo(file).Length / 1e6):0.0} MB {error}");
                if (file != null) File.Move(file, Path.Combine(Path.GetDirectoryName(log)!, "look-" + Path.GetFileNameWithoutExtension(p) + ".mp4"), true);
            }
            var art = LiveArt.Of(pictures[0], LiveArt.Usual, 1);
            var (live, no2) = await walls.Make(art, 720, 60, _ => { }, default);
            Is("a living picture", live != null && live.H == sh && Math.Abs(live.Seconds - 16) < 0.05, $"{live?.Name}, {live?.W}×{live?.H} @ {live?.Fps}, {no2}");
            var (same, _) = await walls.Make(art, 720, 60, _ => { }, default);
            Is("the same settings: the same one", same == live);
            var (other, _) = await walls.Make(LiveArt.Of(pictures[0], new[] { "rain" }, 1), 720, 60, _ => { }, default);
            Is("other settings: another one next to it", other != null && other != live && other.File != live!.File, Path.GetFileName(other?.File));
            var (gone, no3) = await walls.Make(LiveArt.Of(Path.Combine(Path.GetTempPath(), "not there.jpg"), LiveArt.Usual, 1), 720, 60, _ => { }, default);
            Is("a picture that's gone: says so", gone == null && no3 == "الصورة مو موجودة بمكانها.", no3);
            File.Copy(a!.File, Path.Combine(Wallpapers.Own, "Dropped in (1280x720 60).mp4"), true);
            Is("a file put into the HUD's folder joins by itself", await walls.Rescan() == 1 && w.Items[^1].Name == "Dropped in", w.Items[^1].Name);

            string first = Wallpapers.Own, second = Path.Combine(Wallpapers.Thumbs, "second");
            int all = w.Items.Count;
            Directory.CreateDirectory(second);
            Is("another place", walls.Settle(second) == null && Wallpapers.Own == Path.Combine(second, "GameHUD") && walls.Elsewhere().Count == all, $"{walls.Elsewhere().Count} of {all} still in the old one");
            using (var stop = new CancellationTokenSource())
            {
                var (some, why) = await walls.Gather((n, _, _) => { if (n == 2) stop.Cancel(); }, stop.Token);
                Is("stopped half way: nothing lost, nothing half", some is 1 or 2 && w.Items.Count == all && w.Items.All(i => File.Exists(i.File)) && !Directory.EnumerateFiles(second, "*.part", SearchOption.AllDirectories).Any(), $"{some}, {why}");
            }
            var (rest, no4) = await walls.Gather((_, _, _) => { }, default);
            Is("the rest follows", rest > 0 && no4 == null && walls.Elsewhere().Count == 0 && w.Items.All(i => File.Exists(i.File) && i.File.StartsWith(second)) && Directory.GetFiles(first, "*.mp4").Length == 0, $"{rest} {no4}");
            Is("nothing twice", await walls.Rescan() == 0 && w.Items.Count == all && w.Removed.Count(File.Exists) == 0, w.Items.Count);
            was = watch.Elapsed.TotalSeconds;
            var (here, _) = await walls.Make(hex, 720, 60, _ => { }, default);
            Is("still known as made", here != null && w.Items.Count == all && watch.Elapsed.TotalSeconds - was < 0.3);
            var (fresh, _) = await walls.Make(hex, 720, 120, _ => { }, default);
            Is("new ones go there", fresh?.File.StartsWith(second) == true, fresh?.File);
            string cannot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Is("a place that can't be written to: says so, nothing changes", walls.Settle(cannot) is { Length: > 0 } said4 && w.Place == Path.Combine(second, "GameHUD"), w.Place);
            w.Place = "Q:\\not there\\GameHUD"; walls.Apply();
            Is("a drive that's gone: the usual place", Directory.Exists("Q:\\") || Wallpapers.Own == first, Wallpapers.Own);
            Is("bad places are dropped", new WallSettings { Place = "abc" }.Clean().Place == "" && new WallSettings { Place = "E:\\" }.Clean().Place == "" && new WallSettings { Place = "E:\\GameHUD" }.Clean().Place == "E:\\GameHUD");
            Is("back to the usual one", walls.Settle("") == null && w.Place == "" && Wallpapers.Own == first);
        }
        catch (Exception ex) { bad++; o.WriteLine("FAIL " + ex); }
        walls.Dispose();
        o.WriteLine($"{ok} ok, {bad} FAIL");
        ExitApp();
    }

    /// <summary>--walltest &lt;log&gt;: everything about the wallpapers that needs neither a screen nor a graphics card.</summary>
    void WallTest(string log)
    {
        using var o = new StreamWriter(log) { AutoFlush = true };
        int ok = 0, bad = 0;
        void Is(string what, bool good, object? got = null) { if (good) ok++; else bad++; o.WriteLine($"{(good ? "ok  " : "FAIL")} {what}{(good ? "" : "  → " + got)}"); }

        // ---- ready-made ones and living pictures ----
        WallView Screen(int x, int y, int sw, int sh) => new($"{x},{y}", "", 0, new Native.RECT { Left = x, Top = y, Right = x + sw, Bottom = y + sh }, default, 60, x == 0);
        Is("16:9", Wallpapers.SceneSize(1440, "same", new[] { Screen(0, 0, 2560, 1440) }) == (2560, 1440));
        Is("ultrawide", Wallpapers.SceneSize(1080, "same", new[] { Screen(0, 0, 3440, 1440) }) == (2580, 1080), Wallpapers.SceneSize(1080, "same", new[] { Screen(0, 0, 3440, 1440) }));
        Is("standing screen", Wallpapers.SceneSize(1080, "same", new[] { Screen(0, 0, 1080, 1920) }) == (1080, 1920));
        Is("two screens in one, not wider than Windows reads", Wallpapers.SceneSize(1440, "span", new[] { Screen(0, 0, 2560, 1440), Screen(2560, 0, 2560, 1440) }) == (4096, 1152), Wallpapers.SceneSize(1440, "span", new[] { Screen(0, 0, 2560, 1440), Screen(2560, 0, 2560, 1440) }));
        Is("no screen: 16:9", Wallpapers.SceneSize(720, "same", Array.Empty<WallView>()) == (1280, 720));
        Is("no 8K among the ready-made ones", Scenes.Heights.Max() == 2160 && Scenes.Heights.Min() == 720 && Scenes.Speeds.Min() == 60 && Scenes.Speeds.Max() == 240);
        Is("every scene has its drawing, its picture and a kind", Scenes.All.All(s => Scenes.Source(s.Id).Contains("float3 scene(") && Scenes.Kinds.Any(k => k.Id == s.Kind) && System.Windows.Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/scenes/{s.Id}.jpg")) != null));
        Is("names and ids are used once", Scenes.All.Select(s => s.Id).Distinct().Count() == Scenes.All.Length && Scenes.All.Select(s => s.Name).Distinct().Count() == Scenes.All.Length);
        var art = LiveArt.Of(@"C:\صور\my game, 2.png", LiveArt.Usual, 1.6);
        Is("a living picture survives the trip to the other process", LiveArt.Read(art.ToString()) is { } read && read.Picture == art.Picture && read.Mask == "" && read.Fx.SequenceEqual(art.Fx), art);
        Is("a scene isn't a picture", LiveArt.Read("ocean") == null && LiveArt.Read("live:x|y") == null);
        Is("nothing chosen: nothing moves", LiveArt.Of("x", Array.Empty<string>(), 1).Fx.Where((f, i) => i is not (10 or 11 or 17)).All(f => f == 0));
        Is("every effect does something", LiveArt.Effects.All(x => !LiveArt.Of("x", new[] { x.Id }, 1).Fx.SequenceEqual(LiveArt.Of("x", Array.Empty<string>(), 1).Fx)));
        {
            // blue sky above, dark ground below, a fire in the middle of it, a sun at the upper right
            var px = new byte[320 * 180 * 4];
            for (int y = 0; y < 180; y++) for (int x = 0; x < 320; x++)
            {
                int i = (y * 320 + x) * 4; bool sun = (x - 240) * (x - 240) + (y - 40) * (y - 40) < 200, fire = Math.Abs(x - 100) < 24 && Math.Abs(y - 130) < 24;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = fire ? ((byte)20, (byte)(90 + (x * 37 + y * 53) % 90), (byte)255, (byte)255) : sun ? ((byte)255, (byte)255, (byte)255, (byte)255) : y < 90 ? ((byte)200, (byte)150, (byte)110, (byte)255) : ((byte)(20 + (x * 31 + y * 17) % 25), (byte)(20 + (x * 31 + y * 17) % 25), (byte)(20 + (x * 31 + y * 17) % 25), (byte)255);
            }
            var (m, mw, mh, lx, ly) = LiveMask.Find(px, 320, 180);
            int half = mh / 2;
            byte At(double x, double y, int c, bool lower = false) => m[(((int)(y * half) + (lower ? half : 0)) * mw + (int)(x * mw)) * 4 + c];
            Is("finds the sky, not the ground", At(0.3, 0.2, 2) > 200 && At(0.8, 0.8, 2) < 10, $"{At(0.3, 0.2, 2)}, {At(0.8, 0.8, 2)}");
            Is("finds the fire, not the sky", At(0.31, 0.72, 2, true) > 120 && At(0.3, 0.2, 2, true) < 10, $"{At(0.31, 0.72, 2, true)}, {At(0.3, 0.2, 2, true)}");
            Is("finds the sun", Math.Abs(lx - 0.75) < 0.08 && Math.Abs(ly - 0.22) < 0.1, $"{lx:0.00}, {ly:0.00}");
            Is("the ground is nearer than the sky", At(0.8, 0.95, 0) > At(0.3, 0.1, 0) + 100);
        }

        // ---- when it stops ----
        var w = new WallSettings { On = true };
        var v = new WallView("a", "", 0, default, default, 60, true);
        var calm = new WallFacts();
        WallDo Do(WallSettings s, WallFacts f, WallView x) => Wallpapers.Decide(s, f, x).Do;
        Is("nothing going on: plays", Do(w, calm, v) == WallDo.Keep);
        Is("game: all off", Do(w, calm with { Game = "X" }, v with { Full = true, Covered = true }) == WallDo.Stop);
        Is("game says which", Wallpapers.Decide(w, calm with { Game = "Phantom" }, v).Why.Contains("Phantom"));
        Is("full screen: pause", Do(w, calm, v with { Full = true, Covered = true }) == WallDo.Pause);
        Is("covered: pause", Do(w, calm, v with { Covered = true }) == WallDo.Pause);
        Is("any program open: frozen", Do(w, calm, v with { Open = "chrome" }) == WallDo.Pause);
        Is("and says which", Wallpapers.Decide(w, calm, v with { Open = "chrome" }).Why.Contains("chrome"));
        Is("set to go on: goes on", Do(new WallSettings { Open = WallDo.Keep }, calm with { Front = "chrome" }, v with { Open = "chrome" }) == WallDo.Keep);
        Is("a program's window counts, floating things don't", Wallpapers.IsApp(0x100, "Notes") && !Wallpapers.IsApp(Native.WS_EX_NOACTIVATE, "overlay") && Wallpapers.IsApp(Native.WS_EX_NOACTIVATE | 0x40000, "x") && !Wallpapers.IsApp(0, ""));
        Is("other sound: only silent", Do(w, calm with { OtherSound = true }, v) == WallDo.Mute);
        Is("battery: pause", Do(w, calm with { Battery = true }, v) == WallDo.Pause);
        Is("screen off or locked: off", Do(w, calm with { Away = true }, v) == WallDo.Stop);
        Is("strongest wins", Do(w, calm with { Battery = true, OtherSound = true, Game = "X" }, v) == WallDo.Stop);
        Is("paused by hand", Do(new WallSettings { Paused = true }, calm, v) == WallDo.Pause);
        Is("game set to go on: goes on", Do(new WallSettings { Game = WallDo.Keep, Full = WallDo.Keep, Covered = WallDo.Keep, Open = WallDo.Keep }, calm with { Game = "X" }, v with { Full = true, Covered = true, Open = "X" }) == WallDo.Keep);
        var rules = new WallSettings { Rules = { new() { App = "blender", Do = WallDo.Stop }, new() { App = "vlc", Front = true, Do = WallDo.Mute } } };
        Is("rule: open", Do(rules, calm with { Running = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Blender" } }, v) == WallDo.Stop);
        Is("rule: not open", Do(rules, calm with { Running = new HashSet<string>() }, v) == WallDo.Keep);
        Is("rule: in front", Do(rules, calm with { Front = "VLC", Running = new HashSet<string>() }, v) == WallDo.Mute);
        Is("rule: open but not in front", Do(rules, calm with { Front = "x", Running = new HashSet<string> { "vlc" } }, v) == WallDo.Keep);

        // ---- is the desktop hidden ----
        Native.RECT Sc(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };
        Is("open on this screen only", Wallpapers.On(Sc(100, 100, 900, 700), Sc(0, 0, 2560, 1440)) && !Wallpapers.On(Sc(100, 100, 900, 700), Sc(2560, 0, 4480, 1080)) && !Wallpapers.On(Sc(-8, 0, 2568, 1440), Sc(2560, 0, 4480, 1080)));
        Native.RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };
        foreach (var (sw, sh, bar) in new[] { (1280, 720, 48), (1920, 1080, 48), (2560, 1440, 48), (3840, 2160, 96), (7680, 4320, 144) })
        {
            var work = R(0, 0, sw, sh - bar);
            string n = $"{sw}×{sh}: ";
            Is(n + "empty desktop", !Wallpapers.Hidden(work, new()));
            Is(n + "maximized", Wallpapers.Hidden(work, new() { R(-8, -8, sw + 8, sh - bar + 8) }));
            Is(n + "two halves", Wallpapers.Hidden(work, new() { R(-7, 0, sw / 2 + 7, sh - bar + 7), R(sw / 2 - 7, 0, sw + 7, sh - bar + 7) }));
            Is(n + "one half", !Wallpapers.Hidden(work, new() { R(0, 0, sw / 2, sh - bar) }));
            Is(n + "a big window that isn't all of it", !Wallpapers.Hidden(work, new() { R(sw / 12, sh / 12, sw, sh) }));
        }
        Is("second screen on the left", Wallpapers.Hidden(R(-1920, 0, 0, 1040), new() { R(-1928, -8, 8, 1048) }) && !Wallpapers.Hidden(R(-1920, 0, 0, 1040), new() { R(0, 0, 2560, 1440) }));

        // ---- which card ----
        var big = new GpuInfo("Big", 1, false, 8000, "NVIDIA"); var small = new GpuInfo("Small", 2, true, 512, "AMD");
        var cards = new List<(string, long)> { ("Big", 1), ("Small", 2) };
        WallSettings C(string card) => new() { Card = card, Cards = { big, small } };
        WallItem I(double fps, params (string, double)[] m) => new() { Fps = fps, Cards = m.ToDictionary(x => x.Item1, x => x.Item2) };
        long Pick(string card, WallItem i, long own, Func<long, bool>? slow = null, List<(string, long)>? have = null) => Wallpapers.Choose(C(card), i, have ?? cards, own, slow ?? (_ => false));
        Is("auto: the screen's card", Pick("auto", I(60), 2) == 2 && Pick("auto", I(60), 1) == 1);
        Is("auto: laptop, small one is enough", Pick("auto", I(60, ("Big", 600), ("Small", 110)), 2) == 2);
        Is("auto: laptop, small one isn't", Pick("auto", I(120, ("Big", 600), ("Small", 110)), 2) == 1);
        Is("auto: seen being slow", Pick("auto", I(120), 2, l => l == 2) == 1);
        Is("auto: neither can: the better one", Pick("auto", I(240, ("Big", 180), ("Small", 29)), 2) == 1);
        Is("auto: faster than the file counts", Pick("auto", new() { Fps = 60, Speed = 2, Cards = new() { ["Big"] = 600, ["Small"] = 110 } }, 2) == 1);
        Is("integrated: as chosen, even if slower", Pick("integrated", I(120, ("Small", 50)), 1) == 2);
        Is("a card by name", Pick("Big", I(60), 2) == 1);
        Is("a card that's gone: the screen's", Pick("Old card", I(60), 2) == 2);
        Is("integrated, but there's none", Wallpapers.Choose(new() { Card = "integrated", Cards = { big } }, I(60), new() { ("Big", 1) }, 1, _ => false) == 1);
        Is("one card only, too slow: still that one", Pick("auto", I(240, ("Small", 29)), 2, l => true, new() { ("Small", 2) }) == 2);

        // ---- which wallpaper ----
        string dir = Path.Combine(Path.GetTempPath(), "gamehud-walltest-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            string F(string n) { string p = Path.Combine(dir, n); File.WriteAllText(p, "x"); return p; }
            var s = new Settings();
            var walls = new Wallpapers(s, a => a()) { Quiet = true };
            s.Wall.Items.AddRange(new[] { "a.mp4", "b.webm", "c.gif" }.Select(n => new WallItem { Id = n[..1], Name = n, File = F(n) }));
            s.Wall.Screens["*"] = "a";
            var seen = new List<string?>();
            for (int k = 0; k < 4; k++) { walls.Turn(true); seen.Add(s.Wall.Screens["*"]); }
            Is("next goes round", string.Join("", seen) == "bcab", string.Join("", seen));
            s.Wall.Items[1].Turn = false;
            s.Wall.Screens["*"] = "a";
            walls.Turn(false);
            Is("one that isn't in the rotation is skipped", s.Wall.Screens["*"] == "c");
            File.Delete(s.Wall.Items[0].File);
            Is("the only other one is gone: stays", !walls.Turn(false) && s.Wall.Screens["*"] == "c");
            s.Wall.Shuffle = true; s.Wall.Items[1].Turn = true;
            Is("shuffle never repeats the same one", Enumerable.Range(0, 20).All(_ => { string? b = s.Wall.Screens["*"]; walls.Turn(true); return s.Wall.Screens["*"] != b; }));
            walls.Remove(s.Wall.Items[2]);
            Is("removing the one that's up puts up another", s.Wall.Find(s.Wall.Screens["*"]) != null);
            Is("removing keeps the file", File.Exists(Path.Combine(dir, "c.gif")));
            Is("each: a screen without its own gets the common one", new WallSettings { Layout = "each", Items = { new() { Id = "q", File = "q" } }, Screens = { ["*"] = "q" } }.On_("other")?.Id == "q");

            Directory.CreateDirectory(Path.Combine(dir, "sub", "deep"));
            F(@"sub\one.MP4"); F(@"sub\deep\two.png"); F(@"sub\notes.txt");
            var found = Wallpapers.Expand(new[] { Path.Combine(dir, "sub"), Path.Combine(dir, "sub", "one.MP4"), Path.Combine(dir, "nope") });
            Is("folder: videos and pictures inside, each once", found.Count == 2, string.Join(",", found));
        }
        finally { try { foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) File.Delete(f); foreach (var d in new[] { @"sub\deep", "sub", "" }) Directory.Delete(Path.Combine(dir, d)); } catch (Exception ex) { o.WriteLine("left behind: " + ex.Message); } }

        // ---- settings ----
        var broken = JsonSerializer.Deserialize<WallSettings>("""{"Items":[null,{"File":""},{"File":"C:\\v\\x.mp4","Speed":99,"Brightness":-900,"Fit":7,"Cards":null}],"Layout":"?","Card":"","Limit":-5,"Quality":3,"Rules":[{"App":""}],"Screens":null,"Folders":null}""")!.Clean();
        Is("damaged settings are put right", broken.Items.Count == 1 && broken.Items[0] is { Speed: 2, Brightness: -100, Fit: WallFit.Fill, Name: "x" } x1 && x1.Id != "" && broken is { Layout: "same", Card: "auto", Limit: 0, Quality: 25, Rules.Count: 0 } && broken.Screens != null);
        var full = new WallSettings { On = true, Card = "Big", Cards = { big, small }, Rules = { new() { App = "x", Front = true, Do = WallDo.Mute } }, Items = { new() { Id = "1", Name = "n", File = "f", Cards = { ["Big"] = 5 }, Fit = WallFit.Fit } }, Screens = { ["*"] = "1" } };
        string once = JsonSerializer.Serialize(full);
        Is("settings survive saving", JsonSerializer.Serialize(JsonSerializer.Deserialize<WallSettings>(once)!.Clean()) == once);
        long born = Wallpapers.Born(Environment.ProcessId);
        Is("a game is known by its number and its start", born != 0 && Wallpapers.Alive(Environment.ProcessId, born) && Wallpapers.Alive(Environment.ProcessId, 0) && !Wallpapers.Alive(Environment.ProcessId, born - 1));
        Is("off until the user turns it on", !new Settings().Wall.On && !new Settings().Wall.Sound);

        var (videos, drawn) = Wallpapers.FromEngine();
        o.WriteLine($"     open now: {string.Join(", ", Wallpapers.OpenAll())}");
        o.WriteLine($"     Wallpaper Engine here: {videos.Count} videos, {drawn.Count} others, {videos.Count(p => p.Preview != null)} with a preview");
        Is("Wallpaper Engine's files are really there", videos.Concat(drawn).All(p => File.Exists(p.File)));
        foreach (var m in Wallpapers.Screens()) o.WriteLine($"     screen {m.Rect.Width}×{m.Rect.Height} @ {m.Hz}, work {m.Work.Height}, main {m.Main}, id {(m.Id.Length > 12 ? "ok" : m.Id)}");
        o.WriteLine($"{ok} ok, {bad} FAIL");
    }
}
