using System.Windows;
using System.Windows.Controls;
using NetDeck.Services;
using K = DeckUpdates.SettingsKit;

namespace NetDeck;

/// <summary>Settings sections: General (this PC), Scanning, Alerts, Networks (history and the networks seen).</summary>
internal sealed partial class MainWindow
{
    private static readonly (int Minutes, string Label)[] ScanChoices = [(0, "Only when I press Scan"), (1, "Every minute"), (2, "Every 2 minutes"), (5, "Every 5 minutes"), (10, "Every 10 minutes"), (15, "Every 15 minutes"), (30, "Every 30 minutes")];
    private static readonly (int Seconds, string Label)[] PingChoices = [(30, "Every 30 seconds"), (60, "Every minute"), (120, "Every 2 minutes"), (300, "Every 5 minutes")];
    private static readonly int[] HistoryChoices = [7, 14, 30, 90, 365];

    private StackPanel GeneralSection()
    {
        var s = Store.Current;
        var keys = Hotkey.Choices.Select(c => c.Name).ToList();
        var keyBox = new ComboBox { Width = 180, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = keys, SelectedIndex = Math.Max(0, keys.IndexOf(s.OpenKey)) };
        Ui.AutomationName(keyBox, "Open NetDeck shortcut");
        var keyNote = Ui.Muted("", 12, new Thickness(0, 6, 0, 0));
        void ShowKeyNote(bool ok) { keyNote.Text = ok ? "" : "Another app already uses that combination: pick another."; keyNote.Foreground = Ui.R("Warn"); }
        keyBox.SelectionChanged += (_, _) => { if (keyBox.SelectedItem is string k) ShowKeyNote(App.Current.SetOpenKey(k) || k == "Off"); };
        return K.Stack(
            K.Heading("Starting NetDeck", first: true),
            K.Switch("Start NetDeck with Windows (in the tray)", null, App.StartsWithWindows, v => App.StartsWithWindows = v),
            K.Switch("Pause watching", "No background scans or alerts until you turn it back on.", s.Paused, v => App.Current.SetPaused(v)),
            K.Card("Open NetDeck from any app", "A key combination that brings the window up.", K.Stack(keyBox, keyNote)),
            K.Heading("This PC"),
            K.Card($"NetDeck {App.VersionText}", $"Everything stays on this PC: {Paths.Data}. Device makers come from a list built into NetDeck ({Vendors.Count:N0} makers); it never goes online."));
    }

