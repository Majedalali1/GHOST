using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace GameHUD;

/// <summary>One internet connection (Wi-Fi, cable, USB-tethered phone…).</summary>
public sealed class NetLine
{
    public string Name = "";
    public string Description = "";
    public bool Wifi;
    public IPAddress Local = IPAddress.None;
    public int Active;            // open connections through this line
    public long Bytes;            // total moved
    public double Bps;            // current speed (bytes/s)
    public double BestBps;        // best speed seen — its share of new connections
    internal long LastBytes;
}

/// <summary>
/// Spreads downloads over two (or more) internet lines. Programs that download over many connections at
/// once — Steam, browsers, download managers — reach a small local proxy, and each new connection leaves
/// through the line that has the most room, so the lines' speeds add up.
///
/// Safety: Windows is pointed at the proxy through an auto-config (PAC) script that this same proxy serves
/// and that ends in "DIRECT". If GameHUD is closed or crashes, the script can't be fetched and Windows
/// simply connects directly — the internet never breaks. The old settings are restored when it stops.
/// </summary>
public sealed class DualNet : IDisposable
{
    public const int Port = 8733;
    const string InetKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    readonly Settings _s;
    TcpListener? _listener;
    CancellationTokenSource? _cts;
    System.Threading.Timer? _meter;

    /// <summary>Connections that had to go the normal way (counted, but not one of the lines).</summary>
    public NetLine Fallback { get; } = new() { Name = Tr("عادي") };

    public bool Running => _listener != null;
    public bool Paused { get; private set; }
    public List<NetLine> Lines { get; private set; } = new();
    public string? Error { get; private set; }
    /// <summary>Which programs used it lately (name → connections), to show that e.g. Steam goes through it.</summary>
    public Dictionary<string, int> Clients { get; } = new(StringComparer.OrdinalIgnoreCase);

    public DualNet(Settings s) => _s = s;

