using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NetDeck.Services;

/// <summary>What a subnet (address + prefix) covers.</summary>
/// <param name="Hosts">Usable device addresses (a /31 link has 2, a /32 is one address).</param>
internal sealed record SubnetInfo(IPAddress Address, int Prefix, IPAddress Mask, IPAddress Wildcard, IPAddress Network, IPAddress Broadcast, IPAddress First, IPAddress Last, long Hosts, string Kind);

/// <summary>One step of a traceroute: the router that answered (null = none did in time), and its time.</summary>
internal sealed record Hop(int Number, IPAddress? Address, int? Ms, bool Reached);

/// <summary>A saved set of computers woken together (Tools › Wake a computer).</summary>
internal sealed class WakeGroup
{
    public string Name { get; set; } = "";
    public List<string> Macs { get; set; } = [];
}

/// <summary>The Tools page's logic: subnet calculator, traceroute.</summary>
internal static class NetTools
{
    /// <summary>
    /// Reads "192.168.1.10/24", "192.168.1.10 24", "192.168.1.10 255.255.255.0" or "…/255.255.255.0". The mask must be
    /// contiguous ones. Returns the subnet, or why not.
    /// </summary>
    public static (SubnetInfo? Info, string? Error) Subnet(string text)
    {
        var parts = text.Trim().Split(['/', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return (null, null);
        if (!IPAddress.TryParse(parts[0], out var ip) || ip.AddressFamily != AddressFamily.InterNetwork || parts[0].Count(c => c == '.') != 3)
            return (null, "That isn't an IPv4 address (like 192.168.1.10).");
        if (parts.Length == 1) return (null, "Add the size after a slash: /24, or a mask like 255.255.255.0.");
        if (parts.Length > 2) return (null, "Write it as address/size, like 192.168.1.10/24.");
        int prefix;
        if (int.TryParse(parts[1], out var p))
        {
            if (p is < 0 or > 32) return (null, "The size after the slash goes from 0 to 32.");
            prefix = p;
        }
        else if (IPAddress.TryParse(parts[1], out var m) && m.AddressFamily == AddressFamily.InterNetwork)
        {
            var bits = Ip.ToUInt(m);
            prefix = System.Numerics.BitOperations.PopCount(bits);
            if (Ip.Mask(prefix) != bits) return (null, "That mask isn't valid: its ones have to come first (255.255.255.0, 255.255.240.0, …).");
        }
        else return (null, "After the address, give the size (24) or the mask (255.255.255.0).");
        return (Calc(ip, prefix), null);
    }

    public static SubnetInfo Calc(IPAddress ip, int prefix)
    {
        var mask = Ip.Mask(prefix);
        var a = Ip.ToUInt(ip);
        var network = a & mask;
        var broadcast = network | ~mask;
        var (first, last, hosts) = prefix switch
        {
            32 => (network, network, 1L),
            31 => (network, broadcast, 2L),
            _ => (network + 1, broadcast - 1, (1L << (32 - prefix)) - 2)
        };
        return new SubnetInfo(ip, prefix, Ip.FromUInt(mask), Ip.FromUInt(~mask), Ip.FromUInt(network), Ip.FromUInt(broadcast), Ip.FromUInt(first), Ip.FromUInt(last), hosts, Kind(a));
    }

    /// <summary>What kind of address it is, in words.</summary>
    public static string Kind(uint a) => a switch
    {
        _ when a >> 24 == 10 => "private (home and office networks)",
        _ when a >> 20 == (172u << 4 | 1) => "private (home and office networks)",
        _ when a >> 16 == (192u << 8 | 168) => "private (home and office networks)",
        _ when a >> 22 == (100u << 2 | 1) => "shared by a provider (carrier-grade NAT)",
        _ when a >> 16 == (169u << 8 | 254) => "self-assigned (no DHCP server answered)",
        _ when a >> 24 == 127 => "this computer itself (loopback)",
        _ when a >> 28 == 14 => "multicast (a group, not one device)",
        _ when a >> 28 == 15 => "reserved",
        _ when a >> 24 == 0 => "reserved",
        _ => "public (on the internet)"
    };

    /// <summary>
    /// Traceroute: pings with a growing time-to-live, so each router on the way says it dropped it; one try per step,
    /// stops at the address or after <paramref name="maxHops"/>. Each hop is reported as it comes.
    /// </summary>
    public static async Task Trace(IPAddress target, int maxHops, int timeoutMs, Action<Hop> found, CancellationToken ct)
    {
        using var ping = new Ping();
        var data = new byte[32];
        var silent = 0;
        for (var ttl = 1; ttl <= maxHops && !ct.IsCancellationRequested; ttl++)
        {
            Hop hop;
            var started = Environment.TickCount64;
            try
            {
                var reply = await ping.SendPingAsync(target, TimeSpan.FromMilliseconds(timeoutMs), data, new PingOptions(ttl, true), ct);
                hop = reply.Status switch
                {
                    IPStatus.Success => new Hop(ttl, reply.Address, (int)reply.RoundtripTime, true),
                    IPStatus.TtlExpired or IPStatus.TimeExceeded => new Hop(ttl, reply.Address, (int)(Environment.TickCount64 - started), false),
                    _ => new Hop(ttl, null, null, false)
                };
            }
            catch (OperationCanceledException) { return; }
            catch (PingException) { hop = new Hop(ttl, null, null, false); }
            found(hop);
            if (hop.Reached) return;
            // 6 silent steps in a row: the rest won't answer either
            silent = hop.Address is null ? silent + 1 : 0;
            if (silent >= 6) return;
        }
    }

    /// <summary>A name's IPv4 and IPv6 addresses from Windows (which asks the network's DNS, the hosts file, and mDNS/LLMNR).</summary>
    public static async Task<IPAddress[]> Addresses(string name, CancellationToken ct)
    {
        try { return await Dns.GetHostAddressesAsync(name, ct); }
        catch (SocketException) { return []; }
    }

    /// <summary>An address's name from DNS (reverse lookup; null if it has none or the lookup fails).</summary>
    public static async Task<string?> DnsName(IPAddress ip)
    {
        try
        {
            var entry = await Dns.GetHostEntryAsync(ip).ConfigureAwait(false);
            return entry.HostName == ip.ToString() ? null : entry.HostName;
        }
        catch (Exception e) when (e is SocketException or ArgumentException) { return null; }
    }
}
