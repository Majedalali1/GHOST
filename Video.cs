using System.IO;
using System.Runtime.InteropServices;

namespace GameHUD;

/// <summary>A graphics card a wallpaper can run on.</summary>
public sealed record GpuInfo(string Name, long Luid, bool Integrated, long MemoryMB, string Vendor);

/// <summary>What's in a video file.</summary>
public sealed record VideoInfo(int Width, int Height, double Fps, double Seconds, string Codec, bool Sound, bool Hdr);

/// <summary>
/// The few Direct3D 11, DXGI and Media Foundation calls the wallpapers need, straight through their interface tables:
/// all of it is part of Windows, so it works with any maker's card and adds nothing to the program's size.
/// </summary>
public static unsafe class Dx
{
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(in Guid iid, out nint factory);
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(nint adapter, int type, nint software, uint flags, int[] levels, uint count, uint sdk, out nint device, out int level, out nint context);
    [DllImport("mfplat.dll")] static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] public static extern int MFCreateAttributes(out nint attributes, uint size);
    [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out nint type);
    [DllImport("mfplat.dll")] public static extern int MFCreateDXGIDeviceManager(out uint token, out nint manager);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] public static extern int MFCreateSourceReaderFromURL(string url, nint attributes, out nint reader);

    static readonly Guid Factory2 = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0"), Multithread = new("9b7e4e00-342c-4106-a19f-4f2704f689f0");

    public static void** V(nint p) => *(void***)p;

    public static nint Query(nint p, in Guid iid)
    {
        nint r;
        fixed (Guid* g = &iid) return ((delegate* unmanaged<nint, Guid*, nint*, int>)V(p)[0])(p, g, &r) >= 0 ? r : 0;
    }

    public static void Release(ref nint p)
    {
        if (p == 0) return;
        ((delegate* unmanaged<nint, uint>)V(p)[2])(p);
        p = 0;
    }

    public static void Ok(int hr, string what) { if (hr < 0) throw new VideoException(what, hr); }

    public static nint Factory() { Ok(CreateDXGIFactory1(Factory2, out nint f), "DXGI"); return f; }

    static bool _started;
    static readonly object Gate = new();
    public static void StartMedia()
    {
        lock (Gate)
        {
            if (_started) return;
            Ok(MFStartup(0x00020070, 1), "Media Foundation"); // missing on "N" editions of Windows without the Media Feature Pack
            _started = true;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct AdapterDesc { public fixed char Name[128]; public uint Vendor, Device, SubSys, Revision; public nuint Video, System, Shared; public long Luid; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    struct OutputDesc { public fixed char Name[32]; public int L, T, R, B; public int Attached, Rotation; public nint Monitor; }

    /// <summary>Calls back for every real card; the pointer is only good inside the call. Return true to stop.</summary>
    static void EachAdapter(Func<nint, AdapterDesc, bool> see)
    {
        nint factory = Factory();
        try
        {
            for (uint i = 0; ; i++)
            {
                nint a;
                if (((delegate* unmanaged<nint, uint, nint*, int>)V(factory)[12])(factory, i, &a) < 0) return; // EnumAdapters1
                AdapterDesc d;
                ((delegate* unmanaged<nint, AdapterDesc*, int>)V(a)[10])(a, &d);
                bool stop = (d.Flags & 2) == 0 && see(a, d); // 2 = Windows' software one
                Release(ref a);
                if (stop) return;
            }
        }
        finally { Release(ref factory); }
    }

    /// <summary>Names only: asks nothing of the cards, so a laptop's big one stays asleep.</summary>
    public static List<(string Name, long Luid)> Cards()
    {
        var list = new List<(string, long)>();
        try { EachAdapter((_, d) => { long luid = d.Luid; if (!list.Any(x => x.Item2 == luid)) list.Add((new string(d.Name).Trim(), luid)); return false; }); } catch (Exception) { }
        return list;
    }

    static List<GpuInfo>? _gpus;

    /// <summary>The PC's cards, each once, in Windows' order (the one with the main screen first).</summary>
    public static List<GpuInfo> Gpus(bool again = false)
    {
        lock (Gate)
        {
            if (_gpus != null && !again) return _gpus;
            var list = new List<GpuInfo>();
            try
            {
                EachAdapter((a, d) =>
                {
                    long luid = d.Luid;
                    if (list.Any(g => g.Luid == luid)) return false;
                    if (D3D11CreateDevice(a, 0, 0, 0x20, Levels, (uint)Levels.Length, 7, out nint dev, out _, out nint ctx) < 0) return false;
                    int* o = stackalloc int[8]; // D3D11_FEATURE_DATA_D3D11_OPTIONS2; the last one = shares the PC's memory
                    bool shared = ((delegate* unmanaged<nint, int, void*, uint, int>)V(dev)[33])(dev, 14, o, 32) >= 0 && o[7] != 0;
                    Release(ref ctx); Release(ref dev);
                    list.Add(new(new string(d.Name).Trim(), d.Luid, shared, (long)(d.Video >> 20), d.Vendor switch { 0x10DE => "NVIDIA", 0x1002 or 0x1022 => "AMD", 0x8086 => "Intel", 0x5143 or 0x4D4F4351 => "Qualcomm", _ => "" }));
                    return false;
                });
            }
            catch (Exception) { }
            return _gpus = list;
        }
    }

    static readonly int[] Levels = { 0xB100, 0xB000, 0xA100, 0xA000 };

    /// <summary>The card a screen is plugged into (0 = not known).</summary>
    public static long LuidOf(nint monitor) { long luid = Output(monitor, out nint o); Release(ref o); return luid; }

    /// <summary>The screen as its card knows it, for waiting on its refreshes. The caller releases it.</summary>
    public static long Output(nint monitor, out nint output)
    {
        long luid = 0;
        nint found = 0;
        try
        {
            EachAdapter((a, d) =>
            {
                for (uint i = 0; ; i++)
                {
                    nint o;
                    if (((delegate* unmanaged<nint, uint, nint*, int>)V(a)[7])(a, i, &o) < 0) return false;
                    OutputDesc od;
                    ((delegate* unmanaged<nint, OutputDesc*, int>)V(o)[7])(o, &od);
                    if (od.Monitor == monitor) { luid = d.Luid; found = o; return true; }
                    Release(ref o);
                }
            });
        }
        catch (Exception) { }
        output = found;
        return luid;
    }

    public static (nint Device, nint Context) Device(long luid)
    {
        nint device = 0, context = 0;
        int hr = unchecked((int)0x887A0002); // not found
        EachAdapter((a, d) =>
        {
            if (d.Luid != luid) return false;
            // 0x20: for the desktop's pixel format, 0x800: with the video parts
            hr = D3D11CreateDevice(a, 0, 0, 0x820, Levels, (uint)Levels.Length, 7, out device, out _, out context);
            return true;
        });
        Ok(hr, "Direct3D");
        nint mt = Query(device, Multithread);
        if (mt != 0) { ((delegate* unmanaged<nint, int, int>)V(mt)[5])(mt, 1); Release(ref mt); } // decoder and screen use it from two threads
        return (device, context);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Texture2DDesc { public uint Width, Height, Mips, Array, Format, Samples, Quality, Usage, Bind, Cpu, Misc; }

    public static nint Texture(nint device, int w, int h, uint format, uint bind, uint usage = 0, uint cpu = 0, uint mips = 1, uint misc = 0)
    {
        var d = new Texture2DDesc { Width = (uint)w, Height = (uint)h, Mips = mips, Array = 1, Format = format, Samples = 1, Usage = usage, Bind = bind, Cpu = cpu, Misc = misc };
        nint t;
        Ok(((delegate* unmanaged<nint, Texture2DDesc*, void*, nint*, int>)V(device)[5])(device, &d, null, &t), "texture");
        return t;
    }

    public static void Copy(nint context, nint to, nint from) => ((delegate* unmanaged<nint, nint, nint, void>)V(context)[47])(context, to, from);

    /// <summary>One size of a texture onto the largest of another.</summary>
    public static void CopyPart(nint context, nint to, nint from, uint size = 0) => ((delegate* unmanaged<nint, nint, uint, uint, uint, uint, nint, uint, void*, void>)V(context)[46])(context, to, 0, 0, 0, 0, from, size, null);
    public static nint View(nint device, nint texture) { nint v; Ok(((delegate* unmanaged<nint, nint, void*, nint*, int>)V(device)[7])(device, texture, null, &v), "view"); return v; }
    /// <summary>The card works out the smaller sizes of a texture from its largest.</summary>
    public static void Smaller(nint context, nint view) => ((delegate* unmanaged<nint, nint, void>)V(context)[54])(context, view);

    [StructLayout(LayoutKind.Sequential)] public struct Mapped { public byte* Data; public uint Row, Depth; }
    public static Mapped Map(nint context, nint texture, int type)
    {
        Mapped m;
        Ok(((delegate* unmanaged<nint, nint, uint, int, uint, Mapped*, int>)V(context)[14])(context, texture, 0, type, 0, &m), "map");
        return m;
    }
    public static void Unmap(nint context, nint texture) => ((delegate* unmanaged<nint, nint, uint, void>)V(context)[15])(context, texture, 0);

    // IMFAttributes
    public static int GetInt(nint a, Guid key, int none = 0) { uint v; return ((delegate* unmanaged<nint, Guid*, uint*, int>)V(a)[7])(a, &key, &v) >= 0 ? (int)v : none; }
    public static (int A, int B) GetPair(nint a, Guid key) { ulong v; return ((delegate* unmanaged<nint, Guid*, ulong*, int>)V(a)[8])(a, &key, &v) >= 0 ? ((int)(v >> 32), (int)(uint)v) : (0, 0); }
    public static Guid GetGuid(nint a, Guid key) { Guid v; return ((delegate* unmanaged<nint, Guid*, Guid*, int>)V(a)[10])(a, &key, &v) >= 0 ? v : default; }
    public static bool GetBlob(nint a, Guid key, void* to, uint size) { uint got; return ((delegate* unmanaged<nint, Guid*, void*, uint, uint*, int>)V(a)[15])(a, &key, to, size, &got) >= 0; }
    public static void SetInt(nint a, Guid key, uint v) => ((delegate* unmanaged<nint, Guid*, uint, int>)V(a)[21])(a, &key, v);
    public static void SetGuid(nint a, Guid key, Guid v) => ((delegate* unmanaged<nint, Guid*, Guid*, int>)V(a)[24])(a, &key, &v);
    public static void SetObject(nint a, Guid key, nint v) => ((delegate* unmanaged<nint, Guid*, nint, int>)V(a)[27])(a, &key, v);
}

public sealed class VideoException : Exception
{
    public VideoException(string what, int hr) : base(Explain(what, hr)) => HResult = hr;

    static string Explain(string what, int hr) => (uint)hr switch
    {
        0xC00D5212 or 0xC00D36B4 or 0xC00D5211 => Tr("ويندوز ما عنده فك لهالنوع من الفيديو."),       // no decoder / type not supported
        0xC00D36C4 or 0xC00D36D5 => Tr("هالملف مو فيديو بيعرفه ويندوز."),                              // unsupported byte stream / no such stream
        0x80070002 or 0x80070003 => Tr("الملف مو موجود."),
        0x80070005 or 0x80070020 => Tr("الملف مقفول أو ممنوع القراءة."),
        0x887A0005 or 0x887A0006 or 0x887A0007 or 0x887A0020 => Tr("كرت الشاشة أعاد التشغيل."),
        0x8007000E or 0x887A0001 => Tf($"ذاكرة الكرت ما كفت أو الكرت ما بيدعمها ({what})."),
        _ => $"{what}: 0x{(uint)hr:X8}",
    };

    public bool DeviceLost => (uint)HResult is 0x887A0005 or 0x887A0006 or 0x887A0007 or 0x887A0020;
    public bool NoDecoder => (uint)HResult is 0xC00D5212 or 0xC00D36B4 or 0xC00D5211;
}

/// <summary>One card, ready to decode and scale video.</summary>
public sealed unsafe class VideoGpu : IDisposable
{
    static readonly Guid VideoDeviceId = new("10ec4d5b-975a-4689-b9e4-d0aac30fe333"), VideoContextId = new("61f21c45-3c0e-4a74-9cea-67100d9ad5e4"), VideoContext1Id = new("a7f026da-a5f8-4487-a564-15e34357651e");
    public nint Device, Context, Video, Draw, Draw1, Manager;
    public long Luid { get; }

    public VideoGpu(long luid)
    {
        Luid = luid;
        Dx.StartMedia();
        (Device, Context) = Dx.Device(luid);
        try
        {
            Video = Dx.Query(Device, VideoDeviceId);
            Draw = Dx.Query(Context, VideoContextId);
            if (Video == 0 || Draw == 0) throw new VideoException("video", unchecked((int)0x887A0004));
            Draw1 = Dx.Query(Context, VideoContext1Id);
            Dx.Ok(Dx.MFCreateDXGIDeviceManager(out uint token, out Manager), "manager");
            Dx.Ok(((delegate* unmanaged<nint, nint, uint, int>)Dx.V(Manager)[7])(Manager, Device, token), "manager");
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        Dx.Release(ref Manager); Dx.Release(ref Draw1); Dx.Release(ref Draw); Dx.Release(ref Video);
        if (Context != 0) { ((delegate* unmanaged<nint, void>)Dx.V(Context)[110])(Context); ((delegate* unmanaged<nint, void>)Dx.V(Context)[111])(Context); } // ClearState, Flush: gives the memory back now
        Dx.Release(ref Context); Dx.Release(ref Device);
    }
}

/// <summary>How a picture fills a screen of another shape.</summary>
public enum WallFit { Fill, Fit, Stretch }

/// <summary>How it's shown; the three numbers go from -100 to 100, 0 = as it is.</summary>
public readonly record struct WallLook(WallFit Fit, int Brightness = 0, int Contrast = 0, int Saturation = 0);

/// <summary>Scales a frame (any size and pixel format the card reads) onto a screen-sized picture, on the card.</summary>
public sealed unsafe class Scaler : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Content { public int Format; public uint InNum, InDen, InW, InH, OutNum, OutDen, OutW, OutH; public int Usage; }
    [StructLayout(LayoutKind.Sequential)] struct InView { public uint FourCC, Dimension, Mip, Slice; }
    [StructLayout(LayoutKind.Sequential)] struct OutView { public uint Dimension, Mip, First, Count; }
    [StructLayout(LayoutKind.Sequential)] struct Stream { public int Enable; public uint Out, In, Past, Future; public nint PastS, Input, FutureS, PastR, InputR, FutureR; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }

    readonly VideoGpu _g;
    nint _enum, _proc;
    readonly Dictionary<nint, nint> _outs = new();
    readonly bool _once; // every picture is a new one

    /// <summary>x, y, w, h: the part of the source that holds the picture (decoders pad it).</summary>
    public Scaler(VideoGpu g, int codedW, int codedH, (int X, int Y, int W, int H) part, int outW, int outH, WallLook look, uint colors, bool hdr, bool video = false)
    {
        _g = g;
        _once = video;
        try
        {
            var c = new Content { InNum = 60, InDen = 1, InW = (uint)codedW, InH = (uint)codedH, OutNum = 60, OutDen = 1, OutW = (uint)outW, OutH = (uint)outH, Usage = 0 };
            nint e, p;
            Dx.Ok(((delegate* unmanaged<nint, Content*, nint*, int>)Dx.V(g.Video)[10])(g.Video, &c, &e), "scaler");
            _enum = e;
            Dx.Ok(((delegate* unmanaged<nint, nint, uint, nint*, int>)Dx.V(g.Video)[4])(g.Video, _enum, 0, &p), "scaler");
            _proc = p;
            var (src, dst) = Place(part, outW, outH, look.Fit);
            void** d = Dx.V(g.Draw);
            var all = new Rect { R = outW, B = outH };
            ((delegate* unmanaged<nint, nint, int, Rect*, void>)d[13])(g.Draw, _proc, 1, &all);
            ((delegate* unmanaged<nint, nint, uint, int, void>)d[27])(g.Draw, _proc, 0, 0);                 // progressive
            ((delegate* unmanaged<nint, nint, uint, int, Rect*, void>)d[30])(g.Draw, _proc, 0, 1, &src);
            ((delegate* unmanaged<nint, nint, uint, int, Rect*, void>)d[31])(g.Draw, _proc, 0, 1, &dst);
            ((delegate* unmanaged<nint, nint, uint, int, void>)d[37])(g.Draw, _proc, 0, 0);                 // no "enhancements" of the driver's
            Filter(0, look.Brightness); Filter(1, look.Contrast); Filter(3, look.Saturation);
            uint rgb = video ? 4u | 1u << 4 : 0; // for the encoder: BT.709, 16–235
            if (hdr && g.Draw1 != 0)
            {
                // HDR10 onto a normal desktop: the card maps the brightness.
                ((delegate* unmanaged<nint, nint, uint, int, void>)Dx.V(g.Draw1)[74])(g.Draw1, _proc, 0, 13);
                ((delegate* unmanaged<nint, nint, int, void>)Dx.V(g.Draw1)[70])(g.Draw1, _proc, video ? 6 : 0);
            }
            else
            {
                ((delegate* unmanaged<nint, nint, uint, uint*, void>)d[28])(g.Draw, _proc, 0, &colors);
                ((delegate* unmanaged<nint, nint, uint*, void>)d[15])(g.Draw, _proc, &rgb);
            }
        }
        catch { Dispose(); throw; }
    }

    [StructLayout(LayoutKind.Sequential)] struct Range { public int Min, Max, Default; public float Step; }

    void Filter(int which, int amount)
    {
        if (amount == 0) return;
        Range r;
        if (((delegate* unmanaged<nint, int, Range*, int>)Dx.V(_enum)[12])(_enum, which, &r) < 0 || r.Max <= r.Min) return; // the card has no such control
        // Only part of the way to the card's extremes: those are a black or a white screen.
        double level = r.Default + (amount > 0 ? r.Max - r.Default : r.Default - r.Min) * Math.Clamp(amount, -100, 100) / 100.0 * (which == 0 ? 0.6 : 0.8);
        ((delegate* unmanaged<nint, nint, uint, int, int, int, void>)Dx.V(_g.Draw)[38])(_g.Draw, _proc, 0, which, 1, (int)Math.Round(level));
    }

    static (Rect Src, Rect Dst) Place((int X, int Y, int W, int H) p, int w, int h, WallFit fit)
    {
        var src = new Rect { L = p.X, T = p.Y, R = p.X + p.W, B = p.Y + p.H };
        var dst = new Rect { R = w, B = h };
        double scale = fit == WallFit.Fit ? Math.Min((double)w / p.W, (double)h / p.H) : Math.Max((double)w / p.W, (double)h / p.H);
        if (fit == WallFit.Fill)
        {
            int cw = Math.Min(p.W, (int)Math.Round(w / scale)), ch = Math.Min(p.H, (int)Math.Round(h / scale));
            src.L += (p.W - cw) / 2 & ~1; src.T += (p.H - ch) / 2 & ~1; // colour is stored for pairs of pixels
            src.R = src.L + cw; src.B = src.T + ch;
        }
        else if (fit == WallFit.Fit)
        {
            int dw = (int)Math.Round(p.W * scale), dh = (int)Math.Round(p.H * scale);
            dst.L = (w - dw) / 2; dst.T = (h - dh) / 2; dst.R = dst.L + dw; dst.B = dst.T + dh;
        }
        return (src, dst);
    }

    public void Run(nint from, uint slice, nint to)
    {
        var iv = new InView { Dimension = 1, Slice = slice };
        nint input;
        Dx.Ok(((delegate* unmanaged<nint, nint, nint, InView*, nint*, int>)Dx.V(_g.Video)[8])(_g.Video, from, _enum, &iv, &input), "frame");
        try
        {
            if (!_outs.TryGetValue(to, out nint output))
            {
                var ov = new OutView { Dimension = 1 };
                Dx.Ok(((delegate* unmanaged<nint, nint, nint, OutView*, nint*, int>)Dx.V(_g.Video)[9])(_g.Video, to, _enum, &ov, &output), "picture");
                if (!_once) _outs[to] = output;
            }
            nint mine = _once ? output : 0;
            var s = new Stream { Enable = 1, Input = input };
            int hr = ((delegate* unmanaged<nint, nint, nint, uint, uint, Stream*, int>)Dx.V(_g.Draw)[53])(_g.Draw, _proc, output, 0, 1, &s);
            Dx.Release(ref mine);
            Dx.Ok(hr, "scale");
        }
        finally { Dx.Release(ref input); }
    }

    public void Dispose()
    {
        foreach (nint o in _outs.Values) { nint x = o; Dx.Release(ref x); }
        _outs.Clear();
        Dx.Release(ref _proc); Dx.Release(ref _enum);
    }
}

/// <summary>Something that gives one picture after another.</summary>
public interface IFrames : IDisposable
{
    double Fps { get; }
    /// <summary>Takes the next frame; false at the end. Time in seconds from the start.</summary>
    bool Read(out double time);
    /// <summary>The frame just taken, onto a screen-sized picture.</summary>
    void Paint(nint target);
    void Seek(double seconds);
    void Look(WallLook look);
    bool Hardware { get; }
    /// <summary>From here on, frames are made ready before they're asked for.</summary>
    void Ahead() { }
}

/// <summary>A video file: decoded by the card when it can, by the processor when it can't.</summary>
public sealed unsafe class VideoFile : IFrames
{
    static readonly Guid
        D3DManager = new("ec822da2-e1e9-4b29-a0d8-563c719f5269"), HardwareTransforms = new("a634a91c-822b-41b9-a494-4de4643612b0"),
        MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), SubType = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
        FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"),
        Aperture = new("d7388766-18fe-48c6-a177-ee894867c8c4"), Matrix = new("3e23d450-2c75-4d25-a00e-b91670d12327"), Range = new("c21b8ee5-b956-4071-8daf-325edf5cab11"),
        Transfer = new("5fb0fce9-be5c-4935-a811-ec838f8eed93"), Stride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"), Duration = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a"),
        Video = Media("vids"), DxgiBuffer = new("e7174cfa-1c9e-48b1-8866-626226bfc258"), Tex2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c"),
        Nv12 = Media("NV12"), P010 = Media("P010");

    const uint FirstVideo = 0xFFFFFFFC, FirstAudio = 0xFFFFFFFD, All = 0xFFFFFFFE, Source = 0xFFFFFFFF;

    static Guid Media(string four) => new((uint)(four[0] | four[1] << 8 | four[2] << 16 | four[3] << 24), 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71);

    [StructLayout(LayoutKind.Explicit, Size = 24)] struct Variant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public long Value; }

    readonly VideoGpu? _g;
    readonly int _outW, _outH;
    readonly bool _video;
    WallLook _look;
    nint _reader, _held;
    (int, int, int, int) _part;
    uint _colors;
    Scaler? _scaler;
    nint _staging, _upload; // for frames the processor decoded
    int _codedW, _codedH, _stride;
    bool _p010;
    double _lastTime;

    public VideoInfo Info { get; }
    public double Fps => Info.Fps;
    public bool Hardware { get; private set; }

    /// <summary>g = null: only to read what's in the file.</summary>
    public VideoFile(string path, VideoGpu? g, int outW, int outH, WallLook look, bool video = false)
    {
        (_g, _outW, _outH, _look, _video) = (g, outW, outH, look, video);
        Dx.StartMedia();
        nint attributes = 0, native = 0, want = 0;
        try
        {
            Dx.Ok(Dx.MFCreateAttributes(out attributes, 4), "attributes");
            Dx.SetInt(attributes, HardwareTransforms, 1);
            if (g != null) Dx.SetObject(attributes, D3DManager, g.Manager);
            Dx.Ok(Dx.MFCreateSourceReaderFromURL(path, attributes, out _reader), "open");
            void** r = Dx.V(_reader);
            ((delegate* unmanaged<nint, uint, int, int>)r[4])(_reader, All, 0);
            nint t;
            Dx.Ok(((delegate* unmanaged<nint, uint, uint, nint*, int>)r[5])(_reader, FirstVideo, 0, &t), "video");
            native = t;
            Dx.Ok(((delegate* unmanaged<nint, uint, int, int>)r[4])(_reader, FirstVideo, 1), "video");

            var (w, h) = Dx.GetPair(native, FrameSize);
            if (Visible(native) is { } seen) (w, h) = (seen.W, seen.H);
            var (num, den) = Dx.GetPair(native, FrameRate);
            double fps = num > 0 && den > 0 ? (double)num / den : 30;
            if (fps is < 1 or > 1000) fps = 30;
            fps = Pace(path, fps);
            var kind = Dx.GetGuid(native, SubType).ToByteArray();
            string codec = new(kind.Take(4).Select(b => b is > 32 and < 127 ? (char)b : ' ').ToArray());
            int curve = Dx.GetInt(native, Transfer);
            Variant v = default;
            var key = Duration;
            double seconds = ((delegate* unmanaged<nint, uint, Guid*, Variant*, int>)r[12])(_reader, Source, &key, &v) >= 0 ? v.Value / 1e7 : 0;
            nint sound;
            bool hasSound = ((delegate* unmanaged<nint, uint, uint, nint*, int>)r[5])(_reader, FirstAudio, 0, &sound) >= 0;
            if (hasSound) Dx.Release(ref sound);
            Info = new(w, h, fps, seconds, codec.Trim() switch { "HEVC" or "hvc1" or "HVC1" or "H265" => "HEVC", "AV01" => "AV1", "VP90" => "VP9", "VP80" => "VP8", "avc1" or "H264" => "H.264", var x => x }, hasSound, curve is 15 or 16);
            if (g == null) return;

            // 8-bit frames if the decoder has them, 10-bit ones otherwise.
            int hr = 0;
            foreach (var format in new[] { Nv12, P010 })
            {
                Dx.Release(ref want);
                Dx.Ok(Dx.MFCreateMediaType(out want), "type");
                Dx.SetGuid(want, MajorType, Video);
                Dx.SetGuid(want, SubType, format);
                hr = ((delegate* unmanaged<nint, uint, uint*, nint, int>)r[7])(_reader, FirstVideo, null, want);
                if (hr >= 0) break;
            }
            Dx.Ok(hr, "decoder");
            Dx.Release(ref native);
            Dx.Ok(((delegate* unmanaged<nint, uint, nint*, int>)r[6])(_reader, FirstVideo, &t), "type");
            native = t;
            TypeChanged(native);
        }
        catch { Dispose(); throw; }
        finally { Dx.Release(ref attributes); Dx.Release(ref native); Dx.Release(ref want); }
    }

    /// <summary>The decoder's real frame: its size with the padding, where the picture is in it, and its colours.</summary>
    void TypeChanged(nint t)
    {
        (_codedW, _codedH) = Dx.GetPair(t, FrameSize);
        _p010 = Dx.GetGuid(t, SubType) == P010;
        _stride = Dx.GetInt(t, Stride);
        var part = (0, 0, _codedW, _codedH);
        if (Visible(t) is { } seen) part = (seen.X, seen.Y, Math.Min(seen.W, _codedW - seen.X), Math.Min(seen.H, _codedH - seen.Y));
        else if (Info.Width <= _codedW && Info.Height <= _codedH && Info.Width > 0) part = (0, 0, Info.Width, Info.Height);
        int matrix = Dx.GetInt(t, Matrix), range = Dx.GetInt(t, Range);
        bool bt709 = matrix == 0 ? part.Item4 >= 720 : matrix != 2;
        _colors = (bt709 ? 4u : 0) | (range == 1 ? 2u : 1u) << 4; // MF: 1 = full, 2 = 16–235; the scaler: 1 = 16–235, 2 = full
        _part = part;
        Look(_look);
        Dx.Release(ref _staging); Dx.Release(ref _upload);
    }

    /// <summary>Where the picture is inside the frame, when the file says so.</summary>
    static (int X, int Y, int W, int H)? Visible(nint type)
    {
        short* area = stackalloc short[8]; // MFVideoArea: x (fraction, whole), y (fraction, whole), width, height
        return Dx.GetBlob(type, Aperture, area, 16) && ((int*)area)[2] > 0 && ((int*)area)[3] > 0 ? (area[1], area[3], ((int*)area)[2], ((int*)area)[3]) : null;
    }

    public void Look(WallLook look)
    {
        _look = look;
        _scaler?.Dispose();
        _scaler = null;
        _scaler = new Scaler(_g!, _codedW, _codedH, _part, _outW, _outH, look, _colors, Info.Hdr, _video);
    }

    /// <summary>Frames per second by the frames' own times: what .mkv and .webm files say about themselves can be half of it.</summary>
    static double Pace(string path, double said)
    {
        nint reader = 0;
        try
        {
            if (Dx.MFCreateSourceReaderFromURL(path, 0, out reader) < 0) return said;
            void** r = Dx.V(reader);
            ((delegate* unmanaged<nint, uint, int, int>)r[4])(reader, All, 0);
            ((delegate* unmanaged<nint, uint, int, int>)r[4])(reader, FirstVideo, 1);
            var times = new List<long>(); // still packed, so this takes no time
            for (int k = 0; k < 90 && times.Count < 72; k++)
            {
                uint stream, flags;
                long at;
                nint sample = 0;
                if (((delegate* unmanaged<nint, uint, uint, uint*, uint*, long*, nint*, int>)r[9])(reader, FirstVideo, 0, &stream, &flags, &at, &sample) < 0) break;
                if (sample != 0) times.Add(at);
                Dx.Release(ref sample);
                if ((flags & 3) != 0) break;
            }
            times.Sort();
            if (times.Count > 40) times.RemoveRange(times.Count - 8, 8); // they come in decoding order: some of the last ones have neighbours still to come
            if (times.Count < 8 || times[^1] <= times[0]) return said;
            double fps = (times.Count - 1) * 1e7 / (times[^1] - times[0]);
            if (fps is < 1 or > 1000 || Math.Abs(fps - said) / said < 0.03) return said;
            foreach (double usual in new[] { 23.976, 24, 25, 29.97, 30, 48, 50, 59.94, 60, 72, 75, 90, 100, 119.88, 120, 144, 165, 180, 240 }) if (Math.Abs(fps - usual) / usual < 0.004) return usual;
            return Math.Round(fps, 2);
        }
        finally { Dx.Release(ref reader); }
    }

    /// <summary>What the decoder gave: a frame, or the end (no sample). Type: how frames look from this one on, if that changed.</summary>
    readonly record struct Got(nint Sample, double Time, nint Type = 0, Exception? Error = null);

    Got One()
    {
        nint type = 0;
        for (int empty = 0; empty < 500; empty++)
        {
            uint stream, flags;
            long at;
            nint sample = 0;
            int hr = ((delegate* unmanaged<nint, uint, uint, uint*, uint*, long*, nint*, int>)Dx.V(_reader)[9])(_reader, FirstVideo, 0, &stream, &flags, &at, &sample);
            if (hr >= 0 && (flags & 1) != 0) hr = unchecked((int)0x80004005);
            if (hr < 0) { Dx.Release(ref sample); Dx.Release(ref type); return new(0, 0, 0, new VideoException("decode", hr)); }
            if ((flags & 0x20) != 0)
            {
                Dx.Release(ref type);
                nint t;
                if (((delegate* unmanaged<nint, uint, nint*, int>)Dx.V(_reader)[6])(_reader, FirstVideo, &t) >= 0) type = t;
            }
            if (sample != 0) return new(sample, at / 1e7, type);
            if ((flags & 2) != 0) break;
        }
        return new(0, 0, type);
    }

    public bool Read(out double time)
    {
        Dx.Release(ref _held);
        Got g;
        if (_thread == null) g = One();
        else lock (_ready)
        {
            while (_ready.Count == 0) Monitor.Wait(_ready);
            g = _ready.Dequeue();
            Monitor.PulseAll(_ready);
        }
        _held = g.Sample;
        if (g.Error != null) throw g.Error;
        nint type = g.Type;
        if (type != 0) try { TypeChanged(type); } finally { Dx.Release(ref type); }
        _rewound = _thread != null && g.Sample == 0;
        if (g.Sample != 0) _lastTime = g.Time;
        time = _lastTime;
        return g.Sample != 0;
    }

    // ---- reading ahead, so that a frame that takes long to decode, or the jump back to the start, isn't late ----
    readonly Queue<Got> _ready = new();
    Thread? _thread;
    int _ahead;
    bool _stop, _rewound;

    public void Ahead()
    {
        if (_thread != null) return;
        _ahead = (long)_codedW * _codedH > 9_000_000 ? 2 : 3; // an 8K frame is 50 MB
        _stop = _rewound = false;
        _thread = new Thread(Fill) { IsBackground = true, Name = "wallpaper decoding" };
        _thread.Start();
    }

    void Fill()
    {
        while (true)
        {
            lock (_ready)
            {
                while (!_stop && _ready.Count >= _ahead) Monitor.Wait(_ready);
                if (_stop) return;
            }
            var g = One();
            if (g is { Sample: 0, Error: null }) try { Rewind(0); } catch (Exception ex) { g = g with { Error = ex }; }
            lock (_ready) { _ready.Enqueue(g); Monitor.PulseAll(_ready); }
            if (g.Error != null) return;
        }
    }

    void Halt()
    {
        if (_thread == null) return;
        lock (_ready) { _stop = true; Monitor.PulseAll(_ready); }
        Empty(); // the decoder may be waiting for one of these to come back
        _thread.Join();
        _thread = null;
        Empty();
        void Empty() { lock (_ready) while (_ready.TryDequeue(out var g)) { nint s = g.Sample, t = g.Type; Dx.Release(ref s); Dx.Release(ref t); } }
    }

    public void Paint(nint target) { if (_held != 0) Paint(_held, target); }

    void Paint(nint sample, nint target)
    {
        nint buffer;
        Dx.Ok(((delegate* unmanaged<nint, uint, nint*, int>)Dx.V(sample)[40])(sample, 0, &buffer), "frame");
        nint dxgi = 0, texture = 0;
        try
        {
            dxgi = Dx.Query(buffer, DxgiBuffer);
            if (dxgi != 0)
            {
                Hardware = true;
                var id = Tex2D;
                uint slice;
                Dx.Ok(((delegate* unmanaged<nint, Guid*, nint*, int>)Dx.V(dxgi)[3])(dxgi, &id, &texture), "frame");
                ((delegate* unmanaged<nint, uint*, int>)Dx.V(dxgi)[4])(dxgi, &slice);
                _scaler!.Run(texture, slice, target);
                return;
            }
            Hardware = false;
            Dx.Release(ref buffer);
            Dx.Ok(((delegate* unmanaged<nint, nint*, int>)Dx.V(sample)[41])(sample, &buffer), "frame"); // in one piece
            uint format = _p010 ? 104u : 103u, bytes = _p010 ? 2u : 1u;
            if (_staging == 0)
            {
                _staging = Dx.Texture(_g!.Device, _codedW, _codedH, format, 0, 3, 0x10000);
                _upload = Dx.Texture(_g.Device, _codedW, _codedH, format, 0x200); // as a decoder's frame would be
            }
            byte* data; uint max, length;
            Dx.Ok(((delegate* unmanaged<nint, byte**, uint*, uint*, int>)Dx.V(buffer)[3])(buffer, &data, &max, &length), "frame");
            try
            {
                long row = _stride > 0 ? _stride : _codedW * bytes;
                if (row * _codedH * 3 / 2 > length) row = length * 2L / 3 / _codedH;
                var m = Dx.Map(_g!.Context, _staging, 2);
                long line = Math.Min(row, _codedW * bytes);
                for (int y = 0; y < _codedH * 3 / 2; y++) Buffer.MemoryCopy(data + y * row, m.Data + (long)y * m.Row, m.Row, line); // the colour plane follows the light one
                Dx.Unmap(_g.Context, _staging);
            }
            finally { ((delegate* unmanaged<nint, int>)Dx.V(buffer)[4])(buffer); }
            Dx.Copy(_g.Context, _upload, _staging);
            _scaler!.Run(_upload, 0, target);
        }
        finally { Dx.Release(ref texture); Dx.Release(ref dxgi); Dx.Release(ref buffer); }
    }

    public void Seek(double seconds)
    {
        Dx.Release(ref _held);
        _lastTime = seconds;
        if (_rewound && seconds == 0) { _rewound = false; return; } // it's already back at the start
        bool ahead = _thread != null;
        Halt();
        Rewind(seconds);
        if (ahead) Ahead();
    }

    void Rewind(double seconds)
    {
        var v = new Variant { Type = 20, Value = (long)(seconds * 1e7) }; // VT_I8
        Guid none = default;
        Dx.Ok(((delegate* unmanaged<nint, Guid*, Variant*, int>)Dx.V(_reader)[8])(_reader, &none, &v), "seek");
    }

    public void Dispose()
    {
        Dx.Release(ref _held);
        Halt();
        _scaler?.Dispose();
        _scaler = null;
        Dx.Release(ref _staging); Dx.Release(ref _upload);
        Dx.Release(ref _reader);
    }

    /// <summary>What's in the file; throws a <see cref="VideoException"/> that says why not.</summary>
    public static VideoInfo Read(string path) { using var f = new VideoFile(path, null, 0, 0, default); return f.Info; }

    /// <summary>How many of the file's frames per second a card gets through (decoded and scaled), measured for a moment.</summary>
    public static (double Fps, bool Hardware) Measure(string path, long luid, int outW, int outH, double seconds, CancellationToken stop = default)
    {
        using var g = new VideoGpu(luid);
        using var f = new VideoFile(path, g, outW, outH, default);
        nint a = Dx.Texture(g.Device, outW, outH, 87, 0x28), read = Dx.Texture(g.Device, outW, outH, 87, 0, 3, 0x20000);
        try
        {
            int n = 0;
            var watch = new System.Diagnostics.Stopwatch();
            for (int i = 0; ; i++)
            {
                stop.ThrowIfCancellationRequested();
                if (!f.Read(out _)) { f.Seek(0); continue; }
                f.Paint(a);
                if (i == 8) { Wait(); watch.Start(); }  // starting up isn't speed
                if (i > 8) n++;
                if (n % 16 == 15) Wait();               // the card works behind our back: count only what's really done
                if (watch.Elapsed.TotalSeconds > seconds) break;
            }
            Wait();
            return (n / watch.Elapsed.TotalSeconds, f.Hardware);
        }
        finally { Dx.Release(ref a); Dx.Release(ref read); }
        void Wait() { Dx.Copy(g.Context, read, a); Dx.Map(g.Context, read, 1); Dx.Unmap(g.Context, read); }
    }
}
