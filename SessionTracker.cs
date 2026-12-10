using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace GameHUD;

/// <summary>Summary of one play session, saved to sessions.json.</summary>
public sealed class SessionStats
{
    public string Game { get; set; } = "";
    public string Exe { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public double AvgFps { get; set; }
    public double Low1 { get; set; }
    public int Stutters { get; set; }
    public float MaxGpuTemp { get; set; }
    public float MaxCpuTemp { get; set; }
    public double AvgGpuLoad { get; set; }
    public double AvgCpuLoad { get; set; }
    public double? AvgPing { get; set; }
    public double? MaxPing { get; set; }
    public int PingSpikes { get; set; }
    public bool GamePing { get; set; }
    /// <summary>"cause" → how many stutters it explained.</summary>
    public Dictionary<string, int> StutterCauses { get; set; } = new();
    public double Minutes => (End - Start).TotalMinutes;
}

/// <summary>
/// Watches every frame of the running game. A frame that takes much longer than the ones around it is a
/// stutter; at that moment we look at what else the PC was doing to name the cause. Also builds the
/// end-of-session report.
/// </summary>
public sealed class SessionTracker
{
    static readonly string FilePath = Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "sessions.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    readonly Settings _s;
    readonly EtwService _etw;
    readonly CpuSampler _cpu = new();

    SessionStats? _cur;
    int _pid;
    double _lastFrameAt;
    long _frames;
    double _frameMsTotal;
    readonly int[] _hist = new int[1001];          // frame time histogram, 0.25 ms buckets up to 250 ms
    readonly Queue<double> _recent = new();         // last ~120 frame times, for "normal" frame time
    double _lastStutterAt;
    DateTime _lastMessage;
    double _gpuLoadSum, _cpuLoadSum; int _loadSamples;
    double _pingSum; int _pingSamples; bool _pingHigh;

    public SessionTracker(Settings s, EtwService etw) { _s = s; _etw = etw; }

    public List<SessionStats> History { get; private set; } = Load();

    /// <summary>
    /// Call every second. Returns (stutter message for the HUD or null, finished session or null).
    /// </summary>
    public (string? Message, SessionStats? Finished) Update(int gamePid, ForegroundInfo fg, HwSnapshot hw, NetSnapshot net)
    {
        SessionStats? finished = null;
        if (gamePid != _pid)
        {
            finished = Finish();
            if (gamePid != 0) Begin(gamePid, fg);
        }
        if (_cur == null) return (null, finished);

        // Only measure while the game is actually in front (alt-tabbed games render oddly).
        bool inFront = fg.IsGame && fg.Pid == _pid;
        _cpu.Active = inFront;
        if (!inFront) { _lastFrameAt = EtwService.Now; return (null, finished); }

        _cur.End = DateTime.Now;
        if (hw.GpuTemp is float gt) _cur.MaxGpuTemp = Math.Max(_cur.MaxGpuTemp, gt);
        if (hw.CpuTemp is float ct) _cur.MaxCpuTemp = Math.Max(_cur.MaxCpuTemp, ct);
        _gpuLoadSum += hw.GpuLoad ?? 0; _cpuLoadSum += hw.CpuLoad ?? 0; _loadSamples++;
        var ping = net.Active(_s);
        if (ping.Ms is double p)
        {
            _pingSum += p; _pingSamples++;
            _cur.MaxPing = Math.Max(_cur.MaxPing ?? 0, p);
            _cur.GamePing |= ping.Game;
            bool high = p > _s.PingWarnMs;
            if (high && !_pingHigh) _cur.PingSpikes++;
            _pingHigh = high;
        }

        string? message = null;
        foreach (var (at, ms) in _etw.FramesSince(_pid, _lastFrameAt))
        {
            _lastFrameAt = at;
            if (ms > 1000) continue; // paused / minimized
            _frames++;
            _frameMsTotal += ms;
            _hist[Math.Min(1000, (int)(ms * 4))]++;

            double normal = Median();
            _recent.Enqueue(ms);
            if (_recent.Count > 120) _recent.Dequeue();
            if (normal <= 0 || _recent.Count < 30) continue;

            // A stutter: clearly longer than the frames around it, and long enough to feel (> ~2 frames at 60).
            bool stutter = ms > 33 && ms > normal * 2.5 && ms > normal + 20;
            if (!stutter || at - _lastStutterAt < 1000) continue; // one hitch = one stutter
            _lastStutterAt = at;
            _cur.Stutters++;
            var cause = Cause(hw);
            string key = cause ?? "سبب مش واضح (غالباً اللعبة نفسها: تحميل أو تجهيز shaders)";
            _cur.StutterCauses[key] = _cur.StutterCauses.GetValueOrDefault(key) + 1;
            if (_s.StutterAlerts && cause != null && (DateTime.UtcNow - _lastMessage).TotalSeconds > 10)
            {
                _lastMessage = DateTime.UtcNow;
                message = $"⚡ تقطيع ({ms:0} ms) — {cause}";
            }
        }
        return (message, finished);
    }

    double Median()
    {
        if (_recent.Count == 0) return 0;
        var a = _recent.ToArray();
        Array.Sort(a);
        return a[a.Length / 2];
    }

