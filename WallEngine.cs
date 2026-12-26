using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace GameHUD;

/// <summary>What a window shows, picture by picture, straight from the card (Windows.Graphics.Capture).</summary>
sealed unsafe class WindowTap : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Size { public int W, H; }
    [DllImport("combase.dll")] static extern int RoInitialize(int type);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int length, out nint h);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(nint h);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(nint name, in Guid iid, out nint factory);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);

    static readonly Guid Interop = new("3628e81b-3cac-4c60-b7f4-23ce0e0c3356"), Item = new("79c3f95b-31f7-4ec2-a464-632ef5d30760"), Pools = new("589b103f-6bbc-5df5-a991-02e28b3b66d5"),
        Device = new("a37624ab-8d5f-4650-9d3e-9eae3d9bc670"), Dxgi = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c"), Inside = new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1"), Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c"),
        Cursor = new("2c39ae40-7d2e-5044-804e-8b6799d4cf9e"), Border = new("f2cdd966-22ae-5ea1-9596-3a289344c3be"), Often = new("67c0ea62-1f85-5061-925a-239be0ac09cb"), Closable = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");

    readonly VideoGpu _g;
    nint _item, _device, _pool, _session;
    public int W { get; }
    public int H { get; }

    internal static nint Factory(string name, in Guid iid)
    {
        Dx.Ok(WindowsCreateString(name, name.Length, out nint h), "capture");
        try { Dx.Ok(RoGetActivationFactory(h, iid, out nint f), "capture"); return f; } finally { WindowsDeleteString(h); }
    }

    /// <param name="buffers">How many pictures wait at most until they're taken.</param>
    /// <param name="unseen">Only if Windows leaves out the frame it otherwise draws round the window.</param>
    public WindowTap(VideoGpu g, nint hwnd, int buffers = 6, bool unseen = false)
    {
        _g = g;
        RoInitialize(1);
        nint factory = 0, dxgi = 0, plain = 0, p;
        try
        {
            factory = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", Interop);
            var iid = Item;
            Dx.Ok(((delegate* unmanaged<nint, nint, Guid*, nint*, int>)Dx.V(factory)[3])(factory, hwnd, &iid, &p), "capture");
            _item = p;
            Size size;
            Dx.Ok(((delegate* unmanaged<nint, Size*, int>)Dx.V(_item)[7])(_item, &size), "capture");
            (W, H) = (size.W, size.H);
            dxgi = Dx.Query(g.Device, Dxgi);
            Dx.Ok(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out plain), "capture");
            _device = Dx.Query(plain, Device);
            Dx.Release(ref factory);
            factory = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", Pools);
            Dx.Ok(((delegate* unmanaged<nint, nint, int, int, Size, nint*, int>)Dx.V(factory)[6])(factory, _device, 87, buffers, size, &p), "capture");
            _pool = p;
            Dx.Ok(((delegate* unmanaged<nint, nint, nint*, int>)Dx.V(_pool)[10])(_pool, _item, &p), "capture");
            _session = p;
            bool Off(Guid what) { nint s = Dx.Query(_session, what); bool ok = s != 0 && ((delegate* unmanaged<nint, byte, int>)Dx.V(s)[7])(s, 0) >= 0; Dx.Release(ref s); return ok; }
            Off(Cursor);
            if (!Off(Border) && unseen) throw new NotSupportedException(); // the yellow frame Windows draws round a window that's being recorded
            nint often = Dx.Query(_session, Often);
            if (often != 0) ((delegate* unmanaged<nint, long, int>)Dx.V(often)[7])(often, 10_000); // no more than 60 a second otherwise
            Dx.Release(ref often);
            Dx.Ok(((delegate* unmanaged<nint, int>)Dx.V(_session)[6])(_session), "capture");
        }
        catch { Dispose(); throw; }
        finally { Dx.Release(ref factory); Dx.Release(ref dxgi); Dx.Release(ref plain); }
    }

    /// <summary>The next picture if there is one, copied onto "to"; the time is in 100 ns.</summary>
    /// <param name="sizes">"to" has smaller sizes of itself too: only its largest is filled.</param>
    public bool Next(nint to, out long time, bool sizes = false)
    {
        time = 0;
        nint frame = 0, surface = 0, inside = 0, texture = 0, p;
        try
        {
            Dx.Ok(((delegate* unmanaged<nint, nint*, int>)Dx.V(_pool)[7])(_pool, &p), "capture");
            if ((frame = p) == 0) return false;
            long t;
            Dx.Ok(((delegate* unmanaged<nint, long*, int>)Dx.V(frame)[7])(frame, &t), "capture");
            time = t;
            if (to == 0) return true;
            Dx.Ok(((delegate* unmanaged<nint, nint*, int>)Dx.V(frame)[6])(frame, &p), "capture");
            surface = p;
            inside = Dx.Query(surface, Inside);
            var iid = Texture2D;
            Dx.Ok(((delegate* unmanaged<nint, Guid*, nint*, int>)Dx.V(inside)[3])(inside, &iid, &p), "capture");
            texture = p;
            if (sizes) Dx.CopyPart(_g.Context, to, texture); else Dx.Copy(_g.Context, to, texture);
            return true;
        }
        finally { Dx.Release(ref texture); Dx.Release(ref inside); Dx.Release(ref surface); Close(ref frame); }
    }

    static void Close(ref nint p)
    {
        if (p == 0) return;
        nint c = Dx.Query(p, Closable);
        if (c != 0) ((delegate* unmanaged<nint, int>)Dx.V(c)[6])(c);
        Dx.Release(ref c);
        Dx.Release(ref p);
    }

    public void Dispose() { Close(ref _session); Close(ref _pool); Close(ref _device); Dx.Release(ref _item); }
}

