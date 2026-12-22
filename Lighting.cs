using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;

namespace GameHUD;

/// <summary>
/// A lightning strike across the PC's lights when Windows starts, then the lights go back to what
/// they were (e.g. L-Connect's effect). Goes through the OpenRGB SDK server on 127.0.0.1:6742 —
/// OpenRGB itself, or the copy L-Connect 3 runs — so only its documented commands are used.
/// Lian Li fans run by L-Connect itself aren't reachable this way and keep their effect.
/// </summary>
public static class WelcomeLight
{
    static int _busy;

    /// <summary>Plays the strike. atLogon: wait for the lighting software to start and apply its own effect first.</summary>
    public static string Play(bool atLogon)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return Tr("عم يشتغل هلق.");
        try
        {
            OpenRgb? rgb = atLogon ? WaitForServer() : TryConnect();
            if (rgb == null) return Tr("ما لقيت OpenRGB شغّال. شغّل OpenRGB (أو خيار Open RGB بـL-Connect 3) وجرّب كمان مرة.");
            using (rgb) return Strike(rgb);
        }
        catch (Exception ex) { return Tr("ما زبط: ") + ex.Message; }
        finally { Volatile.Write(ref _busy, 0); }
    }

    static OpenRgb? TryConnect() { try { return new OpenRgb(); } catch { return null; } }

    /// <summary>At logon: wait (up to 4 min) for the SDK server, and for L-Connect to have applied its effect.</summary>
    static OpenRgb? WaitForServer()
    {
        var until = DateTime.UtcNow.AddMinutes(4);
        DateTime? seen = null;
        while (DateTime.UtcNow < until)
        {
            Thread.Sleep(3000);
            if (TryConnect() is not OpenRgb rgb) continue;
            seen ??= DateTime.UtcNow;
            // L-Connect applies its effect a few seconds after it starts: let it finish, or it paints over the strike.
            double lconnect = LConnectAge();
            bool settled = lconnect < 0 ? (DateTime.UtcNow - seen.Value).TotalSeconds >= 5 : lconnect >= 20;
            if (settled) return rgb;
            rgb.Dispose();
        }
        return null;
    }

    /// <summary>Seconds since L-Connect 3 started, or -1 when it isn't running.</summary>
    static double LConnectAge()
    {
        foreach (var p in Process.GetProcessesByName("L-Connect 3"))
            using (p)
                try { return (DateTime.Now - p.StartTime).TotalSeconds; } catch { return 60; }
        return -1;
    }

    // Lightning is a slightly blue white. OpenRGB colours are 0x00BBGGRR.
    const int R = 215, G = 228, B = 255;

    // The strike: (milliseconds, brightness 0..1). A sweep along the LEDs first, then flickers,
    // the main flash, and an afterglow that fades out.
    static readonly (int Ms, double Level)[] Steps =
    {
        (350, 0),                                                    // calm before
        (50, 1), (60, 0.12), (45, 0.9), (220, 0),                     // first strike (sweeps in)
        (35, 0.5), (170, 0),                                         // a flicker
        (90, 1), (40, 0.35), (50, 1), (40, 0.6), (70, 1),             // the main flash
        (80, 0.8), (80, 0.6), (80, 0.45), (80, 0.33), (80, 0.24),     // afterglow
        (80, 0.17), (80, 0.11), (80, 0.07), (80, 0.04), (80, 0.02),
        (300, 0),
    };

    static string Strike(OpenRgb rgb)
    {
        int count = rgb.Count();
        var devices = new List<(int Index, OpenRgb.Device Before, int Direct)>();
        for (int i = 0; i < count; i++)
        {
            var d = rgb.Get(i);
            int direct = d.Modes.FindIndex(m => m.Name.Equals("Direct", StringComparison.OrdinalIgnoreCase));
            if (direct >= 0 && d.Leds.Length > 0) devices.Add((i, d, direct));
        }
        if (devices.Count == 0) return Tr("OpenRGB شغّال بس ما في أجهزة بيقدر يتحكم بأضوائها.");

        try
        {
            foreach (var (i, d, direct) in devices) rgb.SetMode(i, direct, d.Modes[direct]);
            bool first = true;
            foreach (var (ms, level) in Steps)
            {
                if (first && level > 0)
                {
                    // The first strike runs along each strip/zone in a few quick steps.
                    first = false;
                    for (int k = 1; k <= 4; k++)
                    {
                        foreach (var (i, d, _) in devices) rgb.SetLeds(i, Frame(d, level, k / 4.0));
                        Thread.Sleep(18);
                    }
                    Thread.Sleep(ms);
                    continue;
                }
                foreach (var (i, d, _) in devices) rgb.SetLeds(i, Frame(d, level, 1));
                Thread.Sleep(ms);
            }
        }
        finally
        {
            // Put every device back the way it was.
            foreach (var (i, d, _) in devices)
                try
                {
                    var m = d.Modes[d.Active];
                    rgb.SetMode(i, d.Active, m);
                    if (m.Name.Equals("Direct", StringComparison.OrdinalIgnoreCase) || m.ColorMode == 1) rgb.SetLeds(i, d.Leds);
                }
                catch { }
        }
        return Tf($"⚡ تمام — ضرب البرق على {devices.Count} أجهزة: ") + string.Join(Tr("، "), devices.Select(x => x.Before.Name));
    }

    /// <summary>All LEDs at one brightness; with reach &lt; 1 only the first part of each zone is lit.</summary>
    static uint[] Frame(OpenRgb.Device d, double level, double reach)
    {
        uint c = (uint)(R * level) | ((uint)(G * level) << 8) | ((uint)(B * level) << 16);
        var leds = new uint[d.Leds.Length];
        foreach (var (start, n) in d.Zones)
        {
            int lit = (int)Math.Ceiling(n * reach);
            for (int k = 0; k < lit && start + k < leds.Length; k++) leds[start + k] = c;
        }
        return leds;
    }
}

