using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameHUD;

public enum CheckLevel { Ok, Info, Warn }

public sealed class CheckResult
{
    public string Title = "";
    public string Detail = "";
    public CheckLevel Level;
    public string? FixLabel;
    /// <summary>Applies the fix; returns a short result message.</summary>
    public Func<string>? Fix;
}

/// <summary>
/// One-click check of the settings that really change game performance. Fixes are only offered where they
/// are safe and reversible; anything risky (BIOS, security features) is explained instead.
/// </summary>
public static class SystemCheck
{
    static readonly Regex IntegratedGpu = new(@"Radeon\(TM\) Graphics|Radeon Graphics|UHD Graphics|Iris|Intel\(R\) Graphics|Vega \d+ Graphics", RegexOptions.IgnoreCase);
    static readonly Regex DiscreteGpu = new(@"NVIDIA|GeForce|Radeon RX|Radeon Pro|Arc ", RegexOptions.IgnoreCase);

    public static List<CheckResult> Run(Settings s, NetSnapshot net, bool pawnIo)
    {
        var list = new List<CheckResult>();
        void Add(Func<CheckResult?> check)
        {
            try { if (check() is { } r) list.Add(r); } catch { }
        }
        Add(CheckDisplayAdapter);
        foreach (var r in CheckRefreshRates()) list.Add(r);
        Add(CheckRam);
        Add(CheckPowerPlan);
        Add(CheckGameMode);
        Add(CheckGameBarRecording);
        Add(CheckHags);
        Add(() => CheckGameDrives(s));
        Add(CheckDiskSpace);
        Add(CheckGpuDriver);
        Add(CheckMemoryIntegrity);
        Add(() => CheckNetwork(net));
        if (!pawnIo)
            list.Add(new CheckResult { Level = CheckLevel.Info, Title = Tr("حرارة المعالج مش ظاهرة"), Detail = Tr("محتاج تعريف PawnIO المجاني (pawnio.eu) لقراءة حرارة وطاقة المعالج.") });
        return list.OrderByDescending(r => r.Level).ToList();
    }

    // ---------- Display ----------

