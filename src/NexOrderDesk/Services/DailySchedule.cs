using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.Services;

/// <summary>1.0 one order on the daily schedule. 1.0.1 it can be completed from the schedule (no notes, no ticks).</summary>
public sealed class ScheduleLine : ObservableObject
{
    private bool _completing;
    public ScheduleLine(ScheduleRow row) { Row = row; }
    public ScheduleRow Row { get; }
    /// <summary>Not on the last printed schedule.</summary>
    public bool IsNew { get; set; }
    public bool IsLate => Row.Delivery is { } d && d.Date < DateTime.Today;
    public bool IsToday => Row.Delivery is { } d && d.Date == DateTime.Today;
    public string DeliveryText => DailySchedule.Short(Row.Delivery);
    public string StageText => Row.ProductionStatus == "awaiting_final" ? "Final OK" : Workflow.ShortNameOf(Row.Stage);
    /// <summary>While "Complete" is being sent.</summary>
    public bool IsCompleting { get => _completing; set => Set(ref _completing, value); }
}

/// <summary>A column of the schedule: its key, heading, width share and how it reads a line.</summary>
public sealed record ScheduleColumn(string Key, string Header, double Share, Func<ScheduleLine, string> Read, TextAlignment Align = TextAlignment.Left);

/// <summary>
/// 1.0 the daily production schedule (Order progress → Daily schedule): every approved, unfinished order on paper, like the sheet
/// the Order Clerk used to make by hand. Completed orders drop off by themselves; what was left out, noted or moved today is kept
/// on this PC until tomorrow, and the last printed list is remembered so the new orders and the finished ones show.
/// </summary>
public static class DailySchedule
{
    public const double A4S = 793.7, A4L = 1122.5;

    public static readonly IReadOnlyList<ScheduleColumn> AllColumns = new[]
    {
        new ScheduleColumn("no", "No.", 0.55, l => l.Row.OrderNumber, TextAlignment.Center),
        new ScheduleColumn("description", "Description", 2.6, l => l.Row.Description),
        new ScheduleColumn("customer", "Customer", 1.45, l => l.Row.Customer),
        new ScheduleColumn("material", "Material type", 1.3, l => l.Row.Material.Length > 0 ? l.Row.Material : "non"),
        new ScheduleColumn("item", "Item", 0.85, l => l.Row.Item),
        new ScheduleColumn("type", "Order type", 0.95, l => l.Row.Methods, TextAlignment.Center),
        new ScheduleColumn("qty", "Qty", 0.5, l => l.Row.Qty > 0 ? l.Row.Qty.ToString() : "", TextAlignment.Center),
        new ScheduleColumn("ocd", "OCD", 0.68, l => Short(l.Row.Ocd), TextAlignment.Center),
        new ScheduleColumn("delivery", "Delivery date", 0.85, l => l.DeliveryText, TextAlignment.Center),
    };

    public static string Short(DateTime? d) => d is { } x ? x.ToString("d-MMM") : "";

    // ------------------------------------------------------------------ remembered on this PC
    public sealed class Memory
    {
        public string Day { get; set; } = "";
        public List<string> Order { get; set; } = new();
        public List<string> LastPrinted { get; set; } = new();
        /// <summary>Every order known when the schedule was printed (on it or left off): an order not in here is new.</summary>
        public List<string> Known { get; set; } = new();
        public Dictionary<string, string> LastPrintedNames { get; set; } = new();
        public DateTime? LastPrintedAt { get; set; }
        public ScheduleOptions Options { get; set; } = new();
    }

    private static string File => Path.Combine(AppInfo.DataDir, "daily-schedule.json");
    internal static string? TestFile { get; set; }

    public static Memory Load()
    {
        try
        {
            var f = TestFile ?? File;
            var m = System.IO.File.Exists(f) ? JsonSerializer.Deserialize<Memory>(System.IO.File.ReadAllText(f)) ?? new() : new Memory();
            var today = DateTime.Today.ToString("yyyy-MM-dd");
            if (m.Day != today) { m.Day = today; m.Order.Clear(); }      // today's order of rows only
            return m;
        }
        catch { return new Memory { Day = DateTime.Today.ToString("yyyy-MM-dd") }; }
    }

