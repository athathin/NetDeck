using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NetDeck.Services;

/// <summary>A device NetDeck has seen on one network. Kept (offline) after it leaves, until forgotten.</summary>
internal sealed class Device
{
    /// <summary>Its MAC ("AA:BB:CC:DD:EE:FF"), or "ip:192.168.1.5" for one seen without a MAC (past a router).</summary>
    public string Id { get; set; } = "";
    /// <summary>The network it was seen on (<see cref="NetInfo.Id"/>).</summary>
    public string Net { get; set; } = "";
    public string? Mac { get; set; }
    public string Ip { get; set; } = "";
    /// <summary>The name it gave (mDNS, DNS or NetBIOS).</summary>
    public string? HostName { get; set; }
    public string? Vendor { get; set; }
    /// <summary>The user's own name for it.</summary>
    public string? Name { get; set; }
    /// <summary>The user's choice of kind ("Phone", "TV", ...), "" = guessed (<see cref="Kinds.Guess"/>).</summary>
    public string Kind { get; set; } = "";
    public bool Favorite { get; set; }
    /// <summary>Said to be the user's own (new-device alerts stop for it; new ones are listed under New).</summary>
    public bool Known { get; set; }
    /// <summary>A card when it comes online / goes offline.</summary>
    public bool WatchOnline { get; set; }
    public bool WatchOffline { get; set; }
    /// <summary>This PC itself.</summary>
    public bool Self { get; set; }
    /// <summary>It's the network's router (its address is the gateway's), as of the last scan.</summary>
    public bool Router { get; set; }
    public string Notes { get; set; } = "";
    /// <summary>The user's tags ("IoT", "Work", "Kids"): shown in the list, a filter on the device pages.</summary>
    public List<string> Tags { get; set; } = [];
    /// <summary>The user's own icon (a Segoe Fluent Icons glyph from <see cref="Kinds.Icons"/>), or null = the kind's.</summary>
    public string? Icon { get; set; }
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
    public bool Online { get; set; }
    /// <summary>Last ping time in ms (null: answers ARP only, or offline).</summary>
    public int? Rtt { get; set; }
    /// <summary>Checks in a row it didn't answer (offline after two: one missed answer is normal for sleeping phones).</summary>
    public int Misses { get; set; }
    /// <summary>The common services it offered when last checked (<see cref="Scanner.ServicePorts"/>).</summary>
    public List<int> Ports { get; set; } = [];
    public DateTime? PortsChecked { get; set; }
    /// <summary>The ports asked at that check (Settings › Resources then): only these can be "new" next time.</summary>
    public List<int> PortsAsked { get; set; } = [];
    /// <summary>Every port it has ever offered (a service that comes and goes warns once, not every time).</summary>
    public List<int> SeenPorts { get; set; } = [];
    /// <summary>The person it belongs to (<see cref="Person.Name"/>), or null.</summary>
    public string? Owner { get; set; }
    public DateTime? NameChecked { get; set; }
    /// <summary>What it says about itself over UPnP (kept when it stops answering): friendly name, maker + model, type.</summary>
    public string? UpnpName { get; set; }
    public string? Model { get; set; }
    public string? UpnpType { get; set; }
    /// <summary>The user signed in on it (NetBIOS), as last seen.</summary>
    public string? User { get; set; }
    /// <summary>Its clock when last asked: how far ahead of this PC (seconds), its time zone (minutes from UTC), when.</summary>
    public double? ClockAhead { get; set; }
    public int? ClockZone { get; set; }
    public DateTime? ClockChecked { get; set; }

    /// <summary>Wake-on-LAN can reach it: a real (not phone-made-up) MAC, and not this PC.</summary>
    public bool CanWake => Mac is not null && !Self && !NetDeck.Services.Ip.IsRandomMac(Mac);

    /// <summary>Pinged every minute (its history is finer) and shown first.</summary>
    public bool Watched => Favorite || WatchOnline || WatchOffline || Owner is not null;

    /// <summary>
    /// Its own name, else the name it gives, but a UPnP friendly name ("Living Room TV") beats a made-up one
    /// ("android-3f9a2c1d"), else the maker.
    /// </summary>
    public string Display => Name ?? (Upnp.Generic(HostName) ? UpnpName : null) ?? HostName ?? (Vendor is { } v && v != Vendors.RandomMac ? v : null) ?? (Self ? "This PC" : Router ? "Router" : "Unknown device");

    /// <summary>Its icon: the user's own, else its kind's.</summary>
    public string GlyphNow(string? gateway) => Icon ?? Kinds.Glyph(KindNow(gateway));

