using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace GameHUD;

/// <summary>What a wallpaper does while something else goes on; the strongest one wins.</summary>
public enum WallDo { Keep, Mute, Pause, Stop }

/// <summary>What to do while a certain program runs, or while it's the one in front.</summary>
public sealed class WallRule
{
    public string App { get; set; } = "";
    public bool Front { get; set; }
    public WallDo Do { get; set; } = WallDo.Pause;
}

/// <summary>A sound file that goes with a wallpaper, and how loud it is in it (percent).</summary>
public sealed class WallTrack
{
    public string File { get; set; } = "";
    public int Volume { get; set; } = 100;
}

public sealed class WallItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string File { get; set; } = "";
    public int W { get; set; }
    public int H { get; set; }
    /// <summary>0 = a still picture.</summary>
    public double Fps { get; set; }
    public double Seconds { get; set; }
    public string Codec { get; set; } = "";
    public bool Sound { get; set; }
    public bool Hdr { get; set; }

    public WallFit Fit { get; set; }
    public double Speed { get; set; } = 1;
    public int Brightness { get; set; }
    public int Contrast { get; set; }
    public int Saturation { get; set; }
    public int Volume { get; set; } = 100;
    /// <summary>Takes its turn when the wallpaper changes by itself.</summary>
    public bool Turn { get; set; } = true;
    /// <summary>Card → how many of its frames per second that card gets through, measured here.</summary>
    public Dictionary<string, double> Cards { get; set; } = new();

    /// <summary>Sounds apart from the file itself (a scene's music and rain).</summary>
    public List<WallTrack> Tracks { get; set; } = new();

    /// <summary>"window|1440|180": made by the HUD from this scene of its own. "engine|…project.json": filmed from Wallpaper Engine.</summary>
    public string? Made { get; set; }

    public double Need => Fps * Speed;
}

public sealed class WallSettings
{
    public bool On { get; set; }
    public bool Paused { get; set; }
    public List<WallItem> Items { get; set; } = new();
    /// <summary>Folders whose new videos join the list by themselves.</summary>
    public List<string> Folders { get; set; } = new();
    /// <summary>Files the user took off the list (so a folder doesn't bring them back).</summary>
    public List<string> Removed { get; set; } = new();
    /// <summary>Folder for the ones made here or downloaded ("" = GameHUD among the user's videos).</summary>
    public string Place { get; set; } = "";
    /// <summary>same: one wallpaper on every screen. each: one per screen. span: one across them all.</summary>
    public string Layout { get; set; } = "same";
    /// <summary>Screen (or "*" for all of them) → wallpaper.</summary>
    public Dictionary<string, string> Screens { get; set; } = new();

    /// <summary>auto (the card the screen is on, unless it can't keep up), integrated, or a card's name.</summary>
    public string Card { get; set; } = "auto";
    /// <summary>The PC's cards as last seen.</summary>
    public List<GpuInfo> Cards { get; set; } = new();
    public int Limit { get; set; }
    public int Quality { get; set; } = 100;

    public bool Sound { get; set; }
    public int Volume { get; set; } = 50;

    public WallDo Game { get; set; } = WallDo.Stop;
    public WallDo Full { get; set; } = WallDo.Pause;
    public WallDo Covered { get; set; } = WallDo.Pause;
    /// <summary>Any program's window on the screen, unless it's minimized.</summary>
    public WallDo Open { get; set; } = WallDo.Pause;
    public WallDo OtherSound { get; set; } = WallDo.Mute;
    public WallDo Battery { get; set; } = WallDo.Pause;
    /// <summary>What hides one screen's wallpaper stops them all.</summary>
    public bool Together { get; set; }
    public List<WallRule> Rules { get; set; } = new();

    /// <summary>Minutes between wallpapers (0 = stays).</summary>
    public int Every { get; set; }
    public bool Shuffle { get; set; }
    public bool AtStart { get; set; }

    public WallItem? Find(string? id) => Items.FirstOrDefault(i => i.Id == id);
    public WallItem? On_(string screen) => Find(Screens.GetValueOrDefault(Layout == "each" ? screen : "*")) ?? (Layout == "each" ? Find(Screens.GetValueOrDefault("*")) : null);

    public WallSettings Clean()
    {
        Items = (Items ?? new()).Where(i => i != null && !string.IsNullOrWhiteSpace(i.File)).ToList();
        foreach (var i in Items)
        {
            if (string.IsNullOrEmpty(i.Id)) i.Id = NewId();
            if (string.IsNullOrWhiteSpace(i.Name)) i.Name = Path.GetFileNameWithoutExtension(i.File);
            i.Cards ??= new();
            i.Tracks = (i.Tracks ?? new()).Where(t => t != null && !string.IsNullOrWhiteSpace(t.File)).ToList();
            i.Speed = double.IsFinite(i.Speed) ? Math.Clamp(i.Speed, 0.25, 2) : 1;
            i.Brightness = Math.Clamp(i.Brightness, -100, 100); i.Contrast = Math.Clamp(i.Contrast, -100, 100); i.Saturation = Math.Clamp(i.Saturation, -100, 100);
            i.Volume = Math.Clamp(i.Volume, 0, 100);
            if (!Enum.IsDefined(i.Fit)) i.Fit = WallFit.Fill;
        }
        Folders ??= new(); Removed ??= new(); Screens ??= new(); Cards ??= new();
        Rules = (Rules ?? new()).Where(r => r != null && !string.IsNullOrWhiteSpace(r.App)).ToList();
        if (Layout is not ("same" or "each" or "span")) Layout = "same";
        if (string.IsNullOrWhiteSpace(Card)) Card = "auto";
        if (Place is not { Length: > 3 } || !Path.IsPathFullyQualified(Place) || Path.GetFileName(Place) == "") Place = "";
        Limit = Math.Clamp(Limit, 0, 1000); Quality = Math.Clamp(Quality, 25, 100); Volume = Math.Clamp(Volume, 0, 100); Every = Math.Clamp(Every, 0, 10080);
        return this;
    }

    public static string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();
}

/// <summary>A screen, and what's going on in front of its wallpaper.</summary>
public sealed record WallView(string Id, string Name, nint Monitor, Native.RECT Rect, Native.RECT Work, double Hz, bool Main, bool Full = false, bool Covered = false, string Open = "");

/// <summary>What's going on in the PC.</summary>
public sealed record WallFacts(string? Game = null, bool Away = false, bool OtherSound = false, bool Battery = false, string Front = "", IReadOnlySet<string>? Running = null);

/// <summary>Wallpaper Engine's own videos.</summary>
public sealed record WallPick(string Name, string File, string? Preview);

/// <summary>
/// The live wallpapers, seen from the HUD: the list, when they play and when they don't, and the process that shows them.
/// Everything that decides runs on a thread of its own, on a copy of the settings.
/// </summary>
public sealed class Wallpapers : IDisposable
{
    readonly Settings _s;
    readonly Action<Action> _ui;
    readonly AutoResetEvent _wake = new(false);
    Thread? _thread;
    volatile bool _quit;
    volatile WallSettings _w = new();

    volatile int _gamePid;
    long _gameSince; // Windows gives the number of a program that has ended to another one
    volatile string _gameName = "";
    volatile bool _screenOff, _locked;
    /// <summary>The game the user said "show it anyway" about.</summary>
    volatile int _despite;

    WallProcess? _show, _jobs;
    readonly SemaphoreSlim _jobGate = new(1);
    long _jobsUsed;
    string _sent = "";
    readonly Dictionary<string, double> _at = new();
    volatile List<WallState> _state = new();
    volatile string _why = "";
    readonly HashSet<string> _tooSlow = new();   // item + card that couldn't keep up
    readonly Dictionary<string, int> _slowFor = new();
    long _hiddenSince, _turnLeft = -1, _turnTick;
    int _crashes;
    long _crashAt;

    /// <summary>Test and screenshot runs: nothing on the desktop.</summary>
    public bool Quiet;

    public Wallpapers(Settings s, Action<Action> ui) { _s = s; _ui = ui; _place = s.Wall.Place; }

    public WallSettings W => _s.Wall;
    public static string Thumbs => Environment.GetEnvironmentVariable("GAMEHUD_WALLS") is { Length: > 0 } d ? d : Path.Combine(Settings.Dir, "walls");
    public static string Thumb(WallItem i) => Path.Combine(Thumbs, i.Id + ".jpg");

    /// <summary>What it's doing, in words ("" = playing), and the numbers per screen.</summary>
    public string Why => _why;
    public IReadOnlyList<WallState> State => _state;
    /// <summary>As if it were playing, for the pictures of the README.</summary>
    public void Pretend(List<WallState> state) => _state = state;
    /// <summary>The process that draws them (0 = there's none now).</summary>
    public int Pid => _show is { Alive: true } p ? p.Pid : 0;

    /// <summary>When the HUD starts.</summary>
    public void Begin()
    {
        if (Quiet || !W.On) return;
        if (W.AtStart) Turn(false);
        Apply();
        _ = Rescan();
    }

