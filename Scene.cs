using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GameHUD;

/// <summary>A wallpaper of the HUD's own: a drawing program (Scenes\id.hlsl) that repeats after so many seconds. Bits: how much detail its video needs, 1 = normal.</summary>
public sealed record Scene(string Id, string Name, string Kind, double Seconds, double Bits = 1);

public static class Scenes
{
    public static readonly (string Id, string Name)[] Kinds = { ("game", Tr("غيمنغ")), ("worlds", Tr("عوالم ألعاب")), ("nature", Tr("طبيعة")), ("rain", Tr("مطر")) };

    // The names become file names, so they stay as they are and are shown through Shown.
    // texts: طريق النيون | خلايا RGB | كوكب وسديم | مدينة فوق الغيوم | الشجرة الذهبية | سيّاف القمر | غروب الغرب | آخر نار | شفق القطب | جبال الصبح | غابة الحباحب | غروب البحر | مطر عالشباك | شارع تحت المطر | عاصفة رعدية
    public static readonly Scene[] All =
    {
        new("synth", "طريق النيون", "game", 12),
        new("hex", "خلايا RGB", "game", 12),
        new("space", "كوكب وسديم", "game", 20),
        new("skycity", "مدينة فوق الغيوم", "worlds", 20, 1.5),
        new("goldtree", "الشجرة الذهبية", "worlds", 16, 1.3),
        new("moonblade", "سيّاف القمر", "worlds", 16, 1.2),
        new("west", "غروب الغرب", "worlds", 16, 1.2),
        new("lastfire", "آخر نار", "worlds", 16, 1.3),
        new("aurora", "شفق القطب", "nature", 16),
        new("peaks", "جبال الصبح", "nature", 20),
        new("forest", "غابة الحباحب", "nature", 16),
        new("ocean", "غروب البحر", "nature", 16, 1.5),
        new("window", "مطر عالشباك", "rain", 16),
        new("street", "شارع تحت المطر", "rain", 12, 1.8),
        new("storm", "عاصفة رعدية", "rain", 16, 1.5),
    };

    /// <summary>Sizes and speeds on offer. The width follows the screen's shape.</summary>
    public static readonly int[] Heights = { 720, 1080, 1440, 2160 };
    public static readonly int[] Speeds = { 60, 120, 180, 240 };

    public const string Prefix = "scene:";
    /// <summary>A wallpaper's name in the program's language: only our own scenes' names change, a file of the user's is called what they called it.</summary>
    public static string Shown(string name) => All.FirstOrDefault(s => name == s.Name || name.StartsWith(s.Name + " (")) is { } s ? Tr(s.Name) + name[s.Name.Length..] : name;
    public static Scene? Find(string? id) => All.FirstOrDefault(s => s.Id == id);

    /// <summary>Bits per second for its video: what it takes to look like the drawing. Twice the frames don't need twice the bits, they differ less.</summary>
    public static double Rate(Scene s, int w, int h, double fps) => Math.Clamp(w * (double)h * 6.5 * Math.Pow(fps / 60, 0.45) * s.Bits, 4e6, 180e6);
    public static double Size(Scene s, int w, int h, double fps) => Rate(s, w, h, fps) * s.Seconds / 8;

    public static string Source(string name)
    {
        if (Environment.GetEnvironmentVariable("GAMEHUD_SCENES") is { Length: > 0 } dir) return File.ReadAllText(Path.Combine(dir, name + ".hlsl")); // while drawing them
        using var s = typeof(Scenes).Assembly.GetManifestResourceStream("scene/" + name + ".hlsl") ?? throw new FileNotFoundException(name);
        return new StreamReader(s).ReadToEnd();
    }
}

/// <summary>A still picture to be brought to life. Mask: what moves (see live.hlsl), "" = found out from the picture. Fx: how much of everything, in the order of live.hlsl.</summary>
public sealed record LiveArt(string Picture, string Mask, float[] Fx)
{
    public const string Prefix = "live:"; // live:picture|mask|numbers
    public static readonly Scene Scene = new("live", "", "", 16, 1.4);

