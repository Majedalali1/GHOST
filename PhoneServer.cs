using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace GameHUD;

/// <summary>
/// The "second screen": a small web page on this PC that a phone on the same Wi-Fi opens (QR code), showing
/// the HUD live. Only the local network can reach it (firewall rule limited to the local subnet), and the
/// address carries a random token so nobody else on the network can guess it. Nothing goes to the internet.
/// </summary>
public sealed class PhoneServer : IDisposable
{
    const string RuleName = "GameHUD phone screen";
    readonly Settings _s;
    readonly Func<object> _snapshot;
    HttpListener? _http;
    public string? Error { get; private set; }
    public bool Running => _http?.IsListening == true;
    public int Viewers { get { lock (_seen) return _seen.Count(kv => (DateTime.UtcNow - kv.Value).TotalSeconds < 5); } }
    /// <summary>True when only this PC can open it (no admin rights to listen on the network) — used by test runs.</summary>
    public bool LocalOnly { get; private set; }
    readonly Dictionary<string, DateTime> _seen = new();

    /// <summary>(action, store) → (ok, message). Runs only after the PIN was checked.</summary>
    readonly Func<string, string?, (bool Ok, string Message)>? _control;
    int _badPins;
    DateTime _lockedUntil;

    public PhoneServer(Settings s, Func<object> snapshot, Func<string, string?, (bool, string)>? control = null)
    { _s = s; _snapshot = snapshot; _control = control; }

    public string? Url => LanAddress() is { } ip ? $"http://{ip}:{_s.PhonePort}/{_s.PhoneToken}/" : null;

    public bool Start()
    {
        if (Running) return true;
        Error = null;
        try
        {
            _http = new HttpListener();
            _http.Prefixes.Add($"http://+:{_s.PhonePort}/{_s.PhoneToken}/");
            _http.Start();
            LocalOnly = false;
        }
        catch (HttpListenerException) when (!Environment.IsPrivilegedProcess)
        {
            // Without admin rights Windows only lets us listen on this PC itself.
            try
            {
                _http = new HttpListener();
                _http.Prefixes.Add($"http://localhost:{_s.PhonePort}/{_s.PhoneToken}/");
                _http.Start();
                LocalOnly = true;
            }
            catch (Exception ex)
            {
                _http = null;
                Error = Tr("ما قدرت شغّل شاشة الموبايل: ") + ex.Message;
                return false;
            }
        }
        catch (Exception ex)
        {
            _http = null;
            Error = Tr("ما قدرت شغّل شاشة الموبايل: ") + ex.Message;
            return false;
        }
        if (!LocalOnly) OpenFirewall(true);
        _ = Task.Run(Loop);
        return true;
    }

    public void Stop()
    {
        if (_http == null) return;
        bool lan = !LocalOnly;
        try { _http.Stop(); _http.Close(); } catch { }
        _http = null;
        if (lan) OpenFirewall(false);
    }

    public void Dispose() => Stop();

    /// <summary>Allow phones on the local network (only) to reach the port; removed again when switched off.</summary>
    void OpenFirewall(bool open)
    {
        try
        {
            Run("netsh", $"advfirewall firewall delete rule name=\"{RuleName}\"");
            if (open)
                Run("netsh", $"advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow protocol=TCP localport={_s.PhonePort} remoteip=localsubnet profile=any");
        }
        catch { }
    }

