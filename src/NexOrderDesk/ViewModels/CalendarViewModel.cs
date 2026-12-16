using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Core.BuildBrain;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>
/// v0.6.13 the thermal colours of the production workload heatmap. v0.7.1 a balanced set for each theme: in day mode a little
/// deeper (so the edges and badges stand out on ivory), in night mode a little softer (no glare on graphite). The levels keep
/// their order Light (blue) → Normal (teal) → Busy (yellow) → Very busy (orange) → Over capacity (red); No work stays grey.
/// </summary>
public static class BbColors
{
    public static string Hex(string level) => Core.ShellTheme.IsDark
        ? level switch { "low" => "#5B95E0", "moderate" => "#33B3A3", "high" => "#DDB43E", "full" => "#E8894A", "over" => "#E5605B", _ => "#7D8590" }
        : level switch { "low" => "#3B76D1", "moderate" => "#14907F", "high" => "#C99300", "full" => "#DB6A1C", "over" => "#D33A36", _ => "#9A938A" };
    public static Brush Edge(string level) => level == "none" ? Brushes.Transparent : Make(Hex(level), 0xFF);
    public static Brush Fill(string level)
    {
        bool dark = Core.ShellTheme.IsDark;
        return level switch
        {
            "none" => Brushes.Transparent, "low" => Make(Hex(level), dark ? (byte)0x2E : (byte)0x24), "moderate" => Make(Hex(level), dark ? (byte)0x38 : (byte)0x2A),
            "high" => Make(Hex(level), dark ? (byte)0x40 : (byte)0x33), "full" => Make(Hex(level), dark ? (byte)0x4A : (byte)0x38), _ => Make(Hex(level), dark ? (byte)0x55 : (byte)0x40),
        };
    }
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
    public bool HasWork => Level != "none";
    /// <summary>v0.6.14 unique active orders scheduled on the day (the number shown in the day; never a percentage).</summary>
    public int Count { get; init; }
    public bool HasCount => Count > 0;
    public string CountText => Count > 99 ? "99+" : Count.ToString();
    /// <summary>v0.7.1 night: dark numbers on every level (the softer colours); day: dark on yellow / orange, white on the others.</summary>
    public Brush BadgeFore => Core.ShellTheme.IsDark || Level is "high" or "full" ? DarkInk : Brushes.White;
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
        Rebuild();
        // v0.7.1 the heatmap colours belong to the theme: rebuilt when day / night changes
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
    }

    private DayCell MakeCell(BbPlan? plan, DateTime d, bool inMonth, int tasks)
    {
        if (plan == null) return new DayCell { Date = d, InMonth = inMonth, Tasks = tasks, Tip = d.ToString("dddd d MMMM") };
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
        return new DayCell
        {
            Date = d, InMonth = inMonth, Tasks = tasks, Count = count, Utilization = util, Dept = dept, LoadHours = load / 60, Level = level, Closed = closed,
            Holiday = cal.HolidayName(d), Tip = tip,
        };
    }

    /// <summary>The orders to deliver on a day, with the section holding each one.</summary>
    public List<ProgressItem> OrdersOn(DateTime day) =>
        Orders().Where(o => o.Status == "approved" && o.DeliveryDate == day.Date)
                .Select(o => new ProgressItem(o, AppSession.User, DateTime.Today))
                .OrderBy(i => i.Row.IsCompleted).ThenBy(i => i.StageNumber).ToList();

    public void Select(DateTime day)
    {
        Selected = Days.FirstOrDefault(d => d.Date == day.Date) ?? new DayCell { Date = day.Date };
        DayOrders.Clear();
        foreach (var i in OrdersOn(day)) DayOrders.Add(i);
        OnPropertyChanged(nameof(HasDayOrders));
        Day = Plan() is { } p ? new BbDayViewModel(p, day.Date, _dept, OpenOrder) : null;
    }
}
