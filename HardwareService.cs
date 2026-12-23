using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;

namespace GameHUD;

public sealed class HwSnapshot
{
    public string CpuName = "CPU", GpuName = "GPU";
    public float? CpuTemp, CpuLoad, CpuMaxCore, CpuPower, CpuClock;
    public float? GpuTemp, GpuHotspot, GpuLoad, GpuPower, GpuClock, GpuMemClock, VramUsedMB, VramTotalMB, GpuFanRpm, GpuFanPct;
    public double RamUsedGB, RamTotalGB;
    public int RamLoad;
}

/// <summary>A fan header on the motherboard (Super I/O chip): speed, how hard it's driven, and whether we can set it.</summary>
public sealed record BoardFan(string Key, string Name, float? Rpm, float? Pct, bool Controllable, bool Ours, bool Pump);

/// <summary>Reads CPU/GPU sensors via LibreHardwareMonitor on a background thread (1 Hz), and drives the motherboard's fan headers.</summary>
public sealed class HardwareService : IDisposable
{
    Computer? _computer;
    IHardware? _cpu, _gpu, _board;
    readonly List<IHardware> _sio = new();
    /// <summary>The headers we can drive and, whatever happens, put back. Held: per header of that chip, is it ours at the moment?</summary>
    readonly List<(ISensor Ctl, object Chip, bool[] Held)> _headers = new();
    readonly Func<(IReadOnlyList<IHardware> Board, Func<HwSnapshot> Read)>? _test;
    volatile List<BoardFan> _boardFans = new();
    volatile List<BoardFanConfig>? _fanConfigs;
    volatile bool _fansOn;
    readonly Dictionary<string, (float Value, DateTime At)> _fanSet = new();
    readonly object _fanLock = new();
    /// <summary>Which headers were ours when it was last written down how the board had them.</summary>
    string _kept = "";
    (float Value, long At) _cpuSeen, _gpuSeen;
    /// <summary>Headers seen spinning faster than any fan does: a water pump (AIO), never slowed down much.</summary>
    readonly HashSet<string> _pumps = new();
    volatile string? _identKey;
    DateTime _identUntil;
    public const int PumpRpm = 2500, PumpFloor = 60;

    /// <summary>Runs one header at 100% for a few seconds so you can tell which fan it is.</summary>
    public void Identify(string key, int seconds = 5) { lock (_fanLock) { _identKey = key; _identUntil = DateTime.Now.AddSeconds(seconds); } }

    public IReadOnlyList<BoardFan> BoardFans => _boardFans;
    public string? BoardName { get; private set; }
    public string? SuperIoName { get; private set; }
    /// <summary>Why the fans aren't doing what was asked, ready to show.</summary>
    public string? FanError { get; private set; }
    volatile HwSnapshot _latest = new();
    volatile bool _stop;
    readonly Thread _thread;

    public HwSnapshot Latest => _latest;
    public bool Ready { get; private set; }
    public bool PawnIoInstalled { get; private set; } = true;

