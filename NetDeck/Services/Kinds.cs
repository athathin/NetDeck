namespace NetDeck.Services;

/// <summary>Kinds of device, their icons, and a guess at a device's kind from its name, maker and services.</summary>
internal static class Kinds
{
    public static readonly string[] All = ["Phone", "Tablet", "Laptop", "Computer", "TV", "Router", "Printer", "Speaker", "Console", "Camera", "Smart home", "Server", "Device"];

    /// <summary>Each kind's icon (Segoe Fluent Icons).</summary>
    private static readonly (string Kind, string Glyph)[] KindGlyphs =
    [
        ("Phone", "\uE8EA"), ("Tablet", "\uE70A"), ("Laptop", "\uE7F8"), ("Computer", "\uE977"), ("TV", "\uE7F4"),
        ("Router", "\uE968"), ("Printer", "\uE749"), ("Speaker", "\uE7F5"), ("Console", "\uE7FC"), ("Camera", "\uE722"),
        ("Smart home", "\uE80F"), ("Server", "\uEDA2"),
    ];

    /// <summary>The icon for a kind ("This PC" is a computer; unknown kinds get a generic device).</summary>
    public static string Glyph(string kind) =>
        KindGlyphs.FirstOrDefault(k => k.Kind == (kind == "This PC" ? "Computer" : kind)).Glyph ?? "\uE703";

    /// <summary>Icons a device can be given instead of its kind's: the kinds' own, then some more.</summary>
    public static readonly (string Name, string Glyph)[] Icons =
    [
        .. KindGlyphs.Select(k => (k.Kind switch { "Console" => "Game", "Smart home" => "Home", _ => k.Kind }, k.Glyph)),
        ("Light", "\uEA80"), ("Power", "\uE7E8"), ("Lightning", "\uE945"), ("Car", "\uE804"), ("Robot", "\uE99A"),
        ("Heart", "\uEB51"), ("Work", "\uE821"), ("Folder", "\uE8B7"), ("World", "\uE909"), ("Flag", "\uE7C1"),
    ];

    private static readonly (string Kind, string[] Words)[] NameWords =
    [
        ("Tablet", ["ipad", "galaxy-tab", "galaxytab", "tablet", "kindle", "-tab-", "mediapad", "matepad"]),
        ("Phone", ["iphone", "android", "galaxy", "pixel", "redmi", "poco", "oneplus", "huawei", "honor", "oppo", "vivo", "realme", "motorola", "moto-", "nokia", "phone", "xperia"]),
        ("Laptop", ["macbook", "laptop", "notebook", "thinkpad", "surface", "zenbook", "vivobook", "ideapad", "chromebook"]),
        ("TV", ["tv", "bravia", "roku", "chromecast", "firestick", "fire-tv", "shield", "webos", "tizen", "apple-tv", "appletv"]),
        ("Printer", ["printer", "laserjet", "officejet", "deskjet", "envy", "epson", "canon", "brother", "mfc-", "dcp-", "kyocera"]),
        ("Speaker", ["echo", "alexa", "sonos", "homepod", "google-home", "nest-mini", "nest-audio", "speaker", "soundbar"]),
        ("Console", ["playstation", "ps4", "ps5", "xbox", "nintendo", "switch"]),
        ("Camera", ["cam", "hikvision", "dahua", "reolink", "wyze", "ring-", "doorbell"]),
        ("Server", ["synology", "diskstation", "qnap", "nas", "server", "raspberrypi", "truenas", "unraid", "homeassistant"]),
        ("Computer", ["desktop-", "pc", "imac", "workstation"]),
    ];

