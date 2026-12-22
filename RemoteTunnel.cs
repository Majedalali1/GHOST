using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameHUD;

/// <summary>
/// Makes the phone screen reachable from anywhere (mobile data, another Wi-Fi) without touching the router:
/// runs Cloudflare's official "cloudflared" in quick-tunnel mode, which gives a random https://….trycloudflare.com
/// address that forwards to the local phone page. No account needed. The page itself is still protected by the
/// secret token in the link, and it only shows numbers (nothing on the PC can be controlled from it).
/// The address changes whenever the tunnel restarts (e.g. GameHUD restarts) — scan the new QR then.
/// </summary>
public sealed class RemoteTunnel : IDisposable
{
    static readonly string ExeFile = Path.Combine(Settings.Dir, "cloudflared.exe");
    static readonly string LogFile = Path.Combine(Settings.Dir, "tunnel.log");
    static readonly Regex UrlRx = new(@"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.Compiled);

    readonly Settings _s;
    Process? _p;
    CancellationTokenSource? _cts;
    readonly object _lock = new();

    public string? PublicBase { get; private set; }   // https://xyz.trycloudflare.com (once connected)
    public bool Connected { get; private set; }
    public string Status { get; private set; } = "";
    public bool Enabled => _cts != null;
    /// <summary>The link was opened from this PC over the internet and answered.</summary>
    public bool Verified { get; private set; }

    /// <summary>Raised from a background thread when the address or the status changes.</summary>
    public event Action? Changed;

    public RemoteTunnel(Settings s) { _s = s; }

    public string? Url => Connected && PublicBase != null ? $"{PublicBase}/{_s.PhoneToken}/" : null;

    public void Start()
    {
        lock (_lock)
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _ = Task.Run(() => Run(ct));
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            _cts?.Cancel();
            _cts = null;
            Kill();
            PublicBase = null;
            Connected = false;
            Status = "";
        }
        Changed?.Invoke();
    }

    public void Dispose() => Stop();

    void Set(string status, bool connected = false)
    {
        Status = status;
        Connected = connected;
        if (!connected) Verified = false;
        Log("status: " + status);
        Changed?.Invoke();
    }

    static readonly object LogLock = new();

    /// <summary>tunnel.log: what cloudflared said, to find out later why a link didn't work.</summary>
    static void Log(string line)
    {
        try
        {
            lock (LogLock)
            {
                var fi = new FileInfo(LogFile);
                if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                File.AppendAllText(LogFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}{Environment.NewLine}");
            }
        }
        catch { }
    }

    /// <summary>
    /// Opens the public link from this PC, through the internet, the same way the phone will.
    /// New trycloudflare names can take a moment to appear in DNS, so it retries for a while.
    /// </summary>
    async Task SelfTest(string url, CancellationToken ct)
    {
        for (int attempt = 1; attempt <= 6 && !ct.IsCancellationRequested; attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(attempt == 1 ? 3 : 10), ct);
            if (!Connected || Url != url) return;
            var sw = Stopwatch.StartNew();
            try
            {
                using var http = new HttpClient(new SocketsHttpHandler { ConnectCallback = ConnectWithFallbackDns }) { Timeout = TimeSpan.FromSeconds(25) };
                using var resp = await http.GetAsync(url + "api", ct);
                Log($"self-test {attempt}: HTTP {(int)resp.StatusCode} in {sw.ElapsedMilliseconds} ms");
                if (resp.IsSuccessStatusCode)
                {
                    Verified = true;
                    Status = Tf($"✅ شغّال: جرّبت الرابط من الإنترنت ووصل ({sw.Elapsed.TotalSeconds:0.0} ثانية)");
                    Log("status: " + Status);
                    Changed?.Invoke();
                    return;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { Log($"self-test {attempt}: {ex.GetType().Name}: {ex.InnerException?.Message ?? ex.Message}"); }
            Status = Tf($"الرابط جاهز بس لسا ما وصلني من الإنترنت، عم جرّب كمان ({attempt}/6)…");
            Changed?.Invoke();
        }
        if (!Verified && Connected)
        {
            Status = Tr("⚠ الرابط ما فتح من الإنترنت. ممكن الـVPN أو مزوّد النت حاجب Cloudflare. التفاصيل بملف tunnel.log");
            Log("status: " + Status);
            Changed?.Invoke();
        }
    }

    /// <summary>Normal DNS first; if this PC's DNS doesn't know the brand-new name yet, ask Cloudflare's DNS (1.1.1.1) over https.</summary>
    static async ValueTask<Stream> ConnectWithFallbackDns(SocketsHttpConnectionContext ctx, CancellationToken ct)
    {
        IPAddress[] ips;
        try { ips = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct); }
        catch (SocketException)
        {
            using var doh = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            doh.DefaultRequestHeaders.Accept.ParseAdd("application/dns-json");
            using var doc = JsonDocument.Parse(await doh.GetStringAsync($"https://1.1.1.1/dns-query?name={ctx.DnsEndPoint.Host}&type=A", ct));
            ips = doc.RootElement.TryGetProperty("Answer", out var ans)
                ? ans.EnumerateArray().Where(a => a.GetProperty("type").GetInt32() == 1).Select(a => IPAddress.Parse(a.GetProperty("data").GetString()!)).ToArray()
                : Array.Empty<IPAddress>();
            Log($"self-test: this PC's DNS didn't know {ctx.DnsEndPoint.Host}; 1.1.1.1 says {string.Join(",", ips.Select(i => i.ToString()))}");
            if (ips.Length == 0) throw;
        }
        var sock = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try { await sock.ConnectAsync(ips, ctx.DnsEndPoint.Port, ct); return new NetworkStream(sock, ownsSocket: true); }
        catch { sock.Dispose(); throw; }
    }

