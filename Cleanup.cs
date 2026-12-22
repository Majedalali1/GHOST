using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameHUD;

/// <summary>Something that can be cleaned, with how much it would free.</summary>
public sealed class CleanItem
{
    public string Id = "";
    public string Name = "";
    public string Hint = "";
    public long Size;
    public bool Default;
    /// <summary>Goes to the Recycle Bin instead of being deleted (left-over folders).</summary>
    public bool ToRecycleBin;
    internal Func<long> Clean = () => 0;
}

/// <summary>
/// The usual clean-up (what IObit/CCleaner do, without the scare tactics): temp files, Windows Update's
/// download cache, crash dumps, NVIDIA's old installers, the Recycle Bin, and folders left behind by
/// uninstalled programs (those go to the Recycle Bin, so nothing is lost by mistake).
/// Files in use are skipped.
/// </summary>
public static class Cleanup
{
    static string Win => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    public static List<CleanItem> Scan()
    {
        var items = new List<CleanItem>();
        void Folders(string id, string name, string hint, bool def, TimeSpan minAge, params string[] dirs)
        {
            var existing = dirs.Where(Directory.Exists).ToArray();
            long size = existing.Sum(d => Measure(d, minAge));
            if (size <= 0) return;
            items.Add(new CleanItem { Id = id, Name = name, Hint = hint, Size = size, Default = def, Clean = () => existing.Sum(d => DeleteContents(d, minAge)) });
        }

        Folders("temp", Tr("الملفات المؤقتة"), Tr("اللي إلها أكتر من يوم، بتتعمل وبتتنسى من البرامج والتثبيتات"), true, TimeSpan.FromDays(1),
            Path.GetTempPath(), Path.Combine(Win, "Temp"));
        Folders("wu", Tr("كاش تحديثات ويندوز"), Tr("ملفات التحديثات بعد ما تنزلت وتثبتت"), true, TimeSpan.FromDays(2),
            Path.Combine(Win, "SoftwareDistribution", "Download"));
        Folders("dumps", Tr("تقارير الأعطال"), Tr("ملفات بتنعمل لما برنامج أو ويندوز يعلّق"), true, TimeSpan.Zero,
            Path.Combine(Local, "CrashDumps"), Path.Combine(Win, "Minidump"), Path.Combine(Win, "LiveKernelReports"),
            Path.Combine(ProgramData, "Microsoft", "Windows", "WER", "ReportArchive"), Path.Combine(ProgramData, "Microsoft", "Windows", "WER", "ReportQueue"));
        Folders("nvidia", Tr("تثبيتات NVIDIA القديمة"), Tr("نسخ التعريفات بعد ما تثبتت"), true, TimeSpan.FromDays(1),
            Path.Combine(ProgramData, "NVIDIA Corporation", "Downloader"), @"C:\NVIDIA");
        Folders("logs", Tr("سجلات ويندوز القديمة"), Tr("ملفات .log وتقارير التثبيت"), false, TimeSpan.FromDays(7),
            Path.Combine(Win, "Logs", "CBS"), Path.Combine(Win, "Panther"));

        long bin = RecycleBinSize();
        if (bin > 0)
            items.Add(new CleanItem { Id = "bin", Name = Tr("سلة المحذوفات"), Hint = Tr("بتنمسح نهائياً، ما بترجع"), Size = bin, Default = false, Clean = EmptyRecycleBin });

        foreach (var (dir, size) in Leftovers())
        {
            string d = dir;
            items.Add(new CleanItem
            {
                Id = "left:" + d, Name = Tr("بقايا: ") + Path.GetFileName(d), Hint = d + Tr(" · برنامجها مو مثبّت، بتروح عالسلة"), Size = size, Default = false, ToRecycleBin = true,
                Clean = () => { long s = Measure(d, TimeSpan.Zero); Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(d, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); return s; },
            });
        }
        return items;
    }

    static long Measure(string dir, TimeSpan minAge)
    {
        var cutoff = DateTime.Now - minAge;
        try
        {
            return new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Where(f => f.LastWriteTime <= cutoff).Sum(f => f.Length);
        }
        catch { return 0; }
    }

    /// <summary>Deletes what's old enough and not in use; empty folders after. Returns bytes freed.</summary>
    static long DeleteContents(string dir, TimeSpan minAge)
    {
        var cutoff = DateTime.Now - minAge;
        long freed = 0;
        IEnumerable<FileInfo> files;
        try { files = new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).ToList(); }
        catch { return 0; }
        foreach (var f in files)
        {
            if (f.LastWriteTime > cutoff) continue;
            try { long len = f.Length; f.Attributes = FileAttributes.Normal; f.Delete(); freed += len; } catch { }
        }
        try
        {
            foreach (var sub in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                try { if (!Directory.EnumerateFileSystemEntries(sub).Any()) Directory.Delete(sub); } catch { }
        }
        catch { }
        return freed;
    }