    private StackPanel ScanningSection()
    {
        var page = new StackPanel();
        var s = Store.Current;

        // scanning
        var scan = new ComboBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = ScanChoices.Select(c => c.Label).ToList() };
        Ui.AutomationName(scan, "Scan the network");
        scan.SelectedIndex = Math.Max(0, Array.FindIndex(ScanChoices, c => c.Minutes == s.ScanMinutes));
        scan.SelectionChanged += (_, _) => { if (scan.SelectedIndex >= 0) Store.Update(x => x.ScanMinutes = ScanChoices[scan.SelectedIndex].Minutes); };
        var ping = new ComboBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = PingChoices.Select(c => c.Label).ToList() };
        Ui.AutomationName(ping, "Check favorites");
        ping.SelectedIndex = Math.Max(0, Array.FindIndex(PingChoices, c => c.Seconds == s.PingSeconds));
        ping.SelectionChanged += (_, _) => { if (ping.SelectedIndex >= 0) Store.Update(x => x.PingSeconds = PingChoices[ping.SelectedIndex].Seconds); };

        var auto = Networks.Current().FirstOrDefault();
        var autoText = auto is null ? "the network this PC is on" : $"the network this PC is on ({(auto.Prefix < 22 ? Ip.FromUInt(Ip.ToUInt(auto.Address) & Ip.Mask(24)) + "/24" : auto.Cidr)})";
        var range = new TextBox { Width = 420, Text = s.Range, IsEnabled = s.Range.Length > 0 };
        var rangeBox = Ui.HintBox(range, "e.g. 192.168.1.1-254, 10.0.0.0/24");
        rangeBox.HorizontalAlignment = HorizontalAlignment.Left;
        rangeBox.Margin = new Thickness(0, 10, 0, 0);
        var rangeNote = Ui.Muted("", 12.5, new Thickness(0, 6, 0, 0));
        void CheckRange()
        {
            rangeBox.Visibility = range.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            if (!range.IsEnabled) { rangeNote.Text = ""; return; }
            var (hosts, error) = Ip.ParseRanges(range.Text);
            rangeNote.Text = hosts is null ? error : $"{hosts.Count:N0} addresses.";
            rangeNote.Foreground = hosts is null ? Ui.R("Danger") : Ui.R("Muted");
            if (hosts is not null) Store.Update(x => x.Range = range.Text.Trim());
        }
        range.TextChanged += (_, _) => CheckRange();
        var autoSwitch = Ui.Switch("Scan " + autoText, s.Range.Length == 0, v =>
        {
            range.IsEnabled = !v;
            if (v) Store.Update(x => x.Range = "");
            else if (range.Text.Trim().Length == 0 && auto is not null) range.Text = auto.Prefix < 22 ? $"{Ip.FromUInt((Ip.ToUInt(auto.Address) & Ip.Mask(24)) + 1)}-254" : $"{Ip.FromUInt(auto.Network + 1)}-{Ip.FromUInt(auto.Broadcast - 1)}";
            CheckRange();
        });
        CheckRange();
        var scanning = new StackPanel();
        scanning.Children.Add(Ui.Muted("Scan the whole network in the background:", 12.5, new Thickness(0, 0, 0, 6)));
        scanning.Children.Add(scan);
        scanning.Children.Add(Ui.Muted("Check favorites and devices with alerts:", 12.5, new Thickness(0, 14, 0, 6)));
        scanning.Children.Add(ping);
        var rangeHead = autoSwitch;
        rangeHead.Margin = new Thickness(0, 16, 0, 0);
        scanning.Children.Add(rangeHead);
        scanning.Children.Add(rangeBox);
        scanning.Children.Add(rangeNote);
        page.Children.Add(K.Card("Scanning", "A scan asks every address on the network (ARP and ping), then the name and services of each device found. It takes 5 to 20 seconds and stays inside your network.", scanning));

        return page;
    }

    private StackPanel AlertsSection()
    {
        var page = new StackPanel();
        var s = Store.Current;

        // alerts
        var alerts = new StackPanel();
        alerts.Children.Add(Ui.Switch("Tell me when a new device joins", s.NewDeviceAlerts, v => Store.Update(x => x.NewDeviceAlerts = v)));
        var security = Ui.Switch("Warn me about security problems", s.SecurityAlerts, v => Store.Update(x => x.SecurityAlerts = v));
        security.Margin = new Thickness(0, 10, 0, 0);
        alerts.Children.Add(security);
        alerts.Children.Add(Ui.Muted("The router's MAC changing (a new router, or a device pretending to be it), a known device offering a new service, another device taking this PC's address. Warnings are listed on the Devices page either way.", 12, new Thickness(0, 4, 0, 0)));
        var weekly = Ui.Switch("A summary of last week on Monday mornings", s.WeeklyCard, v => Store.Update(x => x.WeeklyCard = v));
        weekly.Margin = new Thickness(0, 10, 0, 0);
        alerts.Children.Add(weekly);
        var sound = Ui.Switch("Play a sound with alerts", s.AlertSound, v => Store.Update(x => x.AlertSound = v));
        sound.Margin = new Thickness(0, 10, 0, 0);
        alerts.Children.Add(sound);
        var test = new Button { Content = "Show a test alert", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0) };
        Ui.AutomationName(test, "Show a test alert");
        test.Click += (_, _) => AlertWindow.Test();
        alerts.Children.Add(test);
        page.Children.Add(K.Card("Alerts", "Cards in the bottom right corner. The first scan of a network learns what's on it without alerts; after that, a device never seen before is new. Alerts for a device coming or going are switched on in its details.", alerts));

        return page;
    }

    private StackPanel NetworksSection()
    {
        var page = new StackPanel();
        var s = Store.Current;

        // history
        var keep = new ComboBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = HistoryChoices.Select(d => d == 365 ? "Keep a year" : $"Keep {d} days").ToList() };
        Ui.AutomationName(keep, "Keep history");
        keep.SelectedIndex = Math.Max(0, Array.IndexOf(HistoryChoices, s.HistoryDays));
        keep.SelectionChanged += (_, _) => { if (keep.SelectedIndex >= 0) { Store.Update(x => x.HistoryDays = HistoryChoices[keep.SelectedIndex]); History.Prune(HistoryChoices[keep.SelectedIndex]); } };
        var folder = new Button { Content = "Open the data folder", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0) };
        Ui.AutomationName(folder, "Open the data folder");
        folder.Click += (_, _) => Open(Paths.Data);
        var history = new StackPanel();
        history.Children.Add(keep);
        history.Children.Add(folder);
        page.Children.Add(K.Card("History", "Who was online when, for each device's uptime and ping charts. A few hundred KB a month.", history));

        // networks
        var networks = new StackPanel();
        foreach (var n in Inventory.Data.Networks.OrderByDescending(n => n.LastSeen))
        {
            var count = Inventory.Data.Devices.Count(d => d.Net == n.Id);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var rename = Ui.SmallButton("Rename", "Rename " + n.Name);
            rename.Click += (_, _) =>
            {
                if (Dialog.Ask(K.Open ?? this, "Rename network", "A name for this network.", n.Name, "Save") is not { } name) return;
                Inventory.Change(() => { n.Name = name; n.Renamed = true; });
                UpdateStatus();
                Redraw();
                K.Refresh();
            };
            buttons.Children.Add(rename);
            if (n != Inventory.Current)
            {
                var forget = Ui.SmallButton("Forget", "Forget " + n.Name);
                forget.Click += (_, _) =>
                {
                    if (!Dialog.Confirm(K.Open ?? this, "Forget " + n.Name + "?", $"Its {count} devices, their names and notes go.", "Forget")) return;
                    Inventory.Change(() =>
                    {
                        Inventory.Data.Devices.RemoveAll(d => d.Net == n.Id);
                        Inventory.Data.Networks.Remove(n);
                    });
                    Redraw();
                    K.Refresh();
                K.Refresh();
                };
                buttons.Children.Add(forget);
            }
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = n.Name + (n == Inventory.Current ? "  (now)" : ""), FontSize = 14, FontWeight = FontWeights.SemiBold });
            text.Children.Add(Ui.Muted($"{count} devices  ·  {n.Cidr}  ·  last scanned {Text.Ago(n.LastSeen, DateTime.Now)}", 12));
            row.Children.Add(text);
            networks.Children.Add(row);
        }
        if (networks.Children.Count == 0) networks.Children.Add(Ui.Muted("None yet.", 13));
        page.Children.Add(K.Card("Networks", "Each network keeps its own devices (home Wi-Fi, a phone's hotspot, ...). NetDeck tells them apart by their router.", networks));

        return page;
    }
}
