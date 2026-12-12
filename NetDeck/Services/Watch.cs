using System.Net;

namespace NetDeck.Services;

/// <summary>
/// Runs the checks: a full scan (every few minutes, when the network changes, or when asked) and a ping round of the
/// watched devices (every minute). Started and finished on the window's thread, so the device list is only changed there;
/// the network work itself runs on the thread pool.
/// </summary>
internal static class Watch
{
    public static bool Scanning { get; private set; }
    /// <summary>Addresses asked so far / in all, while scanning.</summary>
    public static int Done { get; private set; }
    public static int Total { get; private set; }
    public static DateTime? LastScan { get; private set; }
    /// <summary>Why the last scan couldn't run (no network, a bad range), or null.</summary>
    public static string? Problem { get; private set; }
    /// <summary>The network this PC is on, as of the last scan.</summary>
    public static LocalNet? Net { get; private set; }
    private static DateTime _lastUpnp = DateTime.MinValue;

    /// <summary>Scanning started, moved on or finished (on the window's thread).</summary>
    public static event Action? StateChanged;
    /// <summary>A check found new devices or devices that came or went.</summary>
    public static event Action<Changes>? Changed;
    /// <summary>A scan raised new security warnings.</summary>
    public static event Action<List<Warning>>? Warned;

    private static CancellationTokenSource? _cts;
    private static TaskCompletionSource? _pause;

    /// <summary>The running scan is paused (toolbar Pause): no new addresses are asked until Resume.</summary>
    public static bool ScanPaused => _pause is not null;

    public static void PauseScan()
    {
        if (!Scanning || _pause is not null) return;
        _pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        StateChanged?.Invoke();
    }

    public static void ResumeScan()
    {
        if (_pause is not { } gate) return;
        _pause = null;
        gate.TrySetResult();
        StateChanged?.Invoke();
    }

    /// <summary>Stops the running scan (toolbar Stop); what it found so far is dropped, the list stays as it was.</summary>
    public static void StopScan()
    {
        if (!Scanning) return;
        _stopped = true;
        _cts?.Cancel();
        ResumeScan();
    }

    private static bool _stopped;
    private static bool _pinging;
    private static DateTime _lastRaise;

    /// <summary>Stops a running scan (exit).</summary>
    public static void Cancel() => _cts?.Cancel();