    public HardwareService(Func<(IReadOnlyList<IHardware> Board, Func<HwSnapshot> Read)>? test = null)
    {
        _test = test;
        _thread = new Thread(Loop) { IsBackground = true, Name = "HW", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    void Loop()
    {
        var read = Read;
        try
        {
            if (_test != null) { var made = _test(); _sio.AddRange(made.Board); read = made.Read; }
            else Open();
            foreach (var h in _sio)
                if (FanMemory.Chip(h) is { } chip && FanMemory.Knows(chip))
                    foreach (var ctl in h.Sensors.Where(x => x.SensorType == SensorType.Control && x.Control != null))
                        if (ctl.Index < FanMemory.Held(chip).Length) _headers.Add((ctl, chip, FanMemory.Held(chip)));
            FanGuard.BoardLeft(_sio);
        }
        catch (Exception ex) { App.Note(ex); }
        Ready = true;

        while (!_stop)
        {
            HwSnapshot? now = null;
            try { _latest = now = read(); } catch { }
            float? cpu = Fresh(ref _cpuSeen, now?.CpuTemp), gpu = Fresh(ref _gpuSeen, now?.GpuTemp);
            try { ReadBoard(); } catch { }
            try { DriveBoardFans(cpu, gpu); } catch (Exception ex) { FanError = Tr("⚠ البورد رفضت القيمة: ") + ex.Message; }
            Thread.Sleep(1000);
        }
        try { lock (_fanLock) { ReleaseFans(); FanGuard.Keep(_sio); } } catch (Exception ex) { App.Note(ex); }
    }

    /// <summary>A temperature that can't be read any more counts for 5 seconds, then as unknown: a curve must not go on with an old one.</summary>
    static float? Fresh(ref (float Value, long At) seen, float? now)
    {
        long t = Environment.TickCount64;
        if (now is { } v) seen = (v, t);
        return seen.At != 0 && t - seen.At < 5000 ? seen.Value : null;
    }

    void Open()
    {
        try { PawnIoInstalled = LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled; } catch { }
        _computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true };
        _computer.Open();
        _board = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Motherboard);
        if (_board != null)
        {
            BoardName = _board.Name;
            _sio.AddRange(_board.SubHardware.Where(h => h.HardwareType == HardwareType.SuperIO));
            SuperIoName = _sio.FirstOrDefault()?.Name;
        }
        _cpu = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        _gpu = _computer.Hardware
            .Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            .OrderByDescending(GpuScore)
            .FirstOrDefault();
    }

    // ---------- motherboard fans ----------

    /// <summary>What GameHUD should do with each header (null or master switch off = leave them all to the board).</summary>
    public void SetFanPlan(bool on, List<BoardFanConfig>? configs)
    {
        _fanConfigs = configs?.Select(c => c.Copy()).ToList();
        _fansOn = on;
    }

    void ReadBoard()
    {
        if (_sio.Count == 0) return;
        var list = new List<BoardFan>();
        foreach (var h in _sio)
        {
            h.Update();
            foreach (var ctl in h.Sensors.Where(x => x.SensorType == SensorType.Control))
            {
                var rpm = h.Sensors.FirstOrDefault(x => x.SensorType == SensorType.Fan && x.Index == ctl.Index);
                string key = ctl.Identifier.ToString();
                bool ours, pump;
                lock (_fanLock)
                {
                    ours = _headers.Any(x => x.Ctl == ctl && x.Held[ctl.Index]);
                    if (rpm?.Value > PumpRpm || IsPumpName(ctl.Name)) _pumps.Add(key);
                    pump = _pumps.Contains(key);
                }
                list.Add(new BoardFan(key, ctl.Name, rpm?.Value, ctl.Value, _headers.Any(x => x.Ctl == ctl), ours, pump));
            }
        }
        _boardFans = list;
    }

