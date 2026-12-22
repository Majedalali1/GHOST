using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameHUD;

/// <summary>A game's save folder and its backups.</summary>
public sealed class SaveTarget
{
    public LibraryGame Game = null!;
    public string Folder = "";
    public bool ByHand;
    public long Size;
    public List<(string Zip, DateTime When, long Size, string Why)> Backups = new();
    public string Key => Game.Key;
}

/// <summary>
/// Copies of games' save files (zip per copy) in Documents\GameHUD Save Backups: automatically when a game
/// starts, or by hand, and put back with one click. The newest copies are kept, older ones are removed.
/// </summary>
public static class SaveBackups
{
    public const int Keep = 15;
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GameHUD Save Backups");
    const long MaxBytes = 1_500_000_000; // bigger than this isn't a save folder

    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static string Docs => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static List<SaveTarget> Find(IEnumerable<LibraryGame> games, Settings s)
    {
        var list = new List<SaveTarget>();
        foreach (var g in games)
        {
            string? folder = null;
            bool byHand = false;
            if (s.SaveFolders.TryGetValue(g.Key, out var custom) && Directory.Exists(custom)) { folder = custom; byHand = true; }
            else try { folder = Guess(g); } catch { }
            var t = new SaveTarget { Game = g, Folder = folder ?? "", ByHand = byHand };
            if (folder != null) t.Size = DirSize(folder);
            t.Backups = ListBackups(g);
            list.Add(t);
        }
        return list;
    }

    // ---------- finding the save folder ----------

    static string? Guess(LibraryGame g)
    {
        // Unreal Engine games: <game>\<Project>\Binaries → the saves are in <Project>\Saved\SaveGames,
        // either next to the game or in %LOCALAPPDATA%\<Project>.
        if (Directory.Exists(g.Dir))
            foreach (var sub in Directory.GetDirectories(g.Dir))
            {
                if (!Directory.Exists(Path.Combine(sub, "Binaries")) && !Directory.Exists(Path.Combine(sub, "Content"))) continue;
                string project = Path.GetFileName(sub);
                if (project.Equals("Engine", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var cand in new[] { Path.Combine(sub, "Saved", "SaveGames"), Path.Combine(Local, project, "Saved", "SaveGames") })
                    if (Usable(cand)) return cand;
            }

        // A folder named after the game in the usual places (the longest name match wins, so
        // "ELDEN RING NIGHTREIGN" picks Nightreign over EldenRing).
        var names = new[] { Norm(g.Name), Norm(Path.GetFileName(g.Dir.TrimEnd('\\'))) }.Where(n => n.Length >= 4).Distinct().ToList();
        string? best = null;
        int bestLen = 0;
        foreach (var root in new[] { Roaming, Local, Path.Combine(Profile, "AppData", "LocalLow"), Docs, Path.Combine(Docs, "My Games"), Path.Combine(Profile, "Saved Games") })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in SafeDirs(root).Concat(SafeDirs(root).SelectMany(d => Path.GetFileName(d).Length > 0 ? SafeDirs(d) : Array.Empty<string>()).Take(4000)))
            {
                string n = Norm(Path.GetFileName(dir));
                if (n.Length < 5 || n.Length <= bestLen) continue;
                if (!names.Any(x => x == n || x.Contains(n) || (n.Contains(x) && x.Length >= 6))) continue;
                string pick = Directory.Exists(Path.Combine(dir, "Saved", "SaveGames")) ? Path.Combine(dir, "Saved", "SaveGames") : dir;
                if (!Usable(pick) || LooksLikeAppData(dir) || !HasSaveFiles(pick)) continue;
                best = pick; bestLen = n.Length;
            }
        }
        if (best != null) return best;