    /// <summary>
    /// Scans the network. <paramref name="thorough"/> (asked by the user) asks every device's name and services again;
    /// background scans ask them only of new devices and once an hour.
    /// </summary>
    /// <remarks><paramref name="only"/>: these addresses instead of the network or the Settings range (File › Scan from file).</remarks>
    public static async Task Scan(bool thorough, List<IPAddress>? only = null)
    {
        if (Scanning) return;
        Scanning = true;
        Done = Total = 0;
        Problem = null;
        _stopped = false;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        StateChanged?.Invoke();
        try
        {
            var nets = await Task.Run(Networks.Current, ct);
            var net = nets.FirstOrDefault();
            var range = Store.Current.Range.Trim();
            List<IPAddress> hosts;
            if (only is { Count: > 0 }) hosts = only;
            else if (range.Length > 0)
            {
                var (h, error) = Ip.ParseRanges(range);
                if (h is null) { Problem = "The range in Settings can't be read: " + error; return; }
                hosts = h;
            }
            else if (net is null) { Problem = "This PC isn't connected to a network."; Net = null; return; }
            else hosts = Ip.Hosts(net);
            Net = net;

            var (routerMac, wifi) = await Task.Run(() => Identify(net), ct);
            var key = net?.Gateway is { } gw ? routerMac ?? "gw-" + gw : "custom";
            var now = DateTime.Now;
            var warnings = new List<Warning>();
            // the router's MAC changed: the same network (its devices stay), with a warning
            var (info, routerWarning) = Security.FindNetwork(Inventory.Data, key, routerMac, net?.Gateway?.ToString(), net?.Cidr, wifi, now);
            if (routerWarning is not null && Security.Add(Inventory.Data, routerWarning)) warnings.Add(routerWarning);
            if (info is null)
            {
                info = new NetInfo { Id = key, FirstSeen = now, Name = wifi ?? (net is null ? "Custom range" : "Network " + net.Cidr) };
                Inventory.Data.Networks.Add(info);
            }
            else if (!info.Renamed && wifi is not null) info.Name = wifi;
            var netId = info.Id;
            info.Cidr = net?.Cidr ?? range;
            info.Gateway = net?.Gateway?.ToString() ?? "";
            info.Ssid = wifi;
            if (Inventory.Current?.Id != info.Id)
            {
                Inventory.Current = info;
                Inventory.Change();
            }

            Total = hosts.Count;
            StateChanged?.Invoke();
            var progress = new Progress<int>(n =>
            {
                Done = n;
                // a redraw at most every 150 ms, not 254 of them
                if ((DateTime.Now - _lastRaise).TotalMilliseconds < 150 && n < Total) return;
                _lastRaise = DateTime.Now;
                StateChanged?.Invoke();
            });
            var s = Store.Current;
            var pace = Scanner.Pace.Of(s);
            var servicePorts = Scanner.ServicePorts(s);
            var charset = Scanner.NetBiosCharset(s.NetBiosCodePage);
            // UPnP: asked while the sweep runs, on scans that ask names (a user scan, or hourly)
            var askUpnp = s.CheckUpnp && net is not null && (thorough || DateTime.Now - _lastUpnp > TimeSpan.FromHours(1));
            var upnpTask = askUpnp ? Upnp.Discover(net!, 3000, ct) : Task.FromResult(new Dictionary<string, UpnpInfo>());
            var hits = await Scanner.Sweep(hosts, net, pace, progress, ct, () => _pause?.Task ?? Task.CompletedTask);

            // names and services: of new devices, those not asked for an hour, or all of them when asked by the user
            var known = Inventory.Data.Devices.Where(d => d.Net == netId).ToDictionary(d => d.Id);
            var stamp = DateTime.Now;
            bool Due(DateTime? last) => thorough || last is null || stamp - last.Value > TimeSpan.FromHours(1);
            var asked = new HashSet<string>();
            var found = await Task.WhenAll(hits.Select(h => Task.Run(async () =>
            {
                var id = h.Mac ?? "ip:" + h.Ip;
                known.TryGetValue(id, out var d);
                var self = net is not null && h.Ip.Equals(net.Address);
                string? name = null, user = null;
                List<int>? ports = null;
                (double, int?)? clock = null;
                var due = d is null || Due(d.NameChecked);
                if (self) name = Environment.MachineName;
                else if (due)
                {
                    (name, user) = await Scanner.Name(h.Ip, pace, charset, s.CheckUser, ct);
                    lock (asked) asked.Add(id);
                }
                if (d is null || Due(d.PortsChecked))
                    ports = await Scanner.OpenPorts(h.Ip, servicePorts, pace.PortMs, null, ct);
                // the clock: Windows PCs and Samba (shared folders), when asked for in Settings › Resources
                if (s.CheckClock && !self && due && (ports ?? d?.Ports ?? []).Contains(445))
                {
                    var asked2 = DateTime.UtcNow;
                    if (await Task.Run(() => Scanner.Clock(h.Ip.ToString()), ct) is { } c)
                        clock = ((c.Utc - asked2).TotalSeconds, c.ZoneMinutes);
                }
                return new Found(h.Ip.ToString(), h.Mac, h.Rtt, self, name, ports) { Asked = ports is null ? null : servicePorts, User = user, Clock = clock };
            }, ct)));

            var upnp = await upnpTask;
            if (askUpnp) _lastUpnp = DateTime.Now;
            now = DateTime.Now;
            var changes = Merge.Scan(Inventory.Data, info, found, now);
            foreach (var d in Inventory.Data.Devices.Where(d => d.Net == netId && d.Online))
                if (upnp.TryGetValue(d.Ip, out var said))
                {
                    d.UpnpName = said.Name ?? d.UpnpName;
                    d.Model = said.MakerModel ?? d.Model;
                    d.UpnpType = said.Type ?? d.UpnpType;
                }
            foreach (var d in Inventory.Data.Devices.Where(d => d.Net == netId))
            {
                if (asked.Contains(d.Id)) d.NameChecked = now;
                d.Router = info.Gateway.Length > 0 && d.Ip == info.Gateway && d.Online;
            }
            History.Scan(netId, Inventory.Data.Devices.Where(d => d.Net == netId && d.Online && d.Misses == 0), now);

            // security: new services on known devices, and devices that claimed this PC's address (Windows' own log)
            foreach (var (device, ports) in changes.Services)
            {
                var w = Security.Service(device, ports, now);
                if (Security.Add(Inventory.Data, w)) warnings.Add(w);
            }
            var since = Inventory.Data.ConflictsChecked ?? now.AddHours(-1);
            foreach (var (at, ip, mac) in await Task.Run(() => Security.Conflicts(since)))
            {
                var other = mac is null ? null : Inventory.Data.Devices.FirstOrDefault(d => d.Net == netId && d.Mac == mac);
                var w = Security.Conflict(netId, ip, mac, other, at);
                if (Security.Add(Inventory.Data, w)) warnings.Add(w);
            }
            Inventory.Data.ConflictsChecked = now;
            LastScan = now;
            Inventory.Change();
            Changed?.Invoke(changes);
            if (warnings.Count > 0) Warned?.Invoke(warnings);
        }
        catch (OperationCanceledException) { if (_stopped) Problem = "Scan stopped."; }
        catch (Exception e)
        {
            Log.Write(e, "Scan");
            Problem = "The scan failed: " + e.Message;
        }
        finally
        {
            ResumeScan();
            _cts?.Dispose();
            _cts = null;
            Scanning = false;
            StateChanged?.Invoke();
        }
    }

