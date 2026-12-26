using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace GameHUD;

public partial class App : Application, IHudHost
{
    Mutex? _mutex;
    Settings _settings = new();
    HardwareService? _hw;
    NetworkService? _net;
    EtwService _etw = new();
    OverlayWindow? _overlay;
    ControlPanel? _panel;
    Forms.NotifyIcon? _tray;
    DispatcherTimer? _timer;

    readonly Queue<Dictionary<int, (long Rx, long Tx)>> _netHistory = new();
    ForegroundInfo? _fg;
    string? _pingWarn, _fpsWarn;
    DateTime _pingWarnUntil, _fpsWarnUntil;
    int _lowFpsTicks;
    string? _status;
    DateTime _statusUntil;
    int _ticks;
    GameBoost? _boost;
    SessionTracker? _sessions;
    readonly SettingsLab _lab = new();
    string? _stutterWarn;
    DateTime _stutterWarnUntil;
    string? _lastWarning;
    DualNet? _dual;
    PhoneServer? _phone;
    RemoteTunnel? _tunnel;
    PlayLog? _play;
    DownloadWatcher? _downloads;
    readonly BatteryService _batteries = new();
    readonly HashSet<string> _batteryWarned = new();
    ReleaseInfo? _update;

    // Game server detection: which internet server the game exchanges the most packets with.
    readonly Queue<Dictionary<(System.Net.IPAddress Ip, bool Udp), long>> _endpointHistory = new();
    int _gamePid;
    GpuTuner? _gpu;
    /// <summary>Profile that was on before the game profile took over (-2 = the game profile isn't on).</summary>
    int _gpuBeforeGame = -2;
    DateTime _gpuOnCardCheck;
    DateTime _gpuPendingCheck;
    DateTime _gameSeen;
    System.Net.IPAddress? _gameServer;

    const int HK_MODE = 1, HK_DETAILS = 2, HK_GAME = 3, HK_LAYOUT = 4, HK_PANEL = 5, HK_LAB = 6, HK_AI = 7, HK_WALL = 8, HK_WALLNEXT = 9;

    // ---------- IHudHost ----------

    public Settings Settings => _settings;
    public HwSnapshot Hw => _docHw ?? _hw?.Latest ?? new HwSnapshot();
    public bool PawnIoInstalled => _hw?.PawnIoInstalled ?? true;
    public IReadOnlyList<BoardFan> BoardFans => _hw?.BoardFans ?? Array.Empty<BoardFan>();
    public string? BoardFanError => _hw?.FanError;
    public void IdentifyFan(string key) { if (!_testRun) _hw?.Identify(key); }
    public void BoardFansChanged() { if (!_testRun) _hw?.SetFanPlan(_settings.BoardFanControl, _settings.BoardFans); }
    readonly StressTest _stress = new();
    public StressTest Stress => _stress;
    Wallpapers? _walls;
    public Wallpapers Walls => _walls!;
    bool _wallKeys;
    public NetSnapshot Net => _docNet ?? _net?.Latest ?? new NetSnapshot();
    /// <summary>The last ten minutes, for the little lines on the home page.</summary>
    public Trend Trend { get; } = new();
    public GameBoost Boost => _boost!;
    public SessionTracker Sessions => _sessions!;
    public bool GameRunning => _gamePid != 0;
    public SettingsLab Lab => _lab;
    public DualNet Dual => _dual!;
    public PhoneServer Phone => _phone!;
    public RemoteTunnel Tunnel => _tunnel!;
    public PlayLog Play => _play!;
    public DownloadWatcher Downloads => _downloads!;
    public BatteryService Batteries => _batteries;
    public GpuTuner Gpu => _gpu ??= new GpuTuner { Watched = !_testRun };
    public ReleaseInfo? AvailableUpdate => _update;

    public bool SetDualNet(bool on)
    {
        bool ok = true;
        if (on) ok = _dual!.Start();
        else _dual!.Stop();
        _settings.DualNetEnabled = on && ok;
        _settings.Save();
        return ok;
    }

    public bool SetPhone(bool on)
    {
        bool ok = true;
        if (on) ok = _phone!.Start();
        else _phone!.Stop();
        _settings.PhoneEnabled = on && ok;
        _settings.Save();
        if (_settings.PhoneEnabled && _settings.PhoneRemote) StartTunnel();
        else _tunnel!.Stop();
        return ok;
    }

    bool _shutdownPending;
    bool _testRun;

