using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace GameHUD;

/// <summary>One saved set of graphics card settings.</summary>
public sealed class GpuProfile
{
    public string Name { get; set; } = Tr("عادي");
    /// <summary>Power limit, % of the card's default.</summary>
    public int PowerPct { get; set; } = 100;
    public int CoreOffset { get; set; }
    public int MemOffset { get; set; }
    /// <summary>Highest core clock the card may use (MHz); 0 = no cap. A cap also lowers the voltage it runs at.</summary>
    public int MaxClock { get; set; }
    /// <summary>Auto (the card's own), Fixed or Curve.</summary>
    public string FanMode { get; set; } = "Auto";
    public int FanFixed { get; set; } = 60;
    /// <summary>Fan % at 30, 40, 50, 60, 70, 80 and 90 °C.</summary>
    public List<int> Curve { get; set; } = new() { 0, 0, 40, 55, 70, 85, 100 };

    public static readonly int[] CurveTemps = { 30, 40, 50, 60, 70, 80, 90 };

    public bool Overclocks => CoreOffset != 0 || MemOffset != 0;

    // Saved with the settings, so shown through Tr. texts: هادي | عادي | أداء
    public static List<GpuProfile> Defaults() => new()
    {
        new() { Name = "هادي", PowerPct = 80, MaxClock = 0, FanMode = "Curve", Curve = new() { 0, 0, 30, 45, 60, 80, 100 } },
        new() { Name = "عادي" },
        new() { Name = "أداء", PowerPct = 100, CoreOffset = 100, MemOffset = 500, FanMode = "Curve", Curve = new() { 0, 30, 45, 60, 75, 90, 100 } },
    };

    /// <summary>Fan % for a temperature, straight lines between the curve's points.</summary>
    public int FanFor(double temp)
    {
        var t = CurveTemps;
        if (Curve.Count != t.Length) return 60;
        if (temp <= t[0]) return Curve[0];
        if (temp >= t[^1]) return Curve[^1];
        for (int i = 1; i < t.Length; i++)
            if (temp <= t[i])
                return (int)Math.Round(Curve[i - 1] + (Curve[i] - Curve[i - 1]) * (temp - t[i - 1]) / (t[i] - t[i - 1]));
        return Curve[^1];
    }
}

/// <summary>What GameHUD does with one motherboard fan header.</summary>
public sealed class BoardFanConfig
{
    public string Key { get; set; } = "";
    /// <summary>The user's own name for the header ("فان المضخة", "فانات الكيس"…); empty = the board's name.</summary>
    public string Label { get; set; } = "";
    /// <summary>Auto (the board's own curve), Fixed, Curve.</summary>
    public string Mode { get; set; } = "Auto";
    public int Fixed { get; set; } = 50;
    /// <summary>Which temperature drives the curve: CPU or GPU.</summary>
    public string Source { get; set; } = "CPU";
    /// <summary>Never below this (a pump or a radiator fan must not stop).</summary>
    public int Floor { get; set; } = 20;
    public List<int> Curve { get; set; } = new() { 25, 30, 40, 55, 70, 85, 100 };

    public int For(double temp)
    {
        var t = GpuProfile.CurveTemps;
        if (Curve.Count != t.Length) return 70;
        if (temp <= t[0]) return Curve[0];
        if (temp >= t[^1]) return Curve[^1];
        for (int i = 1; i < t.Length; i++)
            if (temp <= t[i])
                return (int)Math.Round(Curve[i - 1] + (Curve[i] - Curve[i - 1]) * (temp - t[i - 1]) / (t[i] - t[i - 1]));
        return Curve[^1];
    }

    public BoardFanConfig Copy() => new() { Key = Key, Label = Label, Mode = Mode, Fixed = Fixed, Source = Source, Floor = Floor, Curve = Curve.ToList() };
}

/// <summary>A snapshot of the card's tuning state, for the panel.</summary>
public sealed record GpuState(uint PowerLimitW, uint PowerDrawW, int CoreOffset, int MemOffset, uint CoreClock, uint MemClock,
    uint Temp, uint[] Fans, bool FansManual);