    /// <summary>The router's MAC (null: none, or it didn't answer) and the Wi-Fi name.</summary>
    private static (string? RouterMac, string? Wifi) Identify(LocalNet? net)
    {
        if (net?.Gateway is not { } gw) return (null, null);
        return (Scanner.Arp(gw, net.Index), net.Wireless ? Wifi.Name() ?? Networks.WifiName() : null);
    }

    /// <summary>Pings the favorites and watched devices of the current network (skipped while a scan runs).</summary>
    public static async Task PingWatched()
    {
        if (Scanning || _pinging || Inventory.Current is not { } info) return;
        var devices = Inventory.OnCurrent.Where(d => d.Watched && !d.Self).ToList();
        if (devices.Count == 0) return;
        _pinging = true;
        try
        {
            var net = Net;
            var found = await Task.WhenAll(devices.Select(d => Task.Run(async () =>
            {
                if (!IPAddress.TryParse(d.Ip, out var ip)) return null;
                var (mac, rtt) = await Scanner.Probe(ip, net, 1000);
                // the address now belongs to another device: this one didn't answer
                if (mac is not null && d.Mac is not null && mac != d.Mac) return null;
                return mac is null && rtt is null ? null : new Found(d.Ip, mac ?? d.Mac, rtt);
            })));
            if (Scanning || Inventory.Current?.Id != info.Id) return;
            var now = DateTime.Now;
            var changes = Merge.Pings(Inventory.Data, info, devices.Select(d => d.Id).ToList(), found.OfType<Found>().ToList(), now);
            History.Pings(info.Id, devices, now);
            Inventory.Change();
            Changed?.Invoke(changes);
        }
        catch (Exception e) { Log.Write(e, "Pings"); }
        finally { _pinging = false; }
    }
}
