using System.Net;
using System.Net.Sockets;

namespace AegisWarp.Dns;

public static class BogonIpFilter
{
    public static bool IsPublicRoutableIp(string ipText) =>
        IPAddress.TryParse(ipText, out IPAddress? ip) && IsPublicRoutableIp(ip);

    public static bool IsPublicRoutableIp(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] b = address.GetAddressBytes();
            if (b[0] == 0) return false;                                // 0.0.0.0/8
            if (b[0] == 10) return false;                               // 10.0.0.0/8
            if (b[0] == 100 && (b[1] >= 64 && b[1] <= 127)) return false; // 100.64.0.0/10
            if (b[0] == 127) return false;                              // 127.0.0.0/8
            if (b[0] == 169 && b[1] == 254) return false;               // 169.254.0.0/16
            if (b[0] == 172 && (b[1] >= 16 && b[1] <= 31)) return false;  // 172.16.0.0/12
            if (b[0] == 192 && b[1] == 168) return false;               // 192.168.0.0/16
            if (b[0] == 192 && b[1] == 0 && b[2] == 0) return false;    // 192.0.0.0/24
            if (b[0] >= 224) return false;                              // Multicast / reserved
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (IPAddress.IPv6Any.Equals(address) || IPAddress.IPv6Loopback.Equals(address))
            {
                return false;
            }

            if (address.IsIPv6LinkLocal || address.IsIPv6Multicast || address.IsIPv6SiteLocal)
            {
                return false;
            }

            byte[] b = address.GetAddressBytes();
            if ((b[0] & 0xFE) == 0xFC) return false; // fc00::/7 ULA
            return true;
        }

        return false;
    }
}
