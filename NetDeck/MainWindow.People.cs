using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NetDeck.Services;

namespace NetDeck;

/// <summary>
/// The People page (who's home, since when, their devices and day, alerts when they come and go), the "Belongs to"
/// choice on devices, and the security warnings listed on the Devices page.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>Kinds that go where their owner goes (offered under "Whose are these?").</summary>
    private static readonly string[] PersonalKinds = ["Phone", "Tablet", "Laptop"];

    private UIElement PeoplePage()
    {
        var page = new StackPanel { MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
        var net = Inventory.Current;
        var people = Inventory.Data.People.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (people.Count == 0)
        {
            var start = new Button { Content = Ui.IconText("", "Add a person", Brushes.White, 13), Style = Ui.S("AccentButton"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 8, 14, 8) };
            Ui.AutomationName(start, "Add a person");
            start.Click += (_, _) => AddPerson();
            page.Children.Add(Ui.Card("Who's home", "Tell NetDeck whose phone is whose and it shows who's home and since when, each person's day, and can tell you when someone arrives or leaves. Phones work best: they come and go with their owner. Their devices are then checked every minute.", start));
        }
        foreach (var p in people) page.Children.Add(PersonCard(p, net));

        // phones, tablets and laptops nobody owns yet
        if (net is not null && people.Count > 0)
        {
            var loose = Inventory.OnCurrent.Where(d => d.Owner is null && !d.Self && PersonalKinds.Contains(d.KindNow(net.Gateway)))
                .OrderByDescending(d => d.Online).ThenBy(d => d.Display, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (loose.Count > 0)
            {
                var rows = new StackPanel();
                foreach (var d in loose)
                {
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                    var box = OwnerBox(d);
                    DockPanel.SetDock(box, Dock.Right);
                    row.Children.Add(box);
                    var icon = DeviceIcon(d.KindNow(net.Gateway), d.Online, 32, d.Icon);
                    icon.Margin = new Thickness(0, 0, 10, 0);
                    row.Children.Add(icon);
                    var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    names.Children.Add(new TextBlock { Text = d.Display, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                    names.Children.Add(Ui.Muted(d.Ip + "  ·  " + (d.Online ? "online" : "last seen " + Text.Ago(d.LastSeen, DateTime.Now)), 12));
                    row.Children.Add(names);
                    rows.Children.Add(row);
                }
                page.Children.Add(Ui.Card("Whose are these?", "Phones, tablets and laptops on this network that belong to nobody yet.", rows));
            }
        }
        return Page("People", page, true, PlainButton("", "Add person", () => AddPerson()));
    }

    private Border PersonCard(Person p, NetInfo? net)
    {
        var now = DateTime.Now;
        var devices = net is null ? [] : Presence.Devices(Inventory.Data, net.Id, p.Name);
        var home = p.Home == true && devices.Count > 0;
        var panel = new StackPanel();

        // head: initial, name, home or away, menu
        var head = new DockPanel();
        var more = Ui.IconButton("", "More for " + p.Name, () => { }, 14);
        more.VerticalAlignment = VerticalAlignment.Top;
        var menu = new ContextMenu();
        menu.Items.Add(Ui.Item("Rename…", () => RenamePerson(p), glyph: ""));
        menu.Items.Add(Ui.Item("Remove", () => RemovePerson(p), glyph: ""));
        more.Click += (_, _) => { menu.PlacementTarget = more; menu.IsOpen = true; };
        DockPanel.SetDock(more, Dock.Right);
        head.Children.Add(more);
        var initial = new TextBlock
        {
            Text = p.Name.Length > 0 ? p.Name[..1].ToUpper(System.Globalization.CultureInfo.CurrentCulture) : "?",
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            Foreground = home ? Ui.R("Good") : Ui.R("Muted"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var avatar = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = home ? Ui.Hex("#1E3A2C") : Ui.R("Card"), Child = initial, Margin = new Thickness(0, 0, 14, 0) };
        DockPanel.SetDock(avatar, Dock.Left);
        head.Children.Add(avatar);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = p.Name, FontSize = 17, FontWeight = FontWeights.SemiBold });
        string When(DateTime? t) => t is not { } at ? "" : at.Date == now.Date ? Text.Time(at) + " (" + Text.Ago(at, now) + ")" : Text.Ago(at, now);
        var status = devices.Count == 0 ? "None of their devices are on " + (net?.Name ?? "this network") + " yet: add one below."
            : p.Home is null ? "Checking…"
            : p.Quiet is { } quiet ? "Home, but not seen since " + Text.Time(quiet)
            : home ? "Home since " + When(p.Since)
            : "Away since " + When(p.Since);
        var state = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        if (devices.Count > 0 && p.Home is not null) state.Children.Add(Ui.Dot(home ? Ui.R("Good") : Ui.R("Muted"), 8));
        state.Children.Add(new TextBlock { Text = status, FontSize = 13, Foreground = home ? Ui.R("Good") : Ui.R("Muted"), Margin = new Thickness(devices.Count > 0 && p.Home is not null ? 7 : 0, 0, 0, 0), TextWrapping = TextWrapping.Wrap });
        titles.Children.Add(state);
        head.Children.Add(titles);
        panel.Children.Add(head);

        // their devices
        var list = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        foreach (var d in devices.OrderByDescending(d => d.Online).ThenBy(d => d.Display))
        {
            var chip = new StackPanel { Orientation = Orientation.Horizontal };
            chip.Children.Add(Ui.Dot(d.Online ? Ui.R("Good") : Ui.R("Muted"), 7));
            chip.Children.Add(new TextBlock { Text = d.Display, FontSize = 12.5, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Content = chip, Padding = new Thickness(10, 4, 10, 5), Margin = new Thickness(0, 0, 6, 6), ToolTip = $"{d.Ip}  ·  {(d.Online ? "online" : "last seen " + Text.Ago(d.LastSeen, now))}" };
            Ui.AutomationName(b, d.Display + " of " + p.Name);
            var id = d.Id;
            b.Click += (_, _) => Go("Devices", id);
            list.Children.Add(b);
        }
        if (net is not null)
        {
            var add = new Button { Content = Ui.IconText("", "Add a device", null, 12.5), Padding = new Thickness(10, 4, 10, 5), Margin = new Thickness(0, 0, 6, 6) };
            Ui.AutomationName(add, "Add a device to " + p.Name);
            add.Click += (_, _) =>
            {
                var pick = new ContextMenu { PlacementTarget = add };
                var candidates = Inventory.OnCurrent.Where(d => d.Owner != p.Name && !d.Self)
                    .OrderByDescending(d => PersonalKinds.Contains(d.KindNow(net.Gateway))).ThenByDescending(d => d.Online).ThenBy(d => d.Display).Take(30).ToList();
                foreach (var d in candidates)
                    pick.Items.Add(Ui.Item($"{d.Display}  ·  {d.Ip}" + (d.Owner is { } o ? $"  ({o}'s)" : ""), () => Inventory.Change(() => d.Owner = p.Name), glyph: d.GlyphNow(net.Gateway)));
                if (candidates.Count == 0) pick.Items.Add(Ui.Item("No other devices on this network", () => { }));
                pick.IsOpen = true;
            };
            list.Children.Add(add);
        }
        panel.Children.Add(list);

        // their last 24 hours: home when any device was online
        if (devices.Count > 0)
        {
            var from = now.AddHours(-24);
            var slots = new double?[96];
            foreach (var (_, samples) in History.Of(devices, from, now))
            {
                var own = History.Slots(samples, from, TimeSpan.FromMinutes(15), 96);
                for (var i = 0; i < slots.Length; i++)
                    if (own[i] is { } v) slots[i] = Math.Max(slots[i] ?? 0, v);
            }
            panel.Children.Add(new TextBlock { Text = "Last 24 hours", FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 8) });
            panel.Children.Add(UptimeStrip(slots, from, "home", "away"));
            var today = p.Log.Where(v => v.At >= now.Date).Select(v => (v.Arrived ? "arrived " : "left ") + Text.Time(v.At)).ToList();
            panel.Children.Add(Ui.Muted(today.Count == 0 ? "No arrivals or departures today." : "Today: " + string.Join("  ·  ", today), 12.5, new Thickness(0, 8, 0, 0)));
        }

        // alerts
        var arrive = Ui.Switch("Tell me when " + p.Name + " arrives", p.AlertArrive, v => Inventory.Change(() => p.AlertArrive = v));
        arrive.Margin = new Thickness(0, 14, 0, 0);
        var leave = Ui.Switch("Tell me when " + p.Name + " leaves", p.AlertLeave, v => Inventory.Change(() => p.AlertLeave = v));
        leave.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(arrive);
        panel.Children.Add(leave);

        var card = Ui.CardBorder(panel, new Thickness(20, 18, 16, 18));
        card.Margin = new Thickness(0, 0, 0, 14);
        if (home) card.BorderBrush = Ui.Hex("#2E5A43");
        return card;
    }

    /// <summary>"Belongs to": nobody, a person, or a new person.</summary>
    private ComboBox OwnerBox(Device d)
    {
        var names = Inventory.Data.People.Select(p => p.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        var box = new ComboBox { Width = 200, ItemsSource = names.Prepend("Nobody").Append("New person…").ToList() };
        Ui.AutomationName(box, "Belongs to");
        box.SelectedIndex = d.Owner is { } o && names.IndexOf(o) is >= 0 and var i ? i + 1 : 0;
        box.SelectionChanged += (_, _) =>
        {
            var index = box.SelectedIndex;
            if (index < 0) return;
            string? owner = index == 0 ? null : index <= names.Count ? names[index - 1] : AddPerson(redraw: false);
            if (index > names.Count && owner is null) { box.SelectedIndex = d.Owner is { } was ? names.IndexOf(was) + 1 : 0; return; }
            if (owner != d.Owner) Inventory.Change(() => d.Owner = owner);
        };
        return box;
    }

    /// <summary>Asks for a name and adds the person (or finds them, if the name exists); their name, or null.</summary>
    private string? AddPerson(bool redraw = true)
    {
        if (Dialog.Ask(this, "Add a person", "Their name, as you'd like to see it. Then pick their phone (and other devices) under \"Belongs to\".", "", "Add") is not { } name) return null;
        if (Inventory.Data.People.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)) is { } existing) return existing.Name;
        Inventory.Change(() => Inventory.Data.People.Add(new Person { Name = name }));
        if (redraw && _page == "People") Redraw();
        return name;
    }

    private void RenamePerson(Person p)
    {
        if (Dialog.Ask(this, "Rename", "A new name for " + p.Name + ".", p.Name, "Save") is not { } name || name == p.Name) return;
        if (Inventory.Data.People.Any(x => x != p && string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            Dialog.Tell(this, "Name taken", "Someone is already called " + name + ".");
            return;
        }
        Inventory.Change(() => Presence.Rename(Inventory.Data, p, name));
        Redraw();
    }

    private void RemovePerson(Person p)
    {
        if (!Dialog.Confirm(this, "Remove " + p.Name + "?", "Their devices stay, belonging to nobody; their arrivals and departures go.", "Remove")) return;
        Inventory.Change(() => Presence.Remove(Inventory.Data, p));
        Redraw();
    }

    // ---------- security warnings (top of the Devices page) ----------

    private Border WarningCard(Warning w)
    {
        var panel = new DockPanel();
        var icon = Ui.Glyph("", 18, Ui.R("Danger"));
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 1, 12, 0);
        DockPanel.SetDock(icon, Dock.Left);
        panel.Children.Add(icon);
        var text = new StackPanel();
        var title = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        title.Inlines.Add(w.Title);
        title.Inlines.Add(new System.Windows.Documents.Run("   " + Text.Ago(w.At, DateTime.Now)) { FontSize = 12, FontWeight = FontWeights.Normal, Foreground = Ui.R("Muted") });
        text.Children.Add(title);
        text.Children.Add(Ui.Muted(w.Text, 12.5, new Thickness(0, 4, 0, 0)));
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        void Add(string label, Action click, bool main = false)
        {
            var b = new Button { Content = label, Padding = new Thickness(12, 5, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
            if (main) b.Style = Ui.S("AccentButton");
            Ui.AutomationName(b, label);
            b.Click += (_, _) => click();
            buttons.Children.Add(b);
        }
        if (w.Kind is "router" or "spoof" && w.Mac is { } mac && Inventory.Data.Networks.FirstOrDefault(n => n.Id == w.Net) is { } net)
            Add(w.Kind == "router" ? "It's my new router" : "It's expected", () => Inventory.Change(() =>
            {
                net.RouterMac = mac;
                // the user knows this router now: no "new device" for it
                foreach (var r in Inventory.Data.Devices.Where(x => x.Net == net.Id && x.Mac == mac && w.Kind == "router")) r.Known = true;
                foreach (var x in Inventory.Data.Warnings.Where(x => x.Net == w.Net && x.Mac == mac && x.Kind is "router" or "spoof")) x.Dismissed = true;
            }), true);
        if (w.Device is { } id && Inventory.Find(id) is { } d)
            Add("Show " + d.Display, () => { _selected = id; if (!Store.Current.ShowDetails) ViewSetting(x => x.ShowDetails = true); else RefreshDevices(); });
        Add("Dismiss", () => Inventory.Change(() => w.Dismissed = true));
        text.Children.Add(buttons);
        panel.Children.Add(text);
        return new Border
        {
            Child = panel,
            Background = Ui.R("Card"),
            BorderBrush = Ui.R("Danger"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 8)
        };
    }

    /// <summary>A page redrawn after a change keeps its scroll position (People, redrawn after every ping round).</summary>
    private static ScrollViewer? PageScroll(UIElement page) => page is DockPanel dock ? dock.Children.OfType<ScrollViewer>().FirstOrDefault() : null;

    /// <summary>Not while the mouse is busy with the page (an open list, a drag): it'd close under it.</summary>
    private static bool Busy => Mouse.Captured is not null;
}