    public string KindNow(string? gateway) => Kind.Length > 0 ? Kind : Kinds.Guess(this, gateway);
}

/// <summary>A network NetDeck has scanned (home Wi-Fi, a phone hotspot, ...). Each keeps its own devices.</summary>
internal sealed class NetInfo
{
    /// <summary>The router's MAC, or "gw-" + its address when its MAC is unknown.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The user renamed it (the Wi-Fi name no longer replaces it).</summary>
    public bool Renamed { get; set; }
    public string Cidr { get; set; } = "";
    public string Gateway { get; set; } = "";
    /// <summary>The Wi-Fi name at the last scan (null: cable, or not scanned since 0.4).</summary>
    public string? Ssid { get; set; }
    /// <summary>The router's MAC when it isn't <see cref="Id"/> any more (a new router the user accepted).</summary>
    public string? RouterMac { get; set; }

    /// <summary>What identifies the router now: its accepted MAC, else the id (its MAC, or "gw-" + address).</summary>
    [JsonIgnore]
    public string Router => RouterMac ?? Id;
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
    /// <summary>Its first scan is done: devices found after it are new (before, everything found was simply learnt).</summary>
    public bool Learned { get; set; }
}

internal sealed class NetData
{
    public List<NetInfo> Networks { get; set; } = [];
    public List<Device> Devices { get; set; } = [];
    public List<Person> People { get; set; } = [];
    public List<Warning> Warnings { get; set; } = [];
    /// <summary>Windows' address-conflict events are read from here on.</summary>
    public DateTime? ConflictsChecked { get; set; }
    /// <summary>Saved sets of computers to wake together (by MAC, any network).</summary>
    public List<WakeGroup> WakeGroups { get; set; } = [];
}

/// <summary>The devices and networks (devices.json). Changed only on the window's thread; saved right after each change.</summary>
internal static class Inventory
{
    public static NetData Data { get; private set; } = new();

    /// <summary>The network scanned last (the one the window shows), or null before any scan.</summary>
    public static NetInfo? Current { get; set; }

    /// <summary>Raised after every change (redraws).</summary>
    public static event Action? Changed;

    public static IEnumerable<Device> OnCurrent => Current is { } n ? Data.Devices.Where(d => d.Net == n.Id) : [];

    public static Device? Find(string id) => Current is { } n ? Data.Devices.FirstOrDefault(d => d.Net == n.Id && d.Id == id) : null;

    public static void Load()
    {
        try
        {
            if (File.Exists(Paths.Devices))
                Data = JsonSerializer.Deserialize<NetData>(File.ReadAllText(Paths.Devices)) ?? new NetData();
        }
        catch (Exception e)
        {
            Log.Write(e, "Devices");
            // a broken file is put aside, never overwritten
            try { File.Copy(Paths.Devices, Paths.Devices + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true); } catch { }
            Data = new NetData();
        }
        // the network seen last, until a scan says where this PC is now
        Current = Data.Networks.OrderByDescending(n => n.LastSeen).FirstOrDefault();
    }

    /// <summary>Changes something, saves, and tells the window.</summary>
    public static void Change(Action? change = null)
    {
        change?.Invoke();
        Save();
        Changed?.Invoke();
    }

    public static void Save()
    {
        try { Paths.WriteAtomic(Paths.Devices, JsonSerializer.Serialize(Data, Paths.Json)); }
        catch (Exception e) { Log.Write(e, "Save devices"); }
    }

    /// <summary>Tests start from nothing.</summary>
    internal static void Reset()
    {
        Data = new NetData();
        Current = null;
    }
}

/// <summary>One device found by a check: where, its MAC, ping time, and the name/services when they were asked for.</summary>
internal sealed record Found(string Ip, string? Mac, int? Rtt, bool Self = false, string? HostName = null, List<int>? Ports = null)
{
    /// <summary>The ports that were asked (with <see cref="Ports"/>).</summary>
    public List<int>? Asked { get; init; }
    public string? User { get; init; }
    /// <summary>The device's clock: seconds ahead of this PC and its time zone (when asked and it answered).</summary>
    public (double Ahead, int? Zone)? Clock { get; init; }
}

/// <summary>What a check changed: devices never seen before, ones that came online, ones that went offline.</summary>
internal sealed record Changes(List<Device> New, List<Device> Up, List<Device> Down)
{
    /// <summary>Known devices offering services they never did before (only ports asked both times count).</summary>
    public List<(Device Device, List<int> Ports)> Services { get; } = [];
}

/// <summary>Folding a check's results into the device list (no Windows calls: tested on its own).</summary>
internal static class Merge
{
    /// <summary>Missed checks in a row before a device counts as offline.</summary>
    public const int MissesToOffline = 2;

