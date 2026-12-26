using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>1.0.1 a calendar note (power cut, company holiday, maintenance, staff leave, delivery, production, other).</summary>
public sealed class CalendarNote
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Date { get; set; } = "";
    public string Title { get; set; } = "";
    public string Type { get; set; } = "power";
    public string Details { get; set; } = "";
    public DateTime Day => DateTime.TryParseExact(Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.MinValue;
}

/// <summary>1.0.1 the calendar notes, kept on this PC.</summary>
public static class CalendarNotes
{
    internal static string? TestFile { get; set; }
    private static string File => TestFile ?? Path.Combine(AppInfo.DataDir, "calendar-notes.json");
    public static List<CalendarNote> Load()
    {
        try { return System.IO.File.Exists(File) ? JsonSerializer.Deserialize<List<CalendarNote>>(System.IO.File.ReadAllText(File)) ?? new() : new(); }
        catch { return new(); }
    }
    public static void Save(List<CalendarNote> notes)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(File)!); System.IO.File.WriteAllText(File, JsonSerializer.Serialize(notes)); } catch { }
    }

    public static readonly (string Key, string Name)[] Types =
    {
        ("power", "Power cut"), ("company", "Company holiday"), ("maintenance", "Maintenance"), ("leave", "Staff leave"),
        ("delivery", "Delivery / deadline"), ("production", "Production note"), ("other", "Other"),
    };
    public static string TypeName(string key) => Types.FirstOrDefault(t => t.Key == key).Name ?? "Other";
    public static string TypeColor(string key) => key switch
    {
        "power" => "ShellRed", "company" => "ShellHoliday", "maintenance" => "ShellAmber", "leave" => "ShellPurple", "delivery" => "ShellGreen",
        "production" => "ShellTeal", _ => "ShellBlue",
    };
    public static string TypeIcon(string key) => key switch
    {
        "power" => "\uE945", "company" => "\uE80F", "maintenance" => "\uE90F", "leave" => "\uE77B", "delivery" => "\uE7C0", "production" => "\uE7BE", _ => "\uE70B",
    };
}

/// <summary>
/// 1.0.2 the calendar, opened from the calendar icon inside the Home area (no separate window).
/// MONTH (default): the month in full size, Monday to Sunday, every day with its deliveries, workload, holiday and notes.
/// YEAR: all twelve months; a click on a month opens it. Sri Lanka's holidays are listed along the bottom.
/// Right-click a day to add a note (power cut, company holiday, maintenance, staff leave ...). Close or Esc returns to Home.
/// </summary>
public sealed class CalendarPage : Grid
{
    // ------------------------------------------------------------------ Sri Lanka holidays (official calendars 2026 and 2027)
    internal static readonly Dictionary<string, string> Holidays = new()
    {
        ["2026-01-03"] = "Duruthu Full Moon Poya Day", ["2026-01-15"] = "Tamil Thai Pongal Day", ["2026-02-01"] = "Navam Full Moon Poya Day",
        ["2026-02-04"] = "National Day", ["2026-02-15"] = "Mahasivarathri Day", ["2026-03-02"] = "Madin Full Moon Poya Day", ["2026-03-21"] = "Eid al-Fitr",
        ["2026-04-01"] = "Bak Full Moon Poya Day", ["2026-04-03"] = "Good Friday", ["2026-04-13"] = "Sinhala and Tamil New Year's Eve",
        ["2026-04-14"] = "Sinhala and Tamil New Year's Day", ["2026-05-01"] = "May Day · Vesak Full Moon Poya Day", ["2026-05-02"] = "Day after Vesak Full Moon Poya Day",
        ["2026-05-28"] = "Eid al-Adha", ["2026-05-30"] = "Adhi Poson Full Moon Poya Day", ["2026-06-29"] = "Poson Full Moon Poya Day",
        ["2026-07-29"] = "Esala Full Moon Poya Day", ["2026-08-26"] = "Milad-Un-Nabi", ["2026-08-27"] = "Nikini Full Moon Poya Day",
        ["2026-09-26"] = "Binara Full Moon Poya Day", ["2026-10-25"] = "Vap Full Moon Poya Day", ["2026-11-08"] = "Deepavali",
        ["2026-11-24"] = "Il Full Moon Poya Day", ["2026-12-23"] = "Unduvap Full Moon Poya Day", ["2026-12-25"] = "Christmas Day",

        ["2027-01-15"] = "Tamil Thai Pongal Day", ["2027-01-22"] = "Duruthu Full Moon Poya Day",
        ["2027-02-04"] = "National Day", ["2027-02-08"] = "Ramadan Start", ["2027-02-14"] = "Valentine's Day", ["2027-02-20"] = "Navam Full Moon Poya Day",
        ["2027-03-06"] = "Mahasivarathri Day", ["2027-03-10"] = "Eid al-Fitr", ["2027-03-22"] = "Madin Full Moon Poya Day", ["2027-03-26"] = "Good Friday", ["2027-03-28"] = "Easter Sunday",
        ["2027-04-13"] = "Sinhala and Tamil New Year's Eve", ["2027-04-14"] = "Sinhala and Tamil New Year's Day", ["2027-04-20"] = "Bak Full Moon Poya Day",
        ["2027-05-01"] = "May Day", ["2027-05-09"] = "Mother's Day", ["2027-05-17"] = "Eid al-Adha", ["2027-05-19"] = "Vesak Full Moon Poya Day",
        ["2027-06-06"] = "Muharram", ["2027-06-18"] = "Poson Full Moon Poya Day", ["2027-06-20"] = "Father's Day",
        ["2027-07-18"] = "Esala Full Moon Poya Day", ["2027-08-15"] = "Milad-Un-Nabi", ["2027-08-16"] = "Nikini Full Moon Poya Day",
        ["2027-09-15"] = "Binara Full Moon Poya Day", ["2027-10-15"] = "Vap Full Moon Poya Day", ["2027-10-28"] = "Deepavali",
        ["2027-11-13"] = "Il Full Moon Poya Day", ["2027-12-13"] = "Unduvap Full Moon Poya Day", ["2027-12-24"] = "Christmas Eve", ["2027-12-25"] = "Christmas Day",
    };
    private static readonly HashSet<string> Observances = new(StringComparer.OrdinalIgnoreCase)
    { "Valentine's Day", "Mother's Day", "Father's Day", "Ramadan Start", "Christmas Eve", "Easter Sunday" };

