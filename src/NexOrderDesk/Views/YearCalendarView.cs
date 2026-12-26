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
namespace NexOrderDesk.Views;

/// <summary>1.0.1 a note on the year calendar (power cut, maintenance, staff leave, delivery, production, other).</summary>
public sealed class CalendarNote
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Date { get; set; } = "";
    public string Title { get; set; } = "";
    public string Type { get; set; } = "power";
    public string Details { get; set; } = "";
    public DateTime Day => DateTime.TryParseExact(Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.MinValue;
}

/// <summary>1.0.1 the year calendar's notes, kept on this PC.</summary>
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
        ("power", "Power cut / outage"), ("maintenance", "Maintenance"), ("leave", "Staff leave"),
        ("delivery", "Delivery / deadline"), ("production", "Production note"), ("other", "Other"),
    };
    public static string TypeName(string key) => Types.FirstOrDefault(t => t.Key == key).Name ?? "Other";
    public static string TypeColor(string key) => key switch
    {
        "power" => "ShellRed", "maintenance" => "ShellAmber", "leave" => "ShellPurple", "delivery" => "ShellGreen", "production" => "ShellTeal", _ => "ShellBlue",
    };
}

/// <summary>
/// 1.0.1 the year calendar (the calendar icon on the calendar card): every month of the year at once with Sri Lanka's holidays and
/// observances, the moon phases, and your notes (right-click a day, or "Add note"). It opens over the main window and closes with
/// the close button or Esc. Light and quick: one picture per month, drawn once; hover and selection only change colours.
/// </summary>
public sealed class YearCalendarView : Grid
{
    // Sri Lanka 2027 holidays and observances, and the 2027 moon phases (from the PromoSys 2027 calendar)
    internal static readonly Dictionary<string, string> Holidays = new()
    {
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
    private static readonly Dictionary<int, (int Day, string Name, string Glyph)[]> Moon2027 = new()
    {
        [0] = new[] { (8, "New Moon", "●"), (16, "1st Quarter", "◐"), (22, "Full Moon", "○"), (29, "3rd Quarter", "◑") },
        [1] = new[] { (6, "New Moon", "●"), (14, "1st Quarter", "◐"), (21, "Full Moon", "○"), (28, "3rd Quarter", "◑") },
        [2] = new[] { (8, "New Moon", "●"), (15, "1st Quarter", "◐"), (22, "Full Moon", "○"), (30, "3rd Quarter", "◑") },
        [3] = new[] { (7, "New Moon", "●"), (14, "1st Quarter", "◐"), (21, "Full Moon", "○"), (29, "3rd Quarter", "◑") },
        [4] = new[] { (6, "New Moon", "●"), (13, "1st Quarter", "◐"), (20, "Full Moon", "○"), (28, "3rd Quarter", "◑") },
        [5] = new[] { (5, "New Moon", "●"), (11, "1st Quarter", "◐"), (19, "Full Moon", "○"), (27, "3rd Quarter", "◑") },
        [6] = new[] { (4, "New Moon", "●"), (11, "1st Quarter", "◐"), (18, "Full Moon", "○"), (26, "3rd Quarter", "◑") },
        [7] = new[] { (2, "New Moon", "●"), (9, "1st Quarter", "◐"), (17, "Full Moon", "○"), (25, "3rd Quarter", "◑"), (31, "New Moon", "●") },
        [8] = new[] { (8, "1st Quarter", "◐"), (16, "Full Moon", "○"), (23, "3rd Quarter", "◑"), (30, "New Moon", "●") },
        [9] = new[] { (7, "1st Quarter", "◐"), (15, "Full Moon", "○"), (22, "3rd Quarter", "◑"), (29, "New Moon", "●") },
        [10] = new[] { (6, "1st Quarter", "◐"), (14, "Full Moon", "○"), (21, "3rd Quarter", "◑"), (28, "New Moon", "●") },
        [11] = new[] { (6, "1st Quarter", "◐"), (13, "Full Moon", "○"), (20, "3rd Quarter", "◑"), (28, "New Moon", "●") },
    };
    private static readonly string[] MonthNames = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames;

    private int _year;
    private DateTime? _selected;
    private readonly List<CalendarNote> _notes;
    private readonly UniformGrid _months = new() { Columns = 3 };
    private readonly TextBlock _yearChip = new(), _selDate = new(), _selSub = new(), _noteCount = new();
    private readonly StackPanel _selEvents = new(), _upcoming = new(), _holidayList = new();
    private readonly Grid _modalLayer = new() { Visibility = Visibility.Collapsed };
    private Action? _close;

    /// <summary>For the self-test: the year shown and the day cells drawn.</summary>
    internal int Year => _year;
    internal int DayCells { get; private set; }
    internal DateTime? Selected => _selected;
    internal IReadOnlyList<CalendarNote> Notes => _notes;

    public YearCalendarView(int? year = null)
    {
        var today = DateTime.Today;
        _year = year ?? (today.Month == 12 && today.Day >= 20 ? today.Year + 1 : today.Year);   // the last days of December look ahead
        _notes = CalendarNotes.Load();
        SetResourceReference(BackgroundProperty, "ShellBg");
        Focusable = true;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (_modalLayer.Visibility == Visibility.Visible) CloseModal(); else _close?.Invoke();
            e.Handled = true;
        };
        Build();
        Refresh();
        SizeChanged += (_, e) => _months.Columns = e.NewSize.Width > 1500 ? 4 : e.NewSize.Width < 900 ? 2 : 3;
    }

