using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using NetDeck.Services;

namespace NetDeck;

/// <summary>Settings in tabs: General, Performance (speed, accuracy), Resources (what each scan checks), Misc (programs, look, stored data).</summary>
internal sealed partial class MainWindow
{
    private static readonly string[] SettingsTabs = ["General", "Performance", "Resources", "Misc"];

    private UIElement SettingsPage()
    {
        var tab = Array.IndexOf(SettingsTabs, Store.Current.SettingsTab) >= 0 ? Store.Current.SettingsTab : "General";
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
        foreach (var t in SettingsTabs)
        {
            var current = t == tab;
            var b = new Button
            {
                Content = new TextBlock { Text = t, FontSize = 13.5, FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal },
                Padding = new Thickness(16, 7, 16, 7),
                Margin = new Thickness(0, 0, 6, 0),
                Background = current ? Ui.R("Card") : Brushes.Transparent,
                BorderBrush = current ? Ui.R("Accent") : Brushes.Transparent
            };
            Ui.AutomationName(b, t + " settings");
            b.Click += (_, _) => { Store.Update(x => x.SettingsTab = t); Redraw(); };
            tabs.Children.Add(b);
        }
        var body = tab switch
        {
            "Performance" => PerformanceTab(),
            "Resources" => ResourcesTab(),
            "Misc" => MiscTab(),
            _ => GeneralTab()
        };
        var page = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        page.Children.Add(tabs);
        page.Children.Add(body);
        return Page("Settings", page);
    }

    // ---------- Performance ----------

    private static readonly string[] SpeedNames = ["Slowest", "Slow", "Normal", "Fast", "Fastest"];

