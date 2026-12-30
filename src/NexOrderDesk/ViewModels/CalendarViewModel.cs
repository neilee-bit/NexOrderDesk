using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Core.BuildBrain;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>v0.6.13 the thermal colours of the production workload heatmap (readable in day and night mode).</summary>
public static class BbColors
{
    /// <summary>Night keeps the original colours. v0.7.2 day uses deeper tones of the same colours so every level stands
    /// out from the white cards (3:1 for the day edges and badges).</summary>
    public static string Hex(string level) => Core.ShellTheme.IsDark
        ? level switch { "low" => "#3B82F6", "moderate" => "#14B8A6", "high" => "#EAB308", "full" => "#F97316", "over" => "#EF4444", _ => "#8B8B8B" }
        : level switch { "low" => "#2563EB", "moderate" => "#0F8A7E", "high" => "#B7860B", "full" => "#D9590F", "over" => "#DC2626", _ => "#8B8B8B" };
    public static Brush Edge(string level) => level == "none" ? Brushes.Transparent : Make(Hex(level), 0xFF);
    public static Brush Fill(string level) => level switch
    {
        "none" => Brushes.Transparent, "low" => Make(Hex(level), 0x33), "moderate" => Make(Hex(level), 0x3D),
        "high" => Make(Hex(level), 0x47), "full" => Make(Hex(level), 0x52), _ => Make(Hex(level), 0x5C),
    };
    public static Brush Solid(string level) => Make(Hex(level), 0xFF);
    /// <summary>v0.6.14 plain names (no percentages): No work · Light · Normal · Busy · Very busy · Over capacity.</summary>
    public static string Name(string level) => BbSimple.LevelName(level);
    private static Brush Make(string hex, byte alpha)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); b.Freeze(); return b;
    }
}

/// <summary>A day of the month grid: the number of orders scheduled that day, coloured by how busy production is (Build Brain).</summary>
public sealed class DayCell
{
    public DateTime Date { get; init; }
    public bool InMonth { get; init; }
    public bool IsToday => Date == DateTime.Today;
    public bool IsSunday => Date.DayOfWeek == DayOfWeek.Sunday;
    public string DayText => Date.Day.ToString();
    /// <summary>1.0.3 the chosen day (week strip and month grid show the same one).</summary>
    public bool IsSelected { get; init; }
    public string DayName => Date.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture).ToUpperInvariant();
    public int Tasks { get; init; }
    public bool HasTasks => Tasks > 0;
    /// <summary>Utilization of the busiest department (%).</summary>
    public double Utilization { get; init; }
    public string Dept { get; init; } = "";
    public double LoadHours { get; init; }
    /// <summary>none · low · moderate · high · full · over.</summary>
    public string Level { get; init; } = "none";
    public bool Closed { get; init; }
    public string Holiday { get; init; } = "";
    /// <summary>1.0.2 a Sri Lanka public holiday / Poya / observance (the number is yellow).</summary>
    public string SlHoliday { get; init; } = "";
    public bool IsHoliday => SlHoliday.Length > 0;
    public bool HasWork => Level != "none";
    /// <summary>v0.6.14 unique active orders scheduled on the day (the number shown in the day; never a percentage).</summary>
    public int Count { get; init; }
    public bool HasCount => Count > 0;
    public string CountText => Count > 99 ? "99+" : Count.ToString();
    /// <summary>Dark numbers on yellow / orange, white on the others (readable).</summary>
    /// <summary>v0.7.2 also dark on the night teal (white on it was too faint).</summary>
    public Brush BadgeFore => Level is "high" or "full" || (Level == "moderate" && Core.ShellTheme.IsDark) ? DarkInk : Brushes.White;
    private static readonly Brush DarkInk = MakeInk();
    private static Brush MakeInk() { var b = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A)); b.Freeze(); return b; }
    public Brush Fill => BbColors.Fill(Level);
    public Brush Edge => BbColors.Edge(Level);
    public string Tip { get; init; } = "";
}

/// <summary>A legend entry of the heatmap.</summary>
public sealed record HeatLegend(string Level, string Text)
{
    public Brush Swatch => BbColors.Solid(Level);
}

/// <summary>
/// v0.6.13 Home / Calendar: the production workload heatmap from Build Brain. Each working day is coloured by the most
/// heavily used department that day (outstanding scheduled minutes ÷ the department's available minutes), or by one
/// department when a filter is chosen. Grey: no outstanding work. Click a day for every department and the orders behind it.
/// </summary>
public sealed class CalendarViewModel : ObservableObject
{
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DayCell? _selected;
    private string _dept = "";
    private BbDayViewModel? _day;