    /// <summary>What can be made to move, for someone who only has a picture. The numbers go up to the strongest setting.</summary>
    public static readonly (string Id, string Name)[] Effects =
    {
        ("camera", Tr("حركة كاميرا")), ("sky", Tr("الغيوم تمشي")), ("sway", Tr("الشجر والعشب")), ("fire", Tr("النار تتحرك")), ("fog", Tr("ضباب")), ("rays", Tr("أشعة ضوء")), ("rain", Tr("مطر")), ("embers", Tr("شرار")), ("leaves", Tr("ورق ذهبي")), ("ash", Tr("رماد أو ثلج")), ("dust", Tr("غبار بالضوء")), ("birds", Tr("طيور")), ("stars", Tr("نجوم تلمع")),
    };
    public static readonly string[] Usual = { "camera", "sky", "sway", "fire", "fog", "rays" };

    /// <summary>strength: 0.6 calm, 1 normal, 1.6 strong.</summary>
    public static LiveArt Of(string picture, ICollection<string> on, double strength)
    {
        var f = new float[20];
        float k = (float)strength;
        void Set(int at, string id, float much, float most) { if (on.Contains(id)) f[at] = Math.Min(much * k, most); }
        Set(0, "sky", 0.15f, 0.26f); Set(1, "sky", 0.008f, 0.02f); Set(2, "sway", 1, 1.7f); Set(3, "camera", 0.9f, 1.5f);
        Set(4, "fog", 0.30f, 0.55f); Set(5, "embers", 0.75f, 1); Set(6, "ash", 0.45f, 0.95f); Set(7, "rain", 0.60f, 1);
        Set(8, "leaves", 0.36f, 0.8f); Set(9, "dust", 0.6f, 1); f[10] = f[11] = -1; // the light: found out from the picture
        Set(12, "fire", 0.9f, 1.2f); Set(14, "rays", 0.8f, 1.3f); Set(15, "birds", 0.8f, 1); Set(16, "stars", 0.9f, 1.4f); f[17] = -0.14f; Set(18, "fire", 0.6f, 1);
        return new(picture, "", f);
    }
    public override string ToString() => $"{Prefix}{Picture}|{Mask}|{string.Join(',', Fx.Select(f => f.ToString(System.Globalization.CultureInfo.InvariantCulture)))}";
    public static LiveArt? Read(string text)
    {
        if (!text.StartsWith(Prefix)) return null;
        var p = text[Prefix.Length..].Split('|');
        return p.Length != 3 ? null : new(p[0], p[1], p[2].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray());
    }
}