/// <summary>A window filmed for so many seconds: every picture it drew once, in even steps.</summary>
sealed unsafe class WindowFilm : IFrames
{
    public const int LookW = 64, LookH = 36;
    readonly VideoGpu _g;
    readonly WindowTap _tap;
    readonly CancellationToken _stop;
    readonly int _total;
    readonly Scaler _scaler, _small;
    nint _now, _tiny, _read;
    int _count, _again;
    long _slot;
    double _phase;
    /// <summary>A tiny grey copy of each picture, to find where it can start over.</summary>
    public List<byte[]> Looks { get; } = new();
    public int Repeated { get; private set; }
    /// <summary>The ones that are only the picture before them once more, because none came in time.</summary>
    public List<bool> Same { get; } = new();
    public double Fps { get; }
    public bool Hardware => true;

    public WindowFilm(VideoGpu g, nint hwnd, int w, int h, double seconds, CancellationToken stop)
    {
        (_g, _stop) = (g, stop);
        _tap = new WindowTap(g, hwnd);
        try
        {
            _now = Dx.Texture(g.Device, _tap.W, _tap.H, 87, 0x28);
            _tiny = Dx.Texture(g.Device, LookW, LookH, 87, 0x28);
            _read = Dx.Texture(g.Device, LookW, LookH, 87, 0, 3, 0x20000);
            var all = (0, 0, _tap.W, _tap.H);
            _scaler = new Scaler(g, _tap.W, _tap.H, all, w, h, new(WallFit.Stretch), 0, false, video: true);
            _small = new Scaler(g, _tap.W, _tap.H, all, LookW, LookH, new(WallFit.Stretch), 0, false);

            // It loads first. Then: how many pictures a second it draws.
            var watch = Stopwatch.StartNew();
            double calm = 0;
            while (true)
            {
                Wait(watch.Elapsed.TotalSeconds < 15 ? 20 : 5);
                double at = watch.Elapsed.TotalSeconds;
                if (_count++ % 6 != 0) continue;
                bool black = Tiny().Max() < 14;
                if (black && at < 12) calm = at; // some are really black at first, but none for 12 seconds
                if (at - calm > 2.5) break;
            }
            long last = 0;
            double fps = 0;
            for (int go = 0; go < 8; go++) // while it's still busy with itself some pictures come late: a little more patience then
            {
                var gaps = new List<long>();
                for (long first = last = Wait(5); last - first < 15_000_000 && gaps.Count < 400;) { long t = Wait(5); gaps.Add(t - last); last = t; }
                fps = gaps.Count * 1e7 / Math.Max(1, gaps.Sum());
                gaps.Sort();
                long usual = gaps[gaps.Count / 2];
                if (gaps.Count(g => g > usual * 1.7) <= gaps.Count * 0.03) { fps = 1e7 / gaps.Where(g => g <= usual * 1.7).Average(); break; }
            }
            Fps = new[] { 10.0, 15, 20, 24, 25, 30, 40, 48, 50, 60, 72, 75, 90, 100, 120, 144, 165, 180, 240 }.MinBy(f => Math.Abs(Math.Log(fps / f)));
            if (Math.Abs(fps / Fps - 1) > 0.05) Fps = Math.Clamp(Math.Round(fps, 1), 5, 240);
            _phase = last / 1e7 * Fps;
            _count = 0;
            _slot = 0;
            _total = (int)Math.Round(seconds * Fps);
        }
        catch { Dispose(); throw; }
    }