    public CalendarViewModel()
    {
        PrevCommand = new RelayCommand(_ => Month = _month.AddMonths(-1));
        NextCommand = new RelayCommand(_ => Month = _month.AddMonths(1));
        TodayCommand = new RelayCommand(_ => { Month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); Select(DateTime.Today); });
        OpenDayCommand = new RelayCommand(p => { if (p is DayCell d) { Select(d.Date); DayOpened?.Invoke(d.Date); } });
        SelectDayCommand = new RelayCommand(p => { if (p is DayCell d) Select(d.Date); });
        // 1.0.3 the Home week strip
        PrevWeekCommand = new RelayCommand(_ => Select(SelectedDate.AddDays(-7)));
        NextWeekCommand = new RelayCommand(_ => Select(SelectedDate.AddDays(7)));
        Rebuild();
        // v0.7.2 the day colours differ from the night ones: rebuilt when day / night changes
        Core.ShellTheme.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(Rebuild));
    }

    /// <summary>Orders known to the app (deliveries of a day).</summary>
    public Func<IEnumerable<OrderRow>> Orders { get; set; } = () => Enumerable.Empty<OrderRow>();
    public Func<IEnumerable<TaskRow>> TaskRows { get; set; } = () => Enumerable.Empty<TaskRow>();
    /// <summary>Build Brain's current plan (null until loaded).</summary>
    public Func<BbPlan?> Plan { get; set; } = () => BuildBrainService.Instance.Plan;
    /// <summary>Click on a day: its department breakdown (the main window opens it).</summary>
    public Action<DateTime>? DayOpened { get; set; }
    /// <summary>Opens an order's Order Progress details.</summary>
    public Action<string>? OpenOrder { get; set; }

    public DateTime Month { get => _month; set { if (Set(ref _month, new DateTime(value.Year, value.Month, 1))) Rebuild(); } }
    public string MonthText => _month.ToString("MMMM yyyy");
    public string ClockText => DateTime.Now.ToString("hh:mm tt");
    public ObservableCollection<DayCell> Days { get; } = new();
    public static string[] WeekDays { get; } = { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" };
    public ObservableCollection<HeatLegend> Legend { get; } = new();

    // ---- department filter (Overall = the busiest department of each day)
    public static readonly MenuChoice[] DeptChoices = new[] { new MenuChoice("", "Overall (busiest department)", ""), new MenuChoice("-", "") }
        .Concat(BbConfig.DeptOrder.Select(d => new MenuChoice(d.Key, d.Name, ""))).ToArray();
    public string DeptFilter { get => _dept; set { if (!CanChooseDept && _deptChosen) return; _deptChosen = true; if (Set(ref _dept, value ?? "")) { OnPropertyChanged(nameof(DeptFilterText)); OnPropertyChanged(nameof(IsDeptFiltered)); OnPropertyChanged(nameof(DeptFilterTip)); Rebuild(); if (_selected != null) Select(_selected.Date); } } }
    public string DeptFilterText => _dept.Length == 0 ? "All departments" : BbConfig.DeptName(_dept);
    public bool IsLoaded => Plan() != null;
    public string StatusText => Plan() == null ? (BuildBrainService.Instance.Status is { Length: > 0 } s ? s : "Build Brain is loading the production plan…") : "";

    public DayCell? Selected { get => _selected; private set { Set(ref _selected, value); OnPropertyChanged(nameof(SelectedTitle)); } }
    public string SelectedTitle => _selected == null ? "" : _selected.Date.ToString("dddd, d MMMM");
    /// <summary>The chosen day's department breakdown.</summary>
    public BbDayViewModel? Day { get => _day; private set { Set(ref _day, value); OnPropertyChanged(nameof(HasDay)); } }
    public bool HasDay => _day != null;
    public ObservableCollection<ProgressItem> DayOrders { get; } = new();
    public bool HasDayOrders => DayOrders.Count > 0;

    public ICommand PrevCommand { get; }
    public ICommand NextCommand { get; }
    public ICommand TodayCommand { get; }
    public ICommand OpenDayCommand { get; }
    public ICommand SelectDayCommand { get; }
    public ICommand PrevWeekCommand { get; }
    public ICommand NextWeekCommand { get; }

    // ---- 1.0.3 the compact week strip (Home): the chosen day and its week, Monday to Sunday
    private DateTime _sel = DateTime.Today;
    public DateTime SelectedDate => _sel;
    public ObservableCollection<DayCell> Week { get; } = new();
    /// <summary>"DECEMBER 2026".</summary>
    public string SelectedMonthCaps => _sel.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture).ToUpperInvariant();
    /// <summary>"Wednesday, 30 December".</summary>
    public string SelectedBig => _sel.ToString("dddd, d MMMM", System.Globalization.CultureInfo.InvariantCulture);
    public bool SelectedIsToday => _sel == DateTime.Today;
    /// <summary>1.0.4 "Today", "Tomorrow", "In 3 days", "2 days ago".</summary>
    public string SelectedFromToday => FromToday(_sel, DateTime.Today);
    public static string FromToday(DateTime d, DateTime today)
    {
        int n = (d.Date - today.Date).Days;
        return n switch { 0 => "Today", 1 => "Tomorrow", -1 => "Yesterday", > 1 => $"In {n} days", _ => $"{-n} days ago" };
    }

    private DateTime _today = DateTime.Today;
    /// <summary>1.0.4 after midnight the chosen day moves on with today (it stayed on yesterday) and today's ring moves too.</summary>
    public void CheckNewDay()
    {
        var now = DateTime.Today;
        if (now == _today) return;
        var was = _today; _today = now;
        if (_sel == was) Select(now); else Rebuild();
    }
    /// <summary>The list under the calendar follows the chosen day.</summary>
    public string DayListTitle => _sel == DateTime.Today ? "Delivering today" : "Delivering " + _sel.ToString("ddd, MMM d", System.Globalization.CultureInfo.InvariantCulture);
    public string NoDeliveriesText => _sel == DateTime.Today ? "No deliveries today." : "No deliveries on this day.";
    public int DayOrderCount => DayOrders.Count;

    private void RebuildWeek()
    {
        var plan = Plan();
        var start = _sel.AddDays(-(((int)_sel.DayOfWeek + 6) % 7));
        var tasks = TaskRows().Where(t => !t.Done && t.DueDate != null).ToList();
        Week.Clear();
        for (int i = 0; i < 7; i++) { var d = start.AddDays(i); Week.Add(MakeCell(plan, d, true, tasks.Count(t => t.DueDate == d))); }
        foreach (var n in new[] { nameof(SelectedDate), nameof(SelectedMonthCaps), nameof(SelectedBig), nameof(SelectedIsToday), nameof(SelectedFromToday), nameof(DayListTitle), nameof(NoDeliveriesText) })
            OnPropertyChanged(n);
    }

    /// <summary>The orders of the chosen day again (the order list changed).</summary>
    public void RefreshDay()
    {
        if (DateTime.Today != _today) { CheckNewDay(); return; }
        DayOrders.Clear();
        foreach (var i in OrdersOn(_sel)) DayOrders.Add(i);
        OnPropertyChanged(nameof(HasDayOrders)); OnPropertyChanged(nameof(DayOrderCount));
    }

    private bool _deptChosen;
    /// <summary>v0.6.15 only the Admin / office roles switch departments; a department employee always sees their own section.</summary>
    public bool CanChooseDept => AppSession.User?.IsDeptWorker != true;
    public bool IsDeptFiltered => _dept.Length > 0;
    public string DeptFilterTip => "Department: " + DeptFilterText;
    public async Task LoadAsync()
    {
        OwnDept();
        await BuildBrainService.Instance.EnsureAsync(30); Rebuild(); if (_selected != null) Select(_selected.Date);
    }

    /// <summary>v0.6.15 a department employee sees only their own section (no switching).</summary>
    private void OwnDept()
    {
        if (!_deptChosen && AppSession.User is { IsDeptWorker: true } u && BbConfig.DeptOrder.FirstOrDefault(d => u.HasStage(d.Stage)).Key is { } mine)
        { _deptChosen = true; _dept = mine; foreach (var n in new[] { nameof(DeptFilter), nameof(DeptFilterText), nameof(IsDeptFiltered), nameof(DeptFilterTip), nameof(CanChooseDept) }) OnPropertyChanged(n); }
    }

    public void Rebuild()
    {
        OwnDept();
        var plan = Plan();
        var first = _month;
        int offset = ((int)first.DayOfWeek + 6) % 7;                    // Monday = 0
        var start = first.AddDays(-offset);
        var tasks = TaskRows().Where(t => !t.Done && t.DueDate != null).ToList();
        Days.Clear();
        for (int i = 0; i < 42; i++)
        {
            var d = start.AddDays(i);
            if (i >= 35 && d.Month != first.Month) break;               // 5 rows when the month fits
            Days.Add(MakeCell(plan, d, d.Month == first.Month, tasks.Count(t => t.DueDate == d)));
        }
        Legend.Clear();
        foreach (var l in new[] { "none", "low", "moderate", "high", "full", "over" }) Legend.Add(new(l, BbColors.Name(l)));
        OnPropertyChanged(nameof(MonthText)); OnPropertyChanged(nameof(ClockText)); OnPropertyChanged(nameof(IsLoaded)); OnPropertyChanged(nameof(StatusText));
        RebuildWeek();
    }

    private DayCell MakeCell(BbPlan? plan, DateTime d, bool inMonth, int tasks)
    {
        var sl = Views.CalendarPage.HolidayOn(d) ?? "";
        if (plan == null) return new DayCell { IsSelected = d == _sel, Date = d, InMonth = inMonth, Tasks = tasks, SlHoliday = sl, Tip = d.ToString("dddd d MMMM") + (sl.Length > 0 ? "\n" + sl : "") };
        var cal = plan.Calendar;
        bool closed = !cal.IsWorkingDay(d);
        var (util, dept, load) = plan.Heat(d, _dept.Length > 0 ? _dept : null);
        string level = closed || d < plan.Today ? "none" : plan.Config.Thresholds.Level(util);
        if (level == "none" && !closed && d >= plan.Today && plan.OrdersOn(d, _dept.Length > 0 ? _dept : null).Count > 0) level = "low";
        int count = closed || d < plan.Today ? 0 : plan.OrdersOn(d, _dept.Length > 0 ? _dept : null).Count;
        string tip;
        if (closed) tip = $"{d:dddd d MMMM}\n{(cal.HolidayName(d) is { Length: > 0 } h ? h : "Not a working day")}";
        else if (count == 0) tip = $"{d:dddd d MMMM}\nNo outstanding work" + (_dept.Length > 0 ? $" in {BbConfig.DeptName(_dept)}" : "");
        else tip = $"{d:dddd d MMMM}\n{count} order{(count == 1 ? "" : "s")} scheduled · {BbColors.Name(level)}\nClick to see them";
        if (sl.Length > 0 && !tip.Contains(sl)) tip = tip.Insert(tip.IndexOf('\n') < 0 ? tip.Length : tip.IndexOf('\n'), "\n" + sl);
        return new DayCell
        {
            IsSelected = d == _sel,
            Date = d, InMonth = inMonth, Tasks = tasks, Count = count, Utilization = util, Dept = dept, LoadHours = load / 60, Level = level, Closed = closed,
            Holiday = cal.HolidayName(d), SlHoliday = sl, Tip = tip,
        };
    }

    /// <summary>The orders to deliver on a day, with the section holding each one.</summary>
    public List<ProgressItem> OrdersOn(DateTime day) =>
        Orders().Where(o => o.Status == "approved" && o.DeliveryDate == day.Date)
                .Select(o => new ProgressItem(o, AppSession.User, DateTime.Today))
                .OrderBy(i => i.Row.IsCompleted).ThenBy(i => i.StageNumber).ToList();

    /// <summary>1.0.2 one day's cell for the big calendar (any month).</summary>
    public DayCell CellFor(DateTime day) => MakeCell(Plan(), day.Date, true, TaskRows().Count(t => !t.Done && t.DueDate == day.Date));

    public void Select(DateTime day)
    {
        // 1.0.3 one chosen day for the week strip and the month grid (the month follows it)
        _sel = day.Date;
        if (_month != new DateTime(_sel.Year, _sel.Month, 1)) Month = _sel; else Rebuild();
        Selected = Days.FirstOrDefault(d => d.Date == day.Date) ?? new DayCell { Date = day.Date };
        DayOrders.Clear();
        foreach (var i in OrdersOn(day)) DayOrders.Add(i);
        OnPropertyChanged(nameof(HasDayOrders)); OnPropertyChanged(nameof(DayOrderCount));
        Day = Plan() is { } p ? new BbDayViewModel(p, day.Date, _dept, OpenOrder) : null;
    }
}
