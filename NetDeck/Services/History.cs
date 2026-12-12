using System.Globalization;

namespace NetDeck.Services;

/// <summary>One moment of a device's history: online or not, and its ping time (null: answered ARP only, or offline).</summary>
internal readonly record struct Sample(DateTime At, bool Online, int? Rtt);

/// <summary>
/// Who was online when: one text file a day in history\ (yyyy-MM-dd.txt). A full scan writes
/// "HH:mm:ss  S  net  id=rtt;id=a;..." (the devices that answered; every other device of that network was offline then);
/// a ping round writes "HH:mm:ss  P  net  id=rtt;id=-" (only the devices it asked). "a" = ARP only, "-" = no answer.
/// </summary>
internal static class History
{
    /// <summary>One line of a day's file, read once: its time, scan or ping round, network, and id → "rtt" / "a" / "-".</summary>
    private sealed record Line(DateTime At, bool Scan, string Net, Dictionary<string, string> Items);

    private static readonly DayFiles<Line> Files = new("history", Parse);

    public static void Scan(string net, IEnumerable<Device> online, DateTime now) =>
        Append(now, "S", net, online.Select(d => d.Id + "=" + Value(d)));

    public static void Pings(string net, IEnumerable<Device> asked, DateTime now) =>
        Append(now, "P", net, asked.Select(d => d.Id + "=" + (d.Online && d.Misses == 0 ? Value(d) : "-")));

    private static string Value(Device d) => d.Rtt is { } r ? r.ToString(CultureInfo.InvariantCulture) : "a";

    private static void Append(DateTime now, string kind, string net, IEnumerable<string> items) =>
        Files.Append(now, $"{now:HH:mm:ss}\t{kind}\t{net}\t{string.Join(';', items)}");

    private static Line? Parse(DateOnly day, string text)
    {
        var parts = text.Split('\t');
        if (parts.Length < 4 || !TimeOnly.TryParseExact(parts[0], "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        var items = new Dictionary<string, string>();
        foreach (var item in parts[3].Split(';', StringSplitOptions.RemoveEmptyEntries))
            if (item.LastIndexOf('=') is var eq and > 0) items[item[..eq]] = item[(eq + 1)..];
        return new Line(day.ToDateTime(time), parts[1] == "S", parts[2], items);
    }

    /// <summary>The device's samples between two times, oldest first.</summary>
    public static List<Sample> Of(Device d, DateTime from, DateTime to) => Of([d], from, to)[d];

    /// <summary>
    /// Several devices' samples between two times, in one pass over the files. A full scan without the
    /// device means offline; a ping round only counts for the devices it asked.
    /// </summary>
    public static Dictionary<Device, List<Sample>> Of(IReadOnlyCollection<Device> devices, DateTime from, DateTime to)
    {
        var result = devices.Distinct().ToDictionary(d => d, _ => new List<Sample>());
        var byNet = result.Keys.GroupBy(d => d.Net).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var line in Files.Days(from, to))
        {
            if (line.At < from || line.At > to || !byNet.TryGetValue(line.Net, out var mine)) continue;
            foreach (var d in mine)
            {
                if (line.At < d.FirstSeen.AddSeconds(-1)) continue;
                var found = line.Items.TryGetValue(d.Id, out var value);
                if (!line.Scan && !found) continue;
                result[d].Add(!found || value == "-"
                    ? new Sample(line.At, false, null)
                    : new Sample(line.At, true, int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) ? ms : null));
            }
        }
        return result;
    }

    /// <summary>
    /// The share of samples online in each of <paramref name="count"/> slots of <paramref name="slot"/> from
    /// <paramref name="from"/> (null: no samples then, NetDeck or the PC was off).
    /// </summary>
    public static double?[] Slots(IReadOnlyList<Sample> samples, DateTime from, TimeSpan slot, int count)
    {
        var on = new int[count];
        var all = new int[count];
        foreach (var s in samples)
        {
            var i = (int)((s.At - from).Ticks / slot.Ticks);
            if (i < 0 || i >= count) continue;
            all[i]++;
            if (s.Online) on[i]++;
        }
        return Enumerable.Range(0, count).Select(i => all[i] == 0 ? (double?)null : (double)on[i] / all[i]).ToArray();
    }

    /// <summary>Deletes the days older than the setting.</summary>
    public static void Prune(int days) => Files.Prune(days);

    /// <summary>Deletes all history (Settings › Misc › Delete everything).</summary>
    public static void Clear() => Files.Clear();
}
