using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetDeck.Services;

namespace NetDeck;

/// <summary>A continuous ping (once a second) with its last replies and a count of lost ones; stops when hidden.</summary>
internal sealed class PingView : StackPanel
{
    private readonly TextBox _address = new() { Width = 220 };
    private readonly Button _start = new() { MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock _stats = new() { FontSize = 12.5, Margin = new Thickness(0, 12, 0, 6) };
    private readonly StackPanel _lines = new();
    private CancellationTokenSource? _cts;

    public PingView(string? ip)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        _address.Text = ip ?? "";
        if (ip is null)
        {
            row.Children.Add(Ui.HintBox(_address, "Address or name"));
            Ui.AutomationName(_address, "Address to ping");
        }
        else row.Children.Add(new TextBlock { Text = ip, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Width = 220 });
        _start.Style = Ui.S("AccentButton");
        Ui.AutomationName(_start, "Start or stop pinging");
        _start.Click += (_, _) => { if (_cts is null) Start(); else Stop(); };
        _address.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && _cts is null) Start(); };
        row.Children.Add(_start);
        Children.Add(row);
        _stats.Foreground = Ui.R("Muted");
        _stats.Visibility = Visibility.Collapsed;
        Children.Add(_stats);
        Children.Add(_lines);
        ShowButton();
        Unloaded += (_, _) => Stop();
    }

    private void ShowButton() => _start.Content = _cts is null ? "Ping" : "Stop";

    public async void Start()
    {
        var text = _address.Text.Trim();
        if (text.Length == 0) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        ShowButton();
        _lines.Children.Clear();
        _stats.Visibility = Visibility.Visible;
        IPAddress? ip;
        if (!IPAddress.TryParse(text, out ip))
        {
            _stats.Text = "Looking up " + text + "…";
            try { ip = (await Dns.GetHostAddressesAsync(text, System.Net.Sockets.AddressFamily.InterNetwork, ct)).FirstOrDefault(); }
            catch { ip = null; }
            if (ip is null)
            {
                _stats.Text = "No device by that name.";
                Stop();
                return;
            }
        }
        int sent = 0, lost = 0;
        var times = new List<int>();
        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.Now;
            var rtt = await Scanner.Ping(ip, 2000);
            if (ct.IsCancellationRequested) break;
            sent++;
            if (rtt is { } r) times.Add(r); else lost++;
            _lines.Children.Insert(0, new TextBlock
            {
                Text = $"{started:HH:mm:ss}   " + (rtt is { } ms ? $"reply from {ip} in {ms} ms" : "no answer"),
                FontFamily = Ui.Mono,
                FontSize = 12.5,
                Foreground = rtt is null ? Ui.R("Danger") : Ui.R("Text"),
                Margin = new Thickness(0, 1, 0, 1)
            });
            while (_lines.Children.Count > 12) _lines.Children.RemoveAt(_lines.Children.Count - 1);
            _stats.Text = $"{sent} sent  ·  {lost} lost ({100.0 * lost / sent:0}%)" + (times.Count > 0 ? $"  ·  average {times.Average():0} ms, best {times.Min()}, worst {times.Max()}" : "");
            var wait = TimeSpan.FromSeconds(1) - (DateTime.Now - started);
            if (wait > TimeSpan.Zero)
                try { await Task.Delay(wait, ct); } catch (OperationCanceledException) { }
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        ShowButton();
    }
}

