using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NetDeck.Services;

/// <summary>
/// File › Save as (the list as CSV, HTML or XML), File › Save / Load favorites, and File › Scan from file (the addresses
/// in a text or XML file). Advanced IP Scanner's XML exports and favorites load too.
/// </summary>
internal static class Export
{
    /// <summary>A row of the export: the columns as the list shows them.</summary>
    private static string[] Header => ["Status", "Name", "Address", "MAC", "Maker", "Kind", "Its name", "User", "Services", "Ping (ms)", "Last seen", "Favorite", "Notes"];

    private static string[] Row(Device d, string? gateway) =>
    [
        d.Online ? "Online" : "Offline", d.Display, d.Ip, d.Mac ?? "", d.Vendor ?? "", d.KindNow(gateway), d.HostName ?? "", d.User ?? "",
        string.Join(" ", d.Ports.Select(p => p.ToString(CultureInfo.InvariantCulture))), d.Rtt?.ToString(CultureInfo.InvariantCulture) ?? "",
        d.LastSeen.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), d.Favorite ? "yes" : "", d.Notes
    ];

    /// <summary>Writes <paramref name="devices"/> to <paramref name="path"/>; the format follows the extension (.csv, .html/.htm, .xml).</summary>
    public static void Save(string path, IReadOnlyList<Device> devices, string? gateway, string network)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var text = ext switch
        {
            ".html" or ".htm" => Html(devices, gateway, network),
            ".xml" => Xml(devices, gateway, network),
            _ => Csv(devices, gateway)
        };
        // CSV with a BOM, so Excel reads names with accents right
        File.WriteAllText(path, text, ext == ".csv" ? new UTF8Encoding(true) : new UTF8Encoding(false));
    }

    internal static string Csv(IReadOnlyList<Device> devices, string? gateway)
    {
        static string Cell(string v) => v.IndexOfAny([',', '"', '\n', '\r', ';']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", Header.Select(Cell)));
        foreach (var d in devices) sb.AppendLine(string.Join(",", Row(d, gateway).Select(Cell)));
        return sb.ToString();
    }

    internal static string Html(IReadOnlyList<Device> devices, string? gateway, string network)
    {
        static string E(string v) => WebUtility.HtmlEncode(v);
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>NetDeck · ").Append(E(network)).Append("</title><style>")
          .Append("body{font-family:Segoe UI,sans-serif;margin:24px;color:#222}h1{font-size:20px}p{color:#666}")
          .Append("table{border-collapse:collapse;font-size:13px}th,td{border:1px solid #ccc;padding:4px 8px;text-align:left}")
          .Append("th{background:#eee}tr.off td{color:#888}</style></head><body>")
          .Append("<h1>").Append(E(network)).Append("</h1><p>").Append(devices.Count).Append(" devices · ")
          .Append(E(DateTime.Now.ToString("f", CultureInfo.CurrentCulture))).Append(" · NetDeck</p><table><tr>");
        foreach (var h in Header) sb.Append("<th>").Append(E(h)).Append("</th>");
        sb.Append("</tr>");
        foreach (var d in devices)
        {
            sb.Append(d.Online ? "<tr>" : "<tr class=\"off\">");
            foreach (var c in Row(d, gateway)) sb.Append("<td>").Append(E(c)).Append("</td>");
            sb.Append("</tr>");
        }
        sb.Append("</table></body></html>");
        return sb.ToString();
    }

    internal static string Xml(IReadOnlyList<Device> devices, string? gateway, string network)
    {
        var root = new XElement("netdeck", new XAttribute("network", network), new XAttribute("saved", DateTime.Now.ToString("s", CultureInfo.InvariantCulture)));
        foreach (var d in devices)
            root.Add(new XElement("device",
                new XAttribute("status", d.Online ? "online" : "offline"),
                new XAttribute("name", d.Display),
                new XAttribute("ip", d.Ip),
                new XAttribute("mac", d.Mac ?? ""),
                new XAttribute("manufacturer", d.Vendor ?? ""),
                new XAttribute("kind", d.KindNow(gateway)),
                new XAttribute("hostname", d.HostName ?? ""),
                new XAttribute("user", d.User ?? ""),
                new XAttribute("ports", string.Join(" ", d.Ports)),
                new XAttribute("favorite", d.Favorite ? "1" : "0"),
                new XAttribute("comment", d.Notes)));
        return new XDocument(new XDeclaration("1.0", "utf-8", null), root).ToString();
    }

    // ---------- favorites ----------

    /// <summary>One remembered favorite: enough to find it again (MAC, else address) and to wake it.</summary>
    internal sealed record Favorite(string? Mac, string Ip, string? Name, string? Kind, string? Notes);

    public static void SaveFavorites(string path, IEnumerable<Device> devices) =>
        File.WriteAllText(path, JsonSerializer.Serialize(
            devices.Select(d => new Favorite(d.Mac, d.Ip, d.Name ?? d.HostName, d.Kind.Length > 0 ? d.Kind : null, d.Notes.Length > 0 ? d.Notes : null)).ToList(),
            Paths.Json));

    /// <summary>
    /// Reads favorites from NetDeck's own .json, or any XML with one element per device carrying ip/mac (and name,
    /// comment) attributes or child elements: Advanced IP Scanner's exports and NetDeck's own XML.
    /// </summary>
    public static List<Favorite> ReadFavorites(string path)
    {
        var text = File.ReadAllText(path);
        if (text.TrimStart().StartsWith('['))
            return JsonSerializer.Deserialize<List<Favorite>>(text) ?? [];
        var doc = XDocument.Parse(text);
        var list = new List<Favorite>();
        foreach (var e in doc.Descendants())
        {
            string? Get(params string[] names)
            {
                foreach (var n in names)
                {
                    var v = e.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(n, StringComparison.OrdinalIgnoreCase))?.Value
                         ?? e.Elements().FirstOrDefault(c => c.Name.LocalName.Equals(n, StringComparison.OrdinalIgnoreCase) && !c.HasElements)?.Value;
                    if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
                }
                return null;
            }
            var ip = Get("ip", "address");
            if (ip is null || !IPAddress.TryParse(ip, out _)) continue;
            var mac = Ip.NormalMac(Get("mac", "mac_address"));
            if (list.Any(f => f.Ip == ip && f.Mac == mac)) continue;
            var name = Get("alias", "name", "hostname");
            if (name is not null && IPAddress.TryParse(name, out _)) name = null;
            list.Add(new Favorite(mac, ip, name, Get("kind"), Get("comment", "notes")));
        }
        return list;
    }

    /// <summary>
    /// Adds the favorites to <paramref name="net"/>: an existing device (same MAC, else same address without a MAC) is
    /// starred and gets the name and notes if it has none; one never seen is added offline, so it can be woken.
    /// </summary>
    public static (int Starred, int Added) LoadFavorites(NetData data, NetInfo net, IEnumerable<Favorite> favorites, DateTime now)
    {
        int starred = 0, added = 0;
        foreach (var f in favorites)
        {
            var d = data.Devices.FirstOrDefault(x => x.Net == net.Id && (f.Mac is not null ? x.Mac == f.Mac : x.Ip == f.Ip && x.Mac is null));
            if (d is null)
            {
                d = new Device
                {
                    Id = f.Mac ?? "ip:" + f.Ip,
                    Net = net.Id,
                    Mac = f.Mac,
                    Ip = f.Ip,
                    Vendor = Vendors.Of(f.Mac),
                    Known = true,
                    FirstSeen = now,
                    LastSeen = now,
                };
                data.Devices.Add(d);
                added++;
            }
            else starred++;
            d.Favorite = true;
            d.Known = true;
            d.Name ??= f.Name;
            if (d.Kind.Length == 0 && f.Kind is { } k && Kinds.All.Contains(k)) d.Kind = k;
            if (d.Notes.Length == 0 && f.Notes is { } n) d.Notes = n;
        }
        return (starred, added);
    }

    // ---------- scan from file ----------

    /// <summary>
    /// The addresses in a file: a text file of ranges (one per line or comma-separated, like Settings' range; # starts a
    /// comment), or an XML file whose devices have ip attributes. A reason when nothing in it can be scanned.
    /// </summary>
    public static (List<IPAddress>? Hosts, string? Error) ReadTargets(string path)
    {
        var text = File.ReadAllText(path);
        string ranges;
        if (text.TrimStart().StartsWith('<'))
        {
            try { ranges = string.Join(",", ReadFavorites(path).Select(f => f.Ip)); }
            catch (Exception e) { return (null, "The XML can't be read: " + e.Message); }
        }
        else
            ranges = string.Join(",", text.Split('\n').Select(l => l.Split('#')[0].Trim()).Where(l => l.Length > 0));
        // stray words (host names, labels) are left out rather than failing the whole file
        var parts = Regex.Split(ranges, @"[,;\s]+").Where(p => p.Length > 0 && Ip.ParseRanges(p).Hosts is not null);
        var list = parts.ToList();
        if (list.Count == 0) return (null, "No addresses or ranges found in that file.");
        return Ip.ParseRanges(string.Join(",", list));
    }
}
