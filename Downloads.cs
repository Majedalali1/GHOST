using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameHUD;

/// <summary>One game store download in progress (or just finished).</summary>
public sealed record DownloadInfo(string Store, string? Title, double Bps, long Done, long? Total, TimeSpan? Eta, string State, bool Finished, bool Paused = false)
{
    public double? Pct => Total is long t && t > 0 ? Math.Min(100, 100.0 * Done / t) : null;
}

/// <summary>
/// Watches game store launchers for downloads.
/// Steam: exact game, size and progress, from Steam's own download log plus the bytes Steam pulls.
/// Other stores (Epic, Battle.net, EA, Ubisoft, GOG, Rockstar, Xbox, Riot): speed and how much has come down so far.
/// </summary>
public sealed class DownloadWatcher
{
    static readonly (string Store, string[] Procs, string? PathHint)[] Stores =
    {
        ("Steam", new[] { "steam" }, null),
        ("Epic Games", new[] { "EpicGamesLauncher", "EpicWebHelper" }, null),
        ("Battle.net", new[] { "Agent", "Battle.net" }, "battle.net"),
        ("EA app", new[] { "EADesktop", "EABackgroundService", "EALocalHostSvc" }, null),
        ("Ubisoft Connect", new[] { "upc", "UplayWebCore", "UbisoftConnect" }, null),
        ("GOG Galaxy", new[] { "GalaxyClient", "GalaxyClientService" }, null),
        ("Rockstar", new[] { "Launcher", "RockstarService", "LauncherPatcher" }, "rockstar"),
        ("Xbox", new[] { "XboxPcApp", "gamingservices", "XboxAppServices" }, null),
        ("Riot", new[] { "RiotClientServices", "RiotClientUx" }, null),
    };

    const double StartBps = 1.5 * 1024 * 1024;   // a download, not a launcher page or a patch note
    const double IdleBps = 100 * 1024;

    sealed class Track
    {
        public string Store = "";
        public long Bytes;                 // pulled by the store's processes since we noticed
        public readonly Queue<long> Last = new(); // bytes per second, last ~5 s
        public DateTime Seen, QuietSince = DateTime.MaxValue;
        public bool Active;
        public int FastSecs;
    }

    readonly Dictionary<string, Track> _tracks = new();
    readonly Dictionary<string, Dictionary<int, DateTime>> _recentPids = new(); // store -> processes that pulled data lately
    readonly Dictionary<string, List<PausedProc>> _paused = new();              // store -> processes we froze
    static readonly string PausedPath = Path.Combine(Settings.Dir, "paused-downloads.json");
    public sealed record PausedProc(int Pid, string Name, string Store);
    readonly Dictionary<int, string?> _pidStore = new();
    readonly Settings _s;
    readonly SteamLog _steam = new();
    volatile DownloadInfo[] _current = Array.Empty<DownloadInfo>();
    DateTime _pidCacheAt;

    public DownloadWatcher(Settings s) { _s = s; }

    /// <summary>Downloads to show right now (safe from any thread).</summary>
    public DownloadInfo[] Current => _current;

    /// <summary>Raised (on the UI thread) when a download finishes: (store, title).</summary>
    public event Action<string, string?>? Finished;

    /// <summary>Call every second with the bytes each process received in the last second.</summary>
    public void Update(Dictionary<int, (long Rx, long Tx)>? lastSecond)
    {
        var now = DateTime.UtcNow;
        if ((now - _pidCacheAt).TotalMinutes > 2) { _pidStore.Clear(); _pidCacheAt = now; }

        var perStore = new Dictionary<string, long>();
        if (lastSecond != null)
            foreach (var (pid, (rx, _)) in lastSecond)
                if (StoreOf(pid) is string st)
                {
                    perStore[st] = perStore.GetValueOrDefault(st) + rx;
                    if (rx >= 256 * 1024)
                    {
                        if (!_recentPids.TryGetValue(st, out var pids)) _recentPids[st] = pids = new();
                        pids[pid] = now;
                    }
                }
        UpdateStores(perStore);
    }