/// <summary>
/// Power limit, clock offsets, a max-clock cap and fan control for NVIDIA cards, through NVIDIA's own
/// documented management library (nvml.dll, installed with the driver). Changing anything needs admin.
/// None of it outlives a reboot; the fans go back to the card's own control when GameHUD exits.
/// </summary>
public sealed class GpuTuner
{
    IntPtr _dev;
    public bool Available { get; private set; }
    public string? Error { get; private set; }
    public string Name { get; private set; } = "";
    public uint PowerMinW, PowerMaxW, PowerDefaultW;
    public int CoreMin, CoreMax, MemMin, MemMax;
    public uint MaxCoreClock;
    public uint Fans, FanMin = 30, FanMax = 100;
    bool _newOffsets;
    /// <summary>Profile whose fan curve is running (null = the card's own fan control).</summary>
    public GpuProfile? CurveProfile { get; private set; }
    public bool FansOurs { get; private set; }
    /// <summary>The fan guard is told about these fans. Not in tests, and not in the guard itself.</summary>
    public bool Watched = true;
    int _lastFan = -1, _blind;
    DateTime _lastFanSet;

    /// <summary>Written while untested overclocked settings are on; gone once the PC has stayed up a while.</summary>
    public static readonly string PendingFile = Path.Combine(Settings.Dir, "gpu-pending.txt");

    public GpuTuner()
    {
        try { Init(); }
        catch (Exception ex) { Error = Tr("ما قدرت أوصل لتعريف NVIDIA (") + ex.GetType().Name + ")"; }
    }

    void Init()
    {
        if (!File.Exists(Path.Combine(Environment.SystemDirectory, "nvml.dll"))) { Error = Tr("هالميزة لكروت NVIDIA بس"); return; }
        if (Nv.nvmlInit_v2() != 0) { Error = Tr("تعريف NVIDIA ما ردّ"); return; }
        if (Nv.nvmlDeviceGetHandleByIndex_v2(0, out _dev) != 0) { Error = Tr("ما لقيت كرت NVIDIA"); return; }
        var buf = new byte[96];
        if (Nv.nvmlDeviceGetName(_dev, buf, 96) == 0) Name = System.Text.Encoding.ASCII.GetString(buf).TrimEnd('\0');
        if (Nv.nvmlDeviceGetPowerManagementLimitConstraints(_dev, out uint mn, out uint mx) == 0) { PowerMinW = mn / 1000; PowerMaxW = mx / 1000; }
        if (Nv.nvmlDeviceGetPowerManagementDefaultLimit(_dev, out uint def) == 0) PowerDefaultW = def / 1000;
        if (Nv.nvmlDeviceGetMaxClockInfo(_dev, 0, out uint mc) == 0) MaxCoreClock = mc;
        if (Nv.nvmlDeviceGetNumFans(_dev, out uint nf) == 0) Fans = nf;
        if (Nv.nvmlDeviceGetMinMaxFanSpeed(_dev, out uint fmin, out uint fmax) == 0 && fmax > 0) { FanMin = fmin; FanMax = fmax; }

        // Newer drivers: per-performance-state offsets; older ones: the "VF offset" calls.
        var o = Offset(0);
        if (Nv.nvmlDeviceGetClockOffsets(_dev, ref o) == 0)
        {
            _newOffsets = true;
            CoreMin = o.minClockOffsetMHz; CoreMax = o.maxClockOffsetMHz;
            var m = Offset(2);
            if (Nv.nvmlDeviceGetClockOffsets(_dev, ref m) == 0) { MemMin = m.minClockOffsetMHz; MemMax = m.maxClockOffsetMHz; }
        }
        else if (Nv.nvmlDeviceGetGpcClkMinMaxVfOffset(_dev, out int cmin, out int cmax) == 0)
        {
            CoreMin = cmin; CoreMax = cmax;
            if (Nv.nvmlDeviceGetMemClkMinMaxVfOffset(_dev, out int mmin, out int mmax) == 0) { MemMin = mmin; MemMax = mmax; }
        }
        Available = true;
    }

    static Nv.ClockOffset Offset(int type) => new() { version = (uint)Marshal.SizeOf<Nv.ClockOffset>() | (1u << 24), type = type, pstate = 0 };

    public GpuState? Read()
    {
        if (!Available) return null;
        Nv.nvmlDeviceGetPowerManagementLimit(_dev, out uint pl);
        Nv.nvmlDeviceGetPowerUsage(_dev, out uint pw);
        Nv.nvmlDeviceGetClockInfo(_dev, 0, out uint cc);
        Nv.nvmlDeviceGetClockInfo(_dev, 2, out uint mc);
        Nv.nvmlDeviceGetTemperature(_dev, 0, out uint t);
        var fans = new uint[Fans];
        bool manual = false;
        for (uint i = 0; i < Fans; i++)
        {
            Nv.nvmlDeviceGetFanSpeed_v2(_dev, i, out fans[i]);
            if (Nv.nvmlDeviceGetFanControlPolicy_v2(_dev, i, out uint pol) == 0 && pol == 1) manual = true;
        }
        var (co, mo) = Offsets();
        return new GpuState(pl / 1000, pw / 1000, co, mo, cc, mc, t, fans, manual);
    }

