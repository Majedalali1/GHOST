using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameHUD;

/// <summary>An installed game, from whichever store installed it.</summary>
public sealed class LibraryGame
{
    public string Source = "";      // Steam, Epic, Ubisoft, GOG, EA, Rockstar, يدوي
    public string Id = "";
    public string Name = "";
    public string Dir = "";
    public string? Exe;
    public string? Launch;          // store URI (steam://…) or the exe
    public string? Cover;           // portrait art (Steam)
    public string? Icon;            // exe/ico for the others
    public DateTime? LastPlayed;
    public long SizeBytes;
    public double Minutes;          // GameHUD's own play log
    public bool Missing;            // its drive/folder isn't there right now
    public string Key => Source + ":" + Id;
}

/// <summary>
/// One list of every installed game (Steam, Epic, Ubisoft, GOG, EA, Rockstar and ones added by hand),
/// read from the stores' own files, so the launchers don't have to start with Windows: launching a game
/// from here opens its store only when it's needed.
/// </summary>
public static class GameLibrary
{
    static readonly RegistryKey Hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    public static List<LibraryGame> Scan(Settings s, PlayLog? play = null)
    {
        var all = new List<LibraryGame>();
        foreach (var scan in new Func<IEnumerable<LibraryGame>>[] { Steam, Epic, Ubisoft, Gog, Rockstar, Ea })
            try { all.AddRange(scan()); } catch { }
        foreach (var exe in s.LibraryExtra.ToList())
            all.Add(new LibraryGame
            {
                Source = "يدوي", Id = exe, Name = PrettyName(exe), Exe = exe, Launch = exe, Icon = exe,
                Dir = Path.GetDirectoryName(exe) ?? "", Missing = !File.Exists(exe),
            });

        // Same folder from two places (a store + by hand, or Rockstar through Steam): keep the first.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<LibraryGame>();
        foreach (var g in all)
        {
            string dir = g.Dir.TrimEnd('\\', '/');
            if (dir != "" && !seen.Add(dir)) continue;
            if (s.LibraryHidden.Contains(g.Key)) continue;
            list.Add(g);
        }

        if (play != null)
        {
            var mins = play.MinutesByGame();
            foreach (var g in list)
            {
                string n = Norm(g.Name);
                if (n.Length < 3) continue;
                foreach (var (title, m) in mins)
                {
                    string t = Norm(title);
                    if (t.Length >= 3 && (t.Contains(n) || n.Contains(t) || (g.Exe != null && t == Norm(Path.GetFileNameWithoutExtension(g.Exe)))))
                        g.Minutes += m.Minutes;
                }
                var last = mins.Where(kv => { string t = Norm(kv.Key); return t.Length >= 3 && (t.Contains(n) || n.Contains(t)); })
                               .Select(kv => kv.Value.Last).DefaultIfEmpty(DateTime.MinValue).Max();
                if (last > DateTime.MinValue && (g.LastPlayed == null || last > g.LastPlayed)) g.LastPlayed = last;
            }
        }
        return list;
    }

