using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.5 quotation pages: the letterhead picture fills the A4 page and the quotation is written inside the letterhead's work
/// area (set by the Admin). Long quotations continue on more pages (the table header is repeated). The same pages are the
/// preview, the PDF (main) and the PNG pictures.
/// </summary>
public static class QuoteRenderer
{
    public const double A4W = 793.7, A4H = 1122.5;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly FontFamily Font = new("Segoe UI");

    public static string Money(decimal v) => v.ToString("#,##0.00", Inv);
    public static string Date(DateTime d) => d.ToString("dd MMM yyyy", CultureInfo.GetCultureInfo("en-GB"));

    public static decimal Subtotal(QuotationRow q) => q.Items.Sum(i => Math.Round(i.Qty * i.UnitPrice, 2));
    public static decimal Total(QuotationRow q) => Math.Max(0, Subtotal(q) - Math.Max(0, q.Discount));

    /// <summary>The pages of a quotation (each A4, in 1/96 inch).</summary>
    public static List<FrameworkElement> BuildPages(QuotationRow q, LetterheadDef lh, ImageSource? letterhead)
    {
        var accent = Brush(lh.Accent, Color.FromRgb(0xC6, 0x28, 0x28));
        double areaX = lh.X * A4W, areaY = lh.Y * A4H, areaW = Math.Max(200, lh.W * A4W), areaH = Math.Max(200, lh.H * A4H);

        // ---- blocks in reading order
        var blocks = new List<(FrameworkElement El, bool IsRow)>();
        blocks.Add((Header(q, accent), false));
        var tableHead = TableHeader(accent);
        blocks.Add((tableHead, false));
        int n = 0;
        foreach (var it in q.Items) blocks.Add((Row(++n, it, n % 2 == 0), true));
        if (q.Items.Count == 0) blocks.Add((Text("No items yet.", 10.5, FontWeights.Normal, Brushes.Gray, new Thickness(6, 8, 0, 8)), true));
        blocks.Add((Totals(q, accent), false));

        bool showPay = q.ShowPayment && lh.Payment.Trim().Length > 0;
        FrameworkElement? payBox = showPay ? PaymentBox(lh, accent) : null;
        if (payBox != null && lh.PaymentPlace == PaymentPlacement.AfterTotals) blocks.Add((payBox, false));
        if (q.Notes.Trim().Length > 0) blocks.Add((Notes(q.Notes, accent), false));
        blocks.Add((Signature(q), false));

        // bottom blocks (payment at the bottom, footer) are reserved on the last page
        var bottom = new StackPanel();
        if (payBox != null && lh.PaymentPlace != PaymentPlacement.AfterTotals)
        {
            payBox.Margin = new Thickness(0, 6, 0, 0);
            if (lh.PaymentPlace == PaymentPlacement.BottomLeft) { payBox.HorizontalAlignment = HorizontalAlignment.Left; payBox.Width = areaW * 0.55; }
            else if (lh.PaymentPlace == PaymentPlacement.BottomRight) { payBox.HorizontalAlignment = HorizontalAlignment.Right; payBox.Width = areaW * 0.55; }
            bottom.Children.Add(payBox);
        }
        if (lh.Footer.Trim().Length > 0) bottom.Children.Add(Text(lh.Footer.Trim(), 8.5, FontWeights.Normal, Brushes.Gray, new Thickness(0, 6, 0, 0), TextAlignment.Center));
        double bottomH = Measure(bottom, areaW);
        const double pageNoH = 14;

        // ---- pagination
        var pages = new List<List<FrameworkElement>>();
        var cur = new List<FrameworkElement>(); double used = 0;
        double Limit(bool last) => areaH - pageNoH - (last ? bottomH : 0);
        for (int i = 0; i < blocks.Count; i++)
        {
            var (el, isRow) = blocks[i];
            double h = Measure(el, areaW);
            bool lastBlock = i == blocks.Count - 1;
            if (cur.Count > 0 && used + h > Limit(lastBlock) + 0.5)
            {
                pages.Add(cur); cur = new(); used = 0;
                if (isRow) { var th = TableHeader(accent); cur.Add(th); used += Measure(th, areaW); }
            }
            cur.Add(el); used += h;
        }
        // the bottom blocks need room on the last page
        if (used > Limit(true) + 0.5 && cur.Count > 1) { var moved = cur[^1]; cur.RemoveAt(cur.Count - 1); pages.Add(cur); cur = new() { moved }; }
        pages.Add(cur);

        var result = new List<FrameworkElement>();
        for (int p = 0; p < pages.Count; p++)
        {
            var page = new Grid { Width = A4W, Height = A4H, Background = Brushes.White, SnapsToDevicePixels = true, UseLayoutRounding = true };
            TextOptions.SetTextFormattingMode(page, TextFormattingMode.Ideal);
            if (letterhead != null) page.Children.Add(new Image { Source = letterhead, Stretch = Stretch.Fill });
            var area = new Grid { Width = areaW, Height = areaH, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                                  Margin = new Thickness(areaX, areaY, 0, 0) };
            var content = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
            foreach (var el in pages[p]) { Detach(el); content.Children.Add(el); }
            area.Children.Add(content);
            if (p == pages.Count - 1 && bottom.Children.Count > 0)
            {
                Detach(bottom);
                bottom.VerticalAlignment = VerticalAlignment.Bottom; bottom.Margin = new Thickness(0, 0, 0, pageNoH);
                area.Children.Add(bottom);
            }
            if (pages.Count > 1)
                area.Children.Add(new TextBlock { Text = $"{q.QuoteNo}  ·  page {p + 1} of {pages.Count}", FontFamily = Font, FontSize = 8, Foreground = Brushes.Gray,
                                                  HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom });
            page.Children.Add(area);
            page.Measure(new Size(A4W, A4H)); page.Arrange(new Rect(0, 0, A4W, A4H)); page.UpdateLayout();
            result.Add(page);
        }
        return result;
    }