    (int core, int mem) Offsets()
    {
        if (_newOffsets)
        {
            var c = Offset(0); var m = Offset(2);
            Nv.nvmlDeviceGetClockOffsets(_dev, ref c);
            Nv.nvmlDeviceGetClockOffsets(_dev, ref m);
            return (c.clockOffsetMHz, m.clockOffsetMHz);
        }
        Nv.nvmlDeviceGetGpcClkVfOffset(_dev, out int co);
        Nv.nvmlDeviceGetMemClkVfOffset(_dev, out int mo);
        return (co, mo);
    }

    static bool _abRunning;
    static DateTime _abChecked;

    /// <summary>Another tuning app (MSI Afterburner and the like) is running; checked at most every 5 s.</summary>
    public static bool AfterburnerRunning()
    {
        if ((DateTime.UtcNow - _abChecked).TotalSeconds < 5) return _abRunning;
        _abChecked = DateTime.UtcNow;
        _abRunning = CheckTuningApps();
        return _abRunning;
    }

    static bool CheckTuningApps()
    {
        foreach (var n in new[] { "MSIAfterburner", "EVGAPrecisionX1", "PrecisionX_x64", "ASUSGPUTweakIII", "GPUTweakII" })
        {
            var p = Process.GetProcessesByName(n);
            bool any = p.Length > 0;
            foreach (var x in p) x.Dispose();
            if (any) return true;
        }
        return false;
    }

    /// <summary>Puts a profile on the card. Returns one line per setting, and whether all of it worked.</summary>
    public (bool ok, string report) Apply(GpuProfile p)
    {
        if (!Available) return (false, Error ?? Tr("مو متاح"));
        var lines = new List<string>();
        bool ok = true;
        void Step(string what, int rc)
        {
            if (rc == 0) lines.Add("✓ " + what);
            else { ok = false; lines.Add($"✗ {what}: {ErrorText(rc)}"); }
        }

        if (PowerDefaultW > 0)
        {
            uint w = (uint)Math.Clamp(PowerDefaultW * p.PowerPct / 100.0, PowerMinW, PowerMaxW);
            Step(Tf($"حد الاستهلاك {w} W"), Nv.nvmlDeviceSetPowerManagementLimit(_dev, w * 1000));
        }

        int core = Math.Clamp(p.CoreOffset, CoreMin, CoreMax), mem = Math.Clamp(p.MemOffset, MemMin, MemMax);
        if (p.Overclocks) MarkPending();
        if (_newOffsets)
        {
            var c = Offset(0); c.clockOffsetMHz = core;
            Step(Tf($"تردد الكرت {Signed(core)} MHz"), Nv.nvmlDeviceSetClockOffsets(_dev, ref c));
            var m = Offset(2); m.clockOffsetMHz = mem;
            Step(Tf($"تردد الذاكرة {Signed(mem)} MHz"), Nv.nvmlDeviceSetClockOffsets(_dev, ref m));
        }
        else
        {
            Step(Tf($"تردد الكرت {Signed(core)} MHz"), Nv.nvmlDeviceSetGpcClkVfOffset(_dev, core));
            Step(Tf($"تردد الذاكرة {Signed(mem)} MHz"), Nv.nvmlDeviceSetMemClkVfOffset(_dev, mem));
        }

        if (p.MaxClock > 0)
            Step(Tf($"أقصى تردد {p.MaxClock} MHz"), Nv.nvmlDeviceSetGpuLockedClocks(_dev, 210, (uint)p.MaxClock));
        else
            Step(Tr("بلا حد للتردد"), Nv.nvmlDeviceResetGpuLockedClocks(_dev));

        string fanLine = SetFans(p);
        lines.Add(fanLine);
        if (fanLine.StartsWith("✗")) ok = false;
        return (ok, string.Join("\n", lines));
    }

    /// <summary>
    /// Is this profile really on the card? A restart (or Fast Startup / some sleeps) puts the card back to
    /// its own settings while our settings file still says the profile is on.
    /// </summary>
    public bool OnCard(GpuProfile p)
    {
        var st = Read();
        if (st == null) return true; // can't tell: don't second-guess
        if (PowerDefaultW > 0)
        {
            uint w = (uint)Math.Clamp(PowerDefaultW * p.PowerPct / 100.0, PowerMinW, PowerMaxW);
            if (Math.Abs((int)st.PowerLimitW - (int)w) > 2) return false;
        }
        if (CoreMax > CoreMin && st.CoreOffset != Math.Clamp(p.CoreOffset, CoreMin, CoreMax)) return false;
        if (MemMax > MemMin && st.MemOffset != Math.Clamp(p.MemOffset, MemMin, MemMax)) return false;
        return true;
    }

