using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetDeck.Services;

namespace NetDeck;

/// <summary>An address box and a button in one row (the shape every tool here starts with).</summary>
internal abstract class AddressTool : StackPanel
{
    protected readonly TextBox Address = new() { Width = 260 };
    protected readonly Button Go = new() { MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
    protected readonly TextBlock State = new() { FontSize = 12.5, Margin = new Thickness(0, 10, 0, 6), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    protected readonly StackPanel Results = new();
    protected CancellationTokenSource? Cts;
    private readonly string _label;

    protected AddressTool(string hint, string addressName, string label, string buttonName, string? initial = null)
    {
        _label = label;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        Address.Text = initial ?? "";
        row.Children.Add(Ui.HintBox(Address, hint));
        Ui.AutomationName(Address, addressName);
        Go.Style = Ui.S("AccentButton");
        Ui.AutomationName(Go, buttonName);
        Go.Click += (_, _) => { if (Cts is null) Start(); else Stop(); };
        Address.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && Cts is null) Start(); };
        row.Children.Add(Go);
        Children.Add(row);
        State.Foreground = Ui.R("Muted");
        Children.Add(State);
        Children.Add(Results);
        ShowButton();
        Unloaded += (_, _) => Stop();
    }

    protected void ShowButton() => Go.Content = Cts is null ? _label : "Stop";

    protected void Say(string text, Brush? brush = null)
    {
        State.Text = text;
        State.Foreground = brush ?? Ui.R("Muted");
        State.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    protected abstract void Start();

    public void Stop()
    {
        Cts?.Cancel();
        Cts = null;
        ShowButton();
    }

    /// <summary>The device NetDeck knows at this address on the current network, by its name.</summary>
    protected static string? Known(IPAddress ip)
    {
        var net = Inventory.Current?.Id;
        return Inventory.Data.Devices.FirstOrDefault(d => d.Net == net && d.Ip == ip.ToString()) is { } d ? d.Display : null;
    }

    /// <summary>A result row: fixed-width columns, the last one muted.</summary>
    protected static Grid Row(params (string Text, double Width, bool Muted)[] cells)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        for (var i = 0; i < cells.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = cells[i].Width > 0 ? new GridLength(cells[i].Width) : new GridLength(1, GridUnitType.Star) });
            var t = new TextBox { Text = cells[i].Text, Style = Ui.S("SelectableText"), FontSize = 12.5, Foreground = cells[i].Muted ? Ui.R("Muted") : Ui.R("Text"), TextWrapping = TextWrapping.NoWrap };
            if (cells[i].Width > 0 && !cells[i].Muted) t.FontFamily = Ui.Mono;
            Grid.SetColumn(t, i);
            g.Children.Add(t);
        }
        return g;
    }

    /// <summary>An IPv4 address typed, or the first one its name gives.</summary>
    protected static async Task<IPAddress?> Resolve(string text, CancellationToken ct)
    {
        if (IPAddress.TryParse(text, out var ip)) return ip.AddressFamily == AddressFamily.InterNetwork ? ip : null;
        return (await NetTools.Addresses(text, ct)).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
    }
}

/// <summary>Traceroute: each router between this PC and an address, with its answer time and name.</summary>
internal sealed class TraceView : AddressTool
{
    public TraceView() : base("Address or name, e.g. 8.8.8.8", "Address to trace", "Trace", "Start or stop the trace") { }

    protected override async void Start()
    {
        var text = Address.Text.Trim();
        if (text.Length == 0) return;
        Cts = new CancellationTokenSource();
        var ct = Cts.Token;
        ShowButton();
        Results.Children.Clear();
        Say("Looking up " + text + "…");
        var ip = await Resolve(text, ct);
        if (ct.IsCancellationRequested) return;
        if (ip is null) { Say("No IPv4 address by that name.", Ui.R("Danger")); Stop(); return; }
        Say($"The way to {ip}: each line is a router that passed it on.");
        var reached = false;
        await NetTools.Trace(ip, 30, 1500, hop =>
        {
            if (ct.IsCancellationRequested) return;
            reached |= hop.Reached;
            var name = new (string, double, bool)[]
            {
                (hop.Number.ToString(System.Globalization.CultureInfo.InvariantCulture), 36, true),
                (hop.Address?.ToString() ?? "*", 150, hop.Address is null),
                (hop.Ms is { } ms ? ms + " ms" : "no answer", 90, hop.Ms is null),
                (hop.Address is { } a ? Known(a) ?? "" : "this router doesn't answer traceroutes", 0, true)
            };
            var row = Row(name);
            Results.Children.Add(row);
            // the DNS name comes later, when there is one
            if (hop.Address is { } address && name[3].Item1.Length == 0 && row.Children[3] is TextBox box) FillName(box, address);
        }, ct);
        if (ct.IsCancellationRequested) return;
        Say(reached ? $"Reached {ip} in {Results.Children.Count} step{(Results.Children.Count == 1 ? "" : "s")}." : $"Didn't reach {ip}: it, or a router on the way, doesn't answer.", reached ? Ui.R("Good") : Ui.R("Warn"));
        Stop();
    }

