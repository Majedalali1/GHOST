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
    volatile List<BoardFan> _boardFans = new();
    volatile List<BoardFanConfig>? _fanConfigs;
    volatile bool _fansOn;
    readonly Dictionary<string, (float Value, DateTime At)> _fanSet = new();
    readonly object _fanLock = new();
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
    /// <summary>Set when a header refused our value (no driver, no admin…).</summary>
    public string? FanError { get; private set; }
    volatile HwSnapshot _latest = new();
    volatile bool _stop;
    readonly Thread _thread;

    public HwSnapshot Latest => _latest;
    public bool Ready { get; private set; }
    public bool PawnIoInstalled { get; private set; } = true;

    public HardwareService()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "HW", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    void Loop()
    {
        try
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
            Ready = true;
        }
        catch { Ready = true; }

        while (!_stop)
        {
            try { _latest = Read(); } catch { }
            try { ReadBoard(); DriveBoardFans(_latest); } catch { }
            Thread.Sleep(1000);
        }
        try { lock (_fanLock) ReleaseFans(); } catch { }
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
                    ours = _fanSet.ContainsKey(key);
                    if (rpm?.Value > PumpRpm || IsPumpName(ctl.Name)) _pumps.Add(key);
                    pump = _pumps.Contains(key);
                }
                list.Add(new BoardFan(key, ctl.Name, rpm?.Value, ctl.Value, ctl.Control != null, ours, pump));
            }
        }
        _boardFans = list;
    }

    void DriveBoardFans(HwSnapshot s)
    {
        if (_sio.Count == 0) return;
        lock (_fanLock)
        {
            var plan = _fansOn ? _fanConfigs : null;
            var now = DateTime.Now;
            foreach (var ctl in _sio.SelectMany(h => h.Sensors).Where(x => x.SensorType == SensorType.Control && x.Control != null))
            {
                string key = ctl.Identifier.ToString();
                var cfg = plan?.FirstOrDefault(c => c.Key == key);
                bool ident = _identKey == key && now < _identUntil;
                if (!ident && (cfg == null || cfg.Mode == "Auto"))
                {
                    if (_fanSet.Remove(key)) try { ctl.Control!.SetDefault(); } catch { }
                    continue;
                }
                float target;
                if (ident) target = 100;
                else
                {
                    float? temp = cfg!.Source == "GPU" ? s.GpuTemp : s.CpuTemp;
                    target = cfg.Mode == "Fixed" ? cfg.Fixed : cfg.For(temp ?? 80); // no reading: assume warm, never starve a cooler
                    // Hot is hot, whatever the user picked.
                    if ((s.CpuTemp ?? 0) >= 90 || (s.GpuTemp ?? 0) >= 85) target = 100;
                    target = Math.Clamp(target, Math.Max(cfg.Floor, _pumps.Contains(key) ? PumpFloor : 0), 100);
                }

                // Speed up at once; slow down in small steps so the fans don't keep surging.
                if (_fanSet.TryGetValue(key, out var last))
                {
                    if (Math.Abs(target - last.Value) < 1) continue;
                    if (target < last.Value && (last.Value - target < 3 || now - last.At < TimeSpan.FromSeconds(4))) continue;
                }
                try
                {
                    ctl.Control!.SetSoftware(target);
                    _fanSet[key] = (target, now);
                    FanError = null;
                }
                catch (Exception ex) { FanError = ex.Message; }
            }
        }
    }

    static bool IsPumpName(string n) => n.Contains("PUMP", StringComparison.OrdinalIgnoreCase) || n.Contains("AIO", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every header we touched back to the board's own control.</summary>
    void ReleaseFans()
    {
        foreach (var ctl in _sio.SelectMany(h => h.Sensors).Where(x => x.SensorType == SensorType.Control && x.Control != null))
            if (_fanSet.Remove(ctl.Identifier.ToString()))
                try { ctl.Control!.SetDefault(); } catch { }
    }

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
        if (_cpu != null)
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
        if (_gpu != null)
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
        _thread.Join(2000);
        try { _computer?.Close(); } catch { }
    }
}
