using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace GameHUD;

public sealed class SpeedResult
{
    public DateTime At { get; set; }
    public double DownMbps { get; set; }
    public double UpMbps { get; set; }
    public double PingMs { get; set; }
    public double JitterMs { get; set; }
    public bool ViaDualNet { get; set; }
}

/// <summary>Internet speed test against Cloudflare's public speed endpoints (the same ones speed.cloudflare.com uses).</summary>
public static class SpeedTest
{
    const string Base = "https://speed.cloudflare.com/";
    static readonly string FilePath = Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "speedtests.json");

    public static List<SpeedResult> History { get; } = Load();

    public static async Task<SpeedResult> Run(IProgress<string> progress, bool viaDualNet, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        // Ping: time to first byte of an empty response (first one warms up the connection).
        progress.Report(Tr("عم نقيس البينغ…"));
        var pings = new List<double>();
        for (int i = 0; i < 11; i++)
        {
            var sw = Stopwatch.StartNew();
            using (var r = await http.GetAsync(Base + "__down?bytes=0", HttpCompletionOption.ResponseHeadersRead, ct)) { }
            if (i > 0) pings.Add(sw.Elapsed.TotalMilliseconds);
        }
        pings.Sort();
        double ping = pings[pings.Count / 2];
        double jitter = 0;
        for (int i = 1; i < pings.Count; i++) jitter += Math.Abs(pings[i] - pings[i - 1]);
        jitter /= Math.Max(1, pings.Count - 1);

        progress.Report(Tr("عم نقيس سرعة التنزيل…"));
        double down = await Measure(TimeSpan.FromSeconds(8), 6, async (token, add) =>
        {
            using var resp = await http.GetAsync(Base + "__down?bytes=25000000", HttpCompletionOption.ResponseHeadersRead, token);
            await using var s = await resp.Content.ReadAsStreamAsync(token);
            var buf = new byte[64 * 1024];
            int n;
            while ((n = await s.ReadAsync(buf, token)) > 0) add(n);
        }, ct);

        progress.Report(Tr("عم نقيس سرعة الرفع…"));
        var payload = new byte[4 * 1024 * 1024];
        Random.Shared.NextBytes(payload);
        double up = await Measure(TimeSpan.FromSeconds(6), 4, async (token, add) =>
        {
            using var content = new ByteArrayContent(payload);
            using var resp = await http.PostAsync(Base + "__up", content, token);
            add(payload.Length);
        }, ct);

        var result = new SpeedResult { At = DateTime.Now, DownMbps = down, UpMbps = up, PingMs = ping, JitterMs = jitter, ViaDualNet = viaDualNet };
        History.Insert(0, result);
        if (History.Count > 50) History.RemoveRange(50, History.Count - 50);
        Save();
        return result;
    }

    /// <summary>Runs <paramref name="streams"/> parallel loops for a fixed time and returns Mbit/s (ignoring the first second of ramp-up).</summary>
    static async Task<double> Measure(TimeSpan duration, int streams, Func<CancellationToken, Action<int>, Task> loop, CancellationToken outer)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        long counted = 0;
        var sw = Stopwatch.StartNew();
        const double warmup = 1.0;
        void Add(int n) { if (sw.Elapsed.TotalSeconds > warmup) Interlocked.Add(ref counted, n); }
        var tasks = Enumerable.Range(0, streams).Select(async _ =>
        {
            while (!cts.IsCancellationRequested)
            {
                try { await loop(cts.Token, Add); }
                catch when (cts.IsCancellationRequested) { }
                catch { await Task.Delay(200); }
            }
        }).ToList();
        await Task.Delay(duration, outer);
        double secs = sw.Elapsed.TotalSeconds - warmup;
        long bytes = Interlocked.Read(ref counted);
        cts.Cancel();
        try { await Task.WhenAll(tasks); } catch { }
        return secs > 0 ? bytes * 8 / secs / 1_000_000 : 0;
    }

    static List<SpeedResult> Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<List<SpeedResult>>(File.ReadAllText(FilePath)) ?? new(); }
        catch { }
        return new();
    }

    static void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(History)); } catch { }
    }
}
