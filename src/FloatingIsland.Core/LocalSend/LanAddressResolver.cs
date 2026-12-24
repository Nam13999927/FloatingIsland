using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace FloatingIsland.Core.LocalSend;

public sealed record LanInterfaceCandidate(
    string Name,
    string Description,
    NetworkInterfaceType InterfaceType,
    OperationalStatus Status,
    string IpAddress,
    bool HasIpv4Gateway);

public static class LanAddressResolver
{
    private static readonly string[] VirtualKeywords =
    {
        "radmin", "hyper-v", "vethernet", "wsl", "vmware", "virtualbox",
        "tailscale", "zerotier", "wireguard", "tap", "tun", "virtual", "vpn", "bluetooth"
    };

    public static string? SelectBestLanIpv4(IEnumerable<LanInterfaceCandidate> candidates)
    {
        int bestScore = int.MinValue;
        string? bestIp = null;

        foreach (var c in candidates)
        {
            if (c.Status != OperationalStatus.Up)
                continue;
            if (c.InterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;
            if (!IPAddress.TryParse(c.IpAddress, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
                continue;
            if (IPAddress.IsLoopback(ip))
                continue;
            if (c.IpAddress.StartsWith("169.254.", StringComparison.Ordinal))
                continue;

            int score = 0;
            if (c.HasIpv4Gateway)
                score += 100;
            if (c.InterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet)
                score += 50;

            string combined = $"{c.Name} {c.Description}";
            if (VirtualKeywords.Any(k => combined.Contains(k, StringComparison.OrdinalIgnoreCase)))
                score -= 80;

            if (score > bestScore)
            {
                bestScore = score;
                bestIp = c.IpAddress;
            }
        }

        return bestIp;
    }

    public static string? GetBestLanIpv4Address()
    {
        try
        {
            var candidates = new List<LanInterfaceCandidate>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                    continue;

                var props = nic.GetIPProperties();
                bool hasGw = props.GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !g.Address.Equals(IPAddress.Any));

                foreach (var unicast in props.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                        continue;

                    candidates.Add(new LanInterfaceCandidate(
                        nic.Name,
                        nic.Description,
                        nic.NetworkInterfaceType,
                        nic.OperationalStatus,
                        unicast.Address.ToString(),
                        hasGw));
                }
            }

            return SelectBestLanIpv4(candidates);
        }
        catch
        {
            return null;
        }
    }
}
