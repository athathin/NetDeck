using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NetDeck.Services;

namespace NetDeck;

/// <summary>The device pages (Devices, Favorites, New): a list on the left, the chosen device's details on the right.</summary>
internal sealed partial class MainWindow
{
    private string? _selected;
    private readonly TextBox _search = new() { Width = 260 };
    private Grid? _searchBox;
    private readonly StackPanel _list = new();
    private readonly Border _detail = new() { Width = 400, Background = Ui.R("Panel"), BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(1, 0, 0, 0) };
    private string? _detailShown;

    private UIElement DevicesPage()
    {
        if (_searchBox is null)
        {
            _searchBox = Ui.HintBox(_search, "Search name, address, maker, MAC");
            _search.TextChanged += (_, _) => RefreshDevices();
        }
        if (_searchBox.Parent is Panel old) old.Children.Remove(_searchBox);
        if (_detail.Parent is Panel oldDetail) oldDetail.Children.Remove(_detail);
        if (_list.Parent is ContentControl oldHost) oldHost.Content = null;
        if (_list.Parent is Panel oldPanel) oldPanel.Children.Remove(_list);
        _detailShown = null;

        var s = Store.Current;
        // search, filter and sort on their own row under the title (they'd be cut off beside it with the details open)
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        var buttons = new List<UIElement> { _searchBox };
        var show = new ComboBox { Width = 130, ItemsSource = new[] { "All devices", "Online only", "Offline only" }, SelectedIndex = s.ShowOnline && s.ShowOffline ? 0 : s.ShowOnline ? 1 : 2 };
        Ui.AutomationName(show, "Show");
        show.SelectionChanged += (_, _) =>
        {
            var i = show.SelectedIndex;
            Store.Update(x => { x.ShowOnline = i != 2; x.ShowOffline = i != 1; });
            RefreshDevices();
        };
        buttons.Add(show);
        // a tag filter, once there are tags on this network
        var tags = Inventory.OnCurrent.SelectMany(d => d.Tags).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        _tagsDrawn = TagList();
        if (_tag is not null && !tags.Contains(_tag)) _tag = null;
        if (tags.Count > 0)
        {
            var tagBox = new ComboBox { Width = 140, ItemsSource = tags.Select(t => "Tag: " + t).Prepend("Any tag").ToList(), SelectedIndex = _tag is null ? 0 : tags.IndexOf(_tag) + 1 };
            Ui.AutomationName(tagBox, "Tag");
            tagBox.SelectionChanged += (_, _) => { _tag = tagBox.SelectedIndex > 0 ? tags[tagBox.SelectedIndex - 1] : null; RefreshDevices(); };
            buttons.Add(tagBox);
        }
        var sorts = new[] { ("Address", "By address"), ("Name", "By name"), ("Seen", "By last seen") };
        var sort = new ComboBox { Width = 140, ItemsSource = sorts.Select(x => x.Item2).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(sorts, x => x.Item1 == s.Sort)) };
        Ui.AutomationName(sort, "Sort");
        sort.SelectionChanged += (_, _) => { if (sort.SelectedIndex >= 0) Store.Update(x => x.Sort = sorts[sort.SelectedIndex].Item1); RefreshDevices(); };
        buttons.Add(sort);
        foreach (var b in buttons)
        {
            if (b is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 8, 4);
            bar.Children.Add(b);
        }
        var titleButtons = _page == "New"
            ? new UIElement[] { PlainButton("", "Mark all as mine", () => Inventory.Change(() => { foreach (var d in Inventory.OnCurrent) d.Known = true; })) }
            : [];

