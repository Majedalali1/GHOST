using System.Runtime.InteropServices;
using System.Text;

namespace GameHUD;

/// <summary>
/// Stability test for an overclock (what Kombustor/OCCT do): a Direct3D 11 compute shader keeps the
/// graphics card at full load, and every few seconds the results are read back and compared with the
/// first pass. A stable card gives the same numbers every time; an unstable overclock gives wrong
/// numbers (or makes the driver reset) long before a game crashes. Optional CPU load on every core.
/// </summary>
public sealed class StressTest : IDisposable
{
    public volatile bool Running;
    public volatile string Status = "";
    public long Passes, Errors, CpuLoops;
    public string? Failure;
    public DateTime Started;
    public TimeSpan Duration;
    public bool WithCpu, WithGpu = true, Heavy;
    public string? AdapterName;

    Thread? _gpu;
    readonly List<Thread> _cpu = new();
    volatile bool _stop;

    public TimeSpan Elapsed => Running || Started != default ? DateTime.Now - Started : TimeSpan.Zero;

    public void Start(TimeSpan duration, bool gpu, bool cpu, bool heavy = false)
    {
        Heavy = heavy;
        if (Running) return;
        _stop = false;
        Passes = Errors = CpuLoops = 0;
        Failure = null;
        Duration = duration;
        WithGpu = gpu; WithCpu = cpu;
        Started = DateTime.Now;
        Running = true;
        Status = Tr("عم يبلّش…");
        if (gpu)
        {
            _gpu = new Thread(GpuLoop) { IsBackground = true, Name = "StressGPU", Priority = ThreadPriority.AboveNormal };
            _gpu.Start();
        }
        if (cpu)
            for (int i = 0; i < Environment.ProcessorCount; i++)
            {
                var t = new Thread(CpuLoop) { IsBackground = true, Name = "StressCPU", Priority = ThreadPriority.BelowNormal };
                _cpu.Add(t);
                t.Start();
            }
        new Thread(() =>
        {
            while (!_stop && DateTime.Now - Started < duration && Failure == null) Thread.Sleep(250);
            Stop();
        }) { IsBackground = true }.Start();
    }

    public void Stop()
    {
        _stop = true;
        _gpu?.Join(3000);
        foreach (var t in _cpu) t.Join(1000);
        _cpu.Clear();
        _gpu = null;
        if (Running)
        {
            Running = false;
            Status = Failure != null ? "✗ " + Failure
                : Errors > 0 ? Tf($"✗ طلعت {Errors} أخطاء حسابية: الأوفركلوك مو ثابت. نزّل التردد شوي وجرّب مرة تانية.")
                : WithGpu && Passes == 0 ? Tr("ما لحق يخلص ولا جولة.")
                : Tf($"✓ ما في ولا غلط خلال {Fmt(DateTime.Now - Started)}") + (WithGpu ? Tf($" ({Passes:N0} جولة فحص)") : "");
        }
    }

    public static string Fmt(TimeSpan t) => t.TotalMinutes >= 1 ? Tf($"{(int)t.TotalMinutes} د {t.Seconds} ث") : Tf($"{t.Seconds} ث");

    // ---------- CPU ----------

    void CpuLoop()
    {
        double a = 1.0001, b = 0.9999, c = 0.5;
        var arr = new double[1 << 15];
        while (!_stop)
        {
            for (int i = 0; i < arr.Length; i++)
            {
                a = Math.FusedMultiplyAdd(a, b, c); b = Math.FusedMultiplyAdd(b, c, a) * 0.5; c = Math.Sqrt(Math.Abs(a - b)) + 0.25;
                arr[i] = a + b + c;
            }
            Interlocked.Increment(ref CpuLoops);
            if (double.IsNaN(arr[7])) a = 1.0001; // keep the JIT from dropping the work
        }
    }

    // ---------- GPU (raw D3D11 through COM vtables, so no extra libraries) ----------

