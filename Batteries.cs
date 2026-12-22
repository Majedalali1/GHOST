using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GameHUD;

/// <summary>One wireless device's battery.</summary>
/// <param name="Kind">"mouse", "pad", "keyboard", "headset" or "other" — picks the icon.</param>
/// <param name="Pct">0–100, or null when only a rough level is known (see <paramref name="Level"/>).</param>
/// <param name="Level">Rough level text when there's no exact percent (Xbox controllers report 4 steps).</param>
public sealed record BatteryInfo(string Name, string Kind, int? Pct, string? Level, bool Charging, bool Asleep, string Source)
{
    public string Icon => Kind switch { "mouse" => "🖱", "pad" => "🎮", "keyboard" => "⌨", "headset" => "🎧", _ => "🔋" };
    /// <summary>Roughly how full, 0–100, for colors and alerts.</summary>
    public int Approx => Pct ?? Level switch { "مليانة" => 100, "متوسطة" => 60, "ضعيفة" => 20, "فاضية" => 3, _ => 50 };
    public string Text => Charging ? (Pct is int c ? $"{c}% ⚡" : Tr("عم تشحن ⚡")) : Pct is int p ? $"{p}%" : Level is { } l ? Tr(l) : "?";
}

/// <summary>
/// Battery of the mouse, controller and other wireless gear, all read-only (nothing is ever changed on a device):
///  • Attack Shark X11 (and other Xenta 1D57 receivers): the receiver announces the charge every ~2 s on its
///    vendor channel (usage page 0x0A) as 03 55 40 01 &lt;percent&gt;; 03 55 01 … means the mouse is asleep.
///  • Xbox controllers (and anything else speaking XInput wirelessly): XInputGetBatteryInformation.
///  • GameSir Nova 2 / Nova 2 Lite: "device info" request 00 01 01 on the 0xFF7A channel, battery in byte 19.
///  • Bluetooth devices whose battery Windows itself knows (the % shown in Windows Settings).
/// Other models keep their battery to their own apps; they simply don't appear.
/// </summary>
public sealed class BatteryService : IDisposable
{
    volatile BatteryInfo[] _current = Array.Empty<BatteryInfo>();
    volatile bool _stop;
    readonly Thread _thread;

    // Attack Shark: last report per receiver
    readonly object _lock = new();
    readonly Dictionary<string, (BatteryInfo Info, DateTime At)> _pushed = new();
    readonly HashSet<string> _listening = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Test runs: show these instead of real devices.</summary>
    public BatteryInfo[]? Sample;

    public BatteryService()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "Batteries", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>What to show right now (safe from any thread).</summary>
    public BatteryInfo[] Current => Sample ?? _current;

    void Loop()
    {
        DateTime nextBt = default, nextGameSir = default;
        List<BatteryInfo> bt = new(), gs = new();
        while (!_stop)
        {
            try
            {
                StartListeners();
                var now = DateTime.UtcNow;
                if (now >= nextBt) { nextBt = now.AddSeconds(60); bt = Safe(Bluetooth); }
                if (now >= nextGameSir) { nextGameSir = now.AddSeconds(30); gs = Safe(GameSir); }
                var list = new List<BatteryInfo>();
                lock (_lock)
                    foreach (var (key, v) in _pushed.ToList())
                    {
                        double quiet = (now - v.At).TotalSeconds;
                        // The receiver goes quiet while the mouse sleeps: keep the last reading, marked asleep.
                        if (quiet < 15) list.Add(v.Info);
                        else if (quiet < 6 * 3600) list.Add(v.Info with { Asleep = true });
                        else _pushed.Remove(key);
                    }
                list.AddRange(Safe(XInput));
                list.AddRange(gs);
                list.AddRange(bt.Where(b => !list.Any(x => x.Name == b.Name)));
                _current = list.ToArray();
            }
            catch { }
            for (int i = 0; i < 10 && !_stop; i++) Thread.Sleep(500);
        }
    }

    static List<BatteryInfo> Safe(Func<List<BatteryInfo>> f) { try { return f(); } catch { return new(); } }

    // ---------- Attack Shark (Xenta 1D57 receivers) ----------

    static readonly ushort[] XentaPids = { 0xFA60, 0xFA55, 0x22A9 };

    void StartListeners()
    {
        foreach (var d in Hid.Devices(0x1D57))
        {
            if (!XentaPids.Contains(d.Pid) || d.UsagePage != 0x000A || d.InLen < 5) continue;
            lock (_lock) if (!_listening.Add(d.Path)) continue;
            var dev = d;
            new Thread(() => Listen(dev)) { IsBackground = true, Name = "Battery-" + dev.Pid.ToString("X4") }.Start();
        }
    }