        var body = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        body.Children.Add(bar);
        _list.Margin = new Thickness(0, 0, 0, 28);
        body.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var listPage = Page(_page == "Devices" ? "Devices" : _page == "Favorites" ? "Favorites" : "New devices", body, false, titleButtons);
        grid.Children.Add(listPage);
        Grid.SetColumn(_detail, 1);
        grid.Children.Add(_detail);
        RefreshDevices();
        return grid;
    }

    /// <summary>The devices the page shows, sorted: favorites first, then by the chosen order.</summary>
    /// <summary>The tag the device pages show (null = any); forgotten on restart.</summary>
    private string? _tag;
    private string? _tagsDrawn;

    private static string TagList() => string.Join('\n', Inventory.OnCurrent.SelectMany(d => d.Tags).Distinct().Order(StringComparer.Ordinal));

    private List<Device> Shown()
    {
        var s = Store.Current;
        IEnumerable<Device> all = Inventory.OnCurrent;
        if (_page == "Favorites") all = all.Where(d => d.Favorite);
        else if (_page == "New") all = all.Where(d => !d.Known);
        if (!s.ShowOnline) all = all.Where(d => !d.Online);
        if (!s.ShowOffline) all = all.Where(d => d.Online);
        var q = _search.Text.Trim();
        if (q.Length > 0)
            all = all.Where(d => new[] { d.Display, d.HostName, d.UpnpName, d.Model, d.Vendor, d.Ip, d.Mac, d.Notes, d.KindNow(Inventory.Current?.Gateway) }.Concat(d.Tags)
                .Any(x => x?.Contains(q, StringComparison.OrdinalIgnoreCase) == true));
        if (_tag is { } t) all = all.Where(d => d.Tags.Contains(t));
        var ordered = all.OrderByDescending(d => d.Favorite);
        return (s.Sort switch
        {
            "Name" => ordered.ThenBy(d => d.Display, StringComparer.CurrentCultureIgnoreCase),
            "Seen" => ordered.ThenByDescending(d => d.LastSeen),
            _ => ordered.ThenBy(d => Ip.SortKey(d.Ip))
        }).ToList();
    }

    /// <summary>Fills the list and the details panel again from the device list.</summary>
    private void RefreshDevices()
    {
        if (!IsDevicePage) return;
        // the first tag added (or the last removed) changes the filter row: draw the page again
        if (TagList() != _tagsDrawn) { Redraw(); return; }
        UpdateToolbar();
        _list.Children.Clear();
        var gateway = Inventory.Current?.Gateway;
        var shown = Shown();
        var s = Store.Current;
        var wide = _selected is null || !s.ShowDetails;
        var columns = new Columns(!s.HiddenColumns.Contains("Address"), wide && !s.HiddenColumns.Contains("MAC"),
            wide && !s.HiddenColumns.Contains("Services"), !s.HiddenColumns.Contains("Ping"), s.AlternateRows);

        // open security warnings first (Devices page)
        if (_page == "Devices" && Inventory.Current is { } current)
            foreach (var w in Security.Open(Inventory.Data, current.Id).Take(5)) _list.Children.Add(WarningCard(w));
        var top = _list.Children.Count;

        if (Inventory.Current is null)
        {
            _list.Children.Add(Ui.Muted(Watch.Scanning ? "Looking at your network for the first time…" : Watch.Problem ?? "No scan yet: press Scan now.", 14, new Thickness(2, 8, 0, 0)));
        }
        else if (shown.Count == 0)
        {
            var empty = _search.Text.Trim().Length > 0 ? "Nothing matches the search."
                : _page == "Favorites" ? "No favorites yet. Star a device (☆ on its row) to keep it at hand: favorites are checked every minute, so their history is finer."
                : _page == "New" ? "No new devices. Devices that join the network after its first scan show here until you say they're yours."
                : Watch.Scanning ? "Scanning…" : "No devices found.";
            _list.Children.Add(Ui.Muted(empty, 14, new Thickness(2, 8, 0, 0)));
        }
        else
        {
            var online = shown.Where(d => d.Online).ToList();
            var offline = shown.Where(d => !d.Online).ToList();
            void Group(string key, List<Device> devices, Brush? color)
            {
                if (devices.Count == 0) return;
                var open = !s.Collapsed.Contains(key);
                _list.Children.Add(SectionToggle(key, $"{key} · {devices.Count}", open, color));
                if (!open) return;
                for (var i = 0; i < devices.Count; i++) _list.Children.Add(Row(devices[i], gateway, columns, i % 2 == 1));
            }
            Group("Online", online, Ui.R("Good"));
            Group("Offline", offline, null);
            if (_list.Children.Count > top && _list.Children[top] is FrameworkElement first) first.Margin = new Thickness(0, top > 0 ? 8 : 0, 0, 6);
        }
        RefreshDetail();
    }

    private void RefreshDetail()
    {
        var d = _selected is null ? null : Inventory.Find(_selected);
        if (d is null) _selected = null;
        // nothing chosen, or View › Details pane off (a click only marks the row)
        if (d is null || !Store.Current.ShowDetails)
        {
            SaveNotes();
            _detail.Child = null;
            _detail.Visibility = Visibility.Collapsed;
            _detailShown = null;
            return;
        }
        // typing a note: the panel isn't drawn again under the cursor (it updates once the box loses focus)
        if (_detailShown == d.Id && _notes?.IsKeyboardFocusWithin == true) return;
        SaveNotes();
        _detail.Visibility = Visibility.Visible;
        var keepScroll = _detailShown == d.Id && _detail.Child is ScrollViewer sv ? sv.VerticalOffset : 0;
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = DevicePanel(d) };
        _detail.Child = scroll;
        if (keepScroll > 0) scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(keepScroll);
        _detailShown = d.Id;
    }

    /// <summary>A section heading ("Online · 4") that folds its rows away when clicked (View › Expand / Collapse all).</summary>
    private UIElement SectionToggle(string key, string text, bool open, Brush? color)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Glyph(open ? "\uE70D" : "\uE76C", 10, color ?? Ui.R("Muted")));
        var label = Section(text, color);
        label.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(label);
        var b = new Button { Content = row, Background = Brushes.Transparent, Padding = new Thickness(2, 4, 8, 4), Margin = new Thickness(0, 12, 0, 6), HorizontalAlignment = HorizontalAlignment.Left };
        Ui.AutomationName(b, (open ? "Collapse " : "Expand ") + key);
        b.Click += (_, _) =>
        {
            Store.Update(x => { if (!x.Collapsed.Remove(key)) x.Collapsed.Add(key); });
            RefreshDevices();
        };
        return b;
    }

    /// <summary>Which columns the rows show (View › Columns; MAC and services also go while the details are open).</summary>
    private readonly record struct Columns(bool Address, bool Mac, bool Services, bool Ping, bool Alternate);

    private void Select(string? id)
    {
        _selected = _selected == id ? null : id;
        RefreshDevices();
    }

    // ---------- one row ----------

    private UIElement Row(Device d, string? gateway, Columns cols, bool odd)
    {
        var kind = d.KindNow(gateway);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
        // fixed widths, so the columns line up from row to row
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = cols.Address ? new GridLength(136) : new GridLength(0) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = cols.Mac ? new GridLength(156) : new GridLength(0) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = cols.Services ? new GridLength(168) : new GridLength(0) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = cols.Ping ? new GridLength(80) : new GridLength(0) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = DeviceIcon(kind, d.Online, 36, d.Icon);
        icon.Margin = new Thickness(0, 0, 12, 0);
        grid.Children.Add(icon);

        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(new TextBlock { Text = d.Display, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = d.Online ? Ui.R("Text") : Ui.R("Muted") });
        if (!d.Known) top.Children.Add(Chip("New", Ui.R("Warn")));
        foreach (var tag in d.Tags.Take(3)) top.Children.Add(Chip(tag, Ui.R("Muted")));
        if (d.WatchOnline || d.WatchOffline) top.Children.Add(new TextBlock { Text = "", FontFamily = Ui.Icons, FontSize = 11, Foreground = Ui.R("Muted"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Alerts when it comes or goes" });
        names.Children.Add(top);
        var second = new List<string>();
        if (d.Name is not null && d.HostName is not null && d.HostName != d.Name) second.Add(d.HostName);
        if (d.Model is not null && d.Model != d.Display) second.Add(d.Model);
        else if (d.Vendor is not null && d.Vendor != d.Display) second.Add(d.Vendor);
        if (d.Self) second.Insert(0, "This PC");
        if (second.Count == 0) second.Add(kind);
        names.Children.Add(new TextBlock { Text = string.Join("  ·  ", second), FontSize = 12, Foreground = Ui.R("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
        Grid.SetColumn(names, 1);
        grid.Children.Add(names);

        var ip = new TextBlock { Text = d.Ip, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), FontFamily = Ui.Mono };
        Grid.SetColumn(ip, 2);
        if (cols.Address) grid.Children.Add(ip);
        if (cols.Mac)
        {
            var mac = new TextBlock { Text = d.Mac ?? "—", FontSize = 12, Foreground = Ui.R("Muted"), VerticalAlignment = VerticalAlignment.Center, FontFamily = Ui.Mono };
            Grid.SetColumn(mac, 3);
            grid.Children.Add(mac);
        }

        if (cols.Services)
        {
            var services = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
            foreach (var port in d.Ports.Where(p => ServiceLabel(p) is not null).Take(3)) services.Children.Add(ServiceChip(d, port));
            Grid.SetColumn(services, 4);
            grid.Children.Add(services);
        }

        var state = new TextBlock
        {
            Text = d.Online ? (d.Rtt is { } r ? $"{r} ms" : "online") : Text.Ago(d.LastSeen, DateTime.Now),
            FontSize = 12,
            Foreground = d.Online ? Ui.R("Good") : Ui.R("Muted"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = d.Online ? (d.Rtt is null ? "Answers on the network but not to pings" : "Ping time") : "Last seen " + Text.Full(d.LastSeen)
        };
        Grid.SetColumn(state, 5);
        if (cols.Ping) grid.Children.Add(state);

        var star = Ui.IconButton(d.Favorite ? "" : "", d.Favorite ? "Unfavorite " + d.Display : "Favorite " + d.Display,
            () => Inventory.Change(() => d.Favorite = !d.Favorite), 14, d.Favorite ? "Remove from favorites" : "Add to favorites");
        if (d.Favorite && star.Content is TextBlock g) g.Foreground = Ui.R("Warn");
        star.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(star, 6);
        grid.Children.Add(star);

        var selected = _selected == d.Id;
        // every other row a shade lighter (Settings › Misc)
        var resting = odd && cols.Alternate ? Ui.Hex("#2C2F3D") : Ui.R("Card");
        var row = new Border
        {
            Child = grid,
            Padding = new Thickness(10, 8, 6, 8),
            Margin = new Thickness(0, 0, 0, 4),
            CornerRadius = new CornerRadius(10),
            Background = selected ? Ui.R("CardHover") : resting,
            BorderBrush = selected ? Ui.R("Accent") : Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Focusable = true
        };
        Ui.AutomationName(row, "Device: " + d.Display + ", " + d.Ip);
        row.MouseEnter += (_, _) => { if (!selected) row.Background = Ui.R("CardHover"); };
        row.MouseLeave += (_, _) => { if (!selected) row.Background = resting; };
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject o && FindButton(o) is not null) return;
            Select(d.Id);
        };
        row.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { Select(d.Id); e.Handled = true; } };
        // the right-click menu is built when it opens, not for every row on every redraw
        var menu = new ContextMenu();
        row.ContextMenu = menu;
        row.ContextMenuOpening += (_, _) => FillDeviceMenu(menu, d);
        return row;
    }

    private static Button? FindButton(DependencyObject o)
    {
        for (var x = o; x is not null; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x is Button b) return b;
        return null;
    }

    /// <summary>A rounded tile with the kind's icon, colored when online.</summary>
    private static Border DeviceIcon(string kind, bool online, double size, string? icon = null)
    {
        var glyph = Ui.Glyph(icon ?? Kinds.Glyph(kind), size * 0.47, online ? Ui.R("AccentHover") : Ui.R("Muted"));
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 4),
            Background = online ? Ui.Hex("#2A2346") : Ui.R("Panel"),
            Child = glyph,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = kind
        };
    }

    private static Border Chip(string text, Brush color) => new()
    {
        Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = color },
        BorderBrush = color,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(6, 0, 6, 1),
        Margin = new Thickness(8, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center
    };

    // ---------- services ----------

    public static string? ServiceLabel(int port) => port switch
    {
        80 or 8080 => "Web",
        443 => "HTTPS",
        3389 => "RDP",
        445 => "Files",
        22 => "SSH",
        21 => "FTP",
        23 => "Telnet",
        5900 => "VNC",
        9100 or 631 => "Print",
        _ => null
    };

    private static string ServiceTip(int port) => port switch
    {
        80 or 8080 or 443 => "Open its web page",
        3389 => "Connect with Remote Desktop",
        445 => "Open its shared folders",
        22 => "Open an SSH session",
        21 => "Open its FTP site",
        23 => "Open a Telnet session",
        5900 => "Screen sharing (VNC): needs a VNC viewer",
        9100 => "A network printer",
        _ => Ports.Name(port)
    };

    private static Button ServiceChip(Device d, int port)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = ServiceLabel(port), FontSize = 11.5 },
            Padding = new Thickness(8, 2, 8, 3),
            Margin = new Thickness(0, 2, 5, 2),
            ToolTip = ServiceTip(port) + $" (port {port})",
            IsEnabled = CanOpen(port)
        };
        Ui.AutomationName(b, ServiceLabel(port) + " on " + d.Display);
        b.Click += (_, _) => OpenService(d, port);
        return b;
    }

    private static bool CanOpen(int port) => port is 80 or 8080 or 443 or 3389 or 445 or 22 or 21 or 23;

    /// <summary>
    /// Opens a service: with the program chosen in Settings › Misc when there is one (it gets the address, or the
    /// web address for HTTP), else Windows' own way (browser, Remote Desktop, Explorer, ssh/telnet in a console).
    /// </summary>
    public static void OpenService(Device d, int port)
    {
        var s = Store.Current;
        bool Custom(string program, string arg)
        {
            if (program.Trim().Length == 0) return false;
            Open(program.Trim(), arg);
            return true;
        }
        string Web(string scheme) => $"{scheme}://{d.Ip}" + (port is 80 or 443 ? "" : ":" + port) + "/";
        switch (port)
        {
            case 80 or 8080: if (!Custom(s.HttpProgram, Web("http"))) Open(Web("http")); break;
            case 443: if (!Custom(s.HttpProgram, Web("https"))) Open(Web("https")); break;
            case 3389: Open("mstsc.exe", "/v:" + d.Ip); break;
            case 445: Open(@"\\" + d.Ip); break;
            case 22: if (!Custom(s.SshProgram, d.Ip)) Open("cmd.exe", "/k ssh " + d.Ip); break;
            case 23: if (!Custom(s.TelnetProgram, d.Ip)) Open("cmd.exe", "/k telnet " + d.Ip); break;
            case 21: if (!Custom(s.FtpProgram, "ftp://" + d.Ip + "/")) Open("explorer.exe", "ftp://" + d.Ip + "/"); break;
            default:
                if (Ports.WebScheme(port) is { } scheme) Open($"{scheme}://{d.Ip}:{port}/");
                break;
        }
    }

    // ---------- the right-click menu ----------

    private void FillDeviceMenu(ContextMenu menu, Device d)
    {
        menu.Items.Clear();
        menu.Items.Add(Ui.Item("Details", () => { _selected = d.Id; if (!Store.Current.ShowDetails) ViewSetting(x => x.ShowDetails = true); else RefreshDevices(); }, glyph: ""));
        foreach (var port in d.Ports.Where(CanOpen))
            menu.Items.Add(Ui.Item(ServiceTip(port), () => OpenService(d, port), glyph: ""));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.Item(d.Favorite ? "Remove from favorites" : "Add to favorites", () => Inventory.Change(() => d.Favorite = !d.Favorite), glyph: ""));
        menu.Items.Add(Ui.Item("Rename…", () => Rename(d), glyph: ""));
        if (d.CanWake) menu.Items.Add(Ui.Item("Wake up", () => WakeDevice(d), glyph: ""));
        menu.Items.Add(Ui.Item("Ping…", () => PingWindow.Open(this, d.Ip, d.Display), glyph: ""));
        menu.Items.Add(Ui.Item("Scan its ports…", () => PortScanWindow.Open(this, d.Ip, d.Display), glyph: ""));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.Item("Copy address", () => Copy(d.Ip), glyph: ""));
        if (d.Mac is not null) menu.Items.Add(Ui.Item("Copy MAC", () => Copy(d.Mac), glyph: ""));
        if (!d.Known) menu.Items.Add(Ui.Item("It's mine", () => Inventory.Change(() => d.Known = true), glyph: ""));
        if (!d.Self) menu.Items.Add(Ui.Item("Forget", () => Forget(d), glyph: ""));
    }

    private void Rename(Device d)
    {
        var name = Dialog.Ask(this, "Rename", "Your own name for this device (leave it empty to use the name it gives: " + (d.HostName ?? d.Vendor ?? "none") + ").", d.Name ?? d.Display, "Save");
        Inventory.Change(() => d.Name = string.IsNullOrWhiteSpace(name) || name == d.HostName ? null : name);
    }

    private void Forget(Device d)
    {
        if (!Dialog.Confirm(this, "Forget " + d.Display + "?", "Its name, notes and history go. If it's still on the network, the next scan finds it again as a new device.", "Forget")) return;
        if (_selected == d.Id) _selected = null;
        Inventory.Change(() => Inventory.Data.Devices.Remove(d));
    }

    private void WakeDevice(Device d)
    {
        if (d.Mac is null) return;
        try
        {
            Scanner.Wake(d.Mac);
            Dialog.Tell(this, "Wake-up sent", $"The wake-up packet went to {d.Display} ({d.Mac}). A PC takes up to a minute to start and show as online; it only wakes if wake-on-LAN is on in its BIOS/UEFI and its network adapter's power settings.");
            _ = WatchWake(d);
        }
        catch (Exception e)
        {
            Log.Write(e, "Wake");
            Dialog.Tell(this, "Couldn't send it", e.Message);
        }
    }

    /// <summary>After a wake-up: pings the device for two minutes and scans once it answers, so it shows online soon.</summary>
    private static async Task WatchWake(Device d)
    {
        if (!System.Net.IPAddress.TryParse(d.Ip, out var ip)) return;
        for (var i = 0; i < 24; i++)
        {
            await Task.Delay(5000);
            if (await Scanner.Probe(ip, Watch.Net, 1000) is not (null, null))
            {
                await Watch.Scan(false);
                return;
            }
        }
    }
}