    static List<(string Device, string Adapter)> AttachedDisplays()
    {
        var result = new List<(string, string)>();
        var dd = new Native.DISPLAY_DEVICE { cb = Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
        for (uint i = 0; Native.EnumDisplayDevices(null, i, ref dd, 0); i++)
        {
            if ((dd.StateFlags & Native.DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0) result.Add((dd.DeviceName, dd.DeviceString));
            dd.cb = Marshal.SizeOf<Native.DISPLAY_DEVICE>();
        }
        return result;
    }

    static bool IsLaptop()
    {
        try
        {
            using var q = new ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure");
            foreach (ManagementObject o in q.Get())
                if (o["ChassisTypes"] is ushort[] types && types.Any(t => t is 8 or 9 or 10 or 14 or 30 or 31 or 32)) return true;
        }
        catch { }
        return false;
    }

    static CheckResult? CheckDisplayAdapter()
    {
        var displays = AttachedDisplays();
        var gpus = new List<string>();
        using (var q = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
            foreach (ManagementObject o in q.Get()) gpus.Add(o["Name"]?.ToString() ?? "");
        var discrete = gpus.FirstOrDefault(g => DiscreteGpu.IsMatch(g) && !IntegratedGpu.IsMatch(g));
        if (discrete == null || displays.Count == 0) return null;

        bool anyOnDiscrete = displays.Any(d => !IntegratedGpu.IsMatch(d.Adapter));
        if (anyOnDiscrete)
            return new CheckResult { Level = CheckLevel.Ok, Title = Tr("الشاشة موصولة على كرت الشاشة"), Detail = Tf($"{HardwareService.ShortGpu(discrete)} هو اللي عم يشغّل الشاشة.") };
        if (IsLaptop())
            return new CheckResult { Level = CheckLevel.Info, Title = Tr("لابتوب بكرتين"), Detail = Tr("الشاشة على كرت المعالج وهاد طبيعي باللابتوب. تأكد من إعدادات NVIDIA/AMD إنه الألعاب شغّالة على الكرت القوي.") };
        return new CheckResult
        {
            Level = CheckLevel.Warn,
            Title = Tr("الشاشة موصولة على اللوحة الأم مش على كرت الشاشة!"),
            Detail = Tf($"كيبل الشاشة لازم يكون بمداخل كرت {HardwareService.ShortGpu(discrete)} (تحت، بالقطعة الطويلة) مش بمداخل اللوحة الأم (فوق). هالغلطة لحالها ممكن تاكل نص الأداء أو أكتر."),
        };
    }

    static IEnumerable<CheckResult> CheckRefreshRates()
    {
        foreach (var (device, adapter) in AttachedDisplays())
        {
            var cur = new Native.DEVMODE { dmSize = (short)Marshal.SizeOf<Native.DEVMODE>() };
            if (!Native.EnumDisplaySettings(device, Native.ENUM_CURRENT_SETTINGS, ref cur)) continue;
            Native.DEVMODE best = cur;
            var dm = new Native.DEVMODE { dmSize = (short)Marshal.SizeOf<Native.DEVMODE>() };
            for (int i = 0; Native.EnumDisplaySettings(device, i, ref dm); i++)
            {
                if (dm.dmPelsWidth == cur.dmPelsWidth && dm.dmPelsHeight == cur.dmPelsHeight && dm.dmBitsPerPel == cur.dmBitsPerPel
                    && dm.dmDisplayFrequency > best.dmDisplayFrequency)
                    best = dm;
                dm.dmSize = (short)Marshal.SizeOf<Native.DEVMODE>();
            }
            string res = $"{cur.dmPelsWidth}×{cur.dmPelsHeight}";
            if (best.dmDisplayFrequency <= cur.dmDisplayFrequency)
            {
                yield return new CheckResult { Level = CheckLevel.Ok, Title = Tf($"الشاشة على أعلى سرعة ({cur.dmDisplayFrequency}Hz)"), Detail = Tf($"{res} على {cur.dmDisplayFrequency}Hz.") };
                continue;
            }
            int target = best.dmDisplayFrequency;
            var mode = best;
            yield return new CheckResult
            {
                Level = CheckLevel.Warn,
                Title = Tf($"الشاشة شغّالة {cur.dmDisplayFrequency}Hz وهي بتدعم {target}Hz"),
                Detail = Tf($"يعني مهما طلّع الكرت فريمات، إنت بتشوف {cur.dmDisplayFrequency} بالثانية بس. خليها {target}Hz لتحس بالنعومة."),
                FixLabel = Tf($"خليها {target}Hz"),
                Fix = () =>
                {
                    mode.dmFields = Native.DM_DISPLAYFREQUENCY;
                    int rc = Native.ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, Native.CDS_UPDATEREGISTRY, IntPtr.Zero);
                    return rc == 0 ? Tf($"صارت الشاشة {target}Hz ✅") : Tr("ما زبط التغيير. غيّرها من إعدادات العرض ← العرض المتقدم.");
                },
            };
        }
    }

    // ---------- Memory / power ----------

    static CheckResult? CheckRam()
    {
        int configured = 0, type = 0;
        using (var q = new ManagementObjectSearcher("SELECT ConfiguredClockSpeed, SMBIOSMemoryType FROM Win32_PhysicalMemory"))
            foreach (ManagementObject o in q.Get())
            {
                configured = Math.Max(configured, Convert.ToInt32(o["ConfiguredClockSpeed"] ?? 0));
                type = Convert.ToInt32(o["SMBIOSMemoryType"] ?? 0);
            }
        if (configured == 0) return null;
        bool ddr5 = type == 34, ddr4 = type == 26;
        bool lowish = (ddr5 && configured <= 5600) || (ddr4 && configured <= 2666);
        string kind = ddr5 ? "DDR5" : ddr4 ? "DDR4" : Tr("الرام");
        if (!lowish)
            return new CheckResult { Level = CheckLevel.Ok, Title = Tf($"الرام شغّالة على سرعتها ({configured} MT/s)"), Detail = Tf($"{kind} مع EXPO/XMP مفعّل.") };
        return new CheckResult
        {
            Level = CheckLevel.Info,
            Title = Tf($"الرام على {configured} MT/s — ممكن EXPO/XMP مطفي"),
            Detail = Tf($"إذا رامك مكتوب عليها سرعة أعلى، فعّل EXPO (AMD) أو XMP (Intel) من الـBIOS. بيعطي 5-15% فريمات زيادة خصوصاً مع Ryzen. ما فينا نفعّله من ويندوز."),
        };
    }

    static (int Code, string Output) Run(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
        using var p = Process.Start(psi)!;
        string o = p.StandardOutput.ReadToEnd();
        p.WaitForExit(5000);
        return (p.ExitCode, o);
    }

    static string? GuidIn(string s) => Regex.Match(s, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}").Value is { Length: > 0 } g ? g : null;

    static CheckResult? CheckPowerPlan()
    {
        var active = Run("powercfg", "/getactivescheme").Output;
        string? activeGuid = GuidIn(active);
        string name = Regex.Match(active, @"\((.+)\)").Groups[1].Value;
        string? saver = GuidIn(Run("powercfg", "/query SCHEME_MAX").Output.Split('\n').FirstOrDefault() ?? "");
        if (activeGuid != null && activeGuid.Equals(saver, StringComparison.OrdinalIgnoreCase))
            return new CheckResult
            {
                Level = CheckLevel.Warn,
                Title = Tr("الجهاز على وضع توفير الطاقة"),
                Detail = Tr("هالوضع بيخفّف سرعة المعالج والكرت. للألعاب خليه على «متوازن» أو «أداء عالي»."),
                FixLabel = Tr("حطّه على أداء عالي"),
                Fix = () =>
                {
                    var rc = Run("powercfg", "/setactive SCHEME_MIN").Code;
                    if (rc != 0) rc = Run("powercfg", "/setactive SCHEME_BALANCED").Code;
                    return rc == 0 ? Tr("تم ✅") : Tr("ما زبط، غيّرها من إعدادات الطاقة.");
                },
            };
        return new CheckResult { Level = CheckLevel.Ok, Title = Tr("خطة الطاقة مناسبة"), Detail = name.Length > 0 ? name : Tr("مش على توفير الطاقة.") };
    }

    // ---------- Windows gaming settings ----------

    static int? RegInt(RegistryKey root, string path, string name)
    {
        using var k = root.OpenSubKey(path);
        return k?.GetValue(name) is int v ? v : null;
    }

    static string SetReg(RegistryKey root, string path, string name, int value)
    {
        using var k = root.CreateSubKey(path, true);
        k.SetValue(name, value, RegistryValueKind.DWord);
        return Tr("تم ✅");
    }

    static CheckResult CheckGameMode()
    {
        if (RegInt(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled") == 0)
            return new CheckResult
            {
                Level = CheckLevel.Warn,
                Title = Tr("وضع الألعاب بويندوز (Game Mode) مطفي"),
                Detail = Tr("بيخلي ويندوز يعطي اللعبة الأولوية ويأجّل التحديثات وقت اللعب."),
                FixLabel = Tr("شغّله"),
                Fix = () => SetReg(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1),
            };
        return new CheckResult { Level = CheckLevel.Ok, Title = Tr("وضع الألعاب بويندوز شغّال"), Detail = Tr("Game Mode مفعّل.") };
    }

    static CheckResult CheckGameBarRecording()
    {
        const string path = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
        if (RegInt(Registry.CurrentUser, path, "HistoricalCaptureEnabled") == 1)
            return new CheckResult
            {
                Level = CheckLevel.Warn,
                Title = Tr("Game Bar عم يسجّل بالخلفية طول الوقت"),
                Detail = Tr("ميزة «سجّل اللي صار» بتسجّل آخر كم ثانية بشكل دائم، وبتاكل شوي فريمات وبتعمل تقطيع أحياناً. إذا ما بتستعملها طفّيها."),
                FixLabel = Tr("طفّي التسجيل بالخلفية"),
                Fix = () => SetReg(Registry.CurrentUser, path, "HistoricalCaptureEnabled", 0),
            };
        return new CheckResult { Level = CheckLevel.Ok, Title = Tr("ما في تسجيل بالخلفية"), Detail = Tr("Game Bar ما عم يسجّل إلا إذا طلبت منه.") };
    }

    static CheckResult CheckHags()
    {
        const string path = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
        int? mode = RegInt(Registry.LocalMachine, path, "HwSchMode");
        if (mode == 1)
            return new CheckResult
            {
                Level = CheckLevel.Warn,
                Title = Tr("جدولة الكرت (HAGS) مطفية"),
                Detail = Tr("كروت RTX 40/50 محتاجتها لـDLSS Frame Generation، وبتخفف التأخير شوي. بتشتغل بعد إعادة تشغيل الجهاز."),
                FixLabel = Tr("شغّلها (بدها ريستارت)"),
                Fix = () => SetReg(Registry.LocalMachine, path, "HwSchMode", 2) + Tr(" — اعمل ريستارت للجهاز لتشتغل."),
            };
        return new CheckResult { Level = CheckLevel.Ok, Title = Tr("جدولة الكرت (HAGS)"), Detail = mode == 2 ? Tr("شغّالة.") : Tr("على الإعداد الافتراضي.") };
    }

    static CheckResult? CheckMemoryIntegrity()
    {
        if (RegInt(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled") != 1) return null;
        return new CheckResult
        {
            Level = CheckLevel.Info,
            Title = Tr("Memory Integrity شغّال"),
            Detail = Tr("ميزة حماية من ويندوز. ممكن تاخد 0-5% بكم لعبة، بس ما منصح تطفيها لأنها بتحمي الجهاز، وفي ألعاب مضادّ الغش فيها بيطلبها."),
        };
    }

    // ---------- Disks ----------

    static Dictionary<char, bool> DriveIsHdd()
    {
        var result = new Dictionary<char, bool>();
        var hddDisks = new HashSet<string>();
        var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
        using (var q = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DeviceId, MediaType FROM MSFT_PhysicalDisk")))
            foreach (ManagementObject o in q.Get())
                if (Convert.ToInt32(o["MediaType"] ?? 0) == 3) hddDisks.Add(o["DeviceId"]?.ToString() ?? "");
        using (var q = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DriveLetter, DiskNumber FROM MSFT_Partition")))
            foreach (ManagementObject o in q.Get())
                if (o["DriveLetter"] is char c && c != '\0') result[char.ToUpperInvariant(c)] = hddDisks.Contains(o["DiskNumber"]?.ToString() ?? "");
                else if (o["DriveLetter"] is ushort u && u != 0) result[char.ToUpperInvariant((char)u)] = hddDisks.Contains(o["DiskNumber"]?.ToString() ?? "");
        return result;
    }

    static CheckResult? CheckGameDrives(Settings s)
    {
        var hdd = DriveIsHdd();
        if (!hdd.Values.Any(v => v)) return new CheckResult { Level = CheckLevel.Ok, Title = Tr("كل الهاردات SSD"), Detail = Tr("الألعاب بتحمّل بسرعة.") };
        var slowGames = s.RecentGames
            .Where(p => p.Length > 2 && hdd.TryGetValue(char.ToUpperInvariant(p[0]), out var isHdd) && isHdd)
            .Select(Path.GetFileNameWithoutExtension).Distinct().ToList();
        if (slowGames.Count > 0)
            return new CheckResult
            {
                Level = CheckLevel.Warn,
                Title = Tr("في ألعاب على هارد عادي (HDD)"),
                Detail = Tf($"{string.Join(Tr("، "), slowGames)} — الهارد العادي بطيء وبيعمل تقطيع وتحميل طويل. انقلها لـSSD من إعدادات المتجر (Steam: خصائص ← الملفات ← نقل)."),
            };
        var letters = string.Join(", ", hdd.Where(kv => kv.Value).Select(kv => kv.Key + ":"));
        return new CheckResult { Level = CheckLevel.Info, Title = Tf($"عندك هارد عادي ({letters})"), Detail = Tr("تمام للملفات والأفلام، بس لا تنزّل ألعاب عليه.") };
    }

    static CheckResult? CheckDiskSpace()
    {
        var full = DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed && d.IsReady && d.TotalSize > 0 && (double)d.AvailableFreeSpace / d.TotalSize < 0.10)
            .Select(d => Tf($"{d.Name.TrimEnd('\\')} ({d.AvailableFreeSpace / 1073741824.0:0} GB فاضي)")).ToList();
        if (full.Count == 0) return new CheckResult { Level = CheckLevel.Ok, Title = Tr("في مساحة كافية"), Detail = Tr("كل الهاردات فيها أكتر من 10% فاضي.") };
        return new CheckResult
        {
            Level = CheckLevel.Warn,
            Title = Tr("هارد شبه مليان"),
            Detail = Tf($"{string.Join(Tr("، "), full)}. لما يكون الهارد مليان الألعاب بتقطّع والتحديثات بتفشل. فضّي شوي."),
        };
    }

    // ---------- Driver / network ----------

    static CheckResult? CheckGpuDriver()
    {
        using var q = new ManagementObjectSearcher("SELECT Name, DriverDate, DriverVersion FROM Win32_VideoController");
        foreach (ManagementObject o in q.Get())
        {
            string name = o["Name"]?.ToString() ?? "";
            if (!DiscreteGpu.IsMatch(name) || IntegratedGpu.IsMatch(name)) continue;
            var raw = o["DriverDate"]?.ToString();
            if (raw == null) return null;
            var date = ManagementDateTimeConverter.ToDateTime(raw);
            int months = (int)((DateTime.Now - date).TotalDays / 30);
            if (months >= 6)
                return new CheckResult
                {
                    Level = CheckLevel.Info,
                    Title = Tf($"تعريف الكرت عمره {months} شهر"),
                    Detail = Tf($"التعاريف الجديدة بتصلّح مشاكل وبتحسّن أداء الألعاب الجديدة. حدّثه من {(name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? Tr("تطبيق NVIDIA") : "AMD Adrenalin")}."),
                };
            return new CheckResult { Level = CheckLevel.Ok, Title = Tr("تعريف الكرت جديد"), Detail = $"{HardwareService.ShortGpu(name)} · {date:yyyy-MM-dd}" };
        }
        return null;
    }

    static CheckResult? CheckNetwork(NetSnapshot net)
    {
        if (net.Vpn != null)
            return new CheckResult
            {
                Level = CheckLevel.Warn,
                Title = Tf($"الـVPN شغّال ({net.Vpn})"),
                Detail = Tr("كل النت عم يمرق من سيرفر الـVPN، وهاد بيزيد البينغ كتير. طفّيه وقت اللعب، أو استثني اللعبة منه (Split tunneling)."),
            };
        if (net.Wifi)
            return new CheckResult { Level = CheckLevel.Info, Title = Tr("إنت على Wi-Fi"), Detail = Tr("للألعاب الأونلاين الكيبل أثبت: بينغ أقل وبدون تقطيع مفاجئ.") };
        return new CheckResult { Level = CheckLevel.Ok, Title = Tr("النت على كيبل"), Detail = Tr("أحسن شي للألعاب.") };
    }
}
