using LibreHardwareMonitor.Hardware;

namespace GameHUD;

/// <summary>Long-term views built from the saved sessions: hardware health, upgrade advice, weekly summary.</summary>
public static class Insights
{
    // ---------- Health: is the PC running hotter than it used to? ----------

    public sealed record Trend(double? Recent, double? Baseline, int RecentSessions)
    {
        public double? Delta => Recent is double r && Baseline is double b ? r - b : null;
    }

    static double? WeightedAvg(IEnumerable<SessionStats> list, Func<SessionStats, double?> value)
    {
        double sum = 0, w = 0;
        foreach (var s in list)
            if (value(s) is double v) { sum += v * s.Minutes; w += s.Minutes; }
        return w > 0 ? sum / w : null;
    }

    /// <summary>Last 14 days vs the 2–3 months before, for sessions with comparable load.</summary>
    public static Trend TempTrend(List<SessionStats> history, Func<SessionStats, double?> temp)
    {
        var now = DateTime.Now;
        var recent = history.Where(s => s.Start > now.AddDays(-14) && temp(s) != null).ToList();
        var baseline = history.Where(s => s.Start <= now.AddDays(-14) && s.Start > now.AddDays(-100) && temp(s) != null).ToList();
        return new Trend(WeightedAvg(recent, temp), baseline.Count >= 2 ? WeightedAvg(baseline, temp) : null, recent.Count);
    }

    /// <summary>Weekly averages (oldest → newest) for the little chart.</summary>
    public static List<double?> WeeklySeries(List<SessionStats> history, Func<SessionStats, double?> temp, int weeks = 8)
    {
        var start = DateTime.Today.AddDays(-7 * weeks);
        return Enumerable.Range(0, weeks).Select(i =>
        {
            var from = start.AddDays(7 * i);
            return WeightedAvg(history.Where(s => s.Start >= from && s.Start < from.AddDays(7)), temp);
        }).ToList();
    }

    public sealed record Disk(string Name, double? LifePct, double? TempC, double? WrittenTB);

    /// <summary>SSD/HDD health from SMART (needs admin). Slow-ish, so call it off the UI thread.</summary>
    public static List<Disk> ReadDisks()
    {
        var list = new List<Disk>();
        var c = new Computer { IsStorageEnabled = true };
        try
        {
            c.Open();
            foreach (var hw in c.Hardware.Where(h => h.HardwareType == HardwareType.Storage))
            {
                hw.Update();
                float? Find(SensorType t, params string[] names) =>
                    hw.Sensors.FirstOrDefault(x => x.SensorType == t && names.Any(n => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))?.Value;
                double? life = Find(SensorType.Level, "Remaining Life") is float rl ? rl
                             : Find(SensorType.Level, "Percentage Used") is float used ? 100 - used : null;
                double? temp = Find(SensorType.Temperature, "Temperature", "Composite Temperature")
                               ?? hw.Sensors.FirstOrDefault(x => x.SensorType == SensorType.Temperature)?.Value;
                double? written = Find(SensorType.Data, "Data Written", "Total Bytes Written", "Host Writes") is float gb ? gb / 1024.0 : null;
                list.Add(new Disk(hw.Name, life, temp, written));
            }
        }
        catch { }
        finally { try { c.Close(); } catch { } }
        return list;
    }

    // ---------- Upgrade advisor ----------

    public sealed record Advice(string Headline, string Detail, double GpuPct, double CpuPct, double CappedPct, double Minutes, List<string> Extras);

    public static Advice? Upgrade(List<SessionStats> history)
    {
        var list = history.Where(s => s.Start > DateTime.Now.AddDays(-60) && s.GpuBoundPct + s.CpuBoundPct + s.CappedPct > 0).ToList();
        double minutes = list.Sum(s => s.Minutes);
        if (minutes < 20) return null;
        double gpu = WeightedAvg(list, s => s.GpuBoundPct) ?? 0;
        double cpu = WeightedAvg(list, s => s.CpuBoundPct) ?? 0;
        double capped = WeightedAvg(list, s => s.CappedPct) ?? 0;
        int hz = list.Select(s => s.RefreshHz).Where(h => h > 0).DefaultIfEmpty(0).Max();

        (string head, string detail) =
            capped >= 50 ? (Tr("جهازك أسرع من شاشتك"),
                Tf($"أغلب الوقت الفريمات واصلة لحد الشاشة ({hz}Hz). ترقية الكرت أو المعالج ما رح تحس فيها، إلا إذا جبت شاشة بـHz أعلى."))
            : gpu >= cpu + 15 && gpu >= 35 ? (Tr("كرت الشاشة هو اللي حادد أداءك"),
                Tf($"بـ{gpu:0}% من وقت اللعب الكرت كان شغّال عالآخر. إذا بدك ترقّي، الكرت بيعطيك أكبر فرق؛ المعالج عندك لسا عنده مجال."))
            : cpu >= gpu + 15 && cpu >= 35 ? (Tr("المعالج (أو اللعبة نفسها) هو اللي حادد"),
                Tf($"بـ{cpu:0}% من الوقت الكرت كان مرتاح والفريمات تحت حد الشاشة. كرت أقوى ما رح يفرق كتير؛ معالج أسرع أو رام أسرع بيفرقوا أكتر."))
            : (Tr("جهازك متوازن"),
                Tr("الكرت والمعالج قريبين من بعض، وما في قطعة وحدة عم تحدّ بشكل واضح. أي ترقية رح تعطي فرق متوسط."));

        var extras = new List<string>();
        int vramFull = list.Count(s => s.VramPeakPct >= 95);
        if (vramFull > 0) extras.Add(Tf($"ذاكرة الكرت تعبّت بـ{vramFull} جلسات — بالألعاب التقيلة كرت بذاكرة أكبر بيفيد، أو نزّل جودة الـTextures."));
        int ramFull = list.Count(s => s.RamPeakPct >= 90);
        if (ramFull > 0) extras.Add(Tf($"الرام وصلت فوق 90% بـ{ramFull} جلسات — زيادة الرام أو سكّر البرامج قبل اللعب."));
        return new Advice(head, detail, gpu, cpu, capped, minutes, extras);
    }

    // ---------- Weekly summary ----------

    public sealed record Week(double Minutes, int Sessions, string? TopGame, double TopGameMinutes, double? AvgFps,
                              int Stutters, float MaxGpuTemp, float MaxCpuTemp, int PingSpikes, double PrevMinutes);

    public static Week? LastWeek(List<SessionStats> history)
    {
        var from = DateTime.Now.AddDays(-7);
        var list = history.Where(s => s.Start > from).ToList();
        if (list.Count == 0) return null;
        var top = list.GroupBy(s => s.Game).Select(g => (Game: g.Key, Min: g.Sum(s => s.Minutes))).OrderByDescending(g => g.Min).First();
        double prev = history.Where(s => s.Start > from.AddDays(-7) && s.Start <= from).Sum(s => s.Minutes);
        return new Week(list.Sum(s => s.Minutes), list.Count, top.Game, top.Min, WeightedAvg(list, s => s.AvgFps),
                        list.Sum(s => s.Stutters), list.Max(s => s.MaxGpuTemp), list.Max(s => s.MaxCpuTemp), list.Sum(s => s.PingSpikes), prev);
    }

    public static string Hours(double minutes) =>
        minutes >= 60 ? Tf($"{(int)(minutes / 60)} ساعة{(minutes % 60 >= 1 ? Tf($" و{(int)(minutes % 60)} دقيقة") : "")}") : Tf($"{minutes:0} دقيقة");
}
