using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace GameHUD;

/// <summary>
/// What lies between the panel and the desktop: the windows behind it, as soft colours for the glass. Each is looked at on its
/// own (Windows.Graphics.Capture), shrunk on the graphics card to a few hundred points and blurred, so nothing written in it can
/// be read, and nothing is kept or sent. It only runs while the panel can be seen. With a game open it looks once, when the
/// panel comes to the front, and then lets go of the graphics card.
/// </summary>
public sealed unsafe class GlassBehind : IDisposable
{
    /// <summary>Windows draws a yellow frame round a window that's being looked at. Only from this version on it can be left out.</summary>
    public static bool Can => Environment.OSVersion.Version.Build >= 20348;

    /// <summary>For tests: these windows and no others.</summary>
    public static HashSet<nint>? Only;

    const int Most = 5, Buffers = 2, Every = 125;
    /// <summary>A little of the wallpaper stays, or a plain white window would make the glass a grey sheet.</summary>
    const float Cover = .88f;

    readonly nint _me;
    readonly Dispatcher _ui;
    readonly Action<GlassPicture.Layer> _show;
    readonly AutoResetEvent _wake = new(false);
    readonly Thread _thread;
    volatile bool _stop, _game, _want = true, _busy;
    volatile GlassPicture? _pic;

    VideoGpu? _gpu;
    readonly Dictionary<nint, Tap> _taps = new();
    readonly Dictionary<nint, long> _bad = new(); // couldn't be looked at: not again for a while
    List<(Tap Tap, Seen At)> _now = new();
    long _calmAt, _quickTill;
    float[]? _to;
    GlassPicture.Layer? _layer;
    GlassPicture? _for;

    /// <summary>For tests: how many windows it looks at, and how often it changed the glass.</summary>
    public int Count => _taps.Count;
    public int Shown { get; private set; }