    /// <summary>Takes over the settings as they are now. On the UI thread.</summary>
    public void Apply()
    {
        _w = JsonSerializer.Deserialize<WallSettings>(JsonSerializer.Serialize(_s.Wall))!;
        _place = W.Place;
        if (Quiet) return;
        if (_thread == null && _w.On)
        {
            _thread = new Thread(Loop) { IsBackground = true, Name = "wallpapers" };
            _thread.Start();
        }
        _wake.Set();
    }

    /// <summary>From the HUD's own detection, once a second.</summary>
    public void Tell(int gamePid, string gameName)
    {
        if (gamePid == 0 || gamePid == _gamePid) return;
        _gameSince = Born(gamePid);
        (_gamePid, _gameName) = (gamePid, gameName);
        foreach (var h in _heavy.ToList()) try { h.Cancel(); } catch (ObjectDisposedException) { } // the card is the game's now
        _wake.Set();
    }

    public void ScreenPower(bool on) { _screenOff = !on; _wake.Set(); }
    public void Locked(bool locked) { _locked = locked; _wake.Set(); }
    /// <summary>The user wants it now, although a game is still open.</summary>
    public void ShowAnyway() { _despite = _gamePid; _wake.Set(); }
    public bool HeldByGame => _held;
    volatile bool _held;

    // ---------- deciding ----------

    /// <summary>What a screen's wallpaper should do, and why.</summary>
    public static (WallDo Do, string Why) Decide(WallSettings w, WallFacts f, WallView v)
    {
        var most = (Do: WallDo.Keep, Why: "");
        void If(bool now, WallDo d, string why) { if (now && d > most.Do) most = (d, why); }
        If(f.Away, WallDo.Stop, Tr("الشاشة مطفية أو مقفولة"));
        If(f.Game != null, w.Game, Tr("لعبة شغّالة: ") + f.Game);
        If(v.Full, w.Full, Tr("في برنامج ملء الشاشة"));
        If(v.Covered, w.Covered, Tr("النوافذ مغطيتها"));
        If(v.Open != "", w.Open, Tr("في برنامج مفتوح: ") + v.Open);
        If(f.OtherSound, w.OtherSound, Tr("في صوت من برنامج تاني"));
        If(f.Battery, w.Battery, Tr("عالبطارية"));
        foreach (var r in w.Rules)
            If(r.Front ? f.Front.Equals(r.App, StringComparison.OrdinalIgnoreCase) : f.Running?.Contains(r.App) == true, r.Do, $"{r.App} {(r.Front ? Tr("قدامك") : Tr("مفتوح"))}");
        If(w.Paused, WallDo.Pause, Tr("موقفة منك"));
        return most;
    }

    void Loop()
    {
        while (!_quit)
        {
            int next = 400;
            try { next = Check(); } catch (Exception ex) { App.Note(ex); next = 5000; }
            _wake.WaitOne(next);
        }
        _show?.Dispose();
        _jobs?.Dispose();
    }

    int Check()
    {
        var w = _w;
        if (_jobs != null && Environment.TickCount64 - Interlocked.Read(ref _jobsUsed) > 20_000 && _jobGate.Wait(0)) { _jobs?.Dispose(); _jobs = null; _jobGate.Release(); }
        if (_gamePid != 0 && !InGame) { _gamePid = 0; _despite = 0; }
        if (!w.On || w.Items.Count == 0)
        {
            Down();
            _why = w.On ? Tr("ضيف خلفية من تحت") : "";
            return w.On || _jobs != null ? 2000 : Timeout.Infinite;
        }

        bool game = _gamePid != 0 && _gamePid != _despite;
        _held = game && w.Game > WallDo.Mute;
        if (_held && w.Game == WallDo.Stop)
        {
            // Nothing of it is left while you play: the process is gone, and this looks again every 2 seconds only for the game's end.
            Down();
            _why = Tr("لعبة شغّالة: ") + _gameName;
            return 2000;
        }

        var views = Look(w.Together, out string front);
        var facts = new WallFacts(game ? _gameName : null, _screenOff || _locked, w.Sound && w.OtherSound != WallDo.Keep && OtherSound(), OnBattery(), front, w.Rules.Any(r => !r.Front) ? Running() : null);
        if (w.Layout == "span" && views.Count > 1)
        {
            var all = new Native.RECT { Left = views.Min(v => v.Rect.Left), Top = views.Min(v => v.Rect.Top), Right = views.Max(v => v.Rect.Right), Bottom = views.Max(v => v.Rect.Bottom) };
            var main = views.First(v => v.Main);
            views = new() { main with { Id = "*", Rect = all, Full = views.All(v => v.Full || v.Covered) && views.Any(v => v.Full), Covered = views.All(v => v.Full || v.Covered), Open = views.Select(v => v.Open).FirstOrDefault(o => o != "") ?? "" } };
        }

        var screens = new List<WallScreen>();
        string why = "";
        bool sound = false, hidden = true, playing = false;
        foreach (var v in views)
        {
            if (w.On_(v.Id) is not { } item) continue;
            var (d, because) = Decide(w, facts, v);
            if (d != WallDo.Keep && (why == "" || v.Main)) why = because;
            if (!(v.Full || v.Covered)) hidden = false;
            if (d == WallDo.Stop) continue;
            bool loud = w.Sound && item.Sound && !sound && d < WallDo.Mute; // one screen's sound is enough
            sound |= loud;
            playing |= d < WallDo.Pause;
            screens.Add(new()
            {
                Id = v.Id, X = v.Rect.Left, Y = v.Rect.Top, W = v.Rect.Width, H = v.Rect.Height, Hz = v.Hz, File = item.File, Luid = CardFor(w, item, v),
                Fit = item.Fit, Speed = item.Speed, Brightness = item.Brightness, Contrast = item.Contrast, Saturation = item.Saturation,
                Limit = w.Limit, Quality = w.Quality, Paused = d == WallDo.Pause, Volume = loud ? w.Volume * item.Volume / 100 : 0,
                Tracks = loud ? item.Tracks.Select(t => new WallTrack { File = t.File, Volume = w.Volume * item.Volume * Math.Clamp(t.Volume, 0, 100) / 10000 }).ToList() : new(),
            });
        }

        // Behind something for ten minutes: give the card its memory back too.
        long now = Environment.TickCount64;
        if (playing || !hidden || screens.Count == 0) _hiddenSince = 0; else if (_hiddenSince == 0) _hiddenSince = now;
        if (_hiddenSince != 0 && now - _hiddenSince > 600_000) screens.Clear();

        if (playing) CountTurn(w, now); else _turnTick = 0;
        _why = why;
        if (screens.Count == 0) { Down(); return 700; }
        Up(screens);
        return 400;
    }

    /// <summary>Is it still running, and still the one that started then (0 = not known)?</summary>
    public static bool Alive(int pid, long since)
    {
        try { using var p = Process.GetProcessById(pid); }
        catch (ArgumentException) { return false; }
        catch (Exception) { }
        return since == 0 || Born(pid) is var now && (now == 0 || now == since);
    }

    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(nint process, out long born, out long ended, out long kernel, out long user);

    /// <summary>When a process started, 0 if Windows won't say.</summary>
    public static long Born(int pid)
    {
        nint h = Native.OpenProcess(0x1000, false, pid);
        if (h == 0) return 0;
        try { return GetProcessTimes(h, out long born, out _, out _, out _) ? born : 0; } finally { Native.CloseHandle(h); }
    }

    void CountTurn(WallSettings w, long now)
    {
        if (w.Every <= 0) { _turnLeft = -1; return; }
        if (_turnLeft < 0 || _turnLeft > w.Every * 60_000L) _turnLeft = w.Every * 60_000L;
        if (_turnTick != 0) _turnLeft -= Math.Min(5000, now - _turnTick);
        _turnTick = now;
        if (_turnLeft > 0) return;
        _turnLeft = w.Every * 60_000L;
        _ui(() => { if (Turn(false)) Apply(); });
    }

    /// <summary>On to the next wallpaper in the list. On the UI thread. True if there was another one.</summary>
    public bool Turn(bool byHand)
    {
        var pool = W.Items.Where(i => i.Turn && File.Exists(i.File)).ToList();
        if (pool.Count == 0 && byHand) pool = W.Items.Where(i => File.Exists(i.File)).ToList();
        if (pool.Count == 0) return false;
        bool any = false;
        var taken = new HashSet<string>();
        foreach (var key in W.Layout == "each" ? Screens().Select(s => s.Id).ToList() : new List<string> { "*" })
        {
            string? now = W.Screens.GetValueOrDefault(key);
            var others = pool.Where(i => i.Id != now && !taken.Contains(i.Id)).ToList();
            if (others.Count == 0) continue;
            int at = pool.FindIndex(i => i.Id == now);
            var next = W.Shuffle ? others[Random.Shared.Next(others.Count)] : Enumerable.Range(1, pool.Count).Select(k => pool[(at + k + pool.Count) % pool.Count]).First(others.Contains);
            W.Screens[key] = next.Id;
            taken.Add(next.Id);
            any = true;
        }
        _turnLeft = -1;
        if (any) _s.Save();
        return any;
    }

