using System.IO;
using System.Text.Json;

namespace NetDeck.Services;

internal static class Paths
{
    private static (string? Env, string Dir)? _data;

    /// <summary>%AppData%\NetDeck, or NETDECK_DATA (tests). Created the first time it's asked for.</summary>
    public static string Data
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("NETDECK_DATA");
            if (_data is { } d && d.Env == env) return d.Dir;
            var dir = string.IsNullOrWhiteSpace(env)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetDeck")
                : env;
            Directory.CreateDirectory(dir);
            _data = (env, dir);
            return dir;
        }
    }

    /// <summary>Writes a file whole or not at all (a temp file, then moved over it): a crash never leaves half a file.</summary>
    public static void WriteAtomic(string path, string text)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }

    public static string Settings => Path.Combine(Data, "settings.json");
    public static string Devices => Path.Combine(Data, "devices.json");
    public static string ErrorLog => Path.Combine(Data, "error.log");
    /// <summary>Left by "NetDeck.exe --quit"; the running NetDeck exits when it appears.</summary>
    public static string QuitRequest => Path.Combine(Data, "quit.request");

    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
}

internal static class Log
{
    private static readonly object Gate = new();

    public static void Write(Exception error, string where) => Write($"{where}: {error}");

    public static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                var path = Paths.ErrorLog;
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {text}{Environment.NewLine}");
            }
        }
        catch { }
    }
}

/// <summary>NetDeck's settings (settings.json in the data folder).</summary>
internal sealed class Settings
{
    /// <summary>Minutes between background scans of the whole network (0 = only when asked).</summary>
    public int ScanMinutes { get; set; } = 5;
    /// <summary>Seconds between pings of favorites and watched devices (their history is finer).</summary>
    public int PingSeconds { get; set; } = 60;
    /// <summary>"" = the network this PC is on; else ranges like "192.168.1.1-254, 10.0.0.0/24".</summary>
    public string Range { get; set; } = "";
    /// <summary>A card when a device never seen before joins.</summary>
    public bool NewDeviceAlerts { get; set; } = true;
    /// <summary>A card for security warnings (router changed, new services, address conflicts).</summary>
    public bool SecurityAlerts { get; set; } = true;
    /// <summary>A sound with alerts.</summary>
    public bool AlertSound { get; set; } = true;
    /// <summary>Days of ping history kept.</summary>
    public int HistoryDays { get; set; } = 30;
    /// <summary>Background scans are paused (tray menu).</summary>
    public bool Paused { get; set; }
    /// <summary>The device list is sorted by "Address", "Name" or "Seen".</summary>
    public string Sort { get; set; } = "Address";
    /// <summary>Set once the first start has turned on starting with Windows (so turning it off sticks).</summary>
    public bool StartupAsked { get; set; }

    // ---------- View menu ----------
    /// <summary>The device list shows online / offline devices (View › Show online / Show offline).</summary>
    public bool ShowOnline { get; set; } = true;
    public bool ShowOffline { get; set; } = true;
    /// <summary>The search / filter / sort row under the title.</summary>
    public bool ShowToolbar { get; set; } = true;
    /// <summary>Clicking a device opens its details on the right.</summary>
    public bool ShowDetails { get; set; } = true;
    /// <summary>Columns left out of the list: "Address", "MAC", "Services", "Ping".</summary>
    public List<string> HiddenColumns { get; set; } = [];
    /// <summary>Sections folded shut ("Online", "Offline").</summary>
    public List<string> Collapsed { get; set; } = [];
    /// <summary>Text size of the window (0.8 to 1.6).</summary>
    public double TextScale { get; set; } = 1.0;

    // ---------- Settings › Performance ----------
    /// <summary>1 (slow, low CPU) to 5 (fast, high CPU): how many addresses are asked at once and how long each is waited for.</summary>
    public int Speed { get; set; } = 3;
    /// <summary>Longer waits and a second round for addresses that didn't answer (finds sleepy devices; slower).</summary>
    public bool HighAccuracy { get; set; }

    // ---------- Settings › Resources ----------
    public bool CheckWeb { get; set; } = true;
    public bool CheckHttps { get; set; } = true;
    public bool CheckFtp { get; set; } = true;
    public bool CheckRdp { get; set; } = true;
    public bool CheckSsh { get; set; } = true;
    public bool CheckTelnet { get; set; }
    public bool CheckVnc { get; set; } = true;
    /// <summary>Shared folders and printers (SMB 445, printing 9100/631).</summary>
    public bool CheckShares { get; set; } = true;
    /// <summary>The user signed in on Windows PCs that announce it (NetBIOS).</summary>
    public bool CheckUser { get; set; } = true;
    /// <summary>Date, time and time zone of Windows PCs that allow asking (NetRemoteTOD).</summary>
    public bool CheckClock { get; set; }
    /// <summary>Names, makers and models devices announce over UPnP (TVs, speakers, printers, routers, NAS).</summary>
    public bool CheckUpnp { get; set; } = true;
    /// <summary>The key combination that opens NetDeck from any app (<see cref="Hotkey.Choices"/>, "Off").</summary>
    public string OpenKey { get; set; } = "Ctrl+Alt+I";
    /// <summary>A card on Monday mornings with last week (the Week page).</summary>
    public bool WeeklyCard { get; set; } = true;
    public DateTime? WeeklyShown { get; set; }
    /// <summary>More TCP ports checked on every device, e.g. "8123, 32400".</summary>
    public string ExtraPorts { get; set; } = "";

    // ---------- Settings › Misc ----------
    /// <summary>Programs that open a device's services ("" = Windows' own: browser, Explorer, ssh in a console).</summary>
    public string HttpProgram { get; set; } = "";
    public string FtpProgram { get; set; } = "";
    public string SshProgram { get; set; } = "";
    public string TelnetProgram { get; set; } = "";
    /// <summary>Every other row of the list a shade lighter.</summary>
    public bool AlternateRows { get; set; } = true;
    /// <summary>Code page NetBIOS names are read in (0 = this PC's own, the OEM code page).</summary>
    public int NetBiosCodePage { get; set; }
    /// <summary>The Settings tab shown last.</summary>
    public string SettingsTab { get; set; } = "General";
}

internal static class Store
{
    private static readonly object Gate = new();
    private static Settings? _current;

    /// <summary>A copy of the settings as they are now.</summary>
    public static Settings Current
    {
        get
        {
            lock (Gate)
            {
                _current ??= Load();
                return Copy(_current);
            }
        }
    }

    public static void Update(Action<Settings> change)
    {
        lock (Gate)
        {
            var s = Copy(_current ??= Load());
            change(s);
            _current = s;
            try { Paths.WriteAtomic(Paths.Settings, JsonSerializer.Serialize(s, Paths.Json)); }
            catch (Exception e) { Log.Write(e, "Settings"); }
        }
    }

    /// <summary>Forgets the settings read (tests switch the data folder).</summary>
    internal static void Reset() { lock (Gate) _current = null; }

    private static Settings Load()
    {
        try
        {
            if (File.Exists(Paths.Settings))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(Paths.Settings)) ?? new Settings();
        }
        catch (Exception e) { Log.Write(e, "Settings"); }
        return new Settings();
    }

    private static Settings Copy(Settings s) => JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s))!;
}