    /// <param name="show">Called on the window's thread with every new look.</param>
    public GlassBehind(nint me, Dispatcher ui, Action<GlassPicture.Layer> show)
    {
        (_me, _ui, _show) = (me, ui, show);
        _thread = new Thread(Run) { IsBackground = true, Name = "Glass", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public void Use(GlassPicture pic) { _pic = pic; _want = true; _wake.Set(); }
    /// <summary>The panel came to the front: what's behind it may be something else now.</summary>
    public void Wake() { _want = true; _wake.Set(); }
    public bool Game { set { if (_game == value) return; _game = value; _want |= !value; _wake.Set(); } }

    public void Dispose() { _stop = true; _wake.Set(); }

    void Run()
    {
        while (!_stop)
        {
            int wait;
            try { wait = Step(); }
            catch (Exception ex) { App.Note(ex); Drop(true); wait = 5000; } // the graphics card started over, or is out of memory
            if (!_stop) _wake.WaitOne(wait);
        }
        Drop(true);
        _wake.Dispose();
    }

    void Drop(bool all)
    {
        foreach (var t in _taps.Values) t.Dispose();
        _taps.Clear();
        _now.Clear();
        if (all) { _gpu?.Dispose(); _gpu = null; }
    }

    int Step()
    {
        if (_pic is not { } pic) return 500;
        if (_for != pic) { _for = pic; _to = new float[pic.SoftW * pic.SoftH * 4]; _layer = pic.NewLayer(); _calmAt = 0; _want = true; }
        if (_game && !_want) { Drop(true); return Nearer(pic, .34f) ? 1000 : 33; }
        if (!Native.IsWindowVisible(_me) || Native.IsIconic(_me)) { Drop(false); return 500; }
        var screen = Native.MonitorFromWindow(_me, Native.MONITOR_DEFAULTTONEAREST);
        var m = Native.MonitorRect(screen);
        if (m.Width < 1 || m.Height < 1 || Look(screen, m) is not { } seen) { Drop(false); return 500; }

        var (changed, others) = Take(seen, screen, m, pic);
        if (changed || _want) Mix(pic);
        long now = Environment.TickCount64;
        if (changed) _calmAt = now;
        if (others || _want) _quickTill = now + 600;
        _want = false;
        // Another window: a soft change. The same one, drawing something else: a few looks a second are enough.
        bool quick = now < _quickTill || _game, there = Nearer(pic, quick ? .34f : .6f);
        return !there && quick ? 33 : now - _calmAt < 2000 ? Every : 2 * Every;
    }

    // ---------- which windows ----------

    /// <summary>A window and where it is on the screen.</summary>
    readonly record struct Seen(nint Window, int L, int T, int W, int H, bool Clear)
    {
        public bool Holds(Seen o) => L <= o.L && T <= o.T && L + W >= o.L + o.W && T + H >= o.T + o.H;
    }

    delegate bool EnumProc(nint h, nint more);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc each, nint more);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h, int what, out Native.RECT value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h, int what, out int value, int size);
    [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(nint h, out uint affinity);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(nint h, out uint key, out byte alpha, out uint flags);

    static bool Frame(nint h, out Native.RECT r) => DwmGetWindowAttribute(h, 9, out r, 16) >= 0 || Native.GetWindowRect(h, out r);

    /// <summary>The windows below the panel on its screen, the upper ones first. Null: the panel itself can't be seen.</summary>
    List<Seen>? Look(nint screen, Native.RECT m)
    {
        var found = new List<Seen>();
        if (!Frame(_me, out var mine)) return null;
        bool below = false, hidden = false;
        long now = Environment.TickCount64;
        EnumWindows((h, _) =>
        {
            if (h == _me) { below = true; return true; }
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
            long style = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
            bool layered = (style & Native.WS_EX_LAYERED) != 0, tool = (style & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0;
            if ((style & Native.WS_EX_TRANSPARENT) != 0) return true; // clicks go through it: something drawn over the screen
            if (!below)
            {
                if (Only == null && !layered && !tool && Frame(h, out var over) && over.Left <= mine.Left && over.Top <= mine.Top && over.Right >= mine.Right && over.Bottom >= mine.Bottom && !Cloaked(h)) hidden = true;
                return !hidden;
            }
            if (Only != null ? !Only.Contains(h) : !Counts(h, layered, tool)) return true;
            if (_bad.TryGetValue(h, out long until)) { if (now < until) return true; _bad.Remove(h); }
            if (Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST) != screen || !Frame(h, out var r) || r.Width < 60 || r.Height < 60) return true;
            var s = new Seen(h, r.Left - m.Left, r.Top - m.Top, r.Width, r.Height, layered || (style & 0x200000) != 0);
            if (found.Any(f => !f.Clear && f.Holds(s))) return true;
            found.Add(s);
            return found.Count < Most;
        }, 0);
        return hidden ? null : found;
    }

    static bool Cloaked(nint h) => DwmGetWindowAttribute(h, 14, out int cloaked, 4) >= 0 && cloaked != 0; // on another desktop, or a sleeping store app

    static bool Counts(nint h, bool layered, bool tool)
    {
        if (layered && tool || Cloaked(h)) return false;
        if (layered && GetLayeredWindowAttributes(h, out _, out byte alpha, out uint flags) && (flags & 2) != 0 && alpha < 60) return false;
        if (GetWindowDisplayAffinity(h, out uint secret) && secret != 0) return false; // it asked not to be looked at
        Native.GetWindowThreadProcessId(h, out uint pid);
        return pid != Environment.ProcessId && Native.ClassName(h) is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }

    // ---------- what's in them ----------

    /// <summary>Whether anything looks different now, and whether the windows themselves are others or have moved.</summary>
    (bool Changed, bool Others) Take(List<Seen> seen, nint screen, Native.RECT m, GlassPicture pic)
    {
        bool changed = false, others = false;
        foreach (var gone in _taps.Keys.Where(k => seen.All(s => s.Window != k)).ToList()) { _taps[gone].Dispose(); _taps.Remove(gone); changed = true; }
        var next = new List<(Tap, Seen)>();
        foreach (var s in seen)
        {
            try
            {
                _taps.TryGetValue(s.Window, out var t);
                bool resized = t != null && (Math.Abs(t.W - s.W) > 2 || Math.Abs(t.H - s.H) > 2);
                if (t == null || resized && t.At == s || t.Late) // resized: once it has settled
                {
                    var last = t;
                    if (_gpu == null) { long luid = Dx.LuidOf(screen); _gpu = new VideoGpu(luid != 0 ? luid : Dx.Cards().First().Luid); }
                    _taps[s.Window] = t = new Tap(_gpu, s.Window, m.Width / (double)pic.SoftW);
                    last?.Dispose();
                    t.First();
                }
                bool fresh = t.Next();
                if (fresh || t.At != s) { others |= t.At != s; t.At = s; t.Spread(m, pic); changed = true; }
                if (t.Any) next.Add((t, s));
            }
            catch (Exception ex)
            {
                if (_gpu == null || ex is VideoException { DeviceLost: true }) throw;
                if (_taps.Remove(s.Window, out var t)) t.Dispose();
                _bad[s.Window] = Environment.TickCount64 + 15_000;
                changed = true;
            }
        }
        others |= !next.Select(n => n.Item2.Window).SequenceEqual(_now.Select(n => n.At.Window));
        _now = next;
        return (changed || others, others);
    }

    /// <summary>One window's own picture, shrunk by the graphics card.</summary>
    sealed class Tap : IDisposable
    {
        readonly VideoGpu _g;
        readonly WindowTap _tap;
        readonly int _level, _rw, _rh;
        readonly byte[] _raw;
        nint _all, _view, _read;
        long _last;
        bool _full;

        public int W => _tap.W;
        public int H => _tap.H;
        public Seen At;
        public bool Any { get; private set; }
        /// <summary>It drew more than there was room for, and then nothing: the last of it may never have come.</summary>
        public bool Late => _full && Environment.TickCount64 - _last > 300;

        public int X, Y, Cols, Rows;
        /// <summary>Its colours, square by square of the glass: blue, green, red, how solid.</summary>
        public float[] Soft = Array.Empty<float>();

        public Tap(VideoGpu g, nint h, double square)
        {
            _g = g;
            _tap = new WindowTap(g, h, Buffers, true);
            try
            {
                _level = Math.Clamp((int)Math.Round(Math.Log2(Math.Max(1, square))) - 1, 0, 5);
                while (_level > 0 && Math.Min(W, H) >> _level < 4) _level--;
                (_rw, _rh) = (Math.Max(1, W >> _level), Math.Max(1, H >> _level));
                _all = Dx.Texture(g.Device, W, H, 87, 0x28, mips: (uint)_level + 1, misc: 1);
                _view = Dx.View(g.Device, _all);
                _read = Dx.Texture(g.Device, _rw, _rh, 87, 0, 3, 0x20000);
                _raw = new byte[_rw * _rh * 4];
            }
            catch { Dispose(); throw; }
        }

        /// <summary>A new one gives its first picture within a few thousandths of a second.</summary>
        public void First()
        {
            for (var sw = Stopwatch.StartNew(); sw.ElapsedMilliseconds < 200 && !Next(); ) Thread.Sleep(3);
            _full = false;
        }

        public bool Next()
        {
            int n = 0;
            while (n < 8 && _tap.Next(_all, out _, true)) n++;
            if (n == 0) return false;
            _full = n >= Buffers;
            _last = Environment.TickCount64;
            Dx.Smaller(_g.Context, _view);
            Dx.CopyPart(_g.Context, _read, _all, (uint)_level);
            var p = Dx.Map(_g.Context, _read, 1);
            for (int y = 0; y < _rh; y++) Marshal.Copy((nint)(p.Data + y * p.Row), _raw, y * _rw * 4, _rw * 4);
            Dx.Unmap(_g.Context, _read);
            return Any = true;
        }

        /// <summary>Into the squares of the glass, no brighter than writing on it allows (on the light look: no darker), and blurred.</summary>
        public void Spread(Native.RECT m, GlassPicture pic)
        {
            if (!Any) return;
            double cw = m.Width / (double)pic.SoftW, ch = m.Height / (double)pic.SoftH;
            X = Math.Clamp((int)Math.Floor(At.L / cw), 0, pic.SoftW - 1); Y = Math.Clamp((int)Math.Floor(At.T / ch), 0, pic.SoftH - 1);
            Cols = Math.Clamp((int)Math.Ceiling((At.L + At.W) / cw), X + 1, pic.SoftW) - X; Rows = Math.Clamp((int)Math.Ceiling((At.T + At.H) / ch), Y + 1, pic.SoftH) - Y;
            var o = new float[Cols * Rows * 4];
            var grey = new float[Cols * Rows];
            for (int y = 0; y < Rows; y++)
            {
                int y0 = Math.Clamp((int)(((y + Y) * ch - At.T) / At.H * _rh), 0, _rh - 1), y1 = Math.Clamp((int)(((y + Y + 1) * ch - At.T) / At.H * _rh), y0 + 1, _rh);
                for (int x = 0; x < Cols; x++)
                {
                    int x0 = Math.Clamp((int)(((x + X) * cw - At.L) / At.W * _rw), 0, _rw - 1), x1 = Math.Clamp((int)(((x + X + 1) * cw - At.L) / At.W * _rw), x0 + 1, _rw);
                    int b = 0, g = 0, r = 0, a = 0, n = (x1 - x0) * (y1 - y0);
                    for (int yy = y0; yy < y1; yy++) for (int i = (yy * _rw + x0) * 4, e = (yy * _rw + x1) * 4; i < e; i += 4) { b += _raw[i]; g += _raw[i + 1]; r += _raw[i + 2]; a += _raw[i + 3]; }
                    int at = (y * Cols + x) * 4;
                    float solid = At.Clear ? a / (255f * n) : 1;
                    (o[at], o[at + 1], o[at + 2], o[at + 3]) = ((float)b / n, (float)g / n, (float)r / n, solid);
                    float light = o[at + 2] * .3f + o[at + 1] * .59f + o[at] * .11f;
                    if (pic.Dark) light = Math.Max(light, .62f * Math.Max(o[at + 2], Math.Max(o[at + 1], o[at]))); // a pure red or blue glares more than its brightness says
                    grey[y * Cols + x] = solid < .05f ? 0 : light / 255 / solid;
                }
            }
            Array.Sort(grey);
            float by = GlassPicture.Down(grey[(int)(grey.Length * .05)], grey[(int)(grey.Length * .95)], pic.Dark, .27);
            for (int i = 0; i < o.Length; i += 4) for (int c = 0; c < 3; c++) o[i + c] = pic.Dark ? o[i + c] * by : o[i + 3] * 255 - (o[i + 3] * 255 - o[i + c]) * by;
            for (int i = 0; i < 2; i++) o = GlassPicture.Blur(o, Cols, Rows, 2, 4);
            Soft = o;
        }

        public void Dispose()
        {
            _tap.Dispose();
            Dx.Release(ref _view); Dx.Release(ref _all); Dx.Release(ref _read);
        }
    }

    // ---------- all of them together ----------

    /// <summary>From the lowest to the uppermost, each over the ones before it.</summary>
    void Mix(GlassPicture pic)
    {
        int w = pic.SoftW, h = pic.SoftH;
        var to = new float[w * h * 4];
        var m = Native.MonitorRect(Native.MonitorFromWindow(_me, Native.MONITOR_DEFAULTTONEAREST));
        float cw = m.Width / (float)w, ch = m.Height / (float)h;
        for (int k = _now.Count - 1; k >= 0; k--)
        {
            var (t, at) = _now[k];
            for (int y = 0; y < t.Rows; y++)
            {
                float down = Math.Clamp((Math.Min((y + t.Y + 1) * ch, at.T + at.H) - Math.Max((y + t.Y) * ch, at.T)) / ch, 0, 1);
                for (int x = 0; x < t.Cols; x++)
                {
                    float part = down * Math.Clamp((Math.Min((x + t.X + 1) * cw, at.L + at.W) - Math.Max((x + t.X) * cw, at.L)) / cw, 0, 1);
                    int s = (y * t.Cols + x) * 4, d = ((y + t.Y) * w + x + t.X) * 4;
                    float stays = 1 - part * t.Soft[s + 3];
                    for (int c = 0; c < 4; c++) to[d + c] = to[d + c] * stays + t.Soft[s + c] * part;
                }
            }
        }
        for (int i = 0; i < to.Length; i++) to[i] *= Cover;
        _to = GlassPicture.Blur(to, w, h, 1, 4); // no hard edges round the windows
    }

    /// <summary>One step from what the glass shows to what it should show. True: it's there.</summary>
    bool Nearer(GlassPicture pic, float by)
    {
        if (_busy) return false;
        var now = pic.Over;
        float most = 0;
        for (int i = 0; i < now.Length; i++)
        {
            float off = _to![i] - now[i];
            if ((i & 3) == 3) off *= 255;
            most = Math.Max(most, Math.Abs(off));
        }
        if (most < .6f) return true;
        if (most < 3) by = 1;
        for (int i = 0; i < now.Length; i++) now[i] += (_to![i] - now[i]) * by;
        pic.Fill(_layer!);
        Shown++;
        _busy = true;
        var layer = _layer!;
        _ui.BeginInvoke(DispatcherPriority.Render, () => { try { if (!_stop) _show(layer); } finally { _busy = false; } });
        return by == 1;
    }
}
