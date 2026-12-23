using System.IO;
using System.Runtime.InteropServices;

namespace GameHUD;

/// <summary>Makes a lighter copy of a video, all on the graphics card: for a card that can't keep up with the original.</summary>
public static unsafe class WallConvert
{
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSinkWriterFromURL(string url, nint stream, nint attributes, out nint writer);
    [DllImport("mfplat.dll")] static extern int MFCreateSample(out nint sample);
    [DllImport("mfplat.dll")] static extern int MFCreateDXGISurfaceBuffer(in Guid iid, nint texture, uint sub, int bottomUp, out nint buffer);

    static readonly Guid
        D3DManager = new("ec822da2-e1e9-4b29-a0d8-563c719f5269"), Hardware = new("a634a91c-822b-41b9-a494-4de4643612b0"),
        Major = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Sub = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), Size = new("1652c33d-d6b2-4012-b834-72030849a37d"), Rate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"),
        Shape = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), Bitrate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Interlace = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"), Profile = new("ad76a80b-2d5c-4e0b-b375-64e520137036"),
        Matrix = new("3e23d450-2c75-4d25-a00e-b91670d12327"), Range = new("c21b8ee5-b956-4071-8daf-325edf5cab11"),
        Hz = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), Channels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a"), Bits = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"), BytesPerSecond = new("1aab75c8-cfef-451c-ab95-ac034b8e1731"),
        Video = new("73646976-0000-0010-8000-00aa00389b71"), Audio = new("73647561-0000-0010-8000-00aa00389b71"), Nv12 = new("3231564e-0000-0010-8000-00aa00389b71"), H264 = new("34363248-0000-0010-8000-00aa00389b71"), Hevc = new("43564548-0000-0010-8000-00aa00389b71"),
        Aac = new("00001610-0000-0010-8000-00aa00389b71"), Pcm = new("00000001-0000-0010-8000-00aa00389b71"), Whole = new("95f31b26-95a4-41aa-9303-246a7fc6eef1"), Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    const uint FirstAudio = 0xFFFFFFFD, All = 0xFFFFFFFE;

    /// <summary>What a copy no bigger than w×h and no faster than fps would be.</summary>
    public static (int W, int H, double Fps, int Skip) Plan(VideoInfo v, int w, int h, double fps)
    {
        double scale = Math.Min(1, Math.Min((double)w / v.Width, (double)h / v.Height));
        int skip = fps > 0 ? Math.Max(1, (int)Math.Ceiling(v.Fps / fps - 0.05)) : 1;
        return (Math.Max(64, (int)Math.Round(v.Width * scale) & ~1), Math.Max(64, (int)Math.Round(v.Height * scale) & ~1), v.Fps / skip, skip);
    }

    public static void Run(string from, string to, long luid, int maxW, int maxH, double maxFps, Action<double> step, CancellationToken stop)
    {
        using var gpu = new VideoGpu(luid);
        var info = VideoFile.Read(from);
        var (w, h, fps, skip) = Plan(info, maxW, maxH, maxFps);
        using var src = new VideoFile(from, gpu, w, h, new(WallFit.Stretch), video: true);
        Write(gpu, src, to, w, h, fps, skip, Math.Clamp(w * (double)h * Math.Pow(fps, 0.75) * 0.42, 3e6, 160e6), info.Seconds, 4, info.Sound ? from : null, step, stop);
    }

    /// <summary>One of the HUD's own scenes, drawn frame by frame into a video.</summary>
    public static void Make(Scene scene, LiveArt? art, string to, long luid, int w, int h, double fps, Action<double> step, CancellationToken stop)
    {
        using var gpu = new VideoGpu(luid);
        SceneFrames Ready() { using var alive = new Timer(_ => step(0), null, 5000, 5000); return new SceneFrames(scene, gpu, w, h, fps, video: true, art: art); } // nothing to show yet, but not stuck
        using var src = Ready();
        Write(gpu, src, to, w, h, fps, 1, Scenes.Rate(scene, w, h, fps), scene.Seconds, scene.Seconds, null, step, stop);
    }

    internal static void Write(VideoGpu gpu, IFrames src, string to, int w, int h, double fps, int skip, double bits, double seconds, double whole, string? soundOf, Action<double> step, CancellationToken stop)
    {
        // The encoder turns down more than its standard allows (4K above 60, 2K above 144). Every frame carries its own time anyway,
        // so it's told a slower speed, with the bits to match.
        int slower = w > 4096 || h > 4096 ? 1 : Math.Max(1, (int)Math.Ceiling((w + 15) / 16 * ((h + 15) / 16) * fps / 2_073_600.0));
        nint polite = Dx.Query(gpu.Device, new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c")); // IDXGIDevice: everything else on the card goes first
        if (polite != 0) ((delegate* unmanaged<nint, int, int>)Dx.V(polite)[10])(polite, -7);
        Dx.Release(ref polite);
        nint attributes = 0, writer = 0, type = 0, sound = 0, how = 0;
        bool done = false;
        try
        {
            Dx.Ok(Dx.MFCreateAttributes(out attributes, 2), "write");
            Dx.SetInt(attributes, Hardware, 1);
            Dx.SetObject(attributes, D3DManager, gpu.Manager);
            Dx.Ok(MFCreateSinkWriterFromURL(to, 0, attributes, out writer), "write");
            void** o = Dx.V(writer);

            nint Type(Guid kind)
            {
                Dx.Ok(Dx.MFCreateMediaType(out nint t), "type");
                Dx.SetGuid(t, Major, Video);
                Dx.SetGuid(t, Sub, kind);
                Pair(t, Size, w, h);
                Pair(t, Rate, (int)Math.Round(fps / slower * 1000), 1000);
                Pair(t, Shape, 1, 1);
                Dx.SetInt(t, Interlace, 2);
                Dx.SetInt(t, Matrix, 1);  // BT.709
                Dx.SetInt(t, Range, 2);   // 16–235
                return t;
            }
            uint picture, voice = 0;
            type = Type(w > 4096 || h > 4096 ? Hevc : H264);
            Dx.SetInt(type, Bitrate, (uint)(bits / slower));
            if (w <= 4096 && h <= 4096) Dx.SetInt(type, Profile, 100);
            Dx.Ok(((delegate* unmanaged<nint, nint, uint*, int>)o[3])(writer, type, &picture), "encoder");
            Dx.Release(ref type);
            type = Type(Nv12);
            // A picture written whole looks a touch different from the ones before it, which only say what changed. Left alone the encoder
            // does it every 60 frames: a faint flicker twice a second in a calm wallpaper. An encoder that won't be told keeps its own way.
            Dx.Ok(Dx.MFCreateAttributes(out how, 1), "encoder");
            Dx.SetInt(how, Whole, (uint)Math.Max(60, Math.Ceiling(whole * fps)));
            if (((delegate* unmanaged<nint, uint, nint, nint, int>)o[4])(writer, picture, type, how) < 0)
                Dx.Ok(((delegate* unmanaged<nint, uint, nint, nint, int>)o[4])(writer, picture, type, 0), "encoder");
            Dx.Release(ref type);
            if (soundOf != null) sound = Sound(soundOf, writer, out voice);
            Dx.Ok(((delegate* unmanaged<nint, int>)o[5])(writer), "write");

            double heard = 0;
            long told = Environment.TickCount64;
            long length = (long)(1e7 / fps);
            for (int n = 0; src.Read(out double t); n++)
            {
                stop.ThrowIfCancellationRequested();
                if (n % skip != 0) continue;
                nint texture = 0, buffer = 0, sample = 0;
                try
                {
                    // A new picture each time: it lives until the encoder lets go of it.
                    texture = Dx.Texture(gpu.Device, w, h, 103, 0x20);
                    src.Paint(texture);
                    Dx.Ok(MFCreateDXGISurfaceBuffer(Texture2D, texture, 0, 0, out buffer), "frame");
                    uint size;
                    nint two = Dx.Query(buffer, new Guid("7dc9d5f9-9ed9-44ec-9bbf-0600bb589fbb")); // IMF2DBuffer knows how much is in it
                    if (two != 0) { if (((delegate* unmanaged<nint, uint*, int>)Dx.V(two)[7])(two, &size) >= 0) ((delegate* unmanaged<nint, uint, int>)Dx.V(buffer)[6])(buffer, size); Dx.Release(ref two); }
                    Dx.Ok(MFCreateSample(out sample), "frame");
                    ((delegate* unmanaged<nint, nint, int>)Dx.V(sample)[42])(sample, buffer);
                    ((delegate* unmanaged<nint, long, int>)Dx.V(sample)[36])(sample, n / skip * (long)Math.Round(1e7 / fps));
                    ((delegate* unmanaged<nint, long, int>)Dx.V(sample)[38])(sample, length);
                    Dx.Ok(((delegate* unmanaged<nint, uint, nint, int>)o[6])(writer, picture, sample), "encode");
                }
                finally { Dx.Release(ref sample); Dx.Release(ref buffer); Dx.Release(ref texture); }
                while (sound != 0 && heard <= t + 0.5) if (!Pass(sound, writer, voice, out heard)) Dx.Release(ref sound);
                if (seconds > 0 && Environment.TickCount64 - told > 200) { told = Environment.TickCount64; step(Math.Min(0.99, t / seconds)); }
            }
            while (sound != 0) if (!Pass(sound, writer, voice, out _)) Dx.Release(ref sound);
            Dx.Ok(((delegate* unmanaged<nint, int>)o[11])(writer), "finish");
            done = true;
        }
        finally
        {
            Dx.Release(ref type); Dx.Release(ref how); Dx.Release(ref sound); Dx.Release(ref attributes); Dx.Release(ref writer);
            if (!done) try { File.Delete(to); } catch (Exception) { }
        }
    }

    static void Pair(nint a, Guid key, int x, int y) => ((delegate* unmanaged<nint, Guid*, ulong, int>)Dx.V(a)[22])(a, &key, (ulong)(uint)x << 32 | (uint)y);

    /// <summary>A second reader for the sound: as it is when it's AAC, otherwise turned into it. 0 = goes without.</summary>
    static nint Sound(string from, nint writer, out uint stream)
    {
        stream = 0;
        nint reader = 0, native = 0, type = 0, goal = 0;
        bool ok = false;
        try
        {
            if (Dx.MFCreateSourceReaderFromURL(from, 0, out reader) < 0) return 0;
            void** r = Dx.V(reader);
            ((delegate* unmanaged<nint, uint, int, int>)r[4])(reader, All, 0);
            ((delegate* unmanaged<nint, uint, int, int>)r[4])(reader, FirstAudio, 1);
            nint t;
            if (((delegate* unmanaged<nint, uint, uint, nint*, int>)r[5])(reader, FirstAudio, 0, &t) < 0) return 0;
            native = t;
            uint s;
            void** o = Dx.V(writer);
            if (Dx.GetGuid(native, Sub) == Aac)
            {
                if (((delegate* unmanaged<nint, nint, uint*, int>)o[3])(writer, native, &s) < 0) return 0;
                stream = s;
                ok = ((delegate* unmanaged<nint, uint, nint, nint, int>)o[4])(writer, s, native, 0) >= 0;
                return ok ? reader : 0;
            }
            int hz = Dx.GetInt(native, Hz), channels = Dx.GetInt(native, Channels);
            if (hz is not (44100 or 48000) || channels is not (1 or 2)) return 0; // all the encoder takes
            Dx.MFCreateMediaType(out type);
            Dx.SetGuid(type, Major, Audio); Dx.SetGuid(type, Sub, Pcm); Dx.SetInt(type, Bits, 16);
            if (((delegate* unmanaged<nint, uint, uint*, nint, int>)r[7])(reader, FirstAudio, null, type) < 0) return 0;
            Dx.MFCreateMediaType(out goal);
            Dx.SetGuid(goal, Major, Audio); Dx.SetGuid(goal, Sub, Aac); Dx.SetInt(goal, Bits, 16); Dx.SetInt(goal, Hz, (uint)hz); Dx.SetInt(goal, Channels, (uint)channels); Dx.SetInt(goal, BytesPerSecond, 24000);
            if (((delegate* unmanaged<nint, uint, nint*, int>)r[6])(reader, FirstAudio, &t) < 0) return 0;
            Dx.Release(ref type);
            type = t;
            if (((delegate* unmanaged<nint, nint, uint*, int>)o[3])(writer, goal, &s) < 0) return 0;
            stream = s;
            ok = ((delegate* unmanaged<nint, uint, nint, nint, int>)o[4])(writer, s, type, 0) >= 0;
            return ok ? reader : 0;
        }
        finally { Dx.Release(ref native); Dx.Release(ref type); Dx.Release(ref goal); if (!ok) Dx.Release(ref reader); }
    }

    static bool Pass(nint reader, nint writer, uint to, out double time)
    {
        time = 0;
        uint stream, flags;
        long at;
        nint sample;
        if (((delegate* unmanaged<nint, uint, uint, uint*, uint*, long*, nint*, int>)Dx.V(reader)[9])(reader, FirstAudio, 0, &stream, &flags, &at, &sample) < 0) return false;
        try
        {
            time = at / 1e7;
            if (sample != 0) ((delegate* unmanaged<nint, uint, nint, int>)Dx.V(writer)[6])(writer, to, sample);
            return (flags & 3) == 0;
        }
        finally { Dx.Release(ref sample); }
    }
}