    static void Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        p.WaitForExit(5000);
    }

    /// <summary>This PC's address on the home network (not the VPN's).</summary>
    public static string? LanAddress()
    {
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            if (NetUtil.IsVpn(n)) continue; // the phone is on the home network, not inside the VPN
            var props = n.GetIPProperties();
            if (!props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))) continue;
            var ip = props.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;
            if (ip != null && !NetUtil.IsPublic(ip)) return ip.ToString();
        }
        return null;
    }

    async Task Loop()
    {
        while (_http?.IsListening == true)
        {
            HttpListenerContext ctx;
            try { ctx = await _http.GetContextAsync(); }
            catch { break; }
            _ = Task.Run(() => Serve(ctx));
        }
    }

    void Serve(HttpListenerContext ctx)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "";
            byte[] body;
            if (path.EndsWith("/control", StringComparison.Ordinal))
            {
                body = JsonSerializer.SerializeToUtf8Bytes(Control(ctx.Request));
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.Headers["Cache-Control"] = "no-store";
            }
            else if (path.EndsWith("/api", StringComparison.Ordinal))
            {
                // Through the outside link every request comes from cloudflared on this PC; Cloudflare says who it really is.
                string who = ctx.Request.Headers["Cf-Connecting-Ip"] ?? ctx.Request.RemoteEndPoint?.Address.ToString() ?? "?";
                lock (_seen) _seen[who] = DateTime.UtcNow;
                body = JsonSerializer.SerializeToUtf8Bytes(_snapshot());
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.Headers["Cache-Control"] = "no-store";
            }
            else
            {
                body = Encoding.UTF8.GetBytes(Painted());
                ctx.Response.ContentType = "text/html; charset=utf-8";
            }
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            ctx.Response.ContentLength64 = body.Length;
            ctx.Response.OutputStream.Write(body);
        }
        catch { }
        finally { try { ctx.Response.Close(); } catch { } }
    }

    sealed record ControlRequest(string? Pin, string? Action, string? Store);

    /// <summary>Pause/resume downloads etc. Needs the 6-digit code; 5 wrong codes lock it for 10 minutes.</summary>
    object Control(HttpListenerRequest req)
    {
        if (req.HttpMethod != "POST" || _control == null) return new { ok = false, message = Tr("مش مسموح.") };
        if (!_s.PhoneControl) return new { ok = false, message = Tr("التحكم من الموبايل مطفي من البرنامج على الكمبيوتر.") };
        if (req.ContentLength64 > 4096) return new { ok = false, message = Tr("طلب غلط.") };
        ControlRequest? r;
        try
        {
            using var reader = new StreamReader(req.InputStream, Encoding.UTF8);
            r = JsonSerializer.Deserialize<ControlRequest>(reader.ReadToEnd(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch { return new { ok = false, message = Tr("طلب غلط.") }; }
        lock (_seen)
        {
            if (DateTime.UtcNow < _lockedUntil)
                return new { ok = false, message = Tf($"انقفل التحكم بعد محاولات غلط. جرّب بعد {Math.Ceiling((_lockedUntil - DateTime.UtcNow).TotalMinutes)} دقايق."), badPin = true };
            var given = Encoding.UTF8.GetBytes(r?.Pin ?? "");
            var real = Encoding.UTF8.GetBytes(_s.PhonePin);
            if (given.Length != real.Length || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(given, real))
            {
                if (++_badPins >= 5) { _lockedUntil = DateTime.UtcNow.AddMinutes(10); _badPins = 0; }
                return new { ok = false, message = Tr("رمز التحكم غلط."), badPin = true };
            }
            _badPins = 0;
        }
        try
        {
            var (ok, msg) = _control(r!.Action ?? "", r.Store);
            return new { ok, message = msg };
        }
        catch (Exception ex) { return new { ok = false, message = ex.Message }; }
    }

    /// <summary>The app's colours of the moment (dark look), for the phone page.</summary>
    public static volatile Dictionary<string, System.Windows.Media.Color> Colors = new();

    /// <summary>The page with its {{colours}} filled in. Mixed here, as older phones' browsers can't.</summary>
    internal static string Painted()
    {
        var c = Colors;
        System.Windows.Media.Color Of(string key) => key switch
        {
            "Hero1" => App.Mix(Of("Bg"), Of("Accent"), 0.22),
            "Hero2" => App.Mix(Of("Bg"), Of("Accent2"), 0.07),
            "On" => App.Mix(Of("Bg"), Of("Accent"), 0.28),
            _ => c.TryGetValue(key, out var x) ? x : App.Shade(key),
        };
        string page = Page.Replace("{{lang}}", Rtl ? "lang=\"ar\" dir=\"rtl\"" : "lang=\"en\" dir=\"ltr\"").Replace("{{side}}", Rtl ? "right" : "left");
        page = System.Text.RegularExpressions.Regex.Replace(page, @"\[\[(.+?)\]\]", m => Tr(m.Groups[1].Value).Replace('\'', '’')); // [[a text]], often inside '…' of a script
        return System.Text.RegularExpressions.Regex.Replace(page, @"\{\{(\w+)\}\}", m => App.Hex(Of(m.Groups[1].Value)));
    }

    const string Page = """
<!doctype html>
<html {{lang}}>
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<meta name="theme-color" content="{{Bg}}">
<meta name="robots" content="noindex, nofollow">
<meta name="referrer" content="no-referrer">
<title>GameHUD</title>
<style>
  :root { --bg:{{Bg}}; --card:{{Card}}; --line:{{Stroke}}; --text:{{Text}}; --dim:{{Dim}}; --acc:{{Accent}}; --cy:{{Accent2}}; --btn:{{Card2}};
          --good:#34d399; --warm:#ffc857; --hot:#ff5c5c; }
  * { box-sizing:border-box; margin:0; padding:0; }
  body { background:var(--bg); color:var(--text); font-family:system-ui,-apple-system,"Segoe UI",Tahoma,sans-serif;
         padding:16px 16px calc(16px + env(safe-area-inset-bottom)); min-height:100vh; }
  header { display:flex; align-items:center; justify-content:space-between; margin-bottom:14px; gap:12px; }
  h1 { font-size:18px; font-weight:600; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; }
  .status { font-size:12px; color:var(--dim); display:flex; align-items:center; gap:6px; flex-shrink:0; }
  .dot { width:8px; height:8px; border-radius:50%; background:var(--good); }
  .dot.off { background:var(--hot); }
  .hero { background:linear-gradient(135deg,{{Hero1}},{{Hero2}}); border:1px solid var(--line); border-radius:16px;
          padding:16px; margin-bottom:12px; }
  .hero .row { display:flex; align-items:baseline; justify-content:space-between; direction:ltr; }
  .big { font-size:56px; font-weight:700; line-height:1; font-variant-numeric:tabular-nums; }
  .unit { font-size:14px; color:var(--dim); margin-left:4px; }
  .sub { font-size:13px; color:var(--dim); direction:ltr; text-align:right; }
  canvas { width:100%; height:56px; display:block; margin-top:10px; }
  .grid { display:grid; grid-template-columns:1fr 1fr; gap:10px; }
  .card { background:var(--card); border:1px solid var(--line); border-radius:14px; padding:12px 14px; min-width:0; }
  .label { font-size:12px; color:var(--dim); margin-bottom:6px; display:flex; justify-content:space-between; gap:6px; }
  .label b { color:var(--text); font-weight:500; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; direction:ltr; }
  .val { font-size:28px; font-weight:600; direction:ltr; text-align:{{side}}; font-variant-numeric:tabular-nums; }
  .val small { font-size:12px; color:var(--dim); font-weight:400; }
  .meta { font-size:12px; color:var(--dim); direction:ltr; text-align:{{side}}; margin-top:2px; font-variant-numeric:tabular-nums; }
  .wide { grid-column:1 / -1; }
  .warn { display:none; background:#3a1616; border:1px solid var(--hot); border-radius:12px; padding:10px 12px;
          margin-bottom:12px; font-size:14px; line-height:1.6; white-space:pre-line; }
  .warm { color:var(--warm); } .hot { color:var(--hot); } .good { color:var(--good); }
  .bar { height:8px; border-radius:4px; background:var(--line); overflow:hidden; margin:8px 0 6px; direction:ltr; }
  .bar i { display:block; height:100%; background:linear-gradient(90deg,var(--acc),var(--cy)); border-radius:4px; transition:width .8s; }
  .acts { display:flex; gap:8px; margin-top:8px; flex-wrap:wrap; }
  button.b { font:inherit; font-size:13px; color:var(--text); background:var(--btn); border:1px solid var(--line); border-radius:10px;
             padding:8px 12px; cursor:pointer; }
  button.b.on { background:{{On}}; border-color:var(--acc); }
  button.b:disabled { opacity:.5; }
  .shut { margin-top:12px; padding-top:12px; border-top:1px solid var(--line); display:flex; align-items:center; justify-content:space-between; gap:10px; font-size:13px; }
  #toast { position:fixed; left:16px; right:16px; bottom:calc(16px + env(safe-area-inset-bottom)); background:var(--btn); border:1px solid var(--acc);
           border-radius:12px; padding:12px 14px; font-size:14px; display:none; z-index:9; }
  .dl + .dl { margin-top:12px; padding-top:12px; border-top:1px solid var(--line); }
  .dlTitle { font-size:15px; font-weight:600; display:flex; justify-content:space-between; gap:8px; }
  .dlTitle span:first-child { overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
  .play { display:grid; grid-template-columns:repeat(3,1fr); gap:10px 8px; }
  .play div { min-width:0; }
  .play b { display:block; font-size:17px; font-weight:600; font-variant-numeric:tabular-nums; }
  .dlMeta { font-size:12px; color:var(--dim); margin-top:2px; font-variant-numeric:tabular-nums; }
  .play .top { opacity:.75; }
  .play span { font-size:11px; color:var(--dim); display:block; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
  footer { margin-top:14px; font-size:11px; color:var(--dim); text-align:center; }
</style>
</head>
<body>
<header>
  <h1 id="game">GameHUD</h1>
  <div class="status"><span class="dot" id="dot"></span><span id="conn">[[متصل]]</span></div>
</header>
<div class="warn" id="warn"></div>
<section class="hero">
  <div class="row"><div><span class="big" id="fps">—</span><span class="unit">FPS</span></div>
  <div class="sub" id="fpsSub"></div></div>
  <canvas id="fpsChart"></canvas>
</section>
<div class="grid">
  <div class="card"><div class="label">[[كرت الشاشة]] <b id="gpuName"></b></div>
    <div class="val" id="gpuTemp">—</div><div class="meta" id="gpuMeta"></div></div>
  <div class="card"><div class="label">[[المعالج]] <b id="cpuName"></b></div>
    <div class="val" id="cpuTemp">—</div><div class="meta" id="cpuMeta"></div></div>
  <div class="card"><div class="label">[[البينغ]] <b id="pingWho"></b></div>
    <div class="val" id="ping">—</div><div class="meta" id="pingMeta"></div></div>
  <div class="card"><div class="label">[[النت]]</div>
    <div class="val" style="font-size:20px" id="net">—</div><div class="meta" id="netMeta"></div></div>
  <div class="card wide"><div class="label">[[الحرارة · آخر دقيقتين]] <b><span class="warm">■</span> GPU &nbsp; <span style="color:var(--cy)">■</span> CPU</b></div>
    <canvas id="tempChart" style="height:70px"></canvas></div>
  <div class="card"><div class="label">VRAM</div><div class="val" style="font-size:22px" id="vram">—</div></div>
  <div class="card"><div class="label">RAM</div><div class="val" style="font-size:22px" id="ram">—</div></div>
  <div class="card wide" id="batCard" style="display:none"><div class="label">[[🔋 البطاريات]]</div><div id="bats"></div></div>
  <div class="card wide" id="dlCard" style="display:none"><div class="label">[[⬇ التحميلات]]</div><div id="dls"></div><div id="shutRow"></div></div>
  <div class="card wide" id="playCard" style="display:none"><div class="label">[[⏱ ساعات اللعب]]</div><div class="dlMeta" id="playSession" style="margin:-2px 0 10px"></div><div class="play" id="play"></div></div>
</div>
<div id="toast"></div>
<footer id="foot">[[GameHUD · على نفس الشبكة بس — ما في شي بيطلع عالإنترنت]]</footer>
<script>
const $ = id => document.getElementById(id);
const hist = { fps: [], gpu: [], cpu: [] }, N = 120;
function push(a, v) { a.push(v); if (a.length > N) a.shift(); }
function cls(v, warm, hot) { return v == null ? '' : v >= hot ? 'hot' : v >= warm ? 'warm' : ''; }
function num(v, d = 0) { return v == null ? '—' : Number(v).toFixed(d); }
function rate(b) { return b >= 1048576 ? (b / 1048576).toFixed(1) + ' MB/s' : (b / 1024).toFixed(0) + ' KB/s'; }
function esc(t) { return String(t ?? '').replace(/[&<>"']/g, c => ({ '&':'&amp;', '<':'&lt;', '>':'&gt;', '"':'&quot;', "'":'&#39;' }[c])); }
function size(b) { return b >= 1073741824 ? (b / 1073741824).toFixed(1) + ' GB' : (b / 1048576).toFixed(0) + ' MB'; }
function hrs(m) { if (m < 1) return m > 0 ? '[[أقل من دقيقة]]' : '0'; if (m < 60) return Math.round(m) + ' [[د]]'; const h = Math.floor(m / 60), r = Math.round(m % 60); return h + ' [[س]]' + (r && h < 100 ? ' ' + r + ' [[د]]' : ''); }
if (location.protocol === 'https:') $('foot').textContent = '[[GameHUD · رابط خاص فيك — لا تبعته لحدا]]';
function draw(canvas, series) {
  const dpr = devicePixelRatio || 1, w = canvas.clientWidth, h = canvas.clientHeight;
  canvas.width = w * dpr; canvas.height = h * dpr;
  const g = canvas.getContext('2d'); g.scale(dpr, dpr); g.clearRect(0, 0, w, h);
  const all = series.flatMap(s => s.data.filter(v => v != null));
  if (!all.length) return;
  let lo = Math.min(...all), hi = Math.max(...all); if (hi - lo < 10) { lo -= 5; hi += 5; }
  for (const s of series) {
    g.beginPath(); g.lineWidth = 2; g.strokeStyle = s.color; g.lineJoin = 'round';
    s.data.forEach((v, i) => { if (v == null) return; const x = w - (s.data.length - 1 - i) * (w / (N - 1)), y = h - 2 - (v - lo) / (hi - lo) * (h - 4);
      i && s.data[i - 1] != null ? g.lineTo(x, y) : g.moveTo(x, y); });
    g.stroke();
  }
}
async function tick(signal) {
  try {
    const r = await fetch('api', { cache: 'no-store', signal }); const d = await r.json();
    last = d; fails = 0;
    $('dot').className = 'dot'; $('conn').textContent = '[[متصل]]';
    $('game').textContent = d.game || 'GameHUD';
    $('fps').textContent = num(d.fps); $('fps').className = 'big ' + (d.fpsLow ? 'warm' : '');
    $('fpsSub').textContent = d.fps ? `${num(d.frameMs, 1)} ms · 1% low ${num(d.low1)}` : '[[ما في لعبة شغّالة]]';
    $('gpuName').textContent = d.gpuName || ''; $('cpuName').textContent = d.cpuName || '';
    $('gpuTemp').innerHTML = `<span class="${cls(d.gpuTemp, 75, 84)}">${num(d.gpuTemp)}</span><small>°C</small>`;
    $('gpuMeta').textContent = `${num(d.gpuLoad)}% · ${num(d.gpuPower)} W`;
    $('cpuTemp').innerHTML = `<span class="${cls(d.cpuTemp, 80, 90)}">${num(d.cpuTemp)}</span><small>°C</small>`;
    $('cpuMeta').textContent = `${num(d.cpuLoad)}% · ${num(d.cpuPower)} W`;
    const pc = d.ping == null ? 'hot' : d.ping >= d.pingWarn ? 'hot' : d.ping >= Math.min(100, d.pingWarn / 2) ? 'warm' : 'good';
    $('ping').innerHTML = `<span class="${pc}">${d.ping == null ? '✕' : (d.pingApprox ? '≈' : '') + num(d.ping)}</span><small>ms</small>`;
    $('pingWho').textContent = d.pingGame ? '[[🎮 سيرفر اللعبة]]' : (d.pingHost || '');
    $('pingMeta').textContent = `jitter ${num(d.jitter)} · loss ${num(d.loss)}%`;
    $('net').textContent = '↓ ' + rate(d.down); $('netMeta').textContent = '↑ ' + rate(d.up) + (d.wifi ? ' · Wi-Fi' : '') + (d.vpn ? ' · VPN' : '');
    $('vram').textContent = d.vramUsed != null ? `${(d.vramUsed / 1024).toFixed(1)} / ${(d.vramTotal / 1024).toFixed(0)} GB` : '—';
    $('ram').textContent = `${num(d.ramUsed, 1)} / ${num(d.ramTotal)} GB`;
    const bats = d.batteries || [];
    $('batCard').style.display = bats.length ? 'block' : 'none';
    $('bats').innerHTML = bats.map(b => {
      const col = b.charging ? 'var(--good,#34d399)' : b.approx <= 15 ? '#ff5c5c' : b.approx <= 30 ? '#ffc857' : '#34d399';
      return `<div class="dl"><div class="dlTitle"><span>${esc(b.icon)} <bdi>${esc(b.name)}</bdi></span><span style="color:${col}"><bdi>${esc(b.text)}</bdi></span></div>` +
        `<div class="bar"><i style="width:${b.approx}%;background:${col}"></i></div>` +
        (b.asleep ? `<div class="dlMeta">[[نايمة هلق — آخر قراءة]]</div>` : '') + `</div>`;
    }).join('');
    const dls = d.downloads || [];
    $('dlCard').style.display = dls.length ? 'block' : 'none';
    $('dls').innerHTML = dls.map(x => `<div class="dl"><div class="dlTitle"><span>${esc(x.title || x.store)}</span><span class="good">${x.pct != null ? x.pct.toFixed(0) + '%' : ''}</span></div>` +
      (x.pct != null ? `<div class="bar"><i style="width:${x.pct.toFixed(1)}%"></i></div>` : '') +
      `<div class="dlMeta">${[esc(x.state), esc(x.store), x.total ? size(x.done) + ' / ' + size(x.total) : size(x.done), x.bps > 0 ? rate(x.bps) : '', x.eta ? '[[باقي]] ' + esc(x.eta) : '']
        .filter(Boolean).map(t => `<bdi>${t}</bdi>`).join(' · ')}</div>` +
      (d.control ? `<div class="acts"><button class="b" data-act="${x.paused ? 'resume' : 'pause'}" data-store="${esc(x.store)}" ${busy ? 'disabled' : ''}>${x.paused ? '[[▶ كمّل التحميل]]' : '[[⏸ وقّف مؤقتاً]]'}</button></div>` : '') +
      `</div>`).join('');
    $('shutRow').innerHTML = d.control && dls.length ? `<div class="shut"><span>[[⏻ طفّي الكمبيوتر لما يخلص التحميل]]</span>` +
      `<button class="b ${d.shutdownWhenDone ? 'on' : ''}" data-act="${d.shutdownWhenDone ? 'shutdownOff' : 'shutdownOn'}" ${busy ? 'disabled' : ''}>${d.shutdownWhenDone ? '[[مفعّل ✓]]' : '[[مطفي]]'}</button></div>` : '';
    const p = d.play;
    $('playCard').style.display = p ? 'block' : 'none';
    if (p) {
      $('playSession').innerHTML = p.sessionGame ? `${p.live ? '[[🟢 الجلسة الحالية]]' : '[[آخر جلسة]]'}: <bdi>${esc(p.sessionGame)}</bdi> · <bdi>${hrs(p.session)}</bdi>` : '';
      $('play').innerHTML = p.buckets.map(b => `<div><b>${hrs(b.minutes)}</b><span>${esc(b.label)}</span>${b.top ? `<span class="top"><bdi>${esc(b.top)}</bdi></span>` : ''}</div>`).join('');
    }
    const w = $('warn'); w.style.display = d.warning ? 'block' : 'none'; w.textContent = d.warning || '';
    push(hist.fps, d.fps); push(hist.gpu, d.gpuTemp); push(hist.cpu, d.cpuTemp);
    draw($('fpsChart'), [{ data: hist.fps, color: '{{Accent}}' }]);
    draw($('tempChart'), [{ data: hist.gpu, color: '#ffc857' }, { data: hist.cpu, color: '{{Accent2}}' }]);
  } catch (e) {
    // Over the internet a reply can take a few seconds; only call it "disconnected" after several misses.
    if (++fails >= 3) { $('dot').className = 'dot off'; $('conn').textContent = '[[انقطع الاتصال]]'; }
  }
}
let last = null, fails = 0, busy = false;
$('conn').textContent = '[[عم يتصل…]]';
async function loop() {
  const ctl = new AbortController(), t = setTimeout(() => ctl.abort(), 15000);
  try { await tick(ctl.signal); } finally { clearTimeout(t); }
  setTimeout(loop, 1000); // ask again only after the last answer came back
}
loop();

function toast(msg) {
  const el = $('toast'); el.textContent = msg; el.style.display = 'block';
  clearTimeout(toast.t); toast.t = setTimeout(() => el.style.display = 'none', 4000);
}
const PINKEY = 'gamehud-pin-' + location.pathname;
document.addEventListener('click', async ev => {
  const b = ev.target.closest('button[data-act]'); if (!b || busy) return;
  let pin = localStorage.getItem(PINKEY);
  if (!pin) {
    pin = (prompt('[[اكتب رمز التحكم (6 أرقام).\nبتلاقيه بالبرنامج على الكمبيوتر: صفحة «شاشة الموبايل».]]') || '').trim();
    if (!pin) return;
  }
  busy = true; b.disabled = true;
  try {
    const r = await fetch('control', { method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ pin, action: b.dataset.act, store: b.dataset.store || null }) });
    const res = await r.json();
    if (res.badPin) localStorage.removeItem(PINKEY); else localStorage.setItem(PINKEY, pin);
    toast(res.message || (res.ok ? '[[تم]]' : '[[ما زبط]]'));
  } catch (e) { toast('[[ما وصل الطلب للكمبيوتر، جرّب كمان مرة.]]'); }
  busy = false;
  tick();
});
</script>
</body>
</html>
""";
}
