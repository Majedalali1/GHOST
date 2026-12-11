using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace GameHUD;

public sealed class NetSnapshot
{
    public double DownBps, UpBps;
    public double? PingMs;          // last ping to the internet host (null = timeout)
    public double? AvgPingMs;       // average of recent successful pings
    public double? GatewayPingMs;   // ping to the router
    public double Jitter;
    public double LossPct;
    public bool Wifi;
    public string? Vpn;             // name of an active VPN adapter, if any
    public string PingHost = "";
    public IReadOnlyList<double?> Recent = Array.Empty<double?>();

    // Game server (detected from the game's own traffic)
    public string? GameServer;      // null = not in a game / nothing detected yet
    public bool GameApprox;         // server ignores ping → measured to the last router before it
    public bool GameMeasuring;      // detected, no answers yet
    public bool GameUnreachable;    // neither the server nor any router before it answers
    public IReadOnlyList<double?> GameRecent = Array.Empty<double?>();

    public readonly record struct PingView(double? Ms, bool Game, bool Approx, bool Measuring, IReadOnlyList<double?> Recent, double? Avg, double Jitter, double LossPct);

    /// <summary>The ping to show: the game server's while playing (unless the user fixed a host), else the fixed host.</summary>
    public PingView Active(Settings s)
    {
        if (s.PingMode != "Fixed" && GameServer != null && !GameUnreachable)
        {
            var (avg, jit, loss) = Stats(GameRecent);
            double? last = GameRecent.Count > 0 ? GameRecent[^1] : null;
            return new PingView(last, true, GameApprox, GameMeasuring, GameRecent, avg, jit, loss);
        }
        return new PingView(PingMs, false, false, false, Recent, AvgPingMs, Jitter, LossPct);
    }

    public static (double? Avg, double Jitter, double LossPct) Stats(IReadOnlyList<double?> list)
    {
        var ok = list.Where(p => p.HasValue).Select(p => p!.Value).ToList();
        double jitter = 0;
        for (int i = 1; i < ok.Count; i++) jitter += Math.Abs(ok[i] - ok[i - 1]);
        if (ok.Count > 1) jitter /= ok.Count - 1;
        double loss = list.Count == 0 ? 0 : 100.0 * list.Count(p => !p.HasValue) / list.Count;
        return (ok.Count > 0 ? ok.Average() : null, jitter, loss);
    }
}

/// <summary>
/// Total up/down speed of the internet-facing adapters, ping to a fixed host, to the router,
/// and to the game's own server while playing.
/// </summary>
public sealed class NetworkService : IDisposable
{
    readonly Settings _settings;
    readonly CancellationTokenSource _cts = new();
    volatile NetSnapshot _latest = new();
    readonly List<double?> _pings = new();
    readonly List<double?> _gwPings = new();
    long _lastRx, _lastTx;
    DateTime _lastSample;
    IPAddress? _gateway;
    bool _wifi;
    string? _vpn;
    static readonly System.Text.RegularExpressions.Regex VpnRx = new(
        @"VPN|WireGuard|Wintun|TAP-Windows|OpenVPN|Proton|Nord|Express|Mullvad|Surfshark|Cloudflare WARP|Windscribe|PIA|Hotspot Shield",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    DateTime _lastAdapterScan;

    // Game-server ping state (guarded by _gameLock)
    readonly object _gameLock = new();
    IPAddress? _gameServer, _gameHop;
    bool _gameAnswers, _tracing, _traceDone;
    int _gameFails, _gameGen;
    readonly List<double?> _gamePings = new();

    public NetSnapshot Latest => _latest;

    public NetworkService(Settings settings)
    {
        _settings = settings;
        Task.Run(() => Loop(_cts.Token));
    }

    /// <summary>Point the game ping at a new server (null = not in a game).</summary>
    public void SetGameServer(IPAddress? ip)
    {
        lock (_gameLock)
        {
            if (Equals(ip, _gameServer)) return;
            _gameServer = ip;
            _gameHop = null;
            _gameAnswers = _traceDone = false;
            _gameFails = 0;
            _gamePings.Clear();
            _gameGen++;
        }
    }

    async Task Loop(CancellationToken ct)
    {
        using var ping = new Ping();
        using var gwPing = new Ping();
        using var gamePing = new Ping();
        int tick = 0;
        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            try
            {
                var (rx, tx, adapters) = ReadCounters();
                var now = DateTime.UtcNow;
                double secs = (now - _lastSample).TotalSeconds;
                double down = 0, up = 0;
                if (_adaptersChanged) { _adaptersChanged = false; _lastSample = default; } // a line came or went: its byte totals aren't this second's traffic
                if (_lastSample != default && secs > 0.2)
                {
                    down = Math.Max(0, (rx - _lastRx) / secs);
                    up = Math.Max(0, (tx - _lastTx) / secs);
                }
                _lastRx = rx; _lastTx = tx; _lastSample = now;

                // Game server: ping it directly; if it never answers, ping the last router before it.
                IPAddress? gs, target;
                int gen;
                lock (_gameLock)
                {
                    gs = _gameServer;
                    gen = _gameGen;
                    target = gs == null ? null : (_gameAnswers || _gameHop == null) ? gs : _gameHop;
                    if (gs != null && !_gameAnswers && _gameHop == null && _traceDone) target = null; // nothing answers
                }

                var pingTask = SendPing(ping, _settings.PingHost);
                Task<double?> gwTask = (tick % 2 == 0 && _gateway != null) ? SendPing(gwPing, _gateway.ToString()) : Task.FromResult<double?>(double.NaN);
                Task<double?> gameTask = target != null ? SendPing(gamePing, target.ToString()) : Task.FromResult<double?>(null);
                await Task.WhenAll(pingTask, gwTask, gameTask);

                Push(_pings, pingTask.Result, 10);
                if (gwTask.Result is not double.NaN) Push(_gwPings, gwTask.Result, 5);

                lock (_gameLock)
                {
                    if (gen == _gameGen && gs != null && target != null)
                    {
                        if (target.Equals(gs))
                        {
                            if (gameTask.Result != null) _gameAnswers = true;
                            if (_gameAnswers) Push(_gamePings, gameTask.Result, 10);
                            else if (++_gameFails >= 3 && !_tracing && !_traceDone)
                            {
                                _tracing = true;
                                _ = Task.Run(() => TraceToLastHop(gs, gen));
                            }
                        }
                        else Push(_gamePings, gameTask.Result, 10); // measured via the last hop
                    }
                }

                var (avg, jitter, loss) = NetSnapshot.Stats(_pings);
                var gwOk = _gwPings.Where(p => p.HasValue).Select(p => p!.Value).ToList();

                var snap = new NetSnapshot
                {
                    DownBps = down,
                    UpBps = up,
                    PingMs = pingTask.Result,
                    AvgPingMs = avg,
                    GatewayPingMs = gwOk.Count > 0 ? gwOk.Average() : (_gwPings.Count > 0 ? 999 : null),
                    Jitter = jitter,
                    LossPct = loss,
                    Wifi = _wifi,
                    Vpn = _vpn,
                    PingHost = _settings.PingHost,
                    Recent = _pings.ToArray(),
                };
                lock (_gameLock)
                {
                    snap.GameServer = _gameServer?.ToString();
                    snap.GameApprox = _gameServer != null && !_gameAnswers && _gameHop != null;
                    snap.GameUnreachable = _gameServer != null && !_gameAnswers && _gameHop == null && _traceDone;
                    snap.GameMeasuring = _gameServer != null && _gamePings.Count == 0 && !snap.GameUnreachable;
                    snap.GameRecent = _gamePings.ToArray();
                }
                _latest = snap;
            }
            catch { }
            tick++;
            var wait = TimeSpan.FromSeconds(1) - (DateTime.UtcNow - started);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ContinueWith(_ => { });
        }
    }

