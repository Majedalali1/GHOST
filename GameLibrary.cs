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
    public string? Hero;            // wide art (Steam), or the picture the user chose
    public DateTime? Installed;     // when its folder came; only once it's all there
    public string? Icon;            // exe/ico for the others
    public DateTime? LastPlayed;
    public long SizeBytes;
    public double Minutes;          // GameHUD's own play log
    public bool Missing;            // its drive/folder isn't there right now
    public string Key => Source + ":" + Id;
    /// <summary>Installed and never played.</summary>
    public bool New => Installed != null && LastPlayed == null && Minutes < 1;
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

        foreach (var g in list)
        {
            if (s.GamePictures.TryGetValue(g.Key, out var own) && File.Exists(own)) { g.Hero = own; g.Cover ??= own; }
            if (g.Source is "Steam" or "يدوي" || g.Missing) continue; // Steam says itself when it's done; one added by hand may be years old
            g.Installed = Came(g.Dir);
        }

        if (play != null) Credit(list, play.MinutesByGame());
        return list;
    }

    /// <summary>
    /// Gives every game its play time. What was played goes to the game with that very name; only without one to the closest:
    /// "Elden Ring" isn't time for "Elden Ring Nightreign".
    /// </summary>
    internal static void Credit(List<LibraryGame> list, Dictionary<string, (double Minutes, DateTime Last)> log)
    {
        var names = list.Select(g => (Game: g, Name: Norm(g.Name), Exe: g.Exe == null ? "" : Norm(Path.GetFileNameWithoutExtension(g.Exe)))).Where(g => g.Name.Length >= 3).ToList();
        foreach (var (title, (minutes, last)) in log)
        {
            string t = Norm(title);
            if (t.Length < 3) continue;
            var mine = names.Where(g => g.Name == t || g.Exe == t).ToList();
            if (mine.Count == 0 && names.Where(g => t.Contains(g.Name)).Select(g => g.Name).MaxBy(n => n.Length) is { } within) mine = names.Where(g => g.Name == within).ToList();
            if (mine.Count == 0 && names.Where(g => g.Name.Contains(t)).Select(g => g.Name).MinBy(n => n.Length) is { } around) mine = names.Where(g => g.Name == around).ToList();
            foreach (var (g, _, _) in mine)
            {
                g.Minutes += minutes;
                if (g.LastPlayed == null || last > g.LastPlayed) g.LastPlayed = last;
            }
        }
    }

    static DateTime? Came(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetCreationTime(dir) : null; } catch (Exception) { return null; }
    }

    /// <summary>The game for the home page: the one that's running, else the one played or installed last.</summary>
    public static LibraryGame? Current(IEnumerable<LibraryGame> games, ISet<string> running)
    {
        static DateTime At(LibraryGame g) => (g.LastPlayed ?? DateTime.MinValue) > (g.Installed ?? DateTime.MinValue) ? g.LastPlayed!.Value : g.Installed ?? DateTime.MinValue;
        return games.Where(g => !g.Missing && (At(g) > DateTime.MinValue || running.Contains(g.Key))).OrderByDescending(g => running.Contains(g.Key)).ThenByDescending(At).FirstOrDefault();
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
    /// <summary>The game this program belongs to.</summary>
    public static LibraryGame? Of(IEnumerable<LibraryGame> games, string exe) =>
        games.Where(g => g.Dir.Length > 3 && exe.StartsWith(g.Dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)).MaxBy(g => g.Dir.Length)
        ?? games.FirstOrDefault(g => exe.Equals(g.Exe, StringComparison.OrdinalIgnoreCase));

    /// <summary>What the play log knows about it: minutes, and when it was last played.</summary>
    public static (double Minutes, DateTime? Last) Played(Dictionary<string, (double Minutes, DateTime Last)> log, string name, string title)
    {
        string a = Norm(name), b = Norm(title);
        var mine = log.Where(kv => Norm(kv.Key) is { Length: >= 3 } t && (t == a || t == b)).Select(kv => kv.Value).ToList();
        return mine.Count == 0 ? (0, null) : (mine.Sum(m => m.Minutes), mine.Max(m => m.Last));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern uint PrivateExtractIconsW(string file, int index, int w, int h, nint[] icons, uint[]? ids, uint count, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);

    /// <summary>Its cover, or else its program's icon, big. Can be called from any thread.</summary>
    public static System.Windows.Media.Imaging.BitmapSource? Picture(LibraryGame? g, string? exe)
    {
        try
        {
            if (g?.Cover is { } cover && File.Exists(cover))
            {
                var b = new System.Windows.Media.Imaging.BitmapImage();
                b.BeginInit();
                b.UriSource = new Uri(cover);
                b.DecodePixelWidth = 300;
                b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                b.EndInit();
                b.Freeze();
                return b;
            }
        }
        catch (Exception) { } // a damaged picture: the icon will do
        string? from = exe ?? g?.Exe ?? (g?.Icon?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true ? g.Icon : null);
        if (from == null || !File.Exists(from)) return null;
        var icons = new nint[1];
        try
        {
            if (PrivateExtractIconsW(from, 0, 256, 256, icons, null, 1, 0) is 0 or uint.MaxValue || icons[0] == 0) return null;
            var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icons[0], System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch (Exception) { return null; }
        finally { if (icons[0] != 0) DestroyIcon(icons[0]); }
    }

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
                if (Native.ExePath(p.Id) is not { } path) continue; // also of games with an anti-cheat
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
                    Launch = "steam://rungameid/" + id, Cover = SteamArt(cache, id, "library_capsule.jpg", "library_600x900.jpg", "library_header.jpg", "header.jpg"), Hero = SteamArt(cache, id, "library_hero.jpg"),
                };
                if (long.TryParse(V("SizeOnDisk"), out long size)) g.SizeBytes = size;
                if (long.TryParse(V("LastPlayed"), out long lp) && lp > 0) g.LastPlayed = DateTimeOffset.FromUnixTimeSeconds(lp).LocalDateTime;
                g.Missing = !Directory.Exists(g.Dir);
                if (!g.Missing && int.TryParse(V("StateFlags"), out int state) && (state & 4) != 0) g.Installed = Came(g.Dir); // 4: all of it is there
                yield return g;
            }
        }
    }

    /// <summary>The first of these pictures that Steam keeps for a game. Steam fetches them itself, with the game.</summary>
    static string? SteamArt(string cache, string id, params string[] names)
    {
        foreach (var name in names)
            if (File.Exists(Path.Combine(cache, $"{id}_{name}"))) return Path.Combine(cache, $"{id}_{name}");
        string folder = Path.Combine(cache, id);
        if (!Directory.Exists(folder)) return null;
        try
        {
            foreach (var want in names)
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