/// <summary>Minimal OpenRGB SDK client (protocol 3): list devices, set a mode, set LED colours.</summary>
sealed class OpenRgb : IDisposable
{
    readonly TcpClient _tcp = new();
    readonly NetworkStream _s;
    readonly uint _proto;

    public OpenRgb()
    {
        if (!_tcp.ConnectAsync("127.0.0.1", 6742).Wait(1500)) { _tcp.Dispose(); throw new IOException("OpenRGB isn't listening"); }
        _s = _tcp.GetStream();
        _s.ReadTimeout = _s.WriteTimeout = 3000;
        Send(0, 40, BitConverter.GetBytes(3u));
        _proto = Math.Min(3u, BitConverter.ToUInt32(Receive(40), 0));
        Send(0, 50, Encoding.ASCII.GetBytes("GameHUD\0"));
    }

    public void Dispose() { try { _tcp.Dispose(); } catch { } }

    public int Count() { Send(0, 0, Array.Empty<byte>()); return (int)BitConverter.ToUInt32(Receive(0), 0); }

    public Device Get(int i)
    {
        Send((uint)i, 1, BitConverter.GetBytes(_proto));
        return Device.Parse(Receive(1), _proto);
    }

    public void SetMode(int dev, int index, Mode m)
    {
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        w.Write(index);
        m.Write(w, _proto);
        SendSized((uint)dev, 1101, body.ToArray());
    }

    public void SetLeds(int dev, uint[] colors)
    {
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        w.Write((ushort)colors.Length);
        foreach (var c in colors) w.Write(c);
        SendSized((uint)dev, 1050, body.ToArray());
    }

    /// <summary>Update packets start with their own total size.</summary>
    void SendSized(uint dev, uint id, byte[] body)
    {
        var data = new byte[body.Length + 4];
        BitConverter.GetBytes((uint)data.Length).CopyTo(data, 0);
        body.CopyTo(data, 4);
        Send(dev, id, data);
    }

    void Send(uint dev, uint id, byte[] data)
    {
        var p = new byte[16 + data.Length];
        Encoding.ASCII.GetBytes("ORGB").CopyTo(p, 0);
        BitConverter.GetBytes(dev).CopyTo(p, 4);
        BitConverter.GetBytes(id).CopyTo(p, 8);
        BitConverter.GetBytes((uint)data.Length).CopyTo(p, 12);
        data.CopyTo(p, 16);
        _s.Write(p, 0, p.Length);
    }

