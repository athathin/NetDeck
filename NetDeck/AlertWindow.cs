using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using NetDeck.Services;

namespace NetDeck;

/// <summary>
/// An alert: a card in the bottom right corner, over other windows but without taking the keyboard. New devices stay until
/// answered ("It's mine" or Show); a watched device coming or going closes by itself after a minute. Several stack upwards.
/// </summary>
internal sealed class AlertWindow : Window
{
    private static readonly List<AlertWindow> Showing = [];
    private const double CardWidth = 360;

    private readonly string _key;

    /// <summary>A device never seen before joined the network.</summary>
    public static void NewDevice(Device d)
    {
        var detail = string.Join("  ·  ", new[] { d.Vendor == d.Display ? null : d.Vendor, d.Ip, d.HostName == d.Display ? null : d.HostName }.Where(x => !string.IsNullOrEmpty(x)));
        Show("new|" + d.Id, "New device on " + (Inventory.Current?.Name ?? "your network"), d.Display + "\n" + detail,
            d.GlyphNow(Inventory.Current?.Gateway), Ui.R("Warn"), d, closeAfter: null, mine: true);
    }

    /// <summary>More new devices than cards.</summary>
    public static void Many(int more) =>
        Show("new|many", $"{more} more new devices", "They're listed under New in NetDeck.", "", Ui.R("Warn"), null, null, false);

    /// <summary>A watched device came online or went offline.</summary>
    public static void Presence(Device d, bool online) =>
        Show((online ? "up|" : "down|") + d.Id, d.Display + (online ? " is online" : " went offline"),
            online ? d.Ip + (d.Rtt is { } r ? $"  ·  {r} ms" : "") : "Last seen " + Text.Ago(d.LastSeen, DateTime.Now),
            d.GlyphNow(Inventory.Current?.Gateway), online ? Ui.R("Good") : Ui.R("Danger"), d, TimeSpan.FromMinutes(1), false);

    /// <summary>A security warning (stays until dismissed; Show opens the Devices page, where it's listed).</summary>
    public static void Security(Warning w)
    {
        var device = w.Device is null ? null : Inventory.Find(w.Device);
        Show("sec|" + w.Id, w.Title, w.Text, "\uE7BA", Ui.R("Danger"), device, null, false, "Devices");
    }

    /// <summary>A person arrived or left.</summary>
    public static void Person(PersonEvent e) =>
        Show("person|" + e.Person.Name, e.Person.Name + (e.Arrived ? " is home" : " left"),
            (e.Arrived ? "Arrived at " : "Last seen at ") + Text.Time(e.At), e.Arrived ? "\uE80F" : "\uE7E8",
            e.Arrived ? Ui.R("Good") : Ui.R("Muted"), null, TimeSpan.FromMinutes(2), false, "People");

    /// <summary>Monday's card: last week in one line; Show opens the Week page.</summary>
    public static void Weekly(string network, string line) =>
        Show("weekly", "Last week on " + network, line, "\uE787", Ui.R("Accent"), null, TimeSpan.FromMinutes(5), false, "Week");

    /// <summary>A test card (Settings).</summary>
    public static void Test() =>
        Show("test", "New device on your network", "Example phone\nSamsung Electronics  ·  192.168.1.23", "", Ui.R("Warn"), null, null, false);

    private static void Show(string key, string title, string detail, string glyph, Brush color, Device? device, TimeSpan? closeAfter, bool mine, string? page = null)
    {
        // the same card again replaces the old one, and "online" replaces the same device's "offline" (and back)
        static string Subject(string k) => k.StartsWith("up|", StringComparison.Ordinal) || k.StartsWith("down|", StringComparison.Ordinal) ? "presence|" + k[(k.IndexOf('|') + 1)..] : k;
        foreach (var old in Showing.Where(w => Subject(w._key) == Subject(key)).ToList()) old.Done();
        var w = new AlertWindow(key, title, detail, glyph, color, device, mine, page);
        Showing.Add(w);
        w.Show();
        Arrange();
        if (closeAfter is { } after)
        {
            var timer = new DispatcherTimer { Interval = after };
            timer.Tick += (_, _) => { timer.Stop(); if (Showing.Contains(w)) w.Done(); };
            timer.Start();
        }
        if (Store.Current.AlertSound) Sound();
    }

    private static void Sound()
    {
        try
        {
            var wav = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Windows Notify System Generic.wav");
            if (File.Exists(wav)) new System.Media.SoundPlayer(wav).Play();
            else System.Media.SystemSounds.Asterisk.Play();
        }
        catch (Exception e) { Log.Write(e, "Alert sound"); }
    }

    /// <summary>Stacks the cards from the bottom right corner upwards.</summary>
    private static void Arrange()
    {
        var area = SystemParameters.WorkArea;
        var bottom = area.Bottom;
        foreach (var w in Showing)
        {
            w.UpdateLayout();
            w.Left = area.Right - w.ActualWidth;
            w.Top = bottom - w.ActualHeight;
            bottom = w.Top + 16;   // the cards' shadow margins overlap
        }
    }

    private AlertWindow(string key, string title, string detail, string glyph, Brush color, Device? device, bool mine, string? page)
    {
        _key = key;
        Title = "NetDeck: " + title;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI");
        Foreground = Ui.R("Text");
        UseLayoutRounding = true;

        var panel = new StackPanel { Width = CardWidth };
        var head = new DockPanel();
        var close = Ui.IconButton("", "Dismiss", Done, 11);
        close.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        var iconText = Ui.Glyph(glyph, 16, color);
        iconText.HorizontalAlignment = HorizontalAlignment.Center;
        var icon = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(9),
            Background = Ui.R("Card"),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = iconText
        };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(Ui.Muted(detail, 12.5, new Thickness(0, 3, 0, 0)));
        head.Children.Add(text);
        panel.Children.Add(head);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        if (mine && device is not null)
        {
            var known = new Button { Content = Ui.IconText("", "It's mine", null, 12.5), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 6, 12, 6) };
            Ui.AutomationName(known, "It's mine");
            known.Click += (_, _) => { Inventory.Change(() => device.Known = true); Done(); };
            buttons.Children.Add(known);
        }
        var open = new Button { Content = "Show", Style = Ui.S("AccentButton"), Padding = new Thickness(16, 6, 16, 6) };
        Ui.AutomationName(open, "Show");
        open.Click += (_, _) =>
        {
            Done();
            if (key == "test") return;
            if (page is not null) { App.Current.ShowPage(page, device?.Id); return; }
            App.Current.ShowPage(key.StartsWith("new|", StringComparison.Ordinal) && device is null ? "New" : "Devices", device?.Id);
        };
        buttons.Children.Add(open);
        panel.Children.Add(buttons);

        var card = Ui.CardBorder(panel, new Thickness(16, 14, 12, 14));
        card.BorderBrush = color;
        card.Margin = new Thickness(16);
        card.Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 3, Opacity = 0.55, Color = Colors.Black };
        Content = card;
    }

    private void Done()
    {
        Showing.Remove(this);
        Close();
        Arrange();
    }
}