    internal static string? HolidayOn(DateTime d) => Holidays.TryGetValue(DayKey(d), out var h) ? h : null;
    /// <summary>Poya · Public holiday · Observance.</summary>
    internal static string HolidayKind(string name) => name.Contains("Poya", StringComparison.OrdinalIgnoreCase) ? "Poya day" : Observances.Contains(name) ? "Observance" : "Public holiday";
    private static string KindColor(string kind) => kind == "Poya day" ? "ShellHoliday" : kind == "Observance" ? "ShellBlue" : "ShellGreen";
    internal static string DayKey(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static readonly string[] WeekHeads = { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" };

    // ------------------------------------------------------------------ state
    private readonly CalendarViewModel? _vm;
    private bool _yearMode;
    private DateTime _month;
    private DateTime? _selected;
    private readonly List<CalendarNote> _notes;
    private readonly Grid _body = new();
    private readonly StackPanel _side = new();
    private readonly WrapPanel _holidayStrip = new();
    private readonly TextBlock _title = new(), _holidayHead = new();
    private readonly RadioButton _monthSeg = new(), _yearSeg = new();
    private readonly Grid _modalLayer = new() { Visibility = Visibility.Collapsed };
    private Action? _close;

    /// <summary>For the self-test.</summary>
    internal bool IsYearMode => _yearMode;
    internal DateTime Month => _month;
    internal int DayCells { get; private set; }
    internal DateTime? Selected => _selected;
    internal IReadOnlyList<CalendarNote> Notes => _notes;
    internal int HolidayChips => _holidayStrip.Children.Count;

    public CalendarPage(CalendarViewModel? vm, DateTime? month = null)
    {
        _vm = vm;
        var m = month ?? DateTime.Today;
        _month = new DateTime(m.Year, m.Month, 1);
        _notes = CalendarNotes.Load();
        SetResourceReference(BackgroundProperty, "ShellBg");
        Focusable = true;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (_modalLayer.Visibility == Visibility.Visible) CloseModal(); else _close?.Invoke();
            e.Handled = true;
        };
        Build();
        Refresh();
    }

    // ------------------------------------------------------------------ open / close inside a host (the Home area)
    /// <summary>Opens the calendar over the host's content (the Home area); Close or Esc removes it again.</summary>
    public static CalendarPage Show(Grid host, CalendarViewModel? vm, DateTime? month = null)
    {
        foreach (var old in host.Children.OfType<CalendarPage>().ToList()) host.Children.Remove(old);
        var v = new CalendarPage(vm, month);
        Grid.SetRowSpan(v, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(v, Math.Max(1, host.ColumnDefinitions.Count));
        Panel.SetZIndex(v, 800);
        v._close = () =>
        {
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(Motion.Off ? 1 : 120)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
            fade.Completed += (_, _) => host.Children.Remove(v);
            v.BeginAnimation(OpacityProperty, fade);
        };
        host.Children.Add(v);
        if (!Motion.Off)
        {
            v.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
            var t = new TranslateTransform(0, 8); v.RenderTransform = t;
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        v.Dispatcher.BeginInvoke(() => v.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        return v;
    }

    internal void Close() => _close?.Invoke();

    // ------------------------------------------------------------------ small builders
    private static TextBlock T(string text, double size, string brush = "ShellText", FontWeight? weight = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private static TextBlock Icon(string glyph, double size, string brush)
    {
        var t = new TextBlock { Text = glyph, FontFamily = Ui.IconFont, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private static Border Card(UIElement child, double pad = 14)
    {
        var b = new Border { CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1), Padding = new Thickness(pad), Child = child };
        b.SetResourceReference(Border.BackgroundProperty, "ShellCard");
        b.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        return b;
    }

    private static Button Btn(string text, string? icon, string style, Action click, string? tip = null)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(6, 0, 0, 0), ToolTip = tip };
        b.SetResourceReference(StyleProperty, style);
        if (icon != null) Ui.SetIcon(b, icon);
        b.Click += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, tip ?? text);
        return b;
    }

    private static Button IconBtn(string glyph, Action click, string tip)
    {
        var b = new Button { Content = glyph, FontFamily = Ui.IconFont, FontSize = 12, Width = 32, Height = 30, ToolTip = tip, Margin = new Thickness(2, 0, 2, 0) };
        b.SetResourceReference(StyleProperty, "TopIconButton");
        b.Click += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        return b;
    }

    // ------------------------------------------------------------------ layout
    private void Build()
    {
        var page = new Grid { Margin = new Thickness(2, 10, 2, 4) };
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Children.Add(page);
        Children.Add(_modalLayer);

        // header: title · Month | Year · ‹ › Today · Add note · Print · Close
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 14), LastChildFill = true };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(actions, Dock.Right);
        actions.Children.Add(Btn("Add note", "\uE710", "BrandButton", () => OpenModal(_selected ?? DefaultDay(), null), "Add a calendar note"));
        actions.Children.Add(Btn("Print", "\uE749", "ShellButton", Print, "Print"));
        var close = Btn("Close", "\uE711", "ShellButton", () => _close?.Invoke(), "Close (Esc)");
        close.Name = "CloseButton";
        actions.Children.Add(close);
        top.Children.Add(actions);

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var mark = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 12, 0) };
        mark.SetResourceReference(Border.BackgroundProperty, "BrandTint"); mark.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        var mi = Icon("\uE787", 16, "BrandText"); mi.HorizontalAlignment = HorizontalAlignment.Center; mark.Child = mi;
        left.Children.Add(mark);
        _title.FontSize = 22; _title.FontWeight = FontWeights.SemiBold; _title.VerticalAlignment = VerticalAlignment.Center; _title.MinWidth = 210;
        _title.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        left.Children.Add(IconBtn("\uE76B", () => Step(-1), "Previous"));
        left.Children.Add(_title);
        left.Children.Add(IconBtn("\uE76C", () => Step(1), "Next"));
        var today = Btn("Today", null, "ShellButton", GoToday, "Go to today"); today.Margin = new Thickness(8, 0, 14, 0);
        left.Children.Add(today);
        // Month | Year (month is the default)
        var seg = new Border { Padding = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        seg.SetResourceReference(StyleProperty, "SegGroup");
        var segs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (rb, text, year) in new[] { (_monthSeg, "Month", false), (_yearSeg, "Year", true) })
        {
            rb.Content = text; rb.GroupName = "CalMode" + GetHashCode(); rb.MinWidth = 64;
            rb.SetResourceReference(StyleProperty, "SegButton");
            rb.Checked += (_, _) => SetMode(year);
            segs.Children.Add(rb);
        }
        _monthSeg.IsChecked = true;
        seg.Child = segs;
        left.Children.Add(seg);
        top.Children.Add(left);
        page.Children.Add(top);

