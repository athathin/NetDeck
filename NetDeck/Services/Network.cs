using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NetDeck.Services;

/// <summary>A network this PC is on: its adapter, its own address and mask, the router, its own MAC.</summary>
/// <remarks><paramref name="Index"/> is the adapter's IPv4 interface index (for ARP).</remarks>
internal sealed record LocalNet(string Adapter, IPAddress Address, int Prefix, IPAddress? Gateway, string? Mac, bool Wireless, int Index = 0)
{
    public uint Network => Ip.ToUInt(Address) & Ip.Mask(Prefix);
    public uint Broadcast => Network | ~Ip.Mask(Prefix);
    public string Cidr => $"{Ip.FromUInt(Network)}/{Prefix}";

    /// <summary>The address is on this subnet (ARP reaches it).</summary>
    public bool Contains(IPAddress ip) => (Ip.ToUInt(ip) & Ip.Mask(Prefix)) == Network;
}

/// <summary>IPv4 addresses as numbers (ranges, sorting), and reading the ranges people type.</summary>
internal static class Ip
{
    /// <summary>The most addresses one scan covers (a /20): bigger ranges are refused, not crawled for an hour.</summary>
    public const int MaxAddresses = 4096;

    public static uint ToUInt(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    public static IPAddress FromUInt(uint v) => new([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);

    public static uint Mask(int prefix) => prefix <= 0 ? 0 : uint.MaxValue << (32 - prefix);

    /// <summary>A number to sort "192.168.1.10" after "192.168.1.9" (unparseable ones last).</summary>
    public static uint SortKey(string ip) => IPAddress.TryParse(ip, out var a) && a.AddressFamily == AddressFamily.InterNetwork ? ToUInt(a) : uint.MaxValue;

    /// <summary>
    /// The addresses a scan of <paramref name="net"/> covers: every host of the subnet, but on a bigger one than a /22 only the
    /// /24 around this PC (a /16 is 65 000 addresses).
    /// </summary>
    public static List<IPAddress> Hosts(LocalNet net) => Range(net.Address, net.Prefix < 22 ? 24 : net.Prefix);

    /// <summary>The whole subnet of this PC (toolbar "IP"), up to <see cref="MaxAddresses"/> around this PC.</summary>
    public static List<IPAddress> Subnet(LocalNet net) => Range(net.Address, Math.Max(net.Prefix, 20));

    /// <summary>The class C (/24) around this PC (toolbar "C").</summary>
    public static List<IPAddress> ClassC(LocalNet net) => Range(net.Address, 24);

    /// <summary>Every host address of the /<paramref name="prefix"/> around <paramref name="address"/> (just it on a /31 or /32).</summary>
    private static List<IPAddress> Range(IPAddress address, int prefix)
    {
        if (prefix >= 31) return [address];
        var mask = Mask(prefix);
        var first = (ToUInt(address) & mask) + 1;
        var last = ((ToUInt(address) & mask) | ~mask) - 1;
        var list = new List<IPAddress>((int)(last - first + 1));
        for (var v = first; v <= last; v++) list.Add(FromUInt(v));
        return list;
    }

    /// <summary>
    /// Reads "192.168.1.1-254", "192.168.1.10-192.168.1.40", "10.0.0.0/24" or one address, several split by commas or
    /// spaces. Null and a reason when it can't, or when it's more than <see cref="MaxAddresses"/>.
    /// </summary>
    public static (List<IPAddress>? Hosts, string? Error) ParseRanges(string text)
    {
        var list = new List<IPAddress>();
        var seen = new HashSet<uint>();
        foreach (var raw in text.Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.Trim();
            uint from, to;
            if (part.Contains('/'))
            {
                var bits = part.Split('/');
                if (!TryV4(bits[0], out var b) || !int.TryParse(bits[1], out var prefix) || prefix is < 8 or > 32)
                    return (null, $"\"{part}\" isn't an address with a /8 to /32 mask.");
                var m = Mask(prefix);
                from = b & m;
                to = from | ~m;
                if (prefix < 31) { from++; to--; }
            }
            else if (part.Contains('-'))
            {
                var ends = part.Split('-', 2);
                if (!TryV4(ends[0], out from)) return (null, $"\"{ends[0]}\" isn't an address.");
                if (TryV4(ends[1], out var end)) to = end;
                else if (byte.TryParse(ends[1], out var lastByte)) to = (from & 0xFFFFFF00) | lastByte;
                else return (null, $"\"{ends[1]}\" isn't an address or a last number (0-255).");
                if (to < from) return (null, $"\"{part}\" ends before it starts.");
            }
            else
            {
                if (!TryV4(part, out from)) return (null, $"\"{part}\" isn't an address.");
                to = from;
            }
            if ((long)to - from + 1 + list.Count > MaxAddresses)
                return (null, $"That's more than {MaxAddresses} addresses: scan a smaller range (a /24 is 254).");
            for (var v = from; ; v++)
            {
                if (seen.Add(v)) list.Add(FromUInt(v));
                if (v == to) break;
            }
        }
        return list.Count == 0 ? (null, "Type at least one address or range.") : (list, null);
    }

    private static bool TryV4(string s, out uint value)
    {
        value = 0;
        if (s.Count(c => c == '.') != 3 || !IPAddress.TryParse(s.Trim(), out var a) || a.AddressFamily != AddressFamily.InterNetwork) return false;
        value = ToUInt(a);
        return true;
    }

    /// <summary>"aa-bb-cc..." or "AABBCC..." in any style, as "AA:BB:CC:DD:EE:FF"; null if it isn't six bytes.</summary>
    public static string? NormalMac(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var hex = new string(text.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        if (hex.Length != 12 || text.Count(char.IsLetterOrDigit) != 12) return null;
        if (hex is "000000000000" or "FFFFFFFFFFFF") return null;
        return string.Join(':', Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
    }

    public static byte[] MacBytes(string mac) => mac.Split(':').Select(h => Convert.ToByte(h, 16)).ToArray();

    /// <summary>A MAC the device made up itself (phones' "private Wi-Fi address"): the second hex digit is 2, 6, A or E.</summary>
    public static bool IsRandomMac(string mac) => mac.Length >= 2 && (Convert.ToByte(mac[..2], 16) & 0x02) != 0;
}

internal static class Networks
{
    /// <summary>
    /// The IPv4 networks this PC is on now, the one with a router first (Wi-Fi or cable), leaving out loopback, tunnels,
    /// self-assigned 169.254 addresses and adapters without a router (Hyper-V, VPN-less virtual ones).
    /// </summary>
    public static List<LocalNet> Current()
    {
        var list = new List<LocalNet>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var props = nic.GetIPProperties();
                var gateway = props.GatewayAddresses.Select(g => g.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
                if (gateway is null) continue;
                foreach (var u in props.UnicastAddresses)
                {
                    if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (u.Address.GetAddressBytes() is [169, 254, ..]) continue;
                    var macBytes = nic.GetPhysicalAddress().GetAddressBytes();
                    var mac = macBytes.Length == 6 ? string.Join(':', macBytes.Select(b => b.ToString("X2"))) : null;
                    var index = 0;
                    try { index = props.GetIPv4Properties()?.Index ?? 0; } catch (NetworkInformationException) { }
                    list.Add(new LocalNet(nic.Name, u.Address, u.PrefixLength, gateway, mac, nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211, index));
                }
            }
        }
        catch (Exception e) { Log.Write(e, "Networks"); }
        // cable before Wi-Fi when both are up (Windows prefers it too)
        return list.OrderBy(n => n.Wireless).ToList();
    }

    /// <summary>The Wi-Fi network's name (SSID) from "netsh wlan show interfaces", or null (cable, no Wi-Fi, other language).</summary>
    public static string? WifiName()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("netsh", "wlan show interfaces")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p is null) return null;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            foreach (var line in output.Split('\n'))
            {
                var t = line.Trim();
                if (!t.StartsWith("SSID", StringComparison.Ordinal)) continue;
                var colon = t.IndexOf(':');
                if (colon > 0 && t[..colon].Trim() == "SSID") return t[(colon + 1)..].Trim() is { Length: > 0 } name ? name : null;
            }
        }
        catch (Exception e) { Log.Write(e, "Wi-Fi name"); }
        return null;
    }
}