    long Wait(int seconds)
    {
        for (var until = Environment.TickCount64 + seconds * 1000; ;)
        {
            _stop.ThrowIfCancellationRequested();
            if (_tap.Next(_now, out long time)) return time;
            if (Environment.TickCount64 > until) throw new InvalidOperationException(Tr("Wallpaper Engine ما عم يرسم هالخلفية."));
            Thread.Sleep(1);
        }
    }

    byte[] Tiny()
    {
        _small.Run(_now, 0, _tiny);
        Dx.Copy(_g.Context, _read, _tiny);
        var m = Dx.Map(_g.Context, _read, 1);
        var grey = new byte[LookW * LookH];
        for (int y = 0; y < LookH; y++) { byte* p = m.Data + y * m.Row; for (int x = 0; x < LookW; x++, p += 4) grey[y * LookW + x] = (byte)((p[0] * 29 + p[1] * 150 + p[2] * 77) >> 8); }
        Dx.Unmap(_g.Context, _read);
        return grey;
    }

    public bool Read(out double time)
    {
        time = _count / Fps;
        if (_count >= _total) return false;
        if (_again > 0) { _again--; Repeated++; Looks.Add(Looks[^1]); Same.Add(true); }
        else
        {
            // The pictures come a little early or late; each belongs to the step it's nearest to, and the steps follow their pace.
            for (int late = 0; ; late++)
            {
                double at = Wait(5) / 1e7 * Fps - _phase;
                long slot = (long)Math.Round(at);
                if (slot <= _slot && late < 3) { _phase += (at - slot) * 0.05; continue; } // two for one step: the newer one counts
                _phase += (at - slot) * 0.05;
                _again = (int)Math.Clamp(slot - _slot - 1, 0, 30);
                _slot = Math.Max(slot, _slot + 1);
                break;
            }
            Looks.Add(Tiny());
            Same.Add(false);
        }
        _count++;
        return true;
    }

    public void Paint(nint target) => _scaler.Run(_now, 0, target);
    public void Seek(double seconds) { }
    public void Look(WallLook look) { }
    public void Dispose()
    {
        _tap.Dispose(); _scaler?.Dispose(); _small?.Dispose();
        Dx.Release(ref _now); Dx.Release(ref _tiny); Dx.Release(ref _read);
    }
}

