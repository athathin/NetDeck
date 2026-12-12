namespace NetDeck.Services;

/// <summary>What the usual TCP ports are for, and the sets a port scan can check.</summary>
internal static class Ports
{
    public static readonly Dictionary<int, string> Names = new()
    {
        [20] = "FTP data", [21] = "FTP", [22] = "SSH", [23] = "Telnet", [25] = "Mail (SMTP)", [53] = "DNS", [80] = "Web (HTTP)",
        [81] = "Web (HTTP)", [88] = "Kerberos", [110] = "Mail (POP3)", [111] = "RPC portmapper", [119] = "News (NNTP)",
        [135] = "Windows RPC", [139] = "NetBIOS sessions", [143] = "Mail (IMAP)", [161] = "SNMP", [389] = "LDAP",
        [443] = "Web (HTTPS)", [445] = "Shared folders (SMB)", [465] = "Mail (SMTPS)", [515] = "Printing (LPD)",
        [548] = "Apple file sharing", [554] = "Video stream (RTSP)", [587] = "Mail submission", [631] = "Printing (IPP)",
        [873] = "rsync", [993] = "Mail (IMAPS)", [995] = "Mail (POP3S)", [1080] = "SOCKS proxy", [1194] = "OpenVPN",
        [1433] = "SQL Server", [1723] = "VPN (PPTP)", [1883] = "MQTT (smart home)", [1900] = "UPnP", [2049] = "NFS",
        [2375] = "Docker", [3000] = "Web app", [3306] = "MySQL", [3389] = "Remote Desktop", [3689] = "iTunes sharing",
        [5000] = "Web app / UPnP", [5001] = "Web (Synology)", [5009] = "AirPort admin", [5060] = "Phone (SIP)",
        [5353] = "mDNS", [5432] = "PostgreSQL", [5555] = "Android debugging (ADB)", [5900] = "Screen sharing (VNC)",
        [6379] = "Redis", [6466] = "Android TV remote", [6467] = "Android TV remote", [7000] = "AirPlay", [7100] = "AirPlay",
        [8000] = "Web app", [8008] = "Chromecast / web", [8009] = "Chromecast", [8080] = "Web (alt.)", [8081] = "Web (alt.)",
        [8096] = "Jellyfin", [8123] = "Home Assistant", [8200] = "DLNA media", [8443] = "Web (HTTPS alt.)",
        [8554] = "Video stream (RTSP)", [8888] = "Web app", [9000] = "Web app", [9090] = "Web admin", [9100] = "Printing (raw)",
        [9200] = "Elasticsearch", [10000] = "Webmin", [32400] = "Plex", [49152] = "UPnP / Windows", [62078] = "iPhone sync",
    };

    /// <summary>Ports a browser can open (http or https).</summary>
    public static string? WebScheme(int port) => port switch
    {
        443 or 5001 or 8443 => "https",
        80 or 81 or 3000 or 5000 or 8000 or 8008 or 8080 or 8081 or 8096 or 8123 or 8888 or 9000 or 9090 or 10000 or 32400 => "http",
        _ => null
    };

    public static string Name(int port) => Names.TryGetValue(port, out var n) ? n : "";

    /// <summary>The scan choices: the well-known ones above, the first 1024, or all 65 535.</summary>
    public static readonly (string Label, Func<IEnumerable<int>> Ports)[] Sets =
    [
        ("Common ports (" + Names.Count + ")", () => Names.Keys.Order()),
        ("Ports 1–1024", () => Enumerable.Range(1, 1024)),
        ("All ports (1–65535, a few minutes)", () => Enumerable.Range(1, 65535)),
    ];

    /// <summary>Reads "22, 80, 8000-8100"; null when something in it isn't a port or range.</summary>
    public static List<int>? Parse(string text)
    {
        var list = new SortedSet<int>();
        foreach (var raw in text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = raw.Split('-', 2);
            if (!int.TryParse(ends[0], out var a) || a is < 1 or > 65535) return null;
            var b = a;
            if (ends.Length == 2 && (!int.TryParse(ends[1], out b) || b < a || b > 65535)) return null;
            for (var p = a; p <= b; p++) list.Add(p);
        }
        return list.Count == 0 ? null : [.. list];
    }
}
