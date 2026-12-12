using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using NetDeck.Services;
using Deck.Updates;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace NetDeck;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--quit", StringComparer.OrdinalIgnoreCase)) { QuitRunning(); return 0; }

        Updater.Init("NetDeck", Paths.Data, args, enabled: Environment.GetEnvironmentVariable("NETDECK_DATA") is not { Length: > 0 });

        // one NetDeck per Windows user and data folder: a second start only brings the first one's window up
        var key = Environment.GetEnvironmentVariable("NETDECK_DATA") is { Length: > 0 } data
            ? "-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data.ToLowerInvariant())))[..12]
            : "";
        using var mutex = new Mutex(false, @"Local\NetDeck-SingleInstance" + key);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\NetDeck-Show" + key);
        bool first;
        try { first = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { first = true; }
        if (!first)
        {
            show.Set();
            return 0;
        }
        try
        {
            new App(startHidden: args.Contains("--tray", StringComparer.OrdinalIgnoreCase), show).Run();
        }
        finally { mutex.ReleaseMutex(); }
        return 0;
    }

    /// <summary>"NetDeck.exe --quit": asks the running NetDeck (same data folder) to exit and waits up to 15 s for it to be gone.</summary>
    private static void QuitRunning()
    {
        var me = Environment.ProcessId;
        bool Running() => Process.GetProcessesByName("NetDeck").Any(p => p.Id != me);
        if (!Running()) return;
        File.WriteAllText(Paths.QuitRequest, DateTime.UtcNow.ToString("O"));
        var until = DateTime.UtcNow.AddSeconds(15);
        while (Running() && DateTime.UtcNow < until) Thread.Sleep(200);
        try { File.Delete(Paths.QuitRequest); } catch { }
    }
}

/// <summary>NetDeck: the devices on your network, watched from the tray, with alerts, names, wake-on-LAN, port scans and history.</summary>
internal sealed class App : Application
{
    public static string VersionText =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly bool _startHidden;
    private readonly EventWaitHandle _show;
    private Forms.NotifyIcon? _tray;
    private Forms.ToolStripMenuItem? _pauseItem;
    private MainWindow? _window;
    private bool _toldAboutTray;
    private bool _exiting;
    private FileSystemWatcher? _quitWatcher;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly DispatcherTimer _soon = new();
    private DateTime _lastPing = DateTime.MinValue;
    private DateTime _lastHealth = DateTime.MinValue;
    private Hotkey? _hotkey;
    private DateOnly _pruned;

    public new static App Current => (App)Application.Current;

    public App(bool startHidden, EventWaitHandle show)
    {
        _startHidden = startHidden;
        _show = show;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NetDeck;component/Theme.xaml") });
        // a new version installs first (and restarts as it); otherwise the start goes on
        Updater.Start(this, e.Args, quiet: _startHidden, then: Begin);
    }

    private void Begin()
    {
        Ui.DarkTextMenus();
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write(args.Exception, "UI");
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) => { Log.Write(args.Exception, "Task"); args.SetObserved(); };
        SessionEnding += (_, _) => Inventory.Save();

        Inventory.Load();
        // the first start turns on starting with Windows (watching the network is the point); turning it off later sticks
        // (not for a test copy with its own NETDECK_DATA)
        if (!Store.Current.StartupAsked && Environment.GetEnvironmentVariable("NETDECK_DATA") is not { Length: > 0 })
        {
            StartsWithWindows = true;
            Store.Update(s => s.StartupAsked = true);
        }

        _window = new MainWindow();
        _window.Closing += (_, args) =>
        {
            if (_exiting) return;
            args.Cancel = true;
            _window.Hide();
            if (!_toldAboutTray)
            {
                _toldAboutTray = true;
                _tray?.ShowBalloonTip(3000, "NetDeck is still watching",
                    "It keeps checking your network from the tray. Right-click the icon to exit.", Forms.ToolTipIcon.None);
            }
        };

        CreateTray();
        _hotkey = new Hotkey(ShowWindow);
        _hotkey.Set(Store.Current.OpenKey);
        if (!_startHidden) ShowWindow();
        WatchForQuit();
        Updater.AfterStart(_window, isBusy: () => Watch.Scanning, quit: Quit);

        Watch.StateChanged += UpdateTray;
        Watch.Changed += Alerts;
        Watch.Warned += warnings =>
        {
            if (Store.Current.SecurityAlerts) foreach (var w in warnings.Take(4)) AlertWindow.Security(w);
        };
        Inventory.Changed += UpdateTray;
        UpdateTray();

