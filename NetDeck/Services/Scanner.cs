using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace NetDeck.Services;

/// <summary>One address that answered a sweep: its MAC (ARP, same subnet only) and ping time (null: no ping answer, ARP only).</summary>
internal sealed record Hit(IPAddress Ip, string? Mac, int? Rtt);

/// <summary>
/// Finding devices: a sweep asks every address both by ARP (answers even when a firewall drops pings: phones, Windows PCs)
/// and by ping (gives the response time, and works past the router). Then, for each device found, its name (DNS, mDNS,
/// NetBIOS: whichever answers) and which common services it offers. Nothing here listens, so Windows Firewall never asks.
/// </summary>
internal static class Scanner
{
    /// <summary>The ports each scan checks, from Settings › Resources (services ticked + extra ports).</summary>
    public static List<int> ServicePorts(Settings s)
    {
        var ports = new List<int>();
        if (s.CheckWeb) ports.AddRange([80, 8080]);
        if (s.CheckHttps) ports.Add(443);
        if (s.CheckRdp) ports.Add(3389);
        if (s.CheckShares) ports.AddRange([445, 9100, 631]);
        if (s.CheckSsh) ports.Add(22);
        if (s.CheckFtp) ports.Add(21);
        if (s.CheckTelnet) ports.Add(23);
        if (s.CheckVnc) ports.Add(5900);
        if (Ports.Parse(s.ExtraPorts) is { } extra) ports.AddRange(extra.Take(64));
        return ports.Distinct().ToList();
    }

    /// <summary>How hard a scan works: addresses asked at once, and how long a ping / name / port is waited for.</summary>
    internal sealed record Pace(int Parallel, int PingMs, int NameMs, int PortMs, bool SecondRound)
    {
        public static Pace Of(Settings s)
        {
            var speed = Math.Clamp(s.Speed, 1, 5);
            var parallel = new[] { 16, 40, 96, 160, 255 }[speed - 1];
            var ping = new[] { 1500, 1200, 1000, 800, 700 }[speed - 1];
            return s.HighAccuracy
                ? new Pace(parallel, 2000, 3000, 1500, true)
                : new Pace(parallel, ping, 1500, 800, false);
        }
    }