    // ---------- the process that shows them ----------

    void Down()
    {
        if (_show == null) return;
        _show.Dispose();
        _show = null;
        _sent = "";
        _state = new();
        _slowFor.Clear();
    }

    void Up(List<WallScreen> screens)
    {
        if (_show is { Alive: false })
        {
            // It crashed (a driver, a codec): start it again, but not over and over.
            _show.Dispose();
            _show = null;
            long now = Environment.TickCount64;
            _crashes = now - _crashAt < 120_000 ? _crashes + 1 : 1;
            _crashAt = now;
            App.Note(new Exception($"the wallpaper process ended by itself ({_crashes})"));
        }
        if (_show == null && _crashes >= 4 && Environment.TickCount64 - _crashAt < 300_000) { _why = Tr("وقفت لحالها كذا مرة. جرّب كرت تاني من «الأداء»، أو فيديو تاني."); return; }
        if (_show == null)
        {
            _sent = "";
            _show = WallProcess.Start(Heard);
            if (_show == null) { _crashes = 4; _crashAt = Environment.TickCount64; return; }
        }
        string text = JsonSerializer.Serialize(screens);
        if (text == _sent) return;
        _sent = text;
        lock (_at) foreach (var s in screens) s.Start = _at.GetValueOrDefault(s.Id + s.File);
        _show.Ask(new() { Do = "show", Screens = screens });
    }

    void Heard(WallSaid said)
    {
        if (said.What != "status" || said.Screens == null) return;
        _state = said.Screens;
        var sent = _sent == "" ? null : JsonSerializer.Deserialize<List<WallScreen>>(_sent);
        foreach (var st in said.Screens)
        {
            var s = sent?.FirstOrDefault(x => x.Id == st.Id);
            if (s == null) continue;
            lock (_at) _at[s.Id + s.File] = st.At;
            bool slow = !st.Paused && st.Want > 0 && st.Shown < st.Want * 0.9;
            int n = _slowFor[st.Id] = slow ? _slowFor.GetValueOrDefault(st.Id) + 1 : 0;
            if (n == 8) lock (_tooSlow) if (_tooSlow.Add(s.File + "|" + s.Luid)) _wake.Set(); // CardFor looks for another one
        }
    }

    /// <summary>True if the card it plays on has been too slow for it for a while.</summary>
    public bool Slow(string screen) => _slowFor.GetValueOrDefault(screen) >= 8;

    // ---------- which card ----------

    readonly Dictionary<nint, long> _screenCard = new();
    List<(string Name, long Luid)> _cards = new();
    long _cardsAt;

    List<(string Name, long Luid)> CardsNow()
    {
        if (_cards.Count == 0 || Environment.TickCount64 - _cardsAt > 60_000) { _cards = Dx.Cards(); _cardsAt = Environment.TickCount64; _screenCard.Clear(); }
        return _cards;
    }

    long CardFor(WallSettings w, WallItem item, WallView v)
    {
        var cards = CardsNow();
        if (cards.Count == 0) return 0;
        if (!_screenCard.TryGetValue(v.Monitor, out long own)) own = _screenCard[v.Monitor] = Dx.LuidOf(v.Monitor);
        if (cards.All(c => c.Luid != own)) own = cards[0].Luid;
        lock (_tooSlow) return Choose(w, item, cards, own, luid => _tooSlow.Contains(item.File + "|" + luid));
    }

    public static long Choose(WallSettings w, WallItem item, List<(string Name, long Luid)> cards, long own, Func<long, bool> tooSlow)
    {
        if (w.Card != "auto")
        {
            string? name = w.Card == "integrated" ? w.Cards.FirstOrDefault(c => c.Integrated)?.Name : w.Card;
            return cards.FirstOrDefault(c => c.Name == name) is { Luid: not 0 } hit ? hit.Luid : own;
        }
        // The one the screen is on: nothing has to be copied across, and a laptop's big card stays asleep. Another only if this one can't.
        double Of(long luid) => item.Cards.GetValueOrDefault(cards.First(c => c.Luid == luid).Name, -1);
        bool Bad(long luid) => tooSlow(luid) || Of(luid) is >= 0 and var f && f < item.Need * 1.05;
        if (!Bad(own)) return own;
        var better = cards.Where(c => c.Luid != own && !Bad(c.Luid)).OrderByDescending(c => Of(c.Luid)).ToList();
        if (better.Count > 0) return better[0].Luid;
        return cards.OrderByDescending(c => Of(c.Luid)).First() is var best && Of(best.Luid) > Of(own) ? best.Luid : own;
    }

    // ---------- looking around ----------

