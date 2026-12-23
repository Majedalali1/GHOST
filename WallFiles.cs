using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameHUD;

/// <summary>What can be a wallpaper, and how to open it.</summary>
public static unsafe class WallFiles
{
    public static readonly string[] Videos = { ".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".asf", ".ts", ".m2ts", ".mts", ".mpg", ".mpeg", ".3gp", ".3g2" };
    public static readonly string[] Pictures = { ".jpg", ".jpeg", ".png", ".bmp", ".webp", ".heic", ".heif", ".avif", ".tif", ".tiff", ".jxr" };

    static string Ext(string file) => Path.GetExtension(file).ToLowerInvariant();
    public static bool IsVideo(string file) => Videos.Contains(Ext(file));
    public static bool IsGif(string file) => Ext(file) == ".gif";
    public static bool Known(string file) => IsVideo(file) || IsGif(file) || Pictures.Contains(Ext(file));

    public static IFrames Open(string file, VideoGpu gpu, int w, int h, WallLook look)
    {
        if (file.StartsWith(Scenes.Prefix) && Scenes.Find(file[Scenes.Prefix.Length..]) is { } scene) return new SceneFrames(scene, gpu, w, h, 60, false);
        if (LiveArt.Read(file) is { } art) return new SceneFrames(LiveArt.Scene, gpu, w, h, 60, false, art: art);
        if (!File.Exists(file)) throw new VideoException("open", unchecked((int)0x80070002));
        return IsVideo(file) ? new VideoFile(file, gpu, w, h, look) : new PictureFile(file, gpu, w, h, look);
    }

    /// <summary>What's in the file, with a small picture of it saved as a JPEG.</summary>
    public static VideoInfo Probe(string file, string thumb, long luid, int w = 0, int h = 0)
    {
        if (!File.Exists(file)) throw new VideoException("open", unchecked((int)0x80070002));
        VideoInfo info = IsVideo(file) ? VideoFile.Read(file) : PictureFile.Read(file);
        if (info.Width < 1 || info.Height < 1) throw new VideoException("video", unchecked((int)0xC00D36C4));
        if (thumb == "") return info;
        if (w < 16 || h < 16) (w, h) = (480, 270);
        using var gpu = new VideoGpu(luid);
        using var src = Open(file, gpu, w, h, default);
        if (info.Seconds > 3) src.Seek(info.Seconds * 0.25); // the start is often black
        if (!src.Read(out _)) { src.Seek(0); if (!src.Read(out _)) throw new VideoException("video", unchecked((int)0xC00D36D5)); }
        Save(gpu, src, w, h, thumb);
        return info;
    }

    /// <summary>The frame just read, as a file (JPEG, or PNG by its name).</summary>
    public static void Save(VideoGpu gpu, IFrames src, int w, int h, string to)
    {
        var pixels = Grab(gpu, src, w, h);
        Write(pixels, w, h, to);
    }

    public static byte[] Grab(VideoGpu gpu, IFrames src, int w, int h)
    {
        nint a = Dx.Texture(gpu.Device, w, h, 87, 0x28), read = Dx.Texture(gpu.Device, w, h, 87, 0, 3, 0x20000);
        try
        {
            src.Paint(a);
            Dx.Copy(gpu.Context, read, a);
            var m = Dx.Map(gpu.Context, read, 1);
            var bytes = new byte[w * h * 4];
            fixed (byte* to = bytes) for (int y = 0; y < h; y++) Buffer.MemoryCopy(m.Data + (long)y * m.Row, to + y * w * 4, w * 4, w * 4);
            Dx.Unmap(gpu.Context, read);
            return bytes;
        }
        finally { Dx.Release(ref a); Dx.Release(ref read); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // the imaging part of .NET loads only when it's needed
    static void Write(byte[] pixels, int w, int h, string to)
    {
        var pic = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, w * 4);
        BitmapEncoder e = to.EndsWith(".png") ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 85 };
        e.Frames.Add(BitmapFrame.Create(pic));
        using var f = File.Create(to);
        e.Save(f);
    }
}

/// <summary>A picture, or a GIF with all its frames.</summary>
sealed unsafe class PictureFile : IFrames
{
    readonly VideoGpu _g;
    readonly Scaler _first;
    Scaler _scaler;
    readonly int _w, _h, _outW, _outH;
    nint _upload;
    readonly BitmapDecoder _pic;
    readonly double[] _starts;     // of every frame, and the end
    byte[] _canvas, _before;
    int _next, _drawn = -1;

