using System.IO;
using System.Text.Json;

namespace GameHUD;

public sealed class LabRun
{
    public double AvgFps { get; set; }
    public double Low1 { get; set; }
    public int Stutters { get; set; }
    public double GpuLoad { get; set; }
    public double CpuLoad { get; set; }
    public double Seconds { get; set; }
}

public sealed class LabResult
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Game { get; set; } = "";
    /// <summary>What the player changed between A and B (they name it afterwards).</summary>
    public string Label { get; set; } = "";
    public DateTime At { get; set; }
    public LabRun A { get; set; } = new();
    public LabRun B { get; set; } = new();

    public double FpsDelta => B.AvgFps - A.AvgFps;
    public double FpsPct => A.AvgFps > 0 ? FpsDelta / A.AvgFps * 100 : 0;
    public double LowDelta => B.Low1 - A.Low1;

    /// <summary>Under ~3% is within what two runs of the same scene differ by anyway.</summary>
    public string Verdict =>
        Math.Abs(FpsPct) < 3 ? Tr("ما في فرق يُذكر بالفريمات")
        : FpsDelta > 0 ? $"+{FpsDelta:0} FPS (+{FpsPct:0}%)"
        : $"{FpsDelta:0} FPS ({FpsPct:0}%)";
}

/// <summary>
/// A/B test of one game setting: play ~60 s (A), change one setting, play ~60 s again (B), compare.
/// Only seconds with the game in front count, so alt-tabbing to change a setting doesn't spoil a run.
/// </summary>
public sealed class SettingsLab
{
    public enum Phase { Idle, RecordingA, WaitingForB, RecordingB }

    public const int RunSeconds = 60;
    static readonly string FilePath = Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "lab.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public Phase State { get; private set; }
    public List<LabResult> History { get; } = Load();
    public string Game { get; private set; } = "";

    int _pid;
    LabRun _a = new();
    double _seconds, _lastFrameAt, _gpuSum, _cpuSum;
    readonly List<double> _frames = new();
    readonly Queue<double> _recent = new();
    int _stutters;
    DateTime _waitingSince;

    public double Remaining => Math.Max(0, RunSeconds - _seconds);

    /// <summary>The hotkey / button: start A, start B, or cancel the run in progress. Returns a status line.</summary>
    public string Toggle(int gamePid, string game)
    {
        switch (State)
        {
            case Phase.Idle:
                if (gamePid == 0) return Tr("🧪 افتح اللعبة أول، وبعدين اضغط Ctrl+Shift+B");
                _pid = gamePid;
                Game = game;
                Begin(Phase.RecordingA);
                return Tf($"🧪 تجربة A بلّشت — العب عادي {RunSeconds} ثانية");
            case Phase.WaitingForB:
                if (gamePid != _pid) { State = Phase.Idle; return Tr("🧪 اللعبة تغيّرت، بلّش من جديد"); }
                Begin(Phase.RecordingB);
                return Tf($"🧪 تجربة B بلّشت — العب نفس المكان {RunSeconds} ثانية");
            default:
                State = Phase.Idle;
                return Tr("🧪 لغيت التجربة");
        }
    }

    void Begin(Phase phase)
    {
        State = phase;
        _seconds = _gpuSum = _cpuSum = 0;
        _frames.Clear();
        _recent.Clear();
        _stutters = 0;
        _lastFrameAt = EtwService.Now;
    }

    /// <summary>Call every second. Returns (line to keep on the HUD while testing, finished result).</summary>
    public (string? Status, LabResult? Done) Update(int gamePid, bool gameInFront, HwSnapshot hw, EtwService etw)
    {
        if (State == Phase.Idle) return (null, null);
        if (gamePid != _pid) { State = Phase.Idle; return (Tr("🧪 سكّرت اللعبة، التجربة انلغت"), null); }

        if (State == Phase.WaitingForB)
        {
            if ((DateTime.UtcNow - _waitingSince).TotalMinutes > 15) { State = Phase.Idle; return (null, null); }
            return (Tr("🧪 غيّر إعداد واحد باللعبة، وبعدين اضغط Ctrl+Shift+B لتجربة B"), null);
        }

        if (!gameInFront) { _lastFrameAt = EtwService.Now; return (Tf($"🧪 التجربة واقفة لترجع عاللعبة ({Remaining:0} ث)"), null); }

        foreach (var (at, ms) in etw.FramesSince(_pid, _lastFrameAt))
        {
            _lastFrameAt = at;
            if (ms > 1000) continue;
            _frames.Add(ms);
            double normal = Median();
            _recent.Enqueue(ms);
            if (_recent.Count > 120) _recent.Dequeue();
            if (_recent.Count >= 30 && ms >= 45 && ms > normal * 2.5 && ms > normal + 25) _stutters++;
        }
        _seconds++;
        _gpuSum += hw.GpuLoad ?? 0;
        _cpuSum += hw.CpuLoad ?? 0;

        string label = State == Phase.RecordingA ? "A" : "B";
        if (_seconds < RunSeconds) return (Tf($"🧪 تجربة {label}: باقي {Remaining:0} ثانية"), null);

        var run = Summarize();
        if (State == Phase.RecordingA)
        {
            _a = run;
            State = Phase.WaitingForB;
            _waitingSince = DateTime.UtcNow;
            return (Tf($"🧪 خلصت A ({run.AvgFps:0} FPS). غيّر إعداد واحد واضغط Ctrl+Shift+B"), null);
        }

        State = Phase.Idle;
        var result = new LabResult { Game = Game, At = DateTime.Now, A = _a, B = run, Label = Tf($"تجربة {History.Count(h => h.Game == Game) + 1}") };
        History.Insert(0, result);
        Save();
        return (Tf($"🧪 النتيجة: {result.Verdict} · 1% low {(result.LowDelta >= 0 ? "+" : "")}{result.LowDelta:0}"), result);
    }

    LabRun Summarize()
    {
        var run = new LabRun { Seconds = _seconds, Stutters = _stutters, GpuLoad = _gpuSum / Math.Max(1, _seconds), CpuLoad = _cpuSum / Math.Max(1, _seconds) };
        if (_frames.Count > 0)
        {
            run.AvgFps = _frames.Count / (_frames.Sum() / 1000.0);
            var sorted = _frames.OrderBy(x => x).ToList();
            double p99 = sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.99))];
            run.Low1 = Math.Min(run.AvgFps, 1000.0 / p99);
        }
        return run;
    }

    double Median()
    {
        if (_recent.Count == 0) return 0;
        var a = _recent.ToArray();
        Array.Sort(a);
        return a[a.Length / 2];
    }

    public void Rename(LabResult r, string label) { r.Label = label; Save(); }
    public void Delete(LabResult r) { History.Remove(r); Save(); }

    static List<LabResult> Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<List<LabResult>>(File.ReadAllText(FilePath)) ?? new(); }
        catch { }
        return new();
    }

    void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(History, Json)); } catch { }
    }
}
