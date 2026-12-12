using System.Diagnostics.Eventing.Reader;
using System.Text.RegularExpressions;

namespace NetDeck.Services;

/// <summary>A security warning on a network, shown on the Devices page until dismissed (and as a card when it's new).</summary>
internal sealed class Warning
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Net { get; set; } = "";
    public DateTime At { get; set; }
    /// <summary>"router" (its MAC changed), "spoof" (a known device answers for the router), "service" (a known device
    /// offers something new), "conflict" (another device claimed this PC's address).</summary>
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>The device it's about (its id), if any.</summary>
    public string? Device { get; set; }
    /// <summary>Router warnings: the router's new MAC (accepted with "It's my new router").</summary>
    public string? Mac { get; set; }
    public bool Dismissed { get; set; }
}

/// <summary>
/// Security checks, all from what scans already see: the router's MAC changing (a new router, or a device pretending to be
/// it: ARP spoofing), known devices offering new services, and Windows' own record of another device taking this PC's
/// address. Nothing here goes online.
/// </summary>
internal static class Security
{
    /// <summary>Warnings kept per network (oldest dismissed ones go first).</summary>
    private const int Keep = 100;

    /// <summary>
    /// The network a scan is on: the one with this router (<paramref name="key"/> = its MAC, or "gw-" + its address). When
    /// none has it but one looks the same (same Wi-Fi name, or same router address and subnet seen in the last day), the
    /// router's MAC changed: that network is used (its devices, names and history stay) and a warning says so. If the new
    /// MAC is a known device's at another address, that device is answering for the router (spoofing). A phone hotspot
    /// (made-up MACs before and after) just carries on, without a warning.
    /// </summary>
    public static (NetInfo? Info, Warning? Warning) FindNetwork(NetData data, string key, string? routerMac, string? gateway, string? cidr, string? wifi, DateTime now)
    {
        var info = data.Networks.FirstOrDefault(n => n.Router == key);
        if (info is not null || routerMac is null || gateway is null) return (info, null);
        var same = data.Networks
            .Where(n => n.Gateway == gateway && n.Cidr == cidr && (wifi is not null ? (n.Ssid ?? (n.Renamed ? null : n.Name)) == wifi : now - n.LastSeen < TimeSpan.FromDays(1)))
            .OrderByDescending(n => n.LastSeen)
            .FirstOrDefault();
        if (same is null) return (null, null);
        var impostor = data.Devices.FirstOrDefault(d => d.Net == same.Id && d.Mac == routerMac && d.Ip != gateway);
        // a phone's hotspot makes up a new MAC each time it's turned on: one made-up MAC for another is the same hotspot
        if (impostor is null && Ip.IsRandomMac(routerMac) && Ip.NormalMac(same.Router) is { } was && Ip.IsRandomMac(was))
        {
            same.RouterMac = routerMac;
            // the router device carries on under its new MAC (name, star, ... stay; it isn't a "new device" every time)
            if (data.Devices.FirstOrDefault(d => d.Net == same.Id && d.Mac == was) is { } router && data.Devices.All(d => d.Net != same.Id || d.Mac != routerMac))
            {
                router.Id = routerMac;
                router.Mac = routerMac;
            }
            return (same, null);
        }
        var w = impostor is not null
            ? new Warning
            {
                Kind = "spoof",
                Title = "A device is answering for your router",
                Text = $"{impostor.Display} ({impostor.Ip}, {routerMac}) answers for your router's address {gateway}. That is how one device listens in on the others' traffic (ARP spoofing). If you don't know why it would, disconnect it and restart the router.",
                Device = impostor.Id,
                Mac = routerMac
            }
            : new Warning
            {
                Kind = "router",
                Title = "Your router changed",
                Text = $"The router at {gateway} now has the MAC {routerMac} (it was {same.Router}). That's normal after a new or reset router. If you didn't change it, a device may be pretending to be the router.",
                Mac = routerMac
            };
        w.Net = same.Id;
        w.At = now;
        return (same, w);
    }

    /// <summary>A known device offers services it never did before.</summary>
    public static Warning Service(Device d, IReadOnlyList<int> ports, DateTime now) => new()
    {
        Net = d.Net,
        At = now,
        Kind = "service",
        Device = d.Id,
        Title = d.Display + " offers something new",
        Text = $"{string.Join(", ", ports.Select(p => $"{Ports.Name(p)} (port {p})"))} on {d.Ip}: it never did before. Fine if you just turned that on; if not, check what changed on it."
    };

