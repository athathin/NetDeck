using System.IO;
using System.IO.Compression;

namespace NetDeck.Services;

/// <summary>
/// Who made a device, from the first half of its MAC (the IEEE registry, built into NetDeck by scripts\make-vendors.ps1).
/// Read once, the first time it's asked for.
/// </summary>
internal static class Vendors
{
    public const string RandomMac = "Private address";

    private static readonly Lazy<Dictionary<string, string>> Table = new(Load);

    /// <summary>The maker of the device with <paramref name="mac"/> ("AA:BB:CC:DD:EE:FF"), "Private address" for a made-up MAC, else null.</summary>
    public static string? Of(string? mac)
    {
        if (mac is null) return null;
        var hex = mac.Replace(":", "");
        if (hex.Length != 12) return null;
        var t = Table.Value;
        // longer prefixes (/36, /28: blocks the IEEE sells to small makers) first
        foreach (var n in (int[])[9, 7, 6])
            if (t.TryGetValue(hex[..n], out var name)) return name;
        return Ip.IsRandomMac(mac) ? RandomMac : null;
    }

    public static int Count => Table.Value.Count;

    private static Dictionary<string, string> Load()
    {
        var table = new Dictionary<string, string>(60000, StringComparer.Ordinal);
        try
        {
            using var stream = typeof(Vendors).Assembly.GetManifestResourceStream("vendors.txt.gz");
            if (stream is null) return table;
            using var reader = new StreamReader(new GZipStream(stream, CompressionMode.Decompress));
            while (reader.ReadLine() is { } line)
            {
                var tab = line.IndexOf('\t');
                if (tab > 0) table[line[..tab]] = line[(tab + 1)..];
            }
        }
        catch (Exception e) { Log.Write(e, "Vendors"); }
        return table;
    }
}
