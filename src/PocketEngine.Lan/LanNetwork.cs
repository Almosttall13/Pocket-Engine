using System.Collections.Immutable;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PocketEngine.Lan;

/// <summary>The addresses other devices on the local network can reach this one at.</summary>
public static class LanNetwork
{
    internal sealed record Candidate(string Name, NetworkInterfaceType Type, IPAddress Address);

    /// <summary>The most likely one first; empty when the device is on no such network.</summary>
    public static ImmutableArray<IPAddress> Addresses()
    {
        var found = new List<Candidate>();
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                try
                {
                    if (adapter.OperationalStatus is OperationalStatus.Down or OperationalStatus.NotPresent or OperationalStatus.LowerLayerDown) continue;
                    found.AddRange(adapter.GetIPProperties().UnicastAddresses.Select(own => new Candidate(adapter.Name + " " + adapter.Description, adapter.NetworkInterfaceType, own.Address)));
                }
                catch (Exception error) when (error is NetworkInformationException or PlatformNotSupportedException) { /* The others may do. */ }
        }
        catch (Exception error) when (error is NetworkInformationException or PlatformNotSupportedException) { /* The way out is still known below. */ }
        var route = Route();
        if (found.Count == 0 && route != null) found.Add(new("", NetworkInterfaceType.Unknown, route));
        return Rank(found, route);
    }

    /// <summary>The address this device would send from. Connecting a UDP socket only looks up the way: nothing is sent, and the address belongs to nobody.</summary>
    private static IPAddress? Route()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(IPAddress.Parse("192.0.2.1"), 9);
            return (socket.LocalEndPoint as IPEndPoint)?.Address;
        }
        catch (SocketException) { return null; }
    }

    private static readonly string[] Mobile = ["rmnet", "ccmni", "pdp", "wwan", "clat"];
    private static readonly string[] Virtual = ["tun", "tap", "ppp", "wg", "docker", "veth", "virbr", "br-", "vethernet", "hyper-v", "virtual", "vmware", "vpn", "tailscale", "zerotier", "wireguard"];

    internal static ImmutableArray<IPAddress> Rank(IEnumerable<Candidate> found, IPAddress? route)
    {
        int Cost(Candidate candidate)
        {
            var bytes = candidate.Address.GetAddressBytes();
            // An address a device gave itself, because nobody on the network did.
            bool own = bytes[0] == 169 && bytes[1] == 254;
            bool home = bytes[0] == 10 || bytes[0] == 192 && bytes[1] == 168 || bytes[0] == 172 && bytes[1] is >= 16 and < 32;
            return (own ? 400 : 0) + (candidate.Type is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp || Named(candidate, Virtual) ? 200 : 0) + (home ? 0 : 100) + (candidate.Address.Equals(route) ? 0 : 10);
        }
        // A mobile network keeps its phones apart, so its address would only mislead.
        return [.. found.Where(c => c.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(c.Address) && !c.Address.Equals(IPAddress.Any)
                && c.Type is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2) && !Named(c, Mobile))
            .OrderBy(Cost).Select(c => c.Address).Distinct()];
        static bool Named(Candidate candidate, string[] parts) => parts.Any(part => candidate.Name.Contains(part, StringComparison.OrdinalIgnoreCase));
    }
}
