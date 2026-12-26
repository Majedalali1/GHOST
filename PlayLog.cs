using System.IO;
using System.Text.Json;

namespace GameHUD;

/// <summary>
/// Every stretch of play (game name + start/end), kept forever in playtime.json, for
/// "hours played in the last hour / today / week / month / year / since install".
/// Unlike sessions.json (detailed, capped, short sessions skipped) this counts every minute.
/// </summary>
public sealed class PlayLog
{
    public sealed class Entry
    {
        public string G { get; set; } = "";
        public DateTime S { get; set; }
        public DateTime E { get; set; }
    }

    public sealed record Bucket(string Label, double Minutes, string? TopGame);
    public sealed record Summary(Bucket[] Buckets, DateTime Since, double SessionMinutes, bool SessionLive, string? SessionGame);

    static readonly string FilePath = Path.Combine(Settings.Dir, "playtime.json");
    readonly object _lock = new();
    readonly List<Entry> _entries;
    Entry? _open;
    int _openPid;
    DateTime _lastSave;
    Summary? _cache;
    DateTime _cacheAt;

    public DateTime Since { get; }

    /// <summary>Made-up playtime, for the pictures of the README. Reads and writes nothing.</summary>
    public PlayLog(List<Entry> sample) { _entries = sample; Since = sample.Min(e => e.S); }

    public PlayLog(Settings s, List<SessionStats> history)
    {
        _entries = Load();
        if (_entries.Count == 0 && history.Count > 0)
        {
            // First run of this version: start from the sessions we already know about.
            _entries.AddRange(history.OrderBy(h => h.Start).Select(h => new Entry { G = h.Game, S = h.Start, E = h.End }));
            Save();
        }
        if (s.InstalledAt == null)
        {
            var first = _entries.Count > 0 ? _entries.Min(e => e.S) : DateTime.Now;
            s.InstalledAt = first < DateTime.Now ? first : DateTime.Now;
            s.Save();
        }
        Since = s.InstalledAt.Value;
    }

    /// <summary>Call every second with the current game (0 = none).</summary>
    public void Update(int gamePid, string game)
    {
        var now = DateTime.Now;
        lock (_lock)
        {
            // The PC slept (or GameHUD hung) with the game open: that gap isn't play time. End the stretch where it stopped.
            if (_open != null && (now - _open.E).TotalSeconds > 20) Close(_open.E);
            if (gamePid != _openPid)
            {
                Close(now);
                if (gamePid != 0)
                {
                    _open = new Entry { G = game, S = now, E = now };
                    _openPid = gamePid;
                    _entries.Add(_open);
                }
            }
            if (_open == null) return;
            _open.E = now;
            if (!string.IsNullOrWhiteSpace(game)) _open.G = game; // the window title may show up a bit later
            if ((now - _lastSave).TotalSeconds >= 60) Save(); // survive a crash or power cut
        }
    }

    /// <summary>Ends the current stretch (app exit).</summary>
    public void Stop() { lock (_lock) Close(DateTime.Now); }

    void Close(DateTime now)
    {
        if (_open != null)
        {
            _open.E = now;
            if ((_open.E - _open.S).TotalSeconds < 30) _entries.Remove(_open); // a launcher flash, not play
            Save();
        }
        _open = null;
        _openPid = 0;
        _cache = null;
    }

    /// <summary>Minutes played on one day.</summary>
    public double On(DateTime day)
    {
        var next = day.AddDays(1);
        lock (_lock) return _entries.Sum(e => Math.Max(0, ((e.E < next ? e.E : next) - (e.S > day ? e.S : day)).TotalMinutes));
    }

    public sealed record DayGame(string Game, double Minutes, List<(DateTime From, DateTime To)> Times);

    /// <summary>What was played on one day and when, the most played first. A night is split at midnight, as in On.</summary>
    public List<DayGame> Day(DateTime day)
    {
        var next = day.AddDays(1);
        var games = new Dictionary<string, List<(DateTime From, DateTime To)>>();
        lock (_lock)
            foreach (var e in _entries.OrderBy(e => e.S))
            {
                DateTime from = e.S > day ? e.S : day, to = e.E < next ? e.E : next;
                if (to <= from) continue;
                if (!games.TryGetValue(e.G, out var times)) games[e.G] = times = new();
                // Closed and opened again within five minutes is one stretch to look at.
                if (times.Count > 0 && (from - times[^1].To).TotalMinutes < 5) times[^1] = (times[^1].From, to > times[^1].To ? to : times[^1].To);
                else times.Add((from, to));
            }
        double Minutes(string g) { lock (_lock) return _entries.Where(e => e.G == g).Sum(e => Math.Max(0, ((e.E < next ? e.E : next) - (e.S > day ? e.S : day)).TotalMinutes)); }
        return games.Select(g => new DayGame(g.Key, Minutes(g.Key), g.Value)).Where(g => g.Minutes >= 1).OrderByDescending(g => g.Minutes).ToList();
    }

    public Summary Summarize()
    {
        lock (_lock)
        {
            var now = DateTime.Now;
            if (_cache != null && (now - _cacheAt).TotalSeconds < 5) return _cache;

            Bucket B(string label, DateTime from)
            {
                var perGame = new Dictionary<string, double>();
                double total = 0;
                foreach (var e in _entries)
                {
                    var s = e.S < from ? from : e.S;
                    var end = e.E > now ? now : e.E;
                    double m = (end - s).TotalMinutes;
                    if (m <= 0) continue;
                    total += m;
                    perGame[e.G] = perGame.GetValueOrDefault(e.G) + m;
                }
                string? top = perGame.Count > 0 ? perGame.MaxBy(kv => kv.Value).Key : null;
                return new Bucket(label, total, top);
            }

            var buckets = new[]
            {
                B(Tr("آخر ساعة"), now.AddHours(-1)),
                B(Tr("اليوم"), now.Date),
                B(Tr("آخر 7 أيام"), now.AddDays(-7)),
                B(Tr("آخر 30 يوم"), now.AddDays(-30)),
                B(Tr("آخر سنة"), now.AddYears(-1)),
                B(Tr("من أول التثبيت"), DateTime.MinValue),
            };
            var last = _open ?? _entries.LastOrDefault();
            _cache = new Summary(buckets, Since, last == null ? 0 : (last.E - last.S).TotalMinutes, _open != null, last?.G);
            _cacheAt = now;
            return _cache;
        }
    }

    /// <summary>Minutes and last time played, per game name (window title), for the game library.</summary>
    public Dictionary<string, (double Minutes, DateTime Last)> MinutesByGame()
    {
        lock (_lock)
        {
            var d = new Dictionary<string, (double Minutes, DateTime Last)>();
            foreach (var e in _entries)
            {
                if (string.IsNullOrWhiteSpace(e.G)) continue;
                var cur = d.GetValueOrDefault(e.G);
                d[e.G] = (cur.Minutes + Math.Max(0, (e.E - e.S).TotalMinutes), e.E > cur.Last ? e.E : cur.Last);
            }
            return d;
        }
    }

    static List<Entry> Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(FilePath)) ?? new(); }
        catch { }
        return new();
    }

    void Save()
    {
        _lastSave = DateTime.Now;
        try
        {
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_entries));
            File.Move(tmp, FilePath, true);
        }
        catch { }
    }
}
