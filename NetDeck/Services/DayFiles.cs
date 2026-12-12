using System.Globalization;
using System.IO;

namespace NetDeck.Services;

/// <summary>
/// A folder of one text file a day (yyyy-MM-dd.txt), appended to and read line by line: the device history and the health
/// checks. Past days are read once and kept (parsed); today's file is read again each time (it grows).
/// </summary>
internal sealed class DayFiles<T>(string folder, Func<DateOnly, string, T?> parse) where T : class
{
    private readonly Dictionary<DateOnly, List<T>> _cache = [];

    private string Folder
    {
        get
        {
            var dir = Path.Combine(Paths.Data, folder);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private string FileOf(DateOnly day) => Path.Combine(Folder, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt");

    /// <summary>Adds a line to the day of <paramref name="at"/>.</summary>
    public void Append(DateTime at, string line)
    {
        try { File.AppendAllText(FileOf(DateOnly.FromDateTime(at)), line + Environment.NewLine); }
        catch (Exception e) { Log.Write(e, folder + " file"); }
    }

    /// <summary>A day's parsed lines (lines that don't parse are skipped).</summary>
    public List<T> Day(DateOnly day)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        lock (_cache) if (day < today && _cache.TryGetValue(day, out var kept)) return kept;
        List<T> list;
        try { list = File.Exists(FileOf(day)) ? File.ReadLines(FileOf(day)).Select(l => parse(day, l)).OfType<T>().ToList() : []; }
        catch (IOException) { list = []; }
        if (day < today) lock (_cache) _cache[day] = list;
        return list;
    }

    /// <summary>The days from <paramref name="from"/> to <paramref name="to"/>, oldest first.</summary>
    public IEnumerable<T> Days(DateTime from, DateTime to)
    {
        for (var day = DateOnly.FromDateTime(from); day <= DateOnly.FromDateTime(to); day = day.AddDays(1))
            foreach (var item in Day(day)) yield return item;
    }

    /// <summary>Deletes the days older than <paramref name="days"/> (at least 1).</summary>
    public void Prune(int days)
    {
        var oldest = DateOnly.FromDateTime(DateTime.Now).AddDays(-Math.Max(1, days));
        Delete(day => day < oldest);
    }

    /// <summary>Deletes every day.</summary>
    public void Clear() => Delete(_ => true);

    private void Delete(Func<DateOnly, bool> which)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(Folder, "*.txt"))
                if (DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && which(day))
                    File.Delete(file);
        }
        catch (Exception e) { Log.Write(e, "Delete " + folder); }
        lock (_cache) _cache.Clear();
    }
}