    /// <summary>What else was going on when the frame hitched.</summary>
    string? Cause(HwSnapshot hw)
    {
        if (hw.GpuTemp >= 87) return $"الكرت سخن ({hw.GpuTemp:0}°C) وعم يخفّف سرعته";
        if (hw.CpuTemp >= 95) return $"المعالج سخن ({hw.CpuTemp:0}°C) وعم يخفّف سرعته";
        if (hw.VramUsedMB is float u && hw.VramTotalMB is float t && t > 0 && u / t > 0.95) return "ذاكرة الكرت (VRAM) مليانة — نزّل جودة الـTextures";
        if (hw.RamLoad >= 92) return $"الرام مليانة ({hw.RamLoad}%) — سكّر برامج من GameHUD (Ctrl+Shift+H)";
        var (name, pct) = _cpu.TopBackground(_pid);
        if (name != null && pct >= 15) return $"«{name}» استعمل {pct:0}% من المعالج بنفس اللحظة";
        if (_cpu.DiskBusy >= 80) return $"الهارد كان مشغول ({_cpu.DiskBusy:0}%) — غالباً اللعبة عم تحمّل";
        return null;
    }

    void Begin(int pid, ForegroundInfo fg)
    {
        _pid = pid;
        _cur = new SessionStats
        {
            Game = string.IsNullOrWhiteSpace(fg.Title) ? fg.ProcName : fg.Title,
            Exe = fg.ProcName,
            Start = DateTime.Now,
            End = DateTime.Now,
        };
        _lastFrameAt = EtwService.Now;
        _frames = 0; _frameMsTotal = 0;
        Array.Clear(_hist);
        _recent.Clear();
        _gpuLoadSum = _cpuLoadSum = _pingSum = 0; _loadSamples = _pingSamples = 0; _pingHigh = false;
    }

    /// <summary>Ends the current session (if any). Short sessions aren't kept.</summary>
    public SessionStats? Finish()
    {
        var s = _cur;
        _cur = null;
        _pid = 0;
        _cpu.Active = false;
        if (s == null || _frames < 600 || s.Minutes < 2) return null;

        s.AvgFps = _frames / (_frameMsTotal / 1000.0);
        long target = (long)Math.Ceiling(_frames * 0.99), seen = 0;
        for (int i = 0; i < _hist.Length; i++)
        {
            seen += _hist[i];
            if (seen >= target) { s.Low1 = Math.Min(s.AvgFps, 1000.0 / Math.Max(0.25, (i + 0.5) / 4.0)); break; }
        }
        s.AvgGpuLoad = _loadSamples > 0 ? _gpuLoadSum / _loadSamples : 0;
        s.AvgCpuLoad = _loadSamples > 0 ? _cpuLoadSum / _loadSamples : 0;
        s.AvgPing = _pingSamples > 0 ? _pingSum / _pingSamples : null;

        History.Insert(0, s);
        if (History.Count > 200) History.RemoveRange(200, History.Count - 200);
        Save();
        return s;
    }

    /// <summary>The previous session of the same game, for "better / worse than last time".</summary>
    public SessionStats? Previous(SessionStats s) =>
        History.FirstOrDefault(h => h != s && h.Exe.Equals(s.Exe, StringComparison.OrdinalIgnoreCase) && h.Start < s.Start);

    static List<SessionStats> Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<List<SessionStats>>(File.ReadAllText(FilePath)) ?? new(); }
        catch { }
        return new();
    }

    void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(History, Json)); } catch { }
    }
}

/// <summary>
/// While a game is in front: which background app is using the CPU, and how busy the disks are.
/// Runs on its own thread every 2 s, and only during a session.
/// </summary>
public sealed class CpuSampler
{
    public volatile bool Active;
    public double DiskBusy { get; private set; }
    volatile (string? Name, double Pct, int Pid)[] _top = Array.Empty<(string?, double, int)>();
    readonly Dictionary<int, TimeSpan> _last = new();
    DateTime _lastAt;

    public CpuSampler()
    {
        new Thread(Loop) { IsBackground = true, Name = "CpuSampler", Priority = ThreadPriority.BelowNormal }.Start();
    }

    public (string? Name, double Pct) TopBackground(int gamePid)
    {
        foreach (var t in _top)
            if (t.Pid != gamePid) return (t.Name, t.Pct);
        return (null, 0);
    }

    void Loop()
    {
        PerformanceCounter? idle = null;
        try { idle = new PerformanceCounter("PhysicalDisk", "% Idle Time", "_Total"); idle.NextValue(); } catch { }
        int cores = Environment.ProcessorCount;
        int self = Environment.ProcessId;
        while (true)
        {
            Thread.Sleep(2000);
            if (!Active) { _last.Clear(); _lastAt = default; continue; }
            try
            {
                if (idle != null) DiskBusy = Math.Clamp(100 - idle.NextValue(), 0, 100);
                var now = DateTime.UtcNow;
                double wall = (now - _lastAt).TotalMilliseconds;
                var usage = new List<(string?, double, int)>();
                var seen = new HashSet<int>();
                foreach (var p in Process.GetProcesses())
                {
                    using (p)
                    {
                        if (p.Id is 0 or 4 || p.Id == self) continue;
                        try
                        {
                            var cpu = p.TotalProcessorTime;
                            seen.Add(p.Id);
                            if (_lastAt != default && _last.TryGetValue(p.Id, out var before) && wall > 0)
                            {
                                double pct = (cpu - before).TotalMilliseconds / wall / cores * 100;
                                if (pct >= 1) usage.Add((ProcessNames.Friendly(p.Id), pct, p.Id));
                            }
                            _last[p.Id] = cpu;
                        }
                        catch { }
                    }
                }
                foreach (var gone in _last.Keys.Where(k => !seen.Contains(k)).ToList()) _last.Remove(gone);
                _lastAt = now;
                _top = usage.OrderByDescending(u => u.Item2).Take(3).ToArray();
            }
            catch { }
        }
    }
}
