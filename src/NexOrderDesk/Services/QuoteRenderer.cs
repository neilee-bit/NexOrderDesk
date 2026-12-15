using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.5/v0.6 quotation pages (v0.6: letter layout - customer, date, Dear Sir, centred title, Description | Qty | Unit Price table,
/// Terms &amp; Conditions, Regards + signature, Account Details): the letterhead picture fills the A4 page and the quotation is written inside the letterhead's work
/// area (set by the Admin). Long quotations continue on more pages (the table header is repeated). The same pages are the
/// preview, the PDF (main) and the PNG pictures.
/// </summary>
public static partial class QuoteRenderer
{
    public const double A4W = 793.7, A4H = 1122.5;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    /// <summary>
    /// v0.7 each letterhead has its own look: PRO (Promotees) dark green with modern Bahnschrift headings and Segoe UI text;
    /// IRO dark blue with Segoe UI headings and a classic Cambria letter. Body text = Font, headings / table head = Sans.
    /// </summary>
    private sealed record Theme(string Key, Color Primary, Color LineC, Color ShadeC, Color CellC, Color TintC, FontFamily Body, FontFamily Head)
    {
        public Brush PrimaryB { get; } = Frozen(Primary);
        public Brush LineB { get; } = Frozen(LineC);
        public Brush ShadeB { get; } = Frozen(ShadeC);
        public Brush CellB { get; } = Frozen(CellC);
    }
    private static readonly Theme ProTheme = new("pro", Color.FromRgb(0x14, 0x53, 0x3A), Color.FromRgb(0x2E, 0x3D, 0x35), Color.FromRgb(0xE6, 0xF1, 0xEA),
        Color.FromRgb(0xF6, 0xFA, 0xF7), Color.FromRgb(0xD7, 0xEA, 0xDE), new FontFamily("Segoe UI"), new FontFamily("Bahnschrift, Segoe UI"));
    private static readonly Theme IroTheme = new("iro", Color.FromRgb(0x12, 0x2B, 0x5C), Color.FromRgb(0x26, 0x31, 0x45), Color.FromRgb(0xE7, 0xEC, 0xF5),
        Color.FromRgb(0xF6, 0xF8, 0xFC), Color.FromRgb(0xDC, 0xE4, 0xF2), new FontFamily("Cambria, Georgia, Times New Roman"), new FontFamily("Segoe UI"));
    [ThreadStatic] private static Theme? _theme;
    private static Theme T => _theme ?? ProTheme;
    private static FontFamily Font => T.Body;
    private static FontFamily Sans => T.Head;

    /// <summary>The look of a letterhead: by its key ("pro" / "iro"), else by which letterhead it is.</summary>
    private static void UseTheme(LetterheadDef lh, string? key)
    {
        key = (key ?? "").Trim().ToLowerInvariant();
        if (key.Length == 0) key = ReferenceEquals(lh, LetterheadStore.Settings.Iro) || lh.Name.Contains("iro", StringComparison.OrdinalIgnoreCase) ? "iro" : "pro";
        _theme = key == "iro" ? IroTheme : ProTheme;
    }
    /// <summary>For the self-test: the colour used for headings and table heads of a letterhead.</summary>
    internal static Color ThemeColor(string key) => key == "iro" ? IroTheme.Primary : ProTheme.Primary;

    public static string Money(decimal v) => v.ToString("#,##0.00", Inv);
    public static string Date(DateTime d) => d.ToString("dd MMM yyyy", CultureInfo.GetCultureInfo("en-GB"));

    public static decimal Subtotal(QuotationRow q) => q.Items.Sum(i => Math.Round(i.Qty * i.UnitPrice, 2));
    public static decimal Total(QuotationRow q) => Math.Max(0, Subtotal(q) - Math.Max(0, q.Discount));

    /// <summary>The pages of a quotation (each A4, in 1/96 inch).</summary>
    public static List<FrameworkElement> BuildPages(QuotationRow q, LetterheadDef lh, ImageSource? letterhead)
    {
        UseTheme(lh, q.Letterhead);

        // ---- blocks in reading order (v0.6 letter layout: customer, date, Dear Sir, centred title, table, terms, regards + account)
        var blocks = new List<(FrameworkElement El, bool IsRow)>();
        blocks.Add((Header(q), false));
        blocks.Add((TableHeader(), false));
        int n = 0;
        bool totals = q.ShowTotal || q.Discount > 0;
        // v0.7 the last row closes the table only when no totals box follows (a discount also shows the totals)
        foreach (var it in q.Items) blocks.Add((Row(it, ++n == q.Items.Count && !totals), true));
        if (q.Items.Count == 0) blocks.Add((RowBox(Text("No items yet.", 11, FontWeights.Normal, Brushes.Gray, new Thickness(12, 10, 0, 10)), true), true));
        if (totals) blocks.Add((Totals(q), true));
        if (q.Notes.Trim().Length > 0) blocks.Add((Terms(q.Notes), false));
        bool showPay = q.ShowPayment && lh.Payment.Trim().Length > 0;
        blocks.Add((Closing(q, showPay ? AccountBox(lh) : null), false));

        return Layout(blocks, TableHeader, q.QuoteNo, lh, letterhead);
    }

    /// <summary>Lays blocks out on letterhead pages (the table header is repeated on a new page; the footer on the last page).</summary>
    private static List<FrameworkElement> Layout(List<(FrameworkElement El, bool IsRow)> blocks, Func<FrameworkElement> tableHeader, string label, LetterheadDef lh, ImageSource? letterhead)
    {
        double areaX = lh.X * A4W, areaY = lh.Y * A4H, areaW = Math.Max(200, lh.W * A4W), areaH = Math.Max(200, lh.H * A4H);
        var bottom = new StackPanel();
        if (lh.Footer.Trim().Length > 0) bottom.Children.Add(Text(lh.Footer.Trim(), 8.5, FontWeights.Normal, Brushes.Gray, new Thickness(0, 6, 0, 0), TextAlignment.Center, Sans));
        double bottomH = bottom.Children.Count > 0 ? Measure(bottom, areaW) : 0;
        const double pageNoH = 14;

        // ---- pagination (the table header is repeated on a new page)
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
                if (isRow) { var th = tableHeader(); cur.Add(th); used += Measure(th, areaW); }
            }
            cur.Add(el); used += h;
        }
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
                area.Children.Add(new TextBlock { Text = $"{label}  ·  page {p + 1} of {pages.Count}", FontFamily = Sans, FontSize = 8, Foreground = Brushes.Gray,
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
        MemoryTrim.AfterBigWork();
        return files;
    }

    // ------------------------------------------------------------------ blocks
    private static Brush Navy => T.PrimaryB;
    private static readonly Brush Ink = Frozen(Color.FromRgb(0x14, 0x18, 0x20));
    private static Brush Line => T.LineB;
    private static Brush Shade => T.ShadeB;
    private static Brush Cell => T.CellB;

    /// <summary>Customer + address, date, quotation number (small), "Dear Sir,", the centred title with its underline, the intro.</summary>
    private static FrameworkElement Header(QuotationRow q)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        var top = new DockPanel();
        var no = Text("Ref: " + (q.QuoteNo.Length > 0 ? q.QuoteNo : "(new)"), 9, FontWeights.SemiBold, Brushes.Gray, new Thickness(12, 2, 0, 0), TextAlignment.Right, Sans);
        DockPanel.SetDock(no, Dock.Right);
        top.Children.Add(no);
        var who = new StackPanel();
        var name = q.Customer.Trim().Length > 0 ? q.Customer.Trim() : "-";
        var address = q.CustomerAddress.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        who.Children.Add(Text(name + (address.Length > 0 || name.EndsWith(',') ? "," : ""), 13.5, FontWeights.Bold, Ink, new Thickness(0)));
        for (int i = 0; i < address.Length; i++)
            who.Children.Add(Text(address[i].TrimEnd(',', '.') + (i < address.Length - 1 ? "," : "."), 12, FontWeights.Normal, Ink, new Thickness(0)));
        if (q.CustomerPhone.Trim().Length > 0) who.Children.Add(Text(q.CustomerPhone.Trim(), 11, FontWeights.Normal, Ink, new Thickness(0, 1, 0, 0)));
        top.Children.Add(who);
        sp.Children.Add(top);
        sp.Children.Add(Text(q.QuoteDate.ToString("dd/MM/yyyy", Inv), 12, FontWeights.Normal, Ink, new Thickness(0, 8, 0, 0)));
        if (q.Salutation.Trim().Length > 0) sp.Children.Add(Text(q.Salutation.Trim(), 12, FontWeights.Normal, Ink, new Thickness(0, 14, 0, 0)));
        if (q.Title.Trim().Length > 0)
        {
            var title = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            title.Children.Add(Text(q.Title.Trim(), 19, FontWeights.Bold, Navy, new Thickness(0), TextAlignment.Center, Sans));
            var rule = new Grid { Height = 4, Margin = new Thickness(0, 4, 0, 0) };
            rule.Children.Add(new Border { Height = 1.2, Background = Navy, VerticalAlignment = VerticalAlignment.Center });
            rule.Children.Add(new Border { Height = 3.2, Width = 70, Background = Navy, CornerRadius = new CornerRadius(1.6), HorizontalAlignment = HorizontalAlignment.Center });
            title.Children.Add(rule);
            sp.Children.Add(title);
        }
        var intro = q.Intro.Trim().Length > 0 ? q.Intro.Trim() : "";
        if (intro.Length > 0) sp.Children.Add(Text(intro, 12, FontWeights.Normal, Ink, new Thickness(0, 12, 0, 0)));
        return sp;
    }

    private const double QtyW = 92, PriceW = 134;

    private static Grid Columns()
    {
        var g = new Grid();
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(QtyW), new GridLength(PriceW) })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        return g;
    }

    private static FrameworkElement TableHeader()
    {
        var g = Columns();
        string[] heads = { "Description", "Qty", "Unit Price" };
        for (int i = 0; i < heads.Length; i++)
        {
            var b = new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(i > 0 ? 1 : 0, 0, 0, 0), Padding = new Thickness(6, 7, 6, 7),
                                 Child = Text(heads[i], 12.5, FontWeights.SemiBold, Brushes.White, new Thickness(0), TextAlignment.Center, Sans) };
            Grid.SetColumn(b, i); g.Children.Add(b);
        }
        return new Border { Background = Navy, BorderBrush = Navy, BorderThickness = new Thickness(1, 1, 1, 0), CornerRadius = new CornerRadius(6, 6, 0, 0), Margin = new Thickness(0, 4, 0, 0), Child = g };
    }

    private static Border RowBox(UIElement child, bool last) => new()
    {
        BorderBrush = Line, BorderThickness = new Thickness(1, 0, 1, 1), Background = Cell, Child = child,
        CornerRadius = last ? new CornerRadius(0, 0, 6, 6) : new CornerRadius(0),
    };

    /// <summary>One item: bold title on a shaded strip, ■ specification bullets; Qty; one unit price or one cell per price line.</summary>
    private static FrameworkElement Row(QuoteItemDto it, bool last)
    {
        var g = Columns();
        var desc = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        if (it.Description.Trim().Length > 0)
            desc.Children.Add(new Border { Background = Shade, Padding = new Thickness(10, 5, 8, 5), Margin = new Thickness(3, 3, 3, 4),
                                           Child = Text(it.Description.Trim(), 12.5, FontWeights.Bold, Ink, new Thickness(0)) });
        foreach (var spec in it.Specs.Where(x => x.Trim().Length > 0))
        {
            var line = new DockPanel { Margin = new Thickness(22, 1, 8, 1) };
            var bullet = new Border { Width = 5, Height = 5, Background = Ink, Margin = new Thickness(0, 7, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(bullet, Dock.Left);
            line.Children.Add(bullet);
            line.Children.Add(Text(spec.Trim(), 11.5, FontWeights.Normal, Ink, new Thickness(0)));
            desc.Children.Add(line);
        }
        Grid.SetColumn(desc, 0); g.Children.Add(desc);

        var qty = new Border { BorderBrush = Line, BorderThickness = new Thickness(1, 0, 0, 0),
                               Child = Text(it.Qty > 0 ? it.Qty.ToString(it.Qty == Math.Round(it.Qty) ? "#,##0" : "#,##0.##", Inv) : "", 14, FontWeights.Bold, Ink,
                                            new Thickness(4, 0, 4, 0), TextAlignment.Center) };
        ((TextBlock)qty.Child).VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(qty, 1); g.Children.Add(qty);

        var priceCol = new Border { BorderBrush = Line, BorderThickness = new Thickness(1, 0, 0, 0) };
        if (it.Prices.Count == 0)
        {
            var t = Text(it.UnitPrice > 0 ? "Rs." + Money(it.UnitPrice) : "", 14, FontWeights.Bold, Ink, new Thickness(4, 0, 4, 0), TextAlignment.Center);
            t.VerticalAlignment = VerticalAlignment.Center;
            priceCol.Child = t;
        }
        else
        {
            // one cell per price line, lined up at the bottom like the size bullets
            var cells = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 0) };
            foreach (var pr in it.Prices)
            {
                var cell = new StackPanel { Margin = new Thickness(4, 4, 4, 4) };
                if (pr.Label.Trim().Length > 0) cell.Children.Add(Text(pr.Label.Trim(), 8.5, FontWeights.SemiBold, Brushes.DimGray, new Thickness(0), TextAlignment.Center, Sans));
                cell.Children.Add(Text(Money0(pr.Price), 13, FontWeights.Bold, Ink, new Thickness(0), TextAlignment.Center));
                cells.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = cell });
            }
            var grid = new Grid();
            grid.Children.Add(cells);
            priceCol.Child = grid;
        }
        Grid.SetColumn(priceCol, 2); g.Children.Add(priceCol);
        return RowBox(g, last);
    }

    /// <summary>Optional total (and discount) under the table.</summary>
    private static FrameworkElement Totals(QuotationRow q)
    {
        var g = Columns();
        var sp = new StackPanel { Margin = new Thickness(0, 6, 10, 6) };
        if (q.Discount > 0)
        {
            sp.Children.Add(Text("Sub total   Rs." + Money(Subtotal(q)), 11, FontWeights.Normal, Ink, new Thickness(0), TextAlignment.Right));
            sp.Children.Add(Text("Discount   - Rs." + Money(q.Discount), 11, FontWeights.Normal, Ink, new Thickness(0, 1, 0, 0), TextAlignment.Right));
        }
        sp.Children.Add(Text("Total", 13, FontWeights.Bold, Ink, new Thickness(0, 2, 0, 0), TextAlignment.Right));
        Grid.SetColumnSpan(sp, 2); g.Children.Add(sp);
        var total = new Border { BorderBrush = Line, BorderThickness = new Thickness(1, 0, 0, 0),
                                 Child = Text("Rs." + Money(Total(q)), 13.5, FontWeights.ExtraBold, Ink, new Thickness(4, 0, 4, 6), TextAlignment.Center) };
        ((TextBlock)total.Child).VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(total, 2); g.Children.Add(total);
        // v0.7 joins the rows above (no second line on top), closes the table with its rounded corners
        return new Border { BorderBrush = Line, BorderThickness = new Thickness(1, 0, 1, 1), Background = Shade, CornerRadius = new CornerRadius(0, 0, 6, 6), Child = g };
    }

    /// <summary>"Terms &amp; Conditions" strip and ■ bullets (one line of the notes = one bullet).</summary>
    private static FrameworkElement Terms(string notes)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
        var head = new Border
        {
            CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 4, 8, 4), Margin = new Thickness(0, 0, 0, 6),
            Background = new LinearGradientBrush(T.TintC, Color.FromArgb(0x00, T.TintC.R, T.TintC.G, T.TintC.B), 0),
            Child = Text("Terms & Conditions", 13.5, FontWeights.SemiBold, Navy, new Thickness(0), TextAlignment.Left, Sans),
        };
        sp.Children.Add(head);
        foreach (var raw in notes.Replace("\r", "").Split('\n'))
        {
            var t = raw.Trim().TrimStart('-', '•', '*', '■', '▪').Trim();
            if (t.Length == 0) continue;
            var line = new DockPanel { Margin = new Thickness(12, 1, 0, 1) };
            var bullet = new Border { Width = 5, Height = 5, Background = Ink, Margin = new Thickness(0, 7, 14, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(bullet, Dock.Left);
            line.Children.Add(bullet);
            line.Children.Add(Text(t, 11.5, FontWeights.Normal, Ink, new Thickness(0)));
            sp.Children.Add(line);
        }
        return sp;
    }

    /// <summary>"Waiting for a favorable reply... Regards," + name (title) (phone) on the left, the account details box on the right.</summary>
    private static FrameworkElement Closing(QuotationRow q, FrameworkElement? account)
    {
        var g = new Grid { Margin = new Thickness(0, 22, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        var closing = (q.Closing.Trim().Length > 0 ? q.Closing : QuotationRow.DefaultClosing).Replace("\r", "").Trim();
        left.Children.Add(Text(closing, 12, FontWeights.Normal, Ink, new Thickness(0)));
        var name = q.SignName.Trim().Length > 0 ? q.SignName.Trim() : (q.CreatedByName.Length > 0 ? q.CreatedByName : AppSession.UserName);
        left.Children.Add(Text(name, 12.5, FontWeights.Bold, Ink, new Thickness(0, 34, 0, 0)));
        if (q.SignTitle.Trim().Length > 0) left.Children.Add(Text("(" + q.SignTitle.Trim().Trim('(', ')') + ")", 11.5, FontWeights.Normal, Ink, new Thickness(0, 1, 0, 0)));
        if (q.SignPhone.Trim().Length > 0) left.Children.Add(Text("(" + q.SignPhone.Trim().Trim('(', ')') + ")", 11.5, FontWeights.Normal, Ink, new Thickness(0, 1, 0, 0)));
        g.Children.Add(left);
        if (account != null) { Grid.SetColumn(account, 1); account.VerticalAlignment = VerticalAlignment.Top; account.Margin = new Thickness(16, 0, 0, 0); g.Children.Add(account); }
        return g;
    }

    /// <summary>
    /// v0.7 Account Details: a coloured title strip, then each "Key: value" line as a tidy two-column row (key small and muted,
    /// value strong; the account number largest), on a light panel with the letterhead colour as its frame.
    /// </summary>
    private static FrameworkElement AccountBox(LetterheadDef lh)
    {
        var rows = new Grid { Margin = new Thickness(14, 9, 14, 11) };
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int r = 0;
        foreach (var raw in lh.Payment.Replace("\r", "").Split('\n'))
        {
            var t = raw.Trim();
            if (t.Length == 0) continue;
            rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            int c = t.IndexOf(':');
            if (c > 0 && c < 24)
            {
                var key = t[..c].Trim();
                var val = t[(c + 1)..].Trim();
                bool number = key.Contains("no", StringComparison.OrdinalIgnoreCase) || key.Contains("number", StringComparison.OrdinalIgnoreCase);
                var k = Text(key, 10, FontWeights.Normal, Brushes.DimGray, new Thickness(0, 2, 14, 2), TextAlignment.Left, Sans);
                k.VerticalAlignment = VerticalAlignment.Center;
                var v = Text(val, number ? 13 : 11.5, number ? FontWeights.Bold : FontWeights.SemiBold, number ? Navy : Ink, new Thickness(0, 2, 0, 2), TextAlignment.Left, Sans);
                Grid.SetRow(k, r); Grid.SetRow(v, r); Grid.SetColumn(v, 1);
                rows.Children.Add(k); rows.Children.Add(v);
            }
            else
            {
                var line = Text(t, 11, FontWeights.Normal, Ink, new Thickness(0, 2, 0, 2), TextAlignment.Left, Sans);
                Grid.SetRow(line, r); Grid.SetColumnSpan(line, 2); rows.Children.Add(line);
            }
            r++;
        }
        var head = new DockPanel();
        head.Children.Add(new Border { Width = 3, Height = 14, Background = Brushes.White, Opacity = 0.85, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 8, 0) });
        head.Children.Add(Text("ACCOUNT DETAILS", 11, FontWeights.SemiBold, Brushes.White, new Thickness(0), TextAlignment.Left, Sans));
        var sp = new StackPanel();
        sp.Children.Add(new Border { Background = Navy, CornerRadius = new CornerRadius(7, 7, 0, 0), Padding = new Thickness(12, 6, 12, 6), Child = head });
        sp.Children.Add(rows);
        return new Border { BorderBrush = Navy, BorderThickness = new Thickness(1.2), CornerRadius = new CornerRadius(8), Background = Cell, MinWidth = 240, MaxWidth = 310, Child = sp };
    }

    private static string Money0(decimal v) => v == Math.Round(v) ? v.ToString("#,##0", Inv) : v.ToString("#,##0.00", Inv);
    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    // ------------------------------------------------------------------ helpers
    private static TextBlock Text(string s, double size, FontWeight weight, Brush fg, Thickness margin, TextAlignment align = TextAlignment.Left, FontFamily? family = null) => new()
    {
        Text = s, FontFamily = family ?? Font, FontSize = size, FontWeight = weight, Foreground = fg, Margin = margin, TextAlignment = align, TextWrapping = TextWrapping.Wrap,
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