        // the network changed (other Wi-Fi, cable in or out) or the PC woke up: scan a little later, once it settled
        _soon.Tick += (_, _) =>
        {
            _soon.Stop();
            if (!Store.Current.Paused) _ = Watch.Scan(false);
        };
        NetworkChange.NetworkAddressChanged += (_, _) => Dispatcher.BeginInvoke(() => ScanSoon(8));
        SystemEvents.PowerModeChanged += (_, args) =>
        {
            if (args.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(() => ScanSoon(15));
        };

        _clock.Tick += (_, _) => Tick();
        _clock.Start();
        Dispatcher.BeginInvoke(() => { _ = Watch.Scan(false); }, DispatcherPriority.ApplicationIdle);

        new Thread(() =>
        {
            while (true)
            {
                try { _show.WaitOne(); }
                catch (ObjectDisposedException) { return; }
                Dispatcher.BeginInvoke(ShowWindow);
            }
        }) { IsBackground = true, Name = "NetDeck show" }.Start();
    }

    private void ScanSoon(int seconds)
    {
        _soon.Stop();
        _soon.Interval = TimeSpan.FromSeconds(seconds);
        _soon.Start();
    }

    /// <summary>Every 10 seconds: a scan when one is due, the watched devices' pings, and once a day old history out.</summary>
    private void Tick()
    {
        var s = Store.Current;
        var now = DateTime.Now;
        if (_pruned != DateOnly.FromDateTime(now))
        {
            _pruned = DateOnly.FromDateTime(now);
            History.Prune(s.HistoryDays);
            Health.Prune(s.HistoryDays);
        }
        if (s.Paused || Watch.Scanning) return;
        CheckPresence();
        // Monday from 9:00: last week, once
        if (s.WeeklyCard && now.DayOfWeek == DayOfWeek.Monday && now.Hour >= 9 && s.WeeklyShown?.Date != now.Date && Inventory.Current is { } here
            && Inventory.Data.Devices.Any(d => d.Net == here.Id && d.FirstSeen < now.AddDays(-2)))
        {
            Store.Update(x => x.WeeklyShown = now);
            AlertWindow.Weekly(here.Name, Summary.Line(Summary.Of(here.Id, now.Date)));
        }
        if (s.ScanMinutes > 0 && (Watch.LastScan is not { } last || now - last >= TimeSpan.FromMinutes(s.ScanMinutes)))
        {
            _ = Watch.Scan(false);
            return;
        }
        // Wi-Fi and router health, once a minute (not while a scan fills the network)
        if (now - _lastHealth >= TimeSpan.FromMinutes(1) && Watch.Net is { } net && Inventory.Current is { } info)
        {
            _lastHealth = now;
            _ = Health.Measure(net, info.Id);
        }
        if (now - _lastPing >= TimeSpan.FromSeconds(Math.Max(15, s.PingSeconds)))
        {
            _lastPing = now;
            _ = Watch.PingWatched();
        }
    }

    /// <summary>Cards for new devices (when on), and for watched devices coming or going.</summary>
    private void Alerts(Changes c)
    {
        var s = Store.Current;
        if (s.NewDeviceAlerts)
        {
            foreach (var d in c.New.Take(3)) AlertWindow.NewDevice(d);
            if (c.New.Count > 3) AlertWindow.Many(c.New.Count - 3);
        }
        foreach (var d in c.Up.Where(d => d.WatchOnline)) AlertWindow.Presence(d, true);
        foreach (var d in c.Down.Where(d => d.WatchOffline)) AlertWindow.Presence(d, false);
        CheckPresence();
    }

    /// <summary>Who arrived or left (after every check, and every 10 s for departures waiting out their grace time).</summary>
    private static void CheckPresence()
    {
        if (Inventory.Current is not { } net || Inventory.Data.People.Count == 0) return;
        var (events, changed) = Presence.Step(Inventory.Data, net.Id, DateTime.Now);
        if (changed) Inventory.Change();
        foreach (var e in events)
            if (e.Arrived ? e.Person.AlertArrive : e.Person.AlertLeave) AlertWindow.Person(e);
    }

