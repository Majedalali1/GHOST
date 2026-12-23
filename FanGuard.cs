using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using LibreHardwareMonitor.Hardware;

namespace GameHUD;

/// <summary>
/// What a fan header was set to before we touched it. The sensor library remembers that in the memory of the program that
/// took the header, so it's gone with a program that crashed. Here it's read out, kept in a file, and given to a library
/// object in another process, whose own code then puts the board back.
/// </summary>
public static class FanMemory
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;

    static FieldInfo? Field(object o, string name)
    {
        for (var t = o.GetType(); t != null; t = t.BaseType) if (t.GetField(name, Any) is { } f) return f;
        return null;
    }

    public static object? Chip(IHardware h) => Field(h, "_superIO")?.GetValue(h);

    static IEnumerable<(string Name, Array Is)> Parts(object chip)
    {
        for (var t = chip.GetType(); t != null; t = t.BaseType)
            foreach (var f in t.GetFields(Any))
                if ((f.Name.StartsWith("_initial") || f.Name.StartsWith("_restoreDefault")) && f.GetValue(chip) is Array { Rank: 1 } a and (byte[] or bool[]))
                    yield return (f.Name, a);
    }

    /// <summary>One entry per header: true while the library knows it as taken and not given back.</summary>
    public static bool[] Held(object chip) => Parts(chip).Where(p => p.Name.StartsWith("_restoreDefault")).Select(p => p.Is as bool[]).FirstOrDefault(b => b != null) ?? Array.Empty<bool>();

    /// <summary>Can this chip be put back by somebody else? If not, we'd better not touch it.</summary>
    public static bool Knows(object? chip) => chip != null && Held(chip).Length > 0 && Parts(chip).Any(p => p.Name.StartsWith("_initial") && p.Is.Length > 0) && Set(chip) != null;

    static MethodInfo? Set(object chip) => chip.GetType().GetMethod("SetControl", BindingFlags.Instance | BindingFlags.Public, new[] { typeof(int), typeof(byte?) });

    // Gigabyte boards have a second controller that is switched off while we drive the fans.
    static (object Of, FieldInfo Was)? Second(object chip) =>
        Field(chip, "_gigabyteController")?.GetValue(chip) is { } g && (Field(g, "_initialState") ?? Field(g, "_restoreEnabled")) is { } f && f.FieldType == typeof(bool?) ? (g, f) : null;

    public static Dictionary<string, string> Save(object chip)
    {
        var d = new Dictionary<string, string>();
        foreach (var (name, a) in Parts(chip)) d[name] = Convert.ToHexString(a is byte[] b ? b : ((bool[])a).Select(x => (byte)(x ? 1 : 0)).ToArray());
        if (Second(chip) is { } s && s.Was.GetValue(s.Of) is bool on) d["second"] = on ? "01" : "00";
        return d;
    }

    /// <summary>How a header is set right now. Only reads: the library looks it up as if it were about to take it. For --fantest-real.</summary>
    public static string Peek(object chip, int i)
    {
        var look = chip.GetType().GetMethods(Any).First(m => m.Name.StartsWith("SaveDefault") && m.GetParameters().Length == 1);
        var held = Held(chip);
        if (held[i]) return "ours";
        using var bus = new Mutex(false, @"Global\Access_ISABUS.HTP.Method");
        try { bus.WaitOne(2000); } catch (AbandonedMutexException) { }
        try { look.Invoke(chip, new object[] { i }); held[i] = false; }
        finally { bus.ReleaseMutex(); }
        return string.Join(" ", Parts(chip).Where(p => p.Name.StartsWith("_initial") && i < p.Is.Length).Select(p => p.Is.GetValue(i)));
    }

    /// <summary>All of it or nothing: with another version of the library, or another chip, nothing is touched.</summary>
    public static bool Load(object chip, Dictionary<string, string> was)
    {
        var parts = Parts(chip).ToList();
        try
        {
            var all = parts.ToDictionary(p => p.Name, p => Convert.FromHexString(was[p.Name]));
            if (parts.Count == 0 || parts.Any(p => all[p.Name].Length != p.Is.Length)) return false;
            foreach (var (name, a) in parts) Array.Copy(a is byte[] ? all[name] : all[name].Select(x => x != 0).ToArray(), a, a.Length);
            if (was.TryGetValue("second", out var on) && Second(chip) is { } s) s.Was.SetValue(s.Of, on == "01");
            return true;
        }
        catch (Exception ex) when (ex is KeyNotFoundException or FormatException) { return false; }
    }

    /// <summary>
    /// One header back to the board. The library gives up without a word when another program is reading the board at that
    /// moment, so it's asked until the header really is back.
    /// </summary>
    public static bool GiveBack(object chip, int i)
    {
        var held = Held(chip);
        if (i < 0 || i >= held.Length || !held[i]) return true;
        if (Set(chip) is not { } set) return false;
        Upright(chip, i);
        for (int go = 0; go < 50 && held[i]; go++)
        {
            try { set.Invoke(chip, new object?[] { i, null }); } catch (TargetInvocationException) { }
            if (held[i]) Thread.Sleep(20);
        }
        if (held[i]) Upright(chip, i); // still ours: what we remember stays as it was
        return !held[i];
    }

    public static bool GiveBack(object chip)
    {
        bool all = true;
        for (int i = 0; i < Held(chip).Length; i++) all &= GiveBack(chip, i);
        return all;
    }

    // On these chips (MSI boards) one bit says "by hand". The library clears the bits that were set before instead of those
    // that weren't, which leaves the header by hand for ever. Turning the remembered bit round makes it clear the right one.
    static void Upright(object chip, int i)
    {
        if (chip.GetType().GetProperty("Chip")?.GetValue(chip)?.ToString() is not ("NCT6683D" or "NCT6686D" or "NCT6687D" or "NCT6687DR") || i > 7) return;
        if (Field(chip, "_initialFanControlMode")?.GetValue(chip) is byte[] was && i < was.Length) was[i] = (byte)(was[i] == 0 ? 1 << i : 0);
    }

    /// <summary>Drives a header. Taken over, the library would first send the value it had before, which is 0%: a pump isn't stopped, not even for a moment.</summary>
    public static void Send(IControl c, float pct)
    {
        if (c.ControlMode != ControlMode.Software) Field(c, "_softwareValue")?.SetValue(c, pct);
        else if (c.SoftwareValue == pct) pct = pct < 99 ? pct + .3f : pct - .3f; // the same value again wouldn't be sent
        c.SetSoftware(pct);
    }
}