    static Scanner()
    {
        ThreadPool.SetMinThreads(Math.Max(96, Environment.ProcessorCount * 4), 32);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>
    /// Asks every address in <paramref name="ips"/>; <paramref name="done"/> counts the addresses finished. With
    /// <see cref="Pace.SecondRound"/> the addresses that didn't answer are asked once more (a sleepy phone misses one ARP).
    /// </summary>
    public static async Task<List<Hit>> Sweep(IReadOnlyList<IPAddress> ips, LocalNet? net, Pace pace, IProgress<int>? done, CancellationToken ct, Func<Task>? paused = null)
    {
        var hits = await SweepOnce(ips, net, pace, done, ct, paused).ConfigureAwait(false);
        if (!pace.SecondRound) return hits;
        var answered = hits.Select(h => h.Ip).ToHashSet();
        var again = ips.Where(ip => !answered.Contains(ip)).ToList();
        hits.AddRange(await SweepOnce(again, net, pace, null, ct, paused).ConfigureAwait(false));
        return hits;
    }

    /// <remarks><paramref name="paused"/>: a task that completes when the scan may go on (Pause in the toolbar).</remarks>
    private static async Task<List<Hit>> SweepOnce(IReadOnlyList<IPAddress> ips, LocalNet? net, Pace pace, IProgress<int>? done, CancellationToken ct, Func<Task>? paused)
    {
        var hits = new List<Hit>();
        using var gate = new SemaphoreSlim(pace.Parallel);
        var finished = 0;
        var tasks = ips.Select(async ip =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (paused is not null) await paused().WaitAsync(ct).ConfigureAwait(false);
                if (net is not null && ip.Equals(net.Address))
                {
                    lock (hits) hits.Add(new Hit(ip, net.Mac, 0));
                    return;
                }
                var (mac, rtt) = await Probe(ip, net, pace.PingMs, ct).ConfigureAwait(false);
                if (mac is not null || rtt is not null)
                    lock (hits) hits.Add(new Hit(ip, mac, rtt));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e) { Log.Write(e, "Sweep " + ip); }
            finally
            {
                gate.Release();
                done?.Report(Interlocked.Increment(ref finished));
            }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
        return hits;
    }

    /// <summary>
    /// ARP (only on this PC's subnet) and a ping at the same time: the MAC and the ping time, both null when nothing answered.
    /// </summary>
    public static async Task<(string? Mac, int? Rtt)> Probe(IPAddress ip, LocalNet? net, int pingMs, CancellationToken ct = default)
    {
        var arp = net is not null && net.Contains(ip) ? Task.Run(() => Arp(ip, net.Index), ct) : Task.FromResult<string?>(null);
        var rtt = await Ping(ip, pingMs).ConfigureAwait(false);
        return (await arp.ConfigureAwait(false), rtt);
    }

    /// <summary>One ping; the time in milliseconds (at least 1), or null when nothing answered.</summary>
    public static async Task<int?> Ping(IPAddress ip, int timeout)
    {
        try
        {
            using var p = new Ping();
            var reply = await p.SendPingAsync(ip, timeout).ConfigureAwait(false);
            return reply.Status == IPStatus.Success ? (int)Math.Max(1, reply.RoundtripTime) : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// The MAC of a device on this PC's subnet, or null (no answer within about 3 seconds). With the adapter's index the
    /// cached entry is dropped first and the device really asked (ResolveIpNetEntry2, no admin needed): a device that
    /// left must not stay "online" from Windows' ARP cache. Without it (or if that's refused), SendARP, which may answer
    /// from the cache.
    /// </summary>
    public static string? Arp(IPAddress ip, int index = 0)
    {
        if (index > 0)
        {
            var row = new byte[88];                                   // MIB_IPNET_ROW2
            BitConverter.GetBytes((ushort)AddressFamily.InterNetwork).CopyTo(row, 0);
            ip.GetAddressBytes().CopyTo(row, 4);                      // SOCKADDR_IN.sin_addr
            BitConverter.GetBytes((uint)index).CopyTo(row, 28);       // InterfaceIndex
            var r = ResolveIpNetEntry2(row, IntPtr.Zero);
            if (r == 0) return BitConverter.ToUInt32(row, 72) == 6 ? Ip.NormalMac(Convert.ToHexString(row, 40, 6)) : null;
            if (r is 67 or 1168 or 1231 or 121) return null;          // not found / no route / timed out
        }
        var mac = new byte[6];
        var len = mac.Length;
        var dest = BitConverter.ToUInt32(ip.GetAddressBytes(), 0);
        if (SendARP(dest, 0, mac, ref len) != 0 || len != 6) return null;
        return Ip.NormalMac(Convert.ToHexString(mac));
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int ResolveIpNetEntry2(byte[] row, IntPtr sourceAddress);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int SendARP(uint destIp, uint srcIp, byte[] macAddr, ref int physicalAddrLen);

    // ---------- names ----------

    /// <summary>
    /// The device's name: asks mDNS (phones, Apple, printers, smart speakers), DNS (the router's list of DHCP names) and
    /// NetBIOS (Windows PCs) together and takes the first of those that answered, in that order. Null when none did.
    /// </summary>
    /// <remarks>Also gives the user signed in, when the PC announces one over NetBIOS (and <paramref name="user"/> is asked).</remarks>
    public static async Task<(string? Name, string? User)> Name(IPAddress ip, Pace pace, Encoding charset, bool user, CancellationToken ct)
    {
        var mdns = Mdns(ip, pace.NameMs, ct);
        var dns = WithTimeout(NetTools.DnsName(ip), pace.NameMs + 1000);
        var nb = NetBios(ip, charset, pace.NameMs, ct);
        await Task.WhenAll(mdns, dns, nb).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var (nbName, nbUser) = nb.Result ?? (null, null);
        return (Clean(mdns.Result) ?? Clean(dns.Result) ?? Clean(nbName), user ? nbUser : null);
    }

    /// <summary>The code page NetBIOS names are read in (Settings › Misc; 0 = this PC's OEM code page).</summary>
    public static Encoding NetBiosCharset(int codePage)
    {
        try { return Encoding.GetEncoding(codePage == 0 ? System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage : codePage); }
        catch { return Encoding.ASCII; }
    }

    /// <summary>"Annas-iPhone.local." → "Annas-iPhone"; an address or an empty name → null.</summary>
    internal static string? Clean(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = name.Trim().TrimEnd('.');
        if (IPAddress.TryParse(n, out _)) return null;
        foreach (var suffix in (string[])[".local", ".lan", ".home", ".localdomain", ".home.arpa", ".router", ".domain", ".internal"])
            if (n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { n = n[..^suffix.Length]; break; }
        return n.Length == 0 ? null : n;
    }

    /// <summary>The task's result, or null when it takes longer than <paramref name="ms"/> (Windows' DNS lookup can't be cancelled).</summary>
    private static async Task<T?> WithTimeout<T>(Task<T?> task, int ms)
    {
        var first = await Task.WhenAny(task, Task.Delay(ms)).ConfigureAwait(false);
        if (first != task) { _ = task.ContinueWith(t => _ = t.Exception, TaskScheduler.Default); return default; }
        try { return await task.ConfigureAwait(false); }
        catch { return default; }
    }

    /// <summary>A NetBIOS node status query (UDP 137): the machine's own name, and the user signed in if it says.</summary>
    /// <remarks>The socket closes after <paramref name="ms"/> whether or not an answer came (no socket left waiting).</remarks>
    private static async Task<(string?, string?)?> NetBios(IPAddress ip, Encoding charset, int ms, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(ms);
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            var q = new byte[50];
            var id = (ushort)Random.Shared.Next(1, 65535);
            q[0] = (byte)(id >> 8); q[1] = (byte)id;
            q[5] = 1;                                // one question
            q[12] = 0x20;                            // name length 32
            q[13] = (byte)'C'; q[14] = (byte)'K';    // "*" encoded
            for (var i = 15; i < 45; i++) q[i] = (byte)'A';
            q[46] = 0; q[47] = 0x21;                 // NBSTAT
            q[48] = 0; q[49] = 1;                    // IN
            await udp.SendAsync(q, new IPEndPoint(ip, 137), cts.Token).ConfigureAwait(false);
            var r = (await udp.ReceiveAsync(cts.Token).ConfigureAwait(false)).Buffer;
            return ParseNetBios(r, charset);
        }
        catch { return null; }
    }

    /// <summary>
    /// The node status answer's names: the machine name (unique, suffix 0x00) and a signed-in user (unique, suffix 0x03,
    /// other than the machine's own name and not ending in '$').
    /// </summary>
    internal static (string? Name, string? User) ParseNetBios(byte[] r, Encoding? charset = null)
    {
        charset ??= Encoding.ASCII;
        const int countAt = 56;
        if (r.Length <= countAt) return (null, null);
        int n = r[countAt];
        string? name = null;
        var messengers = new List<string>();
        for (var i = 0; i < n; i++)
        {
            var at = countAt + 1 + i * 18;
            if (at + 18 > r.Length) break;
            var suffix = r[at + 15];
            var group = (r[at + 16] & 0x80) != 0;
            if (group) continue;
            var text = charset.GetString(r, at, 15).Trim();
            if (suffix == 0 && name is null) name = text;
            else if (suffix == 3 && text.Length > 0) messengers.Add(text);
        }
        var user = messengers.FirstOrDefault(m => !string.Equals(m, name, StringComparison.OrdinalIgnoreCase) && !m.EndsWith('$'));
        return (name, user);
    }

    // ---------- the device's clock ----------

    /// <summary>
    /// The date, time and time zone of a Windows PC (or Samba server) that allows asking (NetRemoteTOD over SMB), as its
    /// UTC time and its offset from UTC; null when it doesn't answer or refuses.
    /// </summary>
    public static (DateTime Utc, int? ZoneMinutes)? Clock(string ip)
    {
        IntPtr buffer = IntPtr.Zero;
        try
        {
            if (NetRemoteTOD(@"\\" + ip, out buffer) != 0 || buffer == IntPtr.Zero) return null;
            var t = Marshal.PtrToStructure<TimeOfDay>(buffer);
            var utc = DateTime.UnixEpoch.AddSeconds(t.Elapsed).AddMilliseconds(t.Msecs % 1000);
            // timezone = minutes WEST of UTC (-1 = unknown)
            return (utc, t.Timezone == -1 ? null : -t.Timezone);
        }
        catch { return null; }
        finally { if (buffer != IntPtr.Zero) NetApiBufferFree(buffer); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TimeOfDay
    {
        public uint Elapsed, Msecs, Hours, Mins, Secs, Hunds;
        public int Timezone;
        public uint Tinterval, Day, Month, Year, Weekday;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetRemoteTOD(string server, out IntPtr buffer);

    /// <summary>
    /// A reverse lookup asked straight of the device's mDNS responder (UDP 5353, a "legacy unicast" query, so it answers
    /// to this socket): iPhones, Macs, Android, printers, Chromecasts and many smart-home things answer with their name.
    /// </summary>
    private static async Task<string?> Mdns(IPAddress ip, int ms, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(ms);
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            var b = ip.GetAddressBytes();
            var query = Dns_.Query($"{b[3]}.{b[2]}.{b[1]}.{b[0]}.in-addr.arpa", 12);
            await udp.SendAsync(query, new IPEndPoint(ip, 5353), cts.Token).ConfigureAwait(false);
            var r = (await udp.ReceiveAsync(cts.Token).ConfigureAwait(false)).Buffer;
            return Dns_.FirstPtr(r);
        }
        catch { return null; }
    }

    // ---------- services, ports ----------

    /// <summary>Which of <paramref name="ports"/> take a TCP connection within <paramref name="timeout"/> ms.</summary>
    public static async Task<List<int>> OpenPorts(IPAddress ip, IEnumerable<int> ports, int timeout, IProgress<int>? done, CancellationToken ct, int parallel = 200)
    {
        var open = new List<int>();
        using var gate = new SemaphoreSlim(parallel);
        var finished = 0;
        var tasks = ports.Select(async port =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (await Connects(ip, port, timeout, ct).ConfigureAwait(false)) lock (open) open.Add(port);
            }
            finally
            {
                gate.Release();
                done?.Report(Interlocked.Increment(ref finished));
            }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
        open.Sort();
        return open;
    }

    private static async Task<bool> Connects(IPAddress ip, int port, int timeout, CancellationToken ct)
    {
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await client.ConnectAsync(new IPEndPoint(ip, port), cts.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
        catch (SocketException) { return false; }
    }

    // ---------- shared folders ----------

    /// <summary>The folders a Windows PC or NAS shares (not the hidden admin ones like C$), as this Windows user sees them.</summary>
    public static (List<string> Shares, string? Error) Shares(string ip)
    {
        var list = new List<string>();
        var resume = 0;
        var result = NetShareEnum(@"\\" + ip, 1, out var buffer, -1, out var read, out _, ref resume);
        try
        {
            if (result != 0 && result != 234) return (list, result == 5 ? "Access is denied: this PC needs a password for it." : $"It didn't answer (error {result}).");
            var size = Marshal.SizeOf<ShareInfo1>();
            for (var i = 0; i < read; i++)
            {
                var info = Marshal.PtrToStructure<ShareInfo1>(buffer + i * size);
                if ((info.Type & 0xFF) == 0 && !info.Name.EndsWith('$')) list.Add(info.Name);
            }
        }
        finally { if (buffer != IntPtr.Zero) NetApiBufferFree(buffer); }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return (list, null);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShareInfo1
    {
        public string Name;
        public uint Type;
        public string Remark;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetShareEnum(string server, int level, out IntPtr buffer, int prefMaxLen, out int entriesRead, out int totalEntries, ref int resumeHandle);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);

    // ---------- wake-on-LAN ----------

    /// <summary>
    /// Sends the "magic packet" (six 0xFF, then the MAC sixteen times) to the whole network on UDP 9 and 7, from every
    /// network this PC is on. The PC wakes if its network card allows it (BIOS/UEFI and the adapter's power settings).
    /// </summary>
    public static void Wake(string mac)
    {
        var m = Ip.MacBytes(mac);
        var packet = new byte[6 + 16 * 6];
        for (var i = 0; i < 6; i++) packet[i] = 0xFF;
        for (var i = 0; i < 16; i++) Array.Copy(m, 0, packet, 6 + i * 6, 6);
        var targets = new List<IPEndPoint>();
        foreach (var net in Networks.Current())
        {
            targets.Add(new IPEndPoint(Ip.FromUInt(net.Broadcast), 9));
            targets.Add(new IPEndPoint(Ip.FromUInt(net.Broadcast), 7));
        }
        targets.Add(new IPEndPoint(IPAddress.Broadcast, 9));
        using var udp = new UdpClient { EnableBroadcast = true };
        foreach (var t in targets)
        {
            try { udp.Send(packet, packet.Length, t); }
            catch (Exception e) { Log.Write(e, "Wake " + t); }
        }
    }
}

/// <summary>Just enough DNS to ask one question and read a PTR answer (names may be compressed).</summary>
internal static class Dns_
{
    public static byte[] Query(string name, ushort type)
    {
        var q = new List<byte> { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in name.Split('.'))
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            q.Add((byte)bytes.Length);
            q.AddRange(bytes);
        }
        q.Add(0);
        q.Add((byte)(type >> 8)); q.Add((byte)type);
        q.Add(0); q.Add(1);   // IN
        return [.. q];
    }

    /// <summary>The first PTR answer's name, or null.</summary>
    public static string? FirstPtr(byte[] r)
    {
        if (r.Length < 12) return null;
        int questions = r[4] << 8 | r[5], answers = r[6] << 8 | r[7];
        var at = 12;
        for (var i = 0; i < questions; i++)
        {
            ReadName(r, ref at);
            at += 4;
        }
        for (var i = 0; i < answers && at + 10 <= r.Length; i++)
        {
            ReadName(r, ref at);
            if (at + 10 > r.Length) return null;
            int type = r[at] << 8 | r[at + 1], length = r[at + 8] << 8 | r[at + 9];
            at += 10;
            if (type == 12)
            {
                var p = at;
                return ReadName(r, ref p);
            }
            at += length;
        }
        return null;
    }

    private static string ReadName(byte[] r, ref int at)
    {
        var labels = new List<string>();
        var jumped = false;
        var p = at;
        for (var guard = 0; guard < 64 && p < r.Length; guard++)
        {
            int len = r[p];
            if (len == 0) { p++; break; }
            if ((len & 0xC0) == 0xC0)
            {
                if (p + 1 >= r.Length) break;
                var target = (len & 0x3F) << 8 | r[p + 1];
                if (!jumped) at = p + 2;
                jumped = true;
                p = target;
                continue;
            }
            if (p + 1 + len > r.Length) break;
            labels.Add(Encoding.UTF8.GetString(r, p + 1, len));
            p += 1 + len;
        }
        if (!jumped) at = p;
        return string.Join('.', labels);
    }
}