    /// <summary>
    /// A full scan of <paramref name="net"/>: updates or adds every device found; those not found miss a check. On a
    /// network's first scan everything found is taken as known (no alerts for the devices that were always there).
    /// </summary>
    public static Changes Scan(NetData data, NetInfo net, IReadOnlyList<Found> found, DateTime now)
    {
        var changes = new Changes([], [], []);
        var seen = new HashSet<string>();
        foreach (var f in found)
        {
            var d = Upsert(data, net, f, now, changes);
            seen.Add(d.Id);
        }
        foreach (var d in data.Devices.Where(d => d.Net == net.Id && !seen.Contains(d.Id))) Missed(d, changes);
        net.Learned = true;
        net.LastSeen = now;
        return changes;
    }

    /// <summary>
    /// A ping round of some devices (<paramref name="asked"/>, by id): those in <paramref name="found"/> answered, the
    /// rest miss a check. Never adds devices.
    /// </summary>
    public static Changes Pings(NetData data, NetInfo net, IReadOnlyCollection<string> asked, IReadOnlyList<Found> found, DateTime now)
    {
        var changes = new Changes([], [], []);
        foreach (var id in asked)
        {
            var d = data.Devices.FirstOrDefault(x => x.Net == net.Id && x.Id == id);
            if (d is null) continue;
            var f = found.FirstOrDefault(x => (x.Mac ?? "ip:" + x.Ip) == id || (d.Mac is null && x.Ip == d.Ip));
            if (f is null) Missed(d, changes);
            else Answered(d, f, now, changes);
        }
        return changes;
    }

    private static Device Upsert(NetData data, NetInfo net, Found f, DateTime now, Changes changes)
    {
        var id = f.Mac ?? "ip:" + f.Ip;
        var d = data.Devices.FirstOrDefault(x => x.Net == net.Id && x.Id == id);
        if (d is null)
        {
            // a device seen before without its MAC (an earlier scan from past the router) is the same one, now with it
            var byIp = f.Mac is null ? null : data.Devices.FirstOrDefault(x => x.Net == net.Id && x.Id == "ip:" + f.Ip);
            if (byIp is not null) data.Devices.Remove(byIp);
            d = new Device
            {
                Id = id,
                Net = net.Id,
                Mac = f.Mac,
                FirstSeen = now,
                Known = !net.Learned || f.Self || byIp?.Known == true,
                Self = f.Self,
                Name = byIp?.Name,
                Kind = byIp?.Kind ?? "",
                Favorite = byIp?.Favorite ?? false,
                Notes = byIp?.Notes ?? "",
            };
            data.Devices.Add(d);
            if (!d.Known) changes.New.Add(d);
        }
        d.Ip = f.Ip;
        d.Vendor = Vendors.Of(d.Mac) ?? d.Vendor;
        if (f.HostName is not null) d.HostName = f.HostName;
        if (f.Ports is not null)
        {
            // new services: asked last time and this time, never seen on it before (switching a check on in Settings,
            // or a port that comes and goes, doesn't warn)
            if (d.PortsChecked is not null && d.Known && !d.Self)
            {
                var fresh = f.Ports.Where(p => d.PortsAsked.Contains(p) && !d.Ports.Contains(p) && !d.SeenPorts.Contains(p)).ToList();
                if (fresh.Count > 0) changes.Services.Add((d, fresh));
            }
            d.SeenPorts = d.SeenPorts.Union(d.Ports).Union(f.Ports).Order().ToList();
            d.Ports = f.Ports;
            d.PortsChecked = now;
            d.PortsAsked = f.Asked ?? [];
        }
        if (f.Self) d.Self = true;
        if (f.User is not null) d.User = f.User;
        if (f.Clock is { } clock)
        {
            d.ClockAhead = clock.Ahead;
            d.ClockZone = clock.Zone;
            d.ClockChecked = now;
        }
        Answered(d, f, now, changes);
        return d;
    }

    private static void Answered(Device d, Found f, DateTime now, Changes changes)
    {
        var was = d.Online;
        d.Online = true;
        d.Misses = 0;
        d.LastSeen = now;
        d.Rtt = f.Rtt;
        // a brand-new device isn't also "came online"
        if (!was && d.FirstSeen != now) changes.Up.Add(d);
    }

    private static void Missed(Device d, Changes changes)
    {
        d.Rtt = null;
        if (!d.Online) return;
        d.Misses++;
        if (d.Misses < MissesToOffline) return;
        d.Online = false;
        changes.Down.Add(d);
    }
}