    /// <summary>Only the fan part of a profile (when the fans of the profile that's on get changed).</summary>
    public string ApplyFans(GpuProfile p) => Available ? SetFans(p) : Error ?? "";

    string SetFans(GpuProfile p)
    {
        CurveProfile = null;
        _lastFan = -1;
        if (Fans == 0) return Tr("• المراوح: الكرت ما بيسمح بالتحكم فيها");
        switch (p.FanMode)
        {
            case "Fixed":
                int rc = SetAllFans(p.FanFixed, FanGuard.CardFixed);
                return rc == 0 ? Tf($"✓ المراوح ثابتة على {Math.Clamp(p.FanFixed, (int)FanMin, (int)FanMax)}%") : Tr("✗ المراوح: ") + ErrorText(rc);
            case "Curve":
                if (Nv.nvmlDeviceGetTemperature(_dev, 0, out uint t) == 0)
                {
                    int want = p.FanFor(t);
                    int rc2 = want < FanMin && t < 50 ? FansAuto() : SetAllFans(want, FanGuard.CardCurve);
                    if (rc2 != 0) return Tr("✗ المراوح: ") + ErrorText(rc2);
                }
                CurveProfile = p;
                return Tr("✓ المراوح على المنحنى");
            default:
                int r = FansAuto();
                return r == 0 ? Tr("✓ المراوح على التلقائي") : Tr("✗ المراوح: ") + ErrorText(r);
        }
    }

    int SetAllFans(int pct, int how)
    {
        pct = Math.Clamp(pct, (int)FanMin, (int)FanMax);
        if (Watched) FanGuard.Card(how); // first the note that they're ours, then the speed
        int rc = 0;
        for (uint i = 0; i < Fans; i++) { int r = Nv.nvmlDeviceSetFanSpeed_v2(_dev, i, (uint)pct); if (r != 0) rc = r; }
        if (rc == 0) { FansOurs = true; _lastFan = pct; _lastFanSet = DateTime.UtcNow; }
        return rc;
    }

    /// <summary>Gives the fans back to the card (also lets them stop when it's cool).</summary>
    public int FansAuto()
    {
        if (!Available || Fans == 0) return 0;
        int rc = 0;
        for (uint i = 0; i < Fans; i++) { int r = Nv.nvmlDeviceSetDefaultFanSpeed_v2(_dev, i); if (r != 0) rc = r; }
        if (rc == 0) { FansOurs = false; _lastFan = -1; if (Watched) FanGuard.Card(0); }
        return rc;
    }

    /// <summary>Runs the fan curve; called once a second.</summary>
    public void FanTick()
    {
        if (!Available) return;
        var p = CurveProfile;
        // We didn't answer for a while and the guard gave them back: start afresh.
        if (Watched && FanGuard.Card(!FansOurs ? 0 : p != null ? FanGuard.CardCurve : FanGuard.CardFixed) && p != null) { FansOurs = false; _lastFan = -1; }
        if (p == null) return;
        // Another program looks after the card now, or it doesn't tell its temperature: don't leave the fans at the last speed.
        if (AfterburnerRunning()) { if (FansOurs) FansAuto(); return; }
        if (Nv.nvmlDeviceGetTemperature(_dev, 0, out uint t) != 0) { if (++_blind >= 5 && FansOurs) FansAuto(); return; }
        _blind = 0;
        int want = p.FanFor(t);
        // Below the fans' lowest speed and cool: hand back to the card, which can stop them altogether.
        if (want < FanMin && t < (FansOurs ? 46 : 50))
        {
            if (FansOurs) FansAuto();
            return;
        }
        want = Math.Clamp(want, (int)FanMin, (int)FanMax);
        // Speed up at once; slow down only by a clear step and not more than every 4 s (no pumping).
        if (_lastFan < 0 || want > _lastFan || (_lastFan - want >= 3 && (DateTime.UtcNow - _lastFanSet).TotalSeconds >= 4))
            if (want != _lastFan) SetAllFans(want, FanGuard.CardCurve);
    }

    /// <summary>Everything back to how the card ships.</summary>
    public (bool ok, string report) Reset()
    {
        if (!Available) return (false, Error ?? Tr("مو متاح"));
        CurveProfile = null;
        ClearPending();
        var p = new GpuProfile { Name = Tr("الأصلي"), PowerPct = 100 };
        var r = Apply(p);
        return r;
    }