/// <summary>A piece of a video that ends where it starts: its last moments melt into the ones before its first.</summary>
sealed unsafe class LoopFrames : IFrames
{
    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)] static extern int D3DCompile(byte[] source, nint size, string? name, nint defines, nint include, string entry, string target, uint flags, uint flags2, out nint code, out nint errors);
    [StructLayout(LayoutKind.Sequential)] struct BufferDesc { public uint Bytes, Usage, Bind, Cpu, Misc, Stride; }
    [StructLayout(LayoutKind.Sequential)] struct Port { public float X, Y, W, H, Near, Far; }

    const string Source = """
        Texture2D a : register(t0); Texture2D b : register(t1); cbuffer n : register(b0) { float part; float3 no; };
        float4 cover(uint i : SV_VertexID) : SV_Position { return float4(i == 1 ? 3 : -1, i == 2 ? -3 : 1, 0, 1); }
        float4 mix(float4 p : SV_Position) : SV_Target { int3 at = int3(p.xy, 0); return lerp(a.Load(at), b.Load(at), part); }
        """;

    readonly VideoGpu _g;
    readonly VideoFile _file, _start;
    readonly int _w, _h, _frames, _fade;
    readonly Scaler _scaler;
    nint _a, _b, _out, _fromA, _fromB, _on, _vs, _ps, _part;
    int _next;
    public double Fps { get; }
    public bool Hardware => true;
    public double Seconds => _frames / Fps;

    /// <summary>The piece is the frames from "from + fade" to "from + fade + frames".</summary>
    public LoopFrames(VideoGpu g, string file, int w, int h, double fps, int from, int frames, int fade)
    {
        (_g, _w, _h, Fps, _frames, _fade) = (g, w, h, fps, frames, fade);
        _file = new VideoFile(file, g, w, h, new(WallFit.Stretch));
        try
        {
            _start = new VideoFile(file, g, w, h, new(WallFit.Stretch));
            for (int i = 0; i < from + fade; i++) if (!_file.Read(out _)) throw new VideoException("loop", unchecked((int)0xC00D36D5));
            for (int i = 0; i < from; i++) _start.Read(out _);
            nint p;
            nint Shader(string entry, string target, int make)
            {
                byte[] code = Encoding.ASCII.GetBytes(Source);
                int hr = D3DCompile(code, code.Length, null, 0, 0, entry, target, 1u << 15, 0, out nint done, out nint errors);
                Dx.Release(ref errors);
                Dx.Ok(hr, "shader");
                try { nint s; Dx.Ok(((delegate* unmanaged<nint, nint, nint, nint, nint*, int>)Dx.V(g.Device)[make])(g.Device, ((delegate* unmanaged<nint, nint>)Dx.V(done)[3])(done), ((delegate* unmanaged<nint, nint>)Dx.V(done)[4])(done), 0, &s), "shader"); return s; }
                finally { Dx.Release(ref done); }
            }
            _vs = Shader("cover", "vs_5_0", 12);
            _ps = Shader("mix", "ps_5_0", 15);
            void** d = Dx.V(g.Device);
            var b = new BufferDesc { Bytes = 16, Bind = 4 };
            Dx.Ok(((delegate* unmanaged<nint, BufferDesc*, void*, nint*, int>)d[3])(g.Device, &b, null, &p), "buffer");
            _part = p;
            (_a, _b, _out) = (Dx.Texture(g.Device, w, h, 87, 0x28), Dx.Texture(g.Device, w, h, 87, 0x28), Dx.Texture(g.Device, w, h, 87, 0x28));
            Dx.Ok(((delegate* unmanaged<nint, nint, void*, nint*, int>)d[7])(g.Device, _a, null, &p), "layer"); _fromA = p;
            Dx.Ok(((delegate* unmanaged<nint, nint, void*, nint*, int>)d[7])(g.Device, _b, null, &p), "layer"); _fromB = p;
            Dx.Ok(((delegate* unmanaged<nint, nint, void*, nint*, int>)d[9])(g.Device, _out, null, &p), "layer"); _on = p;
            _scaler = new Scaler(g, w, h, (0, 0, w, h), w, h, new(WallFit.Stretch), 0, false, video: true);
        }
        catch { Dispose(); throw; }
    }

    public bool Read(out double time)
    {
        time = _next / Fps;
        if (_next >= _frames) return false;
        if (!_file.Read(out _)) return false;
        if (_next >= _frames - _fade) _start.Read(out _);
        _next++;
        return true;
    }

    public void Paint(nint target)
    {
        _file.Paint(_a);
        int k = _next - 1 - (_frames - _fade);
        if (k < 0) { _scaler.Run(_a, 0, target); return; }
        _start.Paint(_b);
        double u = (k + 1.0) / (_fade + 1);
        nint c = _g.Context;
        void** x = Dx.V(c);
        float* n = stackalloc float[4] { (float)(u * u * (3 - 2 * u)), 0, 0, 0 };
        ((delegate* unmanaged<nint, nint, uint, void*, void*, uint, uint, void>)x[48])(c, _part, 0, null, n, 0, 0);
        nint on = _on, off = 0, part = _part;
        nint* from = stackalloc nint[2] { _fromA, _fromB }, none = stackalloc nint[2] { 0, 0 };
        var v = new Port { W = _w, H = _h, Far = 1 };
        ((delegate* unmanaged<nint, uint, nint*, nint, void>)x[33])(c, 1, &on, 0);
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)x[8])(c, 0, 2, from);
        ((delegate* unmanaged<nint, nint, void>)x[17])(c, 0);
        ((delegate* unmanaged<nint, int, void>)x[24])(c, 4);
        ((delegate* unmanaged<nint, nint, nint, uint, void>)x[11])(c, _vs, 0, 0);
        ((delegate* unmanaged<nint, nint, nint, uint, void>)x[9])(c, _ps, 0, 0);
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)x[16])(c, 0, 1, &part);
        ((delegate* unmanaged<nint, uint, Port*, void>)x[44])(c, 1, &v);
        ((delegate* unmanaged<nint, uint, uint, void>)x[13])(c, 3, 0);
        ((delegate* unmanaged<nint, uint, nint*, nint, void>)x[33])(c, 1, &off, 0);
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)x[8])(c, 0, 2, none);
        _scaler.Run(_out, 0, target);
    }

    public void Seek(double seconds) { }
    public void Look(WallLook look) { }

    public void Dispose()
    {
        _file.Dispose(); _start?.Dispose(); _scaler?.Dispose();
        Dx.Release(ref _fromA); Dx.Release(ref _fromB); Dx.Release(ref _on); Dx.Release(ref _a); Dx.Release(ref _b); Dx.Release(ref _out);
        Dx.Release(ref _vs); Dx.Release(ref _ps); Dx.Release(ref _part);
    }

    /// <summary>
    /// Where a piece at least "least" frames long comes back to what it began with: the nearest there is, over a whole "fade" of frames.
    /// Places with repeated pictures are avoided; Held = how many are still in it.
    /// </summary>
    public static (int From, int Frames, double Off, int Held) Best(IReadOnlyList<byte[]> looks, IReadOnlyList<bool> same, int least, int fade)
    {
        var held = new int[looks.Count + 1];
        for (int i = 0; i < looks.Count; i++) held[i + 1] = held[i] + (same[i] ? 1 : 0);
        int Held(int from, int frames) => held[Math.Min(looks.Count, from + frames + fade)] - held[from];
        const int step = 2;
        int n = looks.Count;
        double Off(int a, int b) { var (x, y) = (looks[a], looks[b]); int s = 0; for (int i = 0; i < x.Length; i++) s += Math.Abs(x[i] - y[i]); return (double)s / x.Length; }
        (int From, int Frames, double Off, double Cost) best = (0, n - fade, 0, double.MaxValue);
        int window = Math.Max(1, fade / step);
        Parallel.For(0, Math.Max(1, (n - fade - least) / step), () => (From: 0, Frames: 0, Off: 0.0, Cost: double.MaxValue), (i, _, mine) =>
        {
            int frames = n - fade - i * step, places = n - frames;
            var off = new double[places / step];
            for (int k = 0; k < off.Length; k++) off[k] = Off(k * step, k * step + frames);
            double sum = 0;
            for (int k = 0; k < off.Length; k++)
            {
                sum += off[k];
                if (k >= window) sum -= off[k - window];
                if (k < window - 1) continue;
                int from = (k - window + 1) * step;
                double mean = sum / window, cost = (mean + 0.05) * (1 + 0.25 * (n - frames) / n) * (1 + 12.0 * Held(from, frames) / frames); // the longer one of two that are as good
                if (cost < mine.Cost) mine = (from, frames, mean, cost);
            }
            return mine;
        }, mine => { lock (looks) if (mine.Cost < best.Cost) best = mine; });
        return (best.From, best.Frames, best.Off, Held(best.From, best.Frames));
    }
}

