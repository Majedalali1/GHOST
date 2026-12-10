using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace GameHUD;

public static class NetUtil
{
    static readonly System.Text.RegularExpressions.Regex VpnRx = new(
        @"VPN|WireGuard|Wintun|TAP-Windows|OpenVPN|Proton|Nord|Express|Mullvad|Surfshark|WARP|Windscribe|Tailscale|ZeroTier",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static bool IsVpn(NetworkInterface n) => VpnRx.IsMatch(n.Name) || VpnRx.IsMatch(n.Description);

    static HashSet<IPAddress> _local = new();
    static DateTime _localAt;
    static readonly object Lock = new();

    /// <summary>True for this PC's own addresses (all adapters, VPN included).</summary>
    public static bool IsLocal(IPAddress ip)
    {
        lock (Lock)
        {
            if ((DateTime.UtcNow - _localAt).TotalSeconds > 30)
            {
                _localAt = DateTime.UtcNow;
                try
                {
                    _local = NetworkInterface.GetAllNetworkInterfaces()
                        .SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(u => u.Address))
                        .ToHashSet();
                }
                catch { }
            }
            return _local.Contains(ip);
        }
    }

    /// <summary>A routable internet address (not LAN, loopback, link-local, CGNAT or multicast).</summary>
    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return false;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            if (b[0] is 0 or 10 or 127 || b[0] >= 224) return false;
            if (b[0] == 172 && b[1] is >= 16 and <= 31) return false;
            if (b[0] == 192 && b[1] == 168) return false;
            if (b[0] == 169 && b[1] == 254) return false;
            if (b[0] == 100 && b[1] is >= 64 and <= 127) return false;
            return true;
        }
        if (ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || ip.IsIPv6SiteLocal) return false;
        return (b[0] & 0xFE) != 0xFC; // unique-local fc00::/7
    }

    [System.Runtime.InteropServices.DllImport("iphlpapi.dll")]
    static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int af, int tableClass, uint reserved);

    /// <summary>Which process owns the local TCP port (IPv4) — e.g. who connected to our local proxy.</summary>
    public static int PidForLocalTcpPort(int port)
    {
        const int AF_INET = 2, TCP_TABLE_OWNER_PID_ALL = 5;
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
        var buf = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0) != 0) return 0;
            int count = System.Runtime.InteropServices.Marshal.ReadInt32(buf);
            // MIB_TCPROW_OWNER_PID: state, localAddr, localPort, remoteAddr, remotePort, pid (6 × 4 bytes)
            for (int i = 0; i < count; i++)
            {
                IntPtr row = buf + 4 + i * 24;
                int localPort = (ushort)IPAddress.NetworkToHostOrder((short)System.Runtime.InteropServices.Marshal.ReadInt32(row + 8));
                uint localAddr = (uint)System.Runtime.InteropServices.Marshal.ReadInt32(row + 4);
                if (localPort == port && (localAddr & 0xFF) == 127)
                    return System.Runtime.InteropServices.Marshal.ReadInt32(row + 20);
            }
            return 0;
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(buf); }
    }

    /// <summary>ETW payload → address. Handles the shapes TraceEvent may hand back.</summary>
    public static IPAddress? ToIp(object? o)
    {
        try
        {
            return o switch
            {
                IPAddress ip => ip,
                string s when IPAddress.TryParse(s, out var ip) => ip,
                byte[] b when b.Length is 4 or 16 => new IPAddress(b),
                int i => new IPAddress(BitConverter.GetBytes(i)),   // network byte order in memory
                uint u => new IPAddress(BitConverter.GetBytes(u)),
                _ => null,
            };
        }
        catch { return null; }
    }
}