    /// <summary>Test runs: show these instead of real downloads.</summary>
    public void SetSample(DownloadInfo[] sample) { _sample = sample; _current = sample; }
    DownloadInfo[]? _sample;

    /// <summary>Test runs: read this file instead of Steam's real download log.</summary>
    public static string? SteamLogOverride;

    /// <summary>One second of bytes received, per store.</summary>
    public void UpdateStores(Dictionary<string, long> perStore)
    {
        if (_sample != null) return;
        var now = DateTime.UtcNow;
        if ((now - _pausedCheck).TotalSeconds > 10)
        {
            // The launcher was closed while paused: nothing left to resume.
            _pausedCheck = now;
            foreach (var (store, procs) in _paused.ToList())
                if (!procs.Any(p => Alive(p.Pid, p.Name))) { _paused.Remove(store); SavePaused(); }
        }

        foreach (var (store, _, _) in Stores)
        {
            long rx = perStore.GetValueOrDefault(store);
            if (!_tracks.TryGetValue(store, out var t))
            {
                if (rx < StartBps) continue;
                _tracks[store] = t = new Track { Store = store, Seen = now };
            }
            t.Last.Enqueue(rx);
            while (t.Last.Count > 5) t.Last.Dequeue();
            double bps = t.Last.Average();
            if (t.Active || bps >= StartBps * 0.5) t.Bytes += rx;
            t.FastSecs = rx >= StartBps ? t.FastSecs + 1 : Math.Max(0, t.FastSecs - 1);
            if (!t.Active && t.FastSecs >= 4) t.Active = true;
            if (bps < IdleBps) { if (t.QuietSince == DateTime.MaxValue) t.QuietSince = now; }
            else t.QuietSince = DateTime.MaxValue;
            if (_paused.ContainsKey(store)) continue; // paused by us: keep showing it, it isn't finished
            if (!t.Active && t.QuietSince != DateTime.MaxValue) { _tracks.Remove(store); continue; }
            if (t.Active && t.QuietSince != DateTime.MaxValue && (now - t.QuietSince).TotalSeconds > 45)
            {
                // Quiet for a while: the download ended (or was paused). Steam's own log reports its finish.
                if (t.Bytes > 300L * 1024 * 1024 && store != "Steam") Finished?.Invoke(store, null);
                _tracks.Remove(store);
            }
        }

        // Steam knows exactly what it's downloading; its log says so.
        long steamBytes = perStore.GetValueOrDefault("Steam");
        var steamDl = _steam.Update(steamBytes);
        if (_steam.JustFinished is { } done) { Finished?.Invoke("Steam", done); _steam.JustFinished = null; }

        var list = new List<DownloadInfo>();
        if (steamDl != null)
        {
            double bps = _tracks.TryGetValue("Steam", out var st) ? st.Last.Average() : 0;
            long? left = steamDl.Total - steamDl.Done;
            TimeSpan? eta = left > 0 && bps > 64 * 1024 && steamDl.Downloading ? TimeSpan.FromSeconds(left.Value / bps) : null;
            bool paused = _paused.ContainsKey("Steam");
            list.Add(paused
                ? new DownloadInfo("Steam", steamDl.Title, 0, steamDl.Done, steamDl.Total, null, Tr("موقّف مؤقتاً"), false, true)
                : new DownloadInfo("Steam", steamDl.Title, steamDl.Downloading ? bps : 0, steamDl.Done, steamDl.Total, eta, steamDl.State, false));
        }
        foreach (var t in _tracks.Values)
        {
            // When Steam's log can be read, it alone says whether Steam is downloading (no guessing from traffic).
            if (!t.Active || (t.Store == "Steam" && (steamDl != null || _steam.HasLog))) continue;
            double bps = t.Last.Average();
            bool paused = _paused.ContainsKey(t.Store);
            list.Add(new DownloadInfo(t.Store, null, paused ? 0 : bps, t.Bytes, null, null, paused ? Tr("موقّف مؤقتاً") : bps < IdleBps ? Tr("متوقف") : Tr("عم ينزّل"), false, paused));
        }
        // Anything we froze stays on the list, so it can always be resumed from the panel or the phone.
        foreach (var store in _paused.Keys)
            if (!list.Any(d => d.Store == store))
                list.Add(new DownloadInfo(store, null, 0, _tracks.TryGetValue(store, out var pt) ? pt.Bytes : 0, null, null, Tr("موقّف مؤقتاً"), false, true));
        _current = list.ToArray();
    }