/// <summary>Draws a scene frame by frame on the card, with glow, in high dynamic range. Too much for playing live on every card: it's made into a video once.</summary>
public sealed unsafe class SceneFrames : IFrames
{
    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)] static extern int D3DCompile(byte[] source, nint size, string? name, nint defines, nint include, string entry, string target, uint flags, uint flags2, out nint code, out nint errors);

    [StructLayout(LayoutKind.Sequential)] struct Numbers { public float W, H, TexelX, TexelY, Phase, Seconds, Frame, Samples, Gain, Wide, PicWide, Lod; public fixed float Fx[20]; }
    [StructLayout(LayoutKind.Sequential)] struct BufferDesc { public uint Bytes, Usage, Bind, Cpu, Misc, Stride; }
    [StructLayout(LayoutKind.Sequential)] struct SamplerDesc { public int Filter, U, V, W; public float Bias; public uint Aniso; public int Compare; public float B0, B1, B2, B3, Min, Max; }
    [StructLayout(LayoutKind.Sequential)] struct VolumeDesc { public uint Width, Height, Depth, Mips, Format, Usage, Bind, Cpu, Misc; }
    [StructLayout(LayoutKind.Sequential)] struct Port { public float X, Y, W, H, Near, Far; }

    /// <summary>A picture that can be drawn on and read from.</summary>
    sealed class Layer { public nint Tex, On, From; public int W, H; }

    readonly VideoGpu _g;
    readonly Scene _s;
    readonly int _w, _h, _count, _samples;
    readonly float[] _fx = new float[20];
    readonly float _picWide, _lod;
    nint _picTex, _pic, _maskTex, _mask;
    readonly List<Layer> _down = new(), _up = new(), _early = new();
    Layer _full = new(), _out = new();
    nint _vs, _before, _draw, _shrink, _grow, _finish, _numbers, _sampler, _round;
    readonly int _strips = 1;
    readonly List<(nint Tex, nint From)> _baked = new();
    Scaler? _scaler;
    int _next, _now;

    public double Fps { get; }
    public bool Hardware => true;
    public int Count => _count;

    public SceneFrames(Scene s, VideoGpu g, int w, int h, double fps, bool video, int samples = 0, LiveArt? art = null)
    {
        (_s, _g, _w, _h, Fps, _samples) = (s, g, w, h, fps, samples > 0 ? samples : h >= 2000 ? 2 : 4); // small pixels need fewer looks
        _count = Math.Max(1, (int)Math.Round(s.Seconds * fps));
        try
        {
            byte[] code = Encoding.UTF8.GetBytes(Scenes.Source("common") + "\n#line 1 \"" + s.Id + "\"\n" + Scenes.Source(s.Id) + "\n#line 1 \"post\"\n" + Scenes.Source("post"));
            string text = Scenes.Source(s.Id);
            _key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(code));
            var bakes = System.Text.RegularExpressions.Regex.Matches(text, @"^// BAKE (\w+) (\d+) (\d+) (\d+) (\d+)", System.Text.RegularExpressions.RegexOptions.Multiline);
            _quick = bakes.Count > 0;
            foreach (System.Text.RegularExpressions.Match m in bakes) { string name = m.Groups[1].Value; Task.Run(() => { try { Code(code, _key, s.Id, name, "cs_5_0"); } catch { } }); } // an error shows when it's needed
            _vs = Shader(code, "cover", "vs_5_0", 12);
            _draw = Shader(code, "draw", "ps_5_0", 15);
            if (System.Text.RegularExpressions.Regex.Match(Scenes.Source(s.Id), @"#define PRE (\d)") is { Success: true } pre)
            {
                _before = Shader(code, "before", "ps_5_0", 15);
                for (int i = 0; i < int.Parse(pre.Groups[1].Value); i++) _early.Add(Make((int)Math.Round(540.0 * w / h), 540, 10));
            }
            _shrink = Shader(code, "shrink", "ps_5_0", 15);
            _grow = Shader(code, "grow", "ps_5_0", 15);
            _finish = Shader(code, "finish", "ps_5_0", 15);
            int Said(string what, int none) => System.Text.RegularExpressions.Regex.Match(text, $@"#define {what} (\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value) : none;
            if (samples <= 0) _samples = Said(h >= 2000 ? "LOOKS4K" : "LOOKS", _samples);
            _strips = Said("STRIPS", 1);
            if (art != null)
            {
                art.Fx.AsSpan(0, Math.Min(20, art.Fx.Length)).CopyTo(_fx);
                var (pixels, pw, ph) = PictureFile.Pixels(art.Picture);
                (_picTex, _pic) = Load(pixels, pw, ph);
                byte[] mask; int mw, mh;
                if (art.Mask != "") (mask, mw, mh) = PictureFile.Pixels(art.Mask);
                else { (mask, mw, mh, float lx, float ly) = LiveMask.Find(pixels, pw, ph); if (_fx[10] < 0) (_fx[10], _fx[11]) = (lx, ly); }
                (_maskTex, _mask) = Load(mask, mw, mh);
                _picWide = (float)pw / ph;
                _lod = Math.Max(0, (float)Math.Log2(Math.Min((double)pw / w, (double)ph / h)) - 0.35f); // a smaller copy when the picture has more than the screen
            }
            void** d = Dx.V(g.Device);
            var b = new BufferDesc { Bytes = (uint)sizeof(Numbers), Bind = 4 };
            nint p;
            Dx.Ok(((delegate* unmanaged<nint, BufferDesc*, void*, nint*, int>)d[3])(g.Device, &b, null, &p), "buffer");
            _numbers = p;
            var sm = new SamplerDesc { Filter = 0x15, U = 3, V = 3, W = 3, Compare = 1, Max = float.MaxValue }; // linear, edges held
            Dx.Ok(((delegate* unmanaged<nint, SamplerDesc*, nint*, int>)d[23])(g.Device, &sm, &p), "sampler");
            _sampler = p;
            sm.U = sm.V = sm.W = 1; // the same, going on from the other side
            Dx.Ok(((delegate* unmanaged<nint, SamplerDesc*, nint*, int>)d[23])(g.Device, &sm, &p), "sampler");
            _round = p;
            foreach (System.Text.RegularExpressions.Match m in bakes)
                Bake(code, m.Groups[1].Value, uint.Parse(m.Groups[2].Value), uint.Parse(m.Groups[3].Value), uint.Parse(m.Groups[4].Value), uint.Parse(m.Groups[5].Value));
            _full = Make(w, h, 10);
            _out = Make(w, h, 87);
            // The glow is worked out at the same sizes whatever the resolution, so it's as wide in 720p as in 4K.
            for (int gh = 540; gh > 12; gh /= 2) _down.Add(Make(Math.Max(1, (int)Math.Round(gh * (double)w / h)), gh, 10));
            for (int i = 0; i < _down.Count - 1; i++) _up.Add(Make(_down[i].W, _down[i].H, 10));
            _scaler = new Scaler(g, w, h, (0, 0, w, h), w, h, new(WallFit.Stretch), 0, false, video);
        }
        catch { Dispose(); throw; }
    }

    /// <summary>The card's own code for each part. A big scene takes a while to translate: its parts are done side by side, and kept for the next video of it.</summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Source, string Entry), Lazy<byte[]>> Ready = new();
    static byte[] Code(byte[] source, string key, string name, string entry, string target, bool quick = false) => Ready.GetOrAdd((key, entry), _ => new(() =>
    {
        int hr = D3DCompile(source, source.Length, name, 0, 0, entry, target, quick ? 1u << 2 : 1u << 15, 0, out nint code, out nint errors);
        try
        {
            if (hr < 0) throw new InvalidOperationException(errors != 0 ? Marshal.PtrToStringAnsi(((delegate* unmanaged<nint, nint>)Dx.V(errors)[3])(errors)) : $"shader 0x{hr:X8}");
            return new ReadOnlySpan<byte>((void*)((delegate* unmanaged<nint, nint>)Dx.V(code)[3])(code), (int)((delegate* unmanaged<nint, nint>)Dx.V(code)[4])(code)).ToArray();
        }
        finally { Dx.Release(ref code); Dx.Release(ref errors); }
    })).Value;

    string _key = "";
    bool _quick; // a big scene (one that bakes) takes a minute and a half to translate at its best, 7 seconds like this
    nint Shader(byte[] source, string entry, string target, int make)
    {
        byte[] code = Code(source, _key, _s.Id, entry, target, _quick);
        nint r;
        fixed (byte* c = code) Dx.Ok(((delegate* unmanaged<nint, byte*, nint, nint, nint*, int>)Dx.V(_g.Device)[make])(_g.Device, c, code.Length, 0, &r), "shader");
        return r;
    }

    Layer Make(int w, int h, uint format)
    {
        var l = new Layer { W = w, H = h, Tex = Dx.Texture(_g.Device, w, h, format, 0x28) };
        nint v;
        Dx.Ok(((delegate* unmanaged<nint, nint, void*, nint*, int>)Dx.V(_g.Device)[9])(_g.Device, l.Tex, null, &v), "layer");
        l.On = v;
        Dx.Ok(((delegate* unmanaged<nint, nint, void*, nint*, int>)Dx.V(_g.Device)[7])(_g.Device, l.Tex, null, &v), "layer");
        l.From = v;
        return l;
    }

    /// <summary>A picture from memory (BGRA), with all its smaller copies.</summary>
    (nint Tex, nint From) Load(byte[] pixels, int w, int h)
    {
        nint t = Dx.Texture(_g.Device, w, h, 87, 0x28, mips: 0, misc: 1), v = 0;
        try
        {
            fixed (byte* p = pixels) ((delegate* unmanaged<nint, nint, uint, void*, void*, uint, uint, void>)Dx.V(_g.Context)[48])(_g.Context, t, 0, null, p, (uint)w * 4, 0);
            Dx.Ok(((delegate* unmanaged<nint, nint, void*, nint*, int>)Dx.V(_g.Device)[7])(_g.Device, t, null, &v), "picture");
            ((delegate* unmanaged<nint, nint, void>)Dx.V(_g.Context)[54])(_g.Context, v);
            return (t, v);
        }
        catch { Dx.Release(ref t); throw; }
    }

    /// <summary>
    /// Something a scene works out once and then reads for every frame: clouds' noise, a mountain. In the scene: "// BAKE name width height depth format",
    /// and a compute shader of that name, which can read the ones before it. The first one is t4.
    /// </summary>
    void Bake(byte[] code, string name, uint w, uint h, uint deep, uint format)
    {
        nint shader = Shader(code, name, "cs_5_0", 18), tex = 0, to = 0, from = 0, v;
        try
        {
            void** d = Dx.V(_g.Device);
            if (deep > 1)
            {
                var v3 = new VolumeDesc { Width = w, Height = h, Depth = deep, Format = format, Bind = 0xA8, Misc = 1 };
                Dx.Ok(((delegate* unmanaged<nint, VolumeDesc*, void*, nint*, int>)d[6])(_g.Device, &v3, null, &v), "volume");
                tex = v;
            }
            else tex = Dx.Texture(_g.Device, (int)w, (int)h, format, 0xA8, mips: 0, misc: 1);
            Dx.Ok(((delegate* unmanaged<nint, nint, void*, nint*, int>)d[8])(_g.Device, tex, null, &v), "volume");
            to = v;
            Dx.Ok(((delegate* unmanaged<nint, nint, void*, nint*, int>)d[7])(_g.Device, tex, null, &v), "volume");
            from = v;
            nint c = _g.Context, nums = _numbers;
            void** x = Dx.V(c);
            ((delegate* unmanaged<nint, nint, nint, uint, void>)x[69])(c, shader, 0, 0);
            ((delegate* unmanaged<nint, uint, uint, nint*, void>)x[71])(c, 0, 1, &nums);
            nint* s = stackalloc nint[2] { _sampler, _round };
            ((delegate* unmanaged<nint, uint, uint, nint*, void>)x[70])(c, 0, 2, s);
            for (int i = 0; i < _baked.Count; i++) { v = _baked[i].From; ((delegate* unmanaged<nint, uint, uint, nint*, void>)x[67])(c, (uint)(4 + i), 1, &v); }
            v = to;
            ((delegate* unmanaged<nint, uint, uint, nint*, uint*, void>)x[68])(c, 0, 1, &v, null);
            // In pieces, for the same reason as the strips below.
            int parts = deep > 1 ? 1 : 16;
            for (int i = 0; i < parts; i++)
            {
                var n = new Numbers { W = w, H = h, Gain = i * h / parts, Seconds = (float)_s.Seconds, Wide = (float)_w / _h };
                ((delegate* unmanaged<nint, nint, uint, void*, void*, uint, uint, void>)x[48])(c, _numbers, 0, null, &n, 0, 0);
                ((delegate* unmanaged<nint, uint, uint, uint, void>)x[41])(c, (w + 7) / 8, (uint)((h / parts + 7) / 8), deep > 1 ? (deep + 7) / 8 : 1);
                ((delegate* unmanaged<nint, void>)x[111])(c);
            }
            v = 0;
            ((delegate* unmanaged<nint, uint, uint, nint*, uint*, void>)x[68])(c, 0, 1, &v, null);
            for (int i = 0; i < _baked.Count; i++) ((delegate* unmanaged<nint, uint, uint, nint*, void>)x[67])(c, (uint)(4 + i), 1, &v);
            ((delegate* unmanaged<nint, nint, void>)x[54])(c, from);
            _baked.Add((tex, from));
            tex = from = 0;
        }
        finally { Dx.Release(ref shader); Dx.Release(ref to); Dx.Release(ref from); Dx.Release(ref tex); }
    }

    static void Free(Layer l) { Dx.Release(ref l.On); Dx.Release(ref l.From); Dx.Release(ref l.Tex); }

    /// <summary>One step: from up to two pictures onto another. In strips: a slow card must never be busy for seconds on end, Windows would reset it.</summary>
    void Step(nint shader, Layer to, Layer? a, Layer? b, float gain, int strips = 1)
    {
        nint c = _g.Context;
        void** x = Dx.V(c);
        var n = new Numbers { W = to.W, H = to.H, TexelX = a == null ? 0 : 1f / a.W, TexelY = a == null ? 0 : 1f / a.H, Phase = (float)((double)_now / _count), Seconds = (float)_s.Seconds, Frame = 1f / _count, Samples = _samples, Gain = gain, Wide = (float)_w / _h, PicWide = _picWide, Lod = _lod };
        for (int i = 0; i < 20; i++) n.Fx[i] = _fx[i];
        ((delegate* unmanaged<nint, nint, uint, void*, void*, uint, uint, void>)x[48])(c, _numbers, 0, null, &n, 0, 0);
        nint* none = stackalloc nint[4] { 0, 0, 0, 0 };
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)x[8])(c, 0, 4, none);
        nint on = to.On, nums = _numbers, smp = _sampler;
        ((delegate* unmanaged<nint, uint, nint*, nint, void>)x[33])(c, 1, &on, 0);
        nint* from = stackalloc nint[4] { a?.From ?? 0, b?.From ?? 0, _pic, _mask };
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)x[8])(c, 0, 4, from);
        ((delegate* unmanaged<nint, nint, void>)x[17])(c, 0);
        ((delegate* unmanaged<nint, int, void>)x[24])(c, 4);
        ((delegate* unmanaged<nint, nint, nint, uint, void>)x[11])(c, _vs, 0, 0);
        ((delegate* unmanaged<nint, nint, nint, uint, void>)x[9])(c, shader, 0, 0);
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)x[16])(c, 0, 1, &nums);
        nint* both = stackalloc nint[2] { smp, _round };
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)x[10])(c, 0, 2, both);
        for (int i = 0; i < _baked.Count; i++) { nint v = _baked[i].From; ((delegate* unmanaged<nint, uint, uint, nint*, void>)x[8])(c, (uint)(4 + i), 1, &v); }
        for (int i = 0; i < strips; i++)
        {
            int top = to.H * i / strips, bottom = to.H * (i + 1) / strips;
            var v = new Port { Y = top, W = to.W, H = bottom - top, Far = 1 };
            ((delegate* unmanaged<nint, uint, Port*, void>)x[44])(c, 1, &v);
            ((delegate* unmanaged<nint, uint, uint, void>)x[13])(c, 3, 0);
            if (strips > 1) ((delegate* unmanaged<nint, void>)x[111])(c);
        }
        nint off = 0;
        ((delegate* unmanaged<nint, uint, nint*, nint, void>)x[33])(c, 1, &off, 0);
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)x[8])(c, 0, 4, none);
    }

    public bool Read(out double time)
    {
        time = Math.Min(_next, _count) / Fps;
        if (_next >= _count) return false;
        _now = _next++;
        return true;
    }

    public void Seek(double seconds) => _next = Math.Clamp((int)Math.Round(seconds * Fps), 0, _count - 1);
    public void Look(WallLook look) { }

    public void Paint(nint target)
    {
        for (int i = 0; i < _early.Count; i++) Step(_before, _early[i], null, null, i, 4);
        Step(_draw, _full, _early.ElementAtOrDefault(0), _early.ElementAtOrDefault(1), 0, Math.Max(1, _w * _h / 400_000) * _strips);
        Step(_shrink, _down[0], _full, null, 0);
        for (int i = 1; i < _down.Count; i++) Step(_shrink, _down[i], _down[i - 1], null, 1);
        for (int i = _up.Count - 1; i >= 0; i--) Step(_grow, _up[i], i == _up.Count - 1 ? _down[^1] : _up[i + 1], _down[i], 0);
        Step(_finish, _out, _full, _up[0], 0);
        _scaler!.Run(_out.Tex, 0, target);
    }

    public void Dispose()
    {
        _scaler?.Dispose();
        _scaler = null;
        foreach (var l in _down.Concat(_up).Concat(_early)) Free(l);
        _down.Clear(); _up.Clear(); _early.Clear();
        Free(_full); Free(_out);
        Dx.Release(ref _pic); Dx.Release(ref _picTex); Dx.Release(ref _mask); Dx.Release(ref _maskTex);
        Dx.Release(ref _vs); Dx.Release(ref _before); Dx.Release(ref _draw); Dx.Release(ref _shrink); Dx.Release(ref _grow); Dx.Release(ref _finish);
        foreach (var (tex, from) in _baked) { nint a = tex, b = from; Dx.Release(ref b); Dx.Release(ref a); }
        _baked.Clear();
        Dx.Release(ref _numbers); Dx.Release(ref _sampler); Dx.Release(ref _round);
    }
}
