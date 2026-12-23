using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using LibreHardwareMonitor.Hardware;

namespace GameHUD;

/// <summary>
/// --fantest &lt;empty folder&gt;: a made-up board whose settings live in a file, driven by the real fan code and the library's
/// real controls in a process of its own. That one is closed, killed and made to hang, and each time the board must end up
/// as it was. No real fan is touched.
/// </summary>
public static class FanTest
{
    const string Lib = "LibreHardwareMonitor.Hardware.";

    /// <summary>
    /// Works like the board's chip: three headers, each by itself (mode 4) or by hand (mode 0), and a speed. With "msi" there's
    /// one bit per header instead, and the same slip in giving back as the library has there.
    /// </summary>
    sealed class FakeChip
    {
        readonly byte[] _initialFanControlMode = new byte[3], _initialFanPwmCommand = new byte[3];
        readonly bool[] _restoreDefaultFanControlRequired = new bool[3];
        readonly string _dir;
        readonly bool _msi;
        int _asked;
        public string Chip => _msi ? "NCT6687D" : "NCT6701D";
        public FakeChip(string dir) { _dir = dir; _msi = File.Exists(Path.Combine(dir, "msi")); }

        public void SetControl(int i, byte? value)
        {
            if (File.Exists(Path.Combine(_dir, "busy")) && _asked++ % 5 != 4) return; // another program is reading the board
            Locked(_dir, r =>
            {
                byte Mode() => _msi ? (byte)(r[0] & 1 << i) : r[i];
                if (value is { } v)
                {
                    if (!_restoreDefaultFanControlRequired[i])
                    {
                        (_initialFanControlMode[i], _initialFanPwmCommand[i]) = (Mode(), r[3 + i]);
                        _restoreDefaultFanControlRequired[i] = true;
                    }
                    if (_msi) r[0] |= (byte)(1 << i); else r[i] = 0;
                    r[3 + i] = v;
                    File.AppendAllText(Path.Combine(_dir, "sent.txt"), $"{Environment.ProcessId} {i} {v}\n");
                }
                else if (_restoreDefaultFanControlRequired[i])
                {
                    if (_msi) r[0] &= (byte)~_initialFanControlMode[i]; else r[i] = _initialFanControlMode[i];
                    r[3 + i] = _initialFanPwmCommand[i];
                    _restoreDefaultFanControlRequired[i] = false;
                }
            });
        }
    }

    static void Locked(string dir, Action<byte[]> work)
    {
        using var one = new Mutex(false, @"Local\GameHUD_FakeBoard");
        try { one.WaitOne(); } catch (AbandonedMutexException) { }
        try
        {
            string file = Path.Combine(dir, "board");
            var r = File.ReadAllBytes(file);
            work(r);
            File.WriteAllBytes(file, r);
        }
        finally { one.ReleaseMutex(); }
    }

    sealed class FakeBoard : IHardware
    {
        readonly object _superIO;
        readonly string _dir;
        public FakeBoard(string dir)
        {
            var chip = new FakeChip(dir);
            (_superIO, _dir) = (chip, dir);
            var names = new[] { "CPU Fan", "AIO Pump", "Chassis Fan" };
            Sensors = names.Select((n, i) => (ISensor)new FakeSensor(this, SensorType.Control, i, n) { Control = Wire(chip, this, i, n) })
                .Concat(names.Select((n, i) => new FakeSensor(this, SensorType.Fan, i, n))).ToArray();
            Update();
        }

        public void Update()
        {
            while (File.Exists(Path.Combine(_dir, "hang")) && File.ReadAllText(Path.Combine(_dir, "hang")) == Environment.ProcessId.ToString()) Thread.Sleep(100);
            Locked(_dir, r => { foreach (FakeSensor s in Sensors) s.Value = s.SensorType == SensorType.Fan ? r[3 + s.Index] * 6f : r[3 + s.Index] / 2.55f; });
        }