    // ------------------------------------------------------------------ output
    public static BitmapSource Render(FrameworkElement page, double dpi)
    {
        page.Measure(new Size(A4W, A4H)); page.Arrange(new Rect(0, 0, A4W, A4H)); page.UpdateLayout();
        double s = dpi / 96.0;
        var rtb = new RenderTargetBitmap((int)Math.Round(A4W * s), (int)Math.Round(A4H * s), dpi, dpi, PixelFormats.Pbgra32);
        rtb.Render(page);
        rtb.Freeze();
        return rtb;
    }

    public static void WritePdf(string path, IReadOnlyList<FrameworkElement> pages, double dpi = 250)
    {
        var specs = pages.Select(p =>
        {
            var spec = new PageSpec(A4W, A4H);
            spec.Items.Add(new Placement(Render(p, dpi), new Rect(0, 0, A4W, A4H)));
            return spec;
        }).ToList();
        SheetOutput.WritePdf(path, specs);
    }

    /// <summary>PNG pictures: one file, or "name-1.png", "name-2.png" ... for several pages. Returns the files.</summary>
    public static List<string> WritePng(string path, IReadOnlyList<FrameworkElement> pages, double dpi = 200)
    {
        var files = new List<string>();
        for (int i = 0; i < pages.Count; i++)
        {
            var file = pages.Count == 1 ? path : Path.Combine(Path.GetDirectoryName(path) ?? "", $"{Path.GetFileNameWithoutExtension(path)}-{i + 1}.png");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(Render(pages[i], dpi)));
            using var fs = File.Create(file);
            enc.Save(fs);
            files.Add(file);
        }
        return files;
    }

    // ------------------------------------------------------------------ blocks
    private static FrameworkElement Header(QuotationRow q, Brush accent)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel();
        left.Children.Add(Text("QUOTATION", 22, FontWeights.ExtraBold, accent, new Thickness(0, 0, 0, 8)));
        left.Children.Add(Text("TO", 8, FontWeights.Bold, Brushes.Gray, new Thickness(0, 0, 0, 1)));
        left.Children.Add(Text(q.Customer.Trim().Length > 0 ? q.Customer.Trim() : "-", 12.5, FontWeights.Bold, Brushes.Black, new Thickness(0)));
        foreach (var line in q.CustomerAddress.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            left.Children.Add(Text(line, 10, FontWeights.Normal, Brushes.Black, new Thickness(0)));
        if (q.CustomerPhone.Trim().Length > 0) left.Children.Add(Text("Tel: " + q.CustomerPhone.Trim(), 10, FontWeights.Normal, Brushes.Black, new Thickness(0, 1, 0, 0)));
        g.Children.Add(left);

        var right = new Grid { Margin = new Thickness(16, 4, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        right.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        right.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        void Pair(string k, string v, bool strong = false)
        {
            int r = right.RowDefinitions.Count;
            right.RowDefinitions.Add(new RowDefinition());
            var a = Text(k, 9, FontWeights.SemiBold, Brushes.Gray, new Thickness(0, 1, 12, 1)); Grid.SetRow(a, r);
            var b = Text(v, strong ? 11.5 : 10, strong ? FontWeights.Bold : FontWeights.SemiBold, Brushes.Black, new Thickness(0, 1, 0, 1), TextAlignment.Right);
            Grid.SetRow(b, r); Grid.SetColumn(b, 1);
            right.Children.Add(a); right.Children.Add(b);
        }
        Pair("Quotation No.", q.QuoteNo.Length > 0 ? q.QuoteNo : "(new)", true);
        Pair("Date", Date(q.QuoteDate));
        if (q.ValidDays > 0) Pair("Valid until", Date(q.QuoteDate.AddDays(q.ValidDays)));
        Grid.SetColumn(right, 1);
        g.Children.Add(right);

        var sp = new StackPanel();
        sp.Children.Add(g);
        if (q.Title.Trim().Length > 0)
            sp.Children.Add(new Border
            {
                BorderBrush = accent, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(8, 2, 0, 2), Margin = new Thickness(0, 0, 0, 10),
                Child = Text(q.Title.Trim(), 12, FontWeights.SemiBold, Brushes.Black, new Thickness(0)),
            });
        return sp;
    }

    private static Grid Columns()
    {
        var g = new Grid();
        foreach (var w in new[] { new GridLength(28), new GridLength(1, GridUnitType.Star), new GridLength(58), new GridLength(86), new GridLength(96) })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        return g;
    }

    private static FrameworkElement TableHeader(Brush accent)
    {
        var g = Columns();
        string[] heads = { "#", "Description", "Qty", "Unit price", "Amount (Rs)" };
        for (int i = 0; i < heads.Length; i++)
        {
            var t = Text(heads[i], 9, FontWeights.Bold, Brushes.White, new Thickness(6, 5, 6, 5), i >= 2 ? TextAlignment.Right : TextAlignment.Left);
            Grid.SetColumn(t, i); g.Children.Add(t);
        }
        return new Border { Background = accent, CornerRadius = new CornerRadius(3), Child = g };
    }

    private static FrameworkElement Row(int n, QuoteItemDto it, bool shade)
    {
        var g = Columns();
        var cells = new[]
        {
            Text(n.ToString(Inv), 10, FontWeights.Normal, Brushes.Gray, new Thickness(6, 5, 6, 5)),
            Text(it.Description, 10, FontWeights.Normal, Brushes.Black, new Thickness(6, 5, 6, 5)),
            Text(it.Qty.ToString(it.Qty == Math.Round(it.Qty) ? "#,##0" : "#,##0.##", Inv), 10, FontWeights.Normal, Brushes.Black, new Thickness(6, 5, 6, 5), TextAlignment.Right),
            Text(Money(it.UnitPrice), 10, FontWeights.Normal, Brushes.Black, new Thickness(6, 5, 6, 5), TextAlignment.Right),
            Text(Money(Math.Round(it.Qty * it.UnitPrice, 2)), 10, FontWeights.SemiBold, Brushes.Black, new Thickness(6, 5, 6, 5), TextAlignment.Right),
        };
        for (int i = 0; i < cells.Length; i++) { Grid.SetColumn(cells[i], i); g.Children.Add(cells[i]); }
        return new Border
        {
            Background = shade ? new SolidColorBrush(Color.FromRgb(0xF6, 0xF7, 0xF8)) : Brushes.Transparent,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xE6, 0xE8, 0xEB)), BorderThickness = new Thickness(0, 0, 0, 1), Child = g,
        };
    }

    private static FrameworkElement Totals(QuotationRow q, Brush accent)
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Width = 260, Margin = new Thickness(0, 8, 0, 6) };
        void Line(string k, string v, bool strong)
        {
            var d = new DockPanel { Margin = new Thickness(0, 1, 6, 1) };
            var val = Text(v, strong ? 13 : 10.5, strong ? FontWeights.ExtraBold : FontWeights.SemiBold, strong ? accent : Brushes.Black, new Thickness(0), TextAlignment.Right);
            DockPanel.SetDock(val, Dock.Right);
            d.Children.Add(val);
            d.Children.Add(Text(k, strong ? 11.5 : 10, strong ? FontWeights.Bold : FontWeights.Normal, Brushes.Black, new Thickness(0)));
            sp.Children.Add(d);
        }
        var sub = Subtotal(q);
        if (q.Discount > 0) { Line("Sub total", Money(sub), false); Line("Discount", "- " + Money(q.Discount), false); }
        sp.Children.Add(new Border { Height = 1.2, Background = accent, Margin = new Thickness(0, 3, 0, 3) });
        Line("Total (Rs)", Money(Total(q)), true);
        return sp;
    }

    private static FrameworkElement Notes(string notes, Brush accent)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
        sp.Children.Add(Text("TERMS & NOTES", 8.5, FontWeights.Bold, accent, new Thickness(0, 0, 0, 3)));
        sp.Children.Add(Text(notes.Trim().Replace("\r", ""), 9.5, FontWeights.Normal, Brushes.Black, new Thickness(0)));
        return sp;
    }

    private static FrameworkElement PaymentBox(LetterheadDef lh, Brush accent)
    {
        var sp = new StackPanel();
        sp.Children.Add(Text("PAYMENT DETAILS", 8.5, FontWeights.Bold, accent, new Thickness(0, 0, 0, 3)));
        sp.Children.Add(Text(lh.Payment.Trim().Replace("\r", ""), 9.5, FontWeights.Normal, Brushes.Black, new Thickness(0)));
        return new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xE0, 0xE4)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xFB)), Padding = new Thickness(9, 6, 9, 7), Margin = new Thickness(0, 8, 0, 4), Child = sp,
        };
    }

    private static FrameworkElement Signature(QuotationRow q)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 22, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Width = 200 };
        sp.Children.Add(new Border { Height = 1, Background = Brushes.Gray, Margin = new Thickness(0, 0, 0, 3) });
        sp.Children.Add(Text(q.CreatedByName.Length > 0 ? q.CreatedByName : AppSession.UserName, 10, FontWeights.SemiBold, Brushes.Black, new Thickness(0)));
        sp.Children.Add(Text("Prepared by", 8.5, FontWeights.Normal, Brushes.Gray, new Thickness(0)));
        return sp;
    }

    // ------------------------------------------------------------------ helpers
    private static TextBlock Text(string s, double size, FontWeight weight, Brush fg, Thickness margin, TextAlignment align = TextAlignment.Left) => new()
    {
        Text = s, FontFamily = Font, FontSize = size, FontWeight = weight, Foreground = fg, Margin = margin, TextAlignment = align, TextWrapping = TextWrapping.Wrap,
    };

    private static double Measure(FrameworkElement el, double width)
    {
        el.Measure(new Size(width, double.PositiveInfinity));
        return el.DesiredSize.Height;
    }

    private static void Detach(FrameworkElement el)
    {
        if (el.Parent is Panel p) p.Children.Remove(el);
    }

    private static Brush Brush(string hex, Color fallback)
    {
        try { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
        catch { return new SolidColorBrush(fallback); }
    }
}