    // ---------- Pause / resume (from the panel or the phone) ----------
    // A store's download is paused by freezing the store's processes that are pulling the data (the same way
    // game mode freezes background apps). The launcher window stops responding until it's resumed.
    // Frozen processes are written to a file, so a crash or restart of GameHUD never leaves them frozen.

    DateTime _pausedCheck;

    static bool Alive(int pid, string name)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return p.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    public bool IsPaused(string store) => _paused.ContainsKey(store);
    public bool AnyPaused => _paused.Count > 0;

    /// <summary>Returns null on success, or what went wrong.</summary>
    public string? Pause(string store)
    {
        if (_paused.ContainsKey(store)) return null;
        var def = Stores.FirstOrDefault(x => x.Store == store);
        if (def.Store == null) return Tr("متجر مش معروف.");
        var now = DateTime.UtcNow;
        var pids = _recentPids.TryGetValue(store, out var rp) ? rp.Where(kv => (now - kv.Value).TotalSeconds < 20).Select(kv => kv.Key).ToList() : new();
        if (pids.Count == 0) // nothing pulled data lately: freeze the store's main processes
            pids = def.Procs.SelectMany(n => { try { return System.Diagnostics.Process.GetProcessesByName(n).Select(p => p.Id).ToArray(); } catch { return Array.Empty<int>(); } })
                            .Where(pid => StoreOf(pid) == store).ToList();
        var frozen = new List<PausedProc>();
        foreach (var pid in pids.Distinct())
        {
            if (pid == Environment.ProcessId) continue;
            if (GameBoost.Suspend(pid)) frozen.Add(new PausedProc(pid, ProcessNames.Name(pid), store));
        }
        if (frozen.Count == 0) return Tf($"ما قدرت وقّف تحميل {store} (ويندوز ما سمح، أو البرنامج مش شغّال).");
        _paused[store] = frozen;
        SavePaused();
        return null;
    }

    public void Resume(string store)
    {
        if (!_paused.Remove(store, out var list)) return;
        foreach (var p in list) GameBoost.ResumePid(p.Pid);
        if (_tracks.TryGetValue(store, out var t)) { t.QuietSince = DateTime.MaxValue; t.Last.Clear(); }
        SavePaused();
    }

    public void ResumeAll()
    {
        foreach (var store in _paused.Keys.ToList()) Resume(store);
    }

    void SavePaused()
    {
        try
        {
            var all = _paused.Values.SelectMany(x => x).ToList();
            if (all.Count == 0) File.Delete(PausedPath);
            else File.WriteAllText(PausedPath, JsonSerializer.Serialize(all));
        }
        catch { }
    }

    /// <summary>Downloads paused by a GameHUD that was closed or crashed: let them continue.</summary>
    public static void ResumeLeftovers()
    {
        try
        {
            if (!File.Exists(PausedPath)) return;
            foreach (var e in JsonSerializer.Deserialize<List<PausedProc>>(File.ReadAllText(PausedPath)) ?? new())
            {
                try
                {
                    using var p = System.Diagnostics.Process.GetProcessById(e.Pid);
                    if (p.ProcessName.Equals(e.Name, StringComparison.OrdinalIgnoreCase)) GameBoost.ResumePid(e.Pid);
                }
                catch { }
            }
            File.Delete(PausedPath);
        }
        catch { }
    }