        // body: the calendar on the left, the selected day on the right
        var mid = new Grid();
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        Grid.SetRow(mid, 1);
        mid.Children.Add(_body);
        var sideScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _side, Focusable = false };
        var sideCard = Card(sideScroll, 16);
        Grid.SetColumn(sideCard, 2);
        mid.Children.Add(sideCard);
        page.Children.Add(mid);

        // bottom: the holidays of the month / year
        var foot = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        Grid.SetRow(foot, 2);
        var fh = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 8) };
        fh.Children.Add(Icon("\uE787", 13, "ShellHoliday"));
        _holidayHead.FontSize = 12.5; _holidayHead.FontWeight = FontWeights.SemiBold; _holidayHead.Margin = new Thickness(8, 0, 0, 0);
        _holidayHead.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        fh.Children.Add(_holidayHead);
        foot.Children.Add(fh);
        foot.Children.Add(new ScrollViewer { Content = _holidayStrip, MaxHeight = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        page.Children.Add(foot);
    }

    // ------------------------------------------------------------------ navigation
    internal void SetMode(bool year)
    {
        if (_yearMode == year && _body.Children.Count > 0) return;
        _yearMode = year;
        if (year) _yearSeg.IsChecked = true; else _monthSeg.IsChecked = true;
        Refresh();
    }

    internal void Step(int by)
    {
        _month = _yearMode ? _month.AddYears(by) : _month.AddMonths(by);
        Refresh();
    }

    private void GoToday() { _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); _selected = DateTime.Today; Refresh(); }

    internal void ShowMonth(DateTime month) { _month = new DateTime(month.Year, month.Month, 1); SetMode(false); Refresh(); }

    internal void Select(DateTime day)
    {
        _selected = day.Date;
        if (!_yearMode && (day.Year != _month.Year || day.Month != _month.Month)) _month = new DateTime(day.Year, day.Month, 1);
        Refresh();
    }

    private DateTime DefaultDay() => !_yearMode && _month.Year == DateTime.Today.Year && _month.Month == DateTime.Today.Month ? DateTime.Today : _month;

    internal void Refresh()
    {
        _title.Text = _yearMode ? _month.Year.ToString() : _month.ToString("MMMM yyyy");
        _body.Children.Clear();
        _body.Children.Add(_yearMode ? BuildYear() : BuildMonth());
        RenderSide();
        RenderHolidays();
    }

    private List<CalendarNote> NotesOn(DateTime d) => _notes.Where(n => n.Date == DayKey(d)).ToList();
    private List<ProgressItem> OrdersOn(DateTime d) { try { return _vm?.OrdersOn(d) ?? new(); } catch { return new(); } }

    // ------------------------------------------------------------------ month: the whole month in full size
    private FrameworkElement BuildMonth()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var heads = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 6) };
        foreach (var h in WeekHeads)
        {
            var b = new Border { Margin = new Thickness(3, 0, 3, 0), Height = 26, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
            b.SetResourceReference(Border.BackgroundProperty, "ShellCard"); b.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
            var t = T(h, 11, h == "SUN" ? "ShellRed" : "ShellMuted", FontWeights.Bold); t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t; heads.Children.Add(b);
        }
        root.Children.Add(heads);

        int offset = ((int)_month.DayOfWeek + 6) % 7;                       // Monday first
        var start = _month.AddDays(-offset);
        int days = DateTime.DaysInMonth(_month.Year, _month.Month);
        int rows = (offset + days + 6) / 7;
        var grid = new UniformGrid { Columns = 7, Rows = rows };
        Grid.SetRow(grid, 1);
        DayCells = 0;
        for (int i = 0; i < rows * 7; i++)
        {
            var d = start.AddDays(i);
            grid.Children.Add(MonthCell(d, d.Month == _month.Month));
            if (d.Month == _month.Month) DayCells++;
        }
        root.Children.Add(grid);
        return root;
    }

    private FrameworkElement MonthCell(DateTime d, bool inMonth)
    {
        var holiday = HolidayOn(d);
        var notes = NotesOn(d);
        var orders = inMonth ? OrdersOn(d) : new List<ProgressItem>();
        var cell = inMonth && _vm != null ? SafeCell(d) : null;
        bool today = d == DateTime.Today, sel = _selected == d;

        var b = new Border { Margin = new Thickness(3), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(today || sel ? 2 : 1), Padding = new Thickness(8, 6, 8, 6), Cursor = Cursors.Hand, ClipToBounds = true };
        b.SetResourceReference(Border.BackgroundProperty, holiday != null ? "ShellHolidayTint" : "ShellCard");
        b.SetResourceReference(Border.BorderBrushProperty, sel ? "ShellBlue" : today ? "Brand" : "ShellLine");
        if (!inMonth) b.Opacity = 0.38;
        var st = new StackPanel();
        // number (yellow on holidays, red on Sundays) and the workload badge
        var head = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 3) };
        var num = T(d.Day.ToString(), 16, holiday != null ? "ShellHoliday" : d.DayOfWeek == DayOfWeek.Sunday ? "ShellRed" : "ShellText", today ? FontWeights.Bold : FontWeights.SemiBold);
        head.Children.Add(num);
        if (cell is { HasCount: true })
        {
            var badge = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 0, 6, 0), Height = 17, Background = cell.Edge, VerticalAlignment = VerticalAlignment.Center,
                                     ToolTip = $"{cell.Count} order{(cell.Count == 1 ? "" : "s")} in production · {BbColors.Name(cell.Level)}" };
            badge.Child = new TextBlock { Text = cell.CountText, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = cell.BadgeFore, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(badge, Dock.Right); head.Children.Add(badge);
        }
        if (notes.Count > 0)
        {
            var nd = Icon("\uE70B", 11, CalendarNotes.TypeColor(notes[0].Type)); nd.Margin = new Thickness(0, 0, 6, 0); nd.ToolTip = $"{notes.Count} note{(notes.Count == 1 ? "" : "s")}";
            DockPanel.SetDock(nd, Dock.Right); head.Children.Add(nd);
        }
        st.Children.Add(head);
        if (holiday != null) st.Children.Add(Line(holiday, "ShellHoliday", FontWeights.SemiBold));
        foreach (var n in notes.Take(2)) st.Children.Add(Chip(n.Title, CalendarNotes.TypeColor(n.Type)));
        int room = Math.Max(0, 3 - (holiday != null ? 1 : 0) - Math.Min(2, notes.Count));
        foreach (var o in orders.Take(room)) st.Children.Add(Line($"{o.OrderNumber} · {o.OrderName}", "ShellMuted", FontWeights.Normal, o.HealthBrush));
        if (orders.Count > room) st.Children.Add(Line($"+{orders.Count - room} more deliver", "ShellFaint", FontWeights.SemiBold));
        b.Child = st;
        b.ToolTip = d.ToString("dddd d MMMM");
        b.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount >= 2 && _vm != null && inMonth) _vm.DayOpened?.Invoke(d);
            else Select(d);
            e.Handled = true;
        };
        b.MouseRightButtonUp += (_, e) => { OpenContext(b, d); e.Handled = true; };
        b.MouseEnter += (_, _) => { if (!sel) b.SetResourceReference(Border.BorderBrushProperty, "ShellMuted"); };
        b.MouseLeave += (_, _) => { if (!sel) b.SetResourceReference(Border.BorderBrushProperty, today ? "Brand" : "ShellLine"); };
        return b;
    }

    private DayCell? SafeCell(DateTime d) { try { return _vm!.CellFor(d); } catch { return null; } }

    private static FrameworkElement Line(string text, string brush, FontWeight weight, Brush? dot = null)
    {
        var t = T(text, 11, brush, weight);
        if (dot == null) { t.Margin = new Thickness(0, 1, 0, 1); return t; }
        var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
        var e = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = dot, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(e, Dock.Left); row.Children.Add(e); row.Children.Add(t);
        return row;
    }

    private static FrameworkElement Chip(string text, string colorKey)
    {
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 5, 0) };
        bar.SetResourceReference(Border.BackgroundProperty, colorKey);
        var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
        DockPanel.SetDock(bar, Dock.Left); row.Children.Add(bar); row.Children.Add(T(text, 11, "ShellText", FontWeights.SemiBold));
        return row;
    }

    // ------------------------------------------------------------------ year: all twelve months
    private FrameworkElement BuildYear()
    {
        var grid = new UniformGrid { Columns = 4 };
        DayCells = 0;
        for (int m = 1; m <= 12; m++) grid.Children.Add(MiniMonth(new DateTime(_month.Year, m, 1)));
        // every month in full: the year scrolls when the window is not tall enough
        return new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    }

    private FrameworkElement MiniMonth(DateTime first)
    {
        var st = new StackPanel();
        var head = new Button { Content = first.ToString("MMMM"), HorizontalAlignment = HorizontalAlignment.Left, FontSize = 13.5, FontWeight = FontWeights.SemiBold, ToolTip = "Open this month", Margin = new Thickness(0, 0, 0, 6) };
        head.SetResourceReference(StyleProperty, "LinkButton");
        head.SetResourceReference(Control.ForegroundProperty, first.Month == DateTime.Today.Month && first.Year == DateTime.Today.Year ? "BrandText" : "ShellText");
        head.Click += (_, _) => ShowMonth(first);
        st.Children.Add(head);
        var g = new UniformGrid { Columns = 7 };
        foreach (var w in new[] { "M", "T", "W", "T", "F", "S", "S" })
        {
            var t = T(w, 9.5, "ShellFaint", FontWeights.Bold); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 0, 0, 3);
            g.Children.Add(t);
        }
        int offset = ((int)first.DayOfWeek + 6) % 7;
        for (int i = 0; i < offset; i++) g.Children.Add(new Border());
        for (int d = 1; d <= DateTime.DaysInMonth(first.Year, first.Month); d++)
        {
            var day = new DateTime(first.Year, first.Month, d);
            var h = HolidayOn(day); bool hasNotes = NotesOn(day).Count > 0;
            bool today = day == DateTime.Today, sel = _selected == day;
            var cell = new Border { Height = 24, Margin = new Thickness(0.5), MinWidth = 18, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(today || sel ? 1.5 : 0), Cursor = Cursors.Hand, ToolTip = h ?? day.ToString("dddd d MMMM") };
            cell.SetResourceReference(Border.BorderBrushProperty, sel ? "ShellBlue" : "Brand");
            if (h != null) cell.SetResourceReference(Border.BackgroundProperty, "ShellHolidayTint"); else cell.Background = Brushes.Transparent;
            var g2 = new Grid();
            var t = T(d.ToString(), 11, h != null ? "ShellHoliday" : day.DayOfWeek == DayOfWeek.Sunday ? "ShellRed" : "ShellText", h != null || today ? FontWeights.Bold : FontWeights.Normal);
            t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; t.TextTrimming = TextTrimming.None;
            g2.Children.Add(t);
            if (hasNotes)
            {
                var dot = new System.Windows.Shapes.Ellipse { Width = 4, Height = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) };
                dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "ShellBlue");
                g2.Children.Add(dot);
            }
            cell.Child = g2;
            cell.MouseLeftButtonDown += (_, e) => { if (e.ClickCount >= 2) { _selected = day; ShowMonth(first); } else Select(day); e.Handled = true; };
            cell.MouseRightButtonUp += (_, e) => { OpenContext(cell, day); e.Handled = true; };
            g.Children.Add(cell);
            DayCells++;
        }
        st.Children.Add(g);
        var card = Card(st, 12);
        card.Margin = new Thickness(5);
        return card;
    }

    // ------------------------------------------------------------------ right-click: add a note of any kind
    private void OpenContext(FrameworkElement at, DateTime day)
    {
        var m = new ContextMenu { PlacementTarget = at };
        m.Items.Add(new MenuItem { Header = day.ToString("dddd, d MMM yyyy"), IsEnabled = false });
        m.Items.Add(new Separator());
        foreach (var (key, name) in CalendarNotes.Types)
        {
            var it = new MenuItem { Header = "Add " + name.ToLowerInvariant(), Icon = Icon(CalendarNotes.TypeIcon(key), 12, CalendarNotes.TypeColor(key)) };
            var k = key;
            it.Click += (_, _) => OpenModal(day, null, k);
            m.Items.Add(it);
        }
        var notes = NotesOn(day);
        if (notes.Count > 0)
        {
            m.Items.Add(new Separator());
            foreach (var n in notes)
            {
                var e = new MenuItem { Header = "Edit: " + n.Title, Icon = Icon("\uE70F", 12, "ShellMuted") };
                var note = n; e.Click += (_, _) => OpenModal(note.Day, note);
                m.Items.Add(e);
            }
        }
        m.Items.Add(new Separator());
        var v = new MenuItem { Header = "View day details", Icon = Icon("\uE8F4", 12, "ShellMuted") };
        v.Click += (_, _) => Select(day);
        m.Items.Add(v);
        m.IsOpen = true;
    }

    // ------------------------------------------------------------------ the selected day (right side)
    private void RenderSide()
    {
        _side.Children.Clear();
        var d = _selected ?? DefaultDay();
        _side.Children.Add(T("SELECTED DAY", 10, "ShellFaint", FontWeights.Bold));
        var date = T(d.ToString("d MMMM yyyy"), 18, "ShellText", FontWeights.SemiBold); date.Margin = new Thickness(0, 4, 0, 0);
        _side.Children.Add(date);
        _side.Children.Add(T(d.ToString("dddd"), 11.5, "ShellMuted"));
        var add = Btn("Add a note for this day", "\uE710", "ShellButton", () => OpenModal(d, null)); add.Margin = new Thickness(0, 12, 0, 12); add.HorizontalAlignment = HorizontalAlignment.Stretch;
        _side.Children.Add(add);

        if (HolidayOn(d) is { } h) _side.Children.Add(Event(KindColor(HolidayKind(h)), h, HolidayKind(h), "", null));
        foreach (var n in NotesOn(d)) _side.Children.Add(Event(CalendarNotes.TypeColor(n.Type), n.Title, CalendarNotes.TypeName(n.Type), n.Details, n));

        var orders = OrdersOn(d);
        var oh = T(orders.Count == 0 ? "DELIVERIES" : $"DELIVERIES · {orders.Count}", 10, "ShellFaint", FontWeights.Bold); oh.Margin = new Thickness(0, 10, 0, 6);
        _side.Children.Add(oh);
        if (orders.Count == 0) _side.Children.Add(Empty(_vm == null ? "Orders are not available here." : "No orders to deliver on this day."));
        foreach (var o in orders.Take(30))
        {
            var row = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 5), ToolTip = "Open in Order progress", Cursor = Cursors.Hand };
            row.SetResourceReference(StyleProperty, "ShellButton");
            var dp = new DockPanel();
            var e = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = o.HealthBrush, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(e, Dock.Left); dp.Children.Add(e);
            var stage = T(o.CurrentStageName, 10.5, "ShellMuted"); DockPanel.SetDock(stage, Dock.Right); stage.Margin = new Thickness(6, 0, 0, 0); dp.Children.Add(stage);
            dp.Children.Add(T($"{o.OrderNumber}  {o.OrderName}", 11.5, "ShellText", FontWeights.SemiBold));
            row.Content = dp;
            var id = o.Id; row.Click += (_, _) => { _vm?.OpenOrder?.Invoke(id); _close?.Invoke(); };
            _side.Children.Add(row);
        }

        var up = _notes.Where(n => n.Day >= DateTime.Today).OrderBy(n => n.Date).Take(5).ToList();
        var uh = T("UPCOMING NOTES", 10, "ShellFaint", FontWeights.Bold); uh.Margin = new Thickness(0, 14, 0, 6);
        _side.Children.Add(uh);
        if (up.Count == 0) _side.Children.Add(Empty("No upcoming notes. Right-click a day to add one."));
        foreach (var n in up) _side.Children.Add(Event(CalendarNotes.TypeColor(n.Type), n.Title, $"{CalendarNotes.TypeName(n.Type)} · {n.Day:d MMM yyyy}", "", n));
    }

    // ------------------------------------------------------------------ holidays along the bottom
    private void RenderHolidays()
    {
        _holidayStrip.Children.Clear();
        var list = Holidays.Where(h => _yearMode ? h.Key.StartsWith(_month.Year + "-") : h.Key.StartsWith(_month.ToString("yyyy-MM", CultureInfo.InvariantCulture)))
                           .OrderBy(h => h.Key).ToList();
        _holidayHead.Text = _yearMode ? $"Holidays in {_month.Year} · {list.Count}" : $"Holidays in {_month:MMMM yyyy}" + (list.Count > 0 ? $" · {list.Count}" : "");
        if (list.Count == 0) { var e = Empty(Holidays.Keys.Any(k => k.StartsWith(_month.Year + "-")) ? "No holidays this month." : $"No holiday list for {_month.Year} yet."); e.MinWidth = 260; _holidayStrip.Children.Add(e); return; }
        foreach (var (key, name) in list)
        {
            var day = DateTime.ParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var kind = HolidayKind(name);
            var dateBox = new Border { Width = 46, CornerRadius = new CornerRadius(8), Padding = new Thickness(0, 4, 0, 4), Margin = new Thickness(0, 0, 10, 0) };
            dateBox.SetResourceReference(Border.BackgroundProperty, "ShellHolidayTint");
            var ds = new StackPanel();
            var dn = T(day.Day.ToString(), 16, "ShellHoliday", FontWeights.Bold); dn.HorizontalAlignment = HorizontalAlignment.Center;
            var dm = T(day.ToString("MMM").ToUpperInvariant(), 9.5, "ShellMuted", FontWeights.Bold); dm.HorizontalAlignment = HorizontalAlignment.Center;
            ds.Children.Add(dn); ds.Children.Add(dm); dateBox.Child = ds;
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 210 };
            text.Children.Add(T(name, 12, "ShellText", FontWeights.SemiBold));
            var meta = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            var kd = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            kd.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, KindColor(kind));
            meta.Children.Add(kd); meta.Children.Add(T($"{day:dddd} · {kind}", 10.5, "ShellMuted"));
            text.Children.Add(meta);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(dateBox); row.Children.Add(text);
            var chip = new Border { CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1), Padding = new Thickness(6, 6, 14, 6), Margin = new Thickness(0, 0, 8, 8), Child = row, Cursor = Cursors.Hand, ToolTip = "Show this day" };
            chip.SetResourceReference(Border.BackgroundProperty, "ShellCard"); chip.SetResourceReference(Border.BorderBrushProperty, _selected == day ? "ShellHoliday" : "ShellLine");
            chip.MouseLeftButtonDown += (_, e) => { _selected = day; if (_yearMode) Refresh(); else Select(day); e.Handled = true; };
            _holidayStrip.Children.Add(chip);
        }
    }

    private static Border Empty(string text)
    {
        var t = T(text, 11, "ShellFaint"); t.TextAlignment = TextAlignment.Center; t.TextWrapping = TextWrapping.Wrap;
        var b = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(8, 12, 8, 12), Child = t, Margin = new Thickness(0, 0, 0, 6) };
        b.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        return b;
    }

    private Border Event(string colorKey, string title, string meta, string details, CalendarNote? note)
    {
        var mark = new Border { Width = 5, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 1, 9, 1) };
        mark.SetResourceReference(Border.BackgroundProperty, colorKey);
        var body = new StackPanel();
        var tt = T(title, 12, "ShellText", FontWeights.SemiBold); tt.TextWrapping = TextWrapping.Wrap; tt.TextTrimming = TextTrimming.None;
        body.Children.Add(tt);
        body.Children.Add(T(meta, 10.5, "ShellFaint"));
        if (details.Length > 0) { var dd = T(details, 11, "ShellMuted"); dd.TextWrapping = TextWrapping.Wrap; dd.TextTrimming = TextTrimming.None; dd.Margin = new Thickness(0, 4, 0, 0); body.Children.Add(dd); }
        var row = new DockPanel();
        if (note != null)
        {
            var edit = new Button { Content = "Edit", FontSize = 11, VerticalAlignment = VerticalAlignment.Top, ToolTip = "Edit note" };
            edit.SetResourceReference(StyleProperty, "LinkButton");
            edit.Click += (_, _) => OpenModal(note.Day, note);
            DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(edit);
        }
        DockPanel.SetDock(mark, Dock.Left);
        row.Children.Add(mark);
        row.Children.Add(body);
        var b = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 7), Child = row };
        b.SetResourceReference(Border.BackgroundProperty, "ShellRaised"); b.SetResourceReference(Border.BorderBrushProperty, "ShellLineSoft");
        return b;
    }

    // ------------------------------------------------------------------ the note editor
    private CalendarNote? _editing;
    private DatePicker? _mDate; private TextBox? _mTitle, _mDetails; private ComboBox? _mType;

    internal void OpenModal(DateTime day, CalendarNote? note, string? type = null)
    {
        _editing = note;
        _modalLayer.Children.Clear();
        var shade = new Border(); shade.SetResourceReference(Border.BackgroundProperty, "ShellShade");
        shade.MouseLeftButtonDown += (_, _) => CloseModal();
        _modalLayer.Children.Add(shade);
        var st = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var x = new Button { Content = "\uE711", FontFamily = Ui.IconFont, Width = 28, Height = 28, ToolTip = "Close" };
        x.SetResourceReference(StyleProperty, "TopIconButton"); x.Click += (_, _) => CloseModal();
        DockPanel.SetDock(x, Dock.Right); head.Children.Add(x);
        var ht = new StackPanel();
        ht.Children.Add(T(note == null ? "Add calendar note" : "Edit calendar note", 15, "ShellText", FontWeights.SemiBold));
        ht.Children.Add(T(day.ToString("dddd, d MMMM yyyy"), 11, "ShellMuted"));
        head.Children.Add(ht);
        st.Children.Add(head);
        FrameworkElement Field(string label, FrameworkElement input)
        {
            var f = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            f.Children.Add(T(label, 10, "ShellMuted", FontWeights.SemiBold));
            input.Margin = new Thickness(0, 5, 0, 0);
            f.Children.Add(input);
            return f;
        }
        _mDate = new DatePicker { SelectedDate = day, Height = 32 }; _mDate.SetResourceReference(StyleProperty, "ShellDate");
        _mType = new ComboBox { ItemsSource = CalendarNotes.Types.Select(t => t.Name).ToList(), Height = 32 };
        _mType.SetResourceReference(StyleProperty, "ShellCombo");
        _mType.SelectedIndex = Math.Max(0, Array.FindIndex(CalendarNotes.Types, t => t.Key == (note?.Type ?? type ?? "power")));
        _mTitle = new TextBox { Text = note?.Title ?? (type != null ? CalendarNotes.TypeName(type) : ""), MaxLength = 70, Height = 32 }; _mTitle.SetResourceReference(StyleProperty, "ShellTextBox");
        Ui.SetHint(_mTitle, "e.g. Power cut - factory closed");
        _mDetails = new TextBox { Text = note?.Details ?? "", MaxLength = 500, Height = 80, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        _mDetails.SetResourceReference(StyleProperty, "ShellMultiBox");
        Ui.SetHint(_mDetails, "Time, sections affected, other details");
        st.Children.Add(Field("DATE", _mDate));
        st.Children.Add(Field("CATEGORY", _mType));
        st.Children.Add(Field("TITLE", _mTitle));
        st.Children.Add(Field("DETAILS (OPTIONAL)", _mDetails));
        var acts = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(right, Dock.Right);
        right.Children.Add(Btn("Cancel", null, "ShellButton", CloseModal));
        var save = Btn(note == null ? "Save note" : "Save changes", "\uE74E", "BrandButton", SaveModal); save.IsDefault = true; save.Name = "SaveNote";
        right.Children.Add(save);
        acts.Children.Add(right);
        if (note != null)
        {
            var del = Btn("Delete note", "\uE74D", "LinkButton", () => { _notes.RemoveAll(n => n.Id == note.Id); CalendarNotes.Save(_notes); CloseModal(); Refresh(); });
            del.SetResourceReference(Control.ForegroundProperty, "ShellRed"); del.Margin = new Thickness(0);
            acts.Children.Add(del);
        }
        st.Children.Add(acts);
        var card = Card(st, 18);
        card.Width = 460; card.HorizontalAlignment = HorizontalAlignment.Center; card.VerticalAlignment = VerticalAlignment.Center;
        card.SetResourceReference(Border.BackgroundProperty, "ShellPanel");
        _modalLayer.Children.Add(card);
        _modalLayer.Visibility = Visibility.Visible;
        if (!Motion.Off) _modalLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)) { FillBehavior = FillBehavior.Stop });
        Dispatcher.BeginInvoke(() => { _mTitle.Focus(); _mTitle.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    internal void CloseModal() { _modalLayer.Visibility = Visibility.Collapsed; _modalLayer.Children.Clear(); _editing = null; Focus(); }

    /// <summary>Saves the note being edited (for the self-test too).</summary>
    internal bool SaveModal(string? title = null, int? type = null, string? details = null)
    {
        if (_mTitle == null || _mDate == null || _mType == null || _mDetails == null) return false;
        if (title != null) _mTitle.Text = title;
        if (type != null) _mType.SelectedIndex = type.Value;
        if (details != null) _mDetails.Text = details;
        if (_mTitle.Text.Trim().Length == 0) { _mTitle.Focus(); return false; }
        var day = (_mDate.SelectedDate ?? DefaultDay()).Date;
        var n = _editing ?? new CalendarNote();
        n.Date = DayKey(day); n.Title = _mTitle.Text.Trim(); n.Type = CalendarNotes.Types[Math.Max(0, _mType.SelectedIndex)].Key; n.Details = _mDetails.Text.Trim();
        if (_editing == null) _notes.Add(n);
        CalendarNotes.Save(_notes);
        _selected = day;
        if (!_yearMode) _month = new DateTime(day.Year, day.Month, 1); else if (day.Year != _month.Year) _month = new DateTime(day.Year, 1, 1);
        CloseModal();
        Refresh();
        return true;
    }
    private void SaveModal() => SaveModal(null, null, null);

    // ------------------------------------------------------------------ print (what is on screen, on white)
    private void Print()
    {
        var dlg = new PrintDialog();
        try { dlg.PrintTicket.PageOrientation = System.Printing.PageOrientation.Landscape; } catch { }
        if (dlg.ShowDialog() != true) return;
        var w = dlg.PrintableAreaWidth; var h = dlg.PrintableAreaHeight;
        var sheet = PrintSheet();
        var box = new Viewbox { Width = w, Height = h, Child = sheet, Stretch = Stretch.Uniform };
        box.Measure(new Size(w, h)); box.Arrange(new Rect(0, 0, w, h)); box.UpdateLayout();
        dlg.PrintVisual(box, _yearMode ? $"PromoSys calendar {_month.Year}" : $"PromoSys calendar {_month:MMMM yyyy}");
    }

    /// <summary>The month (or the year) on white for paper, Monday first; holidays in yellow-brown, notes listed in the day.</summary>
    internal FrameworkElement PrintSheet()
    {
        var ink = new SolidColorBrush(Color.FromRgb(0x14, 0x20, 0x2B)); var muted = new SolidColorBrush(Color.FromRgb(0x67, 0x75, 0x82));
        var hol = new SolidColorBrush(Color.FromRgb(0x8A, 0x5B, 0x00)); var red = new SolidColorBrush(Color.FromRgb(0xB4, 0x23, 0x18));
        var holBg = new SolidColorBrush(Color.FromRgb(0xFF, 0xF5, 0xDE)); var line = new SolidColorBrush(Color.FromRgb(0xCF, 0xD6, 0xDD));
        var root = new StackPanel { Background = Brushes.White, Width = 1100 };
        root.Children.Add(new TextBlock { Text = _yearMode ? $"Calendar {_month.Year}" : _month.ToString("MMMM yyyy"), FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = ink, Margin = new Thickness(10, 6, 0, 10) });
        IEnumerable<int> months = _yearMode ? Enumerable.Range(1, 12) : new[] { _month.Month };
        var grid = new UniformGrid { Columns = _yearMode ? 4 : 1 };
        foreach (var m in months)
        {
            var first = new DateTime(_month.Year, m, 1);
            var st = new StackPanel { Margin = new Thickness(10) };
            if (_yearMode) st.Children.Add(new TextBlock { Text = first.ToString("MMMM"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = ink, Margin = new Thickness(0, 0, 0, 4) });
            var g = new UniformGrid { Columns = 7 };
            foreach (var wd in new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" })
                g.Children.Add(new TextBlock { Text = _yearMode ? wd[..2] : wd, FontSize = _yearMode ? 8 : 12, FontWeight = FontWeights.Bold, Foreground = wd == "Sun" ? red : muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 4) });
            for (int i = 0; i < ((int)first.DayOfWeek + 6) % 7; i++) g.Children.Add(new TextBlock());
            for (int d = 1; d <= DateTime.DaysInMonth(_month.Year, m); d++)
            {
                var day = new DateTime(_month.Year, m, d);
                var h = HolidayOn(day); var notes = NotesOn(day);
                if (_yearMode)
                {
                    g.Children.Add(new TextBlock
                    {
                        Text = d + (notes.Count > 0 ? "•" : ""), FontSize = 10, TextAlignment = TextAlignment.Center, Padding = new Thickness(0, 2, 0, 2),
                        Foreground = h != null ? hol : day.DayOfWeek == DayOfWeek.Sunday ? red : ink, FontWeight = h != null ? FontWeights.Bold : FontWeights.Normal,
                        Background = h != null ? holBg : Brushes.Transparent,
                    });
                    continue;
                }
                var c = new StackPanel();
                c.Children.Add(new TextBlock { Text = d.ToString(), FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = h != null ? hol : day.DayOfWeek == DayOfWeek.Sunday ? red : ink });
                if (h != null) c.Children.Add(new TextBlock { Text = h, FontSize = 9.5, Foreground = hol, TextWrapping = TextWrapping.Wrap });
                foreach (var n in notes.Take(3)) c.Children.Add(new TextBlock { Text = "• " + n.Title, FontSize = 9.5, Foreground = ink, TextTrimming = TextTrimming.CharacterEllipsis });
                int cnt = OrdersOn(day).Count;
                if (cnt > 0) c.Children.Add(new TextBlock { Text = $"{cnt} deliver", FontSize = 9.5, Foreground = muted });
                g.Children.Add(new Border { BorderBrush = line, BorderThickness = new Thickness(0.6), Height = 104, Padding = new Thickness(6, 4, 6, 4), Background = h != null ? holBg : Brushes.White, Child = c });
            }
            st.Children.Add(g);
            grid.Children.Add(_yearMode ? new Border { BorderBrush = line, BorderThickness = new Thickness(0.8), Margin = new Thickness(4), Child = st } : st);
        }
        root.Children.Add(grid);
        return root;
    }
}
