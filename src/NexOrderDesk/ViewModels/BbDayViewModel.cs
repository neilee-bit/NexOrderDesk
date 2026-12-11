using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Core.BuildBrain;
namespace NexOrderDesk.ViewModels;

/// <summary>One department on the chosen day (the day breakdown).</summary>
public sealed class BbDeptRow
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public bool Configured { get; init; }
    public bool NotConfigured => !Configured;
    public double ScheduledHours { get; init; }
    public double RemainingHours { get; init; }
    public double AvailableHours { get; init; }
    public double Utilization { get; init; }
    public string Level { get; init; } = "none";
    public int AtSection { get; init; }
    public int Waiting { get; init; }
    public string ExpectedDone { get; init; } = "";
    public string Units { get; init; } = "";
    public bool HasUnits => Units.Length > 0;
    public string Note { get; init; } = "";
    public bool HasNote => Note.Length > 0;
    public string UtilText => !Configured ? "Not set up" : ScheduledHours <= 0.01 ? "0%" : Utilization >= 999 ? "No capacity" : $"{Utilization:0}%";
    public string ScheduledText => $"{ScheduledHours:0.#} h";
    public string RemainingText => $"{RemainingHours:0.#} h";
    public string AvailableText => $"{AvailableHours:0.#} h";
    public Brush LevelBrush => BbColors.Solid(Level);
    public Brush LevelFill => BbColors.Fill(Level);
    /// <summary>0..1 for the bar (capped).</summary>
    public double BarValue => Math.Min(1.0, Utilization / 100.0);
    public string LevelName => !Configured ? "Not set up" : ScheduledHours <= 0.01 ? "No active jobs" : BbColors.Name(Level);
}

/// <summary>v0.6.14 one department's line in a day's production overview ("Printing: 2 orders").</summary>
public sealed class BbDeptCount
{
    public string Name { get; init; } = "";
    public int Orders { get; init; }
    public string Level { get; init; } = "none";
    public string Status { get; init; } = "";
    public string Text => $"{Orders} order{(Orders == 1 ? "" : "s")}";
    public Brush LevelBrush => BbColors.Solid(Level);
}

/// <summary>An order scheduled on the chosen day: "#1305 – Sea Light 2 – T-Shirt – 60 pcs", where it is, when it is due.</summary>
public sealed class BbDayOrderRow
{
    public BbOrderPlan Plan { get; init; } = null!;
    public DateTime Today { get; init; } = DateTime.Today;
    public string NumberText => Plan.Order.NumberText;
    public string Title => Plan.Order.Title;
    public string Customer => Plan.Order.Customer;
    public string Line => $"{NumberText} – {Title} – {Plan.Order.Work.GarmentText} – {Plan.Order.Work.PiecesText}";
    public string WorkText { get; init; } = "";
    public string Status => BbSimple.Status(Plan, Today);
    public string RiskName => Status;
    public Brush RiskBrush => BbColors.Solid(BbSimple.StatusLevel(Status));
    public string Reason => Plan.Reasons.FirstOrDefault() ?? "";
    public string StageText => Plan.Current is { } c ? "Now at " + Workflow.NameOf(c.Stage) : Plan.Risk == "done" ? "Production done" : "";
    public string DeliveryText => Plan.Order.DeliveryDate is { } d ? $"Due {d:ddd dd MMM}" : "No delivery date";
    public string Summary => Plan.Order.Work.Summary;
}

/// <summary>Delivery-risk colours.</summary>
public static class BbRisk
{
    public static Brush Brush(string risk) => risk switch
    {
        "critical" => BbColors.Solid("over"), "rush" => BbColors.Solid("full"), "busy" => BbColors.Solid("high"), "done" => BbColors.Solid("none"), _ => BbColors.Solid("low"),
    };
}

/// <summary>
/// v0.6.14 a calendar day in plain words: how many orders are scheduled, how many in each department, and the orders
/// (each with its department, due date and a simple status). Click an order for its Order Progress page. The technical
/// figures (hours, capacity, pressing units) are only in the Admin's "View details".
/// </summary>
public sealed class BbDayViewModel : ObservableObject
{
    private bool _showDetails;