        public ISensor[] Sensors { get; }
        public HardwareType HardwareType => HardwareType.SuperIO;
        public Identifier Identifier { get; } = new("lpc", "fake", "0");
        public string Name { get; set; } = "Fake";
        public IHardware Parent => null!;
        public IHardware[] SubHardware => Array.Empty<IHardware>();
        public string GetReport() => "";
        public IDictionary<string, string> Properties { get; } = new Dictionary<string, string>();
        public event SensorEventHandler? SensorAdded { add { } remove { } }
        public event SensorEventHandler? SensorRemoved { add { } remove { } }
        public void Accept(IVisitor visitor) { }
        public void Traverse(IVisitor visitor) { }
    }

    sealed class FakeSensor : ISensor
    {
        public FakeSensor(IHardware of, SensorType type, int i, string name) => (Hardware, SensorType, Index, Name) = (of, type, i, name);
        public IControl Control { get; set; } = null!;
        public IHardware Hardware { get; }
        public Identifier Identifier => new(Hardware.Identifier, SensorType.ToString().ToLowerInvariant(), Index.ToString());
        public int Index { get; }
        public bool IsDefaultHidden => false;
        public float? Max => Value;
        public float? Min => Value;
        public string Name { get; set; }
        public IReadOnlyList<IParameter> Parameters => Array.Empty<IParameter>();
        public SensorType SensorType { get; }
        public float? Value { get; set; }
        public IEnumerable<SensorValue> Values => Array.Empty<SensorValue>();
        public TimeSpan ValuesTimeWindow { get; set; }
        public void ResetMin() { }
        public void ResetMax() { }
        public void ClearValues() { }
        public void Accept(IVisitor visitor) { }
        public void Traverse(IVisitor visitor) { }
    }

    sealed class NoSettings : ISettings
    {
        public bool Contains(string name) => false;
        public void SetValue(string name, string value) { }
        public string GetValue(string name, string value) => value;
        public void Remove(string name) { }
    }

