using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace NetDeck.Services;

/// <summary>What a device says about itself over UPnP: its friendly name, maker, model and what it is.</summary>
/// <param name="Type">The device type's short name: "MediaRenderer", "InternetGatewayDevice", "Printer", ...</param>
internal sealed record UpnpInfo(string? Name, string? Maker, string? Model, string? Type)
{
    /// <summary>"Samsung QE55Q60" (maker and model, without saying the maker twice).</summary>
    public string? MakerModel => (Maker, Model) switch
    {
        (null, null) => null,
        ({ } m, null) => m,
        (null, { } x) => x,
        ({ } m, { } x) => x.StartsWith(m.Split(' ', ',')[0], StringComparison.OrdinalIgnoreCase) ? x : m + " " + x
    };
}

/// <summary>
/// UPnP discovery (SSDP): one "who's there" (M-SEARCH) to the local multicast group 239.255.255.250:1900, answers from
/// each device with the address of its description (XML on the device itself), read over HTTP. Only descriptions on the
/// device that answered are read, and only inside this network; nothing goes past the router.
/// </summary>
internal static partial class Upnp
{
    private static readonly IPEndPoint Group = new(IPAddress.Parse("239.255.255.250"), 1900);

    /// <summary>The devices that answered within <paramref name="ms"/>, by address, with their descriptions.</summary>
    public static async Task<Dictionary<string, UpnpInfo>> Discover(LocalNet net, int ms, CancellationToken ct)
    {
        var locations = new Dictionary<string, List<Uri>>();
        try
        {
            using var udp = new UdpClient(new IPEndPoint(net.Address, 0));
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, net.Address.GetAddressBytes());
            foreach (var target in new[] { "upnp:rootdevice", "ssdp:all" })
            {
                var search = Encoding.ASCII.GetBytes($"M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: {target}\r\n\r\n");
                await udp.SendAsync(search, Group, ct);
            }
            using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
            window.CancelAfter(ms);
            while (true)
            {
                UdpReceiveResult r;
                try { r = await udp.ReceiveAsync(window.Token); }
                catch (OperationCanceledException) { break; }
                catch (SocketException) { continue; }   // e.g. a port-unreachable from a device
                var from = r.RemoteEndPoint.Address;
                if (!net.Contains(from) || ParseLocation(Encoding.UTF8.GetString(r.Buffer), from) is not { } uri) continue;
                var key = from.ToString();
                if (!locations.TryGetValue(key, out var list)) locations[key] = list = [];
                if (!list.Contains(uri) && list.Count < 4) list.Add(uri);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            Log.Write(e, "UPnP search");
            return [];
        }
        ct.ThrowIfCancellationRequested();

        // the descriptions, a few at a time (local, no proxy, small)
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(2), AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 256 * 1024 };
        var result = new Dictionary<string, UpnpInfo>();
        using var gate = new SemaphoreSlim(8);
        await Task.WhenAll(locations.Select(async pair =>
        {
            await gate.WaitAsync(ct);
            try
            {
                foreach (var uri in pair.Value)
                {
                    try
                    {
                        var xml = await http.GetStringAsync(uri, ct);
                        if (ParseDescription(xml) is { } info)
                        {
                            lock (result) result[pair.Key] = info;
                            break;
                        }
                    }
                    catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException) { }
                }
            }
            finally { gate.Release(); }
        }));
        return result;
    }

    /// <summary>
    /// The description's address from an SSDP answer: the LOCATION header, only plain http and only on the device that
    /// answered (a device pointing elsewhere is ignored).
    /// </summary>
    internal static Uri? ParseLocation(string answer, IPAddress from)
    {
        if (!answer.StartsWith("HTTP/1.", StringComparison.OrdinalIgnoreCase) && !answer.StartsWith("NOTIFY", StringComparison.OrdinalIgnoreCase)) return null;
        var m = LocationLine().Match(answer);
        if (!m.Success || !Uri.TryCreate(m.Groups[1].Value.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp || !IPAddress.TryParse(uri.Host, out var host) || !host.Equals(from)) return null;
        return uri;
    }

    [GeneratedRegex(@"^LOCATION:\s*(\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex LocationLine();

    /// <summary>The root device's friendly name, maker, model and type from a description (no DTDs, any namespace).</summary>
    internal static UpnpInfo? ParseDescription(string xml)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 1_000_000 });
            var doc = XDocument.Load(reader);
            var device = doc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "device");
            if (device is null) return null;
            string? Get(string name) => device.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value is { } v && Clean(v) is { Length: > 0 } c ? c : null;
            var type = Get("deviceType") is { } t && t.Split(':') is { Length: >= 4 } parts ? parts[3] : null;
            var model = Get("modelName");
            if (Get("modelNumber") is { } number && model is not null && !model.Contains(number, StringComparison.OrdinalIgnoreCase) && number.Length <= 24) model += " " + number;
            var info = new UpnpInfo(Get("friendlyName"), Get("manufacturer"), model, type);
            return info.Name is null && info.MakerModel is null ? null : info;
        }
        catch (XmlException) { return null; }
    }

    private static string Clean(string v)
    {
        var s = Regex.Replace(v, @"\s+", " ").Trim();
        return s.Length > 80 ? s[..80] : s;
    }

    /// <summary>
    /// A name a device made up from its make and a serial ("android-3f9a2c1d", "ESP_1A2B3C", "Galaxy-S21-a1b2c3"):
    /// a UPnP friendly name says more.
    /// </summary>
    public static bool Generic(string? name) =>
        name is null || GenericName().IsMatch(name) || HexRun().IsMatch(name);

    [GeneratedRegex(@"^(android|esp|espressif|unknown|localhost|host|device|wlan|dhcp|client|lwip|mxchip|tuya|smart)[-_]?[0-9a-f]*$", RegexOptions.IgnoreCase)]
    private static partial Regex GenericName();

    [GeneratedRegex(@"[0-9a-f]{8,}|[0-9a-f]{2}([-:_]?[0-9a-f]{2}){3,}", RegexOptions.IgnoreCase)]
    private static partial Regex HexRun();
}