    public static void MarkPending()
    {
        try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(PendingFile, DateTime.Now.ToString("O")); } catch { }
    }

    public static void ClearPending()
    {
        try { File.Delete(PendingFile); } catch { }
    }

    public static string Signed(int v) => v > 0 ? "+" + v : v.ToString();

    public static string ErrorText(int rc) => rc switch
    {
        2 => Tr("قيمة مو مقبولة"),
        3 => Tr("الكرت أو التعريف ما بيدعمها"),
        4 => Tr("بدها صلاحيات أدمن"),
        13 => Tr("الكرت ما ردّ"),
        15 => Tr("الكرت فاصل"),
        _ => Tr("خطأ ") + rc,
    };

    static class Nv
    {
        const string Dll = "nvml.dll";

        [StructLayout(LayoutKind.Sequential)]
        public struct ClockOffset
        {
            public uint version;
            public int type;
            public int pstate;
            public int clockOffsetMHz, minClockOffsetMHz, maxClockOffsetMHz;
        }

        [DllImport(Dll)] public static extern int nvmlInit_v2();
        [DllImport(Dll)] public static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr dev);
        [DllImport(Dll)] public static extern int nvmlDeviceGetName(IntPtr dev, byte[] name, uint len);
        [DllImport(Dll)] public static extern int nvmlDeviceGetPowerManagementLimitConstraints(IntPtr dev, out uint min, out uint max);
        [DllImport(Dll)] public static extern int nvmlDeviceGetPowerManagementDefaultLimit(IntPtr dev, out uint mw);
        [DllImport(Dll)] public static extern int nvmlDeviceGetPowerManagementLimit(IntPtr dev, out uint mw);
        [DllImport(Dll)] public static extern int nvmlDeviceSetPowerManagementLimit(IntPtr dev, uint mw);
        [DllImport(Dll)] public static extern int nvmlDeviceGetPowerUsage(IntPtr dev, out uint mw);
        [DllImport(Dll)] public static extern int nvmlDeviceGetMaxClockInfo(IntPtr dev, int type, out uint mhz);
        [DllImport(Dll)] public static extern int nvmlDeviceGetClockInfo(IntPtr dev, int type, out uint mhz);
        [DllImport(Dll)] public static extern int nvmlDeviceGetTemperature(IntPtr dev, int sensor, out uint c);
        [DllImport(Dll)] public static extern int nvmlDeviceGetNumFans(IntPtr dev, out uint n);
        [DllImport(Dll)] public static extern int nvmlDeviceGetMinMaxFanSpeed(IntPtr dev, out uint min, out uint max);
        [DllImport(Dll)] public static extern int nvmlDeviceGetFanSpeed_v2(IntPtr dev, uint fan, out uint pct);
        [DllImport(Dll)] public static extern int nvmlDeviceGetFanControlPolicy_v2(IntPtr dev, uint fan, out uint policy);
        [DllImport(Dll)] public static extern int nvmlDeviceSetFanSpeed_v2(IntPtr dev, uint fan, uint pct);
        [DllImport(Dll)] public static extern int nvmlDeviceSetDefaultFanSpeed_v2(IntPtr dev, uint fan);
        [DllImport(Dll)] public static extern int nvmlDeviceGetClockOffsets(IntPtr dev, ref ClockOffset o);
        [DllImport(Dll)] public static extern int nvmlDeviceSetClockOffsets(IntPtr dev, ref ClockOffset o);
        [DllImport(Dll)] public static extern int nvmlDeviceGetGpcClkMinMaxVfOffset(IntPtr dev, out int min, out int max);
        [DllImport(Dll)] public static extern int nvmlDeviceGetMemClkMinMaxVfOffset(IntPtr dev, out int min, out int max);
        [DllImport(Dll)] public static extern int nvmlDeviceGetGpcClkVfOffset(IntPtr dev, out int off);
        [DllImport(Dll)] public static extern int nvmlDeviceGetMemClkVfOffset(IntPtr dev, out int off);
        [DllImport(Dll)] public static extern int nvmlDeviceSetGpcClkVfOffset(IntPtr dev, int off);
        [DllImport(Dll)] public static extern int nvmlDeviceSetMemClkVfOffset(IntPtr dev, int off);
        [DllImport(Dll)] public static extern int nvmlDeviceSetGpuLockedClocks(IntPtr dev, uint min, uint max);
        [DllImport(Dll)] public static extern int nvmlDeviceResetGpuLockedClocks(IntPtr dev);
    }
}