    const string Hlsl = @"
RWStructuredBuffer<float> o : register(u0);
[numthreads(256,1,1)]
void main(uint3 id : SV_DispatchThreadID)
{
    float a = id.x * 0.000013f + 0.1f, b = 1.0001f, c = 0.9999f;
    [loop] for (int i = 0; i < 2048; i++)
    {
        a = mad(a, b, c); b = mad(b, c, a) * 0.5f; c = sin(a) + c * 0.999f;
        a = frac(a) + 0.5f; b = frac(b) + 0.25f;
    }
    o[id.x] = a + b + c;
}";

    /// <summary>
    /// Heavy: the same checked arithmetic, plus every thread reading and writing scattered spots of a 512 MB
    /// buffer, so the video memory and its controller work too: closer to a demanding game's power draw and heat.
    /// The checked output only depends on the arithmetic, so it must still match exactly.
    /// </summary>
    const string HlslHeavy = @"
RWStructuredBuffer<float> o : register(u0);
RWStructuredBuffer<float4> big : register(u1);
[numthreads(256,1,1)]
void main(uint3 id : SV_DispatchThreadID)
{
    float a = id.x * 0.000013f + 0.1f, b = 1.0001f, c = 0.9999f;
    uint n = BIGN;
    uint idx = id.x % n; // neighbours touch neighbouring memory: full-speed streaming, not waiting on scattered reads
    float4 acc = 0;
    [loop] for (int i = 0; i < 1024; i++)
    {
        a = mad(a, b, c); b = mad(b, c, a) * 0.5f; c = sin(a) + c * 0.999f;
        a = frac(a) + 0.5f; b = frac(b) + 0.25f;
        if ((i & 3) == 0)
        {
            float4 v = big[idx];
            acc += v;
            big[idx] = v * 0.999f + 0.001f;
            idx = (idx + 1048576u) % n;
        }
    }
    o[id.x] = a + b + c;
    if (acc.x == 12345.678f) o[0] = acc.y; // keeps the memory work from being optimised away; never true
}";

    const int Elements = 1 << 20;
    const int BigCount = 32 << 20; // float4s = 512 MB

