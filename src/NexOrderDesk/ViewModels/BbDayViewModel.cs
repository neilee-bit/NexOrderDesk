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
    public string LevelName => BbColors.Name(Level);
}

/// <summary>An order behind the chosen day's work.</summary>
public sealed class BbDayOrderRow
{
    public BbOrderPlan Plan { get; init; } = null!;
    public string NumberText => Plan.Order.NumberText;
    public string Title => Plan.Order.Title;
    public string Customer => Plan.Order.Customer;
    public string WorkText { get; init; } = "";
    public string RiskName => Plan.RiskName;
    public Brush RiskBrush => BbRisk.Brush(Plan.Risk);
    public string Reason => Plan.Reasons.FirstOrDefault() ?? "";
    public string StageText => Plan.Current is { } c ? "Now at " + Workflow.NameOf(c.Stage) : "";
    public string DeliveryText => Plan.Order.DeliveryDate is { } d ? $"Delivery {d:ddd dd MMM}" : "No delivery date";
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
/// v0.6.13 the department breakdown of one day (click a calendar day): for each department the scheduled, remaining and
/// available hours, the utilization, the orders at the section and coming to it, the expected completion - and the orders
/// behind the work (click one for its Order Progress details).
/// </summary>
public sealed class BbDayViewModel : ObservableObject
{
    public BbDayViewModel(BbPlan plan, DateTime date, string deptFilter, Action<string>? openOrder)
    {
        Date = date.Date;
        var cal = plan.Calendar;
        OpenOrderCommand = new RelayCommand(p => { if (p is BbDayOrderRow r) openOrder?.Invoke(r.Plan.Order.Id); });
        Closed = !cal.IsWorkingDay(Date);
        var (util, dept, _) = plan.Heat(Date, deptFilter.Length > 0 ? deptFilter : null);
        Level = Closed || Date < plan.Today ? "none" : plan.Config.Thresholds.Level(util);
        Utilization = util;
        Bottleneck = dept;

        foreach (var (key, name, stage) in BbConfig.DeptOrder)
        {
            var cfgDept = plan.Config.Dept(key);
            bool configured = cfgDept?.Configured ?? false;
            var day = plan.Day(key, Date);
            var stagesToday = day.Work.Select(w => w.Stage).Distinct().ToList();
            double remaining = stagesToday.Sum(s => s.Minutes);
            int at = plan.Orders.Count(o => o.Current?.Dept == key);
            int waiting = day.Work.Select(w => w.Order).Distinct().Count(o => o.Current != null && o.Current.Dept != key);
            var done = stagesToday.Where(s => s.SimEnd != null).Select(s => s.SimEnd!.Value).DefaultIfEmpty().Max();
            string note = !configured ? (key == "embroidery" ? "Enter the embroidery machines, heads and speed in Build Brain settings." : "Not set up in Build Brain settings.")
                : day.Load > day.Capacity + 0.5 ? $"Short by {(day.Load - day.Capacity) / 60:0.#} h - move work, add overtime or people."
                : "";
            Departments.Add(new BbDeptRow
            {
                Key = key, Name = name, Configured = configured, ScheduledHours = day.Load / 60, RemainingHours = remaining / 60, AvailableHours = day.Capacity / 60,
                Utilization = day.Utilization, Level = configured && !Closed && Date >= plan.Today ? plan.Config.Thresholds.Level(day.Utilization) : "none",
                AtSection = at, Waiting = waiting, ExpectedDone = done == default ? "-" : done.ToString("ddd dd MMM"), Note = note,
            });
        }

        var work = plan.Days.Values.Where(d => d.Date == Date).SelectMany(d => d.Work)
            .Where(w => deptFilter.Length == 0 || w.Stage.Dept == deptFilter)
            .GroupBy(w => w.Order)
            .OrderBy(g => g.Key.Risk switch { "critical" => 0, "rush" => 1, "busy" => 2, _ => 3 }).ThenBy(g => g.Key.Priority);
        foreach (var g in work)
            Orders.Add(new BbDayOrderRow
            {
                Plan = g.Key,
                WorkText = string.Join(" · ", g.GroupBy(w => w.Stage.Dept).Select(x => $"{BbConfig.DeptName(x.Key)} {x.Sum(y => y.Minutes) / 60:0.#} h")),
            });
        foreach (var op in plan.Orders.Where(o => o.Order.DeliveryDate == Date))
            Deliveries.Add(new BbDayOrderRow { Plan = op, WorkText = op.Remaining.Any() ? $"{op.RemainingMinutes / 60:0.#} h of work still open" : "All work done" });
    }

    public DateTime Date { get; }
    public string Title => Date.ToString("dddd d MMMM") + " - Production overview";
    public bool Closed { get; }
    public double Utilization { get; }
    public string Bottleneck { get; }
    public string Level { get; }
    public Brush LevelBrush => BbColors.Solid(Level);
    public string Summary => Closed ? "Not a working day."
        : Level == "none" ? "No outstanding scheduled work on this day."
        : $"{BbColors.Name(Level)} - busiest: {BbConfig.DeptName(Bottleneck)} at {Math.Min(999, Utilization):0}% of its available time.";
    public List<BbDeptRow> Departments { get; } = new();
    public List<BbDayOrderRow> Orders { get; } = new();
    public List<BbDayOrderRow> Deliveries { get; } = new();
    public bool HasOrders => Orders.Count > 0;
    public bool HasDeliveries => Deliveries.Count > 0;
    public string OrdersTitle => $"ORDERS BEHIND THIS DAY'S WORK ({Orders.Count})";
    public string DeliveriesTitle => $"DELIVERIES DUE ({Deliveries.Count})";
    public ICommand OpenOrderCommand { get; }
}