    delegate bool MonitorProc(nint monitor, nint dc, nint rect, nint state);
    delegate bool WindowProc(nint hwnd, nint state);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc see, nint state);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowProc see, nint state);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsZoomed(nint hwnd);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint hwnd, int what, out int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfoEx(nint monitor, ref MonitorEx info);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorEx { public int Size; public Native.RECT Monitor, Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }

    static readonly Dictionary<string, string> Ids = new();

    /// <summary>The PC's screens, the main one first.</summary>
    public static List<WallView> Screens()
    {
        var list = new List<WallView>();
        EnumDisplayMonitors(0, 0, (m, _, _, _) =>
        {
            var i = new MonitorEx { Size = Marshal.SizeOf<MonitorEx>() };
            if (!GetMonitorInfoEx(m, ref i)) return true;
            var mode = new Native.DEVMODE { dmSize = (short)Marshal.SizeOf<Native.DEVMODE>() };
            double hz = Native.EnumDisplaySettings(i.Device, Native.ENUM_CURRENT_SETTINGS, ref mode) && mode.dmDisplayFrequency > 1 ? mode.dmDisplayFrequency : 60;
            string id, name = "";
            var dd = new Native.DISPLAY_DEVICE { cb = Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
            if (Native.EnumDisplayDevices(i.Device, 0, ref dd, 1)) name = dd.DeviceString;
            id = string.IsNullOrEmpty(dd.DeviceID) ? i.Device : dd.DeviceID; // stays the same when screens are renumbered
            list.Add(new(id, name, m, i.Monitor, i.Work, hz, (i.Flags & 1) != 0));
            return true;
        }, 0);
        return list.OrderByDescending(v => v.Main).ThenBy(v => v.Rect.Left).ToList();
    }

    static readonly HashSet<string> Shell = new() { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow", "Windows.UI.Core.CoreWindow" };

    /// <summary>The programs that count as open now, for the checks.</summary>
    public static List<string> OpenAll() { var l = new List<string>(); Look(false, out _, l); return l; }

    public static string OpenNow() => Look(false, out _).Select(v => v.Open).FirstOrDefault(o => o != "") ?? "";

    /// <summary>What's in front of every screen's wallpaper. front = the program being used ("" = the desktop, or us).</summary>
    static List<WallView> Look(bool together, out string front, List<string>? counted = null)
    {
        var screens = Screens();
        var windows = new List<(nint Hwnd, Native.RECT R, bool Max, uint Pid, bool App)>();
        uint me = (uint)Environment.ProcessId;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || Native.IsIconic(h)) return true;
            long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
            if ((ex & (Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW)) != 0) return true; // overlays: you see through them
            if (!Native.GetWindowRect(h, out var r) || r.Width < 200 || r.Height < 150) return true;
            if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true; // on another desktop, or a sleeping app
            Native.GetWindowThreadProcessId(h, out uint pid);
            if (pid == me || Shell.Contains(Native.ClassName(h))) return true;
            windows.Add((h, r, IsZoomed(h), pid, IsApp(ex, Native.WindowText(h))));
            counted?.Add($"{ProcessNames.Name((int)pid)} {r.Width}×{r.Height}{(windows[^1].App ? "" : " (not a program's)")} {ex:X}");
            return true;
        }, 0);

        for (int i = 0; i < screens.Count; i++)
        {
            var s = screens[i];
            bool full = windows.Any(x => !x.Max && Covers(x.R, s.Rect));
            uint open = windows.FirstOrDefault(x => x.App && On(x.R, s.Rect)).Pid;
            screens[i] = s with { Full = full, Covered = full || Hidden(s.Work, windows.Select(x => x.R).ToList()), Open = open == 0 ? "" : ProcessNames.Name((int)open) };
        }
        if (together && screens.Any(s => s.Covered))
            for (int i = 0; i < screens.Count; i++) screens[i] = screens[i] with { Covered = true, Full = screens.Any(s => s.Full) };
        if (together && screens.FirstOrDefault(s => s.Open != "") is { } busy)
            for (int i = 0; i < screens.Count; i++) screens[i] = screens[i] with { Open = busy.Open };

        front = "";
        nint f = Native.GetForegroundWindow();
        if (f != 0 && !Shell.Contains(Native.ClassName(f)))
        {
            Native.GetWindowThreadProcessId(f, out uint pid);
            if (pid != me) front = ProcessNames.Name((int)pid);
        }
        return screens;
    }

    /// <summary>A program the user opened, and not something that merely floats around: it would be in Alt+Tab.</summary>
    public static bool IsApp(long ex, string title) => title != "" && ((ex & Native.WS_EX_NOACTIVATE) == 0 || (ex & 0x40000 /* APPWINDOW */) != 0);

    /// <summary>Enough of it is on this screen to say that it's open there.</summary>
    public static bool On(Native.RECT w, Native.RECT s) => Math.Min(w.Right, s.Right) - Math.Max(w.Left, s.Left) >= 60 && Math.Min(w.Bottom, s.Bottom) - Math.Max(w.Top, s.Top) >= 60;

    static bool Covers(Native.RECT w, Native.RECT s) => w.Left <= s.Left && w.Top <= s.Top && w.Right >= s.Right && w.Bottom >= s.Bottom;

    /// <summary>True when windows, one or several side by side, leave nothing of the screen (without the taskbar) to see.</summary>
    public static bool Hidden(Native.RECT work, List<Native.RECT> windows)
    {
        const int across = 32, down = 18;
        for (int y = 0; y < down; y++)
            for (int x = 0; x < across; x++)
            {
                int px = work.Left + (2 * x + 1) * work.Width / (2 * across), py = work.Top + (2 * y + 1) * work.Height / (2 * down);
                if (!windows.Any(w => px >= w.Left && px < w.Right && py >= w.Top && py < w.Bottom)) return false;
            }
        return true;
    }

    HashSet<string> _running = new();
    long _runningAt;
    HashSet<string> Running()
    {
        if (Environment.TickCount64 - _runningAt < 3000) return _running;
        _runningAt = Environment.TickCount64;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses()) using (p) set.Add(p.ProcessName);
        return _running = set;
    }

    [StructLayout(LayoutKind.Sequential)] struct Power { public byte Ac, Flag, Percent, Saver; public int Left, Full; }
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out Power p);
    static bool OnBattery() => GetSystemPowerStatus(out var p) && p.Ac == 0;

    bool _heard;
    long _heardAt, _listenAt;
    bool OtherSound()
    {
        long now = Environment.TickCount64;
        if (now - _listenAt >= 900)
        {
            _listenAt = now;
            if (Loudness.Others(_show?.Pid ?? 0)) { _heard = true; _heardAt = now; }
            else if (now - _heardAt > 3000) _heard = false; // the quiet between two songs isn't the end
        }
        return _heard;
    }

    // ---------- the list ----------

    async Task<WallSaid> Job(WallAsk ask, Action<double>? step = null, CancellationToken stop = default)
    {
        await _jobGate.WaitAsync();
        try
        {
            if (_jobs is not { Alive: true }) { _jobs?.Dispose(); _jobs = await Task.Run(() => WallProcess.Start(_ => { })); }
            if (_jobs == null) return new() { Error = Tr("ما زبط تشغيل قارئ الفيديو.") };
            var said = await _jobs.Job(ask, step, stop);
            Interlocked.Exchange(ref _jobsUsed, Environment.TickCount64);
            return said;
        }
        finally { _jobGate.Release(); if (_thread == null) _ = LetGo(); }
    }

    async Task LetGo() // no thread yet to close it when it's idle
    {
        await Task.Delay(21_000);
        if (_thread != null || Environment.TickCount64 - Interlocked.Read(ref _jobsUsed) < 20_000 || !_jobGate.Wait(0)) return;
        _jobs?.Dispose();
        _jobs = null;
        _jobGate.Release();
    }

    public async Task<List<GpuInfo>> ReadCards()
    {
        var said = await Job(new() { Do = "cards" });
        if (said.Cards is { Count: > 0 } cards) { W.Cards = cards; _s.Save(); }
        return W.Cards;
    }

    static string PreviewFile(string source) => Path.Combine(Thumbs, "we-" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(source.ToLowerInvariant())))[..12] + ".jpg");
    public string PreviewFile(WallPick p) => PreviewFile(p.File);

    /// <summary>A large still of the wallpaper on the main screen, for the panel's glass. Null: there's none, so Windows' own shows.</summary>
    public async Task<string?> Still()
    {
        try
        {
            var w = _s.Wall;
            if (!w.On || w.On_(Screens().FirstOrDefault(s => s.Main)?.Id ?? "*") is not { } item || !File.Exists(item.File)) return null;
            string to = Path.Combine(Thumbs, $"still-{item.Id}.jpg");
            if (File.Exists(to) && File.GetLastWriteTimeUtc(to) >= File.GetLastWriteTimeUtc(item.File)) return to;
            if (InGame) return File.Exists(Thumb(item)) ? Thumb(item) : null; // the game keeps the graphics card to itself
            Directory.CreateDirectory(Thumbs);
            long luid = await Task.Run(() => Dx.Cards().FirstOrDefault().Luid);
            var said = await Job(new() { Do = "probe", File = item.File, To = to, Luid = luid, W = 1920, H = 1080 });
            return said.Info != null && File.Exists(to) ? to : File.Exists(Thumb(item)) ? Thumb(item) : null;
        }
        catch (Exception ex) { App.Note(ex); return null; }
    }

    /// <summary>Small pictures for Wallpaper Engine's list. True if there are new ones.</summary>
    public async Task<bool> MakePreviews(List<WallPick> picks)
    {
        try { Directory.CreateDirectory(Thumbs); } catch (Exception) { return false; }
        long luid = await Task.Run(() => Dx.Cards().FirstOrDefault().Luid);
        bool any = false;
        foreach (var p in picks)
            if (p.Preview != null && !File.Exists(PreviewFile(p)))
                any |= (await Job(new() { Do = "probe", File = p.Preview, To = PreviewFile(p), Luid = luid })).Info != null;
        return any;
    }

    static string Full(string file) { try { return Path.GetFullPath(file); } catch (Exception) { return file; } }

    /// <summary>Everything that can be a wallpaper among these files and folders.</summary>
    public static List<string> Expand(IEnumerable<string> paths)
    {
        var all = new List<string>();
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
                try { all.AddRange(Directory.EnumerateFiles(p, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 6 }).Where(WallFiles.Known).Take(2000)); } catch (Exception) { }
            else if (File.Exists(p)) all.Add(p);
        }
        return all.Select(Full).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Adds files to the list; tells what couldn't be added and why. On the UI thread.</summary>
    public async Task<(List<WallItem> Added, List<string> Bad, int Had)> Import(IReadOnlyList<(string File, string? Name)> files, Action<int, int>? step = null)
    {
        var added = new List<WallItem>();
        var bad = new List<string>();
        int had = 0, n = 0;
        try { Directory.CreateDirectory(Thumbs); } catch (Exception) { }
        long luid = await Task.Run(() => Dx.Cards().FirstOrDefault().Luid);
        foreach (var (file, name) in files)
        {
            step?.Invoke(++n, files.Count);
            if (W.Items.Any(i => i.File.Equals(file, StringComparison.OrdinalIgnoreCase))) { had++; continue; }
            if (!WallFiles.Known(file)) { bad.Add(Tf($"{Path.GetFileName(file)}: مو فيديو ولا صورة.")); continue; }
            var item = new WallItem { Id = WallSettings.NewId(), File = file, Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(file) : name.Trim() };
            var said = await Job(new() { Do = "probe", File = file, To = Thumb(item), Luid = luid });
            if (said.Info is not { } v) { bad.Add($"{Path.GetFileName(file)}: {said.Error ?? Tr("ما انقرا.")}"); continue; }
            (item.W, item.H, item.Fps, item.Seconds, item.Codec, item.Sound, item.Hdr) = (v.Width, v.Height, Math.Round(v.Fps, 3), Math.Round(v.Seconds, 2), v.Codec, v.Sound, v.Hdr);
            if (W.Items.Any(i => i.File.Equals(file, StringComparison.OrdinalIgnoreCase))) { had++; continue; } // two imports at once
            W.Items.Add(item);
            W.Removed.RemoveAll(r => r.Equals(file, StringComparison.OrdinalIgnoreCase));
            added.Add(item);
        }
        if (added.Count > 0)
        {
            if (W.Items.All(i => i.Id != W.Screens.GetValueOrDefault("*"))) W.Screens["*"] = added[0].Id;
            _s.Save();
            Apply();
        }
        return (added, bad, had);
    }

    /// <summary>"Name (2560x1440 180)" without the numbers.</summary>
    static string Plain(string file) => System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(file), @" \(\d+x\d+ \d+\)$", "");

    /// <summary>New files in the watched folders and in the HUD's own.</summary>
    public async Task<int> Rescan()
    {
        var folders = W.Folders.Append(Usual).Append(Own).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (folders.Count == 0) return 0;
        var have = W.Items.Select(i => i.File).Concat(W.Removed).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = await Task.Run(() => Expand(folders).Where(f => !have.Contains(f) && !Path.GetFileName(f).StartsWith(Path.GetFileNameWithoutExtension(Unfinished))).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        return fresh.Count == 0 ? 0 : (await Import(fresh.Select(f => (f, (string?)Plain(f))).ToList())).Added.Count;
    }

    /// <summary>Off the list; the file itself stays where it is. On the UI thread.</summary>
    public void Remove(WallItem item)
    {
        W.Items.Remove(item);
        if (W.Folders.Count > 0 || Ours(item)) W.Removed.Add(item.File); // or it would come back
        foreach (var key in W.Screens.Where(s => s.Value == item.Id).Select(s => s.Key).ToList()) W.Screens.Remove(key);
        if (W.Screens.Count == 0 && W.Items.Count > 0) W.Screens["*"] = W.Items[0].Id;
        try { File.Delete(Thumb(item)); File.Delete(Path.Combine(Thumbs, $"still-{item.Id}.jpg")); } catch (Exception) { }
        _s.Save();
        Apply();
        _ = Quieted(item.Tracks.Select(t => t.File).Where(f => W.Items.All(i => i.Tracks.All(t => t.File != f))).ToList());
    }

    /// <summary>The sounds that were kept for it go with it, once the player has let go of them.</summary>
    static async Task Quieted(List<string> files)
    {
        for (int k = 0; k < 24 && files.Count > 0; k++, await Task.Delay(500))
            foreach (var f in files.ToList()) try { if (f.StartsWith(Thumbs, StringComparison.OrdinalIgnoreCase)) File.Delete(f); files.Remove(f); } catch (Exception) { }
    }

    /// <summary>Not the ones in Steam's folders: those are Wallpaper Engine's, and Steam would only bring them back.</summary>
    public static bool CanDelete(WallItem item) => File.Exists(item.File) && !item.File.Contains(@"\steamapps\", StringComparison.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileOperation { public nint Hwnd; public uint What; public string From; public string? To; public ushort Flags; public int Stopped; public nint Names; public string? Title; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperationW(ref FileOperation op);

    /// <summary>Into the bin without asking; but if there's no room for it in there, Windows asks before it's gone for good.</summary>
    static void Recycle(string file)
    {
        var op = new FileOperation { What = 3, From = file + "\0", Flags = 0x40 | 0x10 | 0x4000 | 0x4 };
        SHFileOperationW(ref op);
    }

    /// <summary>Off the list, and the file into the recycle bin. Returns what went wrong, if anything. On the UI thread.</summary>
    public async Task<string?> Delete(WallItem item)
    {
        string file = item.File;
        Remove(item);
        if (!CanDelete(item)) return null;
        if (!W.Removed.Contains(file)) W.Removed.Add(file); // no folder brings it back meanwhile
        string? error = null;
        for (int k = 0; k < 40; k++) // it may still be playing
        {
            try { using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } error = null; break; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = ex.Message; }
            await Task.Delay(300);
        }
        if (error == null)
            await Task.Run(() => Recycle(file));
        if (!File.Exists(file)) W.Removed.RemoveAll(r => r.Equals(file, StringComparison.OrdinalIgnoreCase)); // taken out of the bin again, it's welcome
        _s.Save();
        return File.Exists(file) ? error ?? Tr("الملف لسا مكانه.") : null;
    }

    /// <summary>How many frames per second each card gets through. Never during a game.</summary>
    public async Task<string?> Measure(WallItem item)
    {
        if (InGame) return Tr("في لعبة مفتوحة. بيخلص القياس لما تسكّرها.");
        if (item.Fps <= 0) return null;
        if (W.Cards.Count == 0) await ReadCards();
        var cards = await Task.Run(Dx.Cards);
        var main = Screens()[0].Rect;
        string? error = null;
        foreach (var c in cards)
        {
            var said = await Job(new() { Do = "measure", File = item.File, Luid = c.Luid, W = main.Width, H = main.Height });
            if (said.Error == null) item.Cards[c.Name] = Math.Round(said.Fps);
            else { item.Cards.Remove(c.Name); error = $"{c.Name}: {said.Error}"; }
        }
        lock (_tooSlow) _tooSlow.RemoveWhere(k => k.StartsWith(item.File + "|"));
        _s.Save();
        Apply();
        return error;
    }

    /// <summary>Where the made and downloaded ones go. A place on a drive that isn't there now (unplugged, or settings from another PC) is passed over.</summary>
    public static string Own => _place != "" && Directory.Exists(Path.GetPathRoot(_place)) ? _place : Usual;
    static volatile string _place = "";

    /// <summary>In a folder that the HUD keeps its own in, this one or an earlier one.</summary>
    static bool Ours(WallItem i) => Path.GetDirectoryName(i.File) is { } d && (d.Equals(Usual, StringComparison.OrdinalIgnoreCase) || d.Equals(Own, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(d).Equals("GameHUD", StringComparison.OrdinalIgnoreCase));

    /// <summary>The HUD's own that are still in an earlier place.</summary>
    public List<WallItem> Elsewhere() => W.Items.Where(i => Ours(i) && !Own.Equals(Path.GetDirectoryName(i.File), StringComparison.OrdinalIgnoreCase) && File.Exists(i.File)).ToList();

    /// <summary>From now on they go into a folder "GameHUD" in there ("" = back to the usual place). Returns what's wrong with it, if anything. On the UI thread.</summary>
    public string? Settle(string folder)
    {
        if (folder != "")
        {
            // Always a folder of its own: everything in it joins the list, and nobody wants a whole drive in there.
            if (!Path.GetFileName(folder.TrimEnd('\\')).Equals("GameHUD", StringComparison.OrdinalIgnoreCase)) folder = Path.Combine(folder, "GameHUD");
            try
            {
                Directory.CreateDirectory(folder);
                string probe = Path.Combine(folder, $"GameHUD-{Environment.ProcessId}.tmp");
                using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return Tr("ما بقدر اكتب بهالمجلد: ") + ex.Message; }
        }
        W.Place = folder.Equals(Usual, StringComparison.OrdinalIgnoreCase) ? "" : folder;
        _s.Save();
        Apply();
        return null;
    }

    /// <summary>Brings the ones from earlier places here. An old file goes only after its copy is whole. On the UI thread.</summary>
    public async Task<(int Moved, string? Error)> Gather(Action<int, int, double> step, CancellationToken stop)
    {
        var items = Elsewhere();
        string dir = Own;
        int moved = 0;
        string? error = null;
        var old = new List<string>();
        try
        {
            long all = items.Sum(i => new FileInfo(i.File).Length);
            Directory.CreateDirectory(dir);
            if (new DriveInfo(Path.GetPathRoot(dir)!).AvailableFreeSpace < all + 2L * 1024 * 1024 * 1024) return (0, Tr("ما في مساحة كافية عالقرص الجديد."));
            foreach (var item in items)
            {
                string was = item.File, to = FreeName(dir, Path.GetFileName(was)), part = to + ".part";
                int n = moved;
                try
                {
                    await Task.Run(async () =>
                    {
                        await using (var a = new FileStream(was, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous))
                        await using (var b = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.Asynchronous))
                        {
                            var buffer = new byte[1 << 20];
                            long done = 0, size = Math.Max(1, a.Length);
                            for (int k; (k = await a.ReadAsync(buffer, stop)) > 0;) { await b.WriteAsync(buffer.AsMemory(0, k), stop); step(n + 1, items.Count, (double)(done += k) / size); }
                            await b.FlushAsync(stop);
                            b.Flush(true);
                        }
                        if (new FileInfo(part).Length != new FileInfo(was).Length) throw new IOException(Tr("النسخة طلعت ناقصة."));
                        File.SetLastWriteTimeUtc(part, File.GetLastWriteTimeUtc(was));
                        File.Move(part, to);
                    }, stop);
                }
                finally { try { File.Delete(part); } catch (Exception) { } }
                item.File = to;
                old.Add(was);
                W.Removed.Add(was); // should it be impossible to delete, it must not come back as a second one
                moved++;
            }
        }
        catch (OperationCanceledException) { error = Tr("توقف النقل."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = ex.Message; }
        if (moved == 0) return (0, error);
        _s.Save();
        Apply(); // the one that's playing goes on from its new place, and lets go of the old file
        for (int tries = 0; old.Count > 0 && tries < 24; tries++)
        {
            foreach (var f in old.ToList()) try { File.Delete(f); old.Remove(f); W.Removed.Remove(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (old.Count > 0) await Task.Delay(500);
        }
        _s.Save();
        if (old.Count > 0) error ??= Tf($"انتقلت، بس {(old.Count == 1 ? Tr("نسخة قديمة وحدة ما انحذفت") : Tf($"{old.Count} نسخ قديمة ما انحذفت"))} لأنها مستعملة: {old[0]}");
        return (moved, error);
    }

    static string Usual => Environment.GetEnvironmentVariable("GAMEHUD_WALLS") is { Length: > 0 } d ? Path.Combine(d, "made") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "GameHUD");

    static string FreeName(string dir, string name)
    {
        string to = Path.Combine(dir, name);
        for (int k = 2; File.Exists(to); k++) to = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(name)} ({k}){Path.GetExtension(name)}");
        return to;
    }

    /// <summary>A copy no bigger than the biggest screen and no faster than fps, next to the others in the list. The original stays.</summary>
    public async Task<(WallItem? Copy, string? Error)> Lighter(WallItem item, double fps, Action<double> step, CancellationToken stop)
    {
        if (InGame) return (null, Tr("في لعبة مفتوحة. سكّرها وجرّب."));
        if (W.Cards.Count == 0) await ReadCards();
        long luid = await Strongest();
        var screen = Screens().Select(s => s.Rect).MaxBy(r => (long)r.Width * r.Height);
        var info = new VideoInfo(item.W, item.H, item.Fps, item.Seconds, item.Codec, item.Sound, item.Hdr);
        var plan = WallConvert.Plan(info, screen.Width, screen.Height, fps);
        Directory.CreateDirectory(Own);
        if (new DriveInfo(Path.GetPathRoot(Own)!).AvailableFreeSpace < 2L * 1024 * 1024 * 1024) return (null, Tr("ما في مساحة كافية عالقرص."));
        string label = $"{plan.H}p {Math.Round(plan.Fps)}";
        string safe = string.Concat(item.Name.Split(Path.GetInvalidFileNameChars())).Trim(' ', '.');
        string to = FreeName(Own, $"{(safe == "" ? "wallpaper" : safe.Length > 80 ? safe[..80] : safe)} ({label}).mp4");
        var said = await Heavy(new() { Do = "convert", File = item.File, To = to, Luid = luid, W = screen.Width, H = screen.Height, Fps = fps }, step, stop);
        if (said.Error != null) return (null, said.Error);
        var (added, bad, _) = await Import(new[] { (to, (string?)$"{item.Name} ({label})") });
        if (added.Count == 0) return (null, bad.FirstOrDefault());
        var copy = added[0];
        (copy.Fit, copy.Speed, copy.Brightness, copy.Contrast, copy.Saturation, copy.Volume, copy.Turn) = (item.Fit, item.Speed, item.Brightness, item.Contrast, item.Saturation, item.Volume, item.Turn);
        if (item.Tracks.Count > 0) (copy.Tracks, copy.Sound) = (item.Tracks.ToList(), true);
        _s.Save();
        return (copy, null);
    }

    /// <summary>The size of a ready-made wallpaper: as many lines as asked for, in the shape of the screen(s) it's for.</summary>
    public static (int W, int H) SceneSize(int lines, string layout, IReadOnlyList<WallView> screens)
    {
        double shape = 16 / 9.0;
        if (screens.Count > 0)
        {
            var r = screens.Select(s => s.Rect).MaxBy(x => (long)x.Width * x.Height);
            shape = (double)r.Width / r.Height;
            if (layout == "span") shape = (double)(screens.Max(s => s.Rect.Right) - screens.Min(s => s.Rect.Left)) / (screens.Max(s => s.Rect.Bottom) - screens.Min(s => s.Rect.Top));
        }
        shape = Math.Clamp(shape, 0.25, 6);
        double w = shape >= 1 ? lines * shape : lines, h = shape >= 1 ? lines : lines / shape;
        double fit = Math.Min(1, 4096 / Math.Max(w, h)); // bigger would need a kind of video that not every Windows can read
        return ((int)Math.Round(w * fit / 2) * 2, (int)Math.Round(h * fit / 2) * 2);
    }

    public static string MadeTag(Scene s, int w, int h, int fps) => $"{s.Id}|{w}x{h}|{fps}";

    /// <summary>The wallpaper made from this scene earlier, if it's still there.</summary>
    public WallItem? MadeBefore(Scene s, int w, int h, int fps) => W.Items.FirstOrDefault(i => i.Made == MadeTag(s, w, h, fps) && File.Exists(i.File));

    /// <summary>Makes one of the HUD's own wallpapers: draws it into a video once, in Own. On the UI thread.</summary>
    public Task<(WallItem? Item, string? Error)> Make(Scene scene, int lines, int fps, Action<double> step, CancellationToken stop)
    {
        var (w, h) = SceneSize(lines, W.Layout, Screens());
        return Draw(scene, scene.Id, scene.Name, MadeTag(scene, w, h, fps), lines, w, h, fps, step, stop);
    }

    /// <summary>The same for a picture of the user's own, brought to life.</summary>
    public Task<(WallItem? Item, string? Error)> Make(LiveArt art, int lines, int fps, Action<double> step, CancellationToken stop)
    {
        var (w, h) = SceneSize(lines, W.Layout, Screens());
        if (!File.Exists(art.Picture)) return Task.FromResult<(WallItem?, string?)>((null, NoPicture));
        string name = Path.GetFileNameWithoutExtension(art.Picture).Trim(' ', '.');
        return Draw(LiveArt.Scene, art.ToString(), name == "" ? Tr("صورة حيّة") : name.Length > 60 ? name[..60].Trim() : name, $"{art}|{w}x{h}|{fps}", lines, w, h, fps, step, stop);
    }

    async Task<(WallItem? Item, string? Error)> Draw(Scene scene, string what, string title, string tag, int lines, int w, int h, int fps, Action<double> step, CancellationToken stop)
    {
        if (W.Items.FirstOrDefault(i => i.Made == tag && File.Exists(i.File)) is { } old) return (old, null);
        if (InGame) return (null, Tr("في لعبة مفتوحة. سكّرها وجرّب."));
        bool own = scene != LiveArt.Scene;
        string name = $"{title} ({lines}p {fps})", to = Path.Combine(Own, $"{title} ({w}x{h} {fps}).mp4");
        string part = Path.Combine(Own, Unfinished);
        try
        {
            Directory.CreateDirectory(Own);
            if (!own) to = FreeName(Own, Path.GetFileName(to)); // other settings, or another picture with the same name
            if (!File.Exists(to)) // only taken off the list? It's still good
            {
                if (new DriveInfo(Path.GetPathRoot(Own)!).AvailableFreeSpace < 2L * 1024 * 1024 * 1024 + 2 * Scenes.Size(scene, w, h, fps)) return (null, Tr("ما في مساحة كافية عالقرص."));
                if (W.Cards.Count == 0) await ReadCards();
                var said = await Heavy(new() { Do = "scene", File = what, To = part, Luid = await Strongest(), W = w, H = h, Fps = fps }, step, stop);
                if (said.Error == WallProcess.Broke || said.Error == WallProcess.Stuck) return (null, Tr("كرتك ما قدر يكمّل الرسم. جرّب دقة أقل."));
                if (said.Error != null) return (null, said.Error);
                File.Move(part, to, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, ex.Message); }
        var (added, bad, _) = await Import(new[] { (to, (string?)name) });
        var item = added.FirstOrDefault() ?? W.Items.FirstOrDefault(i => i.File.Equals(to, StringComparison.OrdinalIgnoreCase));
        if (item == null) return (null, bad.FirstOrDefault());
        item.Made = tag;
        _s.Save();
        return (item, null);
    }

    /// <summary>A small, quick one to look at before making the real thing. The file is the caller's to delete.</summary>
    public async Task<(string? File, string? Error)> Try(LiveArt art, CancellationToken stop)
    {
        if (InGame) return (null, Tr("في لعبة مفتوحة. سكّرها وجرّب."));
        if (!File.Exists(art.Picture)) return (null, NoPicture);
        var (w, h) = SceneSize(540, W.Layout, Screens());
        double fit = Math.Min(1, 960.0 / Math.Max(w, h));
        string to = Path.Combine(Path.GetTempPath(), $"GameHUD-look-{Environment.ProcessId}-{++_tries}.mp4");
        if (W.Cards.Count == 0) await ReadCards();
        var said = await Heavy(new() { Do = "scene", File = art.ToString(), To = to, Luid = await Strongest(), W = (int)(w * fit / 2) * 2, H = (int)(h * fit / 2) * 2, Fps = 30 }, _ => { }, stop);
        return said.Error == null ? (to, null) : (null, said.Error == WallProcess.Broke || said.Error == WallProcess.Stuck ? Tr("كرتك ما قدر يرسمها.") : said.Error);
    }
    int _tries;
    static string NoPicture => Tr("الصورة مو موجودة بمكانها.");

    const string Unfinished = "GameHUD-making.mp4";

    readonly List<CancellationTokenSource> _heavy = new();
    /// <summary>A job that keeps the card busy for a while: over at once when a game starts.</summary>
    async Task<WallSaid> Heavy(WallAsk ask, Action<double> step, CancellationToken stop)
    {
        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop);
        _heavy.Add(both);
        try
        {
            var said = await Job(ask, step, both.Token);
            if (said.Error != null && both.IsCancellationRequested && !stop.IsCancellationRequested) said.Error = Tr("فتحت لعبة، فوقّفت الرسم مشان ما ياخد من كرتك. كمّل بعد اللعب.");
            return said;
        }
        finally { _heavy.Remove(both); }
    }

    /// <summary>The strong card does the making, whichever one will play it.</summary>
    async Task<long> Strongest()
    {
        var cards = await Task.Run(Dx.Cards);
        return cards.OrderByDescending(c => W.Cards.FirstOrDefault(x => x.Name == c.Name) is { } g ? (g.Integrated ? 0 : 1_000_000) + g.MemoryMB : 0).FirstOrDefault().Luid;
    }

    static readonly HttpClient Web = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Downloads a direct link to a video or picture into Own; returns the file.</summary>
    public static async Task<string> Fetch(string link, Action<double>? step, CancellationToken stop)
    {
        if (!Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new InvalidOperationException(Tr("هاد مو رابط."));
        using var r = await Web.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, stop);
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException(Tf($"الموقع ما عطى الملف ({(int)r.StatusCode})."));
        string name = r.Content.Headers.ContentDisposition?.FileNameStar ?? r.Content.Headers.ContentDisposition?.FileName?.Trim('"') ?? Uri.UnescapeDataString(Path.GetFileName((r.RequestMessage?.RequestUri ?? uri).AbsolutePath));
        name = string.Concat(Path.GetFileName(name).Split(Path.GetInvalidFileNameChars())).Trim(' ', '.');
        if (!WallFiles.Known(name))
        {
            string? ext = r.Content.Headers.ContentType?.MediaType switch { "video/mp4" => ".mp4", "video/webm" => ".webm", "video/quicktime" => ".mov", "video/x-matroska" => ".mkv", "image/gif" => ".gif", "image/jpeg" => ".jpg", "image/png" => ".png", "image/webp" => ".webp", _ => null };
            if (ext == null) throw new InvalidOperationException(Tr("الرابط بيفتح صفحة، مو ملف فيديو. لازم رابط مباشر للملف (بيخلص بـ mp4 أو webm مثلاً)."));
            name = (Path.GetFileNameWithoutExtension(name) is { Length: > 0 } n ? n : "wallpaper") + ext;
        }
        string dir = Own;
        Directory.CreateDirectory(dir);
        long size = r.Content.Headers.ContentLength ?? 0, free = new DriveInfo(Path.GetPathRoot(dir)!).AvailableFreeSpace;
        if (size > free - 2L * 1024 * 1024 * 1024) throw new InvalidOperationException(Tr("ما في مساحة كافية عالقرص."));
        string to = FreeName(dir, name), part = to + ".part";
        try
        {
            await using (var web = await r.Content.ReadAsStreamAsync(stop))
            await using (var file = File.Create(part))
            {
                var buffer = new byte[1 << 17];
                long got = 0, limit = Math.Max(0, free - 2L * 1024 * 1024 * 1024);
                for (int k; (k = await web.ReadAsync(buffer, stop)) > 0;)
                {
                    await file.WriteAsync(buffer.AsMemory(0, k), stop);
                    if ((got += k) > limit) throw new InvalidOperationException(Tr("ما في مساحة كافية عالقرص."));
                    if (size > 0) step?.Invoke((double)got / size);
                }
            }
            File.Move(part, to);
            return to;
        }
        catch { try { File.Delete(part); } catch (Exception) { } throw; }
    }

    /// <summary>For tests: a shorter film, and how the last one went.</summary>
    public double FilmSeconds;
    public string? How;

    public bool InGame => _gamePid is not 0 and var p && Alive(p, _gameSince);

    /// <summary>One of Wallpaper Engine's that isn't a video: filmed into one, with its sounds.</summary>
    public async Task<(WallItem? Item, string? Error)> Film(WallPick pick, Action<double> step, CancellationToken stop)
    {
        string tag = "engine|" + pick.File;
        if (W.Items.FirstOrDefault(i => i.Made == tag && File.Exists(i.File)) is { } old) return (old, null);
        if (InGame) return (null, Tr("في لعبة مفتوحة. سكّرها وجرّب."));
        if (EngineExe() == null) return (null, Tr("ما لقيت Wallpaper Engine على هالجهاز."));
        var screen = Screens().Select(s => s.Rect).MaxBy(r => (long)r.Width * r.Height);
        double fit = Math.Min(1, 3840.0 / Math.Max(screen.Width, screen.Height));
        var (w, h) = ((int)(screen.Width * fit) & ~1, (int)(screen.Height * fit) & ~1);
        string safe = string.Concat(pick.Name.Split(Path.GetInvalidFileNameChars())).Trim(' ', '.'), part = Path.Combine(Own, Unfinished);
        if (safe.Length > 80) safe = safe[..80].Trim(' ', '.');
        WallSaid said;
        string to;
        try
        {
            Directory.CreateDirectory(Own);
            if (new DriveInfo(Path.GetPathRoot(Own)!).AvailableFreeSpace < 3L * 1024 * 1024 * 1024) return (null, Tr("ما في مساحة كافية عالقرص."));
            said = await Heavy(new() { Do = "film", File = pick.File, To = part, W = w, H = h, Seconds = FilmSeconds }, step, stop);
            How = said.How;
            if (said.Error != null) return (null, said.Error);
            to = FreeName(Own, (safe == "" ? "wallpaper" : safe) + ".mp4");
            File.Move(part, to);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, ex.Message); }
        var (added, bad, _) = await Import(new[] { (to, (string?)pick.Name) });
        var item = added.FirstOrDefault() ?? W.Items.FirstOrDefault(i => i.File.Equals(to, StringComparison.OrdinalIgnoreCase));
        if (item == null) return (null, bad.FirstOrDefault());
        item.Made = tag;
        foreach (var t in said.Tracks ?? new())
            try
            {
                string kept = Path.Combine(Thumbs, $"{item.Id}-{item.Tracks.Count + 1}{Path.GetExtension(t.File)}");
                File.Move(t.File, kept, true);
                item.Tracks.Add(new() { File = kept, Volume = t.Volume });
                item.Sound = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Note(ex); }
        _s.Save();
        return (item, null);
    }

    /// <summary>Wallpaper Engine's wallpapers on this PC: the videos, and those only it can draw (scenes, web pages).</summary>
    public static (List<WallPick> Videos, List<WallPick> Drawn) FromEngine()
    {
        var list = new List<WallPick>();
        var drawn = new List<WallPick>();
        var roots = new List<string>();
        foreach (var lib in GameLibrary.SteamFolders())
        {
            roots.Add(Path.Combine(lib, "steamapps", "workshop", "content", "431960"));
            foreach (var p in new[] { "myprojects", "defaultprojects" }) roots.Add(Path.Combine(lib, "steamapps", "common", "wallpaper_engine", "projects", p));
        }
        foreach (var root in roots.Where(Directory.Exists))
            foreach (var dir in Directory.EnumerateDirectories(root))
                try
                {
                    string about = Path.Combine(dir, "project.json");
                    if (!File.Exists(about)) continue;
                    using var j = JsonDocument.Parse(File.ReadAllText(about), new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                    string? V(string k) => j.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                    string kind = V("type")?.ToLowerInvariant() ?? "", look = Path.Combine(dir, Path.GetFileName(V("preview") ?? "preview.jpg"));
                    if (kind is "scene" or "web") { drawn.Add(new(V("title") is { Length: > 0 } t ? t : Path.GetFileName(dir), about, File.Exists(look) ? look : null)); continue; }
                    if (kind != "video") continue;
                    string file = Path.GetFullPath(Path.Combine(dir, V("file") ?? ""));
                    if (!file.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(file) || !WallFiles.Known(file)) continue;
                    list.Add(new(V("title") ?? Path.GetFileNameWithoutExtension(file), file, File.Exists(look) ? look : null));
                }
                catch (Exception) { }
        static List<WallPick> Sorted(List<WallPick> l) => l.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return (Sorted(list), Sorted(drawn));
    }

    /// <summary>Wallpaper Engine itself, if it's on this PC.</summary>
    public static string? EngineExe() => GameLibrary.SteamFolders().Select(l => Path.Combine(l, "steamapps", "common", "wallpaper_engine", "wallpaper64.exe")).FirstOrDefault(File.Exists);

    public static bool EngineRunning()
    {
        foreach (var name in new[] { "wallpaper64", "wallpaper32" }) { var all = Process.GetProcessesByName(name); foreach (var p in all) p.Dispose(); if (all.Length > 0) return true; }
        return false;
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread != null) _thread.Join(4000); else _jobs?.Dispose();
    }
}