    // ------------------------------------------------------------------ open / close in the main window
    /// <summary>Opens the year calendar over the window's content; the close button or Esc closes it.</summary>
    public static YearCalendarView? Show(Window? owner, int? year = null)
    {
        if (owner?.Content is not Grid root) return null;
        foreach (var old in root.Children.OfType<YearCalendarView>().ToList()) root.Children.Remove(old);
        var v = new YearCalendarView(year);
        Grid.SetRowSpan(v, Math.Max(1, root.RowDefinitions.Count));
        Grid.SetColumnSpan(v, Math.Max(1, root.ColumnDefinitions.Count));
        Panel.SetZIndex(v, 800);
        v._close = () =>
        {
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(Motion.Off ? 1 : 120)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
            fade.Completed += (_, _) => root.Children.Remove(v);
            v.BeginAnimation(OpacityProperty, fade);
        };
        root.Children.Add(v);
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

    // ------------------------------------------------------------------ layout
    private static TextBlock T(string text, double size, string brush = "ShellText", FontWeight? weight = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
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

    private void Build()
    {
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        var page = new DockPanel { Margin = new Thickness(26, 18, 26, 24), MaxWidth = 1680 };
        scroll.Content = page;
        Children.Add(scroll);
        Children.Add(_modalLayer);

        // top bar: brand, print, close
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        DockPanel.SetDock(top, Dock.Top);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(actions, Dock.Right);
        actions.Children.Add(Btn("Print calendar", "\uE749", "ShellButton", Print, "Print the year calendar"));
        var close = Btn("", "\uE711", "ShellButton", () => _close?.Invoke(), "Close the year calendar (Esc)");
        close.Content = "Close"; close.Name = "CloseButton";
        actions.Children.Add(close);
        top.Children.Add(actions);
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        var mark = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 12, 0) };
        mark.SetResourceReference(Border.BackgroundProperty, "BrandTint"); mark.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        var icon = new TextBlock { Text = "\uE787", FontFamily = Ui.IconFont, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "BrandText");
        mark.Child = icon;
        brand.Children.Add(mark);
        var bt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = T("PromoSys", 14, "ShellText", FontWeights.SemiBold);
        name.Inlines.Add(new System.Windows.Documents.Run(" / Calendar") { FontWeight = FontWeights.Normal });
        bt.Children.Add(name);
        bt.Children.Add(T("Planning · Sri Lanka · notes on this PC", 11, "ShellFaint"));
        brand.Children.Add(bt);
        top.Children.Add(brand);
        page.Children.Add(top);

        // page head: Year calendar 2027 ‹ ›, Add note
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(head, Dock.Top);
        var add = Btn("Add note", "\uE710", "BrandButton", () => OpenModal(_selected ?? DefaultDay(), null), "Add a note");
        DockPanel.SetDock(add, Dock.Right); add.VerticalAlignment = VerticalAlignment.Bottom;
        head.Children.Add(add);
        var hs = new StackPanel();
        hs.Children.Add(T("PLANNING OVERVIEW", 10, "ShellFaint", FontWeights.Bold));
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        titleRow.Children.Add(T("Year calendar", 26, "ShellText", FontWeights.SemiBold));
        var chip = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(11, 3, 11, 3), Margin = new Thickness(10, 4, 4, 0), VerticalAlignment = VerticalAlignment.Center, Child = _yearChip };
        chip.SetResourceReference(Border.BackgroundProperty, "ShellCard"); chip.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        _yearChip.FontSize = 12; _yearChip.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        titleRow.Children.Add(chip);
        foreach (var (g, d, tip) in new[] { ("\uE76B", -1, "Previous year"), ("\uE76C", 1, "Next year") })
        {
            var nb = new Button { Content = g, Width = 30, Height = 28, Margin = new Thickness(2, 4, 0, 0), ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
            nb.SetResourceReference(StyleProperty, "TopIconButton");
            int by = d;
            nb.Click += (_, _) => { _year += by; _selected = null; Refresh(); };
            System.Windows.Automation.AutomationProperties.SetName(nb, tip);
            titleRow.Children.Add(nb);
        }
        hs.Children.Add(titleRow);
        hs.Children.Add(T("Sri Lanka · Right-click any day to add a note, power cut, maintenance window or reminder.", 12, "ShellMuted"));
        head.Children.Add(hs);
        page.Children.Add(head);

        // body: months | side
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(290) });
        var left = new DockPanel();
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(legend, Dock.Top);
        legend.Children.Add(T("Select a day to see it · right-click to add a note", 11, "ShellFaint"));
        foreach (var (txt, brushKey) in new[] { ("Today", "Brand"), ("Holiday / observance", "ShellAmber"), ("Your note", "ShellTeal") })
        {
            var dot = new CalDot(7); dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, brushKey);
            legend.Children.Add(new Border { Width = 18 });
            legend.Children.Add(dot);
            var lt = T(txt, 10.5, "ShellMuted"); lt.Margin = new Thickness(5, 0, 0, 0); lt.VerticalAlignment = VerticalAlignment.Center;
            legend.Children.Add(lt);
        }
        left.Children.Add(legend);
        left.Children.Add(_months);
        body.Children.Add(left);

        var side = new StackPanel();
        Grid.SetColumn(side, 2);
        var s1 = new StackPanel();
        s1.Children.Add(SideTitle("Selected day", "DAY DETAILS"));
        _selDate.FontSize = 17; _selDate.FontWeight = FontWeights.SemiBold; _selDate.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        _selSub.FontSize = 11; _selSub.TextWrapping = TextWrapping.Wrap; _selSub.Margin = new Thickness(0, 3, 0, 0); _selSub.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
        s1.Children.Add(_selDate); s1.Children.Add(_selSub);
        var da = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 12, 0, 0) };
        da.Children.Add(Btn("Add note", "\uE710", "BrandButton", () => { if (_selected is { } d) OpenModal(d, null); }, "Add a note to this day"));
        da.Children.Add(Btn("Clear", null, "ShellButton", () => { _selected = null; Refresh(); }, "Clear the selection"));
        s1.Children.Add(da);
        _selEvents.Margin = new Thickness(0, 10, 0, 0);
        s1.Children.Add(_selEvents);
        side.Children.Add(Card(s1));
        var s2 = new StackPanel();
        var t2 = SideTitle("Upcoming notes", ""); s2.Children.Add(t2);
        _noteCount.FontSize = 10; _noteCount.SetResourceReference(TextBlock.ForegroundProperty, "ShellFaint");
        ((DockPanel)t2).Children.Insert(0, _noteCount); DockPanel.SetDock(_noteCount, Dock.Right);
        s2.Children.Add(_upcoming);
        var c2 = Card(s2); c2.Margin = new Thickness(0, 12, 0, 0);
        side.Children.Add(c2);
        var s3 = new StackPanel();
        s3.Children.Add(SideTitle("Holidays & observances", ""));
        s3.Children.Add(new ScrollViewer { Content = _holidayList, MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        var c3 = Card(s3); c3.Margin = new Thickness(0, 12, 0, 0);
        side.Children.Add(c3);
        body.Children.Add(side);
        page.Children.Add(body);
    }

    private static FrameworkElement SideTitle(string title, string sub)
    {
        var d = new DockPanel { Margin = new Thickness(0, 0, 0, 11) };
        if (sub.Length > 0) { var s = T(sub, 10, "ShellFaint"); DockPanel.SetDock(s, Dock.Right); s.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(s); }
        d.Children.Add(T(title, 12.5, "ShellText", FontWeights.SemiBold));
        return d;
    }

    private DateTime DefaultDay() => DateTime.Today.Year == _year ? DateTime.Today : new DateTime(_year, 1, 1);

    // ------------------------------------------------------------------ drawing
    internal void Refresh()
    {
        _yearChip.Text = _year.ToString();
        RenderMonths();
        RenderSelected();
        RenderUpcoming();
        RenderHolidays();
    }

    private static string DayKey(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private List<CalendarNote> NotesOn(DateTime d) => _notes.Where(n => n.Date == DayKey(d)).ToList();
    internal static string? HolidayOn(DateTime d) => Holidays.TryGetValue(DayKey(d), out var h) ? h : null;

    private void RenderMonths()
    {
        _months.Children.Clear();
        int cells = 0;
        var today = DateTime.Today;
        for (int m = 1; m <= 12; m++)
        {
            var first = new DateTime(_year, m, 1);
            int days = DateTime.DaysInMonth(_year, m), lead = (int)first.DayOfWeek;     // Sunday first, like the paper calendar
            var stack = new StackPanel();
            var mh = new DockPanel { Margin = new Thickness(2, 0, 2, 8) };
            var meta = T($"{days} DAYS", 10, "ShellFaint"); DockPanel.SetDock(meta, Dock.Right); meta.VerticalAlignment = VerticalAlignment.Center;
            mh.Children.Add(meta);
            mh.Children.Add(T(MonthNames[m - 1], 13, "ShellText", FontWeights.SemiBold));
            stack.Children.Add(mh);
            var line = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 7) }; line.SetResourceReference(Border.BackgroundProperty, "ShellLineSoft");
            stack.Children.Add(line);
            var wk = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 4) };
            foreach (var w in new[] { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" })
            {
                var t = T(w, 9, w is "Su" ? "ShellRed" : "ShellFaint", FontWeights.Bold); t.HorizontalAlignment = HorizontalAlignment.Center;
                wk.Children.Add(t);
            }
            stack.Children.Add(wk);
            var grid = new UniformGrid { Columns = 7 };
            for (int i = 0; i < lead; i++) grid.Children.Add(new Border { Height = 34 });
            for (int d = 1; d <= days; d++) { grid.Children.Add(DayCell(new DateTime(_year, m, d), today)); cells++; }
            stack.Children.Add(grid);
            if (_year == 2027 && Moon2027.TryGetValue(m - 1, out var phases))
            {
                var moon = new WrapPanel { Margin = new Thickness(2, 8, 0, 0) };
                foreach (var (day, nm, glyph) in phases)
                {
                    var r = T($"{glyph} ", 10, "ShellBlue"); r.Inlines.Add(new System.Windows.Documents.Run(day.ToString()) { FontWeight = FontWeights.SemiBold });
                    r.Inlines.Add(new System.Windows.Documents.Run(" " + nm)); r.FontSize = 9.5; r.Margin = new Thickness(0, 0, 9, 0);
                    r.ToolTip = $"{nm} · {MonthNames[m - 1]} {day}";
                    moon.Children.Add(r);
                }
                var ml = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 6, 0, 0), Child = moon };
                ml.SetResourceReference(Border.BorderBrushProperty, "ShellLineSoft");
                stack.Children.Add(ml);
            }
            var card = Card(stack, 12);
            card.Margin = new Thickness(0, 0, 12, 12);
            _months.Children.Add(card);
        }
        DayCells = cells;
    }

    private static readonly Style DayStyle = MakeDayStyle();
    private static Style MakeDayStyle()
    {
        var s = new Style(typeof(Border));
        s.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.Transparent));
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("ShellCardHover")));
        s.Triggers.Add(hover);
        return s;
    }

    private Border DayCell(DateTime day, DateTime today)
    {
        var notes = NotesOn(day);
        var holiday = HolidayOn(day);
        bool sel = _selected == day, isToday = day == today, weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        var grid = new Grid();
        var num = T(day.Day.ToString(), 11, holiday != null ? "ShellAmber" : day.DayOfWeek == DayOfWeek.Sunday ? "ShellRed" : weekend ? "ShellMuted" : "ShellText",
                    isToday || sel ? FontWeights.Bold : FontWeights.Medium);
        num.HorizontalAlignment = HorizontalAlignment.Center; num.Margin = new Thickness(0, 3, 0, 0);
        grid.Children.Add(num);
        if (notes.Count > 0)
        {
            var dot = new CalDot(4.5) { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, holiday != null ? "ShellAmber" : "ShellTeal");
            grid.Children.Add(dot);
            if (notes.Count > 1)
            {
                var c = T(notes.Count.ToString(), 8, "ShellTeal", FontWeights.Bold);
                c.HorizontalAlignment = HorizontalAlignment.Right; c.VerticalAlignment = VerticalAlignment.Top; c.Margin = new Thickness(0, 1, 3, 0);
                grid.Children.Add(c);
            }
        }
        var tip = string.Join(" · ", new[] { day.ToString("dddd, d MMMM yyyy") }.Concat(holiday != null ? new[] { holiday } : Array.Empty<string>()).Concat(notes.Select(n => n.Title)));
        var b = new Border
        {
            Height = 34, Margin = new Thickness(1.5), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Child = grid, Cursor = Cursors.Hand,
            ToolTip = tip, Focusable = true, Tag = day,
        };
        b.Style = DayStyle;
        if (sel) { b.SetResourceReference(Border.BackgroundProperty, "BrandSoft"); b.SetResourceReference(Border.BorderBrushProperty, "Brand"); }
        else if (isToday) { b.SetResourceReference(Border.BackgroundProperty, "BrandTint"); b.SetResourceReference(Border.BorderBrushProperty, "Brand"); }
        else if (holiday != null) { b.Background = new SolidColorBrush(Color.FromArgb(0x16, 0xE7, 0xB8, 0x5E)); b.BorderBrush = Brushes.Transparent; }
        else b.BorderBrush = Brushes.Transparent;
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.MouseLeftButtonUp += (_, _) => Select(day);
        b.MouseRightButtonUp += (_, e) => { Select(day); OpenContext(b, day); e.Handled = true; };
        b.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space) { Select(day); e.Handled = true; }
            else if (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) { Select(day); OpenContext(b, day); e.Handled = true; }
        };
        return b;
    }

    internal void Select(DateTime day) { _selected = day; Refresh(); }

    private void OpenContext(FrameworkElement at, DateTime day)
    {
        var m = new ContextMenu { PlacementTarget = at };
        var head = new MenuItem { Header = day.ToString("ddd, d MMM yyyy"), IsEnabled = false };
        m.Items.Add(head);
        var a = new MenuItem { Header = "Add a note", Icon = new TextBlock { Text = "\uE710", FontFamily = Ui.IconFont } };
        a.Click += (_, _) => OpenModal(day, null);
        var v = new MenuItem { Header = "View day details", Icon = new TextBlock { Text = "\uE8F4", FontFamily = Ui.IconFont } };
        v.Click += (_, _) => Select(day);
        m.Items.Add(a); m.Items.Add(v);
        m.IsOpen = true;
    }

    private void RenderSelected()
    {
        _selEvents.Children.Clear();
        if (_selected is not { } d)
        {
            _selDate.Text = "Select a date"; _selSub.Text = "Choose any day from the calendar.";
            _selEvents.Children.Add(Empty("No date selected."));
            return;
        }
        _selDate.Text = d.ToString("d MMMM yyyy");
        var holiday = HolidayOn(d); var notes = NotesOn(d);
        _selSub.Text = string.Join(" · ", new[] { d.ToString("dddd"), holiday, notes.Count > 0 ? $"{notes.Count} saved note{(notes.Count == 1 ? "" : "s")}" : "No notes" }.Where(x => !string.IsNullOrEmpty(x)));
        if (holiday != null) _selEvents.Children.Add(Event("ShellAmber", holiday, "Sri Lanka holiday / observance", "", null));
        foreach (var n in notes) _selEvents.Children.Add(Event(CalendarNotes.TypeColor(n.Type), n.Title, $"{CalendarNotes.TypeName(n.Type)} · {n.Day:d MMM}", n.Details, n));
        if (holiday == null && notes.Count == 0) _selEvents.Children.Add(Empty("Nothing noted for this day."));
    }

    private void RenderUpcoming()
    {
        _upcoming.Children.Clear();
        _noteCount.Text = $"{_notes.Count} SAVED";
        var up = _notes.Where(n => n.Day >= DateTime.Today).OrderBy(n => n.Date).Take(6).ToList();
        if (up.Count == 0) _upcoming.Children.Add(Empty("No upcoming notes. Right-click a day to add one."));
        foreach (var n in up) _upcoming.Children.Add(Event(CalendarNotes.TypeColor(n.Type), n.Title, $"{CalendarNotes.TypeName(n.Type)} · {n.Day:d MMM yyyy}", n.Details, n));
    }

    private void RenderHolidays()
    {
        _holidayList.Children.Clear();
        var list = Holidays.Where(h => h.Key.StartsWith(_year + "-")).OrderBy(h => h.Key).ToList();
        if (list.Count == 0) { _holidayList.Children.Add(Empty($"No holiday list for {_year} yet.")); return; }
        foreach (var (date, name) in list)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            var dt = T(DateTime.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("dd MMM"), 10.5, "ShellAmber", FontWeights.SemiBold);
            dt.Width = 52; DockPanel.SetDock(dt, Dock.Left);
            row.Children.Add(dt);
            var nm = T(name, 10.5, "ShellMuted"); nm.TextAlignment = TextAlignment.Right; nm.TextWrapping = TextWrapping.Wrap; nm.TextTrimming = TextTrimming.None;
            row.Children.Add(nm);
            _holidayList.Children.Add(row);
        }
    }

    private static Border Empty(string text)
    {
        var t = T(text, 11, "ShellFaint"); t.TextAlignment = TextAlignment.Center; t.TextWrapping = TextWrapping.Wrap;
        var b = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(8, 12, 8, 12), Child = t };
        b.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        return b;
    }

    private Border Event(string colorKey, string title, string meta, string details, CalendarNote? note)
    {
        var mark = new Border { Width = 5, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 1, 9, 1) };
        mark.SetResourceReference(Border.BackgroundProperty, colorKey);
        var body = new StackPanel();
        var tt = T(title, 11.5, "ShellText", FontWeights.SemiBold); tt.TextWrapping = TextWrapping.Wrap; tt.TextTrimming = TextTrimming.None;
        body.Children.Add(tt);
        body.Children.Add(T(meta, 10, "ShellFaint"));
        if (details.Length > 0) { var dd = T(details, 10.5, "ShellMuted"); dd.TextWrapping = TextWrapping.Wrap; dd.TextTrimming = TextTrimming.None; dd.Margin = new Thickness(0, 4, 0, 0); body.Children.Add(dd); }
        var row = new DockPanel();
        if (note != null)
        {
            var edit = new Button { Content = "Edit", FontSize = 10.5, VerticalAlignment = VerticalAlignment.Top, ToolTip = "Edit note" };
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

    internal void OpenModal(DateTime day, CalendarNote? note)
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
        _mTitle = new TextBox { Text = note?.Title ?? "", MaxLength = 70, Height = 32 }; _mTitle.SetResourceReference(StyleProperty, "ShellTextBox");
        Ui.SetHint(_mTitle, "e.g. Power cut - factory closed");
        _mType = new ComboBox { ItemsSource = CalendarNotes.Types.Select(t => t.Name).ToList(), Height = 32 };
        _mType.SetResourceReference(StyleProperty, "ShellCombo");
        _mType.SelectedIndex = Math.Max(0, Array.FindIndex(CalendarNotes.Types, t => t.Key == (note?.Type ?? "power")));
        _mDetails = new TextBox { Text = note?.Details ?? "", MaxLength = 500, Height = 80, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        _mDetails.SetResourceReference(StyleProperty, "ShellMultiBox");
        Ui.SetHint(_mDetails, "Timing, affected sections or other useful details");
        st.Children.Add(Field("DATE", _mDate));
        st.Children.Add(Field("TITLE", _mTitle));
        st.Children.Add(Field("CATEGORY", _mType));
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
        Dispatcher.BeginInvoke(() => _mTitle.Focus(), System.Windows.Threading.DispatcherPriority.Input);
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
        if (day.Year != _year) _year = day.Year;
        CloseModal();
        Refresh();
        return true;
    }
    private void SaveModal() => SaveModal(null, null, null);

    // ------------------------------------------------------------------ print (light, every month on one A4 landscape page)
    private void Print()
    {
        var dlg = new PrintDialog();
        try { dlg.PrintTicket.PageOrientation = System.Printing.PageOrientation.Landscape; } catch { }
        if (dlg.ShowDialog() != true) return;
        var w = dlg.PrintableAreaWidth; var h = dlg.PrintableAreaHeight;
        var sheet = PrintSheet();
        var box = new Viewbox { Width = w, Height = h, Child = sheet, Stretch = Stretch.Uniform };
        box.Measure(new Size(w, h)); box.Arrange(new Rect(0, 0, w, h)); box.UpdateLayout();
        dlg.PrintVisual(box, $"PromoSys calendar {_year}");
    }

    /// <summary>The year on white for paper (4 x 3 months), holidays in amber, notes as a dot.</summary>
    internal FrameworkElement PrintSheet()
    {
        var ink = new SolidColorBrush(Color.FromRgb(0x14, 0x20, 0x2B)); var muted = new SolidColorBrush(Color.FromRgb(0x67, 0x75, 0x82));
        var hol = new SolidColorBrush(Color.FromRgb(0x8A, 0x5B, 0x00)); var red = new SolidColorBrush(Color.FromRgb(0xB4, 0x23, 0x18));
        var root = new StackPanel { Background = Brushes.White, Width = 1100 };
        root.Children.Add(new TextBlock { Text = $"Year calendar {_year}", FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = ink, Margin = new Thickness(10, 6, 0, 10) });
        var grid = new UniformGrid { Columns = 4 };
        for (int m = 1; m <= 12; m++)
        {
            var st = new StackPanel { Margin = new Thickness(10) };
            st.Children.Add(new TextBlock { Text = MonthNames[m - 1], FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = ink, Margin = new Thickness(0, 0, 0, 4) });
            var g = new UniformGrid { Columns = 7 };
            foreach (var wd in new[] { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" }) g.Children.Add(new TextBlock { Text = wd, FontSize = 8, FontWeight = FontWeights.Bold, Foreground = muted, TextAlignment = TextAlignment.Center });
            var first = new DateTime(_year, m, 1);
            for (int i = 0; i < (int)first.DayOfWeek; i++) g.Children.Add(new TextBlock());
            for (int d = 1; d <= DateTime.DaysInMonth(_year, m); d++)
            {
                var day = new DateTime(_year, m, d);
                var h = HolidayOn(day);
                g.Children.Add(new TextBlock
                {
                    Text = d + (NotesOn(day).Count > 0 ? "•" : ""), FontSize = 10, TextAlignment = TextAlignment.Center, Padding = new Thickness(0, 2, 0, 2),
                    Foreground = h != null ? hol : day.DayOfWeek == DayOfWeek.Sunday ? red : ink, FontWeight = h != null ? FontWeights.Bold : FontWeights.Normal,
                    Background = h != null ? new SolidColorBrush(Color.FromRgb(0xFF, 0xF5, 0xDE)) : Brushes.Transparent, ToolTip = h,
                });
            }
            st.Children.Add(g);
            grid.Children.Add(new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0xCF, 0xD6, 0xDD)), BorderThickness = new Thickness(0.8), Margin = new Thickness(4), Child = st });
        }
        root.Children.Add(grid);
        return root;
    }
}

/// <summary>A small round dot (legend, notes).</summary>
internal sealed class CalDot : System.Windows.Shapes.Shape
{
    private readonly double _d;
    public CalDot(double d) { _d = d; Width = d; Height = d; VerticalAlignment = VerticalAlignment.Center; }
    protected override Geometry DefiningGeometry => new EllipseGeometry(new Point(_d / 2, _d / 2), _d / 2, _d / 2);
}