    string? StoreOf(int pid)
    {
        if (_pidStore.TryGetValue(pid, out var cached)) return cached;
        string name = ProcessNames.Name(pid);
        string? store = null;
        foreach (var (st, procs, hint) in Stores)
        {
            if (!procs.Any(p => p.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
            if (hint != null && Native.ExePath(pid)?.Contains(hint, StringComparison.OrdinalIgnoreCase) != true) continue; // "Agent"/"Launcher" are common names
            store = st;
            break;
        }
        _pidStore[pid] = store;
        return store;
    }

    public static string Size(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{bytes / (double)(1L << 20):0} MB";

    public static string Speed(double bps) =>
        bps >= 1 << 20 ? $"{bps / (1 << 20):0.0} MB/s" : $"{bps / 1024:0} KB/s";

    public static string Eta(TimeSpan t) =>
        t.TotalHours >= 1 ? Tf($"{(int)t.TotalHours} س {t.Minutes} د") : t.TotalMinutes >= 1 ? Tf($"{(int)t.TotalMinutes} دقيقة") : Tr("أقل من دقيقة");

    /// <summary>One short line, e.g. for the HUD.</summary>
    public static string Short(DownloadInfo d) =>
        d.Pct is double p ? $"⬇ {d.Store} {p:0}%" : $"⬇ {d.Store} {Size(d.Done)}";

    /// <summary>
    /// Follows Steam's content_log.txt: "AppID X update started : download done/total", the update state changes
    /// ("Downloading", "Committing"…) and "finished update". Between log lines, progress moves with the bytes Steam receives.
    /// </summary>
    sealed class SteamLog
    {
        static readonly Regex Line = new(@"^\[[^\]]+\] AppID (\d+) (.*)$", RegexOptions.Compiled);
        static readonly Regex Started = new(@"update started : download (\d+)/(\d+)", RegexOptions.Compiled);
        static readonly Regex Ts = new(@"^\[(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\]", RegexOptions.Compiled);

        public sealed record Dl(string Title, long Done, long? Total, string State, bool Downloading);

        string? _logPath;
        long _pos;
        bool _readOnce;
        DateTime _nextRead;
        string? _app;
        long _baseDone, _total, _bytesSince;
        string _state = "";
        bool _downloading;
        public string? JustFinished;
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _names = new();
        readonly HashSet<string> _asked = new();

        public bool HasLog { get; private set; }

        public Dl? Update(long steamBytesThisSecond)
        {
            if (_app != null) _bytesSince += steamBytesThisSecond;
            if (DateTime.UtcNow >= _nextRead)
            {
                _nextRead = DateTime.UtcNow.AddSeconds(2);
                try { ReadNew(); } catch { }
            }
            if (_app == null) return null;
            long done = Math.Min(_total > 0 ? _total : long.MaxValue, _baseDone + (_downloading ? _bytesSince : 0));
            return new Dl(NameOf(_app), done, _total > 0 ? _total : null, _state, _downloading);
        }

        void ReadNew()
        {
            _logPath ??= SteamLogOverride ?? FindLog();
            HasLog = _logPath != null && File.Exists(_logPath);
            if (!HasLog) return;
            using var fs = new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < _pos) _pos = 0; // log rotated
            bool firstRead = !_readOnce;
            _readOnce = true;
            if (firstRead) _pos = Math.Max(0, fs.Length - 512 * 1024); // starting up: only the recent part matters
            if (fs.Length == _pos) return;
            fs.Seek(_pos, SeekOrigin.Begin);
            var bytes = new byte[fs.Length - _pos];
            int n = fs.Read(bytes, 0, bytes.Length);
            int lastNl = Array.LastIndexOf(bytes, (byte)'\n', n - 1);
            if (lastNl < 0) return;
            _pos += lastNl + 1;
            foreach (var raw in Encoding.UTF8.GetString(bytes, 0, lastNl).Split('\n'))
                Handle(raw.TrimEnd('\r'), firstRead);
        }

        void Handle(string line, bool replay)
        {
            var m = Line.Match(line);
            if (!m.Success) return;
            string app = m.Groups[1].Value, rest = m.Groups[2].Value;
            if (Started.Match(rest) is { Success: true } st)
            {
                _app = app;
                _baseDone = long.Parse(st.Groups[1].Value);
                _total = long.Parse(st.Groups[2].Value);
                _bytesSince = 0;
                if (replay && Ts.Match(line) is { Success: true } ts && DateTime.TryParseExact(ts.Groups[1].Value, "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at) && (DateTime.Now - at).TotalHours > 12)
                    _app = null; // an old entry from a log we're reading for the first time
                else if (replay && AcfDownloaded(app) is long acf && acf > _baseDone)
                    _baseDone = acf; // the download was already going before GameHUD started; Steam saved its progress here
                return;
            }
            if (app != _app) return;
            if (rest.StartsWith("App update changed : ", StringComparison.Ordinal))
            {
                string flags = rest["App update changed : ".Length..];
                if (flags.Trim() == "None")
                {
                    _app = null; // stopped, paused or done
                    _downloading = false;
                    return;
                }
                bool wasDownloading = _downloading;
                _downloading = flags.Contains("Downloading");
                if (wasDownloading && !_downloading) { _baseDone += _bytesSince; _bytesSince = 0; }
                _state = _downloading ? Tr("عم ينزّل")
                       : flags.Contains("Committing") ? Tr("عم يركّب")
                       : flags.Contains("Verifying") ? Tr("عم يتحقق")
                       : flags.Contains("Preallocating") ? Tr("عم يحجز مساحة")
                       : flags.Contains("Stopping") ? Tr("عم يوقف")
                       : Tr("عم يجهّز");
                return;
            }
            if (rest.StartsWith("finished update", StringComparison.Ordinal))
            {
                if (!replay && _total > 100L * 1024 * 1024) JustFinished = NameOf(app);
                _app = null;
                _downloading = false;
            }
        }

        static string? FindLog()
        {
            var steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string;
            return steam == null ? null : Path.Combine(steam.Replace('/', '\\'), "logs", "content_log.txt");
        }

        static IEnumerable<string> Libraries()
        {
            var steam = (Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string)?.Replace('/', '\\');
            if (steam == null) yield break;
            var libs = new List<string> { steam };
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            try
            {
                if (File.Exists(vdf))
                    foreach (Match lm in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        libs.Add(lm.Groups[1].Value.Replace(@"\\", @"\"));
            }
            catch { }
            foreach (var l in libs.Distinct(StringComparer.OrdinalIgnoreCase)) yield return l;
        }

        static string? Acf(string app)
        {
            foreach (var lib in Libraries())
            {
                var acf = Path.Combine(lib, "steamapps", $"appmanifest_{app}.acf");
                if (File.Exists(acf)) return File.ReadAllText(acf);
            }
            return null;
        }

        static long? AcfDownloaded(string app)
        {
            try
            {
                var m = Acf(app) is { } text ? Regex.Match(text, "\"BytesDownloaded\"\\s+\"(\\d+)\"") : null;
                return m is { Success: true } ? long.Parse(m.Groups[1].Value) : null;
            }
            catch { return null; }
        }

        /// <summary>The game's name from its appmanifest (or, for a brand new install, from the Steam store once).</summary>
        string NameOf(string app)
        {
            if (_names.TryGetValue(app, out var n)) return n;
            try
            {
                var nm = Acf(app) is { } text ? Regex.Match(text, "\"name\"\\s+\"([^\"]+)\"") : null;
                if (nm is { Success: true }) return _names[app] = nm.Groups[1].Value;
            }
            catch { }
            if (_asked.Add(app)) _ = AskStore(app);
            return $"AppID {app}";
        }

        async Task AskStore(string app)
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={app}&filters=basic"));
                if (doc.RootElement.GetProperty(app).GetProperty("data").GetProperty("name").GetString() is { } name)
                    _names[app] = name;
            }
            catch { }
        }
    }
}