    byte[] Receive(uint id)
    {
        while (true)
        {
            var h = ReadExactly(16);
            uint got = BitConverter.ToUInt32(h, 8), len = BitConverter.ToUInt32(h, 12);
            if (len > 4 << 20) throw new IOException("bad OpenRGB reply");
            var data = ReadExactly((int)len);
            if (got == id) return data;   // anything else (e.g. "device list changed") is skipped
        }
    }

    byte[] ReadExactly(int n)
    {
        var b = new byte[n];
        for (int o = 0; o < n;)
        {
            int r = _s.Read(b, o, n - o);
            if (r <= 0) throw new IOException("OpenRGB closed the connection");
            o += r;
        }
        return b;
    }

    public sealed class Mode
    {
        public string Name = "";
        public int Value;
        public uint Flags, SpeedMin, SpeedMax, BrightMin, BrightMax, ColorsMin, ColorsMax, Speed, Bright, Direction, ColorMode;
        public uint[] Colors = Array.Empty<uint>();

        public static Mode Read(BinaryReader r, uint proto)
        {
            var m = new Mode { Name = Str(r), Value = r.ReadInt32(), Flags = r.ReadUInt32(), SpeedMin = r.ReadUInt32(), SpeedMax = r.ReadUInt32() };
            if (proto >= 3) { m.BrightMin = r.ReadUInt32(); m.BrightMax = r.ReadUInt32(); }
            m.ColorsMin = r.ReadUInt32(); m.ColorsMax = r.ReadUInt32(); m.Speed = r.ReadUInt32();
            if (proto >= 3) m.Bright = r.ReadUInt32();
            m.Direction = r.ReadUInt32(); m.ColorMode = r.ReadUInt32();
            m.Colors = new uint[r.ReadUInt16()];
            for (int i = 0; i < m.Colors.Length; i++) m.Colors[i] = r.ReadUInt32();
            return m;
        }

        public void Write(BinaryWriter w, uint proto)
        {
            var name = Encoding.UTF8.GetBytes(Name + "\0");
            w.Write((ushort)name.Length); w.Write(name);
            w.Write(Value); w.Write(Flags); w.Write(SpeedMin); w.Write(SpeedMax);
            if (proto >= 3) { w.Write(BrightMin); w.Write(BrightMax); }
            w.Write(ColorsMin); w.Write(ColorsMax); w.Write(Speed);
            if (proto >= 3) w.Write(Bright);
            w.Write(Direction); w.Write(ColorMode);
            w.Write((ushort)Colors.Length);
            foreach (var c in Colors) w.Write(c);
        }
    }

    public sealed class Device
    {
        public string Name = "";
        public int Active;
        public List<Mode> Modes = new();
        /// <summary>(first LED, LED count) of each zone.</summary>
        public List<(int Start, int Count)> Zones = new();
        public uint[] Leds = Array.Empty<uint>();

        public static Device Parse(byte[] data, uint proto)
        {
            var r = new BinaryReader(new MemoryStream(data));
            r.ReadUInt32(); r.ReadInt32();                  // size, type
            var d = new Device { Name = Str(r) };
            if (proto >= 1) Str(r);                         // vendor
            Str(r); Str(r); Str(r); Str(r);                 // description, version, serial, location
            int modes = r.ReadUInt16();
            d.Active = r.ReadInt32();
            for (int i = 0; i < modes; i++) d.Modes.Add(Mode.Read(r, proto));
            int zones = r.ReadUInt16(), start = 0;
            for (int i = 0; i < zones; i++)
            {
                Str(r); r.ReadInt32(); r.ReadUInt32(); r.ReadUInt32();   // name, type, min, max
                int n = (int)r.ReadUInt32();
                r.ReadBytes(r.ReadUInt16());                              // matrix map
                d.Zones.Add((start, n));
                start += n;
            }
            int leds = r.ReadUInt16();
            for (int i = 0; i < leds; i++) { Str(r); r.ReadUInt32(); }  // LED name, value
            d.Leds = new uint[r.ReadUInt16()];
            for (int i = 0; i < d.Leds.Length; i++) d.Leds[i] = r.ReadUInt32();
            if (d.Active < 0 || d.Active >= d.Modes.Count) d.Active = 0;
            return d;
        }
    }

    static string Str(BinaryReader r) => Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16())).TrimEnd('\0');
}