    /// <summary>The library's own control, wired to the made-up chip the way the library wires it to a real one.</summary>
    static IControl Wire(FakeChip chip, IHardware of, int i, string name)
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var type = typeof(IControl).Assembly.GetType(Lib + "Control")!;
        var c = (IControl)type.GetConstructors(any).First(x => x.GetParameters().Length == 4).Invoke(new object[] { new FakeSensor(of, SensorType.Control, i, name), new NoSettings(), 0f, 100f });
        void On(string what, Action<object> todo)
        {
            var e = type.GetEvent(what, any)!;
            e.GetAddMethod(true)!.Invoke(c, new object[] { Delegate.CreateDelegate(e.EventHandlerType!, todo.Target, todo.Method) });
        }
        byte Pct() => (byte)(c.SoftwareValue * 2.55f);
        On("ControlModeChanged", _ => { if (c.ControlMode == ControlMode.Default) chip.SetControl(i, null); else if (c.ControlMode == ControlMode.Software) chip.SetControl(i, Pct()); });
        On("SoftwareControlValueChanged", _ => { if (c.ControlMode == ControlMode.Software) chip.SetControl(i, Pct()); });
        return c;
    }

    public static IReadOnlyList<IHardware> Board(string dir) => new[] { new FakeBoard(dir) };

    // ---------- the program that gets killed ----------

    /// <summary>--fantest-app &lt;folder&gt;: the fan code with a plan, until there's a file "stop".</summary>
    static int Program(string dir)
    {
        bool Is(string what) => File.Exists(Path.Combine(dir, what));
        FanGuard.Test(dir);
        FanGuard.Begin();
        var hw = new HardwareService(() => (Board(dir), () =>
        {
            if (Is("blind")) throw new InvalidOperationException("no sensors");
            return new HwSnapshot { CpuTemp = Is("hot") ? 95 : 40, GpuTemp = 40 };
        }));
        string Key(int i) => $"/lpc/fake/0/control/{i}";
        var plan = new List<BoardFanConfig>
        {
            new() { Key = Key(0), Mode = "Curve", Source = "CPU", Floor = 20, Curve = new() { 25, 30, 40, 55, 70, 85, 100 } },
            new() { Key = Key(1), Mode = "Fixed", Fixed = 30, Floor = 20 },
            new() { Key = Key(2), Mode = "Auto" },
        };
        if (!Is("off")) hw.SetFanPlan(true, plan);
        while (!Is("stop"))
        {
            if (Is("card") && !Is("cardhang")) FanGuard.Card(FanGuard.CardCurve);
            Thread.Sleep(250);
        }
        if (Is("card")) FanGuard.Card(0);
        hw.Dispose();
        return 0;
    }

    // ---------- once on the real board ----------

    static int RealProgram(string dir, string key)
    {
        FanGuard.Test(dir, false);
        FanGuard.Begin();
        using var hw = new HardwareService();
        hw.SetFanPlan(true, new() { new() { Key = key, Mode = "Fixed", Fixed = 70, Floor = 20 } });
        while (!File.Exists(Path.Combine(dir, "stop"))) Thread.Sleep(250);
        return 0;
    }

    /// <summary>
    /// --fantest-real &lt;folder&gt; (needs admin): the same on this PC's own board, but only on a header with nothing plugged in.
    /// Taken and given back, taken and killed.
    /// </summary>
    static int Real(string dir)
    {
        Directory.CreateDirectory(dir);
        var log = new List<string>();
        void Say(string what) { log.Add(what); File.WriteAllLines(Path.Combine(dir, "real.txt"), log); }
        void Check(string what, bool ok, string more) => Say($"{(ok ? "ok  " : "FAIL")} {what}  {more}");
        var pc = new Computer { IsMotherboardEnabled = true };
        Process? p = null;
        try
        {
            pc.Open();
            var sio = pc.Hardware.SelectMany(h => h.SubHardware).Where(h => h.HardwareType == HardwareType.SuperIO && FanMemory.Knows(FanMemory.Chip(h))).ToList();
            var free = new List<(IHardware H, ISensor Ctl)>();
            for (int look = 0; look < 3; look++, Thread.Sleep(1000)) foreach (var h in sio) h.Update();
            foreach (var h in sio)
                foreach (var c in h.Sensors.Where(x => x.SensorType == SensorType.Control && x.Control != null))
                {
                    var rpm = h.Sensors.FirstOrDefault(x => x.SensorType == SensorType.Fan && x.Index == c.Index)?.Value;
                    bool pump = c.Name.Contains("pump", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("AIO", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase);
                    Say($"     {h.Name} {c.Name}: {rpm:0} rpm, {c.Value:0}%, set to {FanMemory.Peek(FanMemory.Chip(h)!, c.Index)}");
                    if (rpm is null or 0 && !pump) free.Add((h, c));
                }
            if (free.Count == 0) { Say("no empty header: nothing tried"); return 1; }
            var (hw, ctl) = free[^1];
            var chip = FanMemory.Chip(hw)!;
            string Now() => FanMemory.Peek(chip, ctl.Index);
            string Mode(string s) => s.Split(' ')[0];
            float? Pct() { hw.Update(); return ctl.Value; }
            string before = Now(), key = ctl.Identifier.ToString(), note = Path.Combine(dir, "fans-held.json");
            Say($"     trying {ctl.Name}");
            foreach (bool kill in new[] { false, true })
            {
                string how = kill ? "killed" : "closed";
                var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
                foreach (var a in new[] { "--fantest-app", dir, key }) start.ArgumentList.Add(a);
                File.Delete(Path.Combine(dir, "stop"));
                p = Process.Start(start)!;
                var t = Stopwatch.StartNew();
                while (t.Elapsed.TotalSeconds < 40 && !(File.Exists(note) && Mode(Now()) != Mode(before))) Thread.Sleep(300);
                Thread.Sleep(1500);
                Check(how + ": taken, by hand at 70%", File.Exists(note) && Mode(Now()) != Mode(before) && Pct() is > 65 and < 75, $"was {before}, is {Now()}, {ctl.Value:0}%, guard {FanGuard.Of(p.Id)}");
                if (kill) p.Kill(); else File.WriteAllText(Path.Combine(dir, "stop"), "");
                t.Restart();
                p.WaitForExit(15_000);
                while (t.Elapsed.TotalSeconds < 30 && !(!File.Exists(note) && Mode(Now()) == Mode(before))) Thread.Sleep(100);
                Check(how + ": back with the board", !File.Exists(note) && Mode(Now()) == Mode(before), $"{Now()}, {Pct():0}%, after {t.Elapsed.TotalSeconds:0.0} s");
            }
            return 0;
        }
        catch (Exception ex) { Check("the test itself", false, ex.ToString()); return 1; }
        finally
        {
            try { if (p is { HasExited: false }) p.Kill(); } catch (InvalidOperationException) { }
            pc.Close();
            Say("done");
        }
    }

    // ---------- the test ----------

    public static int Run(string[] args)
    {
        if (args.Length < 2) return 2;
        if (args[0] == "--fantest-app") return args.Length > 2 ? RealProgram(args[1], args[2]) : Program(args[1]);
        if (args[0] == "--fantest-real") return Real(args[1]);
        string root = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(root);
        if (Directory.EnumerateFileSystemEntries(root).Any()) return 2;
        var log = new List<string>();
        void Check(string what, bool ok, string more = "") { lock (log) log.Add($"{(ok ? "ok  " : "FAIL")} {what}  {more}"); }
        // Each case has a folder, a board and processes of its own, so they run side by side.
        var cases = new List<(string Name, Action Do)>();
        void Case(string name, Action todo) => cases.Add((name, todo));
        var all = new List<Process>();
        byte[] asShipped = { 4, 4, 4, 128, 140, 150 }, msi = { 0, 0, 0, 128, 140, 150 };

        string New(string name, params string[] with)
        {
            string dir = Path.Combine(root, name);
            Directory.CreateDirectory(dir);
            foreach (var w in with) File.WriteAllText(Path.Combine(dir, w), "");
            File.WriteAllBytes(Path.Combine(dir, "board"), with.Contains("msi") ? msi : asShipped);
            return dir;
        }
        Process Start(string dir)
        {
            var how = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            how.ArgumentList.Add("--fantest-app"); how.ArgumentList.Add(dir);
            var p = Process.Start(how)!;
            lock (all) all.Add(p);
            return p;
        }
        byte[] Now(string dir) { byte[] r = Array.Empty<byte>(); Locked(dir, x => r = x.ToArray()); return r; }
        string Say(string dir) => string.Join(" ", Now(dir));
        bool Wait(Func<bool> until, double seconds) { var t = Stopwatch.StartNew(); while (t.Elapsed.TotalSeconds < seconds) { if (until()) return true; Thread.Sleep(100); } return until(); }
        void Put(string dir, string what, string text = "") => File.WriteAllText(Path.Combine(dir, what), text);
        string Held(string dir) => Path.Combine(dir, "fans-held.json");
        // By hand: header 0 at 30% (its curve at 40 degrees, or what the guard's test wants), the pump at its floor of 60%.
        bool Taken(string dir) => Now(dir) is var r && (File.Exists(Path.Combine(dir, "msi")) ? r[0] == 3 : r[0] == 0 && r[1] == 0 && r[2] == 4) && r[4] == 153 && r[5] == 150;
        bool Back(string dir) => Now(dir).SequenceEqual(File.Exists(Path.Combine(dir, "msi")) ? msi : asShipped);
        bool Gone(int guard) { try { using var p = Process.GetProcessById(guard); return p.HasExited; } catch (ArgumentException) { return true; } }
        (Process App, int Guard) Go(string dir, string name)
        {
            var p = Start(dir);
            Check(name + ": drives two headers, leaves the third", Wait(() => FanGuard.Of(p.Id) != 0 && Taken(dir) && File.Exists(Held(dir)), 40), Say(dir));
            int guard = FanGuard.Of(p.Id);
            Check(name + ": the guard stands by, the board's own settings are written down", guard != 0 && File.Exists(Held(dir)), "guard " + guard);
            return (p, guard);
        }

        try
        {
            // The library: does it still keep what we need, on every chip it knows?
            foreach (var name in new[] { "Nct677X", "IT87XX", "F718XX", "W836XX" })
            {
                var t = typeof(IControl).Assembly.GetType(Lib + "Motherboard.Lpc." + name);
                var f = t?.GetFields(BindingFlags.Instance | BindingFlags.NonPublic) ?? Array.Empty<FieldInfo>();
                Check("library: " + name, f.Count(x => x.Name.StartsWith("_restoreDefault") && x.FieldType == typeof(bool[])) == 1 && f.Any(x => x.Name.StartsWith("_initial") && x.FieldType == typeof(byte[])) && t!.GetMethod("SetControl", new[] { typeof(int), typeof(byte?) }) != null,
                    string.Join(" ", f.Where(x => x.Name.StartsWith("_initial") || x.Name.StartsWith("_restoreDefault")).Select(x => x.Name)));
            }
            var sio = typeof(IControl).Assembly.GetType(Lib + "Motherboard.SuperIOHardware");
            Check("library: the board's chip", sio?.GetField("_superIO", BindingFlags.Instance | BindingFlags.NonPublic) != null);
            var nct = typeof(IControl).Assembly.GetType(Lib + "Motherboard.Lpc.Nct677X")!;
            foreach (var second in new[] { "EcioPortGigabyteController", "IsaBridgeGigabyteController" })
                Check("library: " + second, typeof(IControl).Assembly.GetType(Lib + "Motherboard.Lpc." + second) is { } g && (g.GetField("_initialState", BindingFlags.Instance | BindingFlags.NonPublic) ?? g.GetField("_restoreEnabled", BindingFlags.Instance | BindingFlags.NonPublic))?.FieldType == typeof(bool?));
            // A real chip object of the library, without a board under it: write down and read back.
            object Real() { var c = RuntimeHelpers.GetUninitializedObject(nct); foreach (var f in nct.GetFields(BindingFlags.Instance | BindingFlags.NonPublic)) if (f.Name.StartsWith("_initial")) f.SetValue(c, new byte[7]); else if (f.Name.StartsWith("_restoreDefault")) f.SetValue(c, new bool[7]); return c; }
            object a = Real(), b = Real();
            Check("library: a real chip object is recognised", FanMemory.Knows(a));
            FanMemory.Held(a)[2] = true;
            ((byte[])nct.GetField("_initialFanControlMode", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(a)!)[2] = 4;
            var saved = FanMemory.Save(a);
            Check("library: its memory goes to another one", FanMemory.Load(b, saved) && FanMemory.Save(b).OrderBy(x => x.Key).SequenceEqual(saved.OrderBy(x => x.Key)) && FanMemory.Held(b)[2], string.Join(" ", saved.Select(x => x.Key + "=" + x.Value)));
            saved.Remove("_initialFanControlMode");
            Check("library: half a memory isn't used", !FanMemory.Load(Real(), saved));

            // NVIDIA's own part, only asked: the guard has to be able to reach it without the rest of the program.
            var card = new GpuTuner { Watched = false };
            log.Add("ok   the card, from a process without a window  " + (card.Available ? $"{card.Name}, {card.Fans} fans, {card.Read()!.Fans.FirstOrDefault()}%" : card.Error));

            // The task that starts us with Windows: only looked over by Windows, not made.
            Case("start task", () =>
            {
                using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
                dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
                service.Connect();
                string xml = App.StartupTask(@"C:\Users\تجربة & Co\Vitrio.exe", me.User!.Value, true);
                service.GetFolder("\\").RegisterTask("GameHUD test", xml, 1 /* only check */, null, null, 3);
                Check("start task: Windows accepts it, without a time limit", xml.Contains("<ExecutionTimeLimit>PT0S<") && xml.Contains(System.Security.SecurityElement.Escape(@"C:\Users\تجربة & Co\Vitrio.exe")));
                string there = ""; try { there = service.GetFolder("\\").GetTask("GameHUD test").Path; } catch (Exception) { }
                Check("start task: and none was made", there == "");
            });

            // Closed the normal way.
            Case("closed", () =>
            {
                string d = New("closed");
                var (p, guard) = Go(d, "closed");
                var sent = File.ReadAllLines(Path.Combine(d, "sent.txt"));
                Check("closed: never sent less than a header's lowest speed, not even at first", sent.All(x => int.Parse(x.Split(' ')[2]) >= (x.Split(' ')[1] == "1" ? 153 : 50)), string.Join(", ", sent.Select(x => x[(x.IndexOf(' ') + 1)..])));
                Put(d, "stop");
                Check("closed: ends", p.WaitForExit(10_000));
                Check("closed: the board has its fans back, nothing is left behind", Back(d) && !File.Exists(Held(d)), Say(d));
                Check("closed: the guard goes too", Wait(() => Gone(guard), 10));
            });

            // Killed, alone and with everything it started; on an MSI board; while other programs keep the board busy.
            foreach (var (name, with, tree) in new[] { ("killed", Array.Empty<string>(), false), ("killed-tree", new[] { "card" }, true), ("killed-msi", new[] { "msi" }, false), ("killed-busy", new[] { "busy" }, false) })
                Case(name, () =>
            {
                string d = New(name, with);
                var (p, guard) = Go(d, name);
                var t = Stopwatch.StartNew();
                if (tree) { using var k = Process.Start(new ProcessStartInfo("taskkill", $"/PID {p.Id} /T /F") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!; k.WaitForExit(); }
                else p.Kill();
                p.WaitForExit();
                bool ok = Wait(() => Back(d) && !File.Exists(Held(d)), 20);
                Check(name + ": the guard gives the board its fans back", ok, $"{Say(d)}  after {t.Elapsed.TotalSeconds:0.0} s");
                if (with.Contains("card")) Check(name + ": and the card", File.Exists(Path.Combine(d, "card.txt")));
                Check(name + ": the guard goes too", Wait(() => Gone(guard), 10));
            });

            // Hangs, then goes on.
            Case("hangs", () =>
            {
                string d = New("hangs");
                var (p, guard) = Go(d, "hangs");
                Put(d, "hang", p.Id.ToString());
                var h = Stopwatch.StartNew();
                Check("hangs: the guard gives the fans back while the program still stands", Wait(() => Back(d), 20) && !p.HasExited, $"{Say(d)}  after {h.Elapsed.TotalSeconds:0.0} s");
                File.Delete(Path.Combine(d, "hang"));
                Check("hangs: and the program takes them again when it goes on", Wait(() => Taken(d) && File.Exists(Held(d)), 20), Say(d));
                Thread.Sleep(3000);
                Check("hangs: and keeps them", Taken(d), Say(d));
                p.Kill();
                Check("hangs: killed after that, they go back as well", Wait(() => Back(d) && !File.Exists(Held(d)), 20), Say(d));
            });

            // The thread for the card's curve hangs.
            Case("card", () =>
            {
                string d = New("card", "card");
                var (p, guard) = Go(d, "card");
                Put(d, "cardhang");
                Check("card: hangs, the card gets its fans back, the board's stay", Wait(() => File.Exists(Path.Combine(d, "card.txt")), 20) && Taken(d), Say(d));
                File.Delete(Path.Combine(d, "cardhang"));
                Check("card: goes on, and the note says again that they're ours", Wait(() => System.Text.Json.JsonSerializer.Deserialize<FansHeld>(File.ReadAllText(Held(d)))!.Card, 10));
                Put(d, "stop");
                Check("card: closes", p.WaitForExit(10_000) && Back(d) && !File.Exists(Held(d)), Say(d));
            });

            // The guard itself is ended: a new one comes.
            Case("guard ended", () =>
            {
                string d = New("guard-ended");
                var (p, guard) = Go(d, "guard ended");
                using (var g = Process.GetProcessById(guard)) g.Kill();
                Check("guard ended: a new one comes", Wait(() => FanGuard.Of(p.Id) is var n && n != 0 && n != guard, 20) && Taken(d), Say(d));

                // Both killed at once: the next start repairs it.
                int two = FanGuard.Of(p.Id);
                using (var g = Process.GetProcessById(two)) g.Kill();
                p.Kill(); p.WaitForExit();
                Thread.Sleep(1500);
                Check("both killed: the fans are stuck, the note is there", Taken(d) && File.Exists(Held(d)), Say(d));
                Put(d, "off");
                p = Start(d);
                Check("both killed: the next start gives them back, though fans are switched off in it", Wait(() => Back(d) && !File.Exists(Held(d)), 20), Say(d));
                Put(d, "stop"); p.WaitForExit(10_000);
            });

            Case("both killed", () =>
            {
                string d = New("both-killed");
                var (p, guard) = Go(d, "both killed 2");
                using (var g = Process.GetProcessById(guard)) g.Kill();
                p.Kill(); p.WaitForExit();
                (p, guard) = Go(d, "both killed 2, next start");
                Put(d, "stop"); p.WaitForExit(10_000);
                Check("both killed 2: closing that one gives the board's own settings back, not the leftovers", Back(d) && !File.Exists(Held(d)), Say(d));
            });

            // Killed and started again at once: the old guard mustn't take the new one's fans away.
            Case("again", () =>
            {
                string d = New("again");
                var (p, guard) = Go(d, "again");
                p.Kill(); p.WaitForExit();
                p = Start(d);
                Check("again: the new one drives", Wait(() => FanGuard.Of(p.Id) != 0 && Taken(d) && Gone(guard), 30), Say(d));
                Thread.Sleep(4000);
                Check("again: and still does", Taken(d) && File.Exists(Held(d)), Say(d));
                Put(d, "stop"); p.WaitForExit(10_000);
                Check("again: closed, all back", Back(d) && !File.Exists(Held(d)), Say(d));
            });

            // Windows was restarted in between: the board has started over by itself, the note is only thrown away.
            Case("restarted", () =>
            {
                string d = New("restarted");
                var (p, guard) = Go(d, "restarted");
                using (var g = Process.GetProcessById(guard)) g.Kill();
                p.Kill(); p.WaitForExit();
                var note = System.Text.Json.JsonSerializer.Deserialize<FansHeld>(File.ReadAllText(Held(d)))!;
                note.Boot += "-before";
                File.WriteAllText(Held(d), System.Text.Json.JsonSerializer.Serialize(note));
                Locked(d, r => { r[0] = 7; r[3] = 99; r[1] = 7; r[4] = 98; });
                Put(d, "off");
                p = Start(d);
                Check("restarted: the old note is thrown away", Wait(() => !File.Exists(Held(d)), 20));
                Put(d, "stop"); p.WaitForExit(10_000);
                Check("restarted: and the board isn't touched", Now(d).SequenceEqual(new byte[] { 7, 7, 4, 99, 98, 150 }), Say(d));
            });

            // Temperatures.
            Case("sensors", () =>
            {
                string d = New("sensors");
                var (p, guard) = Go(d, "sensors");
                Put(d, "hot");
                Check("sensors: 95 degrees, everything we drive runs at full speed", Wait(() => Now(d) is var r && r[3] == 255 && r[4] == 255, 10), Say(d));
                File.Delete(Path.Combine(d, "hot"));
                Check("sensors: cool again, back to normal", Wait(() => Taken(d) && Now(d)[3] < 120, 30), Say(d));
                Put(d, "blind");
                Check("sensors: no temperature any more, the curve goes to its warm speed", Wait(() => Now(d)[3] >= 200, 15), Say(d));
                // The board starts over by itself (sleep): we notice and set it again.
                File.Delete(Path.Combine(d, "blind"));
                Wait(() => Now(d)[3] < 120, 30);
                Locked(d, r => { r[1] = 4; r[4] = 60; });
                Check("sensors: the board forgot our pump speed, it's sent again", Wait(() => Taken(d), 20), Say(d));
                Put(d, "stop"); p.WaitForExit(10_000);
                Check("sensors: closed, all back", Back(d) && !File.Exists(Held(d)), Say(d));
            });

            var running = cases.Select(c => new Thread(() => { try { c.Do(); } catch (Exception ex) { Check(c.Name + ": the test itself", false, ex.ToString()); } })).ToList();
            foreach (var x in running) x.Start();
            foreach (var x in running) x.Join();
        }
        catch (Exception ex) { Check("the test itself", false, ex.ToString()); }
        finally
        {
            foreach (var x in all) { try { if (!x.HasExited) x.Kill(); } catch (InvalidOperationException) { } x.Dispose(); }
        }
        log = log.OrderBy(x => x[5..].Split(':')[0], StringComparer.Ordinal).ToList();
        log.Add($"{log.Count(l => l.StartsWith("ok"))} ok, {log.Count(l => l.StartsWith("FAIL"))} FAIL");
        File.WriteAllLines(Path.Combine(root, "log.txt"), log);
        return log.Any(l => l.StartsWith("FAIL")) ? 1 : 0;
    }
}