    /// <summary>Puts a hop's DNS name in its row once it comes (on the window's thread; none = stays empty).</summary>
    private static async void FillName(TextBox box, IPAddress address)
    {
        if (await NetTools.DnsName(address) is { } dns) box.Text = dns;
    }
}


/// <summary>Name lookup both ways: a name's addresses, or an address's names (DNS, and NetDeck's own mDNS/NetBIOS on this network).</summary>
internal sealed class LookupView : AddressTool
{
    public LookupView() : base("Name or address, e.g. printer.local", "Name or address to look up", "Look up", "Start the lookup") { }

    protected override async void Start()
    {
        var text = Address.Text.Trim();
        if (text.Length == 0) return;
        Cts = new CancellationTokenSource();
        var ct = Cts.Token;
        ShowButton();
        Results.Children.Clear();
        Say("Looking up " + text + "…");
        try
        {
            if (IPAddress.TryParse(text, out var ip))
            {
                var dns = NetTools.DnsName(ip);
                var local = ip.AddressFamily == AddressFamily.InterNetwork && Watch.Net is { } net && net.Contains(ip)
                    ? Scanner.Name(ip, Scanner.Pace.Of(Store.Current), Scanner.NetBiosCharset(Store.Current.NetBiosCodePage), true, ct)
                    : Task.FromResult<(string?, string?)>((null, null));
                await Task.WhenAll(dns, local);
                if (ct.IsCancellationRequested) return;
                if (Known(ip) is { } known) Results.Children.Add(Row(("NetDeck", 130, true), (known, 0, false)));
                if (dns.Result is { } d) Results.Children.Add(Row(("DNS", 130, true), (d, 0, false)));
                if (local.Result.Item1 is { } n) Results.Children.Add(Row(("Its own name", 130, true), (n, 0, false)));
                if (local.Result.Item2 is { } u) Results.Children.Add(Row(("Signed in", 130, true), (u, 0, false)));
                Say(Results.Children.Count == 0 ? "No name for " + ip + ": DNS doesn't know it and it doesn't give one." : "");
            }
            else
            {
                var all = await NetTools.Addresses(text, ct);
                if (ct.IsCancellationRequested) return;
                foreach (var a in all.OrderBy(a => a.AddressFamily == AddressFamily.InterNetworkV6))
                    Results.Children.Add(Row((a.AddressFamily == AddressFamily.InterNetwork ? "IPv4" : "IPv6", 60, true), (a.ToString(), 0, false), (Known(a) ?? "", 200, true)));
                Say(all.Length == 0 ? $"Nothing answers to \"{text}\" (no DNS record, no device by that name)." : "", all.Length == 0 ? Ui.R("Warn") : null);
            }
        }
        catch (OperationCanceledException) { return; }
        Stop();
    }
}

/// <summary>Subnet calculator: what an address/size covers. Works as you type.</summary>
internal sealed class SubnetView : StackPanel
{
    private readonly TextBox _input = new() { Width = 260 };
    private readonly StackPanel _out = new() { Margin = new Thickness(0, 12, 0, 0) };

    public SubnetView()
    {
        if (Watch.Net is { } net) _input.Text = $"{net.Address}/{net.Prefix}";
        var box = Ui.HintBox(_input, "e.g. 192.168.1.10/24 or 10.0.0.5 255.255.0.0");
        box.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(box);
        Ui.AutomationName(_input, "Subnet to calculate");
        Children.Add(_out);
        _input.TextChanged += (_, _) => Show();
        Show();
    }

    private void Show()
    {
        _out.Children.Clear();
        var (info, error) = NetTools.Subnet(_input.Text);
        if (error is not null) { _out.Children.Add(new TextBlock { Text = error, FontSize = 12.5, Foreground = Ui.R("Warn"), TextWrapping = TextWrapping.Wrap }); return; }
        if (info is null) return;
        void Line(string label, string value, bool words = false)
        {
            var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(Ui.Muted(label, 13));
            var v = new TextBox { Text = value, Style = Ui.S("SelectableText"), FontSize = 13 };
            if (!words) v.FontFamily = Ui.Mono;
            Grid.SetColumn(v, 1);
            g.Children.Add(v);
            _out.Children.Add(g);
        }
        Line("Network", $"{info.Network}/{info.Prefix}");
        Line("Mask", $"{info.Mask}  (wildcard {info.Wildcard})");
        Line("Devices from", $"{info.First} to {info.Last}");
        Line("Broadcast", info.Prefix >= 31 ? "none (too small)" : info.Broadcast.ToString(), info.Prefix >= 31);
        Line("Room for", info.Hosts == 1 ? "1 address" : $"{info.Hosts:N0} devices", true);
        Line("Kind", info.Kind, true);
        if (Watch.Net is { } net)
        {
            var mine = Ip.ToUInt(net.Address) & Ip.Mask(info.Prefix);
            var same = mine == Ip.ToUInt(info.Network) && info.Prefix == net.Prefix;
            Line("This PC", same ? "is on this network" : (Ip.ToUInt(net.Address) & Ip.Mask(info.Prefix)) == Ip.ToUInt(info.Network) ? $"is inside it (its own network is {net.Cidr})" : $"isn't on it (it's on {net.Cidr})", true);
        }
    }
}
