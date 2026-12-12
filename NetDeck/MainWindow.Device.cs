using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using NetDeck.Services;

namespace NetDeck;

/// <summary>The details panel of one device: what it is, its services and actions, alerts, history and notes.</summary>
internal sealed partial class MainWindow
{
    private TextBox? _notes;
    private Device? _notesFor;

    /// <summary>Keeps what was typed in the notes box before the panel is drawn for another device.</summary>
    private void SaveNotes()
    {
        if (_notes is null || _notesFor is null || _notes.Text == _notesFor.Notes) return;
        _notesFor.Notes = _notes.Text;
        Inventory.Save();
    }

    private UIElement DevicePanel(Device d)
    {
        var gateway = Inventory.Current?.Gateway;
        var kind = d.KindNow(gateway);
        var now = DateTime.Now;
        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 28) };

        // head: icon, name, kind and maker, close
        var head = new DockPanel();
        var close = Ui.IconButton("", "Close details", () => Select(null), 12);
        close.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        var icon = DeviceIcon(kind, d.Online, 52, d.Icon);
        icon.Margin = new Thickness(0, 0, 14, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = d.Display, FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var state = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        state.Children.Add(Ui.Dot(d.Online ? Ui.R("Good") : Ui.R("Muted"), 8));
        state.Children.Add(new TextBlock
        {
            Text = d.Online ? "Online" + (d.Rtt is { } r ? $"  ·  {r} ms" : "  ·  doesn't answer pings") : "Offline  ·  last seen " + Text.Ago(d.LastSeen, now),
            FontSize = 12.5,
            Foreground = Ui.R("Muted"),
            Margin = new Thickness(7, 0, 0, 0)
        });
        titles.Children.Add(state);
        head.Children.Add(titles);
        panel.Children.Add(head);

        // a new device: is it yours?
        if (!d.Known)
        {
            var box = new DockPanel();
            var mine = new Button { Content = Ui.IconText("", "It's mine", Brushes.White, 12.5), Style = Ui.S("AccentButton"), Padding = new Thickness(12, 6, 12, 6), VerticalAlignment = VerticalAlignment.Center };
            Ui.AutomationName(mine, "It's mine");
            mine.Click += (_, _) => Inventory.Change(() => d.Known = true);
            DockPanel.SetDock(mine, Dock.Right);
            box.Children.Add(mine);
            box.Children.Add(Ui.Muted("New: first seen " + Text.Ago(d.FirstSeen, now) + ". If you don't know it, someone else may be on your network.", 12.5, new Thickness(0, 0, 12, 0)));
            var banner = new Border { Child = box, BorderBrush = Ui.R("Warn"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 10, 10), Margin = new Thickness(0, 16, 0, 0) };
            panel.Children.Add(banner);
        }

        // what you can do with it
        var actions = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
        void Action(string glyph, string text, Action click)
        {
            var b = PlainButton(glyph, text, click);
            b.Margin = new Thickness(0, 0, 8, 8);
            actions.Children.Add(b);
        }
        foreach (var port in d.Ports.Where(CanOpen))
            Action("", ServiceTip(port), () => OpenService(d, port));
        Action(d.Favorite ? "" : "", d.Favorite ? "Unfavorite" : "Favorite", () => Inventory.Change(() => d.Favorite = !d.Favorite));
        Action("", "Rename", () => Rename(d));
        if (d.CanWake) Action("", "Wake up", () => WakeDevice(d));
        Action("", "Ping", () => PingWindow.Open(this, d.Ip, d.Display));
        Action("", "Scan ports", () => PortScanWindow.Open(this, d.Ip, d.Display));
        var more = PlainButton("", "More", () => { });
        more.Margin = new Thickness(0, 0, 8, 8);
        var moreMenu = new ContextMenu();
        moreMenu.Items.Add(Ui.Item("Copy address", () => Copy(d.Ip), glyph: ""));
        if (d.Mac is not null) moreMenu.Items.Add(Ui.Item("Copy MAC", () => Copy(d.Mac), glyph: ""));
        moreMenu.Items.Add(Ui.Item("Save its history…", () => SaveHistory(d), glyph: "\uE74E"));
        moreMenu.Items.Add(Ui.Item("Check name and services again", () => { _ = Watch.Scan(true); }, glyph: ""));
        if (!d.Self) moreMenu.Items.Add(Ui.Item("Forget this device", () => Forget(d), glyph: ""));
        more.Click += (_, _) => { moreMenu.PlacementTarget = more; moreMenu.IsOpen = true; };
        actions.Children.Add(more);
        panel.Children.Add(actions);

        // what it is
        var kindBox = new ComboBox { Width = 200, ItemsSource = new[] { "Guess (" + Kinds.Guess(d, gateway) + ")" }.Concat(Kinds.All).ToList() };
        Ui.AutomationName(kindBox, "Kind");
        kindBox.HorizontalAlignment = HorizontalAlignment.Left;
        kindBox.SelectedIndex = d.Kind.Length == 0 ? 0 : Array.IndexOf(Kinds.All, d.Kind) + 1;
        kindBox.SelectionChanged += (_, _) =>
        {
            if (kindBox.SelectedIndex < 0) return;
            var k = kindBox.SelectedIndex == 0 ? "" : Kinds.All[kindBox.SelectedIndex - 1];
            if (k != d.Kind) Inventory.Change(() => d.Kind = k);
        };
        var facts = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        facts.ColumnDefinitions.Add(new ColumnDefinition());
        void Fact(string label, UIElement value)
        {
            var row = facts.RowDefinitions.Count;
            facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = Ui.Muted(label, 12.5, new Thickness(0, 5, 8, 5));
            Grid.SetRow(l, row);
            facts.Children.Add(l);
            if (value is FrameworkElement fe) fe.Margin = new Thickness(0, 3, 0, 3);
            Grid.SetRow(value, row);
            Grid.SetColumn(value, 1);
            facts.Children.Add(value);
        }
        TextBox Selectable(string text) => new() { Text = text, Style = Ui.S("SelectableText"), FontSize = 13, TextWrapping = TextWrapping.Wrap };
        Fact("Kind", kindBox);
        Fact("Icon", IconBox(d, kind));
        Fact("Tags", TagsPanel(d));
        var owner = OwnerBox(d);
        owner.HorizontalAlignment = HorizontalAlignment.Left;
        Fact("Belongs to", owner);
        Fact("Address", Selectable(d.Ip));
        Fact("MAC", Selectable(d.Mac ?? "unknown (past the router)"));
        Fact("Maker", Selectable(d.Vendor == Vendors.RandomMac ? "unknown: it uses a private (random) MAC, as phones do on Wi-Fi" : d.Vendor ?? "unknown"));
        Fact("Its name", Selectable(d.HostName ?? "it gives none"));
        if (d.UpnpName is not null && d.UpnpName != d.HostName) Fact("It calls itself", Selectable(d.UpnpName));
        if (d.Model is not null) Fact("Model", Selectable(d.Model));
        if (d.User is not null) Fact("User", Selectable(d.User + "  (signed in, as of " + Text.Ago(d.NameChecked ?? d.LastSeen, now) + ")"));
        if (d.ClockAhead is { } ahead && d.ClockChecked is { } asked)
        {
            var theirs = DateTime.UtcNow.AddSeconds(ahead);
            var zone = d.ClockZone is { } z ? $"UTC{(z < 0 ? "−" : "+")}{Math.Abs(z) / 60}" + (Math.Abs(z) % 60 is var m and > 0 ? $":{m:00}" : "") : "time zone unknown";
            var local = d.ClockZone is { } zz ? theirs.AddMinutes(zz) : theirs.ToLocalTime();
            var drift = Math.Abs(ahead) < 2 ? "in step with this PC" : $"{Math.Abs(ahead):0} s {(ahead > 0 ? "ahead of" : "behind")} this PC";
            Fact("Its clock", Selectable($"{local:ddd d MMM yyyy, HH:mm}  ·  {zone}\n{drift} (asked {Text.Ago(asked, now)})"));
        }
        var services = d.Ports.Count == 0 ? "none of the usual ones" : string.Join(", ", d.Ports.Select(p => $"{Ports.Name(p)} ({p})"));
        Fact("Services", Selectable(services + (d.PortsChecked is { } pc ? $"\nchecked {Text.Ago(pc, now)}" : "")));
        Fact("First seen", Selectable(Text.Full(d.FirstSeen)));
        Fact("Last seen", Selectable(d.Online ? "now" : Text.Full(d.LastSeen)));
        panel.Children.Add(Heading("About it"));
        panel.Children.Add(facts);

        // shared folders, asked when shown
        if (d.Ports.Contains(445) && d.Online)
        {
            panel.Children.Add(Heading("Shared folders"));
            var shares = new StackPanel();
            shares.Children.Add(Ui.Muted("Asking…", 12.5));
            panel.Children.Add(shares);
            _ = FillShares(d, shares);
        }

        // alerts
        panel.Children.Add(Heading("Alerts"));
        var on = Ui.Switch("Tell me when it comes online", d.WatchOnline, v => Inventory.Change(() => d.WatchOnline = v));
        var off = Ui.Switch("Tell me when it goes offline", d.WatchOffline, v => Inventory.Change(() => d.WatchOffline = v));
        off.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(on);
        panel.Children.Add(off);
        panel.Children.Add(Ui.Muted("Favorites and devices with alerts are checked every minute; others at each scan.", 12, new Thickness(0, 8, 0, 0)));

        // history
        panel.Children.Add(Heading("Last 24 hours"));
        var dayStart = now.AddHours(-24);
        // the week's history read once: the 24-hour strip and chart and the 7 day bars all come from it
        var week = History.Of(d, now.Date.AddDays(-6), now);
        var samples = week.Where(x => x.At >= dayStart).ToList();
        panel.Children.Add(UptimeStrip(History.Slots(samples, dayStart, TimeSpan.FromMinutes(15), 96), dayStart));
        var online = samples.Count(x => x.Online);
        var dayText = samples.Count == 0 ? "No checks in this time (NetDeck or this PC was off)." : $"Online in {Percent(online, samples.Count)} of {samples.Count} checks.";
        panel.Children.Add(Ui.Muted(dayText, 12, new Thickness(0, 6, 0, 0)));
        var times = samples.Where(x => x.Rtt is not null).ToList();
        if (times.Count >= 2)
        {
            panel.Children.Add(Heading("Ping time, 24 hours"));
            panel.Children.Add(RttChart(times, dayStart, now));
            var values = times.Select(x => x.Rtt!.Value).ToList();
            panel.Children.Add(Ui.Muted($"Average {values.Average():0} ms  ·  best {values.Min()} ms  ·  worst {values.Max()} ms", 12, new Thickness(0, 6, 0, 0)));
        }
        panel.Children.Add(Heading("Last 7 days"));
        panel.Children.Add(WeekBars(week, now));

        // notes
        panel.Children.Add(Heading("Notes"));
        _notes = new TextBox { Text = d.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 70, VerticalContentAlignment = VerticalAlignment.Top };
        Ui.AutomationName(_notes, "Notes");
        _notesFor = d;
        var notes = _notes;
        notes.LostKeyboardFocus += (_, _) =>
        {
            if (notes.Text != d.Notes) Inventory.Change(() => d.Notes = notes.Text);
        };
        panel.Children.Add(notes);
        return panel;
    }

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        FontSize = 13.5,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 22, 0, 8)
    };

    private static string Percent(int part, int all) => all == 0 ? "—" : $"{100.0 * part / all:0}%";

    private static async Task FillShares(Device d, StackPanel into)
    {
        var (list, error) = await Task.Run(() => Scanner.Shares(d.Ip));
        into.Children.Clear();
        if (error is not null) { into.Children.Add(Ui.Muted(error, 12.5)); return; }
        if (list.Count == 0) { into.Children.Add(Ui.Muted("It shares no folders (or none this Windows account may see).", 12.5)); return; }
        foreach (var name in list)
        {
            var path = @"\\" + d.Ip + @"\" + name;
            var b = new Button { Content = Ui.IconText("", name, null, 13), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 0, 4), ToolTip = path };
            Ui.AutomationName(b, "Shared folder " + name);
            b.Click += (_, _) => Open(path);
            into.Children.Add(b);
        }
    }

    // ---------- history drawings ----------

    /// <summary>96 quarter hours: green online, red offline, partly = in between, grey = no checks then.</summary>
    private static UIElement UptimeStrip(double?[] slots, DateTime from, string on = "online", string off = "offline")
    {
        var grid = new UniformGrid { Rows = 1, Columns = slots.Length, Height = 26 };
        for (var i = 0; i < slots.Length; i++)
        {
            var share = slots[i];
            Brush fill = share switch
            {
                null => Ui.R("Card"),
                >= 0.999 => Ui.R("Good"),
                <= 0.001 => Ui.R("Danger"),
                _ => Ui.R("Warn")
            };
            var at = from.AddMinutes(15 * i);
            var tip = $"{Text.Time(at)}–{Text.Time(at.AddMinutes(15))}: " + share switch
            {
                null => "no checks",
                >= 0.999 => on,
                <= 0.001 => off,
                _ => $"{on} {share:P0} of the time"
            };
            grid.Children.Add(new Border { Background = fill, Margin = new Thickness(0, 0, 1, 0), CornerRadius = new CornerRadius(1.5), ToolTip = tip });
        }
        var labels = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        for (var i = 0; i < 5; i++)
        {
            var at = from.AddHours(6 * i);
            var t = new TextBlock { Text = i == 4 ? "now" : Text.Time(at), FontSize = 11, Foreground = Ui.R("Muted"), HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : i == 4 ? HorizontalAlignment.Right : HorizontalAlignment.Center };
            labels.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(t, i);
            labels.Children.Add(t);
        }
        var stack = new StackPanel();
        stack.Children.Add(grid);
        stack.Children.Add(labels);
        return stack;
    }

    /// <summary>The ping times as a line over 24 hours, with the slowest on the scale.</summary>
    private static UIElement RttChart(List<Sample> times, DateTime from, DateTime to)
    {
        const double height = 90;
        var canvas = new Canvas { Height = height, ClipToBounds = true, Background = Ui.R("Bg") };
        var max = Math.Max(10, times.Max(x => x.Rtt!.Value));
        var line = new Polyline { Stroke = Ui.R("AccentHover"), StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
        var scale = new TextBlock { Text = $"{max} ms", FontSize = 10.5, Foreground = Ui.R("Muted") };
        Canvas.SetRight(scale, 4);
        Canvas.SetTop(scale, 2);
        canvas.Children.Add(scale);
        canvas.Children.Add(line);
        void Draw()
        {
            var w = canvas.ActualWidth;
            if (w <= 0) return;
            var span = (to - from).TotalSeconds;
            line.Points = new PointCollection(times.Select(x => new Point((x.At - from).TotalSeconds / span * w, height - 4 - (height - 18) * x.Rtt!.Value / max)));
        }
        canvas.SizeChanged += (_, _) => Draw();
        return new Border { Child = canvas, CornerRadius = new CornerRadius(8), BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(1), ClipToBounds = true };
    }

    /// <summary>A bar a day for the last seven: the share of checks it was online.</summary>
    private static UIElement WeekBars(List<Sample> week, DateTime now)
    {
        var grid = new UniformGrid { Rows = 1, Columns = 7 };
        for (var i = 6; i >= 0; i--)
        {
            var day = now.Date.AddDays(-i);
            var samples = week.Where(x => x.At.Date == day).ToList();
            var share = samples.Count == 0 ? (double?)null : (double)samples.Count(x => x.Online) / samples.Count;
            var col = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            var track = new Grid { Height = 54 };
            track.Children.Add(new Border { Background = Ui.R("Card"), CornerRadius = new CornerRadius(4) });
            if (share is { } s)
                track.Children.Add(new Border { Background = s >= 0.999 ? Ui.R("Good") : s <= 0.001 ? Ui.R("Danger") : Ui.R("AccentHover"), CornerRadius = new CornerRadius(4), Height = Math.Max(3, 54 * s), VerticalAlignment = VerticalAlignment.Bottom });
            track.ToolTip = day.ToString("dddd d MMM") + ": " + (share is { } v ? $"online in {v:P0} of {samples.Count} checks" : "no checks");
            col.Children.Add(track);
            col.Children.Add(new TextBlock { Text = i == 0 ? "today" : day.ToString("ddd"), FontSize = 11, Foreground = Ui.R("Muted"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
            col.Children.Add(new TextBlock { Text = share is { } p ? $"{p:P0}" : "—", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
            grid.Children.Add(col);
        }
        return grid;
    }

    /// <summary>The icon: the kind's (default) or one of <see cref="Kinds.Icons"/>, each shown with its picture.</summary>
    private static ComboBox IconBox(Device d, string kind)
    {
        var box = new ComboBox { Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
        Ui.AutomationName(box, "Icon");
        UIElement Item(string glyph, string text)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var g = Ui.Glyph(glyph, 15, Ui.R("AccentHover"));
            g.Width = 24;
            row.Children.Add(g);
            row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            return row;
        }
        box.Items.Add(Item(Kinds.Glyph(kind), "Same as its kind"));
        foreach (var (name, glyph) in Kinds.Icons) box.Items.Add(Item(glyph, name));
        box.SelectedIndex = d.Icon is { } own && Array.FindIndex(Kinds.Icons, x => x.Glyph == own) is var at and >= 0 ? at + 1 : 0;
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex < 0) return;
            var icon = box.SelectedIndex == 0 ? null : Kinds.Icons[box.SelectedIndex - 1].Glyph;
            if (icon != d.Icon) Inventory.Change(() => d.Icon = icon);
        };
        return box;
    }

    /// <summary>The device's tags as chips with a remove button, and "Add tag".</summary>
    private WrapPanel TagsPanel(Device d)
    {
        var panel = new WrapPanel();
        foreach (var tag in d.Tags)
        {
            var chip = new StackPanel { Orientation = Orientation.Horizontal };
            chip.Children.Add(new TextBlock { Text = tag, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
            var remove = Ui.IconButton("\uE711", "Remove tag " + tag, () => Inventory.Change(() => d.Tags.Remove(tag)), 9);
            remove.Margin = new Thickness(4, 0, -4, 0);
            chip.Children.Add(remove);
            panel.Children.Add(new Border { Child = chip, Background = Ui.R("Card"), CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 2, 6, 2), Margin = new Thickness(0, 0, 6, 6) });
        }
        var add = PlainButton("\uE710", "Add tag", () =>
        {
            var used = Inventory.Data.Devices.SelectMany(x => x.Tags).Distinct().Where(t => !d.Tags.Contains(t)).Order(StringComparer.CurrentCultureIgnoreCase).Take(8).ToList();
            var text = Dialog.Ask(this, "Add a tag", "A word to group devices by, like IoT, Work or Kids." + (used.Count > 0 ? " Already used: " + string.Join(", ", used) + "." : ""), "", "Add");
            if (text is null) return;
            // the same spelling as an existing tag ("iot" → "IoT")
            var tag = Inventory.Data.Devices.SelectMany(x => x.Tags).FirstOrDefault(t => string.Equals(t, text, StringComparison.CurrentCultureIgnoreCase)) ?? text;
            if (tag.Length > 24) tag = tag[..24];
            if (!d.Tags.Contains(tag)) Inventory.Change(() => d.Tags.Add(tag));
        });
        add.Padding = new Thickness(8, 3, 10, 3);
        add.Margin = new Thickness(0, 0, 0, 6);
        panel.Children.Add(add);
        return panel;
    }

    /// <summary>Saves the device's whole kept history as CSV (Excel opens it).</summary>
    private void SaveHistory(Device d)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save the history of " + d.Display,
            Filter = "CSV (Excel)|*.csv",
            FileName = string.Concat((d.Display + " history").Split(System.IO.Path.GetInvalidFileNameChars())) + ".csv"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var now = DateTime.Now;
            var samples = History.Of(d, now.AddDays(-Math.Max(1, Store.Current.HistoryDays)), now);
            Summary.SaveCsv(d, samples, dialog.FileName);
            Dialog.Tell(this, "History saved", $"{samples.Count:N0} checks of {d.Display} went to {dialog.FileName}.");
        }
        catch (Exception e)
        {
            Log.Write(e, "Save history");
            Dialog.Tell(this, "Couldn't save it", e.Message);
        }
    }
}