    static void RunHidden(string exe, string args)
    {
        try { using var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false }); p?.WaitForExit(5000); } catch { }
    }

    /// <summary>"Shut down when the downloads finish": on/off. Turning it off also cancels a shutdown already counting down.</summary>
    public string SetShutdownWhenDone(bool on)
    {
        _settings.ShutdownWhenDone = on;
        _settings.Save();
        if (!on && _shutdownPending) { RunHidden("shutdown", "/a"); _shutdownPending = false; return Tr("لغيت الإطفاء."); }
        return on ? Tr("تمام، الكمبيوتر رح ينطفي لما يخلص التحميل.") : Tr("ما رح ينطفي.");
    }

    public string? PauseDownload(string store) => _downloads!.Pause(store);
    public void ResumeDownload(string store) => _downloads!.Resume(store);

    /// <summary>Commands from the phone page (already PIN-checked). Called on the web server's thread.</summary>
    (bool, string) PhoneControl(string action, string? store) => Dispatcher.Invoke(() =>
    {
        switch (action)
        {
            case "pause" when store != null:
                return PauseDownload(store) is string err ? (false, err) : (true, Tf($"⏸ وقّفت تحميل {store} مؤقتاً."));
            case "resume" when store != null:
                ResumeDownload(store);
                return (true, Tf($"▶ رجع تحميل {store} يكمّل."));
            case "shutdownOn": return (true, SetShutdownWhenDone(true));
            case "shutdownOff": return (true, SetShutdownWhenDone(false));
            default: return (false, Tr("أمر مش معروف."));
        }
    });

    /// <summary>Reach the phone screen from outside the home (Cloudflare quick tunnel).</summary>
    public void SetPhoneRemote(bool on)
    {
        _settings.PhoneRemote = on;
        _settings.Save();
        if (on && _settings.PhoneEnabled) StartTunnel();
        else _tunnel!.Stop();
    }

    void StartTunnel()
    {
        // The link becomes reachable from the internet: make sure its secret part is long enough.
        if (_settings.PhoneToken.Length < 24) NewPhoneLink();
        _tunnel!.Start();
    }

    /// <summary>New secret token: every link handed out so far stops working.</summary>
    public void NewPhoneLink()
    {
        _settings.PhoneToken = Settings.NewToken();
        _settings.PhonePin = Settings.NewPin();
        _settings.Save();
        if (_phone!.Running) { _phone.Stop(); _phone.Start(); }
    }

    public async Task<ReleaseInfo?> CheckForUpdate()
    {
        try { _update = await Updater.Check(); }
        catch (Exception ex) { Log(ex); }
        return _update;
    }

    public async Task<string?> InstallUpdate(IProgress<double> progress)
    {
        if (_update == null) return Tr("ما في تحديث.");
        var err = await Updater.Install(_update, progress);
        if (err == null) ExitApp();
        return err;
    }

    /// <summary>What the phone page shows (called from the web server's thread; only reads immutable snapshots).</summary>
    object PhoneSnapshot()
    {
        var hw = Hw;
        var net = Net;
        var fg = _fg;
        bool game = fg is { IsGame: true };
        var fps = game ? _etw.GetFps(fg!.Pid) : default;
        var ping = net.Active(_settings);
        return new
        {
            game = game ? (string.IsNullOrWhiteSpace(fg!.Title) ? fg.ProcName : fg.Title) : null,
            fps = fps.Fps, frameMs = fps.FrameTimeMs, low1 = fps.Low1,
            fpsLow = fps.Fps is double f && _settings.FpsWarn > 0 && f < _settings.FpsWarn,
            gpuName = hw.GpuName, gpuTemp = hw.GpuTemp, gpuLoad = hw.GpuLoad, gpuPower = hw.GpuPower,
            cpuName = hw.CpuName, cpuTemp = hw.CpuTemp, cpuLoad = hw.CpuLoad, cpuPower = hw.CpuPower,
            ping = ping.Ms, pingApprox = ping.Approx, pingGame = ping.Game, pingHost = net.PingHost, pingWarn = _settings.PingWarnMs,
            jitter = ping.Jitter, loss = ping.LossPct, down = net.DownBps, up = net.UpBps, wifi = net.Wifi, vpn = net.Vpn != null,
            vramUsed = hw.VramUsedMB, vramTotal = hw.VramTotalMB, ramUsed = hw.RamUsedGB, ramTotal = hw.RamTotalGB,
            warning = _settings.AlertsOff ? null : _lastWarning,
            control = _settings.PhoneControl,
            shutdownWhenDone = _settings.ShutdownWhenDone || _shutdownPending,
            batteries = _settings.ShowBattery ? _batteries.Current.Select(b => new { name = b.Name, icon = b.Icon, text = b.Text, approx = b.Approx, charging = b.Charging, asleep = b.Asleep }) : null,
            downloads = _downloads?.Current.Select(d => new
            {
                store = d.Store, title = d.Title, pct = d.Pct, done = d.Done, total = d.Total, bps = d.Bps, state = d.State, paused = d.Paused,
                eta = d.Eta is TimeSpan t ? DownloadWatcher.Eta(t) : null,
            }),
            play = _play?.Summarize() is { } pl ? new
            {
                buckets = pl.Buckets.Select(b => new { label = b.Label, minutes = Math.Round(b.Minutes, 1), top = b.TopGame }),
                session = Math.Round(pl.SessionMinutes, 1), live = pl.SessionLive, sessionGame = pl.SessionGame,
            } : null,
        };
    }

    /// <summary>Start A / start B / cancel — from the hotkey or the Lab page.</summary>
    public string LabToggle()
    {
        string game = _fg is { IsGame: true } fg ? (string.IsNullOrWhiteSpace(fg.Title) ? fg.ProcName : fg.Title) : "";
        var msg = _lab.Toggle(_gamePid, game);
        _panel?.RefreshLab();
        return msg;
    }
    public List<CheckResult> RunSystemCheck() => SystemCheck.Run(_settings, Net, PawnIoInstalled);

    public void ShowReport(SessionStats s)
    {
        var w = new SessionReportWindow(s, _sessions?.Previous(s), _settings);
        w.Show();
        w.Activate();
    }

    public void SettingsChanged(bool rebuildLook)
    {
        _settings.Save();
        if (rebuildLook) _overlay?.ApplyLook(_settings);
        Tick();
    }

    // ---------- Startup ----------

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Dates and numbers are always shown in the formats written in the code (Gregorian, "1.5"), whatever
        // regional settings Windows has (an Arabic region could otherwise switch dates to the Hijri calendar).
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        int wp = Array.IndexOf(e.Args, "--wait-pid");
        if (wp >= 0 && wp + 1 < e.Args.Length && int.TryParse(e.Args[wp + 1], out int oldPid))
            try { using var old = Process.GetProcessById(oldPid); old.WaitForExit(15000); } catch { }

        string[] testModes = { "--behindtest", "--shots", "--nettest", "--boosttest", "--dualtest", "--phonetest", "--updatetest", "--dltest", "--remotetest", "--ctltest", "--battest", "--welcometest", "--widgetshots", "--panelshots", "--stresstest", "--scantest", "--aitest", "--chattest", "--themetest", "--backuptest", "--wallbench", "--walltest", "--walllive", "--walljobs", "--wallmake", "--greettest", "--greetlive", "--filmtest", "--wallfilm", "--glasstest", "--docshots", "--praytest", "--reporttest" };
        string? testMode = e.Args.FirstOrDefault(testModes.Contains);
        bool testRun = testMode != null;
        _testRun = testRun;
        if (testRun) GlassBehind.Only = new(); // a test never looks at the user's windows
        if (testRun) EtwService.SessionName = "GameHUD-Test" + testMode;   // different tests may run side by side
        _mutex = new Mutex(true, testRun ? @"Global\GameHUD_Test" + testMode : @"Global\GameHUD_SingleInstance", out bool first);
        if (!first)
        {
            // Already running: ask the running copy to open its window.
            try { using var ev = EventWaitHandle.OpenExisting(@"Global\GameHUD_Show"); ev.Set(); } catch { }
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, ex) => { Log(ex.Exception); ex.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => Log(ex.ExceptionObject as Exception);

        // Updates are installed by renaming the running exe aside; clean those copies up.
        foreach (var leftover in new[] { "GameHUD.old.exe", "GameHUD.prev.exe" })
            try { File.Delete(Path.Combine(AppContext.BaseDirectory, leftover)); } catch { }

        if (!testRun) RestoreNote = Backup.ApplyPending(Settings.Dir); // before anything reads those files
        _settings = testMode == "--docshots" ? DocSettings() : Settings.Load();
        PrayerTimes.Use(_settings.Prayer ??= new());
        ApplyTheme();
        if (!testRun)
        {
            FanGuard.Begin();                   // fans a crash left as we had set them, before we touch any
            GameBoost.ResumeLeftovers();        // in case we were closed while apps were frozen
            DownloadWatcher.ResumeLeftovers();  // …or while a store download was paused
            if (_settings.WelcomeLight) StartWelcomeLight();
            StartGpuProfile();
        }
        _boost = new GameBoost(_settings);
        _hw = new HardwareService();
        BoardFansChanged();
        _net = new NetworkService(_settings);
        _etw.Start();
        _sessions = new SessionTracker(_settings, _etw);
        DualNet.RestoreSaved(_settings); // if we didn't exit cleanly, put Windows' proxy settings back first
        _dual = new DualNet(_settings);
        _phone = new PhoneServer(_settings, PhoneSnapshot, PhoneControl);
        _tunnel = new RemoteTunnel(_settings);
        _tunnel.Changed += () => Dispatcher.BeginInvoke(() => _panel?.UpdatePhone());
        _play = new PlayLog(_settings, _sessions.History);
        _downloads = new DownloadWatcher(_settings);
        _downloads.Finished += (store, title) =>
        {
            if (_settings.ShutdownWhenDone && !_downloads.Current.Any(d => d.Store != store && !d.Paused))
            {
                // Everything is down: shut the PC off (2 minutes' notice, "shutdown /a" or the phone cancels it).
                _settings.ShutdownWhenDone = false;
                _settings.Save();
                _shutdownPending = true;
                RunHidden("shutdown", Tr("/s /t 120 /c \"Vitrio: خلص التحميل، الجهاز رح ينطفي بعد دقيقتين. للإلغاء: shutdown /a\""));
                Balloon(Tr("⏻ خلص التحميل"), Tr("الجهاز رح ينطفي بعد دقيقتين."), () => OpenPanel());
                return;
            }
            if (_settings.AlertsOff || !_settings.DownloadDoneAlert) return;
            Balloon(Tr("⬇ خلص التحميل"), title != null ? Tf($"{title} خلص تحميلها على {store}.") : Tf($"التحميل على {store} خلص (أو وقف)."), () => OpenPanel());
        };

        _walls = new Wallpapers(_settings, a => Dispatcher.BeginInvoke(a)) { Quiet = testRun };

        _overlay = new OverlayWindow();
        _overlay.ApplyLook(_settings);
        HwndSource.FromHwnd(_overlay.Handle).AddHook(WndProc);
        uint mods = Native.MOD_CONTROL | Native.MOD_SHIFT | Native.MOD_NOREPEAT;
        Native.RegisterHotKey(_overlay.Handle, HK_MODE, mods, 0x4F);    // O
        Native.RegisterHotKey(_overlay.Handle, HK_DETAILS, mods, 0x44); // D
        Native.RegisterHotKey(_overlay.Handle, HK_GAME, mods, 0x47);    // G
        Native.RegisterHotKey(_overlay.Handle, HK_LAYOUT, mods, 0x4C);  // L
        Native.RegisterHotKey(_overlay.Handle, HK_PANEL, mods, 0x48);   // H
        Native.RegisterHotKey(_overlay.Handle, HK_LAB, mods, 0x42);     // B — settings lab
        Native.RegisterHotKey(_overlay.Handle, HK_AI, mods, 0x41);      // A — the game assistant

        SetupTray();
        if (!testRun) ListenForShowRequests();
        if (!testRun)
        {
            RegisterPowerSettingNotification(_overlay.Handle, DisplayState, 0);
            Microsoft.Win32.SystemEvents.SessionSwitch += (_, x) =>
            {
                if (x.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) _walls.Locked(true);
                else if (x.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock) _walls.Locked(false);
            };
            _walls.Begin();
        }

        // Normal priority: at Background priority a busy dispatcher can starve the timer and freeze the HUD.
        _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(1) };
        StartWatchdog();
        _timer.Tick += (_, _) => Tick();
        _timer.Start();

        int pt = Array.IndexOf(e.Args, "--phonetest");
        if (pt >= 0 && pt + 1 < e.Args.Length && int.TryParse(e.Args[pt + 1], out int phoneSecs))
        {
            // Serve the phone page for a while (to check it in a browser), then exit.
            _settings.PhoneToken = Settings.NewToken(); // in memory only: the installed copy may be serving the real one
            _phone!.Start();
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "gamehud-phone-url.txt"), $"http://localhost:{_settings.PhonePort}/{_settings.PhoneToken}/");
            var stop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(phoneSecs) };
            stop.Tick += (_, _) => { stop.Stop(); ExitApp(); };
            stop.Start();
            return;
        }

        int bat = Array.IndexOf(e.Args, "--battest");
        if (bat >= 0 && bat + 1 < e.Args.Length)
        {
            string dir = e.Args[bat + 1];
            Directory.CreateDirectory(dir);
            _ = Task.Run(async () =>
            {
                var log = new StringBuilder();
                for (int i = 0; i < 15; i++)
                {
                    await Task.Delay(1000);
                    log.AppendLine($"{DateTime.Now:HH:mm:ss} " + string.Join(" | ", _batteries.Current.Select(b => $"{b.Icon} {b.Name} [{b.Kind}/{b.Source}] {b.Text} approx={b.Approx} asleep={b.Asleep}")));
                }
                File.WriteAllText(Path.Combine(dir, "battest.txt"), log.ToString());
                await Dispatcher.InvokeAsync(ExitApp);
            });
            return;
        }
        int wl = Array.IndexOf(e.Args, "--welcometest");
        if (wl >= 0 && wl + 1 < e.Args.Length)
        {
            string file = e.Args[wl + 1];
            _ = Task.Run(async () =>
            {
                File.WriteAllText(file, WelcomeLight.Play(false));
                await Dispatcher.InvokeAsync(ExitApp);
            });
            return;
        }
        int st = Array.IndexOf(e.Args, "--stresstest");
        if (st >= 0 && st + 2 < e.Args.Length && int.TryParse(e.Args[st + 1], out int stressSecs))
        {
            string file = e.Args[st + 2];
            _ = Task.Run(async () =>
            {
                var log = new StringBuilder();
                using var test = new StressTest();
                test.Start(TimeSpan.FromSeconds(stressSecs), true, e.Args.Contains("--cpu"), e.Args.Contains("--heavy"));
                while (test.Running)
                {
                    await Task.Delay(1000);
                    var h = _hw!.Latest;
                    log.AppendLine($"{DateTime.Now:HH:mm:ss} {test.Status} passes={test.Passes} errors={test.Errors} cpu={test.CpuLoops} gpuLoad={h.GpuLoad} gpuTemp={h.GpuTemp} gpuW={h.GpuPower} clock={h.GpuClock} mem={h.GpuMemClock} cpuLoad={h.CpuLoad}");
                }
                log.AppendLine("adapter=" + test.AdapterName);
                log.AppendLine("final: " + test.Status);
                File.WriteAllText(file, log.ToString());
                await Dispatcher.InvokeAsync(ExitApp);
            });
            return;
        }
        int sc = Array.IndexOf(e.Args, "--scantest");
        if (sc >= 0 && sc + 1 < e.Args.Length)
        {
            string file = e.Args[sc + 1];
            _ = Task.Run(async () =>
            {
                var log = new StringBuilder();
                try
                {
                    foreach (var g in GameLibrary.Scan(_settings)) log.AppendLine($"{g.Source} | {g.Name} | {g.Id} | exe={g.Exe} | dir={g.Dir} | cover={g.Cover} | icon={g.Icon}");
                    log.AppendLine("--- startup");
                    foreach (var it in StartupApps.List()) log.AppendLine($"{it.Where} | {it.Name} | on={it.Enabled} | broken={it.Broken} | {it.Command}");
                    await Task.Delay(4000);
                    log.AppendLine("--- board fans");
                    foreach (var f in _hw!.BoardFans) log.AppendLine($"{f.Key} | {f.Name} | rpm={f.Rpm} | pct={f.Pct} | ctl={f.Controllable}");
                    log.AppendLine("board=" + _hw.BoardName + " sio=" + _hw.SuperIoName + " fanErr=" + _hw.FanError);
                }
                catch (Exception ex) { log.AppendLine(ex.ToString()); }
                File.WriteAllText(file, log.ToString());
                await Dispatcher.InvokeAsync(ExitApp);
            });
            return;
        }
        int ps = Array.IndexOf(e.Args, "--panelshots");
        if (ps >= 0 && ps + 2 < e.Args.Length)
        {
            // Just the panel pages, off screen; no HUD, nothing changed on the PC.
            _timer.Stop();
            string dir = e.Args[ps + 1];
            Directory.CreateDirectory(dir);
            Settings.NoSave = true;
            if (e.Args.Contains("--light")) { _settings.Theme = "light"; ApplyTheme(); }
            if (e.Args.Contains("--cpu")) RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            if (Environment.GetEnvironmentVariable("GAMEHUD_DEMOWALL") is { Length: > 0 } dw) _settings.Wall = System.Text.Json.JsonSerializer.Deserialize<WallSettings>(File.ReadAllText(dw))!.Clean();
            if (Array.IndexOf(e.Args, "--theme") is > 0 and var th && th + 1 < e.Args.Length)
            {
                // Accent=#22C55E,Bg=#101010 — or "tint" at the end, for the rest to follow the main colour
                MyColors.Clear();
                foreach (var kv in e.Args[th + 1].Split(',')) { if (kv == "tint") TintFromAccent(); else if (kv == "demo") { _settings.MyThemes = new() { new() { Name = "أخضر الليل", Dark = Tint("#22C55E", true) }, new() { Name = "ثيم أبو مجد", Dark = Tint("#E11D48", true), Light = Tint("#BE123C", false) } }; _settings.ThemeUndo = new() { Dark = new() { ["Bg"] = "#101820" } }; } else SetThemeColor(kv.Split('=')[0], kv.Split('=')[1], false); }
                ApplyTheme();
            }
            var panel = new ControlPanel(this) { Left = -4000, Top = 40, ShowActivated = false };
            if (Environment.GetEnvironmentVariable("GAMEHUD_LIVEPIC")?.Split('|') is { Length: 2 } lp) panel.LiveDemo(lp[0], lp[1]);
            if (e.Args.Contains("--engine")) _ = panel.EngineDemo();
            panel.Show();
            if (e.Args.Contains("--update")) _ = CheckForUpdate().ContinueWith(_ => Dispatcher.Invoke(panel.RefreshUpdate));
            var pages = e.Args[ps + 2].Split(',');
            if (pages.Contains("assistwin"))
            {
                byte[]? shot = null; // no real screen in screenshots
                var aw = new AssistantWindow(_settings, () => { }, IntPtr.Zero, "ELDEN RING NIGHTREIGN", "nightreign.exe", AiChats.Load(Environment.GetEnvironmentVariable("GAMEHUD_DEMOGAME") ?? "", ""), shot, false, () => { }) { Left = -3000 };
                aw.Show();
                List<FrameworkElement> extra = new();
                if (Environment.GetEnvironmentVariable("GAMEHUD_DEMOIMG") is { Length: > 0 } demo)
                    extra = aw.DemoMarks(File.ReadAllBytes(demo), "روح على العلامة الصفرا المضيئة:\n- امشِ شرقاً عالجسر الخشبي.\nMARK: [462, 565, 513, 600] مؤشر المهمة الرئيسية\nMARK?: [572, 349, 610, 366] باب مقفل\nMAR");
                else if (Environment.GetEnvironmentVariable("GAMEHUD_DEMOGAME") == null) aw.Demo();
                var at2 = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                at2.Tick += (_, _) => { at2.Stop(); SaveElementPng((FrameworkElement)aw.Content, Path.Combine(dir, "assistwin.png")); for (int k = 0; k < extra.Count; k++) SaveElementPng(extra[k], Path.Combine(dir, $"assist-extra{k}.png")); aw.Close(); if (pages.Length == 1) { panel.Close(); ExitApp(); } };
                at2.Start();
                if (pages.Length == 1) return;
                pages = pages.Where(x => x != "assistwin").ToArray();
            }
            int i = 0;
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            t.Tick += (_, _) =>
            {
                try
                {
                    if (i > 0) SaveElementPng(pages[i - 1] switch { "gpu" or "gpu0" => panel.PageGpu, "widgets" => panel.PageWidgets, "library" => panel.PageLibrary, "board" => panel.PageBoard, "tools" => panel.PageTools,
                        "home" => panel, "assist" => panel, "saves" => panel, "clean" => panel, "light" => panel, "general" => panel, "wall" => panel, "boost" => panel, "full" => panel,
                        var p when p.EndsWith("-all") => (FrameworkElement)panel.FindName("Page" + char.ToUpper(p[0]) + p[1..^4]), _ => panel.PageLook }, Path.Combine(dir, $"page-{pages[i - 1]}.png"));
                    if (i < pages.Length)
                    {
                        if (pages[i] == "gpu0") { _settings.GpuSelected = 0; panel.ShowPage("apps"); }
                        panel.ShowPage(pages[i] switch { "gpu0" => "gpu", var x => x.Replace("-all", "") }); i++; return;
                    }
                }
                catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString()); }
                t.Stop();
                panel.Close();
                ExitApp();
            };
            t.Start();
            return;
        }
        int gt = Array.FindIndex(e.Args, a => a is "--greettest" or "--greetlive");
        if (gt >= 0 && gt + 1 < e.Args.Length) { _timer.Stop(); Settings.NoSave = true; _ = GreetTest(e.Args[gt + 1], e.Args[gt] == "--greetlive"); return; }
        int pr = Array.IndexOf(e.Args, "--praytest");
        if (pr >= 0 && pr + 1 < e.Args.Length) { _timer.Stop(); Settings.NoSave = true; _ = PrayerTest(e.Args[pr + 1]); return; }
        int rpt = Array.IndexOf(e.Args, "--reporttest");
        if (rpt >= 0 && rpt + 1 < e.Args.Length) { _timer.Stop(); Settings.NoSave = true; _ = ReportTest(e.Args[rpt + 1]); return; }
        int bh = Array.IndexOf(e.Args, "--behindtest");
        if (bh >= 0 && bh + 1 < e.Args.Length) { _timer.Stop(); Settings.NoSave = true; _ = BehindTest(e.Args[bh + 1]); return; }
        int gl = Array.IndexOf(e.Args, "--glasstest");
        if (gl >= 0 && gl + 1 < e.Args.Length) { _timer.Stop(); Settings.NoSave = true; _ = GlassTest(e.Args[gl + 1], (e.Args.ElementAtOrDefault(gl + 2) ?? "home").Split(',')); return; }
        int ds = Array.IndexOf(e.Args, "--docshots");
        if (ds >= 0 && ds + 1 < e.Args.Length) { _timer.Stop(); _ = DocShots(e.Args[ds + 1]); return; }
        int ft = Array.IndexOf(e.Args, "--filmtest");
        if (ft >= 0 && ft + 1 < e.Args.Length) { _timer.Stop(); Settings.NoSave = true; _ = FilmTest(e.Args[ft + 1], e.Args.Skip(ft + 2).ToArray()); return; }
        int wf = Array.IndexOf(e.Args, "--wallfilm");
        if (wf >= 0 && wf + 3 < e.Args.Length) { _timer.Stop(); Settings.NoSave = true; WallFilms(e.Args[wf + 1], e.Args[wf + 2], e.Args[wf + 3], e.Args.ElementAtOrDefault(wf + 4)); return; }
        int wt = Array.IndexOf(e.Args, "--walltest");
        if (wt >= 0 && wt + 1 < e.Args.Length)
        {
            _timer.Stop();
            Settings.NoSave = true;
            WallTest(e.Args[wt + 1]);
            ExitApp();
            return;
        }
        int makes = Array.IndexOf(e.Args, "--wallmake");
        if (makes >= 0 && makes + 2 < e.Args.Length)
        {
            _timer.Stop();
            Settings.NoSave = true;
            WallMakes(e.Args[makes + 1], e.Args[(makes + 2)..]);
            return;
        }
        int live = Array.FindIndex(e.Args, a => a is "--walllive" or "--walljobs");
        if (live >= 0 && live + 2 < e.Args.Length)
        {
            _timer.Stop();
            Settings.NoSave = true;
            if (e.Args[live] == "--walllive") WallLive(e.Args[live + 1], e.Args[live + 2]); else WallJobs(e.Args[live + 1], e.Args[live + 2]);
            return;
        }
        int wb = Array.IndexOf(e.Args, "--wallbench");
        if (wb >= 0 && wb + 3 < e.Args.Length)
        {
            // --wallbench <out> <seconds> <video…>: what every card in this PC gets through. Nothing is shown.
            _timer.Stop();
            _ = Task.Run(() =>
            {
                using (var log = new StreamWriter(e.Args[wb + 1]) { AutoFlush = true })
                {
                    foreach (var g in Dx.Gpus()) log.WriteLine($"{g}  screen={(Dx.LuidOf(Native.MonitorFromWindow(IntPtr.Zero, 1)) == g.Luid)}");
                    foreach (var file in e.Args[(wb + 3)..])
                    {
                        try { log.WriteLine(Path.GetFileName(file) + "  " + VideoFile.Read(file)); } catch (Exception ex) { log.WriteLine(Path.GetFileName(file) + "  " + ex.Message); continue; }
                        foreach (var g in Dx.Gpus())
                            try { var (fps, hw) = VideoFile.Measure(file, g.Luid, 2560, 1440, double.Parse(e.Args[wb + 2], System.Globalization.CultureInfo.InvariantCulture)); log.WriteLine($"    {g.Name}: {fps:0} fps {(hw ? "card" : "PROCESSOR")}"); }
                            catch (Exception ex) { log.WriteLine($"    {g.Name}: {ex.GetType().Name} {ex.Message} 0x{ex.HResult:X8}"); }
                    }
                }
                Dispatcher.Invoke(ExitApp);
            });
            return;
        }
        int bkt = Array.IndexOf(e.Args, "--backuptest");
        if (bkt >= 0 && bkt + 1 < e.Args.Length) { _timer.Stop(); BackupTest(e.Args[bkt + 1]); ExitApp(); return; }
        int tt = Array.IndexOf(e.Args, "--themetest");
        if (tt >= 0 && tt + 1 < e.Args.Length) { _timer.Stop(); _ = ThemeTest(e.Args[tt + 1]); return; }
        int ws = Array.IndexOf(e.Args, "--widgetshots");
        if (ws >= 0 && ws + 1 < e.Args.Length)
        {
            string dir = e.Args[ws + 1];
            Directory.CreateDirectory(dir);
            var hw = new HwSnapshot { GpuName = "RTX 5070", CpuName = "Ryzen 5 9600X", GpuTemp = 64, GpuLoad = 97, CpuTemp = 71, CpuLoad = 38,
                RamUsedGB = 14.2, RamTotalGB = 32, RamLoad = 44, VramUsedMB = 9300, VramTotalMB = 12227, GpuFanRpm = 1650, GpuFanPct = 52, GpuPower = 221 };
            var net = new NetSnapshot { PingMs = 38, DownBps = 9.4e6, UpBps = 310e3, Jitter = 3, Wifi = true, Vpn = "ProtonVPN",
                Recent = Enumerable.Range(0, 40).Select(i => (double?)(34 + 8 * Math.Sin(i / 3.0) + (i == 27 ? 60 : 0))).ToList() };
            var bats = new[] { new BatteryInfo("Attack Shark X11", "mouse", 82, null, false, false, "x"), new BatteryInfo("GameSir G7 Pro", "pad", 24, null, false, false, "x"), new BatteryInfo("L90", "headset", null, "متوسطة", true, false, "x") };
            WidgetShots(dir, new WidgetData(hw, net, bats, new DownloadInfo("Steam", "Battlefield 6", 12e6, 45_000_000_000, 100_000_000_000, null, "Downloading", false)));
            ExitApp();
            return;
        }
        int ctl = Array.IndexOf(e.Args, "--ctltest");
        if (ctl >= 0 && ctl + 1 < e.Args.Length) { ControlTest(e.Args[ctl + 1]); return; }

        int dlt = Array.IndexOf(e.Args, "--dltest");
        if (dlt >= 0 && dlt + 1 < e.Args.Length) { DownloadTest(e.Args[dlt + 1]); return; }

        int rt = Array.IndexOf(e.Args, "--remotetest");
        if (rt >= 0 && rt + 2 < e.Args.Length && int.TryParse(e.Args[rt + 2], out int remoteSecs)) { RemoteTest(e.Args[rt + 1], remoteSecs); return; }

        int ut = Array.IndexOf(e.Args, "--updatetest");
        if (ut >= 0 && ut + 1 < e.Args.Length)
        {
            // Fetch the latest release, download it and verify it — without installing anything.
            string outFile = Path.Combine(e.Args[ut + 1], "updatetest.txt");
            _ = Task.Run(async () =>
            {
                var log = new StringBuilder($"current {Updater.Current}" + Environment.NewLine);
                try
                {
                    if (ut + 3 < e.Args.Length) // a file from any address, to see a broken download go on
                    {
                        string got = Path.Combine(e.Args[ut + 1], "fetched.bin");
                        log.AppendLine("fetched, breaks: " + await Updater.Fetch(e.Args[ut + 2], long.Parse(e.Args[ut + 3]), got, new Progress<double>()));
                        log.AppendLine("sha256 " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(got))).ToLowerInvariant());
                        return;
                    }
                    var r = await Updater.Check(evenIfNotNewer: true);
                    log.AppendLine(r == null ? "no exe in latest release" : $"latest {r.Tag} size {r.Size} sha256 {r.Sha256 ?? "(none)"} {r.AssetUrl}");
                    log.AppendLine("newer than this copy: " + (await Updater.Check() != null));
                    if (r != null) log.AppendLine("download+verify: " + (await Updater.Install(r, new Progress<double>(), downloadOnly: true) ?? "OK"));
                }
                catch (Exception ex) { log.AppendLine("error: " + ex.Message); }
                finally
                {
                    File.WriteAllText(outFile, log.ToString());
                    await Dispatcher.InvokeAsync(ExitApp);
                }
            });
            return;
        }

        int dt = Array.IndexOf(e.Args, "--dualtest");
        if (dt >= 0 && dt + 1 < e.Args.Length) { DualTest(e.Args[dt + 1], dt + 2 < e.Args.Length && int.TryParse(e.Args[dt + 2], out var secs) ? secs : 60); return; }

        int ch = Array.IndexOf(e.Args, "--chattest");
        if (ch >= 0 && ch + 6 < e.Args.Length) { ChatTest(e.Args[ch + 1], e.Args[ch + 2], e.Args[ch + 3], e.Args[ch + 4], e.Args[ch + 5], e.Args[ch + 6]); return; }
        int at = Array.IndexOf(e.Args, "--aitest");
        if (at >= 0 && at + 3 < e.Args.Length) { AiTest(e.Args[at + 1], e.Args[at + 2], e.Args[at + 3], at + 4 < e.Args.Length ? e.Args[at + 4] : null); return; }
        int bt = Array.IndexOf(e.Args, "--boosttest");
        if (bt >= 0 && bt + 1 < e.Args.Length) { BoostTest(e.Args[bt + 1]); return; }

        int nt = Array.IndexOf(e.Args, "--nettest");
        if (nt >= 0 && nt + 1 < e.Args.Length) { NetTest(e.Args[nt + 1]); return; }

        int shots = Array.IndexOf(e.Args, "--shots");
        if (shots >= 0 && shots + 1 < e.Args.Length) { Screenshots(e.Args[shots + 1]); return; }

        RepairStartupTask();
        if (_settings.DualNetEnabled && !_dual.Start()) { _settings.DualNetEnabled = false; _settings.Save(); }
        if (_settings.PhoneEnabled && _phone.Start() && _settings.PhoneRemote) StartTunnel();
        _ = BackgroundChecks(e.Args.Contains("--updated"));
        bool silent = e.Args.Contains("--tray");
        if (_settings.FirstRun)
        {
            _settings.FirstRun = false;
            _settings.Save();
            OpenPanel();
        }
        else if (!silent || RestoreNote != null) OpenPanel(RestoreNote != null || e.Args.Contains("--general") ? "general" : null);
    }

    // ---------- Backup of GameHUD's own files ----------

    /// <summary>What came of a restore at this start, for the page to show.</summary>
    public string? RestoreNote { get; private set; }

    public Task BackupTo(string file)
    {
        _settings.Save();
        string board = _hw.BoardName ?? "", gpu = Hw.GpuName;
        return Task.Run(() => Backup.Create(file, Settings.Dir, board, gpu));
    }

    public bool SameHardware(BackupInfo info) => info.Board != "" && info.Gpu is not ("" or "GPU") && info.Board == _hw.BoardName && info.Gpu == Hw.GpuName;

    /// <summary>Restarts GameHUD, which puts the backup in place first.</summary>
    public void RestoreFrom(string file, bool sameHardware)
    {
        _settings.Save();
        Backup.Stage(file, Settings.Dir, sameHardware);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, $"--wait-pid {Environment.ProcessId}") { UseShellExecute = true })?.Dispose();
        ExitApp();
    }

    /// <summary>Every text is made while the program starts, so another language means starting again, on the page where it was chosen.</summary>
    public void SetLanguage(string id)
    {
        if (id == Code || Settings.NoSave) return;
        _settings.Language = id;
        _settings.Save();
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, $"--wait-pid {Environment.ProcessId} --general") { UseShellExecute = true })?.Dispose();
        ExitApp();
    }

    void ListenForShowRequests()
    {
        EventWaitHandle ev;
        try { ev = new EventWaitHandle(false, EventResetMode.AutoReset, @"Global\GameHUD_Show"); }
        catch (Exception ex) { Log(ex); return; } // only means a second launch can't pop this window open
        var t = new Thread(() =>
        {
            while (ev.WaitOne()) Dispatcher.BeginInvoke(() => OpenPanel());
        }) { IsBackground = true };
        t.Start();
    }

    // ---------- Main loop ----------

    DateTime _lastTick = DateTime.UtcNow;
    string _tickStep = "";

    /// <summary>If the 1-second update ever stops, log where it got stuck and kick it again.</summary>
    void StartWatchdog()
    {
        var t = new Thread(() =>
        {
            DateTime lastReport = default;
            while (true)
            {
                Thread.Sleep(2000);
                var stalled = DateTime.UtcNow - _lastTick;
                if (stalled.TotalSeconds < 6 || _timer?.IsEnabled != true) continue;
                if ((DateTime.UtcNow - lastReport).TotalSeconds > 60)
                {
                    lastReport = DateTime.UtcNow;
                    Log(new Exception($"HUD update stalled for {stalled.TotalSeconds:0}s (last step: {_tickStep})"));
                }
                Dispatcher.BeginInvoke(DispatcherPriority.Send, () => { _timer?.Stop(); _timer?.Start(); Tick(); });
            }
        }) { IsBackground = true, Name = "Watchdog" };
        t.Start();
    }

    void Tick()
    {
        if (_overlay == null || _hw == null || _net == null) return;
        _lastTick = DateTime.UtcNow;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _stepLog.Clear();
        _stepWatch.Restart();
        _tickStep = "start";
        try { TickCore(); ShowTrayLevel(); }
        finally
        {
            Step("end");
            if (sw.ElapsedMilliseconds > 1500) Log(new Exception($"slow HUD update: {sw.ElapsedMilliseconds} ms — {_stepLog}"));
        }
    }

    readonly System.Diagnostics.Stopwatch _stepWatch = new();
    readonly StringBuilder _stepLog = new();

    /// <summary>Marks the start of the next part of the update and remembers how long the previous part took.</summary>
    void Step(string name)
    {
        long ms = _stepWatch.ElapsedMilliseconds;
        if (ms > 50) _stepLog.Append(_tickStep).Append('=').Append(ms).Append("ms ");
        _stepWatch.Restart();
        _tickStep = name;
    }

    void TickCore()
    {
        Step("net");
        _ticks++;
        var lastSecond = _etw.DrainNet();
        _netHistory.Enqueue(lastSecond);
        while (_netHistory.Count > 5) _netHistory.Dequeue();
        if (_ticks % 30 == 0) _etw.CleanupDeadPids();

        Step("detect");
        _fg = GameDetector.Detect(_settings, _etw);
        Step("game server");
        UpdateGameServer();
        if (_fg.IsGame) _walls!.Tell(_fg.Pid, string.IsNullOrWhiteSpace(_fg.Title) ? _fg.ProcName : _fg.Title);
        WallKeys();
        var net = _net.Latest;
        var hw = _hw.Latest;

        if (_ticks % 10 == 1) Trend.Add(hw, net);
        Step("boost");
        if (_boost!.Update(_gamePid, _netHistory) is string boostMsg && !_settings.AlertsOff) Flash(boostMsg, 5);
        Step("session");
        var (stutterMsg, finished) = _sessions!.Update(_gamePid, _fg, hw, net);
        if (stutterMsg != null) { _stutterWarn = stutterMsg; _stutterWarnUntil = DateTime.UtcNow.AddSeconds(6); }
        if (finished != null && _settings.ShowSessionReport) ShowReport(finished);
        Step("play/downloads");
        if (!_testRun) _play!.Update(_gamePid, _gamePid != 0 && _fg.IsGame && _fg.Pid == _gamePid ? (string.IsNullOrWhiteSpace(_fg.Title) ? _fg.ProcName : _fg.Title) : "");
        _downloads!.Update(lastSecond);
        Step("batteries");
        CheckBatteries();
        Step("prayer");
        CheckPrayer();
        Step("widget");
        UpdateWidget(hw, net);
        Step("gpu");
        GpuTick();
        Step("lab");
        var (labLine, labDone) = _lab.Update(_gamePid, _fg.IsGame && _fg.Pid == _gamePid, hw, _etw);
        if (labDone != null || (labLine != null && _lab.State == SettingsLab.Phase.Idle))
        {
            Flash(labLine!, 10); // final result / cancelled: show it for a while, then it's gone
            labLine = null;
            _panel?.RefreshLab();
        }

        Step("diagnose");
        var fps = _fg.Pid > 0 ? _etw.GetFps(_fg.Pid) : default;
        string? stutter = DateTime.UtcNow < _stutterWarnUntil ? _stutterWarn : null;
        string? warning = JoinWarnings(JoinWarnings(DiagnosePing(net, _fg), DiagnoseFps(fps, hw, _fg)), stutter);
        if (_settings.AlertsOff) warning = null; // the master switch: numbers only, no messages
        _lastWarning = warning;
        _dual?.SetPaused(_settings.DualNetPauseInGame && _gamePid != 0);
        string? status = DateTime.UtcNow < _statusUntil ? _status : labLine; // the lab countdown is asked for, so it shows even with alerts off
        bool panelOpen = _panel is { IsVisible: true };

        // "Hidden" always wins; only the brief hotkey message ("طريقة العرض: مخفي") may still flash.
        // Otherwise the open control panel shows the HUD as a live preview.
        bool show = _settings.Mode switch
        {
            DisplayMode.Always => true,
            DisplayMode.Off => false,
            _ => _fg.IsGame || panelOpen,
        } || status != null;

        if (!show)
        {
            if (_overlay.IsVisible) _overlay.Hide();
            return;
        }

        Step("render");
        string title = _fg.IsGame ? (string.IsNullOrWhiteSpace(_fg.Title) ? _fg.ProcName : _fg.Title) : "";
        var dl = _downloads!.Current.FirstOrDefault();
        _overlay.Render(hw, net, fps, title, _settings, warning, status, dl == null ? null : DownloadWatcher.Short(dl), _batteries.Current);
        if (!_overlay.IsVisible) _overlay.Show();
        Step("place");
        _overlay.PlaceOn(_fg.Monitor, _settings.Corner);
        Step("idle");
    }

    void UpdateGameServer()
    {
        // Keep following the game for a minute after alt-tab, so the server isn't lost.
        if (_fg!.IsGame)
        {
            if (_gamePid != _fg.Pid) { _gamePid = _fg.Pid; _endpointHistory.Clear(); _gameServer = null; RememberGame(_gamePid); AutoBackupSaves(_gamePid); Greet(_gamePid); }
            _gameSeen = DateTime.UtcNow;
        }
        else if (_gamePid != 0 && ((DateTime.UtcNow - _gameSeen).TotalSeconds > 60 || !ProcessAlive(_gamePid)))
        {
            _gamePid = 0; _endpointHistory.Clear(); _gameServer = null;
        }
        _etw.WatchPid = _gamePid;
        _endpointHistory.Enqueue(_etw.DrainEndpoints());
        while (_endpointHistory.Count > 10) _endpointHistory.Dequeue();

        if (_gamePid != 0 && _settings.PingMode != "Fixed")
        {
            var totals = _endpointHistory.SelectMany(d => d)
                .GroupBy(kv => kv.Key)
                .ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value));
            long Packets(System.Net.IPAddress ip) => totals.Where(kv => kv.Key.Ip.Equals(ip)).Sum(kv => kv.Value);

            // Real-time game traffic is a steady stream of UDP packets; fall back to TCP for games that use it.
            var best = totals.Where(kv => kv.Key.Udp && kv.Value >= 20).OrderByDescending(kv => kv.Value).Select(kv => kv.Key.Ip).FirstOrDefault()
                    ?? totals.Where(kv => !kv.Key.Udp && kv.Value >= 10).OrderByDescending(kv => kv.Value).Select(kv => kv.Key.Ip).FirstOrDefault();
            // Don't hop between servers: switch only when the new one clearly carries more traffic.
            if (best != null && _gameServer != null && !best.Equals(_gameServer) && Packets(best) < 2 * Packets(_gameServer))
                best = _gameServer;
            _gameServer = best ?? _gameServer; // quiet moments (menus, loading) keep the last server
        }
        else _gameServer = null;
        _net!.SetGameServer(_gameServer);
    }

    static bool ProcessAlive(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return true; }
        catch (ArgumentException) { return false; }
        catch { return true; }
    }

    /// <summary>The system check looks at which drive recent games are on.</summary>
    readonly Dictionary<string, DateTime> _savedAt = new();
    List<LibraryGame>? _saveLib;
    DateTime _saveLibAt;
    bool _saveBusy;

    readonly object _libGate = new();
    List<LibraryGame> Library(Settings s, PlayLog play)
    {
        lock (_libGate)
        {
            if (_saveLib == null || DateTime.Now - _saveLibAt > TimeSpan.FromHours(1)) { _saveLib = GameLibrary.Scan(s, play); _saveLibAt = DateTime.Now; }
            return _saveLib;
        }
    }

    readonly Dictionary<string, DateTime> _greeted = new();

    /// <summary>A game just started: a few words for the user, once it's really there to be seen.</summary>
    void Greet(int pid)
    {
        if (_testRun || !_settings.GreetGame) return; // it has a switch of its own: "no alerts" is about warnings
        var (s, play, exe) = (_settings, _play!, Native.ExePath(pid));
        var past = play.MinutesByGame(); // before this time is added to it
        bool There() => _gamePid == pid && _fg is { IsGame: true } f && f.Pid == pid;
        Task.Run(() => { var g = exe == null ? null : GameLibrary.Of(Library(s, play), exe); return (g?.Name, Art: GameLibrary.Picture(g, exe)); }).ContinueWith(r => Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(1200);
            for (int k = 0; k < 60 && _gamePid == pid && !There(); k++) await Task.Delay(500);
            if (!There() || !_settings.GreetGame) return;
            var (known, art) = r.IsCompletedSuccessfully ? r.Result : default;
            string title = string.IsNullOrWhiteSpace(_fg!.Title) ? _fg.ProcName : _fg.Title, name = known ?? title;
            if (_greeted.TryGetValue(name, out var at) && DateTime.Now - at < TimeSpan.FromMinutes(10)) return; // its launcher, or a quick restart
            _greeted[name] = DateTime.Now;
            var (minutes, last) = GameLibrary.Played(past, name, title);
            ShowGreeting(name, art, minutes, last, _fg.Monitor);
        }));
    }

    void ShowGreeting(string name, System.Windows.Media.Imaging.BitmapSource? art, double minutes, DateTime? last, Native.RECT monitor)
    {
        string line = Greetings.Pick(minutes, last, DateTime.Now, _settings.GreetSaid, Random.Shared);
        _settings.GreetSaid.Add(line);
        if (_settings.GreetSaid.Count > 12) _settings.GreetSaid.RemoveRange(0, _settings.GreetSaid.Count - 12);
        _settings.Save();
        var (a, b) = Greetings.ColorsOf(art, Shade("Accent"), Shade("Accent2"));
        new GreetWindow(new Greeting(name, line, art, a, b, Environment.TickCount), monitor, _settings.HideFromCapture).Show();
    }

    /// <summary>From the settings, to see what it looks like: with the game played last.</summary>
    public async Task TryGreeting(Native.RECT monitor)
    {
        var (s, play) = (_settings, _play!);
        var past = play.MinutesByGame();
        var (name, art) = await Task.Run(() =>
        {
            var g = Library(s, play).Where(g => !g.Missing).OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue).FirstOrDefault();
            return (g?.Name ?? "Vitrio", GameLibrary.Picture(g, g?.Exe));
        });
        var (minutes, last) = GameLibrary.Played(past, name, name);
        ShowGreeting(name, art, minutes, last, monitor);
    }

    /// <summary>
    /// A game just started: copy its saves (once per 30 min per game) before it gets the chance to break them.
    /// Runs in the background, quietly; the library scan is cached for an hour.
    /// </summary>
    void AutoBackupSaves(int pid)
    {
        if (_testRun || !_settings.SaveAuto || _saveBusy) return;
        var exe = Native.ExePath(pid);
        if (exe == null) return;
        _saveBusy = true;
        var s = _settings;
        var play = _play!;
        Task.Run(() =>
        {
            var game = GameLibrary.Of(Library(s, play), exe);
            if (game == null || s.SaveAutoOff.Contains(game.Key)) return null;
            lock (_savedAt) if (_savedAt.TryGetValue(game.Key, out var at) && DateTime.Now - at < TimeSpan.FromMinutes(30)) return null;
            var t = SaveBackups.Find(new[] { game }, s).FirstOrDefault();
            if (t == null || t.Folder == "") return null;
            if (t.Backups.Count > 0 && DateTime.Now - t.Backups[0].When < TimeSpan.FromMinutes(30)) return null;
            SaveBackups.Backup(t, Tr("تلقائي"));
            lock (_savedAt) _savedAt[game.Key] = DateTime.Now;
            return game.Name;
        }).ContinueWith(r => Dispatcher.Invoke(() =>
        {
            _saveBusy = false;
            if (r.IsCompletedSuccessfully && r.Result is string name && !_settings.AlertsOff) Flash(Tf($"💾 انحفظت نسخة من سيفات {name}"), 3);
        }));
    }

    // ---------- The game assistant (Ctrl+Shift+A) ----------

    AssistantWindow? _assistant;
    bool _assistantOpening;

    /// <summary>
    /// Opens the assistant over the game with a fresh screenshot (taken before the panel shows, so it isn't in it),
    /// or closes it. Nothing about it exists or runs between uses.
    /// </summary>
    async void ToggleAssistant()
    {
        if (_assistant != null) { _assistant.Close(); return; }
        if (_assistantOpening) return;
        _assistantOpening = true;
        try
        {
            var hwnd = Native.GetForegroundWindow();
            Native.GetWindowThreadProcessId(hwnd, out uint pid);
            bool own = pid == Environment.ProcessId;
            if (own) hwnd = IntPtr.Zero;
            string exe = "", name = "";
            bool isGame = false;
            if (!own && pid != 0)
            {
                exe = ProcessNames.Name((int)pid);
                string? path = Native.ExePath((int)pid);
                var lib = _saveLib;
                var game = path == null ? null : lib?.FirstOrDefault(g => g.Dir.Length > 3 && path.StartsWith(g.Dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
                isGame = game != null || _fg is { IsGame: true } g2 && g2.Pid == pid;
                name = game?.Name ?? (_fg is { IsGame: true } f && f.Pid == pid && !string.IsNullOrWhiteSpace(f.Title) ? f.Title : Native.WindowText(hwnd).Trim());
            }
            if (name == "") name = exe != "" ? exe : Tr("لعبة");
            // Window titles of anything else (a browser…) change all the time: those chats go by the program's name.
            string chatName = isGame || exe == "" ? name : exe;
            bool black = false;
            var (img, chat) = await Task.Run(() => (own ? null : GameAssistant.Capture(hwnd, out black), AiChats.Load(chatName, exe)));
            var w = ShowAssistant(hwnd, name, exe, chat, img, black);
            // Only a game's picture goes out without being asked for.
            if (_settings.AiAutoAsk && isGame && GameAssistant.HasKey(_settings) && img != null && !black)
                _ = w.Ask(AssistantWindow.Quick[0].Question);
        }
        catch (Exception ex) { Flash(Tr("المساعد ما زبط: ") + ex.Message, 4); }
        finally { _assistantOpening = false; }
    }

    AssistantWindow ShowAssistant(IntPtr hwnd, string name, string exe, AiChat chat, byte[]? img, bool black)
    {
        var w = new AssistantWindow(_settings, () => _settings.Save(), hwnd, name, exe, chat, img, black, () => OpenPanel("assist"));
        w.Closed += (_, _) => { if (_assistant == w) _assistant = null; };
        _assistant = w;
        w.Show();
        return w;
    }

    /// <summary>A saved chat, opened from the control panel: no game, no screenshot.</summary>
    public void OpenAssistantChat(string dir)
    {
        _assistant?.Close();
        if (AiChats.Open(dir) is { } chat) ShowAssistant(IntPtr.Zero, chat.Game, chat.Exe, chat, null, false);
    }

    public void DeleteAssistantChat(string dir)
    {
        _assistant?.Close(); // it would write the chat back after its next answer
        AiChats.Delete(dir);
    }

    void RememberGame(int pid)
    {
        var exe = Native.ExePath(pid);
        if (exe == null || _settings.RecentGames.Contains(exe, StringComparer.OrdinalIgnoreCase)) return;
        _settings.RecentGames.Insert(0, exe);
        if (_settings.RecentGames.Count > 20) _settings.RecentGames.RemoveRange(20, _settings.RecentGames.Count - 20);
        _settings.Save();
    }

    /// <summary>Things checked once after start and then now and then: driver updates, the weekly report, app updates.</summary>
    async Task BackgroundChecks(bool justUpdated)
    {
        if (justUpdated) Balloon(Tr("تم التحديث ✅"), Tf($"Vitrio صار على النسخة {Updater.Current.ToString(3)}."), () => OpenPanel("general"));
        await Task.Delay(TimeSpan.FromSeconds(20));

        var driver = await Task.Run(ShaderCache.GpuDriverVersion);
        if (driver != null && driver != _settings.LastGpuDriver)
        {
            if (_settings.LastGpuDriver != null) _settings.GpuDriverChangedAt = DateTime.Now;
            _settings.LastGpuDriver = driver;
            _settings.Save();
        }

        while (true)
        {
            if (_gamePid == 0)
            {
                var week = Insights.LastWeek(_sessions!.History);
                if (!_settings.AlertsOff && week != null && (DateTime.Now - _settings.LastWeeklyReport).TotalDays >= 7)
                {
                    _settings.LastWeeklyReport = DateTime.Now;
                    _settings.Save();
                    Balloon(Tr("تقريرك الأسبوعي جاهز 📅"), Tf($"لعبت {Insights.Hours(week.Minutes)} هالأسبوع، أكتر شي {week.TopGame}. اضغط لتشوف التفاصيل."), () => OpenPanel("sessions"));
                }
                if (_settings.CheckUpdates && await CheckForUpdate() is { } upd && upd.Tag != _settings.SkipVersion)
                {
                    _panel?.RefreshUpdate();
                    Balloon(Tf($"في نسخة جديدة من Vitrio ({upd.Tag})"), Tr("اضغط لتشوف شو الجديد وتحدّث بكبسة."), () => OpenPanel("general"));
                }
            }
            await Task.Delay(TimeSpan.FromHours(6));
        }
    }

    Action? _balloonClick;

    /// <summary>Once per device when its battery runs low (again after it was charged).</summary>
    void CheckBatteries()
    {
        if (!_settings.BatteryAlert || _testRun) return;
        foreach (var b in _batteries.Current)
        {
            if (b.Asleep) continue; // last known reading: already warned (or not) while it was awake
            if (b.Charging || b.Approx > 25) { _batteryWarned.Remove(b.Name); continue; }
            if (b.Approx > 15 || !_batteryWarned.Add(b.Name)) continue;
            string text = Tf($"🔋 {b.Name}: {b.Text} — اشحنها قريباً");
            if (!_settings.AlertsOff) Flash(text, 8);
            Balloon(Tr("البطارية ضعيفة"), $"{b.Name}: {b.Text}", () => OpenPanel("health"));
        }
    }

    // ---------- Desktop widget ----------

    readonly Dictionary<string, DesktopWidget> _widgets = new();

    void UpdateWidget(HwSnapshot hw, NetSnapshot net)
    {
        if (_testRun) return;
        var want = _settings.ShowWidget ? _settings.Widgets.Where(w => w.Enabled).ToList() : new();
        foreach (var id in _widgets.Keys.Where(id => !want.Any(w => w.Id == id)).ToList())
        {
            try { _widgets[id].Close(); } catch { }
            _widgets.Remove(id);
        }
        var data = new WidgetData(hw, net, _batteries.Current, _downloads!.Current.FirstOrDefault());
        foreach (var c in want)
        {
            if (!_widgets.TryGetValue(c.Id, out var w) || w.Config != c)
            {
                if (w != null) try { w.Close(); } catch { }
                w = new DesktopWidget(c, _settings, _settings.Widgets.IndexOf(c), EditWidget);
                _widgets[c.Id] = w;
                w.Show();
            }
            w.Update(data);
        }
    }

    /// <summary>A widget's settings changed in the panel: redraw it now.</summary>
    public void WidgetsChanged()
    {
        _settings.Save();
        foreach (var w in _widgets.Values) try { w.Rebuild(); } catch (Exception ex) { Log(ex); }
        UpdateWidget(_hw!.Latest, _net!.Latest);
    }

    // ---------- Graphics card tuning ----------

    public string ApplyGpu(int profile)
    {
        if (profile < 0 || profile >= _settings.GpuProfiles.Count) return "";
        if (GpuTuner.AfterburnerRunning()) return Tr("✗ سكّر MSI Afterburner أول (وأي برنامج تاني بيتحكم بالكرت)، وإلا رح يتعاركوا على نفس الإعدادات.");
        var (_, report) = Gpu.Apply(_settings.GpuProfiles[profile]);
        _settings.GpuActive = profile;
        _gpuBeforeGame = -2;
        _settings.Save();
        return report;
    }

    public string ResetGpu()
    {
        if (GpuTuner.AfterburnerRunning()) return Tr("✗ سكّر MSI Afterburner أول.");
        var (_, report) = Gpu.Reset();
        _settings.GpuActive = -1;
        _gpuBeforeGame = -2;
        _settings.Save();
        return report;
    }

    /// <summary>At Windows start: put the chosen profile back, unless last time's overclock seems to have crashed the PC.</summary>
    void StartGpuProfile()
    {
        if (File.Exists(GpuTuner.PendingFile))
        {
            // Overclocked settings went on and GameHUD never got to a clean exit or 3 calm minutes: most likely a crash.
            GpuTuner.ClearPending();
            bool atStart = _settings.GpuApplyAtStart && _settings.GpuActive >= 0 && _settings.GpuProfiles[_settings.GpuActive].Overclocks;
            bool inGame = _settings.GpuGameProfile >= 0 && _settings.GpuProfiles[_settings.GpuGameProfile].Overclocks;
            if (atStart || inGame)
            {
                if (atStart) _settings.GpuApplyAtStart = false;
                if (inGame) _settings.GpuGameProfile = -1;
                _settings.GpuActive = -1;
                _settings.Save();
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => Balloon(Tr("الكرت رجع لإعداداته الأصلية"),
                    Tr("يبدو إنو الجهاز علّق بعد الأوفركلوك، فوقّفنا تطبيقه التلقائي. نزّل الأرقام شوي وجرّب من جديد."), () => OpenPanel("gpu"))));
                return;
            }
        }
        if (_settings.GpuActive < 0 || GpuTuner.AfterburnerRunning()) return;
        try
        {
            if (_settings.GpuApplyAtStart) Gpu.Apply(_settings.GpuProfiles[_settings.GpuActive]);
            else if (Gpu.Available && Gpu.OnCard(_settings.GpuProfiles[_settings.GpuActive])) Gpu.ApplyFans(_settings.GpuProfiles[_settings.GpuActive]); // they went back to the card when we closed
            else if (Gpu.Available)
            {
                // The PC restarted: the card is on its own settings again, so don't claim the profile is on
                // (and the in-game profile, if it's the same one, gets applied when a game starts).
                _settings.GpuActive = -1;
                _settings.Save();
            }
        }
        catch (Exception ex) { Log(ex); }
    }

    void GpuTick()
    {
        if (_testRun || _gpu == null && _settings.GpuActive < 0 && _settings.GpuGameProfile < 0) return;
        var gpu = Gpu;
        if (!gpu.Available) return;

        // Game profile on while a game runs, the previous one back after.
        int game = _settings.GpuGameProfile;
        if (_gamePid != 0 && game >= 0 && _gpuBeforeGame == -2 && _settings.GpuActive != game && !GpuTuner.AfterburnerRunning())
        {
            _gpuBeforeGame = _settings.GpuActive;
            gpu.Apply(_settings.GpuProfiles[game]);
            if (!_settings.AlertsOff) Flash(Tf($"🎛 بروفايل الكرت: {Tr(_settings.GpuProfiles[game].Name)}"), 4);
        }
        else if (_gamePid == 0 && _gpuBeforeGame != -2)
        {
            int back = _gpuBeforeGame;
            _gpuBeforeGame = -2;
            if (!GpuTuner.AfterburnerRunning())
            {
                if (back >= 0) gpu.Apply(_settings.GpuProfiles[back]);
                else gpu.Reset();
            }
        }

        gpu.FanTick();

        // Every 30 s: is the profile we say is on still on the card (sleep, a driver reset, another app)?
        if (_gpuBeforeGame == -2 && _settings.GpuActive >= 0 && (DateTime.UtcNow - _gpuOnCardCheck).TotalSeconds >= 30)
        {
            _gpuOnCardCheck = DateTime.UtcNow;
            var prof = _settings.GpuProfiles[_settings.GpuActive];
            if (!GpuTuner.AfterburnerRunning() && !gpu.OnCard(prof))
            {
                if (_settings.GpuApplyAtStart) gpu.Apply(prof);
                else { _settings.GpuActive = -1; _settings.Save(); }
            }
        }

        // Overclocked settings that have run 3 minutes without bringing the PC down count as safe.
        if ((DateTime.UtcNow - _gpuPendingCheck).TotalSeconds >= 10)
        {
            _gpuPendingCheck = DateTime.UtcNow;
            try
            {
                var f = new FileInfo(GpuTuner.PendingFile);
                if (f.Exists && (DateTime.Now - f.LastWriteTime).TotalMinutes >= 3) GpuTuner.ClearPending();
            }
            catch { }
        }
    }

    void EditWidget(string id)
    {
        OpenPanel("widgets");
        _panel?.SelectWidget(id);
    }

    // ---------- Prayer times (once a city is chosen, on its clock) ----------

    readonly HashSet<string> _prayerFired = new();

    /// <summary>After a change to the prayer settings.</summary>
    public void PrayerChanged(bool city)
    {
        PrayerTimes.Use(_settings.Prayer!);
        _settings.Save();
        if (!city) return;
        _prayerFired.Clear();
        if (!_testRun) WidgetsChanged(); // the line may come or go
    }

    /// <summary>10 minutes before each prayer, and when it's time. Shown even with alerts off or the HUD hidden.</summary>
    void CheckPrayer()
    {
        if (_testRun || !PrayerTimes.Ready) return;
        foreach (var (i, at, m) in PrayerTimes.Due(PrayerTimes.Now, _prayerFired))
        {
            string name = PrayerTimes.Names[i];
            if (m > 0)
            {
                string when = m == 1 ? Tr("دقيقة") : m == 2 ? Tr("دقيقتين") : Tf($"{m} دقايق");
                Flash(Tf($"🕌 صلاة {name} بعد {when} ({at:h:mm})"), 20);
                Balloon(Tf($"🕌 صلاة {name} بعد {when}"), Tf($"الأذان الساعة {at:h:mm} بتوقيت {PrayerTimes.City}."), () => OpenPanel("alerts"));
            }
            else
            {
                Flash(Tf($"🕌 حان وقت صلاة {name}"), 30);
                Balloon(Tf($"🕌 حان وقت صلاة {name}"), Tf($"الساعة {at:h:mm} بتوقيت {PrayerTimes.City}."), () => OpenPanel("alerts"));
            }
        }
    }

    void Balloon(string title, string text, Action onClick)
    {
        if (_tray == null) return;
        _balloonClick = onClick;
        _tray.ShowBalloonTip(8000, title, text, Forms.ToolTipIcon.Info);
    }

    static string? JoinWarnings(string? a, string? b) => a == null ? b : b == null ? a : a + "\n\n" + b;

    // ---------- High ping diagnosis ----------

    string? DiagnosePing(NetSnapshot net, ForegroundInfo fg)
    {
        var recent = net.Active(_settings).Recent.TakeLast(5).ToList();
        int bad = recent.Count(p => p == null || p > _settings.PingWarnMs);
        if (recent.Count >= 3 && bad >= 3)
        {
            _pingWarn = BuildPingDiagnosis(net, fg);
            _pingWarnUntil = DateTime.UtcNow.AddSeconds(6);
        }
        else if (BusyServer(net) is string busy)
        {
            _pingWarn = busy;
            _pingWarnUntil = DateTime.UtcNow.AddSeconds(8);
        }
        return DateTime.UtcNow < _pingWarnUntil ? _pingWarn : null;
    }

    DateTime _lastBusyServer;

    /// <summary>
    /// Ping is fine on average but the game server's replies swing a lot (jitter / loss) while the internet
    /// and the router are steady: the server itself is busy — not something to fix at home.
    /// </summary>
    string? BusyServer(NetSnapshot net)
    {
        var view = net.Active(_settings);
        if (!view.Game || view.Recent.Count < 8 || (DateTime.UtcNow - _lastBusyServer).TotalSeconds < 90) return null;
        bool unsteady = view.Jitter >= 25 || view.LossPct >= 10;
        bool homeSteady = net.Jitter < 10 && net.LossPct < 5 && (net.GatewayPingMs is not double gw || gw < 30);
        if (!unsteady || !homeSteady) return null;
        _lastBusyServer = DateTime.UtcNow;
        string what = view.LossPct >= 10 ? Tf($"عم يضيّع {view.LossPct:0}% من الباكيتات") : Tf($"البينغ معه عم يطلع وينزل ±{view.Jitter:0} ms");
        return Tf($"⚠ سيرفر اللعبة مش مستقر — {what}\nالنت عندك والراوتر تمام، فالمشكلة من السيرفر (مزدحم). جرّب سيرفر أو منطقة تانية إذا بتقدر");
    }

    string BuildPingDiagnosis(NetSnapshot net, ForegroundInfo fg)
    {
        double secs = Math.Max(1, _netHistory.Count);
        var users = _netHistory
            .SelectMany(d => d)
            .GroupBy(kv => ProcessNames.Friendly(kv.Key))
            .Select(g => new
            {
                Name = g.Key,
                IsGame = g.Any(kv => kv.Key == fg.Pid),
                Rx = g.Sum(kv => kv.Value.Rx) / secs,
                Tx = g.Sum(kv => kv.Value.Tx) / secs,
            })
            .Select(x => new { x.Name, x.IsGame, x.Rx, x.Tx, Total = x.Rx + x.Tx })
            .Where(x => x.Total >= 150 * 1024)
            .OrderByDescending(x => x.Total)
            .Take(2)
            .ToList();

        var view = net.Active(_settings);
        bool internetOk = net.AvgPingMs is double hostAvg && hostAvg < _settings.PingWarnMs / 2.0;
        var sb = new StringBuilder();
        sb.Append(view.Game ? Tr("⚠ البينغ مع سيرفر اللعبة عالي (") : Tr("⚠ البينغ عالي ("))
          .Append(view.Ms is double p ? $"{p:0} ms" : Tr("ما في رد")).Append(')');
        if (view.LossPct >= 10) sb.Append(Tf($" · ضياع باكيتات {view.LossPct:0}%"));
        sb.Append('\n');

        if (users.Count > 0)
        {
            var top = users[0];
            if (top.IsGame)
                sb.Append(Tf($"اللعبة نفسها عم تسحب {FmtRate(top.Total)} — ممكن عم تنزّل تحديث أو ملفات"));
            else
                sb.Append(Tf($"السبب: «{top.Name}» عم يسحب {FmtRate(top.Total)} {Direction(top.Rx, top.Tx)}"));
            if (users.Count > 1)
                sb.Append(Tf($"\nوكمان: «{users[1].Name}» {FmtRate(users[1].Total)}"));
            if (!top.IsGame) sb.Append(Tr("\nسكّره أو وقّف التنزيل لحتى يرجع البينغ طبيعي"));
            if (net.Vpn != null) sb.Append(Tf($"\nوكمان إنت شغّال VPN ({net.Vpn}) وهاد بيزيد البينغ"));
        }
        else if (view.Game && internetOk)
        {
            sb.Append(Tf($"النت عندك تمام (Google/Cloudflare: {net.AvgPingMs:0} ms) — المشكلة إنه سيرفر اللعبة بعيد أو مضغوط"))
              .Append(Tr("\nنصيحة: اختار منطقة / سيرفر أقرب من إعدادات اللعبة"));
            if (net.Vpn != null) sb.Append(Tf($"، أو طفّي الـVPN ({net.Vpn}) لأنه ممكن يوديك عسيرفر أبعد"));
        }
        else if (net.Vpn != null)
        {
            sb.Append(Tf($"السبب الأرجح: إنت شغّال VPN ({net.Vpn}) — طفّيه وقت اللعب، أو اختار سيرفر VPN أقرب"));
        }
        else if (net.GatewayPingMs is double gw && gw > 40)
        {
            sb.Append(Tr("المشكلة من الشبكة بالبيت (الراوتر")).Append(net.Wifi ? Tr(" / الواي فاي") : "")
              .Append(Tr(") — غالباً جهاز تاني على نفس النت عم يسحب"));
            if (net.Wifi) sb.Append(Tr("\nنصيحة: جرّب كيبل أو قرّب من الراوتر"));
        }
        else
        {
            sb.Append(Tr("ما في برنامج على جهازك عم يسحب، والراوتر تمام — المشكلة غالباً من مزود الإنترنت أو سيرفر اللعبة"));
        }
        return sb.ToString();
    }

    static string FmtRate(double bps) { var (v, u) = OverlayWindow.Rate(bps); return v + u; }
    static string Direction(double rx, double tx) => rx > tx * 2 ? Tr("(تنزيل)") : tx > rx * 2 ? Tr("(رفع)") : Tr("(تنزيل ورفع)");

    // ---------- Low FPS advice ----------

    string? DiagnoseFps(FpsStats fps, HwSnapshot hw, ForegroundInfo fg)
    {
        if (_settings.FpsWarn > 0 && fg.IsGame && fps.Fps is double f && f > 0 && f < _settings.FpsWarn)
            _lowFpsTicks++;
        else
            _lowFpsTicks = 0;

        // Wait ~5 s of low FPS so loading screens and short dips don't trigger it.
        if (_lowFpsTicks >= 5)
        {
            _fpsWarn = BuildFpsAdvice(fps.Fps!.Value, hw);
            _fpsWarnUntil = DateTime.UtcNow.AddSeconds(8);
        }
        return DateTime.UtcNow < _fpsWarnUntil ? _fpsWarn : null;
    }

    string BuildFpsAdvice(double fps, HwSnapshot hw)
    {
        var sb = new StringBuilder(Tf($"⚠ الفريمات نازلة ({fps:0} FPS، تحت {_settings.FpsWarn})\n"));
        float gpu = hw.GpuLoad ?? 0, cpu = hw.CpuLoad ?? 0, core = hw.CpuMaxCore ?? cpu;
        bool vramFull = hw.VramUsedMB is float u && hw.VramTotalMB is float t && t > 0 && u / t > 0.95;

        if (hw.GpuTemp >= 85)
            sb.Append(Tf($"الكرت سخن كتير ({hw.GpuTemp:0}°C) وعم يخفّف سرعته — تأكد إن المراوح شغّالة ونظّف الغبار"));
        else if (hw.CpuTemp >= 95)
            sb.Append(Tf($"المعالج سخن كتير ({hw.CpuTemp:0}°C) وعم يخفّف سرعته — تأكد من المبرّد"));
        else if (vramFull)
            sb.Append(Tr("ذاكرة الكرت (VRAM) مليانة — نزّل جودة الـTextures درجة، أو سكّر البرامج اللي عم تاخد VRAM (Ctrl+Shift+H)"));
        else if (hw.RamLoad >= 90)
            sb.Append(Tf($"الرام شبه مليانة ({hw.RamLoad}%) — سكّر البرامج اللي ما بتحتاجها (Ctrl+Shift+H)"));
        else if (gpu >= 90)
            sb.Append(Tr("الكرت شغّال عالآخر — نصيحتي: نزّل الدقة أو الظلال أو Ray Tracing، أو فعّل DLSS / FSR على Quality أو Balanced"));
        else if (core >= 85 || cpu >= 85)
            sb.Append(Tr("المعالج هو اللي ماسك الفريمات — نزّل إعدادات المعالج: مسافة الرؤية، كثافة الناس والزحمة، والفيزياء، وسكّر البرامج بالخلفية"));
        else
            sb.Append(Tr("لا الكرت ولا المعالج مضغوطين — غالباً في حد للفريمات (V-Sync أو Frame Limit باللعبة)، أو اللعبة عم تحمّل"));
        return sb.ToString();
    }

    // ---------- Hotkeys ----------

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0218 && wParam == 0x8013 && Marshal.PtrToStructure<Guid>(lParam) == DisplayState) _walls?.ScreenPower(Marshal.ReadInt32(lParam, 20) != 0); // the display went off, or on
        if (msg != Native.WM_HOTKEY) return IntPtr.Zero;
        handled = true;
        switch (wParam.ToInt32())
        {
            case HK_MODE:
                SetMode(_settings.Mode switch { DisplayMode.Auto => DisplayMode.Always, DisplayMode.Always => DisplayMode.Off, _ => DisplayMode.Auto });
                break;
            case HK_DETAILS:
                _settings.Details = !_settings.Details;
                _settings.Save();
                Flash(_settings.Details ? Tr("تفاصيل أكتر: شغّالة") : Tr("تفاصيل أكتر: مطفية"));
                break;
            case HK_LAYOUT:
                _settings.Layout = _settings.Layout == "Horizontal" ? "Vertical" : "Horizontal";
                _settings.Save();
                _overlay?.ApplyLook(_settings);
                Flash(_settings.Layout == "Horizontal" ? Tr("الشكل: عرضي") : Tr("الشكل: طولي"));
                break;
            case HK_GAME:
                ToggleCurrentGame();
                break;
            case HK_PANEL:
                OpenPanel();
                break;
            case HK_LAB:
                Flash(LabToggle(), 4);
                break;
            case HK_WALL:
                _settings.Wall.Paused = !_settings.Wall.Paused;
                _settings.Save();
                _walls!.Apply();
                break;
            case HK_WALLNEXT:
                if (_walls!.Turn(true)) _walls.Apply();
                break;
            case HK_AI:
                ToggleAssistant();
                return IntPtr.Zero; // nothing else to refresh
        }
        _panel?.Reload();
        Tick();
        return IntPtr.Zero;
    }

    void SetMode(DisplayMode mode)
    {
        _settings.Mode = mode;
        _settings.Save();
        Flash(mode switch
        {
            DisplayMode.Auto => Tr("طريقة العرض: تلقائي (بالألعاب بس)"),
            DisplayMode.Always => Tr("طريقة العرض: دايماً ظاهر"),
            _ => Tr("طريقة العرض: مخفي"),
        });
        _panel?.Reload();
    }

    void ToggleCurrentGame()
    {
        var fg = _fg;
        if (fg == null || string.IsNullOrEmpty(fg.ProcName) || fg.Pid == Environment.ProcessId) return;
        string key = fg.ProcName.ToLowerInvariant();
        if (fg.IsGame)
        {
            _settings.AlwaysShow.Remove(key);
            if (!_settings.NeverShow.Contains(key)) _settings.NeverShow.Add(key);
            Flash(Tf($"ما رح يظهر مع {fg.ProcName}"));
        }
        else
        {
            _settings.NeverShow.Remove(key);
            if (!_settings.AlwaysShow.Contains(key)) _settings.AlwaysShow.Add(key);
            Flash(Tf($"{fg.ProcName} صار معتبر لعبة — رح يظهر معه دايماً"));
        }
        _settings.Save();
    }

    void Flash(string text, double seconds = 2.5)
    {
        _status = text;
        _statusUntil = DateTime.UtcNow.AddSeconds(seconds);
    }

    // ---------- Control panel ----------

    void OpenPanel(string? page = null)
    {
        if (_panel == null || !_panel.IsLoaded)
        {
            _panel = new ControlPanel(this);
            _panel.Closed += (_, _) => { _panel = null; Tick(); };
            _panel.Show();
        }
        if (_panel.WindowState == WindowState.Minimized) _panel.WindowState = WindowState.Normal;
        if (page != null) _panel.ShowPage(page);
        _panel.Activate();
        Tick();
    }

    // ---------- Tray ----------

    void SetupTray()
    {
        try { Native.ChangeWindowMessageFilter(Native.RegisterWindowMessage("TaskbarCreated"), 1 /* MSGFLT_ADD */); } catch { }
        _tray = new Forms.NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = "Vitrio",
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip
            {
                RightToLeft = Forms.RightToLeft.Yes,
                ShowImageMargin = false,
                Renderer = new DarkMenuRenderer(),
                Font = new Drawing.Font("Segoe UI", 10f),
                Padding = new Forms.Padding(4, 6, 4, 6),
            },
        };
        _tray.ContextMenuStrip.Opening += (_, _) => BuildMenu(_tray.ContextMenuStrip);
        BuildMenu(_tray.ContextMenuStrip);
        _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) OpenPanel(); };
        _tray.BalloonTipClicked += (_, _) => _balloonClick?.Invoke();
    }

    void BuildMenu(Forms.ContextMenuStrip menu)
    {
        menu.Items.Clear();
        menu.Items.Add(Item(Tr("فتح لوحة التحكم"), () => OpenPanel(), bold: true));
        menu.Items.Add(Item(Tr("البرامج والذاكرة"), () => OpenPanel("apps")));
        menu.Items.Add(Item(Tr("الشكل والألوان"), () => OpenPanel("look")));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Item(Tr("تلقائي (بالألعاب بس)"), () => SetMode(DisplayMode.Auto), _settings.Mode == DisplayMode.Auto));
        menu.Items.Add(Item(Tr("دايماً ظاهر"), () => SetMode(DisplayMode.Always), _settings.Mode == DisplayMode.Always));
        menu.Items.Add(Item(Tr("مخفي"), () => SetMode(DisplayMode.Off), _settings.Mode == DisplayMode.Off));
        menu.Items.Add(new Forms.ToolStripSeparator());
        if (_settings.Wall.On)
        {
            menu.Items.Add(Item(Tr("وقّف الخلفية المتحركة"), () => { _settings.Wall.Paused = !_settings.Wall.Paused; _settings.Save(); _walls!.Apply(); }, _settings.Wall.Paused));
            if (_settings.Wall.Items.Count > 1) menu.Items.Add(Item(Tr("الخلفية التالية"), () => { if (_walls!.Turn(true)) _walls.Apply(); }));
            menu.Items.Add(new Forms.ToolStripSeparator());
        }
        menu.Items.Add(Item(Tr("إيقاف كل التنبيهات"), () =>
        {
            _settings.AlertsOff = !_settings.AlertsOff;
            _settings.Save();
            _panel?.Reload();
        }, _settings.AlertsOff));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Item(Tr("خروج"), ExitApp));
    }

    Forms.ToolStripMenuItem Item(string text, Action onClick, bool isChecked = false, bool bold = false)
    {
        var it = new Forms.ToolStripMenuItem(text, null, (_, _) => { onClick(); Tick(); })
        {
            Checked = isChecked,
            Padding = new Forms.Padding(8, 5, 8, 5),
        };
        if (bold) it.Font = new Drawing.Font("Segoe UI Semibold", 10f);
        return it;
    }

    // The liquid in the icon stands as high as the PC is busy: eleven pictures side by side, empty to full.

    static System.Windows.Media.Imaging.BitmapSource? _levels;
    Drawing.Icon[]? _trayLevels;
    int _trayLevel = -1;
    DateTime _trayAt;

    public static int LevelOf(HwSnapshot hw) => (int)Math.Round(Math.Clamp(Math.Max(hw.CpuLoad ?? 0, hw.GpuLoad ?? 0), 0, 100) / 10);

    public static System.Windows.Media.ImageSource? LevelPicture(int level)
    {
        try
        {
            _levels ??= System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/level-96.png"), System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            var one = new System.Windows.Media.Imaging.CroppedBitmap(_levels, new Int32Rect(Math.Clamp(level, 0, 10) * 96, 0, 96, 96));
            one.Freeze();
            return one;
        }
        catch (Exception) { return null; }
    }

    /// <summary>The icon by the clock. Left alone while a game runs, and never changed more often than every three seconds.</summary>
    void ShowTrayLevel()
    {
        if (_tray == null || _hw == null || _gamePid != 0 || (DateTime.UtcNow - _trayAt).TotalSeconds < 3) return;
        int level = LevelOf(Hw);
        if (level == _trayLevel) return;
        _trayLevels ??= LoadTrayLevels();
        if (_trayLevels.Length != 11) return;
        _tray.Icon = _trayLevels[level];
        (_trayLevel, _trayAt) = (level, DateTime.UtcNow);
    }

    static Drawing.Icon[] LoadTrayLevels()
    {
        try
        {
            using var strip = new Drawing.Bitmap(GetResourceStream(new Uri("pack://application:,,,/Assets/level-32.png")).Stream);
            var size = Forms.SystemInformation.SmallIconSize;
            var all = new Drawing.Icon[11];
            for (int i = 0; i < 11; i++)
            {
                using var one = new Drawing.Bitmap(size.Width, size.Height, Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Drawing.Graphics.FromImage(one))
                {
                    g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(strip, new Drawing.Rectangle(0, 0, size.Width, size.Height), new Drawing.Rectangle(i * 32, 0, 32, 32), Drawing.GraphicsUnit.Pixel);
                }
                nint h = one.GetHicon();
                using (var icon = Drawing.Icon.FromHandle(h)) all[i] = (Drawing.Icon)icon.Clone();
                Native.DestroyIcon(h);
            }
            return all;
        }
        catch (Exception ex) { Log(ex); return Array.Empty<Drawing.Icon>(); }
    }

    static Drawing.Icon LoadTrayIcon()
    {
        try
        {
            var res = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (res != null) return new Drawing.Icon(res.Stream, Forms.SystemInformation.SmallIconSize);
        }
        catch { }
        return Drawing.SystemIcons.Application;
    }

    // ---------- Startup with Windows (scheduled task: starts elevated without a UAC prompt) ----------

    public bool StartupEnabled() => RunSchtasks(out _, "/Query", "/TN", "GameHUD") == 0;

    public void SetStartup(bool on)
    {
        if (on) Flash(CreateStartupTask() ? Tr("رح يشتغل لحاله مع ويندوز") : Tr("ما زبط تفعيل التشغيل مع ويندوز"));
        else
        {
            RunSchtasks(out _, "/Delete", "/TN", "GameHUD", "/F");
            Flash(Tr("ما رح يشتغل مع ويندوز"));
        }
        Tick();
    }

    /// <summary>
    /// A task made with schtasks alone is ended by Windows after 3 days, and as soon as the PC runs on a battery (a laptop, or a
    /// UPS when the power fails): the program was simply gone, whatever it was doing. So we say ourselves that it has no limit.
    /// </summary>
    static bool CreateStartupTask()
    {
        string exe = Environment.ProcessPath ?? "";
        try
        {
            using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
            dynamic root = TaskRoot();
            root.RegisterTask("GameHUD", StartupTask(exe, me.User!.Value, true), 6 /* create or update */, null, null, 3 /* as the one signed in */);
            return true;
        }
        catch (Exception ex) { Log(ex); }
        return RunSchtasks(out _, "/Create", "/TN", "GameHUD", "/TR", $"\"{exe}\" --tray", "/SC", "ONLOGON", "/RL", "HIGHEST", "/F") == 0;
    }

    static dynamic TaskRoot()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
        service.Connect();
        return service.GetFolder("\\");
    }

    public static string StartupTask(string exe, string user, bool admin)
    {
        System.Xml.Linq.XNamespace n = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        System.Xml.Linq.XElement E(string name, params object[] inside) => new(n + name, inside);
        System.Xml.Linq.XAttribute A(string name, string value) => new(name, value);
        return E("Task", A("version", "1.2"),
            E("Triggers", E("LogonTrigger", E("Enabled", "true"), E("UserId", user))),
            E("Principals", E("Principal", A("id", "Author"), E("UserId", user), E("LogonType", "InteractiveToken"), E("RunLevel", admin ? "HighestAvailable" : "LeastPrivilege"))),
            E("Settings",
                E("MultipleInstancesPolicy", "IgnoreNew"),
                E("DisallowStartIfOnBatteries", "false"),
                E("StopIfGoingOnBatteries", "false"),
                E("ExecutionTimeLimit", "PT0S")),
            E("Actions", A("Context", "Author"), E("Exec", E("Command", $"\"{exe}\""), E("Arguments", "--tray")))).ToString();
    }

    /// <summary>If the startup task points at an old copy of the exe, or still has Windows' time limit, make it anew.</summary>
    void RepairStartupTask()
    {
        if (!StartupEnabled()) return;
        try
        {
            string xml = TaskRoot().GetTask("GameHUD").Xml, exe = Environment.ProcessPath ?? "";
            if (!xml.Contains(System.Security.SecurityElement.Escape(exe), StringComparison.OrdinalIgnoreCase) || !xml.Contains("<ExecutionTimeLimit>PT0S<")) CreateStartupTask();
        }
        catch (Exception ex) { Log(ex); }
    }

    static int RunSchtasks(out string output, params string[] args)
    {
        output = "";
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return p.ExitCode;
        }
        catch { return -1; }
    }

    public static void Note(Exception ex) => Log(ex);

    static readonly object LogGate = new();
    static void Log(Exception? ex)
    {
        try
        {
            var dir = Path.GetDirectoryName(Settings.FilePath)!;
            Directory.CreateDirectory(dir);
            var file = new FileInfo(Path.Combine(dir, "error.log"));
            if (file.Exists && file.Length > 1024 * 1024) file.Delete(); // keep it small
            lock (LogGate) File.AppendAllText(file.FullName, $"[{DateTime.Now:u}] {ex}\n\n");
        }
        catch { }
    }

    // ---------- Screenshots for checking the design (--shots <dir>) ----------

    /// <summary>Feeds a made-up Steam download log and byte counts to the download watcher and records what it reports.</summary>
    void DownloadTest(string dir)
    {
        Directory.CreateDirectory(dir);
        string log = Path.Combine(dir, "content_log.txt");
        File.WriteAllText(log, $"[{DateTime.Now.AddDays(-2):yyyy-MM-dd HH:mm:ss}] AppID 999 update started : download 5/10, store 0/0\r\n");
        DownloadWatcher.SteamLogOverride = log;
        var w = new DownloadWatcher(_settings);
        var outp = new StringBuilder();
        w.Finished += (st, t) => outp.AppendLine($"FINISHED event: {st} / {t}");
        void L(string line) => File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}\r\n");
        void Run(int secs, Dictionary<string, long> bytes)
        {
            for (int i = 0; i < secs; i++)
            {
                w.UpdateStores(bytes);
                var cur = w.Current;
                outp.AppendLine($"{DateTime.Now:HH:mm:ss} " + (cur.Length == 0 ? "(none)" : string.Join(" | ", cur.Select(d =>
                    $"{d.Store} '{d.Title}' {d.State} {DownloadWatcher.Size(d.Done)}/{(d.Total is long t ? DownloadWatcher.Size(t) : "?")} {d.Pct:0.0}% {DownloadWatcher.Speed(d.Bps)} eta {(d.Eta is TimeSpan e ? DownloadWatcher.Eta(e) : "-")} hud='{DownloadWatcher.Short(d)}'"))));
                Thread.Sleep(1000);
            }
        }
        _ = Task.Run(() =>
        {
            try
            {
                const long MB = 1 << 20;
                outp.AppendLine("-- old entry only (should show nothing)"); Run(3, new() { ["Steam"] = 0 });
                outp.AppendLine("-- steam download starts (1 of 7 GB done), 20 MB/s");
                L("AppID 1278060 update started : download 1073741824/7516192768, store 0/0, reuse 0/0, delta 0/0, stage 0/15878415265");
                L("AppID 1278060 App update changed : Running Update,Downloading,Staging,");
                Run(10, new() { ["Steam"] = 20 * MB });
                outp.AppendLine("-- committing"); L("AppID 1278060 App update changed : Running Update,Committing,");
                Run(3, new() { ["Steam"] = 0 });
                outp.AppendLine("-- finished"); L("AppID 1278060 finished update, 2 mounted depots"); L("AppID 1278060 App update changed : None");
                Run(3, new() { ["Steam"] = 0 });
                outp.AppendLine("-- epic download 6 MB/s, then quiet");
                Run(8, new() { ["Epic Games"] = 6 * MB });
                Run(50, new() { ["Epic Games"] = 0 });
            }
            catch (Exception ex) { outp.AppendLine("error: " + ex); }
            File.WriteAllText(Path.Combine(dir, "dltest.txt"), outp.ToString());
            Dispatcher.Invoke(ExitApp);
        });
    }

    /// <summary>
    /// Pause/resume from the phone, end to end: a stand-in "Epic Games" process (a copy of ping.exe) is frozen and
    /// unfrozen through the phone page's control requests; wrong codes, the lockout and crash recovery are checked too.
    /// </summary>
    void ControlTest(string dir)
    {
        Directory.CreateDirectory(dir);
        string backup = Path.Combine(dir, "settings.backup.json");
        if (File.Exists(Settings.FilePath)) File.Copy(Settings.FilePath, backup, true);
        _settings.PhoneToken = Settings.NewToken(); // in memory only
        _settings.PhonePin = "123456";
        _phone!.Start();
        string fakeExe = Path.Combine(dir, "EpicGamesLauncher.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), fakeExe, true);
        var fake = Process.Start(new ProcessStartInfo(fakeExe, "-t 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        var log = new StringBuilder();
        string Frozen() { fake.Refresh(); return fake.Threads.Cast<ProcessThread>().All(t => t.ThreadState == System.Diagnostics.ThreadState.Wait && t.WaitReason == ThreadWaitReason.Suspended) ? "FROZEN" : "running"; }
        _ = Task.Run(async () =>
        {
            try
            {
                using var http = new System.Net.Http.HttpClient();
                string baseUrl = $"http://localhost:{_settings.PhonePort}/{_settings.PhoneToken}/";
                async Task<string> Post(string pin, string action, string? store)
                {
                    var body = System.Text.Json.JsonSerializer.Serialize(new { pin, action, store });
                    var r = await http.PostAsync(baseUrl + "control", new System.Net.Http.StringContent(body, Encoding.UTF8, "application/json"));
                    return await r.Content.ReadAsStringAsync();
                }
                await Task.Delay(1500);
                log.AppendLine("fake store pid " + fake.Id + ": " + Frozen());
                log.AppendLine("GET via control: " + (int)(await http.GetAsync(baseUrl + "control")).StatusCode + " " + await (await http.GetAsync(baseUrl + "control")).Content.ReadAsStringAsync());
                log.AppendLine("wrong pin: " + await Post("000000", "pause", "Epic Games") + " -> " + Frozen());
                log.AppendLine("pause: " + await Post("123456", "pause", "Epic Games") + " -> " + Frozen());
                log.AppendLine("paused file exists: " + File.Exists(Path.Combine(Settings.Dir, "paused-downloads.json")));
                log.AppendLine("resume: " + await Post("123456", "resume", "Epic Games") + " -> " + Frozen());
                log.AppendLine("shutdownOn: " + await Post("123456", "shutdownOn", null) + " setting=" + _settings.ShutdownWhenDone);
                log.AppendLine("shutdownOff: " + await Post("123456", "shutdownOff", null) + " setting=" + _settings.ShutdownWhenDone);
                log.AppendLine("pause again: " + await Post("123456", "pause", "Epic Games") + " -> " + Frozen());
                DownloadWatcher.ResumeLeftovers(); // what a restarted GameHUD does
                log.AppendLine("after crash recovery: " + Frozen() + ", file left: " + File.Exists(Path.Combine(Settings.Dir, "paused-downloads.json")));
                await Dispatcher.InvokeAsync(() => _downloads!.ResumeAll());
                for (int i = 1; i <= 5; i++) log.AppendLine($"wrong pin {i}: " + await Post("11111" + i, "pause", "Epic Games"));
                log.AppendLine("right pin while locked: " + await Post("123456", "pause", "Epic Games") + " -> " + Frozen());
                log.AppendLine("unknown store: (lock) skipped");
            }
            catch (Exception ex) { log.AppendLine("error: " + ex); }
            try { fake.Kill(); } catch { }
            File.WriteAllText(Path.Combine(dir, "ctltest.txt"), log.ToString());
            await Dispatcher.InvokeAsync(() =>
            {
                ExitApp();
                if (File.Exists(backup)) File.Copy(backup, Settings.FilePath, true);
            });
        });
    }

    /// <summary>Phone page + outside link for a while (settings.json is put back afterwards), writing the link to a file.</summary>
    void RemoteTest(string dir, int secs)
    {
        Directory.CreateDirectory(dir);
        string backup = Path.Combine(dir, "settings.backup.json");
        if (File.Exists(Settings.FilePath)) File.Copy(Settings.FilePath, backup, true);
        _settings.PhoneToken = Settings.NewToken(); // in memory only
        _phone!.Start();
        _tunnel!.Start();
        var started = DateTime.Now;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) =>
        {
            File.WriteAllText(Path.Combine(dir, "remote.txt"), $"status: {_tunnel.Status}\nurl: {_tunnel.Url}\nlocal: http://localhost:{_settings.PhonePort}/{_settings.PhoneToken}/\nviewers: {_phone.Viewers}\n");
            if ((DateTime.Now - started).TotalSeconds < secs) return;
            t.Stop();
            ExitApp();
            if (File.Exists(backup)) File.Copy(backup, Settings.FilePath, true);
        };
        t.Start();
    }

    void Screenshots(string dir)
    {
        _batteries.Sample = new[]
        {
            new BatteryInfo("Attack Shark X11", "mouse", 52, null, false, false, "Attack Shark"),
            new BatteryInfo("يد التحكم", "pad", null, "متوسطة", false, false, "Xbox"),
            new BatteryInfo("WH-1000XM5", "headset", 14, null, false, false, "Bluetooth"),
        };
        _timer!.Stop();
        Directory.CreateDirectory(dir);
        string backup = Path.Combine(dir, "settings.backup.json");
        if (File.Exists(Settings.FilePath)) File.Copy(Settings.FilePath, backup, true);
        var saved = _settings;
        _settings = new Settings { Mode = DisplayMode.Always, Details = true, FirstRun = false };
        int n = 0;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) =>
        {
            if (++n < 7) return;
            t.Stop();
            try
            {
                var hw = _hw!.Latest; var net = _net!.Latest;
                var fps = new FpsStats(54, 18.5, 41);
                var fake = new HwSnapshot();
                foreach (var f in typeof(HwSnapshot).GetFields()) f.SetValue(fake, f.GetValue(hw));
                fake.GpuLoad = 98;
                string adv = BuildFpsAdvice(54, fake);
                _overlay!.ApplyLook(_settings);
                _overlay.Render(hw, net, fps, "Cyberpunk 2077", _settings, adv, null, null, _batteries.Current);
                _overlay.Show();
                _overlay.SavePng(Path.Combine(dir, "hud-vertical.png"));
                _settings.Layout = "Horizontal"; _settings.Details = false;
                _settings.Colors = HudColors.Presets[1].Colors.Clone();
                _overlay.ApplyLook(_settings);
                _overlay.Render(hw, net, fps, "Cyberpunk 2077", _settings, null, null, null, _batteries.Current);
                _overlay.SavePng(Path.Combine(dir, "hud-horizontal.png"));
                _overlay.Hide();
                WidgetShots(dir, new WidgetData(hw, net, _batteries.Current, new DownloadInfo("Steam", "Battlefield 6", 12e6, 45_000_000_000, 100_000_000_000, null, "Downloading", false)));

                void Pump(double seconds)
                {
                    var until = DateTime.Now.AddSeconds(seconds);
                    while (DateTime.Now < until) { Dispatcher.Invoke(() => { }, DispatcherPriority.Background); Thread.Sleep(50); }
                }

                // Is the HUD really invisible to screen capture? Grab its spot on the screen both ways.
                _overlay.ApplyLook(_settings);
                _overlay.Show();
                _overlay.PlaceOn(GameDetector.Detect(_settings, _etw).Monitor, "TopLeft");
                Pump(0.5);
                Native.GetWindowRect(_overlay.Handle, out var hr);
                void Grab(string name)
                {
                    using var bmp = new Drawing.Bitmap(Math.Max(1, hr.Width), Math.Max(1, hr.Height));
                    using (var g = Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(hr.Left, hr.Top, 0, 0, bmp.Size);
                    bmp.Save(Path.Combine(dir, name), Drawing.Imaging.ImageFormat.Png);
                }
                _overlay.SetHiddenFromCapture(false); Pump(0.5); Grab("capture-visible.png");
                File.WriteAllText(Path.Combine(dir, "capture-affinity.txt"), "hide ok: " + _overlay.SetHiddenFromCapture(true) + " err=" + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                Pump(0.5); Grab("capture-hidden.png");
                _overlay.Hide();

                // Sample data (in memory only — nothing is saved) so the pages show something.
                _settings = saved;
                var rnd = new Random(7);
                for (int w = 0; w < 9; w++)
                    _sessions!.History.Add(new SessionStats
                    {
                        Game = w % 2 == 0 ? "Battlefield™ 6" : "Counter-Strike 2", Exe = "x", Start = DateTime.Now.AddDays(-3 - 7 * w), End = DateTime.Now.AddDays(-3 - 7 * w).AddMinutes(70),
                        AvgFps = 140 + rnd.Next(-10, 10), Low1 = 80, Stutters = rnd.Next(0, 8), MaxGpuTemp = 72, MaxCpuTemp = 82,
                        GpuTempAtLoad = 64 - w * 0.9 + rnd.NextDouble(), CpuTempAvg = 70 - w * 0.4, GpuBoundPct = 58, CpuBoundPct = 27, CappedPct = 10, VramPeakPct = w == 1 ? 97 : 80, RefreshHz = 180,
                    });
                _lab.History.Add(new LabResult { Game = "Battlefield™ 6", Label = "الظلال Ultra ← High", At = DateTime.Now.AddHours(-2),
                    A = new LabRun { AvgFps = 124, Low1 = 81, Stutters = 2 }, B = new LabRun { AvgFps = 142, Low1 = 92, Stutters = 1 } });
                _settings.PhoneToken = Settings.NewToken(); // in memory only: the installed copy may be serving the real one
                _phone!.Start();
                _downloads!.SetSample(new[]
                {
                    new DownloadInfo("Steam", "Battlefield™ 6", 24.6 * (1 << 20), 19_650_000_000, 46_700_000_000, TimeSpan.FromMinutes(18), "عم ينزّل", false),
                    new DownloadInfo("Epic Games", null, 0, 2_300_000_000, null, null, "موقّف مؤقتاً", false, true),
                });

                var panel = new ControlPanel(this) { Left = 40, Top = 40 };
                panel.Show();
                foreach (var page in new[] { "apps", "boost", "lab", "sessions", "health", "check", "net", "tools", "phone", "look", "widgets", "gpu", "alerts", "general" })
                {
                    panel.ShowPage(page);
                    Pump(page is "apps" or "boost" or "check" or "health" or "tools" ? 8 : 2);
                    SaveWindowPng(panel, Path.Combine(dir, $"panel-{page}.png"));
                    if (page == "widgets") SaveElementPng(panel.PageWidgets, Path.Combine(dir, "panel-widgets-full.png"));
                    if (page == "gpu") SaveElementPng(panel.PageGpu, Path.Combine(dir, "panel-gpu-full.png"));
                }
                panel.Close();

                var sample = new SessionStats
                {
                    Game = "Battlefield™ 6", Exe = "bf6", Start = DateTime.Now.AddMinutes(-94), End = DateTime.Now,
                    AvgFps = 142, Low1 = 61, Stutters = 7, MaxGpuTemp = 71, MaxCpuTemp = 83, AvgGpuLoad = 97, AvgCpuLoad = 46,
                    AvgPing = 38, MaxPing = 240, PingSpikes = 2, GamePing = true,
                    StutterCauses = new() { ["«OneDrive» استعمل 22% من المعالج بنفس اللحظة"] = 4, ["الهارد كان مشغول (91%) — غالباً اللعبة عم تحمّل"] = 3 },
                };
                var prev = new SessionStats { Exe = "bf6", Start = DateTime.Now.AddDays(-1), AvgFps = 131, Low1 = 66 };
                var report = new SessionReportWindow(sample, prev, _settings) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 60, Top = 40 };
                report.Show();
                Pump(1.5);
                SaveWindowPng(report, Path.Combine(dir, "report.png"));
                report.Close();
            }
            catch (Exception ex) { Log(ex); }
            ExitApp();
            if (File.Exists(backup)) File.Copy(backup, Settings.FilePath, true); // test changes never stick
        };
        t.Start();
    }

    /// <summary>Draws every widget kind (and every style of the full card) on a wallpaper-like background.</summary>
    static void WidgetShots(string dir, WidgetData data)
    {
        var sets = new List<(string name, List<WidgetConfig> list)>
        {
            ("widgets-kinds.png", WidgetKinds.All.Select(k => WidgetConfig.Create(k.Id)).ToList()),
            ("widgets-styles.png", WidgetKinds.Styles.Select((st, i) =>
            {
                var c = WidgetConfig.Create(i % 2 == 0 ? "Dashboard" : "Gauges");
                c.Style = st.Id;
                c.Accent = WidgetKinds.Accents[i % WidgetKinds.Accents.Length].Hex;
                if (st.Id == "Light") { c.TextColor = "#1F2937"; c.Background = "#F8FAFC"; c.Opacity = 0.9; }
                return c;
            }).ToList()),
        };
        foreach (var (name, list) in sets)
        {
            var wrap = new System.Windows.Controls.WrapPanel { Width = 1400, FlowDirection = FlowDirection.LeftToRight };
            foreach (var c in list)
            {
                var v = new WidgetView(c) { VerticalAlignment = VerticalAlignment.Top };
                v.Update(data); v.Update(data);
                wrap.Children.Add(v);
            }
            var root = new System.Windows.Controls.Border
            {
                Padding = new Thickness(20), Child = wrap,
                Background = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x1B, 0x2A, 0x4A), System.Windows.Media.Color.FromRgb(0x5B, 0x2A, 0x3A), 30),
            };
            root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            root.Arrange(new Rect(root.DesiredSize));
            root.UpdateLayout();
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(root);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using var f = File.Create(Path.Combine(dir, name));
            enc.Save(f);
        }
    }

    /// <summary>Copies the window's pixels from the screen (exactly what the user sees).</summary>
    /// <summary>Draws the window's content straight from WPF (works even when the display is asleep or covered).</summary>
    /// <summary>A whole page, also the part scrolled out of view.</summary>
    static void SaveElementPng(FrameworkElement e, string path)
    {
        double w = e.ActualWidth, h = e.ActualHeight;
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(w), (int)Math.Ceiling(h), 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        var dv = new System.Windows.Media.DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle((System.Windows.Media.Brush)Current.Resources["Bg"], null, new Rect(0, 0, w, h));
            // The brush draws right-to-left pages mirrored; flip them back.
            if (e.FlowDirection == FlowDirection.RightToLeft && e is not Window) dc.PushTransform(new System.Windows.Media.ScaleTransform(-1, 1, w / 2, 0));
            dc.DrawRectangle(new System.Windows.Media.VisualBrush(e) { Stretch = System.Windows.Media.Stretch.None, AlignmentX = System.Windows.Media.AlignmentX.Left, AlignmentY = System.Windows.Media.AlignmentY.Top }, null, new Rect(0, 0, w, h));
        }
        rtb.Render(dv);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var f = File.Create(path);
        enc.Save(f);
    }

    static void SaveWindowPng(Window w, string path)
    {
        w.UpdateLayout();
        var root = (FrameworkElement)w.Content;
        var m = root.Margin;
        double width = root.ActualWidth + m.Left + m.Right, height = root.ActualHeight + m.Top + m.Bottom;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(w);
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)Math.Ceiling(width * dpi.DpiScaleX), (int)Math.Ceiling(height * dpi.DpiScaleY),
            96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, System.Windows.Media.PixelFormats.Pbgra32);
        var dv = new System.Windows.Media.DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(w.Background, null, new Rect(0, 0, width, height));
            // The window mirrors right-to-left content itself; undo that so the picture reads like the screen.
            bool rtl = root.FlowDirection == FlowDirection.RightToLeft;
            if (rtl) dc.PushTransform(new System.Windows.Media.ScaleTransform(-1, 1, width / 2, 0));
            dc.DrawRectangle(new System.Windows.Media.VisualBrush(root) { Stretch = System.Windows.Media.Stretch.None },
                null, new Rect(rtl ? m.Right : m.Left, m.Top, root.ActualWidth, root.ActualHeight));
            if (rtl) dc.Pop();
        }
        rtb.Render(dv);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    // ---------- Game-server detection check (--nettest <dir>) ----------
    // Treats the busiest network process as "the game" and reports what server it picks and how ping behaves.

    void NetTest(string dir)
    {
        _timer!.Stop();
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        int n = 0, pid = 0;
        var totals = new Dictionary<int, long>();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) =>
        {
            n++;
            if (n <= 4)
            {
                foreach (var kv in _etw.DrainNet()) { totals.TryGetValue(kv.Key, out var sum); totals[kv.Key] = sum + kv.Value.Rx + kv.Value.Tx; }
                if (n == 4)
                {
                    pid = totals.Where(kv => kv.Key != Environment.ProcessId && kv.Key > 4).OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault();
                    _fg = new ForegroundInfo(pid, ProcessNames.Name(pid), "", default, true, true);
                    log.AppendLine($"watching pid {pid} {ProcessNames.Name(pid)} ({totals.GetValueOrDefault(pid)} bytes in 4s)");
                }
                return;
            }
            _fg = new ForegroundInfo(pid, ProcessNames.Name(pid), "", default, true, true);
            UpdateGameServer();
            var net = _net!.Latest;
            var v = net.Active(_settings);
            log.AppendLine($"t={n,2} server={_gameServer} measuring={net.GameMeasuring} approx={net.GameApprox} unreachable={net.GameUnreachable} game={v.Game} ms={v.Ms} host={net.PingMs}");
            if (n < 34) return;
            t.Stop();
            log.AppendLine("addr payload sample: " + _etw.AddrTypeSample);
            log.AppendLine("ETW running: " + _etw.IsRunning + " " + _etw.Error);
            File.WriteAllText(Path.Combine(dir, "nettest.txt"), log.ToString());
            ExitApp();
        };
        t.Start();
    }

    // ---------- Dual-network check (--dualtest <dir> [seconds]): who goes through the local proxy ----------

    void DualTest(string dir, int seconds)
    {
        _timer!.Stop();
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        var dual = new DualNet(_settings);
        log.AppendLine("lines: " + string.Join(" | ", DualNet.DetectLines().Select(l => $"{l.Name} {l.Local} wifi={l.Wifi}")));
        log.AppendLine("vpn active: " + DualNet.VpnActive());
        log.AppendLine("start: " + dual.Start(requireTwoLines: false) + " " + dual.Error);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500);
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var text = await http.GetStringAsync("http://www.msftconnecttest.com/connecttest.txt");
                lock (log) log.AppendLine($"http via system proxy: '{text}' in {sw.ElapsedMilliseconds} ms");
                sw.Restart();
                var page = await http.GetStringAsync("https://www.cloudflare.com/cdn-cgi/trace");
                lock (log) log.AppendLine($"https via system proxy: {page.Split('\n').FirstOrDefault(l => l.StartsWith("ip="))} in {sw.ElapsedMilliseconds} ms");
            }
            catch (Exception ex) { lock (log) log.AppendLine("request failed: " + ex.Message); }
        });
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            lock (dual.Clients) log.AppendLine("clients: " + string.Join(", ", dual.Clients.Select(kv => $"{kv.Key}×{kv.Value}")));
            log.AppendLine("bytes per line: " + string.Join(", ", dual.Lines.Append(dual.Fallback).Select(l => $"{l.Name}={l.Bytes / 1024} KB")));
            dual.Stop();
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
                log.AppendLine("after stop AutoConfigURL=" + (k?.GetValue("AutoConfigURL") ?? "(none)") + " ProxyEnable=" + k?.GetValue("ProxyEnable"));
            lock (log) File.WriteAllText(Path.Combine(dir, "dualtest.txt"), log.ToString());
            ExitApp();
        };
        t.Start();
    }

    // ---------- Game mode check (--boosttest <dir>): freeze and unfreeze Notepad with a stand-in "game" ----------

    /// <summary>
    /// --aitest &lt;out&gt; &lt;game&gt; &lt;question&gt; [image.jpg]: finds the game's wiki, then (if a key is saved) asks Gemini.
    /// Writes everything to the file. The key itself is never written.
    /// </summary>
    async void AiTest(string outFile, string game, string question, string? imagePath)
    {
        var log = new StringBuilder();
        void L(string x) { lock (log) { log.AppendLine(x); File.WriteAllText(outFile, log.ToString()); } }
        try
        {
            Settings.NoSave = true;
            GameAssistant.Trace = L;
            if (Environment.GetEnvironmentVariable("GAMEHUD_AIMODEL") is { Length: > 0 } force) { _settings.AiAutoModel = false; _settings.AiModel = force; }
            L("models: " + string.Join(", ", await GameAssistant.Models(_settings)));
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string? host = game == "-" ? null : await GameAssistant.FindWiki(_settings, game, "", cts.Token);
            L($"wiki: {host ?? "(none)"} in {sw.ElapsedMilliseconds} ms");
            if (host != null)
            {
                sw.Restart();
                string? text = await GameAssistant.LookUp(_settings, game, "", question, cts.Token);
                L($"lookup '{question}': {(text == null ? "nothing" : text.Length + " chars")} in {sw.ElapsedMilliseconds} ms");
                if (text != null) L(text.Length > 1500 ? text[..1500] + " …" : text);
            }
            sw.Restart();
            var (img, black) = imagePath != null ? (File.ReadAllBytes(imagePath), false) : ((byte[]?)null, false); // never the real screen: it would be sent
            L($"image: {(img?.Length ?? 0) / 1024} KB black={black} in {sw.ElapsedMilliseconds} ms");
            if (!GameAssistant.HasKey(_settings)) { L("no key saved: skipping Gemini"); return; }
            sw.Restart();
            // Several questions separated by | are asked side by side.
            await Task.WhenAll(question.Split('|').Select(async q =>
            {
                var chat = new List<AiTurn> { new() { User = true, Text = q, Image = img } };
                long first = -1;
                var seen = new StringBuilder(); // what the chat window would show while it's written
                try
                {
                    string answer = await GameAssistant.Ask(_settings, game, "", chat, "explain",
                        t => { if (first < 0) first = sw.ElapsedMilliseconds; if (t == GameAssistant.StartOver) seen.Clear(); else seen.Append(t); }, st => L("status: " + st), cts.Token);
                    if (seen.ToString() != answer) L($"MISMATCH: streamed '{seen}'");
                    L($"model: {GameAssistant.ModelInUse} first text {first} ms, total {sw.ElapsedMilliseconds} ms\nQ: {q}\nanswer:\n{answer}\n----");
                }
                catch (Exception ex) { L($"Q: {q}\nERROR: {ex.Message}\n----"); }
            }));
        }
        catch (Exception ex) { L("ERROR: " + ex.Message); }
        finally { ExitApp(); }
    }

    /// <summary>
    /// --chattest &lt;out&gt; &lt;game&gt; &lt;a.jpg&gt; &lt;question&gt; &lt;b.jpg&gt; &lt;question&gt;: asks, saves, reads the chat back from disk as after
    /// a restart, and asks again with another picture. Needs GAMEHUD_CHATS, so the real chats aren't touched.
    /// </summary>
    async void ChatTest(string outFile, string game, string imgA, string askA, string imgB, string askB)
    {
        var log = new StringBuilder();
        void L(string x) { lock (log) { log.AppendLine(x); File.WriteAllText(outFile, log.ToString()); } }
        try
        {
            if (AiChats.TestRoot == null) { L("GAMEHUD_CHATS isn't set"); return; }
            Settings.NoSave = true;
            GameAssistant.Trace = x => { if (!x.StartsWith("  data")) L(x); };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(100));
            foreach (var (img, ask) in new[] { (imgA, askA), (imgB, askB) })
            {
                var chat = AiChats.Load(game, "test.exe");
                L($"loaded {chat.Turns.Count} lines from {Path.GetFileName(chat.Dir)}");
                chat.Turns.Add(new AiTurn { User = true, Text = ask, Image = img == "-" ? null : File.ReadAllBytes(img) });
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string answer = await GameAssistant.Ask(_settings, game, "", chat.Turns, "explain", _ => { }, st => L("status: " + st), cts.Token);
                var (text, marks) = GameAssistant.SplitMarks(answer);
                chat.Turns.Add(new AiTurn { Text = text, Marks = marks.Count > 0 ? marks : null, Model = GameAssistant.ModelInUse });
                L($"saved: {AiChats.Save(chat, chat.Turns) ?? "ok"}  ({sw.ElapsedMilliseconds} ms, {GameAssistant.ModelInUse})\nQ: {ask}\nA: {text}\nmarks: {string.Join(" ; ", marks)}\n----");
            }
            // Deleting takes that game's chat only, and nothing outside the chats folder.
            var other = AiChats.Load("Other: Game?", "other.exe");
            other.Turns.Add(new AiTurn { User = true, Text = "x" });
            AiChats.Save(other, other.Turns);
            L("chats: " + string.Join(", ", AiChats.List().Select(c => $"{c.Game} {c.Questions}q {c.Size / 1024}KB")));
            L("same program, new title → " + AiChats.Load(game + " v1.2", "test.exe").Game);
            AiChats.Delete(other.Dir);
            AiChats.Delete(Path.GetDirectoryName(AiChats.Root)!);
            L("after delete: " + string.Join(", ", AiChats.List().Select(c => $"{c.Game} {c.Questions}q")));
        }
        catch (Exception ex) { L("ERROR: " + ex); }
        finally { ExitApp(); }
    }

    void BoostTest(string dir)
    {
        _timer!.Stop();
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        static string State(System.Diagnostics.Process p)
        {
            p.Refresh();
            return string.Join(",", p.Threads.Cast<System.Diagnostics.ProcessThread>().Take(3)
                .Select(t => t.ThreadState == System.Diagnostics.ThreadState.Wait ? t.WaitReason.ToString() : t.ThreadState.ToString()));
        }
        var game = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("waitfor.exe", "GameHUDBoostTest /t 60") { CreateNoWindow = true, UseShellExecute = false })!;
        var pad = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping.exe", "-t 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        Thread.Sleep(1500);
        var s = new Settings { BoostEnabled = true, BoostPriority = false, BoostFreezeDownloaders = false, BoostFreezeApps = new() { "PING" } };
        var boost = new GameBoost(s);
        log.AppendLine("before: " + State(pad));
        log.AppendLine("start msg: " + boost.Update(game.Id, Array.Empty<Dictionary<int, (long, long)>>()));
        log.AppendLine("frozen: " + string.Join(",", boost.FrozenNames) + " → " + State(pad));
        log.AppendLine("end msg: " + boost.End());
        log.AppendLine("after: " + State(pad));
        log.AppendLine("leftover file exists: " + File.Exists(Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "frozen.json")));
        try { pad.Kill(); game.Kill(); } catch { }
        File.WriteAllText(Path.Combine(dir, "boosttest.txt"), log.ToString());
        ExitApp();
    }

    // ---------- Live wallpapers ----------

    [DllImport("user32.dll")] static extern IntPtr RegisterPowerSettingNotification(IntPtr hwnd, in Guid what, uint flags);
    static readonly Guid DisplayState = new("6fe69556-704a-47a0-8f24-c28d936fda47");

    /// <summary>Their two keys are taken from other programs only while there is a wallpaper.</summary>
    void WallKeys()
    {
        bool want = _settings.Wall.On && !_testRun;
        if (want == _wallKeys || _overlay == null) return;
        _wallKeys = want;
        if (want)
        {
            Native.RegisterHotKey(_overlay.Handle, HK_WALL, Native.MOD_CONTROL | Native.MOD_SHIFT | Native.MOD_NOREPEAT, 0x78);     // F9
            Native.RegisterHotKey(_overlay.Handle, HK_WALLNEXT, Native.MOD_CONTROL | Native.MOD_SHIFT | Native.MOD_NOREPEAT, 0x79); // F10
        }
        else foreach (var id in new[] { HK_WALL, HK_WALLNEXT }) Native.UnregisterHotKey(_overlay.Handle, id);
    }

    // ---------- Exit ----------

    public void ExitApp()
    {
        Cleanup();
        Shutdown();
    }

    bool _cleanedUp;

    /// <summary>
    /// Everything that must happen before GameHUD goes away — also when Windows shuts down or logs off
    /// (then there's no "exit" click): unfreeze apps and downloads, save the session and play time,
    /// give Windows its proxy settings back.
    /// </summary>
    /// <summary>Lightning on the PC's lights, once per boot, when GameHUD starts with Windows.</summary>
    static void StartWelcomeLight()
    {
        if (Environment.TickCount64 > 10 * 60_000) return;   // not a fresh start (e.g. restarted after an update)
        string mark = Path.Combine(Path.GetTempPath(), "GameHUD-welcome.txt");
        string boot = DateTime.Now.AddMilliseconds(-Environment.TickCount64).ToString("yyyyMMddHHmm");
        try { if (File.Exists(mark) && File.ReadAllText(mark) == boot) return; File.WriteAllText(mark, boot); } catch { }
        _ = Task.Run(() => WelcomeLight.Play(true));
    }

    void Cleanup()
    {
        // Never leave the fans stuck at a fixed speed with nobody running the curve.
        try { if (_gpu is { FansOurs: true }) _gpu.FansAuto(); } catch { }
        try { _stress.Stop(); } catch { }
        // A clean exit: whatever was on the card didn't bring the PC down.
        if (!_testRun) GpuTuner.ClearPending();
        foreach (var w in _widgets.Values) try { w.Close(); } catch { }
        _widgets.Clear();
        if (_cleanedUp) return;
        _cleanedUp = true;
        _timer?.Stop();
        try { _panel?.Close(); } catch { }
        if (_overlay != null)
            foreach (var id in new[] { HK_MODE, HK_DETAILS, HK_GAME, HK_LAYOUT, HK_PANEL, HK_LAB, HK_AI, HK_WALL, HK_WALLNEXT })
                Native.UnregisterHotKey(_overlay.Handle, id);
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        try { _walls?.Dispose(); } catch { }      // the desktop gets Windows' own picture back
        try { _boost?.End(); } catch { }          // never leave apps frozen
        try { _sessions?.Finish(); } catch { }    // keep the session in the history
        try { _dual?.Stop(); } catch { }          // give Windows its proxy settings back
        try { if (!_testRun) _play?.Stop(); } catch { }        // count the last minutes of play
        try { _downloads?.ResumeAll(); } catch { } // never leave a launcher frozen
        try { _tunnel?.Stop(); } catch { }
        try { _phone?.Stop(); } catch { }
        try { _batteries.Dispose(); } catch { }
        try { _etw.Dispose(); } catch { }
        try { _net?.Dispose(); } catch { }
        try { _hw?.Dispose(); } catch { }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        Cleanup(); // Windows is shutting down / logging off
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Cleanup();
        if (Missing is { IsEmpty: false } && Environment.GetEnvironmentVariable("GAMEHUD_LANGLOG") is { Length: > 0 } log) File.AppendAllLines(log, Missing.Keys.Select(k => Code + " " + k.Replace("\n", "\\n")));
        base.OnExit(e);
    }
}

