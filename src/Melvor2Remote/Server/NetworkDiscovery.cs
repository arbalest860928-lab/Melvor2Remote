using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Melvor2Remote.Server;

public sealed record NetworkEndpointOption(string Ip, string Label, bool IsTailscale, string InterfaceName);

/// <summary>
/// Discovers active IPv4 addresses, prioritizing Tailscale CGNAT (100.64.0.0/10)
/// ahead of home/LAN Wi-Fi and Ethernet interfaces.
/// </summary>
public static class NetworkDiscovery
{
    public static List<NetworkEndpointOption> GetAvailableEndpoints()
    {
        var results = new List<NetworkEndpointOption>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                var props = ni.GetIPProperties();
                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    string ipStr = ua.Address.ToString();
                    if (ipStr.StartsWith("169.254.", StringComparison.Ordinal)) continue;

                    bool isTailscale = IsTailscaleAddress(ua.Address) ||
                                       ni.Name.Contains("Tailscale", StringComparison.OrdinalIgnoreCase) ||
                                       ni.Description.Contains("Tailscale", StringComparison.OrdinalIgnoreCase);

                    string label = isTailscale
                        ? $"Tailscale: works anywhere ({ipStr})"
                        : $"Wi-Fi / LAN ({ipStr} · {ni.Name})";

                    results.Add(new NetworkEndpointOption(ipStr, label, isTailscale, ni.Name));
                }
            }
        }
        catch
        {
            // Fallback below if OS interface enumeration fails.
        }

        if (results.Count == 0)
            results.Add(new NetworkEndpointOption("127.0.0.1", "Localhost only (127.0.0.1)", false, "lo"));

        return results
            .GroupBy(e => e.Ip)
            .Select(g => g.OrderByDescending(x => x.IsTailscale).First())
            .OrderByDescending(e => e.IsTailscale)
            .ThenBy(e => e.Ip, StringComparer.Ordinal)
            .ToList();
    }

    public static bool IsTailscaleAddress(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] b = ip.GetAddressBytes();
        // RFC 6598 Tailscale range: 100.64.0.0/10
        return b[0] == 100 && b[1] >= 64 && b[1] <= 127;
    }

    public static bool IsAllowedRemoteIp(IPAddress remoteIp, IPAddress? allowedInterfaceIp)
    {
        if (remoteIp.IsIPv4MappedToIPv6) remoteIp = remoteIp.MapToIPv4();
        if (IPAddress.IsLoopback(remoteIp)) return true;
        if (allowedInterfaceIp == null) return false;
        if (allowedInterfaceIp.IsIPv4MappedToIPv6) allowedInterfaceIp = allowedInterfaceIp.MapToIPv4();

        if (IsTailscaleAddress(allowedInterfaceIp))
            return IsTailscaleAddress(remoteIp);

        // For LAN/Wi-Fi interfaces, restrict to the matching private IPv4 subnet (/24 check).
        if (remoteIp.AddressFamily == AddressFamily.InterNetwork &&
            allowedInterfaceIp.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] r = remoteIp.GetAddressBytes();
            byte[] a = allowedInterfaceIp.GetAddressBytes();
            bool isSameSlash24 = r[0] == a[0] && r[1] == a[1] && r[2] == a[2];
            return isSameSlash24 && IsPrivateIpv4(r);
        }

        return remoteIp.Equals(allowedInterfaceIp);
    }

    private static bool IsPrivateIpv4(byte[] b) =>
        b[0] == 10 ||
        (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
        (b[0] == 192 && b[1] == 168);
}
