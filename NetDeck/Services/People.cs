namespace NetDeck.Services;

/// <summary>Someone whose devices NetDeck knows (their phone, laptop, ...): home when any of them is on the network.</summary>
internal sealed class Person
{
    public string Name { get; set; } = "";
    /// <summary>A card when they arrive / leave.</summary>
    public bool AlertArrive { get; set; }
    public bool AlertLeave { get; set; }
    /// <summary>Home now (null: not known yet), and since when.</summary>
    public bool? Home { get; set; }
    public DateTime? Since { get; set; }
    /// <summary>All their devices went quiet at this time; they count as gone once it's <see cref="Presence.Grace"/> ago.</summary>
    public DateTime? Quiet { get; set; }
    /// <summary>Arrivals and departures, oldest first (the last <see cref="Presence.KeepLog"/>).</summary>
    public List<Visit> Log { get; set; } = [];
}

/// <summary>One arrival (or departure) of a person.</summary>
internal sealed class Visit
{
    public DateTime At { get; set; }
    public bool Arrived { get; set; }
}

/// <summary>An arrival or departure the last check found.</summary>
internal sealed record PersonEvent(Person Person, bool Arrived, DateTime At);

/// <summary>
/// Who's home: a person is home while any of their devices (on the current network) is online. Leaving waits
/// <see cref="Grace"/> after the last device went quiet, so a phone sleeping for a few minutes isn't a departure; the
/// departure time is when they were last seen.
/// </summary>
internal static class Presence
{
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(10);
    public const int KeepLog = 200;

    /// <summary>Updates everyone's state from their devices; the arrivals/departures found, and whether anything changed.</summary>
    public static (List<PersonEvent> Events, bool Changed) Step(NetData data, string net, DateTime now)
    {
        var events = new List<PersonEvent>();
        var changed = false;
        foreach (var p in data.People)
        {
            var devices = Devices(data, net, p.Name);
            if (devices.Count == 0) continue;
            if (devices.Any(d => d.Online))
            {
                if (p.Quiet is not null) { p.Quiet = null; changed = true; }
                if (p.Home == true) continue;
                var first = p.Home is null;
                p.Home = true;
                p.Since = now;
                changed = true;
                if (!first) events.Add(Record(p, true, now));
            }
            else
            {
                var lastSeen = devices.Max(d => d.LastSeen);
                if (p.Home is null)
                {
                    p.Home = false;
                    p.Since = lastSeen;
                    changed = true;
                }
                else if (p.Home == true)
                {
                    if (p.Quiet is null) { p.Quiet = lastSeen; changed = true; }
                    if (now - p.Quiet.Value < Grace) continue;
                    p.Home = false;
                    p.Since = p.Quiet;
                    p.Quiet = null;
                    changed = true;
                    events.Add(Record(p, false, p.Since.Value));
                }
            }
        }
        return (events, changed);
    }

    private static PersonEvent Record(Person p, bool arrived, DateTime at)
    {
        p.Log.Add(new Visit { At = at, Arrived = arrived });
        if (p.Log.Count > KeepLog) p.Log.RemoveRange(0, p.Log.Count - KeepLog);
        return new PersonEvent(p, arrived, at);
    }

    /// <summary>A person's devices on a network.</summary>
    public static List<Device> Devices(NetData data, string net, string person) =>
        data.Devices.Where(d => d.Net == net && d.Owner == person).ToList();

    /// <summary>Renames a person (their devices follow).</summary>
    public static void Rename(NetData data, Person p, string name)
    {
        foreach (var d in data.Devices.Where(d => d.Owner == p.Name)) d.Owner = name;
        p.Name = name;
    }

    /// <summary>Removes a person (their devices belong to nobody).</summary>
    public static void Remove(NetData data, Person p)
    {
        foreach (var d in data.Devices.Where(d => d.Owner == p.Name)) d.Owner = null;
        data.People.Remove(p);
    }
}
