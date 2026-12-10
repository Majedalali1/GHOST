using System.Diagnostics;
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
    static readonly Regex UrlRx = new(@"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.Compiled);

    readonly Settings _s;
    Process? _p;
    CancellationTokenSource? _cts;
    readonly object _lock = new();

    public string? PublicBase { get; private set; }   // https://xyz.trycloudflare.com (once connected)
    public bool Connected { get; private set; }
    public string Status { get; private set; } = "";
    public bool Enabled => _cts != null;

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
        Changed?.Invoke();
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
                    Set("عم نزّل أداة Cloudflare (مرة وحدة بس)…");
                    if (await Download(ct) is string err) { Set(err); await Task.Delay(TimeSpan.FromMinutes(1), ct); continue; }
                }
                Set("عم جهّز الرابط…");
                await RunOnce(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Set("الرابط وقف: " + ex.Message); }
            if (ct.IsCancellationRequested) break;
            failures++;
            PublicBase = null;
            Set("انقطع الرابط، عم جرّب من جديد…");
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
        var p = Process.Start(psi) ?? throw new Exception("ما اشتغلت الأداة");
        lock (_lock) _p = p;
        void OnLine(string? line)
        {
            if (line == null) return;
            if (PublicBase == null && UrlRx.Match(line) is { Success: true } m) PublicBase = m.Value;
            if (line.Contains("Registered tunnel connection") && PublicBase != null && !Connected)
                Set("شغّال — بيفتح من أي مكان", connected: true);
        }
        p.ErrorDataReceived += (_, e) => OnLine(e.Data);
        p.OutputDataReceived += (_, e) => OnLine(e.Data);
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();
        using (ct.Register(Kill)) await p.WaitForExitAsync(CancellationToken.None);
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
            if (asset is not { } aa) return "ما لقيت أداة Cloudflare للويندوز.";
            string? digest = aa.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            if (digest?.StartsWith("sha256:") != true) return "ما قدرت أتأكد من أداة Cloudflare، ما نزّلتها.";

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
                return "أداة Cloudflare اللي نزلت مش مطابقة للمنشورة، ما استعملتها.";
            }
            File.Move(tmp, ExeFile, true);
            return null;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return "ما قدرت نزّل أداة Cloudflare: " + ex.Message; }
    }
}
