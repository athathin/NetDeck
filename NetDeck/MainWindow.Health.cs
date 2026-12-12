using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using NetDeck.Services;

namespace NetDeck;

/// <summary>
/// The Health page: is the Wi-Fi or the router the weak link? A verdict, the figures now (signal, link speed, router
/// answers, channel), charts over 6 h / 24 h / 7 days (one measure each), and the Wi-Fi networks around with channel advice.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly (string Label, TimeSpan Span)[] HealthRanges = [("6 hours", TimeSpan.FromHours(6)), ("24 hours", TimeSpan.FromHours(24)), ("7 days", TimeSpan.FromDays(7))];
    private int _healthRange = 1;

    private UIElement HealthPage()
    {
        var page = new StackPanel { MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Left };
        var net = Inventory.Current;
        var now = DateTime.Now;
        var (label, span) = HealthRanges[_healthRange];
        var samples = net is null ? [] : Health.Of(net.Id, now - span, now);
        var last = Health.Last is { } l && l.Net == net?.Id ? l : samples.LastOrDefault();
        var recent = samples.Where(s => s.At >= now.AddMinutes(-15)).ToList();
        if (recent.Count == 0 && last is not null) recent.Add(last);
        var wireless = Watch.Net?.Wireless ?? last?.Signal is not null;
        var crowd = last is { Channel: { } ch } ? Wifi.Crowd(Health.Neighbors, ch, Wifi.BandOf(last.FreqMHz, ch), net?.Ssid) : 0;

        page.Children.Add(Verdict(last, recent, wireless, crowd));
        page.Children.Add(Tiles(last, wireless, crowd));

        // the time range of the charts
        var ranges = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 12) };
        for (var i = 0; i < HealthRanges.Length; i++)
        {
            var index = i;
            var current = i == _healthRange;
            var b = new Button
            {
                Content = new TextBlock { Text = HealthRanges[i].Label, FontSize = 13, FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal },
                Padding = new Thickness(14, 6, 14, 6),
                Margin = new Thickness(0, 0, 6, 0),
                Background = current ? Ui.R("Card") : Brushes.Transparent,
                BorderBrush = current ? Ui.R("Accent") : Brushes.Transparent
            };
            Ui.AutomationName(b, "Show " + HealthRanges[i].Label);
            b.Click += (_, _) => { _healthRange = index; Redraw(); };
            ranges.Children.Add(b);
        }
        page.Children.Add(ranges);

        var from = now - span;
        if (wireless)
            page.Children.Add(Ui.Card("Wi-Fi signal, last " + label, "Windows' signal bars, 0 to 100%. Below 40% the connection gets slow and drops.",
                LineChart(samples.Select(s => (s.At, (double?)s.Signal)).ToList(), from, now, 100, v => $"{v:0}%", null, span)));
        var lost = samples.Where(s => s.Loss is > 0).Select(s => (s.At, $"{s.Loss}% of pings lost")).ToList();
        page.Children.Add(Ui.Card("Router answer time, last " + label, $"How long the router takes to answer a ping (the average of {Health.Pings}, each minute); red marks on top are lost pings. A few ms is normal at home.",
            LineChart(samples.Select(s => (s.At, (double?)s.Rtt)).ToList(), from, now, null, v => $"{v:0} ms", lost, span)));
        if (wireless)
            page.Children.Add(Ui.Card("Wi-Fi link speed, last " + label, "The speed the Wi-Fi card and the router agreed on (receiving). It drops with distance and interference; it's the most the Wi-Fi can carry, not the internet's speed.",
                LineChart(samples.Select(s => (s.At, s.RxMbps)).ToList(), from, now, null, v => $"{v:0} Mbps", null, span)));

        if (wireless && last?.Channel is not null) page.Children.Add(Neighbors(last, net?.Ssid, crowd));
        page.Children.Add(Ui.Muted("NetDeck checks the Wi-Fi and the router every minute while it watches. It doesn't test the internet itself (it never goes online): when these look fine but the internet is slow, the problem is past your router.", 12, new Thickness(2, 6, 0, 0)));

        var check = PlainButton("", "Check now", () =>
        {
            if (Watch.Net is { } n && Inventory.Current is { } info) _ = Health.Measure(n, info.Id);
        });
        return Page("Health", page, true, check);
    }

    /// <summary>The one-line answer: what, if anything, is wrong (status color + icon + words).</summary>
    private static Border Verdict(HealthSample? last, List<HealthSample> recent, bool wireless, int crowd)
    {
        static double? Avg(IEnumerable<double?> values) => values.OfType<double>().DefaultIfEmpty(double.NaN).Average() is var a && !double.IsNaN(a) ? a : null;
        var loss = Avg(recent.Select(s => (double?)s.Loss));
        var signal = Avg(recent.Select(s => (double?)s.Signal));
        var rtt = Avg(recent.Select(s => (double?)s.Rtt));
        (string Glyph, Brush Color, string Title, string Text) v =
            last is null ? ("", Ui.R("Muted"), "Measuring…", "The first figures come within a minute of NetDeck starting (and after each scan).")
            : loss >= 20 ? ("", Ui.R("Danger"), "The router isn't answering reliably", $"{loss:0}% of pings to it were lost in the last 15 minutes." + (wireless ? " Check the Wi-Fi signal below; if it's good, restart the router." : " Check the cable, or restart the router."))
            : last.Loss is null && last.Rtt is null && loss is null && last.Signal is null && !wireless ? ("", Ui.R("Muted"), "The router ignores pings", "It answers on the network but not to pings, so only its presence is checked.")
            : signal < 40 ? ("", Ui.R("Warn"), "Weak Wi-Fi signal", $"{signal:0}% ({Wifi.SignalWord((int)signal)}). Move closer to the router, keep walls and metal out of the way, or add a mesh point or extender.")
            : rtt > 40 ? ("", Ui.R("Warn"), "The router answers slowly", $"{rtt:0} ms on average in the last 15 minutes (a few ms is normal at home). Something may be using it heavily, or the Wi-Fi is busy.")
            : crowd >= 4 ? ("", Ui.R("Warn"), "Your Wi-Fi channel is crowded", $"{crowd} other networks share it; see below for a quieter one.")
            : ("", Ui.R("Good"), wireless ? "Wi-Fi and router look healthy" : "The router looks healthy",
                (signal is { } s ? $"Signal {s:0}%, " : "") + (rtt is { } r ? $"router answering in {r:0} ms" : "router present (it ignores pings)") + (loss is 0 ? " with no lost pings." : ".") +
                " If the internet is still slow, the problem is past your router.");
        if (wireless && Health.WifiProblem is { } problem) v = v with { Text = v.Text + "\n" + problem };
        var panel = new DockPanel();
        var icon = Ui.Glyph(v.Glyph, 22, v.Color);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 1, 14, 0);
        DockPanel.SetDock(icon, Dock.Left);
        panel.Children.Add(icon);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = v.Title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(Ui.Muted(v.Text, 13, new Thickness(0, 4, 0, 0)));
        panel.Children.Add(text);
        return new Border { Child = panel, Background = Ui.R("Panel"), BorderBrush = v.Color, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 14, 18, 14) };
    }

    /// <summary>The figures now: signal, link speed, router, channel.</summary>
    private static UniformGrid Tiles(HealthSample? s, bool wireless, int crowd)
    {
        var tiles = new List<(string, string, string)>();
        if (!wireless) tiles.Add(("Connection", "Cable", "no Wi-Fi on this connection"));
        else if (s?.Signal is { } signal) tiles.Add(("Wi-Fi signal", signal + "%", (s.Rssi is { } dbm ? dbm + " dBm  ·  " : "") + Wifi.SignalWord(signal)));
        else tiles.Add(("Wi-Fi signal", "—", Health.WifiProblem ?? "measuring…"));
        if (wireless) tiles.Add(("Link speed", s?.RxMbps is { } rx ? $"{rx:0} Mbps" : "—", s?.TxMbps is { } tx ? $"sending {tx:0} Mbps" + (s.Generation is { } g ? "  ·  " + g : "") : ""));
        tiles.Add(("Router", s?.Rtt is { } rtt ? rtt + " ms" : s?.Loss == 100 ? "No answer" : "—",
            s is null ? "measuring…" : s.Rtt is null ? (s.Loss == 100 ? "it didn't answer at all" : "it ignores pings") : $"{s.Loss}% lost" + (s.Jitter is { } j ? $"  ·  jitter {j} ms" : "")));
        if (wireless) tiles.Add(("Channel", s?.Channel is { } ch ? ch.ToString(System.Globalization.CultureInfo.CurrentCulture) : "—",
            s?.Channel is null ? "" : Wifi.BandOf(s.FreqMHz, s.Channel) + "  ·  " + (crowd == 0 ? "no other network on it" : crowd == 1 ? "1 other network on it" : $"{crowd} other networks on it")));
        return Ui.Tiles(new Thickness(0, 14, 0, 0), [.. tiles]);
    }

    /// <summary>The Wi-Fi networks this PC hears, and on 2.4 GHz which channel is quieter.</summary>
    private static Border Neighbors(HealthSample s, string? ownSsid, int crowd)
    {
        var band = Wifi.BandOf(s.FreqMHz, s.Channel);
        var all = Health.Neighbors.OrderByDescending(n => n.Rssi).ToList();
        var panel = new StackPanel();
        string advice;
        if (all.Count == 0) advice = "No other Wi-Fi networks heard: nobody to share the air with.";
        else if (band == "2.4 GHz")
        {
            var (quiet, quietCrowd) = Wifi.Quietest24(all, ownSsid);
            advice = quiet != s.Channel && quietCrowd + 1 < crowd
                ? $"Channel {quiet} is quieter ({quietCrowd} networks there against {crowd} on yours). Change it in the router's Wi-Fi settings, or use 5 GHz if your devices can."
                : "Your channel is as quiet as 2.4 GHz gets here (only channels 1, 6 and 11 don't overlap).";
        }
        else advice = band + " has many channels that don't overlap, so neighbors rarely get in the way" + (crowd > 0 ? $" ({crowd} on yours)." : ".");
        panel.Children.Add(Ui.Muted(advice, 12.5, new Thickness(0, 0, 0, all.Count > 0 ? 10 : 0)));

        foreach (var n in all.Take(14))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            var shares = n.Band == band && n.Ssid != ownSsid && (band == "2.4 GHz" ? Math.Abs(n.Channel - (s.Channel ?? 0)) < 5 : n.Channel == s.Channel);
            var name = new TextBlock { Text = n.Ssid.Length > 0 ? n.Ssid : "(hidden name)", FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = n.Ssid == ownSsid ? Ui.R("Muted") : Ui.R("Text") };
            if (n.Ssid == ownSsid) name.Text += "  (yours, another access point)";
            row.Children.Add(name);
            void Cell(string text, int col, Brush? brush = null)
            {
                var t = new TextBlock { Text = text, FontSize = 12.5, Foreground = brush ?? Ui.R("Muted") };
                Grid.SetColumn(t, col);
                row.Children.Add(t);
            }
            Cell(n.Band, 1);
            Cell("channel " + n.Channel, 2, shares ? Ui.R("Warn") : null);
            Cell($"{n.Quality}%  ·  {n.Rssi} dBm", 3);
            if (shares) row.ToolTip = "On (or overlapping) your channel";
            panel.Children.Add(row);
        }
        return Ui.Card("Wi-Fi networks around", "From Windows' own Wi-Fi scans (nothing is sent). Networks on your channel, in amber, share its airtime with you.", panel);
    }

    // ---------- the line chart ----------

    /// <summary>
    /// One measure over time: a 2 px line (broken where there's no data, e.g. the PC was off), three quiet grid lines with
    /// their values, times along the bottom, optional red marks along the top (events), and a crosshair with the exact value
    /// under the mouse.
    /// </summary>
    private static Grid LineChart(List<(DateTime At, double? V)> points, DateTime from, DateTime to, double? fixedMax, Func<double, string> format, List<(DateTime At, string Text)>? marks, TimeSpan span)
    {
        const double height = 150, axis = 46, bottom = 20;
        var host = new Grid { Height = height + bottom };
        var values = points.Where(p => p.V is not null).ToList();
        if (values.Count == 0)
        {
            host.Height = 60;
            host.Children.Add(Ui.Muted("No figures in this time yet.", 13, new Thickness(0, 8, 0, 0)));
            return host;
        }
        var top = fixedMax ?? Nice(values.Max(p => p.V!.Value) * 1.15);
        var canvas = new Canvas { Background = Brushes.Transparent, ClipToBounds = false };
        host.Children.Add(canvas);
        var drawn = new List<(double X, double Y, DateTime At, double V)>();
        var crossLine = new Line { Stroke = Ui.R("Muted"), StrokeThickness = 1, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        var crossDot = new Ellipse { Width = 9, Height = 9, Fill = Ui.R("AccentHover"), Stroke = Ui.R("Panel"), StrokeThickness = 2, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        var tipText = new TextBlock { FontSize = 12, Foreground = Ui.R("Text") };
        var tip = new Border { Child = tipText, Background = Ui.R("Card"), BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 4, 8, 5), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        string When(DateTime t) => span > TimeSpan.FromDays(1) ? t.ToString("ddd ", System.Globalization.CultureInfo.CurrentCulture) + Text.Time(t) : Text.Time(t);

        void Draw()
        {
            var width = canvas.ActualWidth - axis;
            if (width <= 20) return;
            canvas.Children.Clear();
            drawn.Clear();
            double X(DateTime t) => axis + (t - from).TotalSeconds / (to - from).TotalSeconds * width;
            double Y(double v) => height - 4 - (height - 12) * Math.Clamp(v / top, 0, 1);

            // grid: 0, half, top (recessive), values on the left in text ink
            foreach (var g in new[] { 0, top / 2, top })
            {
                canvas.Children.Add(new Line { X1 = axis, X2 = axis + width, Y1 = Y(g), Y2 = Y(g), Stroke = Ui.R("Line"), StrokeThickness = 1 });
                var t = new TextBlock { Text = format(g), FontSize = 11, Foreground = Ui.R("Muted"), Width = axis - 8, TextAlignment = TextAlignment.Right };
                Canvas.SetLeft(t, 0);
                Canvas.SetTop(t, Y(g) - 8);
                canvas.Children.Add(t);
            }
            // times along the bottom
            for (var i = 0; i <= 4; i++)
            {
                var at = from + (to - from) * (i / 4.0);
                var t = new TextBlock { Text = i == 4 ? "now" : When(at), FontSize = 11, Foreground = Ui.R("Muted") };
                t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(t, Math.Clamp(X(at) - t.DesiredSize.Width / 2, axis, axis + width - t.DesiredSize.Width));
                Canvas.SetTop(t, height + 3);
                canvas.Children.Add(t);
            }

            // the line, in runs without gaps, averaged per 2 px (7 days is 10 000 points)
            var gap = TimeSpan.FromMinutes(5);
            var run = new PointCollection();
            DateTime? previous = null;
            var bucket = new List<(DateTime At, double V)>();
            void FlushBucket()
            {
                if (bucket.Count == 0) return;
                var v = bucket.Average(b => b.V);
                var at = bucket[bucket.Count / 2].At;
                run.Add(new Point(X(at), Y(v)));
                drawn.Add((X(at), Y(v), at, v));
                bucket.Clear();
            }
            void FlushRun()
            {
                FlushBucket();
                if (run.Count == 1) canvas.Children.Add(Dot(run[0]));
                else if (run.Count > 1) canvas.Children.Add(new Polyline { Points = run, Stroke = Ui.R("AccentHover"), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round });
                run = new PointCollection();
            }
            foreach (var (at, v) in points)
            {
                if (v is not { } value || (previous is { } p && at - p > gap)) FlushRun();
                if (v is not { } val) { previous = null; continue; }
                if (bucket.Count > 0 && (int)(X(at) / 2) != (int)(X(bucket[0].At) / 2)) FlushBucket();
                bucket.Add((at, val));
                previous = at;
            }
            FlushRun();

            // events along the top (status color; the crosshair says what they were)
            foreach (var (at, _) in marks ?? [])
            {
                var r = new Rectangle { Width = 3, Height = 7, Fill = Ui.R("Danger"), RadiusX = 1, RadiusY = 1 };
                Canvas.SetLeft(r, X(at) - 1.5);
                Canvas.SetTop(r, 0);
                canvas.Children.Add(r);
            }
            canvas.Children.Add(crossLine);
            canvas.Children.Add(crossDot);
            canvas.Children.Add(tip);
        }

        static Ellipse Dot(Point p)
        {
            var e = new Ellipse { Width = 8, Height = 8, Fill = Ui.R("AccentHover") };
            Canvas.SetLeft(e, p.X - 4);
            Canvas.SetTop(e, p.Y - 4);
            return e;
        }

        canvas.SizeChanged += (_, _) => Draw();
        canvas.MouseMove += (_, e) =>
        {
            if (drawn.Count == 0) return;
            var x = e.GetPosition(canvas).X;
            var near = drawn.MinBy(d => Math.Abs(d.X - x));
            crossLine.X1 = crossLine.X2 = near.X;
            crossLine.Y1 = 0;
            crossLine.Y2 = height;
            Canvas.SetLeft(crossDot, near.X - 4.5);
            Canvas.SetTop(crossDot, near.Y - 4.5);
            var events = marks?.Where(m => Math.Abs((m.At - near.At).TotalMinutes) < Math.Max(1.5, span.TotalMinutes / 400)).Select(m => m.Text).FirstOrDefault();
            tipText.Text = When(near.At) + "   " + format(near.V) + (events is null ? "" : "\n" + events);
            tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // right of the crosshair, or left of it near the right edge
            var left = near.X + 10;
            if (left + tip.DesiredSize.Width > canvas.ActualWidth) left = near.X - 10 - tip.DesiredSize.Width;
            Canvas.SetLeft(tip, Math.Max(0, left));
            Canvas.SetTop(tip, Math.Clamp(near.Y - 34, 0, height - 30));
            crossLine.Visibility = crossDot.Visibility = tip.Visibility = Visibility.Visible;
        };
        canvas.MouseLeave += (_, _) => crossLine.Visibility = crossDot.Visibility = tip.Visibility = Visibility.Collapsed;
        return host;
    }

    /// <summary>A round top for a scale: 10, 20, 25, 50, 100, ...</summary>
    private static double Nice(double v)
    {
        foreach (var step in new double[] { 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000, 2500, 5000, 10000 })
            if (v <= step) return step;
        return Math.Ceiling(v / 10000) * 10000;
    }
}