    void Listen(Hid.Device d)
    {
        try
        {
            using var fs = Hid.OpenRead(d.Path, d.InLen);
            if (fs == null) return;
            string name = d.Pid == 0xFA60 ? "Attack Shark X11" : string.IsNullOrWhiteSpace(d.Product) || d.Product.Contains("2.4G") ? "Attack Shark" : d.Product;
            int? lastPct = null;
            var buf = new byte[d.InLen];
            while (!_stop)
            {
                int n = fs.Read(buf, 0, buf.Length); // blocks until the receiver sends something
                if (n < 5 || buf[0] != 0x03) continue;
                BatteryInfo? info = null;
                if (buf[1] == 0x55 && buf[2] == 0x40 && buf[3] == 0x01 && buf[4] <= 100)
                    info = new BatteryInfo(name, "mouse", lastPct = buf[4], null, false, false, "Attack Shark");
                else if (buf[1] == 0x55 && buf[2] == 0x01)
                    info = new BatteryInfo(name, "mouse", lastPct, lastPct == null ? Tr("نايمة") : null, false, true, "Attack Shark");
                else if (buf[1] == 0x10 && buf[2] == 0x40 && buf[4] <= 10) // older firmware: tenths
                    info = new BatteryInfo(name, "mouse", lastPct = buf[4] * 10, null, false, false, "Attack Shark");
                if (info != null) lock (_lock) _pushed[d.Path] = (info, DateTime.UtcNow);
            }
        }
        catch { }
        finally { lock (_lock) { _listening.Remove(d.Path); _pushed.Remove(d.Path); } } // unplugged: picked up again when it's back // unplugged: picked up again when it's back
    }

    // ---------- Xbox controllers (XInput) ----------

    [StructLayout(LayoutKind.Sequential)] struct XBattery { public byte Type, Level; }
    [DllImport("xinput1_4.dll")] static extern int XInputGetBatteryInformation(int user, byte devType, out XBattery b);
    [DllImport("xinput1_4.dll")] static extern int XInputGetCapabilities(int user, int flags, byte[] caps);

    static List<BatteryInfo> XInput()
    {
        var list = new List<BatteryInfo>();
        for (int i = 0; i < 4; i++)
        {
            if (XInputGetCapabilities(i, 0, new byte[20]) != 0) continue;
            if (XInputGetBatteryInformation(i, 0, out var b) != 0) continue;
            // 0 = disconnected, 1 = wired (no battery info — some dongles say this too), 0xFF = unknown
            if (b.Type is 0 or 1 or 0xFF) continue;
            // texts: مليانة | متوسطة | ضعيفة | فاضية
            string level = b.Level switch { 3 => "مليانة", 2 => "متوسطة", 1 => "ضعيفة", _ => "فاضية" };
            list.Add(new BatteryInfo(i == 0 ? Tr("يد التحكم") : Tf($"يد التحكم {i + 1}"), "pad", null, level, false, false, "Xbox"));
        }
        return list;
    }

    // ---------- GameSir Nova 2 / Nova 2 Lite ----------

    static List<BatteryInfo> GameSir()
    {
        var list = new List<BatteryInfo>();
        foreach (var d in Hid.Devices(0x3537))
        {
            if (d.UsagePage != 0xFF7A || d.OutLen < 4) continue; // only the documented config channel
            var reply = Hid.Ask(d, new byte[] { 0x00, 0x01, 0x01 }, r => r.Length > 19 && r[1] == 0x01, 1500);
            if (reply == null) continue;
            byte v = reply[19];
            string name = d.Pid is 0x1098 or 0x100F ? "GameSir Nova 2" : "GameSir";
            if (v == 0xFF) list.Add(new BatteryInfo(name, "pad", null, null, true, false, "GameSir"));
            else if (v is > 0 and <= 100) list.Add(new BatteryInfo(name, "pad", v, null, false, false, "GameSir")); // 0 = controller off
        }
        return list;
    }

    // ---------- Bluetooth (what Windows Settings shows) ----------