/// <summary>A TCP port scan of one address: a set of ports or typed ones, its progress, and the open ports found.</summary>
internal sealed class PortScanView : StackPanel
{
    private readonly TextBox _address = new() { Width = 220 };
    private readonly ComboBox _set = new() { Width = 260 };
    private readonly TextBox _custom = new() { Width = 260, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _start = new() { MinWidth = 90 };
    private readonly ProgressBar _bar = new() { Height = 4, Maximum = 1, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _state = new() { FontSize = 12.5, Margin = new Thickness(0, 10, 0, 6), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _results = new();
    private CancellationTokenSource? _cts;

    public PortScanView(string? ip)
    {
        _address.Text = ip ?? "";
        var top = new WrapPanel();
        if (ip is null)
        {
            var box = Ui.HintBox(_address, "Address or name");
            Ui.AutomationName(_address, "Address to scan");
            box.Margin = new Thickness(0, 0, 8, 8);
            top.Children.Add(box);
        }
        _set.ItemsSource = Ports.Sets.Select(s => s.Label).Append("Ports I type").ToList();
        _set.SelectedIndex = 0;
        Ui.AutomationName(_set, "Which ports");
        _set.Margin = new Thickness(0, 0, 8, 8);
        top.Children.Add(_set);
        _start.Style = Ui.S("AccentButton");
        _start.Margin = new Thickness(0, 0, 0, 8);
        Ui.AutomationName(_start, "Start or stop the port scan");
        _start.Click += (_, _) => { if (_cts is null) Start(); else Stop(); };
        top.Children.Add(_start);
        Children.Add(top);
        var customBox = Ui.HintBox(_custom, "e.g. 22, 80, 8000-8100");
        customBox.Visibility = Visibility.Collapsed;
        customBox.HorizontalAlignment = HorizontalAlignment.Left;
        _set.SelectionChanged += (_, _) => customBox.Visibility = _set.SelectedIndex == Ports.Sets.Length ? Visibility.Visible : Visibility.Collapsed;
        Children.Add(customBox);
        Children.Add(_bar);
        _state.Foreground = Ui.R("Muted");
        Children.Add(_state);
        Children.Add(_results);
        ShowButton();
        Unloaded += (_, _) => Stop();
    }

    private void ShowButton() => _start.Content = _cts is null ? "Scan" : "Stop";

    private async void Start()
    {
        var text = _address.Text.Trim();
        if (text.Length == 0) { _state.Text = "Type an address first."; return; }
        List<int> ports;
        if (_set.SelectedIndex == Ports.Sets.Length)
        {
            if (Ports.Parse(_custom.Text) is not { } typed) { _state.Text = "Type ports like 22, 80, 8000-8100 (1 to 65535)."; return; }
            ports = typed;
        }
        else ports = Ports.Sets[Math.Max(0, _set.SelectedIndex)].Ports().ToList();

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        ShowButton();
        _results.Children.Clear();
        try
        {
            if (!IPAddress.TryParse(text, out var ip))
            {
                _state.Text = "Looking up " + text + "…";
                ip = (await Dns.GetHostAddressesAsync(text, System.Net.Sockets.AddressFamily.InterNetwork, ct)).FirstOrDefault();
                if (ip is null) { _state.Text = "No device by that name."; return; }
            }
            _bar.Visibility = Visibility.Visible;
            _bar.Value = 0;
            var started = DateTime.Now;
            var last = DateTime.MinValue;
            var progress = new Progress<int>(n =>
            {
                if ((DateTime.Now - last).TotalMilliseconds < 120 && n < ports.Count) return;
                last = DateTime.Now;
                _bar.Value = (double)n / ports.Count;
                _state.Text = $"Checked {n:N0} of {ports.Count:N0} ports…";
            });
            var open = await Task.Run(() => Scanner.OpenPorts(ip, ports, 700, progress, ct, ports.Count > 2000 ? 400 : 200), ct);
            var took = DateTime.Now - started;
            _state.Text = (open.Count == 0 ? $"No open ports among the {ports.Count:N0} checked" : open.Count == 1 ? "1 open port" : $"{open.Count} open ports")
                + $" on {ip}  ·  {took.TotalSeconds:0.0} s";
            foreach (var port in open) _results.Children.Add(ResultRow(ip, port));
        }
        catch (OperationCanceledException) { _state.Text = "Stopped."; }
        catch (Exception e)
        {
            Log.Write(e, "Port scan");
            _state.Text = "It failed: " + e.Message;
        }
        finally
        {
            _bar.Visibility = Visibility.Collapsed;
            _cts = null;
            ShowButton();
        }
    }

    private static UIElement ResultRow(IPAddress ip, int port)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        if (Ports.WebScheme(port) is { } scheme)
        {
            var url = $"{scheme}://{ip}" + (port is 80 or 443 ? "" : ":" + port) + "/";
            var b = new Button { Content = "Open", Padding = new Thickness(10, 3, 10, 3), ToolTip = url };
            Ui.AutomationName(b, "Open port " + port);
            b.Click += (_, _) => MainWindow.Open(url);
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
        }
        row.Children.Add(new TextBlock { Text = port.ToString(), Width = 70, FontFamily = Ui.Mono, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = Ports.Name(port) is { Length: > 0 } n ? n : "unknown service", FontSize = 13, Foreground = Ports.Name(port).Length > 0 ? Ui.R("Text") : Ui.R("Muted"), VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    public void Stop()
    {
        _cts?.Cancel();
    }
}

/// <summary>Ping or port scan of one device, in a card over the window.</summary>
internal static class PingWindow
{
    public static void Open(Window owner, string ip, string name) => ToolCard.Show(owner, "Ping " + name, new PingView(ip), view => view.Start());
}

internal static class PortScanWindow
{
    public static void Open(Window owner, string ip, string name) => ToolCard.Show(owner, "Port scan · " + name + " (" + ip + ")", new PortScanView(ip), null);
}

internal static class ToolCard
{
    public static void Show<T>(Window owner, string title, T view, Action<T>? started) where T : FrameworkElement
    {
        var w = new Window { SizeToContent = SizeToContent.Height, Width = 560 };
        var panel = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var close = Ui.IconButton("", "Close", () => w.Close(), 12);
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(Ui.Heading(title));
        panel.Children.Add(head);
        panel.Children.Add(new ScrollViewer { Content = view, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Dialog.Card(w, owner, title, panel);
        w.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) w.Close(); };
        w.Closed += (_, _) => (view as PingView)?.Stop();
        w.Closed += (_, _) => (view as PortScanView)?.Stop();
        if (started is not null) w.Loaded += (_, _) => started(view);
        w.ShowDialog();
    }
}
