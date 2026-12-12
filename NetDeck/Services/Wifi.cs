using System.Runtime.InteropServices;
using System.Text;

namespace NetDeck.Services;

/// <summary>This PC's Wi-Fi connection right now.</summary>
/// <param name="Signal">Signal quality 0-100 (Windows' bars).</param>
/// <param name="Rssi">Signal strength in dBm (-30 excellent … -80 weak), when Windows gives it.</param>
/// <param name="RxMbps">The link speed (what the Wi-Fi card and router agreed on), receiving and sending.</param>
/// <param name="Generation">"Wi-Fi 6", "Wi-Fi 5", ... from the radio type.</param>
internal sealed record WifiNow(string Ssid, string? Bssid, int Signal, int? Rssi, int? Channel, int? FreqMHz, double RxMbps, double TxMbps, string? Generation)
{
    public string? Band => Wifi.BandOf(FreqMHz, Channel);
}

/// <summary>A Wi-Fi network (access point) this PC can hear, from Windows' last Wi-Fi scan.</summary>
internal sealed record WifiNeighbor(string Ssid, string Bssid, int Channel, int FreqMHz, int Rssi, int Quality)
{
    public string Band => Wifi.BandOf(FreqMHz, Channel) ?? "";
}

/// <summary>What Windows says about Wi-Fi now: the connection, the networks around, or why it can't say.</summary>
internal sealed record WifiReading(WifiNow? Now, List<WifiNeighbor> Neighbors, string? Problem);

/// <summary>
/// Windows' Native Wifi API (wlanapi.dll): the connection's signal, link speed, channel and radio type, and the networks
/// around (from Windows' own periodic Wi-Fi scan; nothing is sent). Works in every Windows language, unlike reading
/// "netsh wlan" output. Windows 11 may hide Wi-Fi names and details from apps until Location is allowed for desktop apps.
/// </summary>
internal static class Wifi
{
    private const string LocationHint = "Windows hides Wi-Fi details from apps while Location is off: Settings › Privacy & security › Location › \"Let desktop apps access your location\".";

