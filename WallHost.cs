using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace GameHUD;

/// <summary>One wallpaper on one screen (or across all of them), as the HUD asks for it.</summary>
public sealed class WallScreen
{
    public string Id { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }
    public double Hz { get; set; } = 60;
    public string File { get; set; } = "";
    public long Luid { get; set; }
    public WallFit Fit { get; set; }
    public double Speed { get; set; } = 1;
    public int Brightness { get; set; }
    public int Contrast { get; set; }
    public int Saturation { get; set; }
    /// <summary>Most frames per second (0 = as many as the screen shows).</summary>
    public int Limit { get; set; }
    /// <summary>Percent of the screen's resolution it's drawn at.</summary>
    public int Quality { get; set; } = 100;
    public bool Paused { get; set; }
    /// <summary>0 = silent.</summary>
    public int Volume { get; set; }
    /// <summary>Sounds that go on by themselves, apart from the video.</summary>
    public List<WallTrack> Tracks { get; set; } = new();
    public double Start { get; set; }
    /// <summary>For tests: a small window of its own (this wide) and not the desktop.</summary>
    public int Window { get; set; }

    public bool SamePlace(WallScreen o) => (X, Y, W, H, Hz, File, Luid, Limit, Quality, Window) == (o.X, o.Y, o.W, o.H, o.Hz, o.File, o.Luid, o.Limit, o.Quality, o.Window);
}

public sealed class WallAsk
{
    public string Do { get; set; } = "";
    public int N { get; set; }
    public List<WallScreen>? Screens { get; set; }
    public string File { get; set; } = "";
    public string To { get; set; } = "";
    public long Luid { get; set; }
    public int W { get; set; }
    public int H { get; set; }
    public double Fps { get; set; }
    /// <summary>How long to film, 0 = as usual.</summary>
    public double Seconds { get; set; }
}

public sealed class WallState
{
    public string Id { get; set; } = "";
    /// <summary>Frames shown in the last second, and how many it should have been.</summary>
    public double Shown { get; set; }
    public double Want { get; set; }
    public double At { get; set; }
    public bool Card { get; set; }
    public bool Paused { get; set; }
    public string? Error { get; set; }
    /// <summary>For tests: how many screen refreshes passed between frames → how often.</summary>
    public Dictionary<int, int>? Gaps { get; set; }
}

public sealed class WallSaid
{
    public string What { get; set; } = "";
    public int N { get; set; }
    public List<WallState>? Screens { get; set; }
    public VideoInfo? Info { get; set; }
    public List<GpuInfo>? Cards { get; set; }
    public double Fps { get; set; }
    public bool Card { get; set; }
    public List<WallTrack>? Tracks { get; set; }
    /// <summary>For tests: how the filming went.</summary>
    public string? How { get; set; }
    public string? Error { get; set; }
}

/// <summary>The wallpaper process: takes orders from the HUD line by line, and ends with it.</summary>
public static class WallHost
{
    static readonly Dictionary<string, WallPlayer> Players = new();
    static readonly object Gate = new(), Out = new();
    static Stream _out = Stream.Null;
    static readonly ConcurrentDictionary<int, CancellationTokenSource> Jobs = new();
    public static bool Testing;

    public static int Run()
    {
        _out = Console.OpenStandardOutput();
        using var orders = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var status = new Timer(_ => Report(), null, 1000, 1000);
        Say(new() { What = "hello" });
        while (orders.ReadLine() is { } line) // null: the HUD is gone
        {
            if (line == "") continue;
            WallAsk? ask;
            try { ask = JsonSerializer.Deserialize<WallAsk>(line); } catch (JsonException) { continue; }
            if (ask == null) continue;
            if (ask.Do == "show") Show(ask.Screens ?? new());
            else if (ask.Do == "test") Testing = true;
            else if (ask.Do == "bye") break;
            else if (ask.Do == "cancel") { if (Jobs.TryGetValue(ask.N, out var c)) c.Cancel(); }
            else
            {
                var stop = Jobs[ask.N] = new();
                _ = Task.Run(() => { Job(ask, stop.Token); Jobs.TryRemove(ask.N, out _); });
            }
        }
        foreach (var j in Jobs.Values) j.Cancel();
        for (int k = 0; k < 20 && !Jobs.IsEmpty; k++) Thread.Sleep(100); // each cleans up after itself
        lock (Gate) { foreach (var p in Players.Values) p.Quit(); foreach (var p in Players.Values) p.Join(); Players.Clear(); }
        return 0;
    }