/// <summary>Dark, roomy tray menu that matches the control panel.</summary>
sealed class DarkMenuRenderer : Forms.ToolStripProfessionalRenderer
{
    static Drawing.Color Of(string key) { var c = App.Shade(key); return Drawing.Color.FromArgb(c.R, c.G, c.B); }
    static Drawing.Color Bg => Of("Card");
    static Drawing.Color Hover => Of("Hover");
    static Drawing.Color Line => Of("Stroke");
    static Drawing.Color Text => Of("Text");
    static Drawing.Color Accent => Of("Accent");

    public DarkMenuRenderer() : base(new DarkColors()) { RoundedEdges = true; }

    protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e)
    {
        using var b = new Drawing.SolidBrush(Bg);
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
    {
        using var p = new Drawing.Pen(Line);
        e.Graphics.DrawRectangle(p, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var r = new Drawing.Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
        e.Graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var path = new Drawing.Drawing2D.GraphicsPath();
        int d = 10;
        path.AddArc(r.Left, r.Top, d, d, 180, 90); path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        using var b = new Drawing.SolidBrush(Hover);
        e.Graphics.FillPath(b, path);
    }

    protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Text : Of("Dim");
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var r = e.ImageRectangle;
        using var b = new Drawing.SolidBrush(Accent);
        e.Graphics.FillEllipse(b, r.X + r.Width / 2 - 4, r.Y + r.Height / 2 - 4, 8, 8);
    }

    protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
    {
        using var p = new Drawing.Pen(Line);
        int y = e.Item.Height / 2;
        e.Graphics.DrawLine(p, 8, y, e.Item.Width - 8, y);
    }

    sealed class DarkColors : Forms.ProfessionalColorTable
    {
        public override Drawing.Color ToolStripDropDownBackground => Bg;
        public override Drawing.Color ImageMarginGradientBegin => Bg;
        public override Drawing.Color ImageMarginGradientMiddle => Bg;
        public override Drawing.Color ImageMarginGradientEnd => Bg;
        public override Drawing.Color MenuBorder => Line;
        public override Drawing.Color MenuItemBorder => Drawing.Color.Transparent;
        public override Drawing.Color MenuItemSelected => Hover;
        public override Drawing.Color SeparatorDark => Line;
        public override Drawing.Color SeparatorLight => Line;
    }
}