    private static readonly (string Kind, string[] Words)[] MakerWords =
    [
        ("Printer", ["seiko epson", "canon", "brother industries", "lexmark", "kyocera", "xerox", "ricoh"]),
        ("Console", ["sony interactive", "nintendo", "microsoft corporation xbox"]),
        ("Speaker", ["sonos", "amazon technologies", "bose"]),
        ("TV", ["roku", "lg electronics", "tcl", "hisense", "vizio", "sharp", "philips tv", "tp vision"]),
        ("Camera", ["hikvision", "dahua", "reolink", "wyze", "axis communications"]),
        ("Smart home", ["espressif", "tuya", "shelly", "allterco", "signify", "philips lighting", "lifx", "ikea", "ecobee", "nest labs", "itead", "broadlink", "meross", "wiz", "govee", "xiaomi communications"]),
        ("Server", ["synology", "qnap", "raspberry pi", "western digital"]),
        ("Computer", ["intel", "realtek", "micro-star", "gigabyte", "dell", "lenovo", "hewlett packard", "hp inc", "liteon", "azurewave", "giga-byte", "asrock", "elitegroup"]),
    ];

    /// <summary>
    /// A guess: this PC; the router (it's the gateway); what it says over UPnP; words in its name ("Annas-iPhone", "LGwebOSTV"); its maker; its
    /// services (Remote Desktop or shared folders = a computer, printing ports = a printer); a made-up MAC = most likely a
    /// phone. Else "Device".
    /// </summary>
    public static string Guess(Device d, string? gateway)
    {
        if (d.Self) return "This PC";
        if (gateway is not null && d.Ip == gateway) return "Router";
        // what the device says it is over UPnP beats guessing from a name
        if (UpnpKind(d) is { } said) return said;
        var name = (d.HostName ?? "").ToLowerInvariant();
        foreach (var (kind, words) in NameWords)
            if (words.Any(w => Has(name, w))) return kind;
        if (d.Ports.Contains(9100) || d.Ports.Contains(631)) return "Printer";
        var maker = (d.Vendor ?? "").ToLowerInvariant();
        if (maker.StartsWith("apple", StringComparison.Ordinal)) return d.Ports.Contains(445) || d.Ports.Contains(22) ? "Laptop" : "Phone";
        if (maker.Contains("samsung") || maker.Contains("xiaomi") || maker.Contains("oneplus") || maker.Contains("oppo") || maker.Contains("vivo mobile") || maker.Contains("motorola mobility") || maker.Contains("google"))
            return d.Ports.Count == 0 ? "Phone" : "Device";
        foreach (var (kind, words) in MakerWords)
        {
            if (kind == "Computer") continue;
            if (words.Any(maker.Contains)) return kind;
        }
        if (d.Ports.Contains(3389) || d.Ports.Contains(445)) return "Computer";
        foreach (var (kind, words) in MakerWords.Where(m => m.Kind == "Computer"))
            if (words.Any(maker.Contains)) return kind;
        if (d.Vendor == Vendors.RandomMac) return "Phone";
        return "Device";
    }

    /// <summary>A word in a host name: short words ("tv", "pc", "cam") must stand alone or at an edge, not inside another word.</summary>
    /// <summary>The kind from what the device says over UPnP: its type, then words in its friendly name and model.</summary>
    private static string? UpnpKind(Device d)
    {
        var words = $"{d.UpnpName} {d.Model}".ToLowerInvariant();
        if (words.Contains("sonos") || words.Contains("speaker") || words.Contains("soundbar") || words.Contains("bose")) return "Speaker";
        switch (d.UpnpType)
        {
            case "InternetGatewayDevice" or "WANDevice" or "WFADevice": return "Router";
            case "Printer" or "PrintBasic" or "Scanner": return "Printer";
            case "DigitalSecurityCamera": return "Camera";
            case "ZonePlayer": return "Speaker";
            case "MediaRenderer" or "tvdevice" or "dial" or "RemoteUIServerDevice": return words.Contains("receiver") || words.Contains("audio") ? "Speaker" : "TV";
            case "MediaServer" when !words.Contains("windows"): return "Server";
        }
        foreach (var (kind, list) in NameWords)
            if (kind != "Computer" && list.Any(w => w.Length > 3 && words.Contains(w))) return kind;
        return null;
    }

    private static bool Has(string name, string word)
    {
        if (word.Length > 3) return name.Contains(word, StringComparison.Ordinal);
        var parts = name.Split(['-', '_', '.', ' '], StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(p => p == word || p.StartsWith(word, StringComparison.Ordinal) && p.Length > word.Length && char.IsDigit(p[word.Length]) || p.EndsWith(word, StringComparison.Ordinal));
    }
}
