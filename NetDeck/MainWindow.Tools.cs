using System.Windows;
using System.Windows.Controls;
using NetDeck.Services;

namespace NetDeck;

/// <summary>The Tools page: wake a computer (or a saved group), ping, traceroute, port scan, name lookup, subnet calculator, and this PC's own network details.</summary>
internal sealed partial class MainWindow
{
    private UIElement ToolsPage()
    {
        var page = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };

        // wake-on-LAN
        var wakeable = Inventory.Data.Devices.Where(d => d.CanWake)
            .OrderByDescending(d => d.Favorite).ThenBy(d => d.Display, StringComparer.CurrentCultureIgnoreCase).ToList();
        var pick = new ComboBox { Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
        pick.ItemsSource = wakeable.Select(d => $"{d.Display}  ·  {d.Mac}" + (d.Online ? "  (online)" : "")).Prepend("A MAC address I type").ToList();
        pick.SelectedIndex = wakeable.Count > 0 ? 1 : 0;
        Ui.AutomationName(pick, "Computer to wake");
        var mac = new TextBox { Width = 360 };
        var macBox = Ui.HintBox(mac, "MAC address, e.g. 3C:7C:3F:12:34:56");
        macBox.HorizontalAlignment = HorizontalAlignment.Left;
        macBox.Margin = new Thickness(0, 8, 0, 0);
        void ShowMac() => macBox.Visibility = pick.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        pick.SelectionChanged += (_, _) => ShowMac();
        ShowMac();
        var wakeNote = Ui.Muted("", 12.5, new Thickness(0, 10, 0, 0));
        var wake = new Button { Content = Ui.IconText("", "Wake up", System.Windows.Media.Brushes.White, 13), Style = Ui.S("AccentButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(14, 8, 14, 8) };
        Ui.AutomationName(wake, "Wake up");
        wake.Click += (_, _) =>
        {
            if (pick.SelectedIndex > 0) { WakeDevice(wakeable[pick.SelectedIndex - 1]); return; }
            if (Ip.NormalMac(mac.Text) is not { } m) { wakeNote.Text = "That isn't a MAC address (six pairs of 0-9 / A-F)."; wakeNote.Foreground = Ui.R("Danger"); return; }
            try
            {
                Scanner.Wake(m);
                wakeNote.Text = $"Wake-up sent to {m}.";
                wakeNote.Foreground = Ui.R("Good");
            }
            catch (Exception e) { wakeNote.Text = "Couldn't send it: " + e.Message; wakeNote.Foreground = Ui.R("Danger"); }
        };
        var wakePanel = new StackPanel();
        wakePanel.Children.Add(pick);
        wakePanel.Children.Add(macBox);
        wakePanel.Children.Add(wake);
        wakePanel.Children.Add(wakeNote);
        wakePanel.Children.Add(WakeGroups(wakeNote));
        page.Children.Add(Ui.Card("Wake a computer", "Starts a PC that is asleep or off, over the network (wake-on-LAN). It has to be on cable or a Wi-Fi card that supports it, with wake-on-LAN on in its BIOS/UEFI and in its network adapter's power settings. NetDeck remembers the MACs of devices it has seen, even offline.", wakePanel));

        page.Children.Add(Ui.Card("Ping", "Asks a device to answer once a second: shows whether it's reachable and how quickly it answers. Some devices (phones, Windows PCs with their firewall on) don't answer pings even when online; NetDeck's scans see them anyway.", new PingView(null)));

        page.Children.Add(Ui.Card("Traceroute", "Shows each router between this PC and an address, and how long each takes to answer: where a slow or broken connection gets stuck. For an internet address the pings go out through your provider (that's the only way to see the path).", new TraceView()));

        page.Children.Add(Ui.Card("Port scan", "Checks which services a device offers by trying TCP connections. Use it only on your own devices and network.", new PortScanView(null)));

        page.Children.Add(Ui.Card("Name lookup", "A name's addresses, or an address's names: from DNS, and on this network also the name the device gives itself (mDNS, NetBIOS).", new LookupView()));

        page.Children.Add(Ui.Card("Subnet calculator", "What a network covers: its first and last address, its size and its mask. Type an address with its size (/24) or mask; it starts with this PC's own.", new SubnetView()));

        // this PC
        var info = new StackPanel();
        var nets = Networks.Current();
        if (nets.Count == 0) info.Children.Add(Ui.Muted("This PC isn't connected to a network.", 13));
        foreach (var n in nets)
        {
            var lines = new List<string>
            {
                $"Adapter: {n.Adapter}" + (n.Wireless && (Wifi.Name() ?? Networks.WifiName()) is { } ssid ? $"  ·  Wi-Fi \"{ssid}\"" : ""),
                $"Address: {n.Address}/{n.Prefix}  ·  network {n.Cidr}",
                $"Router: {n.Gateway}",
                $"MAC: {n.Mac ?? "—"}"
            };
            var box = new TextBox { Text = string.Join("\n", lines), Style = Ui.S("SelectableText"), FontSize = 13, Margin = new Thickness(0, 0, 0, 10) };
            info.Children.Add(box);
        }
        page.Children.Add(Ui.Card("This PC", "How this PC is connected.", info));
        return Page("Tools", page);
    }

    /// <summary>The saved wake groups: wake all at once, edit, remove, and "New group".</summary>
    private StackPanel WakeGroups(TextBlock note)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(new TextBlock { Text = "Groups", FontSize = 14, FontWeight = FontWeights.SemiBold });
        var groups = Inventory.Data.WakeGroups;
        if (groups.Count == 0) panel.Children.Add(Ui.Muted("Wake several computers with one click: make a group of them.", 12.5, new Thickness(0, 4, 0, 0)));
        foreach (var g in groups)
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(buttons, Dock.Right);
            var wakeAll = new Button { Content = "Wake all", Style = Ui.S("AccentButton"), MinWidth = 84 };
            Ui.AutomationName(wakeAll, "Wake group " + g.Name);
            wakeAll.Click += (_, _) =>
            {
                var sent = 0;
                foreach (var m in g.Macs)
                    try { Scanner.Wake(m); sent++; }
                    catch (Exception e) { Log.Write(e, "Wake " + m); }
                note.Text = $"Wake-up sent to {sent} of {g.Macs.Count} computer{(g.Macs.Count == 1 ? "" : "s")} in \"{g.Name}\".";
                note.Foreground = sent > 0 ? Ui.R("Good") : Ui.R("Danger");
                foreach (var d in Inventory.Data.Devices.Where(d => d.Mac is not null && g.Macs.Contains(d.Mac) && d.Net == Inventory.Current?.Id)) _ = WatchWake(d);
            };
            var edit = new Button { Content = "Edit", MinWidth = 70, Margin = new Thickness(8, 0, 0, 0) };
            Ui.AutomationName(edit, "Edit group " + g.Name);
            edit.Click += (_, _) => EditWakeGroup(g);
            var remove = new Button { Content = "Remove", MinWidth = 70, Margin = new Thickness(8, 0, 0, 0) };
            Ui.AutomationName(remove, "Remove group " + g.Name);
            remove.Click += (_, _) =>
            {
                if (!Dialog.Confirm(this, "Remove \"" + g.Name + "\"?", "Only the group goes; the computers stay.", "Remove")) return;
                Inventory.Change(() => Inventory.Data.WakeGroups.Remove(g));
                Redraw();
            };
            buttons.Children.Add(wakeAll);
            buttons.Children.Add(edit);
            buttons.Children.Add(remove);
            row.Children.Add(buttons);
            var names = g.Macs.Select(m => Inventory.Data.Devices.FirstOrDefault(d => d.Mac == m)?.Display ?? m).ToList();
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = g.Name, FontSize = 13.5, FontWeight = FontWeights.SemiBold });
            text.Children.Add(Ui.Muted(string.Join(", ", names), 12, new Thickness(0, 2, 12, 0)));
            ((TextBlock)text.Children[1]).TextTrimming = TextTrimming.CharacterEllipsis;
            row.Children.Add(text);
            panel.Children.Add(row);
        }
        var add = PlainButton("\uE710", "New group", () => EditWakeGroup(null));
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(add);
        return panel;
    }

    /// <summary>Makes a wake group (null) or changes one: its name and which computers (any NetDeck has seen with a MAC that can be woken).</summary>
    private void EditWakeGroup(WakeGroup? group)
    {
        var candidates = Inventory.Data.Devices.Where(d => d.CanWake).GroupBy(d => d.Mac!).Select(x => x.OrderByDescending(d => d.LastSeen).First())
            .OrderBy(d => d.Display, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (group is not null)   // keep members NetDeck has since forgotten
            foreach (var m in group.Macs.Where(m => candidates.All(d => d.Mac != m)))
                candidates.Add(Inventory.Data.Devices.FirstOrDefault(d => d.Mac == m) ?? new Device { Id = m, Mac = m, Name = m });
        if (candidates.Count == 0)
        {
            Dialog.Tell(this, "No computers yet", "A group is made of devices NetDeck has seen with a MAC address. Scan first, then make the group.");
            return;
        }
        var labels = candidates.Select(d => $"{d.Display}  ·  {d.Mac}").ToList();
        var chosen = new HashSet<int>(candidates.Select((d, i) => (d, i)).Where(x => group?.Macs.Contains(x.d.Mac!) == true).Select(x => x.i));
        var answer = Dialog.NameAndPick(this, group is null ? "New wake group" : "Edit \"" + group.Name + "\"", "Its name, and the computers it wakes.", group?.Name ?? "", labels, chosen, "Save");
        if (answer is not { } a) return;
        Inventory.Change(() =>
        {
            var g = group ?? new WakeGroup();
            g.Name = a.Name;
            g.Macs = a.Chosen.Select(i => candidates[i].Mac!).ToList();
            if (group is null) Inventory.Data.WakeGroups.Add(g);
        });
        Redraw();
    }
}
