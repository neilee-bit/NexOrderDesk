using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.ViewModels;

/// <summary>A day of the month grid.</summary>
public sealed class DayCell
{
    public DateTime Date { get; init; }
    public bool InMonth { get; init; }
    public bool IsToday => Date == DateTime.Today;
    public bool IsSunday => Date.DayOfWeek == DayOfWeek.Sunday;
    public string DayText => Date.Day.ToString();
    public int Due { get; init; }
    public int Pending { get; init; }
    public int Done => Due - Pending;
    public int Tasks { get; init; }
    public bool HasTasks => Tasks > 0;
    public bool HasOrders => Due > 0;
    /// <summary>none · done (all finished) · ok (1-3 still open, ahead of time) · warn (1-3 open, due today or soon) · danger (more than 3 open, or late).</summary>
    public string Level { get; init; } = "none";
    public Brush Fill => Level switch
    {
        "done" => Brush("#263FB950"), "ok" => Brush("#26F5B841"), "warn" => Brush("#40F5B841"), "danger" => Brush("#4DF85149"), _ => Brushes.Transparent,
    };
    public Brush Edge => Level switch
    {
        "done" => Brush("#3FB950"), "ok" => Brush("#99F5B841"), "warn" => Brush("#F5B841"), "danger" => Brush("#F85149"), _ => Brushes.Transparent,
    };
    public string Tip => Due == 0 && Tasks == 0 ? Date.ToString("dddd d MMMM") :
        $"{Date:dddd d MMMM}\n{Due} order(s) to deliver · {Pending} not finished" + (Tasks > 0 ? $"\n{Tasks} task(s) due" : "") + "\nDouble-click to see the orders";
    private static Brush Brush(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
}

/// <summary>
/// v0.6 delivery calendar (Monday first, Sunday in red). Every day shows how many orders must be delivered and how many are
/// still in production: green = all done, amber = a few open, red = more than 3 open or late. Double-click a day for the list.
/// </summary>
public sealed class CalendarViewModel : ObservableObject
{
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DayCell? _selected;

    public CalendarViewModel()
    {
        PrevCommand = new RelayCommand(_ => Month = _month.AddMonths(-1));
        NextCommand = new RelayCommand(_ => Month = _month.AddMonths(1));
        TodayCommand = new RelayCommand(_ => { Month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); Select(DateTime.Today); });
        OpenDayCommand = new RelayCommand(p => { if (p is DayCell d) { Select(d.Date); DayOpened?.Invoke(d.Date); } });
        SelectDayCommand = new RelayCommand(p => { if (p is DayCell d) Select(d.Date); });
        Rebuild();
    }

    /// <summary>Orders known to the app (set by the main window: approved orders in production / done, or own orders).</summary>
    public Func<IEnumerable<OrderRow>> Orders { get; set; } = () => Enumerable.Empty<OrderRow>();
    public Func<IEnumerable<TaskRow>> TaskRows { get; set; } = () => Enumerable.Empty<TaskRow>();
    /// <summary>Double-click: the day's orders (the main window opens the list).</summary>
    public Action<DateTime>? DayOpened { get; set; }

    public DateTime Month { get => _month; set { if (Set(ref _month, new DateTime(value.Year, value.Month, 1))) Rebuild(); } }
    public string MonthText => _month.ToString("MMMM yyyy");
    public string ClockText => DateTime.Now.ToString("hh:mm tt");
    public ObservableCollection<DayCell> Days { get; } = new();
    public static string[] WeekDays { get; } = { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" };

    public DayCell? Selected { get => _selected; private set { Set(ref _selected, value); OnPropertyChanged(nameof(SelectedTitle)); } }
    public string SelectedTitle => _selected == null ? "" : _selected.Date.ToString("dddd, d MMMM");
    public ObservableCollection<ProgressItem> DayOrders { get; } = new();
    public bool HasDayOrders => DayOrders.Count > 0;

    public ICommand PrevCommand { get; }
    public ICommand NextCommand { get; }
    public ICommand TodayCommand { get; }
    public ICommand OpenDayCommand { get; }
    public ICommand SelectDayCommand { get; }

    public Task LoadAsync() { Rebuild(); if (_selected != null) Select(_selected.Date); return Task.CompletedTask; }

    public void Rebuild()
    {
        var first = _month;
        int offset = ((int)first.DayOfWeek + 6) % 7;                    // Monday = 0
        var start = first.AddDays(-offset);
        var orders = Orders().Where(o => o.DeliveryDate != null && o.Status == "approved").ToList();
        var tasks = TaskRows().Where(t => !t.Done && t.DueDate != null).ToList();
        Days.Clear();
        for (int i = 0; i < 42; i++)
        {
            var d = start.AddDays(i);
            if (i >= 35 && d.Month != first.Month) break;               // 5 rows when the month fits
            var due = orders.Where(o => o.DeliveryDate == d).ToList();
            int pending = due.Count(o => !o.IsCompleted);
            string level = due.Count == 0 ? "none"
                : pending == 0 ? "done"
                : pending > 3 || d < DateTime.Today ? "danger"
                : d <= DateTime.Today.AddDays(2) ? "warn" : "ok";
            Days.Add(new DayCell { Date = d, InMonth = d.Month == first.Month, Due = due.Count, Pending = pending, Level = level,
                                   Tasks = tasks.Count(t => t.DueDate == d) });
        }
        OnPropertyChanged(nameof(MonthText)); OnPropertyChanged(nameof(ClockText));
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
    }
}
