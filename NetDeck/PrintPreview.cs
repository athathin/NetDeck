using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NetDeck.Services;

namespace NetDeck;

/// <summary>File › Print preview: the list as printed pages (black on white), paged, with Print.</summary>
internal static class PrintPreview
{
    public static void Open(Window owner, IReadOnlyList<Device> devices, string? gateway, string network)
    {
        var w = new Window
        {
            Title = "Print preview · " + network,
            Owner = owner,
            Width = 980,
            Height = 760,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.R("Bg"),
            Foreground = Ui.R("Text"),
            FontFamily = new FontFamily("Segoe UI"),
            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/icon.ico"))
        };
        App.DarkTitleBar(w);

        var doc = Document(devices, gateway, network);
        var reader = new FlowDocumentPageViewer { Document = doc, Background = Ui.Hex("#6B6E7C") };

        var print = new Button { Content = Ui.IconText("", "Print…", Brushes.White, 13), Style = Ui.S("AccentButton"), Padding = new Thickness(14, 7, 14, 7) };
        Ui.AutomationName(print, "Print");
        print.Click += (_, _) =>
        {
            var dialog = new PrintDialog();
            if (dialog.ShowDialog() != true) return;
            // a fresh copy sized to the printer's page (the one on screen is paged for the window)
            var copy = Document(devices, gateway, network);
            copy.PageWidth = dialog.PrintableAreaWidth;
            copy.PageHeight = dialog.PrintableAreaHeight;
            copy.ColumnWidth = double.PositiveInfinity;
            dialog.PrintDocument(((IDocumentPaginatorSource)copy).DocumentPaginator, "NetDeck · " + network);
        };
        var close = new Button { Content = "Close", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        close.Click += (_, _) => w.Close();
        var bar = new DockPanel { Margin = new Thickness(16, 10, 16, 10) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(print);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Children.Add(buttons);
        bar.Children.Add(Ui.Muted($"{devices.Count} devices, as the list shows them now (its filters and sort order).", 12.5, new Thickness(0, 8, 0, 0)));

        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(reader);
        w.Content = dock;
        w.ShowDialog();
    }

    /// <summary>The printed list: a title, when, and a table (offline rows grey). A4-ish landscape pages.</summary>
    private static FlowDocument Document(IReadOnlyList<Device> devices, string? gateway, string network)
    {
        var doc = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 10.5,
            Foreground = Brushes.Black,
            Background = Brushes.White,
            PagePadding = new Thickness(40),
            PageWidth = 1122,
            PageHeight = 794,
            ColumnWidth = double.PositiveInfinity
        };
        doc.Blocks.Add(new Paragraph(new Run(network)) { FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) });
        doc.Blocks.Add(new Paragraph(new Run($"{devices.Count} devices  ·  {DateTime.Now:f}  ·  NetDeck")) { Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 12) });

        string[] head = ["", "Name", "Address", "MAC", "Maker", "Kind", "Services", "Ping", "Last seen"];
        double[] widths = [22, 190, 105, 125, 190, 80, 120, 50, 110];
        var table = new Table { CellSpacing = 0, BorderBrush = Brushes.Silver, BorderThickness = new Thickness(0.5) };
        foreach (var width in widths) table.Columns.Add(new TableColumn { Width = new GridLength(width) });
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        TableRow Row(IEnumerable<string> cells, Brush fg, Brush? bg = null, bool bold = false)
        {
            var row = new TableRow { Background = bg ?? Brushes.Transparent };
            foreach (var c in cells)
                row.Cells.Add(new TableCell(new Paragraph(new Run(c)) { Margin = new Thickness(0) })
                {
                    Foreground = fg,
                    FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                    Padding = new Thickness(4, 3, 4, 3),
                    BorderBrush = Brushes.Silver,
                    BorderThickness = new Thickness(0, 0, 0, 0.5)
                });
            return row;
        }
        group.Rows.Add(Row(head, Brushes.Black, Brushes.Gainsboro, true));
        foreach (var d in devices)
            group.Rows.Add(Row(
            [
                d.Online ? "●" : "○", d.Display, d.Ip, d.Mac ?? "", d.Vendor ?? "", d.KindNow(gateway),
                string.Join(", ", d.Ports.Select(p => MainWindow.ServiceLabel(p) ?? p.ToString())),
                d.Online && d.Rtt is { } r ? r + " ms" : "", d.Online ? "now" : Text.Ago(d.LastSeen, DateTime.Now)
            ], d.Online ? Brushes.Black : Brushes.Gray));
        doc.Blocks.Add(table);
        return doc;
    }
}