    void GpuLoop()
    {
        IntPtr dev = 0, ctx = 0, buf = 0, stage = 0, uav = 0, cs = 0, query = 0, query2 = 0, code = 0, err = 0, big = 0, bigUav = 0;
        try
        {
            Status = Tr("عم يجهّز الكرت…");
            IntPtr adapter = FindDiscreteAdapter(out AdapterName);
            int hr = D3D11CreateDevice(adapter, adapter != 0 ? 0 : 1, 0, 0, 0, 0, 7, out dev, out _, out ctx);
            if (adapter != 0) Marshal.Release(adapter);
            if (hr < 0) { Failure = Tf($"ما قدر يفتح Direct3D (0x{hr:X8})"); return; }

            var src = Encoding.ASCII.GetBytes(Heavy ? HlslHeavy.Replace("BIGN", BigCount + "u") : Hlsl);
            hr = D3DCompile(src, src.Length, "stress", 0, 0, "main", "cs_5_0", 1 << 15 /* O3 */, 0, out code, out err);
            if (hr < 0) { Failure = Tr("ما قدر يجهّز الشيدر"); return; }
            hr = Call<CreateComputeShaderFn>(dev, 18)(dev, Call<BlobPtrFn>(code, 3)(code), Call<BlobSizeFn>(code, 4)(code), 0, out cs);
            if (hr < 0) { Failure = $"CreateComputeShader 0x{hr:X8}"; return; }

            var desc = new BufferDesc { ByteWidth = Elements * 4, Usage = 0, BindFlags = 0x80, MiscFlags = 0x40, StructureByteStride = 4 };
            hr = Call<CreateBufferFn>(dev, 3)(dev, ref desc, 0, out buf);
            if (hr < 0) { Failure = $"CreateBuffer 0x{hr:X8}"; return; }
            var sdesc = new BufferDesc { ByteWidth = Elements * 4, Usage = 3, CPUAccessFlags = 0x20000, MiscFlags = 0x40, StructureByteStride = 4 };
            hr = Call<CreateBufferFn>(dev, 3)(dev, ref sdesc, 0, out stage);
            if (hr < 0) { Failure = $"CreateBuffer(staging) 0x{hr:X8}"; return; }
            var udesc = new UavDesc { Format = 0, ViewDimension = 1, FirstElement = 0, NumElements = Elements };
            hr = Call<CreateUavFn>(dev, 8)(dev, buf, ref udesc, out uav);
            if (hr < 0) { Failure = $"CreateUAV 0x{hr:X8}"; return; }
            if (Heavy)
            {
                var bdesc = new BufferDesc { ByteWidth = BigCount * 16, Usage = 0, BindFlags = 0x80, MiscFlags = 0x40, StructureByteStride = 16 };
                hr = Call<CreateBufferFn>(dev, 3)(dev, ref bdesc, 0, out big);
                if (hr < 0) { Failure = Tf($"ما في ذاكرة كفاية بالكرت للاختبار التقيل (0x{hr:X8})"); return; }
                var bu = new UavDesc { Format = 0, ViewDimension = 1, FirstElement = 0, NumElements = BigCount };
                hr = Call<CreateUavFn>(dev, 8)(dev, big, ref bu, out bigUav);
                if (hr < 0) { Failure = $"CreateUAV 0x{hr:X8}"; return; }
            }
            var qdesc = new QueryDesc { Query = 0 /* EVENT */ };
            hr = Call<CreateQueryFn>(dev, 24)(dev, ref qdesc, out query);
            if (hr >= 0) hr = Call<CreateQueryFn>(dev, 24)(dev, ref qdesc, out query2);
            if (hr < 0) { Failure = $"CreateQuery 0x{hr:X8}"; return; }

            Call<CSSetShaderFn>(ctx, 69)(ctx, cs, 0, 0);
            IntPtr[] uavs = Heavy ? new[] { uav, bigUav } : new[] { uav };
            Call<CSSetUavsFn>(ctx, 68)(ctx, 0, uavs.Length, uavs, 0);

            float[]? reference = null;
            var now = new float[Elements];
            var lastCheck = DateTime.MinValue;
            Status = Tr("شغّال");
            // Two batches in flight: while the card works through one, the next is already queued, so it never
            // idles. Each batch is short (far from Windows' 2-second driver timeout) and we wait for the older one
            // before queueing more, so the queue never grows.
            var queries = new[] { query, query2 };
            int cur = 0;
            void Submit(IntPtr q)
            {
                for (int i = 0; i < (Heavy ? 3 : 6); i++) Call<DispatchFn>(ctx, 41)(ctx, Elements / 256, 1, 1);
                Call<EndFn>(ctx, 28)(ctx, q);
                Call<FlushFn>(ctx, 111)(ctx);
            }
            Submit(queries[0]);
            while (!_stop)
            {
                Submit(queries[1 - cur]);
                var spin = new SpinWait();
                while (!_stop)
                {
                    int r = Call<GetDataFn>(ctx, 29)(ctx, queries[cur], 0, 0, 0);
                    if (r == 0) break;
                    if (r < 0) { Failure = DeviceLost(r); return; }
                    spin.SpinOnce(-1);
                }
                cur = 1 - cur;

                if (DateTime.Now - lastCheck < TimeSpan.FromSeconds(reference == null ? 0 : 3)) continue;
                lastCheck = DateTime.Now;
                Call<CopyResourceFn>(ctx, 47)(ctx, stage, buf);
                hr = Call<MapFn>(ctx, 14)(ctx, stage, 0, 1 /* READ */, 0, out var mapped);
                if (hr < 0) { Failure = DeviceLost(hr); return; }
                Marshal.Copy(mapped.pData, now, 0, Elements);
                Call<UnmapFn>(ctx, 15)(ctx, stage, 0);
                if (reference == null) { reference = (float[])now.Clone(); Interlocked.Increment(ref Passes); continue; }
                int bad = 0;
                for (int i = 0; i < Elements; i++)
                    if (BitConverter.SingleToInt32Bits(now[i]) != BitConverter.SingleToInt32Bits(reference[i])) bad++;
                if (bad > 0) Interlocked.Add(ref Errors, bad);
                Interlocked.Increment(ref Passes);
            }
        }
        catch (Exception ex) { Failure = Tr("صار خطأ: ") + ex.Message; }
        finally
        {
            foreach (var p in new[] { query, query2, bigUav, big, uav, stage, buf, cs, code, err, ctx, dev })
                if (p != 0) try { Marshal.Release(p); } catch { }
        }
    }

