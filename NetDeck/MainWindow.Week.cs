using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using NetDeck.Services;

namespace NetDeck;

/// <summary>
/// The Week page: the last 7 days on this network. Figures, the busiest hours of the day (bars: devices online on
/// average), each device's share of time online (bars, a table with numbers), and the devices that were new.
/// </summary>
internal sealed partial class MainWindow
{
    private UIElement WeekPage()
    {
        var page = new StackPanel { MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Left };
        if (Inventory.Current is not { } net)
        {
            page.Children.Add(Ui.Muted("No network yet: the week fills in once NetDeck has scanned one.", 13));
            return Page("Week", page);
        }
        var now = DateTime.Now;
        var w = Summary.Of(net.Id, now);
        var gateway = net.Gateway;
        page.Children.Add(Ui.Muted($"{net.Name}, from {w.From.ToString("ddd d MMM, HH:mm", CultureInfo.CurrentCulture)} to now.", 13, new Thickness(0, 0, 0, 12)));

        // figures
        var known = w.Hours.OfType<double>().ToList();
        page.Children.Add(Ui.Tiles(new Thickness(0, 0, 0, 14),
            ("Devices seen", w.Seen.Count.ToString(CultureInfo.CurrentCulture), "online at least once"),
            ("New", w.New.Count.ToString(CultureInfo.CurrentCulture), w.New.Count == 0 ? "nothing new joined" : "first seen this week"),
            ("Online at once", known.Count > 0 ? known.Average().ToString("0.#", CultureInfo.CurrentCulture) : "—", "on average"),
            ("Busiest", w.Busiest is { } b ? $"{b:00}:00" : "—", w.Busiest is { } bh ? $"{w.Hours[bh]:0.#} devices online" : "not enough checks yet")));

        page.Children.Add(Ui.Card("Devices online by hour of the day", "Averaged over the week: how many devices are usually on at each hour. Hours with no bar had no checks (NetDeck or the PC was off).", HourBars(w.Hours)));

        // uptime per device
        var rows = new StackPanel();
        if (w.Uptimes.Count == 0) rows.Children.Add(Ui.Muted("No checks this week yet.", 13));
        foreach (var u in w.Uptimes.Take(40))
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            var icon = Ui.Glyph(u.Device.GlyphNow(gateway), 15, Ui.R("Muted"));
            row.Children.Add(icon);
            var name = new TextBlock { Text = u.Device.Display, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            // the bar: a quiet track, the share in the accent color, rounded at the data end
            var track = new Grid { Height = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            track.Children.Add(new Border { Background = Ui.R("Panel"), CornerRadius = new CornerRadius(4) });
            var fill = new Border { Background = Ui.R("AccentHover"), CornerRadius = new CornerRadius(0, 4, 4, 0), HorizontalAlignment = HorizontalAlignment.Left };
            track.SizeChanged += (_, e) => fill.Width = Math.Max(u.Share > 0 ? 3 : 0, e.NewSize.Width * u.Share);
            track.Children.Add(fill);
            Grid.SetColumn(track, 2);
            row.Children.Add(track);
            var pct = new TextBlock { Text = $"{u.Share * 100:0}%", FontSize = 13, FontFamily = Ui.Mono, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(pct, 3);
            row.Children.Add(pct);
            row.ToolTip = $"{u.Device.Display}: online at {u.Share * 100:0}% of {u.Checks:N0} checks this week";
            var id = u.Device.Id;
            row.MouseLeftButtonUp += (_, _) => Go("Devices", id);
            Ui.AutomationName(row, $"{u.Device.Display}: online {u.Share * 100:0}% of the week");
            rows.Children.Add(row);
        }
        page.Children.Add(Ui.Card("Time online, per device", "The share of the week's checks each device answered. Click one to open it.", rows));

        // new devices
        var fresh = new StackPanel();
        if (w.New.Count == 0) fresh.Children.Add(Ui.Muted("No device joined for the first time this week.", 13));
        foreach (var d in w.New.Take(30))
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var id = d.Id;
            var show = PlainButton("", "Show", () => Go("Devices", id));
            DockPanel.SetDock(show, Dock.Right);
            row.Children.Add(show);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = d.Display + (d.Known ? "" : "  (not marked as yours)"), FontSize = 13 });
            text.Children.Add(Ui.Muted($"first seen {d.FirstSeen.ToString("ddd d MMM, HH:mm", CultureInfo.CurrentCulture)}  ·  {d.Ip}" + (d.Vendor is { } v && v != Vendors.RandomMac ? "  ·  " + v : ""), 12));
            row.Children.Add(text);
            fresh.Children.Add(row);
        }
        page.Children.Add(Ui.Card("New this week", "Devices NetDeck saw for the first time in these 7 days.", fresh));
        return Page("Week", page);
    }

    /// <summary>24 bars (one per hour), a 0/half/top scale, hour labels every 3 hours, the busiest labeled, a tooltip on each.</summary>
    private static Grid HourBars(double?[] hours)
    {
        const double height = 140, axis = 34, bottom = 20;
        var host = new Grid { Height = height + bottom };
        if (hours.All(h => h is null))
        {
            host.Height = 40;
            host.Children.Add(Ui.Muted("No checks yet.", 13));
            return host;
        }
        var max = hours.Max() ?? 1;
        var top = max <= 2 ? 2 : max <= 5 ? 5 : max <= 10 ? 10 : Math.Ceiling(max / 10) * 10;
        var busiest = Array.IndexOf(hours, hours.Max());
        var canvas = new Canvas();
        host.Children.Add(canvas);
        canvas.SizeChanged += (_, _) =>
        {
            canvas.Children.Clear();
            var width = canvas.ActualWidth - axis;
            if (width < 100) return;
            double Y(double v) => height - (height - 14) * (v / top);
            foreach (var g in new[] { 0, top / 2, top })
            {
                canvas.Children.Add(new Line { X1 = axis, X2 = axis + width, Y1 = Y(g), Y2 = Y(g), Stroke = Ui.R("Line"), StrokeThickness = 1 });
                var t = new TextBlock { Text = g.ToString("0.#", CultureInfo.CurrentCulture), FontSize = 11, Foreground = Ui.R("Muted"), Width = axis - 8, TextAlignment = TextAlignment.Right };
                Canvas.SetTop(t, Y(g) - 8);
                canvas.Children.Add(t);
            }
            var slot = width / 24;
            var barWidth = Math.Max(4, slot - 4);   // a clear gap between bars
            for (var h = 0; h < 24; h++)
            {
                var x = axis + h * slot + (slot - barWidth) / 2;
                if (h % 3 == 0)
                {
                    var label = new TextBlock { Text = $"{h:00}", FontSize = 11, Foreground = Ui.R("Muted") };
                    Canvas.SetLeft(label, x + barWidth / 2 - 7);
                    Canvas.SetTop(label, height + 3);
                    canvas.Children.Add(label);
                }
                // the hover target is the whole column, bigger than the bar
                var hit = new Rectangle { Width = slot, Height = height, Fill = Brushes.Transparent };
                Canvas.SetLeft(hit, axis + h * slot);
                hit.ToolTip = hours[h] is { } v0 ? $"{h:00}:00–{(h + 1) % 24:00}:00: {v0:0.#} device{(Math.Abs(v0 - 1) < 0.05 ? "" : "s")} online on average" : $"{h:00}:00: no checks at this hour";
                canvas.Children.Add(hit);
                if (hours[h] is not { } v || v <= 0) continue;
                var barHeight = Math.Max(2, height - Y(v));
                var bar = new Border { Width = barWidth, Height = barHeight, Background = Ui.R("AccentHover"), CornerRadius = new CornerRadius(Math.Min(4, barWidth / 2), Math.Min(4, barWidth / 2), 0, 0), IsHitTestVisible = false };
                Canvas.SetLeft(bar, x);
                Canvas.SetTop(bar, height - barHeight);
                canvas.Children.Add(bar);
                if (h == busiest)
                {
                    var value = new TextBlock { Text = v.ToString("0.#", CultureInfo.CurrentCulture), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ui.R("Text"), IsHitTestVisible = false };
                    value.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    Canvas.SetLeft(value, x + barWidth / 2 - value.DesiredSize.Width / 2);
                    Canvas.SetTop(value, height - barHeight - 16);
                    canvas.Children.Add(value);
                }
            }
        };
        return host;
    }
}
