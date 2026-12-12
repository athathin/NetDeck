using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetDeck.Services;

namespace NetDeck;

/// <summary>
/// The toolbar under the menu bar (View › Toolbar): Scan / Stop and Pause; scan this PC's subnet (IP) or its class C
/// network (C); expand / collapse the list; and the selected device's resources (shared folders, web, HTTPS, FTP,
/// Remote Desktop, SSH, Telnet, wake-up), each lit only when the device offers it (Settings › Resources decides what's
/// looked for).
/// </summary>
internal sealed partial class MainWindow
{
    private Border? _toolbar;
    private Button? _tbScan, _tbPause;
    private readonly List<(Button Button, Func<Device, bool> Has, string Does)> _tbResources = [];
    private readonly TextBlock _tbSelected = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 0, 4, 0) };

    private UIElement Toolbar()
    {
        var row = new DockPanel { Margin = new Thickness(10, 5, 10, 5), LastChildFill = true };
        var left = new StackPanel { Orientation = Orientation.Horizontal };

        _tbScan = new Button { Style = Ui.S("AccentButton"), Padding = new Thickness(14, 5, 16, 5), MinWidth = 92 };
        Ui.AutomationName(_tbScan, "Scan or stop");
        _tbScan.Click += (_, _) =>
        {
            if (Watch.Scanning) Watch.StopScan();
            else _ = Watch.Scan(true);
        };
        left.Children.Add(_tbScan);
        _tbPause = Tool("", "Pause", "Pause the scan", () =>
        {
            if (Watch.ScanPaused) Watch.ResumeScan(); else Watch.PauseScan();
        });
        left.Children.Add(_tbPause);
        left.Children.Add(Divider());

        left.Children.Add(TextTool("IP", "Scan the subnet of this PC", () => ScanNet(false)));
        left.Children.Add(TextTool("C", "Scan the class C network (/24) around this PC", () => ScanNet(true)));
        left.Children.Add(Divider());

        left.Children.Add(Tool("", "Expand all", "Expand all", () => SetCollapsed([])));
        left.Children.Add(Tool("", "Collapse all", "Collapse all", () => SetCollapsed(["Online", "Offline"])));
        left.Children.Add(Divider());

        _tbResources.Clear();
        void Resource(string glyph, string name, string does, Func<Device, bool> has, Action<Device> run)
        {
            var b = Tool(glyph, name, does, () => { if (SelectedDevice() is { } d) run(d); });
            _tbResources.Add((b, has, does));
            left.Children.Add(b);
        }
        static int? First(Device d, params int[] ports) => ports.Cast<int?>().FirstOrDefault(p => d.Ports.Contains(p!.Value));
        Resource("", "Shared folders", "Open its shared folders", d => d.Ports.Contains(445), d => OpenService(d, 445));
        Resource("", "Web page", "Open its web page (HTTP)", d => First(d, 80, 8080) is not null, d => OpenService(d, First(d, 80, 8080)!.Value));
        Resource("", "Secure web page", "Open its secure web page (HTTPS)", d => d.Ports.Contains(443), d => OpenService(d, 443));
        Resource("", "FTP", "Open its FTP site", d => d.Ports.Contains(21), d => OpenService(d, 21));
        Resource("", "Remote Desktop", "Connect with Remote Desktop (RDP)", d => d.Ports.Contains(3389), d => OpenService(d, 3389));
        Resource("", "SSH", "Open an SSH session", d => d.Ports.Contains(22), d => OpenService(d, 22));
        Resource("", "Telnet", "Open a Telnet session", d => d.Ports.Contains(23), d => OpenService(d, 23));
        Resource("", "Wake up", "Wake it up (wake-on-LAN)", d => d.CanWake, WakeDevice);

        DockPanel.SetDock(left, Dock.Left);
        row.Children.Add(left);
        _tbSelected.Foreground = Ui.R("Muted");
        row.Children.Add(_tbSelected);

        _toolbar = new Border { Child = row, Background = Ui.R("Panel"), BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(0, 0, 0, 1) };
        UpdateToolbar();
        return _toolbar;
    }

    private static Button Tool(string glyph, string name, string tip, Action click)
    {
        var b = new Button
        {
            Content = Ui.Glyph(glyph, 16, Ui.R("Text")),
            Width = 38,
            Height = 34,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 0, 0),
            Background = Brushes.Transparent,
            ToolTip = tip
        };
        ToolTipService.SetShowOnDisabled(b, true);
        Ui.AutomationName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    private static Button TextTool(string text, string tip, Action click)
    {
        var b = Tool("", text, tip, click);
        b.Content = new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Ui.Hex("#4C8DFF"), TextDecorations = TextDecorations.Underline };
        return b;
    }

    private static Border Divider() => new() { Width = 1, Height = 24, Background = Ui.R("Line"), Margin = new Thickness(10, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };

    private Device? SelectedDevice() => _selected is null ? null : Inventory.Find(_selected);

    /// <summary>Scan the subnet of this PC (IP) or the /24 around it (C), whatever range Settings has.</summary>
    private void ScanNet(bool classC)
    {
        var net = Networks.Current().FirstOrDefault();
        if (net is null) { Dialog.Tell(this, "Not connected", "This PC isn't connected to a network."); return; }
        if (!IsDevicePage) Go("Devices");
        _ = Watch.Scan(true, classC ? Ip.ClassC(net) : Ip.Subnet(net));
    }

    /// <summary>Scan / Stop, Pause / Resume, and the resource buttons for the selected device.</summary>
    private void UpdateToolbar()
    {
        if (_toolbar is null || _tbScan is null || _tbPause is null) return;
        _toolbar.Visibility = Store.Current.ShowToolbar ? Visibility.Visible : Visibility.Collapsed;
        _tbScan.Content = Watch.Scanning
            ? Ui.IconText("", "Stop", Brushes.White, 13)
            : Ui.IconText("", "Scan", Brushes.White, 13);
        _tbScan.ToolTip = Watch.Scanning ? "Stop the scan" : "Scan the network now (F5)";
        _tbPause.IsEnabled = Watch.Scanning;
        _tbPause.Opacity = Watch.Scanning ? 1 : 0.35;
        _tbPause.Content = Ui.Glyph(Watch.ScanPaused ? "" : "", 16, Ui.R("Text"));
        _tbPause.ToolTip = Watch.ScanPaused ? "Resume the scan" : "Pause the scan";
        Ui.AutomationName(_tbPause, Watch.ScanPaused ? "Resume" : "Pause");

        var d = SelectedDevice();
        foreach (var (button, has, does) in _tbResources)
        {
            var ok = d is not null && has(d);
            button.IsEnabled = ok;
            button.Opacity = ok ? 1 : 0.35;
            button.ToolTip = d is null ? does + " — select a device first" : ok ? does + ": " + d.Display : does + " — " + d.Display + " doesn't offer it";
        }
        _tbSelected.Text = d is null ? "Select a device to open its resources" : d.Display + "  ·  " + d.Ip;
    }
}