    public static void Save(Memory m)
    {
        try
        {
            var f = TestFile ?? File;
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            System.IO.File.WriteAllText(f, JsonSerializer.Serialize(m, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    // ------------------------------------------------------------------ pages
    public static (double W, double H) PageSize(ScheduleOptions o) => o.Landscape ? (A4L, A4S) : (A4S, A4L);

    /// <summary>
    /// The pages for these lines: 1.0.1 just the schedule table (the paper's columns) with a small date line, the text sized so
    /// the table fills the A4 page - bigger with few orders (up to 14 pt), smaller with many (down to 9 pt, then more pages).
    /// </summary>
    public static List<FrameworkElement> Build(IReadOnlyList<ScheduleLine> lines, ScheduleOptions o)
    {
        var shown = lines.ToList();
        var cols = AllColumns.ToList();
        var (w, h) = PageSize(o);
        const double margin = 26, titleH = 22, footH = 14, maxFs = 14, minFs = 9;
        double usable = h - margin * 2 - titleH - footH;
        // rows of one page at the biggest size that fits; rowH = 2.0 x the text size, the header 2.2 x
        double FsFor(int rows) => Math.Clamp(usable / (rows * 2.0 + 2.2), minFs, maxFs);
        double fs = FsFor(Math.Max(1, shown.Count));
        int perPage = Math.Max(1, (int)Math.Floor((usable - fs * 2.2) / (fs * 2.0)));
        int pages = Math.Max(1, (int)Math.Ceiling(shown.Count / (double)perPage));
        if (pages > 1) { perPage = (int)Math.Ceiling(shown.Count / (double)pages); fs = FsFor(perPage); }
        double rowH = Math.Round(fs * 2.0, 1), headH = Math.Round(fs * 2.2, 1);
        var list = new List<FrameworkElement>();
        for (int p = 0; p < pages; p++)
            list.Add(Page(shown.Skip(p * perPage).Take(perPage).ToList(), p + 1, pages, shown, cols, o, w, h, fs, rowH, headH, margin, titleH, footH));
        return list;
    }

    /// <summary>For the self-test: the text size the pages use.</summary>
    internal static double TextSize(int rows, bool landscape)
    {
        var page = Build(Enumerable.Range(0, rows).Select(i => new ScheduleLine(new ScheduleRow { Id = "t" + i, OrderNumber = i.ToString() })).ToList(), new ScheduleOptions { Landscape = landscape })[0];
        return FindCellSize(page);
    }
    private static double FindCellSize(DependencyObject d)
    {
        if (d is TextBlock { Tag: "cell" } t) return t.FontSize;
        foreach (var c in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>()) { var x = FindCellSize(c); if (x > 0) return x; }
        return 0;
    }

    private static readonly Brush Ink = Frozen(Color.FromRgb(0x14, 0x18, 0x20));
    private static readonly Brush Muted = Frozen(Color.FromRgb(0x5B, 0x63, 0x70));
    private static readonly Brush GridLine = Frozen(Color.FromRgb(0x2A, 0x2F, 0x38));
    private static readonly Brush HeadBg = Frozen(Color.FromRgb(0xEC, 0xEE, 0xF1));
    private static readonly Brush Stripe = Frozen(Color.FromRgb(0xF6, 0xF7, 0xF9));
    private static readonly Brush Late = Frozen(Color.FromRgb(0xC0, 0x1E, 0x1E));
    private static readonly Brush Today = Frozen(Color.FromRgb(0xB4, 0x53, 0x09));
    private static readonly Brush NewBg = Frozen(Color.FromRgb(0xFF, 0xF4, 0xD6));
    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private static FrameworkElement Page(List<ScheduleLine> rows, int page, int pages, List<ScheduleLine> all, List<ScheduleColumn> cols,
                                         ScheduleOptions o, double w, double h, double fs, double rowH, double headH, double margin, double titleH, double footH)
    {
        var root = new Grid { Width = w, Height = h, Background = Brushes.White, SnapsToDevicePixels = true, UseLayoutRounding = true };
        var body = new DockPanel { Margin = new Thickness(margin) };
        root.Children.Add(body);

        // one small line: the date (and the page when there are more)
        var head = new DockPanel { Height = titleH };
        DockPanel.SetDock(head, Dock.Top);
        int qty = all.Sum(l => l.Row.Qty);
        var right = Text(o.Date.ToString("dddd, d MMMM yyyy"), 10.5, FontWeights.Bold, Ink, TextAlignment.Right);
        DockPanel.SetDock(right, Dock.Right);
        head.Children.Add(right);
        head.Children.Add(Text($"{all.Count} orders  ·  {qty:N0} pcs", 9, FontWeights.Normal, Muted));
        body.Children.Add(head);
        var foot = new DockPanel { Height = footH };
        DockPanel.SetDock(foot, Dock.Bottom);
        if (pages > 1) foot.Children.Add(Text($"{page} / {pages}", 8, FontWeights.Normal, Muted, TextAlignment.Right));
        body.Children.Add(foot);

        // the table, with the No. column as a narrow first column like the paper sheet
        var table = new Grid { VerticalAlignment = VerticalAlignment.Top };
        foreach (var c in cols) table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Share, GridUnitType.Star) });
        table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(headH) });
        for (int c = 0; c < cols.Count; c++)
        {
            var cell = Cell(cols[c].Header, fs * 0.92, FontWeights.Bold, Ink, TextAlignment.Center, HeadBg, c == 0, true);
            Grid.SetColumn(cell, c);
            table.Children.Add(cell);
        }
        for (int r = 0; r < rows.Count; r++)
        {
            var line = rows[r];
            table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowH) });
            Brush? bg = line.IsNew ? NewBg : r % 2 == 1 ? Stripe : null;
            for (int c = 0; c < cols.Count; c++)
            {
                var col = cols[c];
                var fg = Ink; var weight = FontWeights.Normal;
                if (col.Key == "delivery" && line.IsLate) { fg = Late; weight = FontWeights.Bold; }
                else if (col.Key == "delivery" && line.IsToday) { fg = Today; weight = FontWeights.Bold; }
                else if (col.Key == "no") weight = FontWeights.SemiBold;
                var cell = Cell(col.Read(line), fs, weight, fg, col.Align, bg, c == 0, false);
                Grid.SetRow(cell, r + 1); Grid.SetColumn(cell, c);
                table.Children.Add(cell);
            }
        }
        // outer frame
        var frame = new Border { BorderBrush = GridLine, BorderThickness = new Thickness(1.2, 1.2, 1.2, 1.2), Child = table, VerticalAlignment = VerticalAlignment.Top };
        if (rows.Count == 0)
        {
            var empty = new StackPanel();
            empty.Children.Add(frame);
            empty.Children.Add(Text("No unfinished orders - everything is completed.", 12, FontWeights.SemiBold, Muted, TextAlignment.Center));
            body.Children.Add(empty);
        }
        else body.Children.Add(frame);
        return root;
    }

    private static Border Cell(string text, double fs, FontWeight weight, Brush fg, TextAlignment align, Brush? bg, bool first, bool header)
    {
        var tb = new TextBlock
        {
            Text = text, FontSize = fs, FontWeight = weight, Foreground = fg, TextAlignment = align, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 5, 0), FontFamily = new FontFamily("Segoe UI"), Tag = header ? null : "cell",
        };
        return new Border
        {
            Child = tb, Background = bg ?? Brushes.Transparent, BorderBrush = GridLine,
            BorderThickness = new Thickness(first ? 0 : 0.8, header ? 0 : 0.8, 0, 0), ClipToBounds = true,
        };
    }

    private static TextBlock Text(string t, double size, FontWeight w, Brush fg, TextAlignment a = TextAlignment.Left) =>
        new() { Text = t, FontSize = size, FontWeight = w, Foreground = fg, TextAlignment = a, FontFamily = new FontFamily("Segoe UI"), TextTrimming = TextTrimming.CharacterEllipsis };

    // ------------------------------------------------------------------ output
    public static BitmapSource Render(FrameworkElement page, double dpi)
    {
        double w = page.Width, h = page.Height;
        page.Measure(new Size(w, h)); page.Arrange(new Rect(0, 0, w, h)); page.UpdateLayout();
        double s = dpi / 96.0;
        var rtb = new RenderTargetBitmap((int)Math.Round(w * s), (int)Math.Round(h * s), dpi, dpi, PixelFormats.Pbgra32);
        rtb.Render(page);
        rtb.Freeze();
        return rtb;
    }

    public static void WritePdf(string path, IReadOnlyList<FrameworkElement> pages, double dpi = 220)
    {
        var specs = pages.Select(p =>
        {
            var spec = new PageSpec(p.Width, p.Height);
            spec.Items.Add(new Placement(Render(p, dpi), new Rect(0, 0, p.Width, p.Height)));
            return spec;
        }).ToList();
        SheetOutput.WritePdf(path, specs);
        MemoryTrim.AfterBigWork();
    }

    /// <summary>Orders on the last printed schedule that are not on today's list any more (completed, or taken off).</summary>
    public static List<string> FinishedSince(Memory m, IEnumerable<ScheduleRow> now)
    {
        var ids = now.Select(r => r.Id).ToHashSet();
        return m.LastPrinted.Where(id => !ids.Contains(id)).Select(id => m.LastPrintedNames.TryGetValue(id, out var n) ? n : id).ToList();
    }
}

/// <summary>1.0 how the schedule looks (kept on this PC).</summary>
public sealed class ScheduleOptions
{
    public DateTime Date { get; set; } = DateTime.Today;
    public bool Landscape { get; set; }
    /// <summary>delivery, number, customer, ocd, manual.</summary>
    public string Sort { get; set; } = "delivery";
}
