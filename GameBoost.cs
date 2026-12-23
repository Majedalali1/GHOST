using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace GameHUD;

/// <summary>
/// Automatic game mode. While a game runs: the game gets High CPU priority, the apps the user picked are
/// frozen (suspended, not closed — nothing is lost), and background downloaders/sync apps are frozen while
/// they pull bandwidth. When the game ends everything is unfrozen. A crash can't leave apps frozen:
/// the frozen list is saved and unfrozen on the next start.
/// </summary>
public sealed class GameBoost
{
    /// <summary>Never frozen: game launchers (DRM / anti-cheat need them), voice chat, recording, drivers, Windows.</summary>
    public static readonly HashSet<string> NeverFreeze = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam", "steamwebhelper", "steamservice", "EpicGamesLauncher", "EpicWebHelper", "EADesktop", "EABackgroundService",
        "EALocalHostSvc", "Origin", "Battle.net", "Agent", "RiotClientServices", "RiotClientUx", "RiotClientCrashHandler", "vgc", "vgtray",
        "UbisoftConnect", "upc", "UplayWebCore", "GalaxyClient", "XboxPcApp", "gamingservices", "gamingservicesnet", "RockstarService",
        "Launcher", "SocialClubHelper", "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "javelin", "FACEIT", "faceitservice",
        "Discord", "TeamSpeak", "ts3client_win64", "Mumble", "obs64", "obs32", "Medal", "nvcontainer", "NVIDIA Overlay", "NVIDIA Share",
        "NVIDIA App", "RadeonSoftware", "AMDRSServ", "audiodg", "GameHUD", "Vitrio", "explorer", "dwm", "csrss", "svchost", "System",
    };

    /// <summary>Background apps that download/sync and are safe to pause.</summary>
    public static readonly string[] Downloaders =
    {
        "OneDrive", "Dropbox", "GoogleDriveFS", "MEGAsync", "pCloud", "nextcloud", "Box", "iCloudDrive",
        "qbittorrent", "uTorrent", "BitTorrent", "transmission-qt", "Deluge", "IDMan", "fdm", "Motrix",
    };

    readonly Settings _s;
    readonly Dictionary<int, string> _frozen = new();   // pid → name
    int _gamePid;
    int _ticks;
    static readonly string StatePath = Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "frozen.json");

    public GameBoost(Settings s) => _s = s;

    public bool Active => _gamePid != 0;
    public IEnumerable<string> FrozenNames => _frozen.Values.Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Call every second with the current game pid (0 = no game). Returns a short status line when something changed.</summary>
    public string? Update(int gamePid, IEnumerable<Dictionary<int, (long Rx, long Tx)>> netHistory)
    {
        if (!_s.BoostEnabled || gamePid == 0 || !Alive(gamePid))
            return Active || _frozen.Count > 0 ? End() : null;

        string? msg = null;
        if (gamePid != _gamePid)
        {
            if (Active) End();
            msg = Start(gamePid);
        }

        // New windows of chosen apps, and downloaders that just started pulling data.
        if (++_ticks % 5 == 0)
        {
            var newlyFrozen = new List<string>();
            foreach (var name in _s.BoostFreezeApps)
                foreach (var p in SafeGetByName(name))
                    if (FreezeOne(p.Id, p.ProcessName)) newlyFrozen.Add(p.ProcessName);

            if (_s.BoostFreezeDownloaders)
            {
                var history = netHistory.ToList();
                double secs = Math.Max(1, history.Count);
                var byPid = history.SelectMany(d => d).GroupBy(kv => kv.Key)
                    .ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value.Rx + kv.Value.Tx) / secs);
                foreach (var name in Downloaders)
                    foreach (var p in SafeGetByName(name))
                        if (byPid.TryGetValue(p.Id, out var bps) && bps > 300 * 1024 && FreezeOne(p.Id, p.ProcessName))
                            newlyFrozen.Add(Tf($"{p.ProcessName} (كان عم يسحب {bps / 1048576:0.0} MB/s)"));
            }
            if (newlyFrozen.Count > 0)
            {
                SaveState();
                msg = Tr("⏸ وضع اللعب: جمّدت ") + string.Join(Tr("، "), newlyFrozen.Distinct());
            }
        }
        return msg;
    }

    string? Start(int gamePid)
    {
        _gamePid = gamePid;
        _ticks = 0;
        var done = new List<string>();
        if (_s.BoostPriority)
        {
            try
            {
                using var p = Process.GetProcessById(gamePid);
                if (p.PriorityClass is ProcessPriorityClass.Normal or ProcessPriorityClass.AboveNormal)
                {
                    p.PriorityClass = ProcessPriorityClass.High;
                    done.Add(Tr("أولوية عالية للعبة"));
                }
            }
            catch { } // some anti-cheats refuse; that's fine
        }
        var frozen = new List<string>();
        foreach (var name in _s.BoostFreezeApps)
            foreach (var p in SafeGetByName(name))
                if (FreezeOne(p.Id, p.ProcessName)) frozen.Add(p.ProcessName);
        if (frozen.Count > 0) done.Add(Tr("جمّدت ") + string.Join(Tr("، "), frozen.Distinct()));
        SaveState();
        return done.Count > 0 ? Tr("⚡ وضع اللعب شغّال: ") + string.Join(" · ", done) : null;
    }

    /// <summary>Unfreezes everything (game ended, game mode switched off, or the app is exiting).</summary>
    public string? End()
    {
        _gamePid = 0;
        int n = 0;
        foreach (var pid in _frozen.Keys.ToList())
            if (Resume(pid)) n++;
        _frozen.Clear();
        SaveState();
        return n switch { 0 => null, 1 => Tr("▶ رجّعت البرنامج المجمّد متل ما كان"), _ => Tf($"▶ رجّعت {n} برامج متل ما كانوا") };
    }

    bool FreezeOne(int pid, string name)
    {
        if (_frozen.ContainsKey(pid) || pid == _gamePid || pid == Environment.ProcessId || NeverFreeze.Contains(name)) return false;
        var h = Native.OpenProcess(Native.PROCESS_SUSPEND_RESUME, false, pid);
        if (h == IntPtr.Zero) return false;
        try
        {
            if (Native.NtSuspendProcess(h) != 0) return false;
            _frozen[pid] = name;
            return true;
        }
        finally { Native.CloseHandle(h); }
    }

    /// <summary>Freezes one process (used to pause store downloads). True if it worked.</summary>
    public static bool Suspend(int pid)
    {
        var h = Native.OpenProcess(Native.PROCESS_SUSPEND_RESUME, false, pid);
        if (h == IntPtr.Zero) return false;
        try { return Native.NtSuspendProcess(h) == 0; }
        finally { Native.CloseHandle(h); }
    }

    public static bool ResumePid(int pid) => Resume(pid);

    static bool Resume(int pid)
    {
        var h = Native.OpenProcess(Native.PROCESS_SUSPEND_RESUME, false, pid);
        if (h == IntPtr.Zero) return false;
        try { return Native.NtResumeProcess(h) == 0; }
        finally { Native.CloseHandle(h); }
    }

    static bool Alive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; } catch { return false; }
    }

    /// <summary>(pid, name) of the running processes with this name.</summary>
    static List<(int Id, string ProcessName)> SafeGetByName(string name)
    {
        try
        {
            var list = new List<(int, string)>();
            foreach (var p in Process.GetProcessesByName(name))
                using (p) list.Add((p.Id, p.ProcessName));
            return list;
        }
        catch { return new(); }
    }

    void SaveState()
    {
        try
        {
            if (_frozen.Count == 0) { File.Delete(StatePath); return; }
            File.WriteAllText(StatePath, JsonSerializer.Serialize(_frozen.Select(kv => new FrozenEntry(kv.Key, kv.Value)).ToList()));
        }
        catch { }
    }

    record FrozenEntry(int Pid, string Name);

    /// <summary>If GameHUD was closed or crashed while apps were frozen, unfreeze them now.</summary>
    public static void ResumeLeftovers()
    {
        try
        {
            if (!File.Exists(StatePath)) return;
            var list = JsonSerializer.Deserialize<List<FrozenEntry>>(File.ReadAllText(StatePath)) ?? new();
            foreach (var e in list)
            {
                try
                {
                    using var p = Process.GetProcessById(e.Pid);
                    if (p.ProcessName.Equals(e.Name, StringComparison.OrdinalIgnoreCase)) Resume(e.Pid);
                }
                catch { }
            }
            File.Delete(StatePath);
        }
        catch { }
    }
}