/// <summary>What goes with a scene's picture: its music, the rain… Taken out of its package, each into a file of its own.</summary>
static class EngineSounds
{
    public static List<WallTrack> Take(string project, string prefix)
    {
        var list = new List<WallTrack>();
        string dir = Path.GetDirectoryName(project)!, pkg = Path.Combine(dir, "scene.pkg");
        using var f = File.Exists(pkg) ? File.OpenRead(pkg) : null;
        using var r = f == null ? null : new BinaryReader(f, Encoding.UTF8);
        var inside = new Dictionary<string, (long At, long Size)>(StringComparer.OrdinalIgnoreCase);
        if (r != null)
        {
            string Text() { int n = r.ReadInt32(); return n is >= 0 and < 4096 ? Encoding.UTF8.GetString(r.ReadBytes(n)) : throw new InvalidDataException("scene.pkg"); }
            Text(); // its version
            int count = r.ReadInt32();
            if (count is < 0 or > 100_000) throw new InvalidDataException("scene.pkg");
            for (int i = 0; i < count; i++) { string name = Text(); inside[name] = (r.ReadUInt32(), r.ReadUInt32()); }
            long start = f!.Position;
            foreach (var k in inside.Keys.ToList()) inside[k] = (inside[k].At + start, inside[k].Size);
        }
        byte[]? Read(string name)
        {
            if (r != null)
            {
                if (!inside.TryGetValue(name, out var e) || e.At + e.Size > f!.Length || e.Size > 400_000_000) return null;
                f.Position = e.At;
                return r.ReadBytes((int)e.Size);
            }
            string file = Path.GetFullPath(Path.Combine(dir, name));
            return file.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(file) ? File.ReadAllBytes(file) : null;
        }
        if (Read("scene.json") is not { } scene) return list;
        using var j = JsonDocument.Parse(scene.AsMemory(scene.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0), new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (!j.RootElement.TryGetProperty("objects", out var objects) || objects.ValueKind != JsonValueKind.Array) return list;
        foreach (var o in objects.EnumerateArray())
        {
            // A setting is either the value itself, or an object with the value in it.
            JsonElement? V(string k) => !o.TryGetProperty(k, out var v) ? null : v.ValueKind == JsonValueKind.Object ? v.TryGetProperty("value", out var x) ? x : null : v;
            if (list.Count == 3 || V("sound") is not { ValueKind: JsonValueKind.Array } names || V("visible") is { ValueKind: JsonValueKind.False } || V("startsilent") is { ValueKind: JsonValueKind.True } || V("playbackmode") is { ValueKind: JsonValueKind.String } mode && mode.GetString() == "single") continue;
            int volume = V("volume") is { ValueKind: JsonValueKind.Number } n ? (int)Math.Round(Math.Clamp(n.GetDouble(), 0, 1) * 100) : 100;
            foreach (var name in names.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!))
            {
                string ext = Path.GetExtension(name).ToLowerInvariant();
                if (volume == 0 || ext is not (".mp3" or ".ogg" or ".wav" or ".flac" or ".m4a" or ".aac" or ".wma") || Read(name) is not { Length: > 1000 } sound) continue;
                string to = $"{prefix}-{list.Count + 1}{ext}";
                File.WriteAllBytes(to, sound);
                Dx.StartMedia();
                bool can = Dx.MFCreateSourceReaderFromURL(to, 0, out nint reader) >= 0;
                Dx.Release(ref reader);
                if (!can) { File.Delete(to); continue; } // Windows has no reader for it
                list.Add(new() { File = to, Volume = volume });
                break; // of several, the first
            }
        }
        return list;
    }
}