    void DriveBoardFans(float? cpu, float? gpu)
    {
        if (_headers.Count == 0) return;
        lock (_fanLock)
        {
            // We didn't answer for a while and the guard gave the fans back: from our side too, then take them again.
            if (FanGuard.Board(_headers.Any(Ours))) { ReleaseFans(); _kept = ""; }

            var plan = _fansOn ? _fanConfigs : null;
            var now = DateTime.Now;
            bool Ident(string key) => _identKey == key && now < _identUntil;
            BoardFanConfig? Set(string key) => plan?.FirstOrDefault(c => c.Key == key && c.Mode != "Auto");

            bool drive = true;
            if (!_headers.Any(x => Ident(Key(x)) || Set(Key(x)) != null)) FanError = null;
            else if (!FanGuard.Ready())
            {
                // Nothing is taken before the guard stands ready, and without one everything stays with the board.
                if (_identKey != null && now < _identUntil) _identUntil = _identUntil.AddSeconds(1);
                if (FanGuard.Missing) { _identKey = null; FanError = Tr("⚠ الحارس يلي بيرجّع المراوح للبيوس إذا وقع البرنامج ما اشتغل، فتركت المراوح للبورد."); }
                drive = !FanGuard.Missing && _headers.Any(Ours);
            }
            foreach (var x in _headers)
            {
                var ctl = x.Ctl;
                string key = Key(x);
                var cfg = Set(key);
                bool ident = Ident(key);
                if (!drive || !ident && cfg == null)
                {
                    if (Ours(x)) Release(x);
                    continue;
                }
                float target;
                if (ident) target = 100;
                else
                {
                    target = cfg!.Mode == "Fixed" ? cfg.Fixed : cfg.For((cfg.Source == "GPU" ? gpu : cpu) ?? 80); // no reading: assume warm, never starve a cooler
                    // Hot is hot, whatever the user picked.
                    if ((cpu ?? 0) >= 90 || (gpu ?? 0) >= 85) target = 100;
                    target = Math.Clamp(target, Math.Max(cfg.Floor, _pumps.Contains(key) ? PumpFloor : 0), 100);
                }

                // Speed up at once; slow down in small steps so the fans don't keep surging.
                if (Ours(x) && _fanSet.TryGetValue(key, out var last))
                {
                    // The board says something else for a while now: it slept and started over, or it was busy when we asked.
                    bool lost = now - last.At > TimeSpan.FromSeconds(10) && ctl.Value is { } on && Math.Abs(on - last.Value) > 5;
                    if (!lost && Math.Abs(target - last.Value) < 1) continue;
                    if (!lost && target < last.Value && (last.Value - target < 3 || now - last.At < TimeSpan.FromSeconds(4))) continue;
                }
                try
                {
                    FanMemory.Send(ctl.Control!, target);
                    if (!Ours(x)) continue; // the board was busy: again in a second
                    _fanSet[key] = (target, now);
                    FanError = null;
                }
                catch (Exception ex) { FanError = Tr("⚠ البورد رفضت القيمة: ") + ex.Message; }
            }
            string held = string.Concat(_headers.Select(x => Ours(x) ? '1' : '0'));
            if (held != _kept) { FanGuard.Keep(_sio); _kept = held; }
        }
    }

    static bool Ours((ISensor Ctl, object Chip, bool[] Held) x) => x.Held[x.Ctl.Index];
    static string Key((ISensor Ctl, object Chip, bool[] Held) x) => x.Ctl.Identifier.ToString();

    static bool IsPumpName(string n) => n.Contains("PUMP", StringComparison.OrdinalIgnoreCase) || n.Contains("AIO", StringComparison.OrdinalIgnoreCase);

    /// <summary>One header back to the board's own control. If the board is too busy it stays ours, and it's tried again.</summary>
    void Release((ISensor Ctl, object Chip, bool[] Held) x)
    {
        if (!FanMemory.GiveBack(x.Chip, x.Ctl.Index)) return;
        _fanSet.Remove(Key(x));
        x.Ctl.Control!.SetDefault();
    }

    void ReleaseFans() { foreach (var x in _headers) if (Ours(x)) Release(x); }

    // Prefer the discrete card over the CPU's integrated graphics.
    static int GpuScore(IHardware h)
    {
        bool integrated = Regex.IsMatch(h.Name, @"Radeon\(TM\) Graphics|Radeon Graphics|UHD Graphics|Iris|Intel\(R\) Graphics", RegexOptions.IgnoreCase);
        int score = h.HardwareType switch { HardwareType.GpuNvidia => 30, HardwareType.GpuAmd => 20, _ => 10 };
        return integrated ? score - 25 : score;
    }

