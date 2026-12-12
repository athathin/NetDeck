using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using NetDeck.Services;

namespace NetDeck;

/// <summary>The menu bar across the top: File (scan, scan from file, save as, print, favorites, exit) and View (what the list shows).</summary>
internal sealed partial class MainWindow
{
    private UIElement MenuBar()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 3, 8, 3) };
        bar.Children.Add(MenuButton("_File", "File", FileMenu));
        bar.Children.Add(MenuButton("_View", "View", ViewMenu));
        var settings = MenuButton("_Settings", "Settings", null);
        settings.Click += (_, _) => Go("Settings");
        bar.Children.Add(settings);
        return new Border { Child = bar, Background = Ui.R("Panel"), BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    private readonly Dictionary<string, Button> _menuButtons = [];

    private Button MenuButton(string label, string name, Func<ContextMenu>? build)
    {
        var b = new Button
        {
            Content = new AccessText { Text = label, FontSize = 13 },
            Padding = new Thickness(12, 4, 12, 5),
            Background = Brushes.Transparent,
            Margin = new Thickness(0, 0, 2, 0)
        };
        Ui.AutomationName(b, name);
        if (build is not null) b.Click += (_, _) => OpenMenu(b, build);
        _menuButtons[name] = b;
        return b;
    }

    private static void OpenMenu(Button b, Func<ContextMenu> build)
    {
        var menu = build();
        menu.PlacementTarget = b;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>A menu item with its shortcut shown on the right.</summary>
    private static MenuItem Item(string label, Action click, string? keys = null, bool? current = null, string? glyph = null, bool enabled = true)
    {
        var item = Ui.Item(label, click, current, glyph);
        if (keys is not null) item.InputGestureText = keys;
        item.IsEnabled = enabled;
        return item;
    }

    private static MenuItem Sub(string label, string glyph, params object[] items)
    {
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Ui.Glyph(glyph, 13);
        icon.Margin = new Thickness(0, 0, 10, 0);
        header.Children.Add(icon);
        header.Children.Add(new TextBlock { Text = label });
        var sub = new MenuItem { Header = header };
        Ui.AutomationName(sub, label);
        foreach (var i in items) sub.Items.Add(i);
        return sub;
    }

    // ---------- File ----------

    private ContextMenu FileMenu()
    {
        var m = new ContextMenu();
        m.Items.Add(Item("Scan now", () => { _ = Watch.Scan(true); }, "F5", glyph: "", enabled: !Watch.Scanning));
        m.Items.Add(Item("Scan from file…", ScanFromFile, glyph: "", enabled: !Watch.Scanning));
        m.Items.Add(new Separator());
        m.Items.Add(Item("Save as…", SaveAs, "Ctrl+S", glyph: ""));
        m.Items.Add(Item("Print preview…", PrintList, "Ctrl+P", glyph: ""));
        m.Items.Add(new Separator());
        m.Items.Add(Item("Load favorites…", LoadFavorites, glyph: ""));
        m.Items.Add(Item("Save favorites…", SaveFavorites, glyph: "", enabled: Inventory.OnCurrent.Any(d => d.Favorite)));
        m.Items.Add(new Separator());
        m.Items.Add(Item("Exit", () => App.Current.Quit(), glyph: ""));
        return m;
    }

    /// <summary>The devices in the order the list shows them: online first, then offline, each in the chosen sort order.</summary>
    private List<Device> Listed() => Shown().OrderByDescending(d => d.Online).ToList();

    private void PrintList() => PrintPreview.Open(this, Listed(), Inventory.Current?.Gateway, Inventory.Current?.Name ?? "Network");

    private static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    private void ScanFromFile()
    {
        var pick = new OpenFileDialog
        {
            Title = "Scan the addresses in a file",
            Filter = "Address lists (*.txt;*.xml)|*.txt;*.xml|All files (*.*)|*.*",
            InitialDirectory = Desktop
        };
        if (pick.ShowDialog(this) != true) return;
        try
        {
            var (hosts, error) = Export.ReadTargets(pick.FileName);
            if (hosts is null) { Dialog.Tell(this, "Nothing to scan", error ?? ""); return; }
            Go("Devices");
            _ = Watch.Scan(true, hosts);
        }
        catch (Exception e)
        {
            Log.Write(e, "Scan from file");
            Dialog.Tell(this, "Couldn't read the file", e.Message);
        }
    }

    private void SaveAs()
    {
        var list = Listed();
        var net = Inventory.Current?.Name ?? "Network";
        var pick = new SaveFileDialog
        {
            Title = "Save the device list",
            Filter = "CSV for Excel (*.csv)|*.csv|Web page (*.html)|*.html|XML (*.xml)|*.xml",
            FileName = "NetDeck " + string.Concat(net.Split(Path.GetInvalidFileNameChars())) + " " + DateTime.Now.ToString("yyyy-MM-dd"),
            InitialDirectory = Desktop
        };
        if (pick.ShowDialog(this) != true) return;
        try
        {
            Export.Save(pick.FileName, list, Inventory.Current?.Gateway, net);
            Open(Path.GetDirectoryName(pick.FileName)!);
        }
        catch (Exception e)
        {
            Log.Write(e, "Save as");
            Dialog.Tell(this, "Couldn't save it", e.Message);
        }
    }

    private void SaveFavorites()
    {
        var pick = new SaveFileDialog { Title = "Save favorites", Filter = "NetDeck favorites (*.json)|*.json", FileName = "NetDeck favorites", InitialDirectory = Desktop };
        if (pick.ShowDialog(this) != true) return;
        try { Export.SaveFavorites(pick.FileName, Inventory.OnCurrent.Where(d => d.Favorite)); }
        catch (Exception e) { Log.Write(e, "Save favorites"); Dialog.Tell(this, "Couldn't save them", e.Message); }
    }

    private void LoadFavorites()
    {
        if (Inventory.Current is not { } net) { Dialog.Tell(this, "Scan first", "Favorites belong to a network: let NetDeck scan this one first."); return; }
        var pick = new OpenFileDialog
        {
            Title = "Load favorites",
            Filter = "Favorites (*.json;*.xml)|*.json;*.xml|All files (*.*)|*.*",
            InitialDirectory = Desktop
        };
        if (pick.ShowDialog(this) != true) return;
        try
        {
            var list = Export.ReadFavorites(pick.FileName);
            if (list.Count == 0) { Dialog.Tell(this, "No favorites in it", "The file has no devices with an address."); return; }
            (int Starred, int Added) result = default;
            Inventory.Change(() => result = Export.LoadFavorites(Inventory.Data, net, list, DateTime.Now));
            Dialog.Tell(this, "Favorites loaded", $"{result.Starred} devices already known got a star; {result.Added} not seen yet were added (offline until they show up). They're on {net.Name}.");
            Go("Favorites");
        }
        catch (Exception e)
        {
            Log.Write(e, "Load favorites");
            Dialog.Tell(this, "Couldn't read the file", e.Message);
        }
    }

    // ---------- View ----------

    private ContextMenu ViewMenu()
    {
        var s = Store.Current;
        var m = new ContextMenu();
        m.Items.Add(Item("Show online", () => SetShow(!s.ShowOnline, s.ShowOffline), current: s.ShowOnline));
        m.Items.Add(Item("Show offline", () => SetShow(s.ShowOnline, !s.ShowOffline), current: s.ShowOffline));
        m.Items.Add(new Separator());
        m.Items.Add(Item("Expand all", () => SetCollapsed([]), glyph: ""));
        m.Items.Add(Item("Collapse all", () => SetCollapsed(["Online", "Offline"]), glyph: ""));
        m.Items.Add(new Separator());
        m.Items.Add(Item("Toolbar", () => ViewSetting(x => x.ShowToolbar = !s.ShowToolbar), current: s.ShowToolbar));
        m.Items.Add(Item("Details pane", () => ViewSetting(x => x.ShowDetails = !s.ShowDetails), current: s.ShowDetails));
        m.Items.Add(Sub("Columns", "",
            Column("Address", s), Column("MAC", s), Column("Services", s), Column("Ping", s, "Ping time")));
        m.Items.Add(Sub("Sort by", "",
            Item("Address", () => ViewSetting(x => x.Sort = "Address"), current: s.Sort == "Address"),
            Item("Name", () => ViewSetting(x => x.Sort = "Name"), current: s.Sort == "Name"),
            Item("Last seen", () => ViewSetting(x => x.Sort = "Seen"), current: s.Sort == "Seen")));
        m.Items.Add(new Separator());
        m.Items.Add(Item("Larger text", () => Zoom(+0.1), "Ctrl++", glyph: ""));
        m.Items.Add(Item("Smaller text", () => Zoom(-0.1), "Ctrl+−", glyph: ""));
        m.Items.Add(Item("Normal size", () => Zoom(0), "Ctrl+0", enabled: Math.Abs(s.TextScale - 1) > 0.01));
        return m;
    }

    private MenuItem Column(string key, Settings s, string? label = null) =>
        Item(label ?? key, () => ViewSetting(x =>
        {
            if (!x.HiddenColumns.Remove(key)) x.HiddenColumns.Add(key);
        }), current: !s.HiddenColumns.Contains(key));

    private void SetShow(bool online, bool offline)
    {
        // never both off: an empty list would look like a broken network
        if (!online && !offline) online = offline = true;
        ViewSetting(x => { x.ShowOnline = online; x.ShowOffline = offline; });
    }

    private void SetCollapsed(List<string> sections) => ViewSetting(x => x.Collapsed = sections);

    /// <summary>Changes a View setting and draws the device page again (its toolbar and columns depend on them).</summary>
    private void ViewSetting(Action<Settings> change)
    {
        Store.Update(change);
        if (IsDevicePage) Redraw();
        else UpdateToolbar();
    }

    /// <summary>Text size: +0.1 / −0.1 steps between 0.8 and 1.6; 0 = back to normal.</summary>
    private void Zoom(double step)
    {
        var scale = step == 0 ? 1.0 : Math.Round(Math.Clamp(Store.Current.TextScale + step, 0.8, 1.6), 1);
        Store.Update(x => x.TextScale = scale);
        ApplyZoom();
    }

    private void ApplyZoom()
    {
        if (Content is FrameworkElement root)
        {
            var scale = Store.Current.TextScale;
            root.LayoutTransform = Math.Abs(scale - 1) < 0.01 ? Transform.Identity : new ScaleTransform(scale, scale);
        }
    }
}