/// <summary>
/// Wallpaper Engine's other kinds (scenes, web pages) can only be drawn by itself. So it draws one in a window of its own, out of sight,
/// the window is filmed, and what comes out is a video like any other: from then on Wallpaper Engine isn't needed for it.
/// </summary>
static unsafe class EngineFilm
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowW(string? cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowExW(nint parent, nint after, string? cls, string? title);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint hwnd, int how);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int what);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint hwnd, out Native.RECT r);

    public const double Filmed = 32, Least = 12;

    static Process? Tell(string exe, params string[] what)
    {
        var how = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
        how.ArgumentList.Add("-control");
        foreach (var w in what) how.ArgumentList.Add(w);
        return Process.Start(how);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Limits { public long A, B; public uint Flags; public nuint Min, Max; public uint Active; public nuint Affinity; public uint Priority, Scheduling; public ulong C, D, E, F, G, H; public nuint I, J, K, L; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint CreateJobObjectW(nint security, string? name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(nint job, int what, Limits* limits, int size);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(nint job, nint process);

    /// <summary>It ends with this process, whatever happens to that.</summary>
    static nint Tie(Process p)
    {
        nint job = CreateJobObjectW(0, null);
        var l = new Limits { Flags = 0x2000 };
        SetInformationJobObject(job, 9, &l, sizeof(Limits));
        AssignProcessToJobObject(job, p.Handle);
        return job;
    }

    public static string Run(string exe, string project, string to, int w, int h, double seconds, Action<double> step, CancellationToken stop)
    {
        string name = $"GameHUD-{Environment.ProcessId}-{Environment.TickCount64 % 1_000_000}", raw = Path.ChangeExtension(to, ".film.mp4");
        bool was = Wallpapers.EngineRunning();
        Process? engine = null;
        nint tied = 0;
        var alive = new Timer(_ => step(0), null, 0, 5000); // nothing to show yet, but not stuck
        try
        {
            engine = Tell(exe, "openWallpaper", "-file", project, "-playInWindow", name, "-width", w.ToString(), "-height", h.ToString(), "-borderless");
            if (!was) tied = Tie(engine!);
            nint hwnd = 0;
            for (var until = Environment.TickCount64 + 25_000; (hwnd = FindWindowW(null, name)) == 0;)
            {
                stop.ThrowIfCancellationRequested();
                if (Environment.TickCount64 > until) throw new InvalidOperationException(Tr("Wallpaper Engine ما فتح هالخلفية."));
                Thread.Sleep(20);
            }
            // Beside the screens: it draws all the same, and nothing jumps out at the user.
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new nint(Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64() | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
            Native.SetWindowLongPtr(hwnd, -16, unchecked((nint)0x94000000)); // no title bar
            Native.SetWindowPos(hwnd, 1, GetSystemMetrics(76) + GetSystemMetrics(78) + 200, GetSystemMetrics(77), w, h, Native.SWP_NOACTIVATE | 0x20);
            if (!was)
            {
                try { using var quiet = Tell(exe, "mute"); } catch (Exception) { }
                Behind(engine!.Id);
            }

            long luid = Dx.LuidOf(Native.MonitorFromPoint(new System.Drawing.Point(0, 0), Native.MONITOR_DEFAULTTOPRIMARY));
            using (var gpu = new VideoGpu(luid))
            {
                double fps;
                int fade, held, from, frames;
                double off;
                string say;
                for (int go = 0; ; go++)
                {
                    using var film = new WindowFilm(gpu, hwnd, w, h, seconds, stop);
                    alive.Dispose();
                    if (!was) Behind(engine!.Id);
                    fps = film.Fps;
                    WallConvert.Write(gpu, film, raw, w, h, fps, 1, Bits(w, h, fps) * 2, seconds, 1, null, p => step(p * 0.7), stop);
                    fade = (int)Math.Round(0.7 * fps);
                    (from, frames, off, held) = LoopFrames.Best(film.Looks, film.Same, (int)(Math.Min(Least, seconds * 0.5) * fps), fade);
                    say = $"{fps:0.##} fps, {film.Repeated} of {film.Looks.Count} repeated, {held} of them in the loop, try {go + 1}";
                    if (held <= frames * 0.04 || go > 0) break; // something else kept the PC busy meanwhile: once more
                }
                Shut();
                using var loop = new LoopFrames(gpu, raw, w, h, fps, from, frames, fade);
                WallConvert.Write(gpu, loop, to, w, h, fps, 1, Bits(w, h, fps), loop.Seconds, loop.Seconds, null, p => step(0.72 + p * 0.28), stop);
                return $"{say}; loop {frames / fps:0.0} s from {from / fps:0.0} s, off by {off:0.00}";
            }
        }
        finally
        {
            alive.Dispose();
            Shut();
            try { File.Delete(raw); } catch (Exception) { }
        }

        void Shut()
        {
            if (engine == null) return;
            if (was) try { using var close = Tell(exe, "closeWallpaper", "-location", name); } catch (Exception) { }
            else try { if (!engine.HasExited) engine.Kill(); } catch (Exception) { } // it was only started for this, and has no command to end it
            engine.Dispose();
            engine = null;
            if (tied != 0) Native.CloseHandle(tied);
        }
    }

    static double Bits(int w, int h, double fps) => Math.Clamp(w * (double)h * Math.Pow(fps, 0.75) * 0.42, 3e6, 160e6);

    /// <summary>Started only for this, it also puts its own wallpaper on the desktop: out of the way with it.</summary>
    static void Behind(int pid)
    {
        nint desktop = FindWindowW("Progman", null), w = 0;
        while ((w = FindWindowExW(desktop, w, null, null)) != 0)
        {
            Native.GetWindowThreadProcessId(w, out uint owner);
            if (owner == pid) ShowWindow(w, 0);
        }
    }
}