    HwSnapshot Read()
    {
        var s = new HwSnapshot();
        // Each on its own: a graphics driver that is starting over must not leave us with an old processor temperature.
        if (_cpu != null) try
        {
            _cpu.Update();
            s.CpuName = ShortCpu(_cpu.Name);
            s.CpuTemp = Val(_cpu, SensorType.Temperature, "Core (Tctl/Tdie)", "CPU Package", "Core (Tctl)", "Package", "Core Max", "Core Average")
                        ?? First(_cpu, SensorType.Temperature);
            s.CpuLoad = Val(_cpu, SensorType.Load, "CPU Total");
            s.CpuMaxCore = Val(_cpu, SensorType.Load, "CPU Core Max")
                           ?? _cpu.Sensors.Where(x => x.SensorType == SensorType.Load && x.Name.StartsWith("CPU Core #") && x.Value.HasValue)
                                          .Select(x => x.Value).DefaultIfEmpty(null).Max();
            s.CpuPower = Val(_cpu, SensorType.Power, "Package", "CPU Package");
            var clocks = _cpu.Sensors
                .Where(x => x.SensorType == SensorType.Clock && x.Name.StartsWith("Core #") && x.Value is > 0)
                .Select(x => x.Value!.Value).ToList();
            if (clocks.Count > 0) s.CpuClock = clocks.Average();
        }
        catch (Exception) { }
        if (_gpu != null) try
        {
            _gpu.Update();
            s.GpuName = ShortGpu(_gpu.Name);
            s.GpuTemp = Val(_gpu, SensorType.Temperature, "GPU Core") ?? First(_gpu, SensorType.Temperature);
            s.GpuHotspot = Val(_gpu, SensorType.Temperature, "GPU Hot Spot");
            s.GpuLoad = Val(_gpu, SensorType.Load, "GPU Core", "D3D 3D");
            s.GpuPower = Val(_gpu, SensorType.Power, "GPU Package", "GPU Power", "GPU Core") ?? First(_gpu, SensorType.Power);
            s.GpuClock = Val(_gpu, SensorType.Clock, "GPU Core");
            s.GpuMemClock = Val(_gpu, SensorType.Clock, "GPU Memory");
            s.VramUsedMB = Val(_gpu, SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used");
            s.VramTotalMB = Val(_gpu, SensorType.SmallData, "GPU Memory Total", "D3D Dedicated Memory Total");
            s.GpuFanRpm = First(_gpu, SensorType.Fan);
            s.GpuFanPct = First(_gpu, SensorType.Control);
        }
        catch (Exception) { }

        // Without the PawnIO driver some CPU sensors read 0 instead of being missing.
        if (s.CpuTemp <= 0) s.CpuTemp = null;
        if (s.CpuPower <= 0) s.CpuPower = null;

        var m = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (Native.GlobalMemoryStatusEx(ref m))
        {
            s.RamTotalGB = m.ullTotalPhys / 1073741824.0;
            s.RamUsedGB = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
            s.RamLoad = (int)m.dwMemoryLoad;
        }
        return s;
    }

    static float? Val(IHardware h, SensorType type, params string[] names)
    {
        foreach (var n in names)
        {
            var sensor = h.Sensors.FirstOrDefault(x => x.SensorType == type && x.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (sensor?.Value is float v && !float.IsNaN(v)) return v;
        }
        return null;
    }

    static float? First(IHardware h, SensorType type) =>
        h.Sensors.FirstOrDefault(x => x.SensorType == type && x.Value is float v && !float.IsNaN(v))?.Value;

    public static string ShortCpu(string name)
    {
        name = Regex.Replace(name, @"\(R\)|\(TM\)|CPU|Processor|\d+-Core|@.*$", "", RegexOptions.IgnoreCase);
        name = Regex.Replace(name, @"^(AMD|Intel)\s+", "", RegexOptions.IgnoreCase);
        name = Regex.Replace(name, @"^Core\s+(?=i\d|Ultra)", "", RegexOptions.IgnoreCase);
        return Regex.Replace(name, @"\s+", " ").Trim();
    }

    public static string ShortGpu(string name)
    {
        name = Regex.Replace(name, @"^(NVIDIA\s+)?(GeForce\s+)?", "", RegexOptions.IgnoreCase);
        name = Regex.Replace(name, @"^AMD\s+Radeon\s+", "", RegexOptions.IgnoreCase);
        name = Regex.Replace(name, @"^Intel\(R\)\s+", "", RegexOptions.IgnoreCase);
        return Regex.Replace(name, @"\s+", " ").Trim();
    }

    public void Dispose()
    {
        _stop = true;
        // Not answering any more? Then the guard gives the fans back as soon as we're gone.
        if (_thread.Join(4000)) try { _computer?.Close(); } catch { }
    }
}