    private void CreateTray()
    {
        var iconStream = GetResourceStream(new Uri("pack://application:,,,/Assets/icon.ico"))!.Stream;
        var menu = new Forms.ContextMenuStrip();
        TrayMenu.Style(menu);
        menu.Items.Add(TrayMenu.Item("Open NetDeck", TrayMenu.OpenGlyph, (_, _) => ShowWindow()));
        menu.Items.Add(TrayMenu.Item("Scan now", TrayMenu.ScanGlyph, (_, _) => { _ = Watch.Scan(true); }));
        menu.Items.Add(TrayMenu.Item("Wake a computer", TrayMenu.WakeGlyph, (_, _) => ShowPage("Tools")));
        menu.Items.Add(TrayMenu.Separator());
        _pauseItem = TrayMenu.Item("Pause watching", TrayMenu.PauseGlyph, (_, _) => SetPaused(!Store.Current.Paused), Store.Current.Paused);
        menu.Items.Add(_pauseItem);
        menu.Items.Add(TrayMenu.Separator());
        menu.Items.Add(TrayMenu.Item("Exit", TrayMenu.ExitGlyph, (_, _) => Quit()));
        TrayMenu.Fit(menu);
        _tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(iconStream, Forms.SystemInformation.SmallIconSize),
            Text = "NetDeck",
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left) ShowWindow();
        };
        _tray.BalloonTipClicked += (_, _) => ShowWindow();
    }

    /// <summary>Pauses or resumes the background scans and pings (scans asked for still run).</summary>
    public void SetPaused(bool paused)
    {
        Store.Update(s => s.Paused = paused);
        if (_pauseItem is not null) _pauseItem.Checked = paused;
        UpdateTray();
        _window?.UpdateStatus();
    }

    /// <summary>The tray icon's tooltip: the network, how many devices are online, new ones (Windows allows 127 characters).</summary>
    private void UpdateTray()
    {
        if (_tray is null) return;
        var lines = new List<string> { "NetDeck" + (Inventory.Current is { } n ? " · " + n.Name : "") };
        if (Watch.Scanning) lines.Add(Watch.Total > 0 ? $"Scanning… {Watch.Done} of {Watch.Total}" : "Scanning…");
        else if (Watch.Problem is { } p) lines.Add(p);
        else
        {
            var devices = Inventory.OnCurrent.ToList();
            var online = devices.Count(d => d.Online);
            var fresh = devices.Count(d => !d.Known);
            lines.Add((online == 1 ? "1 device online" : $"{online} devices online") + (fresh > 0 ? $", {fresh} new" : ""));
        }
        if (Store.Current.Paused) lines.Add("Watching paused");
        else if (Watch.LastScan is { } last) lines.Add("Last scan " + last.ToString("HH:mm"));
        var text = string.Join("\n", lines);
        _tray.Text = text.Length > 127 ? text[..126] + "…" : text;
    }

    /// <summary>"NetDeck.exe --quit" leaves a request file: exit when it appears.</summary>
    private void WatchForQuit()
    {
        try
        {
            try { File.Delete(Paths.QuitRequest); } catch { }
            _quitWatcher = new FileSystemWatcher(Paths.Data, "*.request") { EnableRaisingEvents = true };
            void Seen(object _, FileSystemEventArgs e) => Dispatcher.BeginInvoke(() =>
            {
                if (!_exiting && string.Equals(e.FullPath, Paths.QuitRequest, StringComparison.OrdinalIgnoreCase)) Quit();
            });
            _quitWatcher.Created += Seen;
            _quitWatcher.Changed += Seen;
        }
        catch (Exception e) { Log.Write(e, "Quit watcher"); }
    }

    public void ShowWindow()
    {
        if (_window is null || _exiting) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>Opens the window on a page ("Devices", "Favorites", "New", "Tools", "Settings"), on a device when given.</summary>
    public void ShowPage(string page, string? device = null)
    {
        ShowWindow();
        _window?.Go(page, device);
    }

    public MainWindow? Window => _window;

    /// <summary>Listens for another open-NetDeck key combination; false when another app has it.</summary>
    public bool SetOpenKey(string name)
    {
        Store.Update(x => x.OpenKey = name);
        return _hotkey?.Set(name) ?? false;
    }

    public void Quit()
    {
        _exiting = true;
        _hotkey?.Dispose();
        _clock.Stop();
        Watch.Cancel();
        Inventory.Save();
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        _window?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Inventory.Save();
        base.OnExit(e);
    }

    /// <summary>Gives a window Windows' dark title bar.</summary>
    public static void DarkTitleBar(Window window) =>
        window.SourceInitialized += (_, _) => Native.DarkTitleBar(new System.Windows.Interop.WindowInteropHelper(window).Handle);

    // ---------- start with Windows (HKCU Run, "--tray") ----------

    public static bool StartsWithWindows
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue("NetDeck") is string;
            }
            catch { return false; }
        }
        set
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value && Environment.ProcessPath is { } exe) key.SetValue("NetDeck", $"\"{exe}\" --tray");
                else key.DeleteValue("NetDeck", throwOnMissingValue: false);
            }
            catch (Exception e) { Log.Write(e, "Start with Windows"); }
        }
    }
}