    static string DeviceLost(int hr) => (uint)hr is 0x887A0005 or 0x887A0006 or 0x887A0007
        ? Tr("تعريف الكرت عمل ريست (الشاشة بتغمّق لحظة): الأوفركلوك مو ثابت أكيد. رجّع الكرت للأصلي أو نزّل التردد.")
        : Tf($"الكرت وقف يرد (0x{hr:X8})");

    static IntPtr FindDiscreteAdapter(out string? name)
    {
        name = null;
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
        if (CreateDXGIFactory1(ref iid, out var factory) < 0) return 0;
        IntPtr best = 0;
        long bestMem = -1;
        try
        {
            for (uint i = 0; ; i++)
            {
                if (Call<EnumAdapters1Fn>(factory, 12)(factory, i, out var a) < 0) break;
                var d = new byte[512];
                if (Call<GetDesc1Fn>(a, 10)(a, d) >= 0)
                {
                    uint flags = BitConverter.ToUInt32(d, 256 + 16 + 3 * 8 + 8);
                    long mem = BitConverter.ToInt64(d, 256 + 16);
                    if ((flags & 2) == 0 && mem > bestMem) // not the software renderer; most dedicated memory wins
                    {
                        if (best != 0) Marshal.Release(best);
                        best = a; bestMem = mem;
                        name = Encoding.Unicode.GetString(d, 0, 256).TrimEnd('\0');
                        continue;
                    }
                }
                Marshal.Release(a);
            }
        }
        finally { Marshal.Release(factory); }
        return best;
    }

    public void Dispose() => Stop();

    // ---------- interop ----------

    static T Call<T>(IntPtr com, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(com), slot * IntPtr.Size));

    [StructLayout(LayoutKind.Sequential)] struct BufferDesc { public int ByteWidth, Usage, BindFlags, CPUAccessFlags, MiscFlags, StructureByteStride; }
    [StructLayout(LayoutKind.Sequential)] struct UavDesc { public int Format, ViewDimension, FirstElement, NumElements, Flags; }
    [StructLayout(LayoutKind.Sequential)] struct QueryDesc { public int Query, MiscFlags; }
    [StructLayout(LayoutKind.Sequential)] struct Mapped { public IntPtr pData; public int RowPitch, DepthPitch; }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr BlobPtrFn(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr BlobSizeFn(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateComputeShaderFn(IntPtr self, IntPtr code, IntPtr size, IntPtr linkage, out IntPtr cs);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateBufferFn(IntPtr self, ref BufferDesc d, IntPtr init, out IntPtr buf);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateUavFn(IntPtr self, IntPtr res, ref UavDesc d, out IntPtr uav);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateQueryFn(IntPtr self, ref QueryDesc d, out IntPtr q);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CSSetShaderFn(IntPtr self, IntPtr cs, IntPtr inst, int n);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CSSetUavsFn(IntPtr self, int start, int n, IntPtr[] uavs, IntPtr counts);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DispatchFn(IntPtr self, int x, int y, int z);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void EndFn(IntPtr self, IntPtr q);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetDataFn(IntPtr self, IntPtr q, IntPtr data, int size, int flags);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void FlushFn(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CopyResourceFn(IntPtr self, IntPtr dst, IntPtr src);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MapFn(IntPtr self, IntPtr res, int sub, int type, int flags, out Mapped m);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void UnmapFn(IntPtr self, IntPtr res, int sub);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumAdapters1Fn(IntPtr self, uint i, out IntPtr a);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetDesc1Fn(IntPtr self, byte[] desc);

    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels, uint numLevels, uint sdk, out IntPtr device, out int level, out IntPtr context);
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);
    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)] static extern int D3DCompile(byte[] src, nint size, string name, IntPtr defines, IntPtr include, string entry, string target, uint f1, uint f2, out IntPtr code, out IntPtr errors);
}