/// <summary>On disk while any fan is ours. If it's there at the start, the program before this one didn't get to give them back.</summary>
public sealed class FansHeld
{
    /// <summary>Which start of Windows. A restart puts every fan back by itself.</summary>
    public string Boot { get; set; } = "";
    /// <summary>The program that holds them: its process number and when it started.</summary>
    public string Owner { get; set; } = "";
    public bool Card { get; set; }
    public Dictionary<string, Dictionary<string, string>> Chips { get; set; } = new();
}

/// <summary>
/// A second, tiny process that waits for the program to end. Ends it without having given the fans back (a crash, Task
/// Manager), or does it stop answering for 20 seconds, then the guard gives them back to the board and to the graphics card.
/// It only runs while a fan is ours, and no header is taken before it stands ready.
/// </summary>
public static class FanGuard
{
    const int BoardBeat = 0, CardBeat = 8, BoardHeld = 16, CardHeld = 20, BoardGiven = 24, CardGiven = 28, GuardId = 32;
    public const int CardFixed = 1, CardCurve = 2;

    static readonly object Lock = new();
    static string _dir = Settings.Dir;
    static bool _test, _fake;
    static MemoryMappedFile? _shared;
    static MemoryMappedViewAccessor? _say;
    static FansHeld _held = new();
    /// <summary>What a program before this one took and never gave back, until the board's chip is open and it can be.</summary>
    static Dictionary<string, Dictionary<string, string>> _left = new();
    static long _beats, _started;
    static int _tries;

    static string HeldFile => Path.Combine(_dir, "fans-held.json");
    static string Shared(int pid) => $@"Local\GameHUD_Fans_{pid}";
    static string Watch(int pid) => $@"Local\GameHUD_FanGuard_{pid}";

    /// <summary>The guard of that program, or 0. For --fantest.</summary>
    public static int Of(int pid)
    {
        try { using var m = MemoryMappedFile.OpenExisting(Shared(pid)); using var v = m.CreateViewAccessor(); return Mutex.TryOpenExisting(Watch(pid), out var there) && Close(there) ? v.ReadInt32(GuardId) : 0; }
        catch (FileNotFoundException) { return 0; }
        static bool Close(Mutex m) { m.Dispose(); return true; }
    }