    public BbDayViewModel(BbPlan plan, DateTime date, string deptFilter, Action<string>? openOrder)
    {
        Date = date.Date;
        var cal = plan.Calendar;
        OpenOrderCommand = new RelayCommand(p => { if (p is BbDayOrderRow r) openOrder?.Invoke(r.Plan.Order.Id); });
        ToggleDetailsCommand = new RelayCommand(_ => ShowDetails = !ShowDetails);
        Closed = !cal.IsWorkingDay(Date);
        var (util, dept, _) = plan.Heat(Date, deptFilter.Length > 0 ? deptFilter : null);
        Level = Closed || Date < plan.Today ? "none" : plan.Config.Thresholds.Level(util);
        Utilization = util;
        Bottleneck = dept;
        var scheduled = Closed || Date < plan.Today ? new List<BbOrderPlan>() : plan.OrdersOn(Date, deptFilter.Length > 0 ? deptFilter : null);
        if (Level == "none" && scheduled.Count > 0) Level = "low";
        Count = scheduled.Count;

        foreach (var (key, name, stage) in BbConfig.DeptOrder)
        {
            var cfgDept = plan.Config.Dept(key);
            bool configured = cfgDept?.Configured ?? false;
            var day = plan.Day(key, Date);
            int orders = day.Work.Where(w => w.Minutes > 0.01).Select(w => w.Order).Distinct().Count();
            string lvl = configured && !Closed && Date >= plan.Today ? plan.Config.Thresholds.Level(day.Utilization) : "none";
            if (orders > 0 && (deptFilter.Length == 0 || deptFilter == key))
                Overview.Add(new BbDeptCount { Name = name, Orders = orders, Level = lvl == "none" ? "low" : lvl, Status = BbSimple.LevelName(lvl) });

            // ---- Admin details (technical)
            var stagesToday = day.Work.Select(w => w.Stage).Distinct().ToList();
            double remaining = stagesToday.Sum(s => s.Minutes);
            int at = plan.Orders.Count(o => o.Current?.Dept == key);
            int waiting = day.Work.Select(w => w.Order).Distinct().Count(o => o.Current != null && o.Current.Dept != key);
            var done = stagesToday.Where(s => s.SimEnd != null).Select(s => s.SimEnd!.Value).DefaultIfEmpty().Max();
            string note = !configured ? (key == "embroidery" ? "Enter the embroidery machines, heads and speed in Admin → Build Brain." : "Not set up in Admin → Build Brain.")
                : day.Load - day.Capacity >= 6 ? BbSimple.DeptSentence(plan, key, Date) : "";
            Departments.Add(new BbDeptRow
            {
                Key = key, Name = name, Configured = configured, ScheduledHours = day.Load / 60, RemainingHours = remaining / 60, AvailableHours = day.Capacity / 60,
                Utilization = day.Utilization, Level = lvl, AtSection = at, Waiting = waiting, ExpectedDone = done == default ? "-" : done.ToString("ddd dd MMM"), Note = note,
                Units = key == "pressing" ? $"{plan.PressUnits(day.Load):0} of {plan.PressUnits(day.Capacity):0} pressing units" : "",
            });
        }

        foreach (var op in scheduled.OrderBy(o => o.Risk switch { "critical" => 0, "rush" => 1, "busy" => 2, _ => 3 }).ThenBy(o => o.Priority))
            Orders.Add(new BbDayOrderRow { Plan = op, Today = plan.Today });
        foreach (var op in plan.Orders.Where(o => o.Order.DeliveryDate == Date && !scheduled.Contains(o)))
            Deliveries.Add(new BbDayOrderRow { Plan = op, Today = plan.Today });
    }

    public DateTime Date { get; }
    public string Title => Date.ToString("dddd, d MMMM");
    public bool Closed { get; }
    public double Utilization { get; }
    public string Bottleneck { get; }
    public string Level { get; }
    public int Count { get; }
    public Brush LevelBrush => BbColors.Solid(Level);
    public string CountText => Closed ? "Not a working day" : Count == 0 ? "No orders scheduled" : $"{Count} order{(Count == 1 ? "" : "s")} scheduled";
    public string Summary => Closed ? "" : Level == "none" ? "" : BbColors.Name(Level);
    public bool HasSummary => Summary.Length > 0;
    public List<BbDeptCount> Overview { get; } = new();
    public bool HasOverview => Overview.Count > 0;
    public List<BbDeptRow> Departments { get; } = new();
    public List<BbDayOrderRow> Orders { get; } = new();
    public List<BbDayOrderRow> Deliveries { get; } = new();
    public bool HasOrders => Orders.Count > 0;
    public bool HasDeliveries => Deliveries.Count > 0;
    public string DeliveriesTitle => $"Also due this day ({Deliveries.Count})";
    /// <summary>Only the Admin sees the technical details.</summary>
    public bool CanSeeDetails => AppSession.IsAdmin;
    public bool ShowDetails { get => _showDetails; set => Set(ref _showDetails, value); }
    public ICommand OpenOrderCommand { get; }
    public ICommand ToggleDetailsCommand { get; }
}