    public static void Say(WallSaid what)
    {
        byte[] line = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(what) + "\n");
        lock (Out) try { _out.Write(line); _out.Flush(); } catch (IOException) { }
    }

    static void Show(List<WallScreen> screens)
    {
        lock (Gate)
        {
            var old = new List<WallPlayer>();
            foreach (var id in Players.Keys.Where(k => screens.All(s => s.Id != k)).ToList()) { old.Add(Players[id]); Players.Remove(id); }
            foreach (var s in screens)
            {
                if (Players.TryGetValue(s.Id, out var p))
                {
                    if (p.Asked.SamePlace(s) && p.Alive) { p.Change(s); continue; }
                    old.Add(p); // stays up until the new one has its first frame
                }
                var now = Players[s.Id] = new WallPlayer(s);
                var before = old.LastOrDefault(o => o.Asked.Id == s.Id);
                if (before != null) { old.Remove(before); now.Replaces(before); }
            }
            foreach (var p in old) p.Quit();
        }
    }

    static void Report()
    {
        List<WallState> all;
        lock (Gate)
        {
            if (Players.Count == 0) return;
            foreach (var (id, p) in Players.ToList())
                if (!p.Alive && p.Error == null) { p.Quit(); Players[id] = new WallPlayer(p.Now()); } // Explorer restarted and took our window with it
            all = Players.Values.Select(p => p.State()).ToList();
        }
        Say(new() { What = "status", Screens = all });
    }

    static void Grab(WallAsk ask)
    {
        using var gpu = new VideoGpu(ask.Luid);
        using var src = WallFiles.Open(ask.File, gpu, ask.W, ask.H, new(WallFit.Stretch));
        for (int i = 0; i <= (int)ask.Fps; i++) src.Read(out _); // that frame, counted from 0
        WallFiles.Save(gpu, src, ask.W, ask.H, ask.To);
    }

    static void Job(WallAsk ask, CancellationToken stop)
    {
        var said = new WallSaid { What = "done", N = ask.N };
        try
        {
            switch (ask.Do)
            {
                case "cards": said.Cards = Dx.Gpus(); break;
                case "probe": said.Info = WallFiles.Probe(ask.File, ask.To, ask.Luid, ask.W, ask.H); break;
                case "measure": (said.Fps, said.Card) = VideoFile.Measure(ask.File, ask.Luid, ask.W, ask.H, 0.7, stop); break;
                case "convert":
                    WallConvert.Run(ask.File, ask.To, ask.Luid, ask.W, ask.H, ask.Fps, p => Say(new() { What = "step", N = ask.N, Fps = p }), stop);
                    break;
                case "scene":
                    WallConvert.Make(LiveArt.Read(ask.File) != null ? LiveArt.Scene : Scenes.Find(ask.File) ?? throw new FileNotFoundException(ask.File), LiveArt.Read(ask.File), ask.To, ask.Luid, ask.W, ask.H, ask.Fps, p => Say(new() { What = "step", N = ask.N, Fps = p }), stop);
                    break;
                case "film":
                    said.How = EngineFilm.Run(Wallpapers.EngineExe() ?? throw new FileNotFoundException("wallpaper64.exe"), ask.File, ask.To, ask.W, ask.H, ask.Seconds > 0 ? ask.Seconds : EngineFilm.Filmed, p => Say(new() { What = "step", N = ask.N, Fps = p }), stop);
                    try { said.Tracks = EngineSounds.Take(ask.File, Path.Combine(Path.GetDirectoryName(ask.To)!, Path.GetFileNameWithoutExtension(ask.To))); } catch (Exception) { } // silent, then
                    break;
                case "grab" when Testing: Grab(ask); break;
                default: said.Error = "?"; break;
            }
        }
        catch (OperationCanceledException) { said.Error = Tr("انلغت."); }
        catch (Exception ex) { said.Error = ex.Message; }
        Say(said);
    }
}