    /// <summary>For --fantest: another folder, and a made-up board unless it's the real one's turn.</summary>
    public static void Test(string dir, bool fake = true) => (_dir, _test, _fake) = (dir, true, fake);

    // ---------- in the program ----------

    /// <summary>Is the guard there? If not, it's being started, so ask again in a second.</summary>
    public static bool Ready()
    {
        lock (Lock)
        {
            int me = Environment.ProcessId;
            if (_say == null)
            {
                _shared = MemoryMappedFile.CreateOrOpen(Shared(me), 64);
                _say = _shared.CreateViewAccessor();
            }
            if (Mutex.TryOpenExisting(Watch(me), out var there)) { there.Dispose(); _tries = 0; return true; }
            if (_tries == 0 || Environment.TickCount64 - _started > 10_000)
            {
                _tries++; _started = Environment.TickCount64;
                // Not here: a virus scanner may take its time with it, and this can be the window's thread.
                Task.Run(() => { try
                {
                    var how = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory };
                    how.ArgumentList.Add("--fanguard-start"); how.ArgumentList.Add(me.ToString());
                    if (_test) { how.ArgumentList.Add(_dir); how.ArgumentList.Add(_fake ? "fake" : "real"); }
                    using var p = Process.Start(how);
                }
                catch (Exception ex) { Note(ex); } });
            }
            return false;
        }
    }

    /// <summary>It was asked for more than once and never came.</summary>
    public static bool Missing => _tries > 1;

    /// <summary>Once a second from the thread that drives the board's fans. True: the guard has given them back meanwhile, so start afresh.</summary>
    public static bool Board(bool held) => Beat(held ? 1 : 0, BoardBeat, BoardHeld, BoardGiven);

    /// <summary>The same for the graphics card's fans, and before they're touched. At a fixed speed nobody has to answer, only to be alive.</summary>
    public static bool Card(int held)
    {
        lock (Lock) if (_held.Card != held > 0) { _held.Card = held > 0; Write(); }
        if (held > 0) Ready();
        if (!Beat(held, CardBeat, CardHeld, CardGiven)) return false;
        lock (Lock) Write(); // the guard has crossed them off
        return true;
    }

    static bool Beat(int held, int beat, int at, int given)
    {
        lock (Lock)
        {
            if (_say == null) return false;
            _say.Write(at, held);
            _say.Write(beat, ++_beats);
            if (_say.ReadInt32(given) == 0) return false;
            _say.Write(given, 0);
            return true;
        }
    }

    /// <summary>Writes down how the board was, for every header that's ours now.</summary>
    public static void Keep(IEnumerable<IHardware> sio)
    {
        lock (Lock)
        {
            _held.Chips.Clear();
            foreach (var h in sio) if (FanMemory.Chip(h) is { } chip && FanMemory.Held(chip).Any(x => x)) _held.Chips[h.Identifier.ToString()] = FanMemory.Save(chip);
            Write();
            _say?.Write(BoardHeld, _held.Chips.Count > 0 ? 1 : 0); // now, not with the next beat: we may hang before that
        }
    }

    static void Write()
    {
        var all = new FansHeld { Boot = Boot(), Owner = Owner(Process.GetCurrentProcess()), Card = _held.Card, Chips = new(_left) };
        foreach (var (name, was) in _held.Chips) all.Chips[name] = was;
        Write(all);
    }

    static void Write(FansHeld all)
    {
        try
        {
            if (!all.Card && all.Chips.Count == 0) { File.Delete(HeldFile); return; }
            Directory.CreateDirectory(_dir);
            string next = HeldFile + ".new";
            using (var f = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough)) f.Write(JsonSerializer.SerializeToUtf8Bytes(all));
            File.Move(next, HeldFile, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Note(ex); }
    }

    static FansHeld? Read()
    {
        for (int go = 0; ; go++)
            try { return File.Exists(HeldFile) ? JsonSerializer.Deserialize<FansHeld>(File.ReadAllBytes(HeldFile)) : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { if (go == 10) { Note(ex); return null; } Thread.Sleep(50); }
            catch (JsonException ex) { Note(ex); return null; }
    }

    static string Owner(Process p) { using (p) return p.Id + ":" + p.StartTime.Ticks; }

    static bool Alive(string owner)
    {
        try { return int.TryParse(owner.Split(':')[0], out int id) && Owner(Process.GetProcessById(id)) == owner; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; } // there, but not ours to look at
    }

    static string Boot()
    {
        try
        {
            if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "BootId", null) is int id) return id.ToString();
        }
        catch (Exception) { }
        return DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64).ToString("yyyyMMddHH");
    }

    /// <summary>
    /// First thing at the start, before any fan is touched: did a program before this one leave fans as it had set them? The
    /// card's go back at once, the board's as soon as its chip is open (<see cref="BoardLeft"/>). Without it the library would
    /// take the speed they were left at for the board's own setting, and "give back" that one from then on.
    /// </summary>
    public static void Begin()
    {
        try
        {
            if (!File.Exists(HeldFile)) return;
            Alone(() =>
            {
                if (Read() is not { } was || Alive(was.Owner)) return true;
                if (was.Boot != Boot()) { File.Delete(HeldFile); return true; }
                lock (Lock)
                {
                    _left = was.Chips;
                    if (was.Card) CardBack();
                    Write();
                }
                return true;
            });
        }
        catch (Exception ex) { Note(ex); }
    }

    /// <summary>The board's chip is open: whatever was left behind goes back before we take anything.</summary>
    public static void BoardLeft(IEnumerable<IHardware> sio)
    {
        lock (Lock) if (_left.Count == 0 || !sio.Any()) return;
        Alone(() =>
        {
            lock (Lock) { _left = GiveBack(sio, _left); if (_left.Count > 0) Note(new Exception("the board didn't take back: " + string.Join(", ", _left.Keys))); _left.Clear(); Write(); }
            return true;
        });
    }

    /// <summary>Returns the chips that couldn't be put back.</summary>
    static Dictionary<string, Dictionary<string, string>> GiveBack(IEnumerable<IHardware> sio, Dictionary<string, Dictionary<string, string>> was)
    {
        var rest = new Dictionary<string, Dictionary<string, string>>(was);
        foreach (var h in sio)
            if (rest.TryGetValue(h.Identifier.ToString(), out var how) && FanMemory.Chip(h) is { } chip && FanMemory.Load(chip, how) && FanMemory.GiveBack(chip)) rest.Remove(h.Identifier.ToString());
        return rest;
    }

    /// <summary>Only one process at a time puts fans back, so an old guard can't take away what a new start has just set.</summary>
    static bool Alone(Func<bool> work)
    {
        using var one = new Mutex(false, _test ? @"Local\GameHUD_FanTestGiveBack" : @"Global\GameHUD_FanGiveBack");
        try { if (!one.WaitOne(20_000)) return false; } catch (AbandonedMutexException) { }
        try { return work(); }
        finally { one.ReleaseMutex(); }
    }

    static bool CardBack()
    {
        if (_test) { File.AppendAllText(Path.Combine(_dir, "card.txt"), "auto\n"); return true; }
        var card = new GpuTuner { Watched = false };
        return !card.Available || card.FansAuto() == 0;
    }

    static void Note(Exception ex)
    {
        try { File.AppendAllText(Path.Combine(_dir, "error.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} fan guard: {ex.GetType().Name} {ex.Message}\n"); } catch (Exception) { }
    }

    // ---------- the guard itself ----------

    /// <summary>
    /// --fanguard-start: starts the guard and ends at once. So the guard is nobody's child, and "End task" or "End process
    /// tree" on the program doesn't end it too.
    /// </summary>
    public static int Launch(string[] args)
    {
        if (args.Length < 2 || !int.TryParse(args[1], out int pid)) return 1;
        string exe = Environment.ProcessPath!, line = $"\"{exe}\" --fanguard {pid}" + (args.Length > 3 ? $" \"{args[2]}\" {args[3]}" : "");
        var si = new StartInfo { Size = Marshal.SizeOf<StartInfo>() };
        const uint NoWindow = 0x08000000, OutOfJob = 0x01000000;
        foreach (uint how in new[] { NoWindow | OutOfJob, NoWindow })
            if (CreateProcessW(exe, new StringBuilder(line), 0, 0, false, how, 0, Environment.SystemDirectory, ref si, out var pi)) { CloseHandle(pi.Process); CloseHandle(pi.Thread); return 0; }
        return 1;
    }

    /// <summary>--fanguard &lt;process&gt;</summary>
    public static int Run(string[] args)
    {
        if (args.Length < 2 || !int.TryParse(args[1], out int pid)) return 1;
        if (args.Length > 3) Test(args[2], args[3] != "real");
        try
        {
            using var parent = Process.GetProcessById(pid);
            _ = parent.Handle; // from here on it's this very process and not a later one with the same number
            using var shared = MemoryMappedFile.OpenExisting(Shared(pid));
            using var say = shared.CreateViewAccessor();
            using var alive = new Mutex(false, Watch(pid), out bool first);
            if (!first) return 0;
            say.Write(GuardId, Environment.ProcessId);

            int silent = _test ? 4 : 20, idle = 0;
            var watch = new[] { (Beat: BoardBeat, Held: BoardHeld, Given: BoardGiven, Last: -1L, Still: 0), (Beat: CardBeat, Held: CardHeld, Given: CardGiven, Last: -1L, Still: 0) };
            while (true)
            {
                long before = Environment.TickCount64;
                if (parent.WaitForExit(1000)) break;
                bool slept = Environment.TickCount64 - before > 5000; // the PC slept, or was too busy even for us: count anew
                for (int i = 0; i < watch.Length; i++)
                {
                    ref var w = ref watch[i];
                    long beat = say.ReadInt64(w.Beat);
                    int held = say.ReadInt32(w.Held);
                    bool must = i == 0 ? held > 0 : held == CardCurve;
                    if (!must || beat != w.Last || slept) { w.Last = beat; w.Still = 0; continue; }
                    if (++w.Still < silent || (w.Still - silent) % 10 != 0) continue; // and again every 10 seconds, should the board be busy
                    if (GiveBack(pid, i == 0, i == 1)) say.Write(w.Given, 1);
                }
                idle = say.ReadInt32(BoardHeld) == 0 && say.ReadInt32(CardHeld) == 0 ? idle + 1 : 0;
                if (idle >= 60) return 0; // nothing of ours any more; it's started again when there is
            }
            for (int go = 0; go < 6 && !GiveBack(pid, true, true); go++) Thread.Sleep(2000);
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException)
        {
            // Gone before we could look: only what it left behind counts.
            for (int go = 0; go < 6 && !GiveBack(pid, true, true); go++) Thread.Sleep(2000);
            return 0;
        }
        catch (Exception ex) { Note(ex); return 1; }
    }

    /// <summary>True when nothing of that program's is left to give back.</summary>
    static bool GiveBack(int pid, bool board, bool card)
    {
        FansHeld? Theirs() => Read() is { } f && f.Owner.StartsWith(pid + ":") ? f : null;
        if (Theirs() is not { } first) return true;
        Computer? pc = null;
        try
        {
            IEnumerable<IHardware> sio = Array.Empty<IHardware>();
            if (board && first.Chips.Count > 0)
            {
                if (_fake) sio = FanTest.Board(_dir);
                else
                {
                    pc = new Computer { IsMotherboardEnabled = true };
                    pc.Open();
                    sio = pc.Hardware.Where(h => h.HardwareType == HardwareType.Motherboard).SelectMany(h => h.SubHardware).Where(h => h.HardwareType == HardwareType.SuperIO).ToList();
                }
            }
            return Alone(() =>
            {
                if (Theirs() is not { } f) return true; // a new start took care of it meanwhile
                if (card && f.Card && CardBack()) f.Card = false;
                if (board) f.Chips = GiveBack(sio, f.Chips);
                Write(f);
                return !(card && f.Card) && !(board && f.Chips.Count > 0);
            });
        }
        catch (Exception ex) { Note(ex); return false; }
        finally { try { pc?.Close(); } catch (Exception) { } }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct StartInfo { public int Size; public nint A, Desktop, Title; public int X, Y, W, H, Cx, Cy, Fill, Flags; public short Show, B; public nint C, In, Out, Err; }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcInfo { public nint Process, Thread; public int Pid, Tid; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessW(string app, StringBuilder line, nint a, nint b, bool inherit, uint flags, nint env, string dir, ref StartInfo si, out ProcInfo pi);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
}
