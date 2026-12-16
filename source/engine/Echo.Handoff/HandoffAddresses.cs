using System.Net;
using System.Net.Sockets;

namespace Echo.Handoff;

public static class HandoffAddresses
{
    public static string[] Format(IEnumerable<IPAddress> addresses, int port)
    {
        return addresses.Distinct()
            .Where(IsUsable)
            .OrderBy(address => address.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
            .Select(address => new UriBuilder(Uri.UriSchemeHttps, address.ToString(), port).Uri.GetLeftPart(UriPartial.Authority))
            .ToArray();
    }

    private static bool IsUsable(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
        {
            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            // CLAT's IPv4 service-continuity prefix is local to the translator.
            var translation = bytes[0] == 192 && bytes[1] == 0 && bytes[2] == 0 && bytes[3] < 8;
            var linkLocal = bytes[0] == 169 && bytes[1] == 254;
            return !translation && !linkLocal && !address.Equals(IPAddress.Any);
        }

        // A Mac interface scope ID cannot be used by the phone.
        var unicast = !address.IsIPv6Multicast && !address.IsIPv6LinkLocal && !address.Equals(IPAddress.IPv6Any);
        return unicast && !address.IsIPv4MappedToIPv6;
    }
}
