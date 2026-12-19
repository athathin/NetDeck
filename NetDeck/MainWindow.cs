using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NetDeck.Services;

namespace NetDeck;

/// <summary>
/// NetDeck's window: the menu bar (File, View) and toolbar on top, the pages on the left (Devices, Favorites,
/// New, Tools) with the network's state and Settings under them, the page on the right. The device pages are drawn again whenever the device list changes; Tools and
/// Settings only when opened (they hold text being typed).
/// </summary>
internal sealed partial class MainWindow : Window
{
    private readonly Grid _right = new();
    private readonly StackPanel _nav = new() { Margin = new Thickness(10, 0, 10, 10) };
    private string _page = "Devices";
    private readonly System.Windows.Threading.DispatcherTimer _redrawSoon = new() { Interval = TimeSpan.FromMilliseconds(60) };

    public MainWindow()
    {
        Title = "NetDeck";
        Width = 1300;
        Height = 800;
        MinWidth = 900;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.R("Bg");
        Foreground = Ui.R("Text");
        FontFamily = new FontFamily("Segoe UI");
        UseLayoutRounding = true;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/icon.ico"));
        App.DarkTitleBar(this);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        var sidebar = new Border { Background = Ui.R("Panel"), BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(0, 0, 1, 0), Child = Sidebar() };
        body.Children.Add(sidebar);
        Grid.SetColumn(_right, 1);
        body.Children.Add(_right);
        var root = new DockPanel();
        var menu = MenuBar();
        DockPanel.SetDock(menu, Dock.Top);
        root.Children.Add(menu);
        var toolbar = Toolbar();
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);
        root.Children.Add(body);
        Content = root;
        ApplyZoom();