    /// <summary>Internet-facing adapters that can be used as separate lines (VPN tunnels excluded).</summary>
    public static List<NetLine> DetectLines()
    {
        var list = new List<NetLine>();
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            if (NetUtil.IsVpn(n)) continue;
            var ip = n.GetIPProperties();
            if (!ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))) continue;
            var local = ip.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;
            if (local == null) continue;
            list.Add(new NetLine { Name = n.Name, Description = n.Description, Wifi = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211, Local = local });
        }
        return list;
    }

    public static bool VpnActive() =>
        NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up && NetUtil.IsVpn(n));

    // ---------- Start / stop ----------

    public bool Start(bool requireTwoLines = true)
    {
        if (Running) return true;
        Error = null;
        Lines = DetectLines();
        if (requireTwoLines && Lines.Count < 2)
        {
            Error = Lines.Count == 0 ? Tr("ما لقيت أي اتصال بالنت.") : Tr("لقيت خط نت واحد بس. وصّل الخط التاني (كبل، واي فاي تاني، أو موبايل بكيبل USB) وجرّب كمان مرة.");
            return false;
        }
        try
        {
            _listener = new TcpListener(IPAddress.Loopback, Port);
            _listener.Start(256);
        }
        catch (Exception ex)
        {
            _listener = null;
            Error = Tr("ما قدرت شغّل الموزّع: ") + ex.Message;
            return false;
        }
        _cts = new CancellationTokenSource();
        _ = AcceptLoop(_cts.Token);
        _meter = new System.Threading.Timer(_ => Meter(), null, 1000, 1000);
        Paused = false;
        PointWindowsAtUs();
        return true;
    }

    public void Stop()
    {
        RestoreWindowsProxy();
        _meter?.Dispose(); _meter = null;
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { }
        _listener = null;
        Paused = false;
    }

    /// <summary>While playing: let everything go direct (the game's own traffic never needs this).</summary>
    public void SetPaused(bool paused)
    {
        if (!Running || paused == Paused) return;
        Paused = paused;
        if (paused) RestoreWindowsProxy(); else PointWindowsAtUs();
    }

    public void Dispose() => Stop();

    // ---------- Windows proxy settings (per user, through a PAC script) ----------

    void PointWindowsAtUs()
    {
        using var k = Registry.CurrentUser.CreateSubKey(InetKey, true);
        if (_s.SavedProxy == null)
        {
            _s.SavedProxy = new ProxyBackup
            {
                ProxyEnable = k.GetValue("ProxyEnable") is int e ? e : 0,
                ProxyServer = k.GetValue("ProxyServer") as string,
                ProxyOverride = k.GetValue("ProxyOverride") as string,
                AutoConfigUrl = k.GetValue("AutoConfigURL") as string,
            };
            _s.Save();
        }
        k.SetValue("AutoConfigURL", $"http://127.0.0.1:{Port}/gamehud.pac?{Environment.TickCount64}");
        NotifyWindows();
    }

    void RestoreWindowsProxy() => RestoreSaved(_s);

    /// <summary>Puts back what Windows had before. Also called at startup in case we didn't exit cleanly.</summary>
    public static void RestoreSaved(Settings s)
    {
        var b = s.SavedProxy;
        if (b == null) return;
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(InetKey, true);
            if (b.AutoConfigUrl != null) k.SetValue("AutoConfigURL", b.AutoConfigUrl); else k.DeleteValue("AutoConfigURL", false);
            k.SetValue("ProxyEnable", b.ProxyEnable, RegistryValueKind.DWord);
            NotifyWindows();
        }
        catch { }
        s.SavedProxy = null;
        s.Save();
    }

    [DllImport("wininet.dll", SetLastError = true)] static extern bool InternetSetOption(IntPtr h, int option, IntPtr buffer, int len);

    static void NotifyWindows()
    {
        InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0); // INTERNET_OPTION_SETTINGS_CHANGED
        InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0); // INTERNET_OPTION_REFRESH
    }

    // ---------- The proxy ----------

    async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener != null)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(ct); }
            catch { break; }
            _ = Task.Run(() => Handle(client, ct));
        }
    }

    async Task Handle(TcpClient client, CancellationToken ct)
    {
        using var _ = client;
        client.NoDelay = true;
        var cs = client.GetStream();
        NetLine? line = null;
        try
        {
            // Read the request head.
            var buf = new byte[16 * 1024];
            int len = 0, headEnd = -1;
            while (headEnd < 0)
            {
                if (len == buf.Length) return;
                int n = await cs.ReadAsync(buf.AsMemory(len), ct);
                if (n == 0) return;
                len += n;
                headEnd = IndexOf(buf, len, "\r\n\r\n"u8);
            }
            string head = Encoding.ASCII.GetString(buf, 0, headEnd);
            var lines = head.Split("\r\n");
            var first = lines[0].Split(' ');
            if (first.Length < 3) return;
            string method = first[0], target = first[1], version = first[2];

            // The auto-config script itself.
            if (target.StartsWith('/'))
            {
                string pac = $"function FindProxyForURL(url, host) {{ if (isPlainHostName(host) || shExpMatch(host, \"localhost\") || shExpMatch(host, \"127.*\") || shExpMatch(host, \"10.*\") || shExpMatch(host, \"192.168.*\") || shExpMatch(host, \"*.local\")) return \"DIRECT\"; return \"PROXY 127.0.0.1:{Port}; DIRECT\"; }}";
                var body = Encoding.ASCII.GetBytes(pac);
                var resp = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/x-ns-proxy-autoconfig\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
                await cs.WriteAsync(resp, ct);
                await cs.WriteAsync(body, ct);
                return;
            }

            NoteClient(client);
            string host;
            int port;
            byte[]? forward = null;
            if (method == "CONNECT")
            {
                (host, port) = SplitHostPort(target, 443);
            }
            else
            {
                if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)) return;
                host = uri.Host;
                port = uri.Port;
                // Re-send the request in normal form, one request per connection (keeps the spreading simple and fair).
                var sb = new StringBuilder($"{method} {uri.PathAndQuery} {version}\r\n");
                foreach (var h in lines.Skip(1))
                    if (!h.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase) && !h.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase) && !h.StartsWith("Keep-Alive:", StringComparison.OrdinalIgnoreCase))
                        sb.Append(h).Append("\r\n");
                sb.Append("Connection: close\r\n\r\n");
                var headBytes = Encoding.ASCII.GetBytes(sb.ToString());
                int rest = len - (headEnd + 4);
                forward = new byte[headBytes.Length + rest];
                headBytes.CopyTo(forward, 0);
                Array.Copy(buf, headEnd + 4, forward, headBytes.Length, rest);
            }

            using var upstream = await ConnectSpread(host, port, ct);
            if (upstream == null)
            {
                await cs.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\n\r\n"), ct);
                return;
            }
            line = upstream.Value.Line;
            Interlocked.Increment(ref line.Active);
            var us = new NetworkStream(upstream.Value.Socket, true);
            if (method == "CONNECT")
                await cs.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n"), ct);
            else
                await us.WriteAsync(forward!, ct);

            var l = line;
            var up = Pump(cs, us, null, ct);
            var down = Pump(us, cs, l, ct);
            await Task.WhenAny(up, down);
            try { upstream.Value.Socket.Shutdown(SocketShutdown.Both); } catch { }
        }
        catch { }
        finally
        {
            if (line != null) Interlocked.Decrement(ref line.Active);
        }
    }

    readonly record struct Upstream(Socket Socket, NetLine Line) : IDisposable
    {
        public void Dispose() => Socket.Dispose();
    }

    /// <summary>Connects from the line with the most room: fewest open connections relative to its speed.</summary>
    async Task<Upstream?> ConnectSpread(string host, int port, CancellationToken ct)
    {
        IPAddress[] addrs;
        try { addrs = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, ct); }
        catch { return null; }
        if (addrs.Length == 0) return null;

        var lines = Lines.ToList();
        double Score(NetLine l) => (l.Active + 1) / Math.Max(l.BestBps, 512 * 1024);
        foreach (var line in lines.OrderBy(Score))
        {
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                s.Bind(new IPEndPoint(line.Local, 0)); // leave through this line
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                await s.ConnectAsync(addrs[Random.Shared.Next(addrs.Length)], port, timeout.Token);
                return new Upstream(s, line);
            }
            catch { s.Dispose(); } // that line can't reach it — try the next
        }

        // No line could reach it on its own (e.g. a VPN only lets traffic out through its tunnel):
        // connect the normal way, so nothing breaks — it just isn't spread.
        var plain = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await plain.ConnectAsync(addrs[0], port, timeout.Token);
            return new Upstream(plain, Fallback);
        }
        catch { plain.Dispose(); return null; }
    }

    static async Task Pump(Stream from, Stream to, NetLine? countFor, CancellationToken ct)
    {
        var buf = new byte[64 * 1024];
        try
        {
            int n;
            while ((n = await from.ReadAsync(buf, ct)) > 0)
            {
                await to.WriteAsync(buf.AsMemory(0, n), ct);
                if (countFor != null) Interlocked.Add(ref countFor.Bytes, n);
            }
        }
        catch { }
    }

    void Meter()
    {
        foreach (var l in Lines)
        {
            long b = Interlocked.Read(ref l.Bytes);
            l.Bps = b - l.LastBytes;
            l.LastBytes = b;
            // Remember each line's best recent speed; let it fade slowly so a line that got slower loses share.
            l.BestBps = Math.Max(l.Bps, l.BestBps * 0.98);
        }
    }

    void NoteClient(TcpClient client)
    {
        try
        {
            int port = ((IPEndPoint)client.Client.RemoteEndPoint!).Port;
            int pid = NetUtil.PidForLocalTcpPort(port);
            if (pid <= 0) return;
            string name = ProcessNames.Name(pid);
            lock (Clients) Clients[name] = Clients.GetValueOrDefault(name) + 1;
        }
        catch { }
    }

    static (string, int) SplitHostPort(string s, int def)
    {
        int i = s.LastIndexOf(':');
        return i > 0 && int.TryParse(s[(i + 1)..], out int p) ? (s[..i].Trim('[', ']'), p) : (s, def);
    }

    static int IndexOf(byte[] buf, int len, ReadOnlySpan<byte> pattern) =>
        buf.AsSpan(0, len).IndexOf(pattern);
}