    async Task Run(CancellationToken ct)
    {
        KillStale();
        int failures = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!File.Exists(ExeFile))
                {
                    Set(Tr("عم نزّل أداة Cloudflare (مرة وحدة بس)…"));
                    if (await Download(ct) is string err) { Set(err); await Task.Delay(TimeSpan.FromMinutes(1), ct); continue; }
                }
                Set(Tr("عم جهّز الرابط…"));
                await RunOnce(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Set(Tr("الرابط وقف: ") + ex.Message); }
            if (ct.IsCancellationRequested) break;
            failures++;
            PublicBase = null;
            Set(Tr("انقطع الرابط، عم جرّب من جديد…"));
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Min(60, 5 * failures)), ct); } catch { break; }
        }
    }

    async Task RunOnce(CancellationToken ct)
    {
        var psi = new ProcessStartInfo(ExeFile,
            $"tunnel --no-autoupdate --url http://localhost:{_s.PhonePort} --http-host-header localhost")
        {
            CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardError = true, RedirectStandardOutput = true,
        };
        var p = Process.Start(psi) ?? throw new Exception(Tr("ما اشتغلت الأداة"));
        lock (_lock) _p = p;
        Log($"starting cloudflared (pid {p.Id})");
        void OnLine(string? line)
        {
            if (line == null) return;
            Log("cf: " + line);
            if (PublicBase == null && UrlRx.Match(line) is { Success: true } m) PublicBase = m.Value;
            if (line.Contains("Registered tunnel connection") && PublicBase != null && !Connected)
            {
                Set(Tr("الرابط جاهز، عم جرّبه من الإنترنت…"), connected: true);
                _ = SelfTest(Url!, ct);
            }
        }
        p.ErrorDataReceived += (_, e) => OnLine(e.Data);
        p.OutputDataReceived += (_, e) => OnLine(e.Data);
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();
        using (ct.Register(Kill)) await p.WaitForExitAsync(CancellationToken.None);
        Log($"cloudflared exited (code {(p.HasExited ? p.ExitCode : -1)})");
        lock (_lock) if (_p == p) _p = null;
        Connected = false;
    }

    void Kill()
    {
        try { if (_p is { HasExited: false }) _p.Kill(true); } catch { }
        _p = null;
    }

    /// <summary>A cloudflared left over from a crash would keep an old link alive; close ours.</summary>
    static void KillStale()
    {
        foreach (var p in Process.GetProcessesByName("cloudflared"))
        {
            try { if (string.Equals(p.MainModule?.FileName, ExeFile, StringComparison.OrdinalIgnoreCase)) p.Kill(); } catch { }
            p.Dispose();
        }
    }

    /// <summary>Gets cloudflared from Cloudflare's GitHub releases and checks it against the published SHA-256.</summary>
    static async Task<string?> Download(CancellationToken ct)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"GameHUD/{Updater.Current}");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var doc = JsonDocument.Parse(await http.GetStringAsync("https://api.github.com/repos/cloudflare/cloudflared/releases/latest", ct));
            JsonElement? asset = null;
            foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
                if (a.GetProperty("name").GetString() == "cloudflared-windows-amd64.exe") asset = a;
            if (asset is not { } aa) return Tr("ما لقيت أداة Cloudflare للويندوز.");
            string? digest = aa.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            if (digest?.StartsWith("sha256:") != true) return Tr("ما قدرت أتأكد من أداة Cloudflare، ما نزّلتها.");

            string tmp = ExeFile + ".download";
            using (var resp = await http.GetAsync(aa.GetProperty("browser_download_url").GetString(), HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(tmp);
                await src.CopyToAsync(dst, ct);
            }
            string hash;
            await using (var f = File.OpenRead(tmp)) hash = Convert.ToHexString(await SHA256.HashDataAsync(f, ct));
            if (!hash.Equals(digest[7..], StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(tmp);
                return Tr("أداة Cloudflare اللي نزلت مش مطابقة للمنشورة، ما استعملتها.");
            }
            File.Move(tmp, ExeFile, true);
            return null;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return Tr("ما قدرت نزّل أداة Cloudflare: ") + ex.Message; }
    }
}
