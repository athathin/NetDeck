using System.Globalization;

namespace NetDeck.Services;

/// <summary>
/// One minute's health check: the Wi-Fi (signal, channel, link speed; null on cable) and the router (average answer
/// time of 5 pings, how many were lost, and how much the times jumped).
/// </summary>
/// <param name="Loss">Pings lost, 0-100 %; null when the router answers ARP but ignores pings (some phone hotspots).</param>
internal sealed record HealthSample(DateTime At, string Net, int? Signal, int? Rssi, int? Channel, int? FreqMHz, double? RxMbps, double? TxMbps, string? Generation, int? Rtt, int? Loss, int? Jitter);

/// <summary>
/// The Health page's figures: a check a minute (App), kept one text file a day in health\ like the device history,
/// "HH:mm:ss net signal rssi channel freq rx tx generation rtt loss jitter" (tabs, "-" for none).
/// </summary>
internal static class Health
{
    public const int Pings = 5;

    /// <summary>The last check (shown at once on the Health page).</summary>
    public static HealthSample? Last { get; private set; }

    /// <summary>The Wi-Fi networks heard at the last check (for the channel advice).</summary>
    public static List<WifiNeighbor> Neighbors { get; private set; } = [];

    /// <summary>Why there are no Wi-Fi figures (no Wi-Fi, Location off, ...), or null.</summary>
    public static string? WifiProblem { get; private set; }

    /// <summary>A check finished (on the window's thread).</summary>
    public static event Action? Measured;

    private static bool _measuring;

    /// <summary>Measures the Wi-Fi and the router of <paramref name="net"/> and records it under the network <paramref name="netId"/>.</summary>
    public static async Task Measure(LocalNet net, string netId)
    {
        if (_measuring) return;
        _measuring = true;
        try
        {
            var wifi = net.Wireless ? await Task.Run(() => Wifi.Read(true)) : null;
            int? rtt = null, loss = null, jitter = null;
            if (net.Gateway is { } gw)
            {
                var times = new List<int>();
                for (var i = 0; i < Pings; i++)
                {
                    if (await Scanner.Ping(gw, 1000) is { } t) times.Add(t);
                    if (i < Pings - 1) await Task.Delay(200);
                }
                (rtt, jitter) = Stats(times);
                // no ping answered: a router that ignores pings (it still answers ARP), or one that's gone
                loss = times.Count > 0 ? (Pings - times.Count) * 100 / Pings
                    : await Task.Run(() => Scanner.Arp(gw, net.Index)) is not null ? null : 100;
            }
            var now = wifi?.Now;
            var sample = new HealthSample(DateTime.Now, netId, now?.Signal, now?.Rssi, now?.Channel, now?.FreqMHz, now?.RxMbps, now?.TxMbps, now?.Generation, rtt, loss, jitter);
            Last = sample;
            Neighbors = wifi?.Neighbors ?? [];
            WifiProblem = net.Wireless ? wifi?.Problem : null;
            Append(sample);
            Measured?.Invoke();
        }
        catch (Exception e) { Log.Write(e, "Health"); }
        finally { _measuring = false; }
    }

    /// <summary>Average answer time and jitter (the average jump between one answer and the next), in ms.</summary>
    internal static (int? Rtt, int? Jitter) Stats(IReadOnlyList<int> times)
    {
        if (times.Count == 0) return (null, null);
        var rtt = (int)Math.Round(times.Average());
        int? jitter = times.Count > 1 ? (int)Math.Round(times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average()) : null;
        return (rtt, jitter);
    }

    // ---------- files ----------

    private static readonly DayFiles<HealthSample> Files = new("health", Parse);

    private static void Append(HealthSample s) => Files.Append(s.At, Format(s));

    internal static string Format(HealthSample s)
    {
        static string N(object? v) => v switch
        {
            null => "-",
            double d => d.ToString("0.#", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => v.ToString()!.Replace('\t', ' ')
        };
        return string.Join('\t', s.At.ToString("HH:mm:ss", CultureInfo.InvariantCulture), s.Net, N(s.Signal), N(s.Rssi), N(s.Channel), N(s.FreqMHz), N(s.RxMbps), N(s.TxMbps), N(s.Generation), N(s.Rtt), N(s.Loss), N(s.Jitter));
    }

    internal static HealthSample? Parse(DateOnly day, string line)
    {
        var p = line.Split('\t');
        if (p.Length < 12 || !TimeOnly.TryParseExact(p[0], "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        static int? I(string v) => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ? x : null;
        static double? D(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : null;
        return new HealthSample(day.ToDateTime(time), p[1], I(p[2]), I(p[3]), I(p[4]), I(p[5]), D(p[6]), D(p[7]), p[8] == "-" ? null : p[8], I(p[9]), I(p[10]), I(p[11]));
    }

    /// <summary>A network's checks between two times, oldest first.</summary>
    public static List<HealthSample> Of(string net, DateTime from, DateTime to) =>
        Files.Days(from, to).Where(s => s.Net == net && s.At >= from && s.At <= to).ToList();

    /// <summary>Deletes every day (Settings › Misc › Delete everything).</summary>
    public static void Clear()
    {
        Files.Clear();
        Last = null;
    }

    /// <summary>Deletes the days older than the history setting.</summary>
    public static void Prune(int days) => Files.Prune(days);
}
