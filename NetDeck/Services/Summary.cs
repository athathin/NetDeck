using System.Globalization;
using System.IO;
using System.Text;

namespace NetDeck.Services;

/// <summary>One device's week: share of checks it was online (0-1), and how many checks there were.</summary>
internal sealed record Uptime(Device Device, double Share, int Checks);

/// <summary>
/// A week on one network: the devices seen, the new ones, each device's uptime, and how many devices are online at each
/// hour of the day on average (null: no checks at that hour, NetDeck or the PC was off).
/// </summary>
internal sealed record Week(DateTime From, DateTime To, List<Device> Seen, List<Device> New, List<Uptime> Uptimes, double?[] Hours)
{
    /// <summary>The hour of the day with most devices online, or null.</summary>
    public int? Busiest => Hours.Select((v, h) => (v, h)).Where(x => x.v is not null).OrderByDescending(x => x.v).Select(x => (int?)x.h).FirstOrDefault();
}

/// <summary>The weekly summary (Week page, Monday card) and a device's history as CSV.</summary>
internal static class Summary
{
    /// <summary>The 7 days up to <paramref name="to"/> on the network <paramref name="net"/>, from the history files.</summary>
    public static Week Of(string net, DateTime to)
    {
        var from = to.AddDays(-7);
        var devices = Inventory.Data.Devices.Where(d => d.Net == net && d.LastSeen >= from).ToList();
        var samples = History.Of(devices, from, to);
        return Of(devices.Select(d => (d, samples[d])), from, to);
    }

    /// <summary>The week from each device's samples (pure: tested).</summary>
    public static Week Of(IEnumerable<(Device Device, List<Sample> Samples)> devices, DateTime from, DateTime to)
    {
        var list = devices.ToList();
        var uptimes = new List<Uptime>();
        var hourSum = new double[24];
        var hourSeen = new bool[24];
        foreach (var (d, samples) in list)
        {
            if (samples.Count == 0) continue;
            uptimes.Add(new Uptime(d, samples.Count(s => s.Online) / (double)samples.Count, samples.Count));
            // this device's share online at each hour; added up over devices = devices online then on average
            foreach (var hour in samples.GroupBy(s => s.At.Hour))
            {
                hourSum[hour.Key] += hour.Count(s => s.Online) / (double)hour.Count();
                hourSeen[hour.Key] = true;
            }
        }
        var seen = list.Where(x => x.Samples.Any(s => s.Online) || x.Device.LastSeen >= from && x.Device.Online).Select(x => x.Device).ToList();
        return new Week(from, to,
            seen,
            list.Select(x => x.Device).Where(d => d.FirstSeen >= from && d.FirstSeen <= to).OrderByDescending(d => d.FirstSeen).ToList(),
            uptimes.OrderByDescending(u => u.Share).ThenBy(u => u.Device.Display, StringComparer.CurrentCultureIgnoreCase).ToList(),
            hourSum.Select((v, h) => hourSeen[h] ? (double?)Math.Round(v, 2) : null).ToArray());
    }

    /// <summary>The card's line: "12 devices, 2 new, busiest around 20:00."</summary>
    public static string Line(Week w) =>
        $"{w.Seen.Count} device{(w.Seen.Count == 1 ? "" : "s")} seen, {(w.New.Count == 0 ? "none" : w.New.Count.ToString(CultureInfo.CurrentCulture))} new" +
        (w.Busiest is { } h ? $", busiest around {h:00}:00." : ".");

    /// <summary>A device's history as CSV (Excel opens it: BOM, the system's list separator is not assumed, commas and quotes).</summary>
    public static void SaveCsv(Device d, IEnumerable<Sample> samples, string path)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Time,Online,Ping (ms),Device,Address,MAC");
        static string Q(string v) => v.Contains(',') || v.Contains('"') ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        foreach (var s in samples)
            sb.AppendLine(string.Join(',',
                s.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                s.Online ? "yes" : "no",
                s.Rtt?.ToString(CultureInfo.InvariantCulture) ?? "",
                Q(d.Display), d.Ip, d.Mac ?? ""));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }
}