    static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N}]", "");

    static string PrettyName(string exe)
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(exe);
            if (!string.IsNullOrWhiteSpace(v.ProductName) && v.ProductName.Length < 60) return v.ProductName.Trim();
        }
        catch { }
        return Path.GetFileNameWithoutExtension(exe);
    }

    /// <summary>
    /// Starts a game as the signed-in user (not as admin like GameHUD itself): through explorer, which also
    /// hands store links (steam://…) to the store's own app.
    /// </summary>
    public static void Launch(LibraryGame g)
    {
        string target = g.Launch ?? g.Exe ?? g.Dir;
        Process.Start(new ProcessStartInfo("explorer.exe", "\"" + target + "\"") { UseShellExecute = false })?.Dispose();
    }

    public static void OpenFolder(LibraryGame g)
    {
        if (Directory.Exists(g.Dir)) Process.Start(new ProcessStartInfo("explorer.exe", "\"" + g.Dir + "\""))?.Dispose();
    }

    /// <summary>Is it running right now (any process started from its folder)?</summary>
    public static HashSet<string> Running(IEnumerable<LibraryGame> games)
    {
        var dirs = games.Where(g => g.Dir.Length > 3).Select(g => (g.Key, Dir: g.Dir.TrimEnd('\\') + "\\")).ToList();
        var on = new HashSet<string>();
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                string? path;
                try { path = p.MainModule?.FileName; } catch { continue; }
                if (path == null) continue;
                foreach (var d in dirs)
                    if (path.StartsWith(d.Dir, StringComparison.OrdinalIgnoreCase)) on.Add(d.Key);
            }
        return on;
    }

    // ---------- Steam ----------

    static readonly HashSet<string> SteamTools = new() { "431960", "228980", "1070560", "1391110", "1628350", "1493710", "2180100", "961940", "1826330" };

    /// <summary>Steam's own folder first, then its libraries on other drives. Empty = no Steam.</summary>
    public static List<string> SteamFolders()
    {
        string? steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string
                        ?? Hklm.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam")?.GetValue("InstallPath") as string;
        if (steam == null) return new();
        steam = steam.Replace('/', '\\');
        var libs = new List<string> { steam };
        string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        return libs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    static IEnumerable<LibraryGame> Steam()
    {
        var libs = SteamFolders();
        if (libs.Count == 0) yield break;
        string cache = Path.Combine(libs[0], "appcache", "librarycache");

        foreach (var lib in libs)
        {
            string apps = Path.Combine(lib, "steamapps");
            string[] manifests;
            try { manifests = Directory.Exists(apps) ? Directory.GetFiles(apps, "appmanifest_*.acf") : Array.Empty<string>(); }
            catch { continue; }
            foreach (var mf in manifests)
            {
                string text;
                try { text = File.ReadAllText(mf); } catch { continue; }
                string? V(string k) { var m = Regex.Match(text, "\"" + k + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value : null; }
                string? id = V("appid"), name = V("name"), dir = V("installdir");
                if (id == null || name == null || SteamTools.Contains(id) || Regex.IsMatch(name, "Redistributable|Steamworks|Proton|Steam Linux Runtime|SteamVR", RegexOptions.IgnoreCase)) continue;
                var g = new LibraryGame
                {
                    Source = "Steam", Id = id, Name = name, Dir = Path.Combine(apps, "common", dir ?? name),
                    Launch = "steam://rungameid/" + id, Cover = SteamArt(cache, id),
                };
                if (long.TryParse(V("SizeOnDisk"), out long size)) g.SizeBytes = size;
                if (long.TryParse(V("LastPlayed"), out long lp) && lp > 0) g.LastPlayed = DateTimeOffset.FromUnixTimeSeconds(lp).LocalDateTime;
                g.Missing = !Directory.Exists(g.Dir);
                yield return g;
            }
        }
    }

    static string? SteamArt(string cache, string id)
    {
        foreach (var flat in new[] { $"{id}_library_600x900.jpg", $"{id}_header.jpg" })
            if (File.Exists(Path.Combine(cache, flat))) return Path.Combine(cache, flat);
        string folder = Path.Combine(cache, id);
        if (!Directory.Exists(folder)) return null;
        try
        {
            foreach (var want in new[] { "library_capsule.jpg", "library_600x900.jpg", "library_header.jpg", "header.jpg" })
            {
                var f = Directory.GetFiles(folder, want, SearchOption.AllDirectories).FirstOrDefault();
                if (f != null) return f;
            }
        }
        catch { }
        return null;
    }

    // ---------- Epic ----------

    static IEnumerable<LibraryGame> Epic()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.GetFiles(dir, "*.item"))
        {
            JsonElement j;
            try { j = JsonDocument.Parse(File.ReadAllText(f)).RootElement; } catch { continue; }
            string S(string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            if (j.TryGetProperty("bIsApplication", out var app) && app.ValueKind == JsonValueKind.False) continue;
            if (j.TryGetProperty("AppCategories", out var cats) && cats.ValueKind == JsonValueKind.Array && cats.EnumerateArray().Any(c => c.GetString() == "addons")) continue;
            string loc = S("InstallLocation"), exe = S("LaunchExecutable");
            string full = exe != "" ? Path.Combine(loc, exe) : "";
            yield return new LibraryGame
            {
                Source = "Epic", Id = S("AppName"), Name = S("DisplayName"), Dir = loc, Exe = full == "" ? null : full,
                Launch = $"com.epicgames.launcher://apps/{S("CatalogNamespace")}%3A{S("CatalogItemId")}%3A{S("AppName")}?action=launch&silent=true",
                Icon = full == "" ? null : full, Missing = !Directory.Exists(loc),
            };
        }
    }

    // ---------- Ubisoft ----------

    static IEnumerable<LibraryGame> Ubisoft()
    {
        using var k = Hklm.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
        if (k == null) yield break;
        foreach (var id in k.GetSubKeyNames())
        {
            using var g = k.OpenSubKey(id);
            string dir = (g?.GetValue("InstallDir") as string ?? "").Replace('/', '\\').TrimEnd('\\');
            if (dir == "") continue;
            yield return new LibraryGame
            {
                Source = "Ubisoft", Id = id, Name = UninstallName("Uplay Install " + id) ?? Path.GetFileName(dir), Dir = dir,
                Launch = $"uplay://launch/{id}/0", Icon = BiggestExe(dir), Missing = !Directory.Exists(dir),
            };
        }
    }

    // ---------- GOG ----------

    static IEnumerable<LibraryGame> Gog()
    {
        using var k = Hklm.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
        if (k == null) yield break;
        foreach (var id in k.GetSubKeyNames())
        {
            using var g = k.OpenSubKey(id);
            if (g == null) continue;
            string dir = g.GetValue("path") as string ?? "", exe = g.GetValue("exe") as string ?? "";
            if (dir == "") continue;
            yield return new LibraryGame
            {
                Source = "GOG", Id = id, Name = g.GetValue("gameName") as string ?? Path.GetFileName(dir), Dir = dir,
                Exe = exe == "" ? null : exe, Launch = exe == "" ? null : exe, Icon = exe, Missing = !Directory.Exists(dir),
            };
        }
    }

    // ---------- Rockstar (its own launcher; Steam copies come from Steam) ----------

    static IEnumerable<LibraryGame> Rockstar()
    {
        using var k = Hklm.OpenSubKey(@"SOFTWARE\WOW6432Node\Rockstar Games");
        if (k == null) yield break;
        foreach (var name in k.GetSubKeyNames())
        {
            if (name is "Launcher" or "Rockstar Games Social Club" or "Steam") continue;
            using var g = k.OpenSubKey(name);
            string dir = g?.GetValue("InstallFolder") as string ?? "";
            if (dir == "") continue; // only "InstallFolderSteam": the Steam scan has it
            yield return new LibraryGame { Source = "Rockstar", Id = name, Name = name, Dir = dir.TrimEnd('\\'), Icon = BiggestExe(dir), Launch = BiggestExe(dir), Missing = !Directory.Exists(dir) };
        }
    }

    // ---------- EA app (from Windows' installed programs list) ----------

    static IEnumerable<LibraryGame> Ea()
    {
        foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
        {
            using var root = Hklm.OpenSubKey(path);
            if (root == null) continue;
            foreach (var sub in root.GetSubKeyNames())
            {
                using var e = root.OpenSubKey(sub);
                if (e == null) continue;
                string pub = e.GetValue("Publisher") as string ?? "", name = e.GetValue("DisplayName") as string ?? "", loc = e.GetValue("InstallLocation") as string ?? "";
                if (!pub.Contains("Electronic Arts", StringComparison.OrdinalIgnoreCase) || loc == "" || name is "EA app" or "EA Desktop"
                    || loc.Contains("steamapps", StringComparison.OrdinalIgnoreCase) || loc.Contains(@"\Electronic Arts\EA Desktop", StringComparison.OrdinalIgnoreCase)) continue;
                string? icon = (e.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim('"');
                string? exe = icon != null && icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(icon) ? icon : BiggestExe(loc);
                yield return new LibraryGame { Source = "EA", Id = sub, Name = name, Dir = loc.TrimEnd('\\'), Exe = exe, Launch = exe, Icon = exe, Missing = !Directory.Exists(loc) };
            }
        }
    }

    static string? UninstallName(string key)
    {
        using var e = Hklm.OpenSubKey(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\" + key);
        return e?.GetValue("DisplayName") as string;
    }

    /// <summary>The game's main exe is nearly always the biggest one in its top folders.</summary>
    static string? BiggestExe(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return null;
            return Directory.EnumerateFiles(dir, "*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true })
                .Where(f => !Regex.IsMatch(Path.GetFileName(f), "unins|crash|setup|redist|vc_|dxsetup|launcherpatcher|report|helper|install", RegexOptions.IgnoreCase))
                .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
        }
        catch { return null; }
    }
}