    /// <summary>
    /// Many game servers ignore ping. Walk the route (like tracert) and remember the last router
    /// that answers: it sits in or next to the server's data center, so its ping is a close estimate.
    /// </summary>
    async Task TraceToLastHop(IPAddress dest, int gen)
    {
        IPAddress? lastHop = null;
        bool reached = false;
        try
        {
            using var p = new Ping();
            var buffer = new byte[32];
            for (int ttl = 1; ttl <= 30; ttl++)
            {
                lock (_gameLock) if (gen != _gameGen) return;
                var r = await p.SendPingAsync(dest, 800, buffer, new PingOptions(ttl, true));
                if (r.Status == IPStatus.Success) { reached = true; break; }
                if (r.Status == IPStatus.TtlExpired && r.Address != null && NetUtil.IsPublic(r.Address))
                    lastHop = r.Address;
            }
        }
        catch { }
        finally
        {
            lock (_gameLock)
            {
                if (gen == _gameGen)
                {
                    if (reached) _gameAnswers = true; else _gameHop = lastHop;
                    _traceDone = true;
                }
                _tracing = false;
            }
        }
    }

    static void Push(List<double?> list, double? v, int max)
    {
        list.Add(v);
        while (list.Count > max) list.RemoveAt(0);
    }

    static async Task<double?> SendPing(Ping p, string host)
    {
        try
        {
            var r = await p.SendPingAsync(host, 1000);
            return r.Status == IPStatus.Success ? r.RoundtripTime : null;
        }
        catch { return null; }
    }

    List<NetworkInterface> _adapters = new();
    string _adapterSig = "";
    bool _adaptersChanged;

    (long rx, long tx, int count) ReadCounters()
    {
        if ((DateTime.UtcNow - _lastAdapterScan).TotalSeconds > 15 || _adapters.Count == 0)
        {
            _lastAdapterScan = DateTime.UtcNow;
            var up = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .ToList();
            var vpn = up.FirstOrDefault(n => VpnRx.IsMatch(n.Description) || VpnRx.IsMatch(n.Name));
            _vpn = vpn == null ? null : VpnRx.IsMatch(vpn.Name) ? vpn.Name : vpn.Description;
            // Internet-facing physical adapters = not a tunnel/VPN, and have a default gateway (VPN traffic would be counted twice).
            _adapters = up
                .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Tunnel && n != vpn
                            && n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any)))
                .ToList();
            string sig = string.Join("|", _adapters.Select(n => n.Id));
            if (sig != _adapterSig) { _adapterSig = sig; _adaptersChanged = true; }
            var primary = _adapters.FirstOrDefault();
            _wifi = primary?.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
            _gateway = primary?.GetIPProperties().GatewayAddresses
                .Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
        }
        long rx = 0, tx = 0;
        foreach (var n in _adapters)
        {
            try
            {
                var st = n.GetIPStatistics();
                rx += st.BytesReceived;
                tx += st.BytesSent;
            }
            catch { }
        }
        return (rx, tx, _adapters.Count);
    }

    public void Dispose() => _cts.Cancel();
}