        // Steam Cloud games keep their saves in Steam\userdata\<account>\<appid>\remote.
        if (g.Source == "Steam")
        {
            string? steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string;
            string ud = Path.Combine((steam ?? @"C:\Program Files (x86)\Steam").Replace('/', '\\'), "userdata");
            if (Directory.Exists(ud))
                return SafeDirs(ud).Select(a => Path.Combine(a, g.Id, "remote")).Where(Usable)
                    .OrderByDescending(Directory.GetLastWriteTime).FirstOrDefault();
        }
        return null;
    }

    static bool LooksLikeAppData(string dir) =>
        Regex.IsMatch(Path.GetFileName(dir), "^(Microsoft|Google|NVIDIA|AMD|Steam|Packages|Temp|cache|Programs|EpicGamesLauncher|Ubisoft Game Launcher|EADesktop|Electronic Arts)$", RegexOptions.IgnoreCase);

    static bool Usable(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return false;
            if (!SaveFiles(dir).Any()) return false;
            return DirSize(dir) is > 0 and < MaxBytes;
        }
        catch { return false; }
    }

    /// <summary>Caches, logs and crash reports live next to saves; they're not worth copying.</summary>
    static readonly Regex JunkDir = new(@"^(cache|caches|httpcache|webcache|gpucache|code cache|shadercache|shaders?|pipelinecache|logs?|crash.*|krash|.*crashes|dumps?|temp|tmp|photon|psohotfix|webview.*|cef.*)$", RegexOptions.IgnoreCase);

    /// <summary>The files worth copying: everything under the folder except caches/logs.</summary>
    static IEnumerable<string> SaveFiles(string dir) =>
        Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(f => !Path.GetRelativePath(dir, Path.GetDirectoryName(f)!).Split('\\').Any(seg => JunkDir.IsMatch(seg)));

    /// <summary>A folder found by name only counts if it really holds saves.</summary>
    static bool HasSaveFiles(string dir) =>
        SaveFiles(dir).Take(500).Any(f => Regex.IsMatch(f, @"\.(sav|save|sl2|ess|savx|slot|sav\d*)$|\\save", RegexOptions.IgnoreCase));

    static string[] SafeDirs(string d) { try { return Directory.GetDirectories(d); } catch { return Array.Empty<string>(); } }

    static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N}]", "");

    public static long DirSize(string dir)
    {
        try { return SaveFiles(dir).Sum(f => new FileInfo(f).Length); }
        catch { return 0; }
    }

    // ---------- copies ----------

    static string GameDir(LibraryGame g) => Path.Combine(Root, Regex.Replace(g.Name, @"[\\/:*?""<>|™®]", "").Trim());

    public static List<(string Zip, DateTime When, long Size, string Why)> ListBackups(LibraryGame g)
    {
        string dir = GameDir(g);
        if (!Directory.Exists(dir)) return new();
        return new DirectoryInfo(dir).GetFiles("*.zip").OrderByDescending(f => f.CreationTime)
            .Select(f =>
            {
                var m = Regex.Match(f.Name, @"^\d{4}-\d\d-\d\d_\d{4}(?:\d\d)?\s*(.*)\.zip$");
                return (f.FullName, f.CreationTime, f.Length, m.Success ? m.Groups[1].Value.Trim() : "");
            }).ToList();
    }

    /// <summary>Zips the save folder. Returns the zip's path.</summary>
    public static string Backup(SaveTarget t, string why)
    {
        if (!Directory.Exists(t.Folder)) throw new DirectoryNotFoundException(Tr("مجلد الحفظ مو موجود"));
        string dir = GameDir(t.Game);
        Directory.CreateDirectory(dir);
        string zip = Path.Combine(dir, $"{DateTime.Now:yyyy-MM-dd_HHmmss} {why}.zip".Replace("  ", " "));
        // Copy file by file with shared read, so a game that has its save open doesn't block the copy.
        using (var fs = new FileStream(zip, FileMode.CreateNew))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
            foreach (var file in SaveFiles(t.Folder))
            {
                try
                {
                    using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var entry = archive.CreateEntry(Path.GetRelativePath(t.Folder, file).Replace('\\', '/'), CompressionLevel.Optimal);
                    entry.LastWriteTime = File.GetLastWriteTime(file);
                    using var dst = entry.Open();
                    src.CopyTo(dst);
                }
                catch { }
            }
        Prune(t.Game);
        t.Backups = ListBackups(t.Game);
        return zip;
    }

    static void Prune(LibraryGame g)
    {
        foreach (var old in ListBackups(g).Skip(Keep))
            try { File.Delete(old.Zip); } catch { }
    }

    /// <summary>
    /// Puts a copy back: first a fresh copy of what's there now ("قبل الاسترجاع"), then the folder is emptied
    /// and the copy unpacked into it. The game must be closed.
    /// </summary>
    public static void Restore(SaveTarget t, string zip)
    {
        if (!File.Exists(zip)) throw new FileNotFoundException(Tr("النسخة مو موجودة"));
        Directory.CreateDirectory(t.Folder);
        if (SaveFiles(t.Folder).Any()) Backup(t, Tr("قبل الاسترجاع"));
        foreach (var f in SaveFiles(t.Folder).ToList()) File.Delete(f);
        ZipFile.ExtractToDirectory(zip, t.Folder, true);
        t.Size = DirSize(t.Folder);
    }

    public static string Size(long b) => b >= 1 << 30 ? $"{b / 1073741824.0:0.0} GB" : b >= 1 << 20 ? $"{b / 1048576.0:0.#} MB" : $"{Math.Max(1, b / 1024)} KB";
}
