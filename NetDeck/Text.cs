using System.Globalization;

namespace NetDeck;

/// <summary>Shared wording for times ("5 min ago", "yesterday 14:05").</summary>
internal static class Text
{
    /// <summary>How long ago: "just now", "5 min ago", "3 h ago", "yesterday 14:05", "Mon 14:05", "12 Dec", "12 Dec 2025".</summary>
    public static string Ago(DateTime at, DateTime now)
    {
        var span = now - at;
        if (span < TimeSpan.FromMinutes(1)) return "just now";
        if (span < TimeSpan.FromHours(1)) return $"{(int)span.TotalMinutes} min ago";
        if (span < TimeSpan.FromHours(12) || at.Date == now.Date) return $"{(int)span.TotalHours} h ago";
        if (at.Date == now.Date.AddDays(-1)) return "yesterday " + Time(at);
        if (span < TimeSpan.FromDays(6)) return at.ToString("ddd ", CultureInfo.CurrentCulture) + Time(at);
        return at.Year == now.Year ? at.ToString("d MMM", CultureInfo.CurrentCulture) : at.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
    }

    /// <summary>A time of day as the PC shows it (24-hour or 12-hour).</summary>
    public static string Time(DateTime t) =>
        CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H') ? t.ToString("HH:mm") : t.ToString("h:mm tt", CultureInfo.CurrentCulture);

    /// <summary>A date and time in full: "Thu 10 Dec 2026, 14:05".</summary>
    public static string Full(DateTime t) => t.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture) + ", " + Time(t);
}