/// <summary>Is another program making sound?</summary>
static unsafe class Loudness
{
    [DllImport("ole32.dll")] static extern int CoInitializeEx(nint r, uint how);
    [DllImport("ole32.dll")] static extern int CoCreateInstance(in Guid cls, nint outer, uint ctx, in Guid iid, out nint obj);
    static readonly Guid Cls = new("bcde0395-e52f-467c-8e3d-c4579291692e"), IEnum = new("a95664d2-9614-4f35-a746-de8db63617e6"), Manager = new("77aa99a0-1bd6-484f-8bc7-2c654c9a9b6f"),
        Control2 = new("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), Meter = new("c02216f6-8c67-4b5b-9d00-d008e73e0064");

    public static bool Others(int wallpaper)
    {
        CoInitializeEx(0, 0);
        nint all = 0, device = 0, manager = 0, list = 0;
        try
        {
            if (CoCreateInstance(Cls, 0, 1, IEnum, out all) < 0) return false;
            nint p;
            if (((delegate* unmanaged<nint, int, int, nint*, int>)Dx.V(all)[4])(all, 0, 1, &p) < 0) return false; // nothing plugged in
            device = p;
            var id = Manager;
            if (((delegate* unmanaged<nint, Guid*, uint, nint, nint*, int>)Dx.V(device)[3])(device, &id, 23, 0, &p) < 0) return false;
            manager = p;
            if (((delegate* unmanaged<nint, nint*, int>)Dx.V(manager)[5])(manager, &p) < 0) return false;
            list = p;
            int n;
            ((delegate* unmanaged<nint, int*, int>)Dx.V(list)[3])(list, &n);
            for (int i = 0; i < n; i++)
            {
                nint one, two = 0, meter = 0;
                if (((delegate* unmanaged<nint, int, nint*, int>)Dx.V(list)[4])(list, i, &one) < 0) continue;
                try
                {
                    int state;
                    if (((delegate* unmanaged<nint, int*, int>)Dx.V(one)[3])(one, &state) < 0 || state != 1) continue;
                    two = Dx.Query(one, Control2);
                    uint pid = 0;
                    if (two != 0) ((delegate* unmanaged<nint, uint*, int>)Dx.V(two)[14])(two, &pid);
                    if (pid == 0 || pid == wallpaper || pid == Environment.ProcessId) continue; // 0 = Windows' own dings
                    meter = Dx.Query(one, Meter);
                    float peak = 0;
                    if (meter != 0 && ((delegate* unmanaged<nint, float*, int>)Dx.V(meter)[3])(meter, &peak) >= 0 && peak > 0.004f) return true;
                }
                finally { Dx.Release(ref meter); Dx.Release(ref two); Dx.Release(ref one); }
            }
            return false;
        }
        finally { Dx.Release(ref list); Dx.Release(ref manager); Dx.Release(ref device); Dx.Release(ref all); }
    }
}

/// <summary>
/// The wallpaper process and the line to it. The HUD runs as administrator; videos come from anywhere, so this one is
/// started with the rights of the desktop's own user when Windows allows it.
/// </summary>
public sealed class WallProcess : IDisposable
{
    readonly Process _p;
    readonly StreamWriter _to;
    readonly StreamReader _from;
    readonly Action<WallSaid> _heard;
    readonly ConcurrentDictionary<int, TaskCompletionSource<WallSaid>> _waiting = new();
    readonly ManualResetEventSlim _hello = new();
    volatile bool _over;
    int _n;