/// <summary>The windows behind the desktop icons. All of them belong to one thread that does nothing but answer Windows.</summary>
static unsafe class Desktop
{
    [StructLayout(LayoutKind.Sequential)] struct WndClass { public uint Size, Style; public delegate* unmanaged<nint, uint, nint, nint, nint> Proc; public int ClsExtra, WndExtra; public nint Instance, Icon, Cursor, Brush, Menu, Name, IconSm; }
    [StructLayout(LayoutKind.Sequential)] struct Msg { public nint Hwnd; public uint Message; public nint W, L; public uint Time; public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowW(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowExW(nint parent, nint after, string cls, string? title);
    [DllImport("user32.dll")] static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nint w, nint l, uint flags, uint ms, out nint result);
    [DllImport("user32.dll")] static extern bool EnumWindows(delegate* unmanaged<nint, nint, int> see, nint state);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] static extern ushort RegisterClassExW(WndClass* c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern nint CreateWindowExW(uint ex, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint hwnd, int how);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern int MapWindowPoints(nint from, nint to, Point* p, uint count);
    [DllImport("user32.dll")] static extern bool RedrawWindow(nint hwnd, nint rect, nint region, uint flags);
    [DllImport("user32.dll")] static extern int GetMessageW(Msg* m, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern nint DispatchMessageW(Msg* m);
    [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint thread, uint msg, nint w, nint l);
    [DllImport("user32.dll")] static extern bool PeekMessageW(Msg* m, nint hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern nint DefWindowProcW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint GetModuleHandleW(string? name);

    const string Class = "GameHUDWallpaper";
    static readonly ConcurrentQueue<Action> Work = new();
    static uint _thread;
    static readonly object Gate = new();

    [UnmanagedCallersOnly]
    static nint Proc(nint hwnd, uint msg, nint w, nint l) => msg switch
    {
        0x0014 => 1,   // WM_ERASEBKGND: nothing to erase
        0x0084 => -1,  // WM_NCHITTEST: clicks go to what's behind
        0x0021 => 3,   // WM_MOUSEACTIVATE: never takes the focus
        _ => DefWindowProcW(hwnd, msg, w, l),
    };

    static T On<T>(Func<T> what)
    {
        lock (Gate)
            if (_thread == 0)
            {
                using var ready = new ManualResetEventSlim();
                new Thread(() =>
                {
                    Msg m;
                    PeekMessageW(&m, 0, 0, 0, 0); // gives the thread its queue
                    fixed (char* name = Class)
                    {
                        var c = new WndClass { Size = (uint)sizeof(WndClass), Proc = &Proc, Instance = GetModuleHandleW(null), Name = (nint)name };
                        RegisterClassExW(&c);
                    }
                    _thread = GetCurrentThreadId();
                    ready.Set();
                    while (GetMessageW(&m, 0, 0, 0) > 0)
                        if (m.Hwnd == 0) { while (Work.TryDequeue(out var a)) a(); }
                        else DispatchMessageW(&m);
                }) { IsBackground = true, Name = "windows" }.Start();
                ready.Wait();
            }
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Work.Enqueue(() => { try { done.SetResult(what()); } catch (Exception ex) { done.SetException(ex); } });
        PostThreadMessageW(_thread, 0x8000, 0, 0);
        return done.Task.GetAwaiter().GetResult();
    }

    [ThreadStatic] static nint _found;

    [UnmanagedCallersOnly]
    static int SeeTop(nint top, nint state)
    {
        if (FindWindowExW(top, 0, "SHELLDLL_DefView", null) == 0) return 1;
        _found = FindWindowExW(0, top, "WorkerW", null); // the one right behind the icons
        return 0;
    }

    /// <summary>What the wallpaper goes into, and the window it goes right behind (0 = in front of its neighbours).</summary>
    static (nint Parent, nint After, bool Raised) Place()
    {
        nint progman = FindWindowW("Progman", null);
        if (progman == 0) return default; // no desktop: Explorer isn't running
        bool raised = ((long)Native.GetWindowLongPtr(progman, Native.GWL_EXSTYLE) & 0x200000) != 0; // Windows 11 24H2 and later
        for (int go = 0; ; go++)
        {
            if (raised)
            {
                nint worker = FindWindowExW(progman, 0, "WorkerW", null);
                if (worker != 0 && IsWindowVisible(worker)) return (worker, 0, true);
            }
            else
            {
                _found = 0;
                EnumWindows(&SeeTop, 0);
                if (_found != 0) return (_found, 0, false);
            }
            if (go == 4) return (progman, FindWindowExW(progman, 0, "SHELLDLL_DefView", null), raised);
            if (go == 0) SendMessageTimeoutW(progman, 0x052C, 0xD, 1, 0, 1000, out _); // asks Explorer for the layer behind the icons
            else Thread.Sleep(50);
        }
    }

    public static nint Open(WallScreen s) => On(() =>
    {
        nint instance = GetModuleHandleW(null);
        if (s.Window > 0)
        {
            nint t = CreateWindowExW(0x08000088, Class, "GameHUD test", 0x80000000, s.X, s.Y, s.Window, s.Window * s.H / Math.Max(1, s.W), 0, 0, instance, 0); // no focus, no taskbar button, on top
            return t;
        }
        var (parent, after, raised) = Place();
        if (parent == 0) return 0;
        var at = new Point { X = s.X, Y = s.Y };
        MapWindowPoints(0, parent, &at, 1);
        nint w = CreateWindowExW(raised ? 0x08280000u : 0x08000000u, Class, "", 0x40000000 | 0x04000000, at.X, at.Y, s.W, s.H, parent, 0, instance, 0);
        if (w == 0) return 0;
        if (raised) SetLayeredWindowAttributes(w, 0, 255, 2);
        Native.SetWindowPos(w, after, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        return w;
    });

    public static void Reveal(nint hwnd) => On(() => ShowWindow(hwnd, 8)); // without taking the focus

    public static void Close(nint hwnd) => On(() =>
    {
        if (!IsWindow(hwnd)) return false;
        nint parent = GetParent(hwnd);
        DestroyWindow(hwnd);
        if (parent != 0) RedrawWindow(parent, 0, 0, 0x85); // Windows' own picture comes back
        return true;
    });

    [DllImport("user32.dll")] static extern nint GetParent(nint hwnd);
}

/// <summary>Plays one wallpaper on a thread of its own, in step with the screen.</summary>
sealed unsafe class WallPlayer
{
    [StructLayout(LayoutKind.Sequential)] struct SwapDesc { public uint W, H, Format; public int Stereo; public uint Samples, Quality, Usage, Buffers, Scaling, Effect, Alpha, Flags; }

    [DllImport("kernel32.dll")] static extern nint CreateWaitableTimerExW(nint security, nint name, uint flags, uint access);
    [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(nint timer, long* due, int period, nint proc, nint arg, bool resume);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(nint h, uint ms);

    static readonly Guid SwapChain2 = new("a8be2ac4-199f-4946-b331-79599fb98de7"), DxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c"),
        Factory2 = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0"), Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    volatile bool _quit;
    WallScreen _want;
    volatile bool _changed;
    volatile nint _hwnd;
    WallPlayer? _before;

    long _shown;
    double _expect, _at;
    bool _card, _opened;
    readonly Dictionary<int, int> _gaps = new();
    long _reportShown, _reportAt = Stopwatch.GetTimestamp();

    public WallScreen Asked => _want;
    public string? Error { get; private set; }
    public bool Alive => !_opened || _hwnd != 0 && Desktop.IsWindow(_hwnd);

    public WallPlayer(WallScreen s)
    {
        _want = s;
        _thread = new Thread(Run) { IsBackground = true, Name = "wallpaper " + s.Id };
        _thread.Start();
    }

    public void Replaces(WallPlayer old) { _before = old; if (_opened && _shown > 0) DropBefore(); }
    void DropBefore() { var b = Interlocked.Exchange(ref _before, null); b?.Quit(); }

    public void Change(WallScreen s) { _want = s; _changed = true; _wake.Set(); }
    public void Quit() { _quit = true; _wake.Set(); }
    public void Join() => _thread.Join(3000);

    /// <summary>The same wallpaper from where it is now.</summary>
    public WallScreen Now() { var s = JsonSerializer.Deserialize<WallScreen>(JsonSerializer.Serialize(_want))!; s.Start = _at; return s; }

    public WallState State()
    {
        long now = Stopwatch.GetTimestamp(), shown = Interlocked.Read(ref _shown);
        double seconds = (now - _reportAt) / (double)Stopwatch.Frequency;
        var s = new WallState { Id = _want.Id, Shown = seconds > 0 ? (shown - _reportShown) / seconds : 0, Want = _expect, At = _at, Card = _card, Paused = _want.Paused, Error = Error };
        (_reportShown, _reportAt) = (shown, now);
        if (WallHost.Testing) lock (_gaps) s.Gaps = new(_gaps);
        return s;
    }

    void Run()
    {
        try
        {
            for (int fails = 0; !_quit;)
            {
                try { Play(); return; }
                catch (VideoException ex) when (ex.DeviceLost && ++fails < 6) { Close(); Pause(1500 * fails); } // the driver restarted
                catch (Exception ex) { Error = ex.Message; return; }
            }
        }
        finally { DropBefore(); Close(); }
    }

    void Close() { nint h = _hwnd; _hwnd = 0; _opened = false; if (h != 0) Desktop.Close(h); }
    void Pause(int ms) { for (var until = Environment.TickCount64 + ms; !_quit && Environment.TickCount64 < until;) _wake.WaitOne((int)Math.Max(1, until - Environment.TickCount64)); }

    nint MakeSwap(nint device, nint hwnd, int w, int h)
    {
        nint dxgi = Dx.Query(device, DxgiDevice), adapter = 0, factory = 0, swap = 0;
        try
        {
            nint a, f, s;
            Dx.Ok(((delegate* unmanaged<nint, nint*, int>)Dx.V(dxgi)[7])(dxgi, &a), "adapter");
            adapter = a;
            var id = Factory2;
            Dx.Ok(((delegate* unmanaged<nint, Guid*, nint*, int>)Dx.V(adapter)[6])(adapter, &id, &f), "factory");
            factory = f;
            var d = new SwapDesc { W = (uint)w, H = (uint)h, Format = 87, Samples = 1, Usage = 0x20, Buffers = 3, Scaling = 0, Effect = 4, Alpha = 3 };
            Dx.Ok(((delegate* unmanaged<nint, nint, nint, SwapDesc*, void*, nint, nint*, int>)Dx.V(factory)[15])(factory, device, hwnd, &d, null, 0, &s), "screen");
            swap = s;
            ((delegate* unmanaged<nint, nint, uint, int>)Dx.V(factory)[8])(factory, hwnd, 7); // leave Alt+Enter and the like alone
            return Dx.Query(swap, SwapChain2);
        }
        finally { Dx.Release(ref swap); Dx.Release(ref factory); Dx.Release(ref adapter); Dx.Release(ref dxgi); }
    }

    // ---- the current run ----
    IFrames _src = null!;
    double _lap, _length, _pts;
    readonly Dictionary<string, double> _heard = new(); // where each track was left

    static WallLook LookOf(WallScreen s) => new(s.Fit, s.Brightness, s.Contrast, s.Saturation);

    /// <summary>The next frame; from the start again at the end. Its time keeps growing over the repeats.</summary>
    bool Next(out double time, out bool again)
    {
        again = false;
        if (!_src.Read(out double t))
        {
            _length = Math.Max(_length, _pts + 1 / _src.Fps);
            _src.Seek(0);
            if (!_src.Read(out t)) { time = 0; return false; }
            _lap += _length;
            again = true;
        }
        _pts = _at = t;
        time = _lap + t;
        return true;
    }

    void Play()
    {
        var c = _want;
        _changed = false;
        int w = Math.Max(16, c.W * Math.Clamp(c.Quality, 25, 100) / 100), h = Math.Max(16, c.H * Math.Clamp(c.Quality, 25, 100) / 100);
        VideoGpu? gpu = null;
        nint swap = 0, back = 0, output = 0, timer = 0;
        long freq = Stopwatch.Frequency, beatAt = 0;
        double hz = Math.Max(20, c.Hz), round = freq / hz; // one refresh
        int atOnce = 0, way = -1;
        WallSound? sound = null;
        var tracks = new List<(string File, WallSound Sound)>();
        void Hush() { foreach (var t in tracks) { if (t.Sound.Time is > 0 and var at) _heard[t.File] = at; t.Sound.Dispose(); } tracks.Clear(); }
        try
        {
            gpu = new VideoGpu(c.Luid);
            _src = WallFiles.Open(c.File, gpu, w, h, LookOf(c));
            (_lap, _length, _pts) = (0, 0, 0);
            if (_at == 0) _at = c.Start;
            if (_at > 0 && _src.Fps > 0) _src.Seek(_at);
            if (!Next(out double time, out _)) throw new VideoException("video", unchecked((int)0xC00D36D5));

            nint hwnd = 0;
            for (int go = 0; hwnd == 0 && !_quit; go++)
            {
                hwnd = Desktop.Open(c);
                if (hwnd == 0) { if (go > 60) throw new InvalidOperationException(Tr("سطح المكتب مو جاهز.")); Pause(1000); } // Windows is still starting, or Explorer is
            }
            if (_quit) { if (hwnd != 0) Desktop.Close(hwnd); return; }
            _hwnd = hwnd;
            _opened = true;
            swap = MakeSwap(gpu.Device, hwnd, w, h);
            void** sw = Dx.V(swap);
            var tex = Texture2D;
            nint b;
            Dx.Ok(((delegate* unmanaged<nint, uint, Guid*, nint*, int>)sw[9])(swap, 0, &tex, &b), "picture");
            back = b;

            Put();
            _card = _src.Hardware;
            Desktop.Reveal(hwnd);
            DropBefore();
            Interlocked.Increment(ref _shown);

            if (_src.Fps <= 0) // a picture: one frame is all it takes
            {
                while (!_quit)
                {
                    _wake.WaitOne();
                    if (!_changed || _quit) continue;
                    _changed = false;
                    if (LookOf(_want) != LookOf(c)) { _src.Look(LookOf(_want)); Put(); }
                    c = _want;
                }
                return;
            }

            _src.Ahead();
            timer = CreateWaitableTimerExW(0, 0, 2, 0x1F0003);
            if (timer == 0) timer = CreateWaitableTimerExW(0, 0, 0, 0x1F0003);
            Dx.Output(Native.MonitorFromPoint(new(c.X + c.W / 2, c.Y + c.H / 2), Native.MONITOR_DEFAULTTOPRIMARY), out output);
            long lastPut = 0;

            while (!_quit)
            {
                // How frames meet the screen's refreshes:
                double fps = _src.Fps * Math.Clamp(c.Speed, 0.1, 4), cap = c.Limit > 0 && c.Limit < hz ? hz / Math.Ceiling(hz / c.Limit - 0.02) : hz;
                bool each = fps <= cap * 1.02;                                  // every frame gets shown…
                int beat = Math.Max(1, (int)Math.Round(hz / cap));              // …or one every so many refreshes
                _expect = each ? fps : cap;

                sound?.Dispose();
                sound = null;
                Hush();
                if (c.Volume > 0 && !c.Paused && c.Tracks.Count > 0) { foreach (var t in c.Tracks) if (t.Volume > 0 && WallSound.Open(t.File, t.Volume, 1, _heard.GetValueOrDefault(t.File), loop: true) is { } s) tracks.Add((t.File, s)); }
                else if (c.Volume > 0 && !c.Paused && WallFiles.IsVideo(c.File)) sound = WallSound.Open(c.File, c.Volume, c.Speed, _at);

                double from = time, clock = time;
                double gone = 0; // refreshes since then
                int passed = beat;
                bool have = false;
                _changed = false;
                beatAt = 0;
                while (!_quit && !_changed && !c.Paused)
                {
                    if (!have)
                    {
                        bool again;
                        if (each)
                        {
                            if (!Next(out time, out again)) return;
                        }
                        else
                        {
                            // More frames than the screen can show: the newest one that's due.
                            clock += passed / hz * c.Speed;
                            again = false;
                            do { if (!Next(out time, out bool lap)) return; again |= lap; } while (time + 0.5 / _src.Fps < clock && !_quit);
                            if (time < clock - 0.25) clock = time; // can't keep up: slower, and not further and further behind
                        }
                        if (again) sound?.At(_pts);
                        have = true;
                    }
                    int wait = beat;
                    if (each)
                    {
                        // The refresh this frame belongs to. 60 on 144 Hz comes out as 2, 3, 2, 2, 3; a missed refresh is made up for by the next frame.
                        double goal = Math.Floor((time - from) / Math.Clamp(c.Speed, 0.1, 4) * hz + 0.3);
                        if (goal < gone - hz / 4) { from = time; gone = goal = 0; } // too slow for this card: go on from here
                        wait = Math.Max(1, (int)(goal - gone));
                    }
                    passed = Beat(wait);
                    if (_changed || _quit) continue;
                    gone += passed;
                    Put(beatAt + (long)(round * 0.4));
                    have = false;
                    Interlocked.Increment(ref _shown);
                    _card = _src.Hardware;

                    if (WallHost.Testing)
                    {
                        long now = Stopwatch.GetTimestamp();
                        if (lastPut != 0) lock (_gaps) { int gap = (int)Math.Round((now - lastPut) / round); _gaps[gap] = _gaps.GetValueOrDefault(gap) + 1; }
                        lastPut = now;
                        lock (_gaps) _gaps[-1 - way] = 1; // -1: by Windows' own beat, -2: by the screen's, -3: by the clock
                    }
                    if (sound != null && Interlocked.Read(ref _shown) % 64 == 0) sound.Follow(_at, _length > 0 ? _length : double.MaxValue);
                }

                if (_quit) break;
                var was = c;
                c = _want;
                _changed = false;
                if (LookOf(c) != LookOf(was)) { _src.Look(LookOf(c)); if (c.Paused) Put(); }
                if (c.Paused)
                {
                    sound?.Dispose();
                    sound = null;
                    Hush();
                    _expect = 0;
                    while (!_quit && !_changed) _wake.WaitOne();
                    lastPut = 0;
                    c = _want;
                    if (LookOf(c) != LookOf(was)) { _src.Look(LookOf(c)); Put(); }
                }
            }

            // Waiting for a refresh: "V-Sync" is no help, people who play turn it off in the driver and then frames are taken as fast as they
            // come. Of the other ways none works on every PC (one returns at once on some, the other follows only one of two screens), so: try.
            bool Tick() => way == 0 ? DwmFlush() >= 0 : way == 1 && output != 0 && ((delegate* unmanaged<nint, int>)Dx.V(output)[10])(output) >= 0;
            void FindBeat()
            {
                int ticks = Math.Max(5, (int)(hz * 0.05));
                for (int go = 0; go < 4 && !_quit; go++)
                {
                    way = go / 2;
                    if (!Tick()) continue;
                    long start = Stopwatch.GetTimestamp();
                    bool ok = true;
                    for (int k = 0; k < ticks && ok; k++) ok = Tick();
                    if (ok && (Stopwatch.GetTimestamp() - start) / round / ticks is > 0.97 and < 1.03) return;
                }
                way = 2; // by the clock: right on average, with a doubled frame now and then
            }
            // Waits for the n-th refresh after the last one it waited for; returns how many went by.
            int Beat(int n)
            {
                long now = Stopwatch.GetTimestamp(), last = beatAt;
                if (way < 0) { FindBeat(); now = last = beatAt = Stopwatch.GetTimestamp(); }
                if (last == 0) last = now;
                if (way == 2)
                {
                    int k = Math.Clamp((int)Math.Ceiling((now - last) / round), n, 1000);
                    if (last + (long)(k * round) - now is > 0 and var rest && Sleep(rest / (double)freq)) return n;
                    beatAt = last + (long)(k * round);
                    return k;
                }
                if (n > 1 && last + (long)((n - 0.5) * round) - now is > 0 and var early && Sleep(early / (double)freq)) return n;
                now = Stopwatch.GetTimestamp();
                bool ok = Tick();
                beatAt = Stopwatch.GetTimestamp();
                atOnce = !ok || beatAt - now < freq / 20000 ? atOnce + 1 : 0;
                if (atOnce > 4) { atOnce = 0; way = 2; } // stopped working
                return Math.Clamp((int)Math.Round((beatAt - last) / round), 1, 1000);
            }
            // when: not before this moment. Halfway between two refreshes the frame can't fall on the wrong side of either.
            void Put(long when = 0)
            {
                _src.Paint(back);
                if (when != 0 && when - Stopwatch.GetTimestamp() is var left && left > freq / 5000 && left < freq / 10) Wait(left / (double)freq);
                Dx.Ok(((delegate* unmanaged<nint, uint, uint, int>)sw[8])(swap, 1, 0), "present");
            }
            // True if something changed meanwhile.
            bool Sleep(double seconds)
            {
                long due = -(long)(seconds * 1e7);
                SetWaitableTimer(timer, &due, 0, 0, 0, false);
                nint* both = stackalloc nint[2] { timer, _wake.SafeWaitHandle.DangerousGetHandle() };
                return WaitForMultipleObjects(2, both, false, (uint)(seconds * 1000) + 1000) == 1;
            }
            void Wait(double seconds)
            {
                long due = -(long)(seconds * 1e7);
                if (SetWaitableTimer(timer, &due, 0, 0, 0, false)) WaitForSingleObject(timer, 100);
            }
        }
        finally
        {
            sound?.Dispose();
            Hush();
            _src?.Dispose();
            Dx.Release(ref output);
            Dx.Release(ref back);
            if (timer != 0) CloseHandle(timer);
            Dx.Release(ref swap);
            gpu?.Dispose();
        }
    }

    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("kernel32.dll")] static extern uint WaitForMultipleObjects(uint n, nint* handles, bool all, uint ms);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
}

/// <summary>The video's sound, on Windows' own player.</summary>
sealed unsafe class WallSound : IDisposable
{
    [ComImport, Guid("fee7c112-e776-42b5-9bbf-0048524e2bd5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface INotify { [PreserveSig] int EventNotify(uint what, nuint a, uint b); }
    [ClassInterface(ClassInterfaceType.None), ComVisible(true)]
    sealed class Quiet : INotify { public int EventNotify(uint what, nuint a, uint b) => 0; }

    [DllImport("ole32.dll")] static extern int CoInitializeEx(nint r, uint how);
    [DllImport("ole32.dll")] static extern int CoCreateInstance(in Guid cls, nint outer, uint ctx, in Guid iid, out nint obj);
    static readonly Guid Factory = new("b44392da-499b-446b-a4cb-005fead0e6d5"), IFactory = new("4d645ace-26aa-4688-9be1-df3516990b93"), Callback = new("c60381b8-83a4-41f8-a3d0-de05076849a9");

    nint _engine, _notify;

    public static WallSound? Open(string file, int volume, double speed, double at, bool loop = false)
    {
        var s = new WallSound();
        nint factory = 0, attributes = 0;
        try
        {
            CoInitializeEx(0, 0);
            Dx.StartMedia();
            Dx.Ok(CoCreateInstance(Factory, 0, 1, IFactory, out factory), "sound");
            Dx.Ok(Dx.MFCreateAttributes(out attributes, 1), "sound");
            s._notify = Marshal.GetComInterfaceForObject<Quiet, INotify>(new Quiet());
            Dx.SetObject(attributes, Callback, s._notify);
            nint e;
            Dx.Ok(((delegate* unmanaged<nint, uint, nint, nint*, int>)Dx.V(factory)[3])(factory, 1, attributes, &e), "sound"); // 1 = sound only
            s._engine = e;
            nint name = Marshal.StringToBSTR(file);
            try { Dx.Ok(((delegate* unmanaged<nint, nint, int>)Dx.V(e)[6])(e, name), "sound"); } finally { Marshal.FreeBSTR(name); }
            ((delegate* unmanaged<nint, double, int>)Dx.V(e)[37])(e, Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.7)); // ears aren't linear
            ((delegate* unmanaged<nint, double, int>)Dx.V(e)[24])(e, Math.Clamp(speed, 0.25, 4));
            if (loop) ((delegate* unmanaged<nint, int, int>)Dx.V(e)[31])(e, 1);
            s.At(at);
            ((delegate* unmanaged<nint, int>)Dx.V(e)[32])(e);
            return s;
        }
        catch (Exception) { s.Dispose(); return null; } // no sound device: the picture goes on
        finally { Dx.Release(ref attributes); Dx.Release(ref factory); }
    }

    public double Time => ((delegate* unmanaged<nint, double>)Dx.V(_engine)[16])(_engine);
    public void At(double seconds) { ((delegate* unmanaged<nint, double, int>)Dx.V(_engine)[17])(_engine, seconds); ((delegate* unmanaged<nint, int>)Dx.V(_engine)[32])(_engine); }

    /// <summary>Back in step with the picture when they drift apart.</summary>
    public void Follow(double picture, double length)
    {
        double off = Math.Abs(Time - picture);
        if (off > 0.12 && off < length - 0.5) At(picture);
    }

    public void Dispose()
    {
        if (_engine != 0) ((delegate* unmanaged<nint, int>)Dx.V(_engine)[42])(_engine);
        Dx.Release(ref _engine);
        Dx.Release(ref _notify);
    }
}