    /// <summary>Another device claimed this PC's address (Windows' event 4199).</summary>
    public static Warning Conflict(string net, string? ip, string? mac, Device? other, DateTime at) => new()
    {
        Net = net,
        At = at,
        Kind = "conflict",
        Device = other?.Id,
        Mac = mac,
        Title = "Another device used this PC's address",
        Text = $"At {Text.Time(at)} {(other is not null ? other.Display + " (" + mac + ")" : mac ?? "a device")} claimed {ip ?? "this PC's address"}. Two devices with one address cut each other off. Usually a device with an address typed in by hand; the router's DHCP settings can fix it."
    };

    /// <summary>
    /// Adds a warning unless the same one is already open (same network, kind, device and MAC; for a router change, or
    /// said in the last day). True when added.
    /// </summary>
    public static bool Add(NetData data, Warning w)
    {
        bool Same(Warning x) => x.Net == w.Net && x.Kind == w.Kind && x.Device == w.Device && x.Mac == w.Mac && (w.Kind != "service" || x.Text == w.Text);
        // an open one already says it; a router change the user dismissed (without accepting it) is said again a day later
        if (data.Warnings.Any(x => Same(x) && (!x.Dismissed || (w.Kind is "router" or "spoof" && w.At - x.At < TimeSpan.FromDays(1)))))
            return false;
        data.Warnings.Add(w);
        var mine = data.Warnings.Where(x => x.Net == w.Net).ToList();
        foreach (var old in mine.Where(x => x.Dismissed).OrderBy(x => x.At).Take(Math.Max(0, mine.Count - Keep)).ToList())
            data.Warnings.Remove(old);
        return true;
    }

    /// <summary>The open warnings of a network, newest first.</summary>
    public static IEnumerable<Warning> Open(NetData data, string net) =>
        data.Warnings.Where(w => w.Net == net && !w.Dismissed).OrderByDescending(w => w.At);

    // ---------- address conflicts of this PC ----------

    /// <summary>
    /// The times since <paramref name="since"/> Windows saw another device claim this PC's address (System log, Tcpip
    /// event 4199, readable without admin rights), with the address and the other device's MAC.
    /// </summary>
    public static List<(DateTime At, string? Ip, string? Mac)> Conflicts(DateTime since)
    {
        var list = new List<(DateTime, string?, string?)>();
        try
        {
            var ms = Math.Clamp((long)(DateTime.Now - since).TotalMilliseconds, 1000, 7L * 24 * 3600 * 1000);
            var query = new EventLogQuery("System", PathType.LogName,
                $"*[System[Provider[@Name='Tcpip'] and EventID=4199 and TimeCreated[timediff(@SystemTime) <= {ms}]]]");
            using var reader = new EventLogReader(query);
            for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
            {
                using (e)
                {
                    string text;
                    try { text = e.FormatDescription() ?? ""; }
                    catch (EventLogException) { text = ""; }
                    text += " " + string.Join(" ", e.Properties.Select(p => p.Value is byte[] b ? Convert.ToHexString(b) : p.Value?.ToString()));
                    var (ip, mac) = ParseConflict(text);
                    var at = e.TimeCreated ?? DateTime.Now;
                    if (at > since) list.Add((at, ip, mac));
                }
            }
        }
        catch (Exception e) { Log.Write(e, "Address conflicts"); }
        return list;
    }

    private static readonly Regex Ipv4 = new(@"\b(?:\d{1,3}\.){3}\d{1,3}\b", RegexOptions.Compiled);
    private static readonly Regex MacText = new(@"\b(?:[0-9A-Fa-f]{2}[-:]){5}[0-9A-Fa-f]{2}\b", RegexOptions.Compiled);

    /// <summary>The address and MAC in the event's text (any Windows language: only the numbers are read).</summary>
    internal static (string? Ip, string? Mac) ParseConflict(string text) =>
        (Ipv4.Match(text) is { Success: true } ip ? ip.Value : null, MacText.Match(text) is { Success: true } mac ? Ip.NormalMac(mac.Value) : null);
}
