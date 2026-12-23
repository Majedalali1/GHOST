using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace GameHUD;

/// <summary>A program Windows starts at sign-in (Run keys and Startup folders).</summary>
public sealed class StartupItem
{
    public string Name = "";
    public string Command = "";
    public string? ExePath;
    public string Where = "";
    public bool Enabled;
    public long RamBytes;
    /// <summary>Its program was uninstalled: the entry is left-over junk.</summary>
    public bool Broken;
    /// <summary>A scheduled task that runs at sign-in/boot (path in Task Scheduler), not a Run entry.</summary>
    public string? TaskPath;
    internal RegistryKey Root = Registry.CurrentUser;
    internal string RunPath = "";
    internal string ApprovedPath = "";
    internal string ApprovedName = "";
}

/// <summary>
/// Startup apps, managed exactly the way Task Manager's "Startup apps" tab does it (StartupApproved),
/// so switching one off is fully reversible and nothing is deleted.
/// </summary>
public static class StartupApps
{
    const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static List<StartupItem> List()
    {
        var items = new List<StartupItem>();
        var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        ReadRun(items, Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run", Tr("للمستخدم"));
        ReadRun(items, hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Run", Tr("لكل المستخدمين"));
        ReadRun(items, hklm, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32", Tr("لكل المستخدمين"));
        ReadFolder(items, Registry.CurrentUser, Environment.GetFolderPath(Environment.SpecialFolder.Startup), Tr("مجلد Startup"));
        ReadFolder(items, hklm, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Tr("مجلد Startup العام"));
        try { ReadTasks(items); } catch { }
        foreach (var it in items)
            it.Broken = it.ExePath != null && it.ExePath.Contains('\\') && !File.Exists(it.ExePath)
                        && !it.ExePath.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase);

        // How heavy each one is right now (if it's running).
        var ram = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p)
                try { ram[p.ProcessName] = ram.GetValueOrDefault(p.ProcessName) + p.WorkingSet64; } catch { }
        foreach (var it in items)
            if (it.ExePath != null) it.RamBytes = ram.GetValueOrDefault(Path.GetFileNameWithoutExtension(it.ExePath));

        return items.Where(i => !i.Name.Contains("GameHUD", StringComparison.OrdinalIgnoreCase) && !i.Name.Contains("Vitrio", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(i => i.Enabled).ThenByDescending(i => i.RamBytes).ToList();
    }

    static void ReadRun(List<StartupItem> items, RegistryKey root, string path, string approvedKey, string where)
    {
        using var k = root.OpenSubKey(path);
        if (k == null) return;
        foreach (var name in k.GetValueNames())
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            string cmd = k.GetValue(name)?.ToString() ?? "";
            items.Add(new StartupItem
            {
                Name = name, Command = cmd, ExePath = ExeFrom(cmd), Where = where,
                Root = root, RunPath = path, ApprovedPath = Approved + approvedKey, ApprovedName = name,
                Enabled = IsEnabled(root, Approved + approvedKey, name),
            });
        }
    }

    static void ReadFolder(List<StartupItem> items, RegistryKey root, string folder, string where)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.GetFiles(folder).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
        {
            string name = Path.GetFileName(file);
            items.Add(new StartupItem
            {
                Name = Path.GetFileNameWithoutExtension(file), Command = file, ExePath = ShortcutTarget(file) ?? file, Where = where,
                Root = root, ApprovedPath = Approved + "StartupFolder", ApprovedName = name,
                Enabled = IsEnabled(root, Approved + "StartupFolder", name),
            });
        }
    }

    /// <summary>Non-Microsoft scheduled tasks that start at sign-in or boot (where many apps hide their autostart).</summary>
    static void ReadTasks(List<StartupItem> items)
    {
        var t = Type.GetTypeFromProgID("Schedule.Service");
        if (t == null) return;
        dynamic svc = Activator.CreateInstance(t)!;
        svc.Connect();
        void Walk(dynamic folder)
        {
            string fp = folder.Path;
            if (fp.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase)) return;
            foreach (dynamic task in folder.GetTasks(1 /* include hidden */))
            {
                try
                {
                    string name = task.Name;
                    if (name.Contains("GameHUD", StringComparison.OrdinalIgnoreCase) || name.Contains("Vitrio", StringComparison.OrdinalIgnoreCase)) continue;
                    dynamic def = task.Definition;
                    bool atStart = false;
                    foreach (dynamic trig in def.Triggers)
                    {
                        int type = trig.Type;
                        if (type is 8 or 9) atStart = true; // boot, logon
                    }
                    if (!atStart) continue;
                    string cmd = "";
                    foreach (dynamic a in def.Actions)
                        if ((int)a.Type == 0) { cmd = ((string)a.Path).Trim('"') + " " + (a.Arguments as string ?? ""); break; }
                    if (cmd == "") continue;
                    items.Add(new StartupItem
                    {
                        Name = name, Command = cmd.Trim(), ExePath = ExeFrom(cmd), Where = Tr("مهمة مجدولة"), Enabled = task.Enabled, TaskPath = task.Path,
                    });
                }
                catch { }
            }
            foreach (dynamic sub in folder.GetFolders(0)) Walk(sub);
        }
        Walk(svc.GetFolder(@"\"));
    }

    /// <summary>No entry = on; first byte even (02/06) = on, odd (03) = switched off.</summary>
    static bool IsEnabled(RegistryKey root, string path, string name)
    {
        using var k = root.OpenSubKey(path);
        return k?.GetValue(name) is not byte[] b || b.Length == 0 || (b[0] & 1) == 0;
    }

    public static void SetEnabled(StartupItem item, bool enabled)
    {
        if (item.TaskPath != null)
        {
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
            svc.Connect();
            dynamic task = svc.GetFolder(@"\").GetTask(item.TaskPath);
            task.Enabled = enabled;
            item.Enabled = enabled;
            return;
        }
        using var k = item.Root.CreateSubKey(item.ApprovedPath, true);
        var data = new byte[12];
        data[0] = enabled ? (byte)0x02 : (byte)0x03;
        if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
        k.SetValue(item.ApprovedName, data, RegistryValueKind.Binary);
        item.Enabled = enabled;
    }

    /// <summary>
    /// Removes a left-over entry whose program is gone (only those: a working program is only ever switched off).
    /// Returns a line saying what was removed, so it can be put back by hand if ever needed.
    /// </summary>
    public static string Remove(StartupItem item)
    {
        if (!item.Broken) throw new InvalidOperationException(Tr("البرنامج موجود؛ طفّيه بدل ما تمسحه."));
        if (item.TaskPath != null)
        {
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
            svc.Connect();
            string path = item.TaskPath;
            int cut = path.LastIndexOf('\\');
            svc.GetFolder(cut <= 0 ? @"\" : path[..cut]).DeleteTask(path[(cut + 1)..], 0);
        }
        else if (item.RunPath != "")
        {
            using (var k = item.Root.OpenSubKey(item.RunPath, true)) k?.DeleteValue(item.Name, false);
            using (var a = item.Root.OpenSubKey(item.ApprovedPath, true)) a?.DeleteValue(item.ApprovedName, false);
        }
        else if (File.Exists(item.Command)) File.Delete(item.Command);
        Log(item);
        return Tf($"انمسح «{item.Name}» ({item.Command})");
    }

    static void Log(StartupItem item)
    {
        try { File.AppendAllText(Path.Combine(Settings.Dir, "startup-removed.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm} | {item.Where} | {item.Name} | {item.Command}{Environment.NewLine}"); }
        catch { }
    }

    static string? ExeFrom(string cmd)
    {
        cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
        if (cmd.StartsWith('"')) { int end = cmd.IndexOf('"', 1); return end > 1 ? cmd[1..end] : null; }
        int exe = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? cmd[..(exe + 4)] : cmd.Split(' ')[0];
    }

    static string? ShortcutTarget(string lnk)
    {
        if (!lnk.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return null;
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic sc = shell.CreateShortcut(lnk);
            string target = sc.TargetPath;
            return string.IsNullOrEmpty(target) ? null : target;
        }
        catch { return null; }
    }
}

/// <summary>
/// Clears the graphics driver's compiled-shader caches. After a driver update old caches can cause
/// stutter; games simply rebuild them (the first minutes may load a little slower).
/// </summary>
public static class ShaderCache
{
    static IEnumerable<string> Folders()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string localLow = Path.Combine(Path.GetDirectoryName(local)!, "LocalLow");
        return new[]
        {
            Path.Combine(local, "NVIDIA", "DXCache"), Path.Combine(local, "NVIDIA", "GLCache"),
            Path.Combine(localLow, "NVIDIA", "PerDriverVersion", "DXCache"), Path.Combine(localLow, "NVIDIA", "PerDriverVersion", "GLCache"),
            Path.Combine(local, "D3DSCache"),
            Path.Combine(local, "AMD", "DxCache"), Path.Combine(local, "AMD", "DxcCache"), Path.Combine(local, "AMD", "VkCache"), Path.Combine(local, "AMD", "GLCache"),
            Path.Combine(localLow, "Intel", "ShaderCache"),
        }.Where(Directory.Exists);
    }

    public static long Size() =>
        Folders().Sum(d =>
        {
            try { return new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); }
            catch { return 0L; }
        });

    /// <summary>Deletes what isn't in use. Returns (bytes freed, files skipped because a game/driver has them open).</summary>
    public static (long Freed, int Skipped) Clean()
    {
        long freed = 0;
        int skipped = 0;
        foreach (var dir in Folders())
        {
            IEnumerable<FileInfo> files;
            try { files = new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).ToList(); }
            catch { continue; }
            foreach (var f in files)
            {
                try { long len = f.Length; f.Delete(); freed += len; }
                catch { skipped++; }
            }
        }
        return (freed, skipped);
    }

    /// <summary>The discrete GPU's driver version, to notice driver updates.</summary>
    public static string? GpuDriverVersion()
    {
        try
        {
            using var q = new System.Management.ManagementObjectSearcher("SELECT Name, DriverVersion FROM Win32_VideoController");
            foreach (System.Management.ManagementObject o in q.Get())
            {
                string name = o["Name"]?.ToString() ?? "";
                if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon RX", StringComparison.OrdinalIgnoreCase) || name.Contains("Arc", StringComparison.OrdinalIgnoreCase))
                    return o["DriverVersion"]?.ToString();
            }
        }
        catch { }
        return null;
    }
}