    static readonly DEVPROPKEY BtBattery = new() { fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), pid = 2 };
    static readonly DEVPROPKEY FriendlyName = new() { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 };
    static readonly DEVPROPKEY DeviceDesc = new() { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 2 };

    [StructLayout(LayoutKind.Sequential)] struct DEVPROPKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Sequential)] struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(IntPtr guid, string? enumerator, IntPtr hwnd, int flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceProperty(IntPtr set, ref SP_DEVINFO_DATA data, ref DEVPROPKEY key, out uint type, byte[]? buf, int size, out int req, int flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    static List<BatteryInfo> Bluetooth()
    {
        var list = new List<BatteryInfo>();
        var set = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, 0x2 | 0x4); // DIGCF_PRESENT | DIGCF_ALLCLASSES
        if (set == new IntPtr(-1)) return list;
        try
        {
            var data = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
            for (int i = 0; SetupDiEnumDeviceInfo(set, i, ref data); i++)
            {
                var key = BtBattery;
                var b = new byte[4];
                if (!SetupDiGetDeviceProperty(set, ref data, ref key, out _, b, b.Length, out _, 0) || b[0] > 100) continue;
                string name = Str(set, ref data, FriendlyName) ?? Str(set, ref data, DeviceDesc) ?? Tr("جهاز بلوتوث");
                if (list.Any(x => x.Name == name)) continue; // one device shows up under several entries
                string lower = name.ToLowerInvariant();
                string kind = lower.Contains("mouse") || lower.Contains("ماوس") ? "mouse"
                            : lower.Contains("controller") || lower.Contains("gamepad") || lower.Contains("dualsense") || lower.Contains("xbox") ? "pad"
                            : lower.Contains("keyboard") || lower.Contains("keys") ? "keyboard"
                            : lower.Contains("head") || lower.Contains("buds") || lower.Contains("airpods") || lower.Contains("phone") ? "headset" : "other";
                list.Add(new BatteryInfo(name, kind, b[0], null, false, false, "Bluetooth"));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return list;
    }

    static string? Str(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        var buf = new byte[512];
        if (!SetupDiGetDeviceProperty(set, ref data, ref key, out _, buf, buf.Length, out int req, 0) || req < 2) return null;
        var s = System.Text.Encoding.Unicode.GetString(buf, 0, req).TrimEnd('\0').Trim();
        return s.Length == 0 ? null : s;
    }

    public void Dispose() => _stop = true;

    // ---------- Minimal HID access ----------

    static class Hid
    {
        public sealed record Device(string Path, ushort Vid, ushort Pid, ushort UsagePage, ushort Usage, int InLen, int OutLen, string Product);

        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, byte[] caps);
        [DllImport("hid.dll", CharSet = CharSet.Unicode)] static extern bool HidD_GetProductString(SafeFileHandle h, char[] buf, int len);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DID did);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DID did, IntPtr buf, int size, out int req, IntPtr d);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
        [StructLayout(LayoutKind.Sequential)] struct SP_DID { public int cbSize; public Guid g; public int f; public IntPtr r; }
        [StructLayout(LayoutKind.Sequential)] struct HIDD_ATTRIBUTES { public int Size; public ushort Vid, Pid, Ver; }

        /// <summary>HID collections of one vendor (paths contain "vid_xxxx", so others are skipped without opening them).</summary>
        public static List<Device> Devices(ushort vid)
        {
            var list = new List<Device>();
            HidD_GetHidGuid(out var g);
            var set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
            if (set == new IntPtr(-1)) return list;
            try
            {
                string tag = $"vid_{vid:x4}";
                for (int i = 0; ; i++)
                {
                    var did = new SP_DID { cbSize = Marshal.SizeOf<SP_DID>() };
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref did)) break;
                    SetupDiGetDeviceInterfaceDetail(set, ref did, IntPtr.Zero, 0, out int req, IntPtr.Zero);
                    if (req <= 0) continue;
                    var buf = Marshal.AllocHGlobal(req);
                    string? path = null;
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(set, ref did, buf, req, out _, IntPtr.Zero)) path = Marshal.PtrToStringUni(buf + 4);
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                    if (path == null || !path.Contains(tag, StringComparison.OrdinalIgnoreCase)) continue;
                    using var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); // no access needed for these queries
                    if (h.IsInvalid) continue;
                    var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                    if (!HidD_GetAttributes(h, ref attr) || !HidD_GetPreparsedData(h, out var pre)) continue;
                    var caps = new byte[64];
                    try { HidP_GetCaps(pre, caps); } finally { HidD_FreePreparsedData(pre); }
                    var name = new char[128];
                    string product = HidD_GetProductString(h, name, name.Length * 2) ? new string(name).TrimEnd('\0') : "";
                    list.Add(new Device(path, attr.Vid, attr.Pid, BitConverter.ToUInt16(caps, 2), BitConverter.ToUInt16(caps, 0),
                        BitConverter.ToUInt16(caps, 4), BitConverter.ToUInt16(caps, 6), product));
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return list;
        }

        public static FileStream? OpenRead(string path, int len)
        {
            var h = CreateFile(path, 0x80000000 /* GENERIC_READ */, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) { h.Dispose(); return null; }
            return new FileStream(h, FileAccess.Read, Math.Max(1, len), false);
        }

        /// <summary>Sends one request and returns the first reply that matches, or null.</summary>
        public static byte[]? Ask(Device d, byte[] request, Func<byte[], bool> isReply, int timeoutMs)
        {
            var h = CreateFile(d.Path, 0xC0000000 /* read | write */, 3, IntPtr.Zero, 3, 0x40000000 /* overlapped */, IntPtr.Zero);
            if (h.IsInvalid) { h.Dispose(); return null; }
            using var fs = new FileStream(h, FileAccess.ReadWrite, Math.Max(d.InLen, d.OutLen), true);
            var req = new byte[d.OutLen];
            Array.Copy(request, req, Math.Min(request.Length, req.Length));
            fs.Write(req, 0, req.Length);
            var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < end)
            {
                var buf = new byte[d.InLen];
                var t = fs.ReadAsync(buf, 0, buf.Length);
                if (!t.Wait(Math.Max(1, (int)(end - DateTime.UtcNow).TotalMilliseconds))) return null;
                if (t.Result > 0 && isReply(buf)) return buf;
            }
            return null;
        }
    }
}