    public static WifiReading Read(bool neighbors)
    {
        IntPtr handle = IntPtr.Zero, interfaces = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out handle) != 0) return new(null, [], "This PC has no Wi-Fi (the Wi-Fi service isn't running).");
            if (WlanEnumInterfaces(handle, IntPtr.Zero, out interfaces) != 0) return new(null, [], "Windows didn't list the Wi-Fi adapters.");
            var count = Marshal.ReadInt32(interfaces);
            const int infoSize = 16 + 512 + 4;   // GUID, description, state
            for (var i = 0; i < count; i++)
            {
                var at = interfaces + 8 + i * infoSize;
                var guid = Marshal.PtrToStructure<Guid>(at);
                var state = Marshal.ReadInt32(at + 16 + 512);
                if (state != 1) continue;   // wlan_interface_state_connected
                var r = Connection(handle, guid);
                if (r.Now is null) return r;
                // the scan list also gives the connection's frequency (band); only the name is needed otherwise
                var list = neighbors ? Bss(handle, guid) : [];
                var now = r.Now;
                if (now.Bssid is not null && list.FirstOrDefault(n => n.Bssid == now.Bssid) is { } mine)
                    now = now with { FreqMHz = mine.FreqMHz, Channel = now.Channel ?? mine.Channel, Rssi = now.Rssi ?? mine.Rssi };
                return new(now, neighbors ? list.Where(n => n.Bssid != now.Bssid).ToList() : [], null);
            }
            return new(null, [], "Not connected to Wi-Fi.");
        }
        catch (DllNotFoundException) { return new(null, [], "This PC has no Wi-Fi."); }
        catch (Exception e)
        {
            Log.Write(e, "Wi-Fi");
            return new(null, [], "Windows didn't give the Wi-Fi details.");
        }
        finally
        {
            if (interfaces != IntPtr.Zero) WlanFreeMemory(interfaces);
            if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
        }
    }

    /// <summary>The connected network's name (SSID), or null.</summary>
    public static string? Name() => Read(false).Now?.Ssid is { Length: > 0 } name ? name : null;

    private static WifiReading Connection(IntPtr handle, Guid guid)
    {
        var r = WlanQueryInterface(handle, ref guid, 7, IntPtr.Zero, out var size, out var data, out _);   // current_connection
        if (r == 5) return new(null, [], LocationHint);
        if (r != 0 || data == IntPtr.Zero) return new(null, [], "Windows didn't give the Wi-Fi details (error " + r + ").");
        try
        {
            if (size < 588) return new(null, [], "Windows gave unexpected Wi-Fi details.");
            // WLAN_CONNECTION_ATTRIBUTES: state, mode, profile name (256 chars), then the association attributes
            const int assoc = 8 + 512;
            var ssidLength = Math.Clamp(Marshal.ReadInt32(data, assoc), 0, 32);
            var ssid = new byte[ssidLength];
            Marshal.Copy(data + assoc + 4, ssid, 0, ssidLength);
            var bssid = new byte[6];
            Marshal.Copy(data + assoc + 40, bssid, 0, 6);
            var phy = Marshal.ReadInt32(data, assoc + 48);
            var signal = Marshal.ReadInt32(data, assoc + 56);
            var rx = (uint)Marshal.ReadInt32(data, assoc + 60);
            var tx = (uint)Marshal.ReadInt32(data, assoc + 64);
            if (signal is < 0 or > 100) return new(null, [], "Windows gave unexpected Wi-Fi details.");
            var bssidText = Ip.NormalMac(Convert.ToHexString(bssid));
            if (ssidLength == 0 && bssidText is null) return new(null, [], LocationHint);
            int? channel = Query(handle, guid, 8) is { } c and > 0 and < 240 ? c : null;
            int? rssi = Query(handle, guid, 0x10000102) is { } s and < 0 and > -120 ? s : null;
            return new(new WifiNow(Encoding.UTF8.GetString(ssid), bssidText, signal, rssi, channel, null, rx / 1000.0, tx / 1000.0, Generation(phy)), [], null);
        }
        finally { WlanFreeMemory(data); }
    }

    private static int? Query(IntPtr handle, Guid guid, int opcode)
    {
        if (WlanQueryInterface(handle, ref guid, opcode, IntPtr.Zero, out var size, out var data, out _) != 0 || data == IntPtr.Zero) return null;
        try { return size >= 4 ? Marshal.ReadInt32(data) : null; }
        finally { WlanFreeMemory(data); }
    }

    /// <summary>The access points in Windows' last Wi-Fi scan (WLAN_BSS_LIST).</summary>
    private static List<WifiNeighbor> Bss(IntPtr handle, Guid guid)
    {
        var list = new List<WifiNeighbor>();
        if (WlanGetNetworkBssList(handle, ref guid, IntPtr.Zero, 3, false, IntPtr.Zero, out var data) != 0 || data == IntPtr.Zero) return list;
        try
        {
            var total = Marshal.ReadInt32(data);
            var count = Marshal.ReadInt32(data, 4);
            const int entry = 360;
            for (var i = 0; i < count && 8 + (i + 1) * entry <= total; i++)
            {
                var at = data + 8 + i * entry;
                var ssidLength = Math.Clamp(Marshal.ReadInt32(at), 0, 32);
                var ssid = new byte[ssidLength];
                Marshal.Copy(at + 4, ssid, 0, ssidLength);
                var bssid = new byte[6];
                Marshal.Copy(at + 40, bssid, 0, 6);
                var rssi = Marshal.ReadInt32(at, 56);
                var quality = Marshal.ReadInt32(at, 60);
                var freq = Marshal.ReadInt32(at, 92) / 1000;   // kHz
                if (freq is < 2400 or > 7200 || ChannelOf(freq) is not { } channel) continue;
                if (Ip.NormalMac(Convert.ToHexString(bssid)) is not { } mac) continue;
                list.Add(new WifiNeighbor(Encoding.UTF8.GetString(ssid).TrimEnd('\0'), mac, channel, freq, rssi, Math.Clamp(quality, 0, 100)));
            }
        }
        finally { WlanFreeMemory(data); }
        return list;
    }

    /// <summary>The channel of a frequency (MHz): 2.4, 5 and 6 GHz bands.</summary>
    public static int? ChannelOf(int freq) => freq switch
    {
        2484 => 14,
        >= 2412 and <= 2472 => (freq - 2407) / 5,
        >= 5150 and <= 5895 => (freq - 5000) / 5,
        >= 5955 and <= 7115 => (freq - 5950) / 5,
        _ => null
    };

    /// <summary>"2.4 GHz", "5 GHz" or "6 GHz" (from the frequency; from the channel alone only for 2.4 and 5 GHz).</summary>
    public static string? BandOf(int? freq, int? channel) => freq switch
    {
        >= 2400 and < 2500 => "2.4 GHz",
        >= 5150 and < 5925 => "5 GHz",
        >= 5925 and < 7200 => "6 GHz",
        _ => channel switch { >= 1 and <= 14 => "2.4 GHz", >= 32 and <= 177 => "5 GHz", _ => null }
    };

    private static string? Generation(int phy) => phy switch
    {
        11 => "Wi-Fi 7",
        10 => "Wi-Fi 6",
        8 => "Wi-Fi 5",
        7 => "Wi-Fi 4",
        6 => "802.11g",
        5 => "802.11b",
        4 => "802.11a",
        _ => null
    };

    /// <summary>
    /// How crowded a channel is: the networks heard on it, and on 2.4 GHz also those close enough to overlap (within 4
    /// channels). Other access points of the same Wi-Fi (same name, a mesh) don't count.
    /// </summary>
    public static int Crowd(IEnumerable<WifiNeighbor> neighbors, int channel, string? band, string? ownSsid) =>
        neighbors.Count(n => n.Band == band && n.Ssid != ownSsid && (band == "2.4 GHz" ? Math.Abs(n.Channel - channel) < 5 : n.Channel == channel));

    /// <summary>On 2.4 GHz: the least crowded of channels 1, 6 and 11 (the ones that don't overlap) and its count.</summary>
    public static (int Channel, int Crowd) Quietest24(IEnumerable<WifiNeighbor> neighbors, string? ownSsid)
    {
        var list = neighbors.ToList();
        return new[] { 1, 6, 11 }.Select(c => (c, Crowd(list, c, "2.4 GHz", ownSsid))).OrderBy(x => x.Item2).ThenBy(x => x.c).First();
    }

    /// <summary>A word for the signal: Excellent / Good / Fair / Weak.</summary>
    public static string SignalWord(int signal) => signal switch { >= 80 => "Excellent", >= 60 => "Good", >= 40 => "Fair", _ => "Weak" };

    [DllImport("wlanapi.dll")]
    private static extern int WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr handle);

    [DllImport("wlanapi.dll")]
    private static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);

    [DllImport("wlanapi.dll")]
    private static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);

    [DllImport("wlanapi.dll")]
    private static extern int WlanQueryInterface(IntPtr handle, ref Guid iface, int opcode, IntPtr reserved, out int size, out IntPtr data, out int valueType);

    [DllImport("wlanapi.dll")]
    private static extern int WlanGetNetworkBssList(IntPtr handle, ref Guid iface, IntPtr ssid, int bssType, bool securityEnabled, IntPtr reserved, out IntPtr list);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);
}