        Inventory.Changed += () => { _redrawSoon.Stop(); _redrawSoon.Start(); };
        _redrawSoon.Tick += (_, _) =>
        {
            _redrawSoon.Stop();
            FillNav();
            if (IsDevicePage) RefreshDevices();
            else if (_page == "People" && !Busy) Redraw();
        };
        Health.Measured += () => { if (_page == "Health" && !Busy) Redraw(); };
        // a theme switch: the page is drawn again, so NetDeck's own tints (alternate rows, online tiles, people at home) follow
        DeckUpdates.Theme.Changed += Redraw;
        Watch.StateChanged += UpdateStatus;
        Watch.StateChanged += UpdateToolbar;
        Keys();
        Redraw();
        UpdateStatus();
    }

    private bool IsDevicePage => _page is "Devices" or "Favorites" or "New";

    private void Keys()
    {
        void Key(Key key, ModifierKeys mods, Action run) => InputBindings.Add(new KeyBinding(new Command(run), key, mods));
        Key(System.Windows.Input.Key.D1, ModifierKeys.Control, () => Go("Devices"));
        Key(System.Windows.Input.Key.D2, ModifierKeys.Control, () => Go("Favorites"));
        Key(System.Windows.Input.Key.D3, ModifierKeys.Control, () => Go("New"));
        Key(System.Windows.Input.Key.D4, ModifierKeys.Control, () => Go("Tools"));
        Key(System.Windows.Input.Key.D5, ModifierKeys.Control, () => Go("People"));
        Key(System.Windows.Input.Key.D6, ModifierKeys.Control, () => Go("Health"));
        Key(System.Windows.Input.Key.D7, ModifierKeys.Control, () => Go("Week"));
        Key(System.Windows.Input.Key.F5, ModifierKeys.None, () => { _ = Watch.Scan(true); });
        Key(System.Windows.Input.Key.R, ModifierKeys.Control, () => { _ = Watch.Scan(true); });
        Key(System.Windows.Input.Key.F, ModifierKeys.Control, () =>
        {
            if (!IsDevicePage) Go("Devices");
            _search.Focus();
            _search.SelectAll();
        });
        Key(System.Windows.Input.Key.Escape, ModifierKeys.None, () =>
        {
            if (IsDevicePage && _selected is not null) Select(null);
        });
        // File and View menus
        Key(System.Windows.Input.Key.S, ModifierKeys.Control, SaveAs);
        Key(System.Windows.Input.Key.P, ModifierKeys.Control, PrintList);
        foreach (var plus in new[] { System.Windows.Input.Key.OemPlus, System.Windows.Input.Key.Add }) Key(plus, ModifierKeys.Control, () => Zoom(+0.1));
        foreach (var minus in new[] { System.Windows.Input.Key.OemMinus, System.Windows.Input.Key.Subtract }) Key(minus, ModifierKeys.Control, () => Zoom(-0.1));
        foreach (var zero in new[] { System.Windows.Input.Key.D0, System.Windows.Input.Key.NumPad0 }) Key(zero, ModifierKeys.Control, () => Zoom(0));
    }

    /// <summary>Goes to a page (and opens a device on it).</summary>
    public void Go(string page, string? device = null)
    {
        if (page == "Settings")
        {
            // (the settings are a window of their own, the same in every Deck app)
            ShowSettings();
            return;
        }
        _page = page;
        if (device is not null) _selected = device;
        Redraw();
    }

    /// <summary>Draws the side bar's buttons and the page again.</summary>
    public void Redraw()
    {
        FillNav();
        UpdateToolbar();
        // the same page drawn again stays scrolled where it was
        var keepScroll = _drawn == _page && _right.Children.Count > 0 && PageScroll(_right.Children[0]) is { } old ? old.VerticalOffset : 0;
        _right.Children.Clear();
        UIElement page;
        try
        {
            page = _page switch
            {
                "Tools" => ToolsPage(),
                "People" => PeoplePage(),
                "Health" => HealthPage(),
                "Week" => WeekPage(),
                _ => DevicesPage()
            };
        }
        catch (Exception e)
        {
            // a page that can't be drawn says so (and the log has why), instead of staying empty
            Log.Write(e, "Page " + _page);
            page = Page(_page, Ui.Muted("This page couldn't be shown: " + e.Message + " (details in error.log in the data folder).", 14));
        }
        _right.Children.Add(page);
        _drawn = _page;
        if (keepScroll > 0 && PageScroll(page) is { } scroll) scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(keepScroll);
    }

    private string? _drawn;

    // ---------- the left side ----------

    private readonly TextBlock _netName = new() { FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _netState = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
    private readonly ProgressBar _scanBar = new() { Height = 4, Margin = new Thickness(0, 10, 0, 0), Maximum = 1 };

    private UIElement Sidebar()
    {
        var dock = new DockPanel();
        var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 18, 12, 18) };
        title.Children.Add(new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/icon-256.png")), Width = 28, Height = 28 });
        title.Children.Add(new TextBlock { Text = "NetDeck", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(title, Dock.Top);
        dock.Children.Add(title);

        var bottom = new StackPanel { Margin = new Thickness(10, 8, 10, 12) };
        var status = new StackPanel { Margin = new Thickness(12, 6, 12, 12) };
        status.Children.Add(_netName);
        status.Children.Add(_netState);
        status.Children.Add(_scanBar);
        bottom.Children.Add(status);
        bottom.Children.Add(Ui.Muted("NetDeck " + App.VersionText + "  ·  nothing leaves your home", 11.5, new Thickness(12, 8, 0, 0)));
        // Settings at the bottom left, as in the other Deck apps
        var settings = NavButton("\uE713", "Settings", () => Go("Settings"), false);
        settings.Margin = new Thickness(0, 8, 0, 0);
        bottom.Children.Add(settings);
        var bottomBorder = new Border { BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(0, 1, 0, 0), Child = bottom };
        DockPanel.SetDock(bottomBorder, Dock.Bottom);
        dock.Children.Add(bottomBorder);
        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _nav });
        return dock;
    }

    private void FillNav()
    {
        _nav.Children.Clear();
        var devices = Inventory.OnCurrent.ToList();
        var online = devices.Count(d => d.Online);
        var favorites = devices.Count(d => d.Favorite);
        var fresh = devices.Count(d => !d.Known);
        _nav.Children.Add(NavButton("", "Devices", () => Go("Devices"), _page == "Devices", devices.Count > 0 ? $"{online} / {devices.Count}" : null));
        _nav.Children.Add(NavButton("", "Favorites", () => Go("Favorites"), _page == "Favorites", favorites > 0 ? favorites.ToString() : null));
        _nav.Children.Add(NavButton("", "New", () => Go("New"), _page == "New", fresh > 0 ? fresh.ToString() : null, attention: fresh > 0));
        var people = Inventory.Data.People.Count;
        var home = Inventory.Current is { } here ? Inventory.Data.People.Count(p => p.Home == true && Inventory.Data.Devices.Any(d => d.Net == here.Id && d.Owner == p.Name)) : 0;
        _nav.Children.Add(NavButton("", "People", () => Go("People"), _page == "People", people > 0 ? $"{home} home" : null));
        _nav.Children.Add(NavButton("", "Health", () => Go("Health"), _page == "Health"));
        _nav.Children.Add(NavButton("", "Week", () => Go("Week"), _page == "Week"));
        _nav.Children.Add(NavButton("", "Tools", () => Go("Tools"), _page == "Tools"));
    }

    /// <summary>The network's name, what the last scan found, the progress of the one running, and the Scan button.</summary>
    public void UpdateStatus()
    {
        var net = Inventory.Current;
        _netName.Text = net?.Name ?? "No network yet";
        _netName.ToolTip = net is null ? null : $"{net.Cidr}  ·  router {net.Gateway}";
        string state;
        var problem = false;
        if (Watch.Scanning)
            state = (Watch.ScanPaused ? "Paused at " : "Scanning… ") + (Watch.Total > 0 ? $"{Watch.Done} of {Watch.Total} addresses" : "");
        else if (Watch.Problem is { } p) { state = p; problem = true; }
        else
        {
            var devices = Inventory.OnCurrent.ToList();
            var online = devices.Count(d => d.Online);
            state = (online == 1 ? "1 device online" : $"{online} devices online") +
                    (Watch.LastScan is { } last ? "  ·  scanned " + Text.Time(last) : "");
        }
        if (Store.Current.Paused && !Watch.Scanning) state += "\nWatching is paused (tray menu).";
        _netState.Text = state;
        _netState.Foreground = problem ? Ui.R("Danger") : Ui.R("Muted");
        _scanBar.Visibility = Watch.Scanning ? Visibility.Visible : Visibility.Collapsed;
        _scanBar.IsIndeterminate = Watch.Scanning && Watch.Total == 0;
        _scanBar.Value = Watch.Total > 0 ? (double)Watch.Done / Watch.Total : 0;
        if (!Watch.Scanning && IsDevicePage) RefreshDevices();
    }

    /// <summary>A page's button: icon, name and a count on the right.</summary>
    private static Button NavButton(string glyph, string label, Action click, bool current, string? count = null, bool attention = false)
    {
        var row = new DockPanel();
        if (count is not null)
        {
            var c = new TextBlock { Text = count, FontSize = 12, Foreground = attention ? Ui.R("Warn") : Ui.R("Muted"), FontWeight = attention ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(c, Dock.Right);
            row.Children.Add(c);
        }
        var icon = Ui.Glyph(glyph, 15, current ? Ui.R("Text") : Ui.R("Muted"));
        icon.Width = 22;
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = label, FontSize = 14, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var b = new Button
        {
            Content = row,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 2),
            Background = current ? Ui.R("Card") : Brushes.Transparent
        };
        Ui.AutomationName(b, label);
        b.Click += (_, _) => click();
        return b;
    }

    // ---------- shared page pieces ----------

    /// <summary>A page: a title row (with buttons on the right), then its content, scrolling when <paramref name="scroll"/>.</summary>
    private static UIElement Page(string title, UIElement content, bool scroll = true, params UIElement[] buttons)
    {
        var dock = new DockPanel { Margin = new Thickness(32, 24, 32, 0) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in buttons)
        {
            if (b is FrameworkElement fe) fe.Margin = new Thickness(8, 0, 0, 0);
            right.Children.Add(b);
        }
        DockPanel.SetDock(right, Dock.Right);
        head.Children.Add(right);
        head.Children.Add(Ui.PageTitle(title));
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        if (content is FrameworkElement { MaxWidth: < double.PositiveInfinity } narrow)
        {
            var column = new Grid();
            column.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = narrow.MaxWidth });
            column.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) });
            narrow.MaxWidth = double.PositiveInfinity;
            narrow.HorizontalAlignment = HorizontalAlignment.Stretch;
            column.Children.Add(narrow);
            content = column;
        }
        if (scroll)
        {
            if (content is FrameworkElement f) f.Margin = new Thickness(0, 0, 0, 28);
            dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content });
        }
        else
        {
            if (content is FrameworkElement f) f.Margin = new Thickness(0, 0, 0, 24);
            dock.Children.Add(content);
        }
        return dock;
    }

    private static Button PlainButton(string glyph, string text, Action click)
    {
        var b = new Button { Content = Ui.IconText(glyph, text, null, 13), Padding = new Thickness(12, 7, 12, 7) };
        Ui.AutomationName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>A section heading inside a page ("Online", "Offline").</summary>
    private static TextBlock Section(string text, Brush? brush = null) => new()
    {
        Text = text,
        FontSize = 13,
        FontWeight = FontWeights.SemiBold,
        Foreground = brush ?? Ui.R("Muted"),
        Margin = new Thickness(2, 18, 0, 8)
    };

    /// <summary>Opens a file, folder, address or program the Windows way.</summary>
    public static void Open(string target, string? args = null)
    {
        try
        {
            var info = args is null ? new ProcessStartInfo(target) { UseShellExecute = true } : new ProcessStartInfo(target, args) { UseShellExecute = true };
            Process.Start(info);
        }
        catch (Exception e)
        {
            Log.Write(e, "Open " + target);
            if (App.Current.Window is { } w) Dialog.Tell(w, "Couldn't open it", e.Message);
        }
    }

    public static void Copy(string text)
    {
        try { Clipboard.SetText(text); }
        catch (Exception e) { Log.Write(e, "Copy"); }
    }
}