    // ---------- Recycle Bin ----------

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);

    static long RecycleBinSize()
    {
        var i = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref i) == 0 ? i.i64Size : 0;
    }

    static long EmptyRecycleBin()
    {
        long size = RecycleBinSize();
        SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4); // no confirmation, no progress, no sound
        return size - RecycleBinSize();
    }

    // ---------- folders left behind by uninstalled programs ----------

    static readonly Regex Keep = new(@"^(Microsoft.*|Windows.*|Common Files|Internet Explorer|Reference Assemblies|MSBuild|dotnet|Package Cache|Packages|NVIDIA.*|AMD|ATI.*|Intel|Realtek|ASUS|ModifiableWindowsApps|WindowsApps|Uninstall Information|USOShared|USOPrivate|ssh|regid.*|Application Verifier|Steam|Epic Games|EA Games|Electronic Arts|Ubisoft|Rockstar Games|GOG Galaxy|GameHUD|PawnIO|Git|nodejs|Python.*|Docker|VS Code|IIS.*|Mozilla Maintenance Service|Google|Lian-Li|LianLi|OpenRGB|Origin|Battle\.net|Riot.*|Proton|WinRAR|7-Zip|VideoLAN|obs-studio|Blackmagic Design|Adobe|Thermalright|Package.*|SoftwareDistribution|Comms|Desktop|Templates|Start Menu|Documents|Application Data|Default.*|regid)$", RegexOptions.IgnoreCase);

    /// <summary>
    /// Folders in Program Files / ProgramData that no installed program, service or running process points at,
    /// and that hold no program of their own any more (an uninstaller at most).
    /// </summary>
    static List<(string Dir, long Size)> Leftovers()
    {
        var known = new List<string>();
        var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        foreach (var (root, path) in new[] { (hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"), (hklm, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"), (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall") })
        {
            using var k = root.OpenSubKey(path);
            if (k == null) continue;
            foreach (var sub in k.GetSubKeyNames())
            {
                using var e = k.OpenSubKey(sub);
                if (e == null) continue;
                foreach (var v in new[] { "InstallLocation", "DisplayIcon", "UninstallString", "DisplayName", "Publisher" })
                    if (e.GetValue(v) is string sv && sv.Length > 2) known.Add(sv.ToLowerInvariant());
            }
        }
        using (var svc = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
            if (svc != null)
                foreach (var name in svc.GetSubKeyNames())
                    try { using var s = svc.OpenSubKey(name); if (s?.GetValue("ImagePath") is string ip) known.Add(ip.ToLowerInvariant()); } catch { }
        foreach (var p in Process.GetProcesses())
            using (p) try { if (p.MainModule?.FileName is { } f) known.Add(f.ToLowerInvariant()); } catch { }

        var result = new List<(string, long)>();
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), ProgramData })
        {
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); } catch { continue; }
            foreach (var d in dirs)
            {
                string name = Path.GetFileName(d);
                if (Keep.IsMatch(name) || name.StartsWith('.') || name.StartsWith('{')) continue;
                string low = d.ToLowerInvariant() + "\\", lname = name.ToLowerInvariant();
                if (known.Any(k => k.Contains(low) || k.Contains(lname))) continue;
                try
                {
                    var info = new DirectoryInfo(d);
                    if ((info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0) continue;
                    var exes = info.EnumerateFiles("*.exe", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 })
                        .Where(f => !Regex.IsMatch(f.Name, "unins|uninst|setup|update", RegexOptions.IgnoreCase)).Take(1).Any();
                    if (exes) continue;
                    long size = Measure(d, TimeSpan.Zero);
                    if (size < 1_000_000) continue; // not worth listing
                    result.Add((d, size));
                }
                catch { }
            }
        }
        return result;
    }

    /// <summary>Cleans the chosen items; returns (bytes freed, lines for the report).</summary>
    public static (long Freed, List<string> Report) Run(IEnumerable<CleanItem> chosen)
    {
        long total = 0;
        var report = new List<string>();
        foreach (var it in chosen)
        {
            try
            {
                long f = it.Clean();
                total += f;
                report.Add($"✓ {it.Name}: {SaveBackups.Size(f)}" + (f < it.Size * 0.9 ? Tr(" (الباقي مستعمل هلق)") : ""));
            }
            catch (Exception ex) { report.Add($"✗ {it.Name}: {ex.Message}"); }
        }
        return (total, report);
    }
}