    private StackPanel PerformanceTab()
    {
        var s = Store.Current;
        var page = new StackPanel();

        var slider = new Slider { Minimum = 1, Maximum = 5, TickFrequency = 1, IsSnapToTickEnabled = true, TickPlacement = System.Windows.Controls.Primitives.TickPlacement.BottomRight, Value = Math.Clamp(s.Speed, 1, 5), Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
        Ui.AutomationName(slider, "Scanning speed");
        var ends = new Grid { Width = 420, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        ends.Children.Add(Ui.Muted("Slow scanning,\nlow CPU usage", 12));
        var fast = Ui.Muted("Fast scanning,\nhigh CPU usage", 12);
        fast.HorizontalAlignment = HorizontalAlignment.Right;
        fast.TextAlignment = TextAlignment.Right;
        ends.Children.Add(fast);
        var paceText = Ui.Muted("", 12.5, new Thickness(0, 12, 0, 0));
        var accurate = Ui.Switch("High-accuracy scanning (lower speed)", s.HighAccuracy, v => { Store.Update(x => x.HighAccuracy = v); ShowPace(); });
        accurate.Margin = new Thickness(0, 18, 0, 0);
        void ShowPace()
        {
            var p = Scanner.Pace.Of(Store.Current);
            paceText.Text = $"{SpeedNames[(int)slider.Value - 1]}: {p.Parallel} addresses at once, pings waited for {p.PingMs} ms, names {p.NameMs} ms, services {p.PortMs} ms"
                + (p.SecondRound ? "; addresses that don't answer are asked a second time." : ".");
        }
        slider.ValueChanged += (_, _) => { Store.Update(x => x.Speed = (int)slider.Value); ShowPace(); };
        ShowPace();

        var speed = new StackPanel();
        speed.Children.Add(slider);
        speed.Children.Add(ends);
        speed.Children.Add(paceText);
        speed.Children.Add(accurate);
        speed.Children.Add(Ui.Muted("High accuracy waits longer for every answer and asks the silent addresses again, so sleeping phones and slow Wi-Fi devices are found more often. A scan then takes about twice as long.", 12, new Thickness(0, 8, 0, 0)));
        page.Children.Add(Ui.Card("Scanning speed", "How hard a scan works. Faster asks more addresses at once and waits less for each; on a busy or weak Wi-Fi, slower finds more.", speed));
        return page;
    }

    // ---------- Resources ----------

    private StackPanel ResourcesTab()
    {
        var s = Store.Current;
        var page = new StackPanel();

        var services = new StackPanel();
        void Check(string label, bool on, Action<Settings, bool> set, double top = 8)
        {
            var box = Ui.Switch(label, on, v => Store.Update(x => set(x, v)));
            box.Margin = new Thickness(0, top == 0 ? 0 : 12, 0, 0);
            services.Children.Add(box);
        }
        Check("Web pages (HTTP: ports 80, 8080)", s.CheckWeb, (x, v) => x.CheckWeb = v, 0);
        Check("Secure web pages (HTTPS: port 443)", s.CheckHttps, (x, v) => x.CheckHttps = v);
        Check("Remote Desktop (RDP: port 3389)", s.CheckRdp, (x, v) => x.CheckRdp = v);
        Check("Shared folders and printers (SMB 445, printing 9100 and 631)", s.CheckShares, (x, v) => x.CheckShares = v);
        Check("FTP (port 21)", s.CheckFtp, (x, v) => x.CheckFtp = v);
        Check("SSH (port 22)", s.CheckSsh, (x, v) => x.CheckSsh = v);
        Check("Telnet (port 23)", s.CheckTelnet, (x, v) => x.CheckTelnet = v);
        Check("Screen sharing (VNC: port 5900)", s.CheckVnc, (x, v) => x.CheckVnc = v);
        page.Children.Add(Ui.Card("Scan resources", "What each scan checks on every device found (new devices at once, the others once an hour or when you press Scan now). Fewer checks = quicker scans.", services));

        var info = new StackPanel();
        var user = Ui.Switch("Active user name", s.CheckUser, v => Store.Update(x => x.CheckUser = v));
        info.Children.Add(user);
        info.Children.Add(Ui.Muted("The user signed in on PCs that announce it over NetBIOS (older Windows, Samba). Most new Windows PCs don't.", 12, new Thickness(0, 4, 0, 0)));
        var clock = Ui.Switch("Date, time, time zone", s.CheckClock, v => Store.Update(x => x.CheckClock = v));
        clock.Margin = new Thickness(0, 14, 0, 0);
        info.Children.Add(clock);
        info.Children.Add(Ui.Muted("Asks Windows PCs and NAS boxes with shared folders for their clock, and shows how far it is from this PC's. Many refuse without a password.", 12, new Thickness(0, 4, 0, 0)));
        var upnp = Ui.Switch("Names and models (UPnP)", s.CheckUpnp, v => Store.Update(x => x.CheckUpnp = v));
        upnp.Margin = new Thickness(0, 14, 0, 0);
        info.Children.Add(upnp);
        info.Children.Add(Ui.Muted("Asks devices on this network to describe themselves (TVs, speakers, printers, routers, NAS boxes): a name like \"Living Room TV\", and the maker and model.", 12, new Thickness(0, 4, 0, 0)));
        page.Children.Add(Ui.Card("Device details", "Asked together with each device's name.", info));

        var extra = new TextBox { Width = 420, Text = s.ExtraPorts };
        var extraBox = Ui.HintBox(extra, "e.g. 8123, 32400, 4899");
        extraBox.HorizontalAlignment = HorizontalAlignment.Left;
        var extraNote = Ui.Muted("", 12.5, new Thickness(0, 6, 0, 0));
        void CheckExtra()
        {
            var text = extra.Text.Trim();
            var ports = text.Length == 0 ? [] : Ports.Parse(text);
            extraNote.Text = ports is null ? "Type ports like 8123, 32400 or a range like 8000-8010 (1 to 65535)." : ports.Count == 0 ? "None." : ports.Count > 64 ? "Only the first 64 are checked." : $"{ports.Count} more port{(ports.Count == 1 ? "" : "s")} on every device.";
            extraNote.Foreground = ports is null ? Ui.R("Danger") : Ui.R("Muted");
            if (ports is not null) Store.Update(x => x.ExtraPorts = text);
        }
        extra.TextChanged += (_, _) => CheckExtra();
        CheckExtra();
        var more = new StackPanel();
        more.Children.Add(extraBox);
        more.Children.Add(extraNote);
        page.Children.Add(Ui.Card("More ports", "Other services you want to see on every device (Home Assistant 8123, Plex 32400, a remote-control program's port...). They're listed in each device's details.", more));
        return page;
    }

    // ---------- Misc ----------

    private static readonly (int CodePage, string Name)[] Charsets =
    [
        (0, "This PC's own (default)"), (1253, "Greek (Windows-1253)"), (737, "Greek (DOS 737)"), (1252, "Western European (Windows-1252)"),
        (850, "Western European (DOS 850)"), (437, "US (DOS 437)"), (1250, "Central European (Windows-1250)"), (1251, "Cyrillic (Windows-1251)"),
        (866, "Cyrillic (DOS 866)"), (1254, "Turkish (Windows-1254)"), (932, "Japanese (Shift-JIS)"), (936, "Chinese Simplified (GBK)"),
        (950, "Chinese Traditional (Big5)"), (949, "Korean"), (65001, "UTF-8"),
    ];

    private StackPanel MiscTab()
    {
        var s = Store.Current;
        var page = new StackPanel();

        // programs
        var programs = new Grid();
        programs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        programs.ColumnDefinitions.Add(new ColumnDefinition());
        programs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        void Program(string label, string value, string hint, Action<Settings, string> set)
        {
            var row = programs.RowDefinitions.Count;
            programs.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = new TextBlock { Text = label, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(l, row);
            programs.Children.Add(l);
            var box = new TextBox { Text = value };
            var boxed = Ui.HintBox(box, hint);
            Ui.AutomationName(box, label + " program");
            boxed.Margin = new Thickness(0, 4, 8, 4);
            box.TextChanged += (_, _) => Store.Update(x => set(x, box.Text.Trim()));
            Grid.SetRow(boxed, row);
            Grid.SetColumn(boxed, 1);
            programs.Children.Add(boxed);
            var browse = new Button { Content = "…", Width = 40, ToolTip = "Pick the program" };
            Ui.AutomationName(browse, "Pick the " + label + " program");
            browse.Click += (_, _) =>
            {
                var pick = new OpenFileDialog { Title = label + " program", Filter = "Programs (*.exe)|*.exe" };
                if (pick.ShowDialog(this) == true) box.Text = pick.FileName;
            };
            Grid.SetRow(browse, row);
            Grid.SetColumn(browse, 2);
            programs.Children.Add(browse);
        }
        Program("HTTP client", s.HttpProgram, "Your default browser", (x, v) => x.HttpProgram = v);
        Program("FTP client", s.FtpProgram, "File Explorer", (x, v) => x.FtpProgram = v);
        Program("SSH", s.SshProgram, "Windows' ssh, in a console", (x, v) => x.SshProgram = v);
        Program("Telnet", s.TelnetProgram, "Windows' telnet, in a console", (x, v) => x.TelnetProgram = v);
        page.Children.Add(Ui.Card("Programs", "What opens a device's services when you click them. Leave a box empty for Windows' own. The program gets the device's address (the web address for HTTP, ftp://… for FTP), e.g. PuTTY for SSH and Telnet.", programs));

        // look
        var look = new StackPanel();
        look.Children.Add(Ui.Switch("Alternate background color in tables", s.AlternateRows, v => Store.Update(x => x.AlternateRows = v)));
        page.Children.Add(Ui.Card("Look", "Every other row of the device list a shade lighter, easier to follow across.", look));

        // NetBIOS charset
        var charset = new ComboBox { Width = 320, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = Charsets.Select(c => c.Name).ToList() };
        Ui.AutomationName(charset, "NetBIOS names charset");
        charset.SelectedIndex = Math.Max(0, Array.FindIndex(Charsets, c => c.CodePage == s.NetBiosCodePage));
        charset.SelectionChanged += (_, _) => { if (charset.SelectedIndex >= 0) Store.Update(x => x.NetBiosCodePage = Charsets[charset.SelectedIndex].CodePage); };
        var nb = new StackPanel();
        nb.Children.Add(charset);
        nb.Children.Add(Ui.Muted($"This PC's own is code page {System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage}. Press Scan now after changing it.", 12, new Thickness(0, 6, 0, 0)));
        page.Children.Add(Ui.Card("NetBIOS names charset", "How names of Windows PCs with letters outside A–Z (Greek, accents) are read. Pick the language the other PCs' Windows is in if their names show wrong.", nb));

        // stored data
        var data = new StackPanel();
        var clear = new Button { Content = "Delete saved names, kinds and notes", HorizontalAlignment = HorizontalAlignment.Left, Style = Ui.S("DangerButton") };
        Ui.AutomationName(clear, "Delete saved names, kinds and notes");
        clear.Click += (_, _) =>
        {
            if (!Dialog.Confirm(this, "Delete names, kinds and notes?", "Every device on every network loses the name, kind, icon, tags and notes you gave it, its star and who it belongs to (the people stay). The devices themselves and their history stay.", "Delete")) return;
            Inventory.Change(() =>
            {
                foreach (var d in Inventory.Data.Devices)
                {
                    d.Name = null;
                    d.Kind = "";
                    d.Tags.Clear();
                    d.Icon = null;
                    d.Notes = "";
                    d.Favorite = false;
                    d.Owner = null;
                }
            });
        };
        var forget = new Button { Content = "Delete all devices and history", HorizontalAlignment = HorizontalAlignment.Left, Style = Ui.S("DangerButton"), Margin = new Thickness(0, 10, 0, 0) };
        Ui.AutomationName(forget, "Delete all devices and history");
        forget.Click += (_, _) =>
        {
            if (!Dialog.Confirm(this, "Delete everything NetDeck has stored?", "All networks, devices (with their names, MACs and notes) and the whole history go. The next scan starts fresh, taking what's on the network then as known.", "Delete all")) return;
            _selected = null;
            Inventory.Change(() =>
            {
                Inventory.Data.Devices.Clear();
                Inventory.Data.Networks.Clear();
                Inventory.Data.People.Clear();
                Inventory.Data.Warnings.Clear();
                Inventory.Data.ConflictsChecked = null;
                Inventory.Data.WakeGroups.Clear();
                Inventory.Current = null;
            });
            History.Clear();
            Health.Clear();
            UpdateStatus();
            _ = Watch.Scan(true);
        };
        data.Children.Add(clear);
        data.Children.Add(forget);
        page.Children.Add(Ui.Card("Stored data", "What NetDeck keeps about devices, on this PC only.", data));

        return page;
    }
}