    public int Pid { get; }
    public bool Alive => !_over && !_p.HasExited;
    /// <summary>True if it runs without the HUD's administrator rights.</summary>
    public bool Plain { get; private set; }

    WallProcess(Process p, Stream to, Stream from, Action<WallSaid> heard)
    {
        (_p, Pid, _heard) = (p, p.Id, heard);
        _to = new StreamWriter(to, new UTF8Encoding(false)) { AutoFlush = true };
        _from = new StreamReader(from, new UTF8Encoding(false));
        new Thread(Listen) { IsBackground = true, Name = "wallpaper process" }.Start();
    }

    public static WallProcess? Start(Action<WallSaid> heard)
    {
        string exe = Environment.ProcessPath ?? "";
        using var me = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator))
            try
            {
                if (AsDesktopUser(exe, heard) is { } plain)
                {
                    if (plain._hello.Wait(10_000)) { plain.Plain = true; return plain; }
                    plain.Dispose();
                }
            }
            catch (Exception ex) { App.Note(ex); }
        try
        {
            var p = Process.Start(new ProcessStartInfo(exe, "--wall") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, WorkingDirectory = AppContext.BaseDirectory })!;
            var w = new WallProcess(p, p.StandardInput.BaseStream, p.StandardOutput.BaseStream, heard);
            if (w._hello.Wait(15_000)) return w;
            w.Dispose();
        }
        catch (Exception ex) { App.Note(ex); }
        return null;
    }

    void Listen()
    {
        try
        {
            while (_from.ReadLine() is { } line)
            {
                WallSaid? said;
                try { said = JsonSerializer.Deserialize<WallSaid>(line); } catch (JsonException) { continue; }
                if (said == null) continue;
                if (said.What == "hello") _hello.Set();
                else if (said.What == "step") { _lastStep = Environment.TickCount64; _step?.Invoke(said.Fps); }
                else if (said.What == "done") { if (_waiting.TryRemove(said.N, out var t)) t.TrySetResult(said); }
                else _heard(said);
            }
        }
        catch (Exception) { }
        _over = true;
        foreach (var n in _waiting.Keys) if (_waiting.TryRemove(n, out var t)) t.TrySetResult(new() { Error = Broke });
    }

    public void Ask(WallAsk ask)
    {
        lock (_to) try { _to.WriteLine(JsonSerializer.Serialize(ask)); } catch (Exception ex) when (ex is IOException or ObjectDisposedException) { _over = true; }
    }

    public static readonly string Broke = Tr("الملف وقّع قارئ الفيديو: على الأغلب خربان."), Stuck = Tr("ما خلص بنص دقيقة: على الأغلب الملف خربان.");
    Action<double>? _step;
    long _lastStep;

    public async Task<WallSaid> Job(WallAsk ask, Action<double>? step = null, CancellationToken stop = default)
    {
        _step = step;
        _lastStep = Environment.TickCount64;
        ask.N = Interlocked.Increment(ref _n);
        var t = _waiting[ask.N] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Ask(ask);
        if (_over && _waiting.TryRemove(ask.N, out _)) return new() { Error = Tr("قارئ الفيديو وقف.") };
        using var cancel = stop.Register(() => Ask(new() { Do = "cancel", N = ask.N }));
        while (Environment.TickCount64 - Interlocked.Read(ref _lastStep) < 30_000)
            if (await Task.WhenAny(t.Task, Task.Delay(2000)) == t.Task) return await t.Task;
        _waiting.TryRemove(ask.N, out _);
        Kill(); // stuck on a broken file
        return new() { Error = Stuck };
    }

    void Kill() { _over = true; try { _p.Kill(); } catch (Exception) { } }

    public void Dispose()
    {
        Ask(new() { Do = "bye" });
        _over = true;
        try { _to.Close(); } catch (Exception) { }
        try { if (!_p.WaitForExit(2500)) _p.Kill(); } catch (Exception) { }
        _p.Dispose();
    }

    // ---- without administrator rights ----

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartInfo { public int Size; public string? A, Desktop, Title; public int X, Y, W, H, Cw, Ch, Fill, Flags; public short Show, Extra; public nint Extra2, In, Out, Err; }
    [StructLayout(LayoutKind.Sequential)] struct ProcInfo { public nint Process, Thread; public int Pid, Tid; }
    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(nint token, uint access, nint sec, int level, int type, out nint copy);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessWithTokenW(nint token, uint logon, string? app, StringBuilder line, uint flags, nint env, string? dir, ref StartInfo si, out ProcInfo pi);

    static WallProcess? AsDesktopUser(string exe, Action<WallSaid> heard)
    {
        nint shell = GetShellWindow();
        if (shell == 0) return null;
        Native.GetWindowThreadProcessId(shell, out uint pid);
        nint process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, (int)pid), token = 0, copy = 0, env = 0;
        try
        {
            if (process == 0 || !OpenProcessToken(process, 0x0002 | 0x0008 | 0x0001, out token) || !DuplicateTokenEx(token, 0x018B, 0, 2, 1, out copy)) return null;
            // The program asks for administrator rights in its manifest; this tells Windows not to, this once.
            var vars = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>().ToDictionary(v => (string)v.Key, v => (string?)v.Value, StringComparer.OrdinalIgnoreCase);
            vars["__COMPAT_LAYER"] = "RunAsInvoker";
            env = Marshal.StringToHGlobalUni(string.Concat(vars.OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase).Select(v => $"{v.Key}={v.Value}\0")) + "\0");
            var to = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
            var from = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            var si = new StartInfo { Size = Marshal.SizeOf<StartInfo>(), Flags = 0x100, In = to.ClientSafePipeHandle.DangerousGetHandle(), Out = from.ClientSafePipeHandle.DangerousGetHandle(), Err = from.ClientSafePipeHandle.DangerousGetHandle() };
            bool ok = CreateProcessWithTokenW(copy, 0, exe, new StringBuilder($"\"{exe}\" --wall"), 0x08000400, env, AppContext.BaseDirectory, ref si, out var pi);
            int error = Marshal.GetLastWin32Error();
            to.DisposeLocalCopyOfClientHandle();
            from.DisposeLocalCopyOfClientHandle();
            if (!ok) { to.Dispose(); from.Dispose(); App.Note(new Exception($"wallpapers without administrator rights: error {error}")); return null; }
            var p = Process.GetProcessById(pi.Pid);
            _ = p.SafeHandle; // keeps hold of it
            Native.CloseHandle(pi.Thread);
            Native.CloseHandle(pi.Process);
            return new WallProcess(p, to, from, heard);
        }
        finally
        {
            if (env != 0) Marshal.FreeHGlobal(env);
            if (copy != 0) Native.CloseHandle(copy);
            if (token != 0) Native.CloseHandle(token);
            if (process != 0) Native.CloseHandle(process);
        }
    }
}