    public double Fps { get; }
    public bool Hardware => true;

    static BitmapDecoder Decoder(string file)
    {
        try
        {
            // Read whole: the file isn't held open, so it can be renamed or deleted.
            var data = new MemoryStream(File.ReadAllBytes(file));
            return BitmapDecoder.Create(data, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or System.Runtime.InteropServices.COMException) { throw new VideoException("picture", unchecked((int)0xC00D36C4)); }
    }

    static (int W, int H) SizeOf(BitmapDecoder d) =>
        d is GifBitmapDecoder && d.Metadata is BitmapMetadata m && Num(m, "/logscrdesc/Width") is > 0 and var w && Num(m, "/logscrdesc/Height") is > 0 and var h ? (w, h) : (d.Frames[0].PixelWidth, d.Frames[0].PixelHeight);

    static int Num(BitmapMetadata? m, string query) { try { return m?.GetQuery(query) is { } v ? Convert.ToInt32(v) : 0; } catch (Exception) { return 0; } }

    static double[] Starts(BitmapDecoder d)
    {
        var at = new double[d.Frames.Count + 1];
        for (int i = 0; i < d.Frames.Count; i++)
        {
            int delay = Num(d.Frames[i].Metadata as BitmapMetadata, "/grctlext/Delay"); // hundredths
            at[i + 1] = at[i] + (delay < 2 ? 0.1 : delay / 100.0); // what browsers do with "no delay"
        }
        return at;
    }

    /// <summary>The whole picture as BGRA.</summary>
    public static (byte[] Data, int W, int H) Pixels(string file)
    {
        BitmapSource f = Decoder(file).Frames[0];
        if (Math.Max(f.PixelWidth, f.PixelHeight) > 8192) { double k = 8192.0 / Math.Max(f.PixelWidth, f.PixelHeight); f = new TransformedBitmap(f, new System.Windows.Media.ScaleTransform(k, k)); }
        if (f.Format != System.Windows.Media.PixelFormats.Bgr32) f = new FormatConvertedBitmap(f, System.Windows.Media.PixelFormats.Bgr32, null, 0);
        var data = new byte[f.PixelWidth * 4 * f.PixelHeight];
        f.CopyPixels(data, f.PixelWidth * 4, 0);
        return (data, f.PixelWidth, f.PixelHeight);
    }

    public static VideoInfo Read(string file)
    {
        var d = Decoder(file);
        var (w, h) = SizeOf(d);
        bool moves = d is GifBitmapDecoder && d.Frames.Count > 1;
        double seconds = moves ? Starts(d)[^1] : 0;
        return new(w, h, moves ? Math.Round(d.Frames.Count / seconds, 2) : 0, seconds, moves ? "GIF" : Path.GetExtension(file).TrimStart('.').ToUpperInvariant(), false, false);
    }

    public PictureFile(string file, VideoGpu g, int outW, int outH, WallLook look)
    {
        _g = g;
        _pic = Decoder(file);
        (_w, _h) = SizeOf(_pic);
        (_outW, _outH) = (outW, outH);
        bool moves = _pic is GifBitmapDecoder && _pic.Frames.Count > 1;
        _starts = moves ? Starts(_pic) : new double[] { 0, 0 };
        Fps = moves ? _pic.Frames.Count / _starts[^1] : 0;
        if (_w > 16384 || _h > 16384) throw new InvalidOperationException(Tr("الصورة أكبر من يلي بيقدر عليه كرت الشاشة."));
        _canvas = new byte[_w * _h * 4];
        _before = moves ? new byte[_canvas.Length] : _canvas;
        _upload = Dx.Texture(g.Device, _w, _h, 87, 0x20);
        try { _scaler = _first = new Scaler(g, _w, _h, (0, 0, _w, _h), outW, outH, look, 0, false); } catch { Dx.Release(ref _upload); throw; }
    }

    public void Look(WallLook look) { var s = new Scaler(_g, _w, _h, (0, 0, _w, _h), _outW, _outH, look, 0, false); _scaler.Dispose(); _scaler = s; }

    public bool Read(out double time)
    {
        time = _starts[Math.Min(_next, _starts.Length - 1)];
        if (_next >= _starts.Length - 1) return false;
        Draw(_next++);
        return true;
    }

    public void Seek(double seconds)
    {
        int i = 0;
        if (Fps > 0) while (i < _starts.Length - 2 && _starts[i + 1] <= seconds) i++;
        _next = i;
    }

    void Draw(int i)
    {
        if (i == _drawn) return;
        if (Fps <= 0) Blend(_pic.Frames[0], 0, 0, false);
        else
        {
            if (i < _drawn) _drawn = -1;
            for (int k = _drawn + 1; k <= i; k++) Compose(k); // every frame builds on the ones before it
        }
        _drawn = i;
        fixed (byte* p = _canvas) ((delegate* unmanaged<nint, nint, uint, void*, void*, uint, uint, void>)Dx.V(_g.Context)[48])(_g.Context, _upload, 0, null, p, (uint)_w * 4, 0);
    }

    (int X, int Y, int W, int H, int Dispose) _last;

    void Compose(int k)
    {
        if (k == 0) Array.Clear(_canvas);
        else if (_last.Dispose == 2) for (int y = _last.Y; y < Math.Min(_h, _last.Y + _last.H); y++) Array.Clear(_canvas, (y * _w + _last.X) * 4, Math.Min(_last.W, _w - _last.X) * 4);
        else if (_last.Dispose == 3) Buffer.BlockCopy(_before, 0, _canvas, 0, _canvas.Length);
        var f = _pic.Frames[k];
        var m = f.Metadata as BitmapMetadata;
        _last = (Math.Clamp(Num(m, "/imgdesc/Left"), 0, _w - 1), Math.Clamp(Num(m, "/imgdesc/Top"), 0, _h - 1), f.PixelWidth, f.PixelHeight, Num(m, "/grctlext/Disposal"));
        if (_last.Dispose == 3) Buffer.BlockCopy(_canvas, 0, _before, 0, _canvas.Length);
        Blend(f, _last.X, _last.Y, true);
    }

    void Blend(BitmapSource f, int x, int y, bool keep)
    {
        if (f.Format != PixelFormats.Bgra32) f = new FormatConvertedBitmap(f, PixelFormats.Bgra32, null, 0);
        int w = Math.Min(f.PixelWidth, _w - x), h = Math.Min(f.PixelHeight, _h - y);
        if (!keep) { f.CopyPixels(new Int32Rect(0, 0, w, h), _canvas, _w * 4, 0); return; }
        var part = new int[w * h];
        f.CopyPixels(new Int32Rect(0, 0, w, h), part, w * 4, 0);
        fixed (byte* to = _canvas) for (int r = 0; r < h; r++) { int* line = (int*)to + (y + r) * _w + x; for (int c = 0; c < w; c++) { int v = part[r * w + c]; if ((uint)v >> 24 >= 128) line[c] = v; } }
    }

    public void Paint(nint target) => _scaler.Run(_upload, 0, target);

    public void Dispose() { _scaler.Dispose(); Dx.Release(ref _upload); }
}
