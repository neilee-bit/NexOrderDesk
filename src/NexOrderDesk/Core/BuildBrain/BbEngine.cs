using NexOrderDesk.Cloud;
namespace NexOrderDesk.Core.BuildBrain;

/// <summary>Working days and capacity (minutes) of each department on each day.</summary>
public sealed class BbCalendar
{
    private readonly BbConfig _c;
    private readonly HashSet<DateTime> _holidays;
    public BbCalendar(BbConfig c) { _c = c; _holidays = c.Holidays.Select(h => h.Date.Date).ToHashSet(); }

    public bool IsHoliday(DateTime d) => _holidays.Contains(d.Date);
    public string HolidayName(DateTime d) => _c.Holidays.FirstOrDefault(h => h.Date.Date == d.Date)?.Name ?? "";
    public int DayMinutes(DateTime d) => IsHoliday(d) ? 0 : _c.Workday.Minutes(d.DayOfWeek);
    public bool IsWorkingDay(DateTime d) => DayMinutes(d) > 0;

    /// <summary>Units (people / machines) of a department on a day, after leave, maintenance and breakdowns.</summary>
    public int Units(BbDepartment dept, DateTime d) =>
        Math.Max(0, dept.Units - _c.Downtime.Where(x => x.Dept == dept.Key && x.From.Date <= d.Date && x.To.Date >= d.Date).Sum(x => Math.Max(0, x.Units)));

    /// <summary>Production minutes a department has on a day = units × working minutes × efficiency (+ overtime when switched on).</summary>
    public double Capacity(string deptKey, DateTime d)
    {
        var dept = _c.Dept(deptKey);
        if (dept == null || !dept.Configured) return 0;
        int min = DayMinutes(d);
        if (min <= 0) return 0;
        int units = Units(dept, d);
        // v0.6.14 pressing: the department's daily units (one figure for the whole department) on a share of the day;
        // in "minutes" a pressing unit is FullDay / PlanUnits, so the capacity of a day is its working minutes
        if (deptKey == "pressing") return dept.Units <= 0 ? 0 : min * Math.Min(1.0, units / (double)dept.Units);
        return units * (min * dept.Efficiency + (_c.UseOvertime ? dept.OvertimeMinutes : 0));
    }

    /// <summary>The most one order can get from a department in a day (e.g. one designer per order).</summary>
    public double OrderCapacity(string deptKey, DateTime d)
    {
        var dept = _c.Dept(deptKey);
        double cap = Capacity(deptKey, d);
        if (dept == null || dept.MaxPerOrder <= 0 || dept.Units <= 0) return cap;
        return cap * Math.Min(1.0, (double)dept.MaxPerOrder / Math.Max(1, Units(dept, d)));
    }

    public DateTime NextWorkingDay(DateTime d) { var x = d.Date.AddDays(1); for (int i = 0; i < 400 && !IsWorkingDay(x); i++) x = x.AddDays(1); return x; }
    public DateTime PrevWorkingDay(DateTime d) { var x = d.Date.AddDays(-1); for (int i = 0; i < 400 && !IsWorkingDay(x); i++) x = x.AddDays(-1); return x; }
    public DateTime OnOrBefore(DateTime d) => IsWorkingDay(d) ? d.Date : PrevWorkingDay(d);
    public DateTime OnOrAfter(DateTime d) => IsWorkingDay(d) ? d.Date : NextWorkingDay(d);
    /// <summary><paramref name="n"/> working days before a working day.</summary>
    public DateTime Back(DateTime d, int n) { var x = OnOrBefore(d); for (int i = 0; i < n; i++) x = PrevWorkingDay(x); return x; }
    /// <summary>The day an order should be ready: <paramref name="buffer"/> working days before the delivery date.</summary>
    public DateTime ReadyBy(DateTime delivery, int buffer)
    {
        if (buffer <= 0) return OnOrBefore(delivery);
        var x = delivery.Date;
        for (int i = 0; i < buffer; i++) x = PrevWorkingDay(x);
        return x;
    }
    public IEnumerable<DateTime> WorkingDays(DateTime from, DateTime to)
    {
        for (var x = from.Date; x <= to.Date; x = x.AddDays(1)) if (IsWorkingDay(x)) yield return x;
    }
    /// <summary>Working days after <paramref name="from"/> up to and including <paramref name="to"/> (negative when to is earlier).</summary>
    public int WorkingDaysBetween(DateTime from, DateTime to) =>
        to.Date >= from.Date ? WorkingDays(from.Date.AddDays(1), to).Count() : -WorkingDays(to.Date.AddDays(1), from).Count();

    /// <summary>Working minutes between two moments (only the hours of working days count).</summary>
    public double WorkingMinutes(DateTimeOffset a, DateTimeOffset b)
    {
        var s = a.LocalDateTime; var e = b.LocalDateTime;
        if (e <= s) return 0;
        TimeSpan.TryParse(_c.Workday.Start, out var ws); TimeSpan.TryParse(_c.Workday.End, out var we);
        if (we <= ws) { ws = TimeSpan.FromHours(8); we = TimeSpan.FromHours(17); }
        double total = 0;
        for (var d = s.Date; d <= e.Date; d = d.AddDays(1))
        {
            int dm = DayMinutes(d);
            if (dm <= 0) continue;
            var from = d + ws; var to = d + we;
            var o1 = s > from ? s : from; var o2 = e < to ? e : to;
            if (o2 > o1) total += (o2 - o1).TotalMinutes * dm / (we - ws).TotalMinutes;
        }
        return total;
    }
}

/// <summary>One production stage of one order in the plan.</summary>
public sealed class BbStagePlan
{
    public string Stage { get; init; } = "";
    public string Dept { get; init; } = "";
    public string DeptName => BbConfig.DeptName(Dept);
    /// <summary>Estimated work (minutes; machine minutes for printing and embroidery).</summary>
    public double Minutes { get; init; }
    public string Basis { get; init; } = "";
    public bool Done { get; init; }
    public DateTimeOffset? DoneAt { get; init; }
    public bool IsCurrent { get; set; }
    /// <summary>Backward plan from the delivery date (before moving it to today).</summary>
    public DateTime LatestStart { get; set; }
    public DateTime LatestEnd { get; set; }
    /// <summary>The days the work is planned on (today at the earliest) → minutes.</summary>
    public SortedDictionary<DateTime, double> Daily { get; } = new();
    /// <summary>Forward simulation with every department's capacity shared by priority.</summary>
    public DateTime? SimStart { get; set; }
    public DateTime? SimEnd { get; set; }
    public double FreeBeforeDeadline { get; set; }
    public bool NotConfigured { get; init; }
    public double Hours => Minutes / 60.0;
}

/// <summary>Build Brain's view of one order: its stages, plan, prediction and delivery risk.</summary>
public sealed class BbOrderPlan
{
    public BbOrderPlan(BbOrder o) { Order = o; }
    public BbOrder Order { get; }
    public List<BbStagePlan> Stages { get; } = new();
    public IEnumerable<BbStagePlan> Remaining => Stages.Where(s => !s.Done);
    public double RemainingMinutes => Remaining.Sum(s => s.Minutes);
    public DateTime? Predicted { get; set; }
    /// <summary>done · normal · busy · rush · critical.</summary>
    public string Risk { get; set; } = "normal";
    public int SlackDays { get; set; }
    public List<string> Reasons { get; } = new();
    public string RiskName => Risk switch { "critical" => "Critical", "rush" => "Rush", "busy" => "Busy", "done" => "Done", _ => "Normal" };
    public BbStagePlan? Current => Stages.FirstOrDefault(s => s.IsCurrent);
    public int Priority { get; set; }
    /// <summary>Working days the order has been in its current section.</summary>
    public int WaitingDays { get; set; }
}

/// <summary>One department on one day: capacity, planned work and the orders behind it.</summary>
public sealed class BbDeptDay
{
    public string Dept { get; init; } = "";
    public DateTime Date { get; init; }
    public double Capacity { get; set; }
    public double Load { get; set; }
    public List<(BbOrderPlan Order, BbStagePlan Stage, double Minutes)> Work { get; } = new();
    public double Utilization => Capacity > 0 ? Load / Capacity * 100 : Load > 0 ? 999 : 0;
}

/// <summary>A design job in the automatic daily design schedule (from Order Progress - no separate tasks).</summary>
public sealed class BbDesignJob
{
    public BbOrderPlan Plan { get; init; } = null!;
    public double Minutes { get; init; }
    public DateTime Deadline { get; init; }
    public string Designer { get; set; } = "";
    public SortedDictionary<DateTime, double> Days { get; } = new();
    public DateTime? Finish => Days.Count == 0 ? null : Days.Keys.Last();
    public bool Blocked => Plan.Order.FinanceHold;
    public bool Overdue(DateTime today) => Deadline < today;
    public bool Short => Finish is { } f && f > Deadline;
    public string PriorityName { get; set; } = "Normal";
    public bool PinnedDesigner { get; init; }
}

/// <summary>Finished orders: how long each section really took against the current estimate.</summary>
public sealed class BbHistoryRow
{
    public string Dept { get; init; } = "";
    public string Category { get; init; } = "";
    public int Samples { get; init; }
    public double EstimateHours { get; init; }
    public double ActualHours { get; init; }
    /// <summary>actual ÷ estimate (median).</summary>
    public double Factor { get; init; }
    public string Confidence => Samples >= 10 ? "High" : Samples >= 3 ? "Medium" : "Low";
}

/// <summary>Everything Build Brain worked out for one moment: plans, daily load, design schedule, history.</summary>
public sealed class BbPlan
{
    public BbConfig Config { get; init; } = null!;
    public BbCalendar Calendar { get; init; } = null!;
    public DateTime Today { get; init; }
    public DateTimeOffset MadeAt { get; init; } = DateTimeOffset.Now;
    public List<BbOrderPlan> Orders { get; } = new();
    public Dictionary<(string Dept, DateTime Date), BbDeptDay> Days { get; } = new();
    public List<BbDesignJob> Design { get; } = new();
    public List<BbHistoryRow> History { get; } = new();

    public BbDeptDay Day(string dept, DateTime date)
    {
        if (!Days.TryGetValue((dept, date.Date), out var d))
            d = new BbDeptDay { Dept = dept, Date = date.Date, Capacity = Calendar.Capacity(dept, date.Date) };
        return d;
    }

    /// <summary>v0.6.14 the unique active orders with work scheduled on a day (an order in three departments counts once).</summary>
    public List<BbOrderPlan> OrdersOn(DateTime date, string? dept = null) =>
        Days.Values.Where(d => d.Date == date.Date && (dept is not { Length: > 0 } || d.Dept == dept))
            .SelectMany(d => d.Work).Where(w => w.Minutes > 0.01 && !w.Order.Order.IsCompleted).Select(w => w.Order).Distinct()
            .OrderBy(o => o.Priority).ToList();

    /// <summary>v0.6.14 pressing load / capacity in garment-equivalent units.</summary>
    public double PressUnits(double minutes) => minutes / Math.Max(0.0001, BbEngine.PressMinutesPerUnit(Config));

    /// <summary>The busiest configured department on a day (utilization %, its key); dept = a filter (one department).</summary>
    public (double Util, string Dept, double Load) Heat(DateTime date, string? dept = null)
    {
        var keys = dept is { Length: > 0 } ? new[] { dept } : BbConfig.DeptOrder.Select(x => x.Key).ToArray();
        (double, string, double) best = (0, "", 0);
        foreach (var k in keys)
        {
            if (!(Config.Dept(k)?.Configured ?? false)) continue;
            var d = Day(k, date);
            if (d.Load <= 0.5) continue;
            if (d.Utilization > best.Item1) best = (d.Utilization, k, d.Load);
        }
        return best;
    }
}

/// <summary>
/// Build Brain: estimates each order's work per department from what it is (garment type, pieces, sizes, features, flag
/// area, samples, embroidery), plans it backwards from the delivery date through the order's own workflow, shares every
/// department's real capacity between the orders (by delivery date) to predict when each will be ready, and works out the
/// daily load, delivery risk and the designers' daily schedule. Only the work of stages not done yet counts.
/// </summary>
public static class BbEngine
{
    public static BbPlan Build(BbConfig cfg, IEnumerable<BbOrder> all, DateTime today)
    {
        var cal = new BbCalendar(cfg);
        var plan = new BbPlan { Config = cfg, Calendar = cal, Today = today.Date };
        today = today.Date;
        var orders = all.ToList();
        var active = orders.Where(o => !o.IsCompleted && o.ProductionStatus != "none").ToList();

        foreach (var o in active) plan.Orders.Add(Estimate(cfg, o));
        int p = 0;
        foreach (var op in plan.Orders.OrderBy(x => x.Order.DeliveryDate ?? DateTime.MaxValue).ThenBy(x => x.Order.ApprovedAt ?? DateTimeOffset.MaxValue))
            op.Priority = p++;

        Simulate(plan, cal, today);
        foreach (var op in plan.Orders) PlanBackward(cfg, cal, op, today);
        foreach (var op in plan.Orders)
            foreach (var st in op.Remaining)
                foreach (var (day, min) in st.Daily)
                {
                    if (!plan.Days.TryGetValue((st.Dept, day), out var dd))
                        plan.Days[(st.Dept, day)] = dd = new BbDeptDay { Dept = st.Dept, Date = day, Capacity = cal.Capacity(st.Dept, day) };
                    dd.Load += min;
                    dd.Work.Add((op, st, min));
                }
        foreach (var op in plan.Orders) Assess(plan, cal, op, today);
        ScheduleDesign(plan, cal, today);
        plan.History.AddRange(Learn(cfg, cal, orders));
        return plan;
    }

    // ------------------------------------------------------------------ estimate
    public static BbOrderPlan Estimate(BbConfig cfg, BbOrder o)
    {
        var op = new BbOrderPlan(o);
        var done = o.DoneStages();
        bool seenCurrent = false;
        foreach (var stage in o.Stages)
        {
            var dept = BbConfig.DeptOfStage(stage);
            if (dept == null) continue;
            var (min, basis, unknown) = Minutes(cfg, o, dept);
            DateTimeOffset? at = o.StageDone != null && o.StageDone.TryGetValue(stage, out var t) ? t : null;
            var sp = new BbStagePlan { Stage = stage, Dept = dept, Minutes = Math.Round(min, 1), Basis = basis, Done = done.Contains(stage), DoneAt = at, NotConfigured = unknown };
            if (!sp.Done && !seenCurrent && (o.CurrentStage == stage || Workflow.SeqOf(stage) >= Workflow.SeqOf(o.CurrentStage))) { sp.IsCurrent = true; seenCurrent = true; }
            op.Stages.Add(sp);
        }
        if (!seenCurrent && op.Remaining.FirstOrDefault() is { } first) first.IsCurrent = true;
        return op;
    }

    /// <summary>Minutes of one department's work for an order = set-up + production (+ complexity) - with how it was worked out.</summary>
    public static (double Minutes, string Basis, bool NotConfigured) Minutes(BbConfig cfg, BbOrder o, string dept)
    {
        var w = o.Work;
        var main = w.MainCategory;
        if (dept == "embroidery") return Embroidery(cfg, w);

        double setup = cfg.Std(main, dept).Setup;
        var parts = new List<string>();
        double total = setup;
        if (setup > 0) parts.Add($"{setup:0.#} min set-up");
        if (dept == "pressing") return Pressing(cfg, o);
        if (o.IsSample)
        {
            double extra = cfg.Std("sample", dept).Setup;
            if (extra > 0) { total += extra; parts.Add($"{extra:0.#} min sample set-up"); }
        }
        if (dept == "printing")
        {
            var d = cfg.Dept("printing");
            double perMin = (d?.SqFtPerHour ?? 0) / 60.0;
            if (perMin <= 0) return (total, "Printing speed not set", true);
            double sqft = w.FlagSqFt + w.Pieces.Sum(p => p.Value * (cfg.PaperSqFt.TryGetValue(p.Key, out var a) ? a : 0));
            if (sqft > 0) { total += sqft / perMin; parts.Add($"{sqft:0.#} sq ft paper ÷ {d!.SqFtPerHour:0} sq ft/h"); }
        }
        else
        {
            foreach (var (cat, qty) in w.Pieces.Where(x => x.Value > 0))
            {
                var s = cfg.Std(cat, dept);
                double factor = dept is "sewing" or "cutting" && cat is "jacket" or "bottoms" ? 1 + cfg.FeatureFactor * w.Features : 1;
                double m = qty * s.PerUnit * factor;
                if (m <= 0) continue;
                total += m;
                parts.Add($"{qty} × {s.PerUnit:0.##} min" + (factor > 1.0001 ? $" × {factor:0.##} ({w.Features} features)" : ""));
            }
            if (w.FlagSqFt > 0)
            {
                var s = cfg.Std("flag", dept);
                double m = w.FlagSqFt * s.PerUnit;
                if (m > 0) { total += m; parts.Add($"{w.FlagSqFt:0.#} sq ft × {s.PerUnit:0.##} min"); }
            }
            if (dept == "design" && w.SizeCount > 0 && cfg.Design.PerSizeMinutes > 0)
            {
                total += w.SizeCount * cfg.Design.PerSizeMinutes;
                parts.Add($"{w.SizeCount} sizes × {cfg.Design.PerSizeMinutes:0.#} min");
            }
        }
        if (!w.HasQuantities) parts.Add("no quantities on the sheet yet");
        return (total, string.Join(" + ", parts), false);
    }

    /// <summary>A pressing unit in plan minutes: a full working day holds the department's planned units.</summary>
    public static double PressMinutesPerUnit(BbConfig cfg) =>
        cfg.Workday.Minutes(DayOfWeek.Monday) is > 0 and var full ? full / Math.Max(1, cfg.Pressing.Effective) : 480.0 / Math.Max(1, cfg.Pressing.Effective);

    /// <summary>v0.6.14 garment-equivalent pressing units of an order.</summary>
    public static double PressUnits(BbConfig cfg, BbOrder o, out string basis)
    {
        var w = o.Work; var p = cfg.Pressing;
        var parts = new List<string>();
        double units = 0;
        foreach (var (cat, qty) in w.Pieces.Where(x => x.Value > 0))
        {
            double f = p.Factor(cat);
            units += qty * f;
            parts.Add(f == 1 ? $"{qty} {BbConfig.CategoryName(cat).ToLowerInvariant()}" : $"{qty} × {f:0.##} ({BbConfig.CategoryName(cat).ToLowerInvariant()})");
        }
        if (w.FlagSqFt > 0) { units += w.FlagSqFt * p.UnitsPerSqFt; parts.Add($"{w.FlagSqFt:0.#} sq ft × {p.UnitsPerSqFt:0.##}"); }
        if (units > 0 || w.HasQuantities) { units += p.SetupUnits; if (p.SetupUnits > 0) parts.Add($"{p.SetupUnits:0} set-up"); }
        if (o.IsSample && p.SampleSetupUnits > 0) { units += p.SampleSetupUnits; parts.Add($"{p.SampleSetupUnits:0} sample set-up"); }
        basis = $"{units:0} pressing units" + (parts.Count > 0 ? " (" + string.Join(" + ", parts) + ")" : "") + $" of {p.Effective:0} a day";
        if (!w.HasQuantities) basis += " - no quantities on the sheet yet";
        return units;
    }

    private static (double, string, bool) Pressing(BbConfig cfg, BbOrder o)
    {
        var units = PressUnits(cfg, o, out var basis);
        return (units * PressMinutesPerUnit(cfg), basis, false);
    }

    private static (double, string, bool) Embroidery(BbConfig cfg, BbWork w)
    {
        var e = cfg.Embroidery;
        var d = cfg.Dept("embroidery");
        if (!e.Configured || d is not { Configured: true }) return (0, "Embroidery machines not set up in Build Brain settings", true);
        int qty = w.TotalPieces;
        int runs = (int)Math.Ceiling(qty / (double)Math.Max(1, e.Heads));
        double cycle = e.DefaultStitches * Math.Max(1, e.Placements) / e.StitchesPerMinute + Math.Max(0, e.Colors - 1) * e.ColorChangeMinutes + e.HoopMinutes * Math.Max(1, e.Placements);
        double total = e.DigitizingMinutes + e.SetupMinutes + runs * cycle + qty * e.FinishingMinutes;
        return (total, $"{e.DigitizingMinutes + e.SetupMinutes:0} min digitizing & set-up + {runs} runs × {cycle:0.#} min ({e.Heads} heads) + {qty} × {e.FinishingMinutes:0.#} min finishing", false);
    }

    // ------------------------------------------------------------------ forward simulation (finite capacity, by priority)
    private static void Simulate(BbPlan plan, BbCalendar cal, DateTime today)
    {
        var queue = plan.Orders.OrderBy(o => o.Priority).ToList();
        var left = queue.ToDictionary(o => o, o => o.Remaining.ToList());
        var need = queue.SelectMany(o => o.Remaining).ToDictionary(s => s, s => s.Minutes);
        var ready = queue.ToDictionary(o => o, _ => cal.OnOrAfter(today));
        var used = new Dictionary<(string, DateTime), double>();
        var sameDay = queue.ToDictionary(o => o, _ => 0);
        var day = cal.OnOrAfter(today);
        for (int guard = 0; guard < 300 && left.Values.Any(l => l.Count > 0); guard++, day = cal.NextWorkingDay(day))
        {
            foreach (var o in queue)
            {
                var l = left[o];
                // a stage may finish and the next start on another day only
                while (l.Count > 0 && ready[o] <= day)
                {
                    var st = l[0];
                    if (st.NotConfigured || st.Minutes <= 0.01) { st.SimStart ??= day; st.SimEnd = day; l.RemoveAt(0); continue; }
                    double free = cal.Capacity(st.Dept, day) - (used.TryGetValue((st.Dept, day), out var u) ? u : 0);
                    double take = Math.Min(need[st], Math.Min(cal.OrderCapacity(st.Dept, day), Math.Max(0, free)));
                    if (take <= 0.01) break;
                    st.SimStart ??= day;
                    used[(st.Dept, day)] = (used.TryGetValue((st.Dept, day), out var uu) ? uu : 0) + take;
                    need[st] -= take;
                    if (need[st] > 0.01) break;
                    st.SimEnd = day;
                    l.RemoveAt(0);
                    // a short job done the day it started goes on to the next section the same day (half a day or less)
                    double dayUsed = st.SimStart == day ? st.Minutes : take;
                    if (st.SimStart == day && dayUsed <= cal.DayMinutes(day) * 0.5 && sameDay[o]++ < 2) ready[o] = day;
                    else { ready[o] = cal.NextWorkingDay(day); sameDay[o] = 0; }
                }
            }
        }
        foreach (var o in queue)
            o.Predicted = o.Remaining.Any() ? (o.Remaining.All(s => s.SimEnd != null) ? o.Remaining.Max(s => s.SimEnd) : null) : today;

        // capacity each order could still get before its stage deadlines (after the orders before it in the queue)
        foreach (var o in queue)
            foreach (var st in o.Remaining)
            {
                if (st.NotConfigured) continue;
                var deadline = o.Order.DeliveryDate is { } dd ? cal.ReadyBy(dd, plan.Config.DeliveryBufferDays) : today.AddDays(30);
                double free = 0;
                foreach (var d in cal.WorkingDays(today, deadline))
                {
                    free += Math.Min(cal.OrderCapacity(st.Dept, d), cal.Capacity(st.Dept, d));
                }
                // subtract the work queued before it in the same department
                double ahead = queue.Where(x => x.Priority < o.Priority).SelectMany(x => x.Remaining).Where(x => x.Dept == st.Dept && !x.NotConfigured).Sum(x => x.Minutes);
                double total = cal.WorkingDays(today, deadline).Sum(d => cal.Capacity(st.Dept, d));
                st.FreeBeforeDeadline = Math.Max(0, Math.Min(free, total - ahead));
            }
    }

    // ------------------------------------------------------------------ backward plan from the delivery date
    private static void PlanBackward(BbConfig cfg, BbCalendar cal, BbOrderPlan op, DateTime today)
    {
        var rem = op.Remaining.Where(s => !s.NotConfigured).ToList();
        if (rem.Count == 0) return;
        var o = op.Order;
        if (o.DeliveryDate is not { } delivery)
        {
            // no delivery date: as early as capacity allows (the forward simulation)
            foreach (var st in rem)
            {
                st.LatestStart = st.SimStart ?? today; st.LatestEnd = st.SimEnd ?? st.LatestStart;
                Spread(cal, st, st.LatestStart, st.LatestEnd, today);
            }
            return;
        }
        var cursor = cal.ReadyBy(delivery, cfg.DeliveryBufferDays);
        BbStagePlan? after = null;
        for (int i = rem.Count - 1; i >= 0; i--)
        {
            var st = rem[i];
            if (st.Dept == "design" && after is { Dept: "printing" })
                cursor = cal.Back(after.LatestStart, DesignBuffer(cfg, o.Work));
            double perDay = Math.Max(1, cal.OrderCapacity(st.Dept, cal.OnOrBefore(cursor)));
            if (perDay <= 1) perDay = Math.Max(1, cal.OrderCapacity(st.Dept, cal.NextWorkingDay(today)));
            int days = Math.Max(1, (int)Math.Ceiling(st.Minutes / perDay));
            st.LatestEnd = cal.OnOrBefore(cursor);
            st.LatestStart = cal.Back(st.LatestEnd, days - 1);
            cursor = cal.PrevWorkingDay(st.LatestStart);
            after = st;
        }
        foreach (var st in rem) Spread(cal, st, st.LatestStart, st.LatestEnd, today);
    }

    /// <summary>Working days between "print ready" and the start of printing.</summary>
    public static int DesignBuffer(BbConfig cfg, BbWork w)
    {
        var r = cfg.Design;
        return w.MainCategory switch
        {
            "jacket" => r.JacketBufferDays + (w.Features >= r.JacketComplexFeatures ? 1 : 0),
            "tshirt_ss" or "tshirt_ls" => w.TotalPieces >= r.BigOrderPieces ? r.BigOrderBufferDays : r.SmallOrderBufferDays,
            _ => r.OtherBufferDays,
        };
    }

    /// <summary>Spreads a stage's minutes over its working days (work planned in the past is moved to today: it is overdue).</summary>
    private static void Spread(BbCalendar cal, BbStagePlan st, DateTime start, DateTime end, DateTime today)
    {
        var t = cal.OnOrAfter(today);
        if (end < t) { start = t; end = t; }
        else if (start < t) start = t;
        var days = cal.WorkingDays(start, end).ToList();
        if (days.Count == 0) days.Add(t);
        st.Daily.Clear();
        foreach (var d in days) st.Daily[d] = st.Minutes / days.Count;
    }

    // ------------------------------------------------------------------ delivery risk
    private static void Assess(BbPlan plan, BbCalendar cal, BbOrderPlan op, DateTime today)
    {
        var o = op.Order;
        var cfg = plan.Config;
        op.Reasons.Clear();
        if (!op.Remaining.Any()) { op.Risk = "done"; return; }

        // waiting in one section
        var cur = op.Current;
        if (cur != null)
        {
            var idx = op.Stages.IndexOf(cur);
            DateTimeOffset? entered = op.Stages.Take(idx).Where(s => s.DoneAt != null).Select(s => s.DoneAt).DefaultIfEmpty(o.ApprovedAt).Max() ?? o.ApprovedAt;
            if (o.StageDone != null && o.StageDone.Values.Any()) entered = new[] { entered ?? DateTimeOffset.MinValue, o.StageDone.Values.Max() }.Max();
            if (entered is { } en) op.WaitingDays = Math.Max(0, cal.WorkingDaysBetween(en.LocalDateTime.Date, today));
        }
        if (o.FinanceHold) op.Reasons.Add("On hold until Finance gives FIN. OK.");
        foreach (var st in op.Remaining.Where(s => s.NotConfigured && s.Dept == "embroidery"))
            op.Reasons.Add("Embroidery time is not known: enter the embroidery machines in Build Brain settings.");

        if (o.DeliveryDate is not { } delivery)
        {
            op.Risk = "busy";
            op.Reasons.Insert(0, "No delivery date: planned as early as capacity allows" + (op.Predicted is { } pr ? $" (ready about {pr:dd MMM})." : "."));
            return;
        }
        var predicted = op.Predicted;
        var readyBy = cal.ReadyBy(delivery, cfg.DeliveryBufferDays);
        op.SlackDays = predicted is { } pd ? cal.WorkingDaysBetween(pd, readyBy) : -99;

        // shortages: a section needs more time than it has free before the order's deadline
        var shortages = new List<string>();
        foreach (var st in op.Remaining.Where(s => !s.NotConfigured && s.Minutes > 0))
            if (st.Minutes > st.FreeBeforeDeadline + 0.5)
                shortages.Add($"{st.DeptName} capacity shortage: {st.Hours:0.#} h of work, {st.FreeBeforeDeadline / 60:0.#} h of {st.DeptName.ToLowerInvariant()} time free before {cal.ReadyBy(delivery, cfg.DeliveryBufferDays):dd MMM} (after the orders due earlier).");
        double util = op.Remaining.SelectMany(s => s.Daily.Keys.Select(d => plan.Day(s.Dept, d).Utilization)).DefaultIfEmpty(0).Max();

        if (delivery < today || predicted == null || predicted > delivery)
        {
            op.Risk = "critical";
            op.Reasons.Insert(0, delivery < today
                ? $"The delivery date {delivery:dd MMM} has passed and {op.RemainingMinutes / 60:0.#} h of work is still open."
                : predicted == null ? "Build Brain cannot fit the remaining work in the next months with the current capacity."
                : $"Predicted ready {predicted:ddd dd MMM} - after the delivery date {delivery:ddd dd MMM}.");
        }
        else if (op.SlackDays <= cfg.Rush.RushSlackDays || shortages.Count > 0)
        {
            op.Risk = "rush";
            op.Reasons.Insert(0, op.SlackDays <= cfg.Rush.RushSlackDays
                ? $"No time buffer: predicted ready {predicted:ddd dd MMM}, it should be ready by {readyBy:ddd dd MMM} for delivery on {delivery:ddd dd MMM}."
                : $"Ready in time only if the busy sections keep up (predicted {predicted:ddd dd MMM}).");
        }
        else if (op.SlackDays <= cfg.Rush.BusySlackDays || util >= cfg.Rush.BusyUtilization)
        {
            op.Risk = "busy";
            op.Reasons.Insert(0, util >= cfg.Rush.BusyUtilization
                ? $"Its sections are {util:0}% full on its planned days (predicted ready {predicted:ddd dd MMM})."
                : $"Only {op.SlackDays} working day(s) to spare (predicted ready {predicted:ddd dd MMM}).");
        }
        else
        {
            op.Risk = "normal";
            op.Reasons.Insert(0, $"Enough time and capacity: predicted ready {predicted:ddd dd MMM}, {op.SlackDays} working days before delivery.");
        }
        op.Reasons.AddRange(shortages);
        // the section where the order falls behind its plan (finishes after the latest day it should)
        if (op.Risk is "critical" or "rush")
        {
            var late = op.Remaining.Where(x => !x.NotConfigured && x.SimEnd != null && x.LatestEnd != default && x.SimEnd > x.LatestEnd).FirstOrDefault();
            if (late != null)
                op.Reasons.Add($"Behind plan in {late.DeptName}: it should be done by {late.LatestEnd:ddd dd MMM}, predicted {late.SimEnd:ddd dd MMM} ({late.Hours:0.#} h of work, {cal.Capacity(late.Dept, cal.OnOrAfter(today)) / 60:0.#} h of {late.DeptName.ToLowerInvariant()} time a day).");
        }
        if (cur != null && op.WaitingDays > cfg.Rush.MaxWaitDays)
            op.Reasons.Add($"Waiting in {Workflow.NameOf(cur.Stage)} for {op.WaitingDays} working days.");
        if (cur != null && cur.Minutes > 0 && !cur.NotConfigured)
            op.Reasons.Add($"Now at {Workflow.NameOf(cur.Stage)}: {cur.Hours:0.#} h of work ({cur.Basis}).");
    }

    // ------------------------------------------------------------------ design schedule
    private static void ScheduleDesign(BbPlan plan, BbCalendar cal, DateTime today)
    {
        var cfg = plan.Config;
        var dept = cfg.Dept("design");
        int count = Math.Max(1, dept?.Workers ?? 2);
        var names = Enumerable.Range(0, count).Select(i => dept?.People.ElementAtOrDefault(i) is { Length: > 0 } n ? n : $"Designer {i + 1:00}").ToList();
        var jobs = new List<BbDesignJob>();
        foreach (var op in plan.Orders)
        {
            var st = op.Remaining.FirstOrDefault(s => s.Dept == "design");
            if (st == null) continue;
            var deadline = st.LatestEnd == default ? cal.OnOrAfter(today) : st.LatestEnd;
            var pinned = names.FirstOrDefault(n => op.Order.Designer.Length > 0 && (n.Equals(op.Order.Designer, StringComparison.OrdinalIgnoreCase)
                                                    || op.Order.Designer.Contains(n, StringComparison.OrdinalIgnoreCase)));
            var job = new BbDesignJob { Plan = op, Minutes = st.Minutes, Deadline = deadline, Designer = pinned ?? "", PinnedDesigner = pinned != null };
            int daysLeft = cal.WorkingDaysBetween(today, deadline);
            job.PriorityName = op.Risk == "critical" || daysLeft <= 1 ? "High" : daysLeft <= 3 || op.Risk == "rush" ? "Medium" : "Normal";
            jobs.Add(job);
        }
        // earliest print-ready deadline first (then delivery); blocked jobs (Finance hold) after the others
        var order = jobs.OrderBy(j => j.Blocked).ThenBy(j => j.Deadline).ThenBy(j => j.Plan.Order.DeliveryDate ?? DateTime.MaxValue).ThenBy(j => j.Plan.Priority).ToList();
        double perPerson(DateTime d) => cal.DayMinutes(d) * (dept?.Efficiency ?? 0.75);
        var used = names.ToDictionary(n => n, _ => new Dictionary<DateTime, double>());
        DateTime FirstFree(string n)
        {
            var d = cal.OnOrAfter(today);
            for (int i = 0; i < 300; i++, d = cal.NextWorkingDay(d))
                if ((used[n].TryGetValue(d, out var u) ? u : 0) < perPerson(d) - 0.5) return d;
            return d;
        }
        double Busy(string n) => used[n].Values.Sum();
        foreach (var j in order)
        {
            var who = j.PinnedDesigner ? j.Designer : names.OrderBy(FirstFree).ThenBy(Busy).First();
            j.Designer = who;
            double left = j.Minutes;
            var d = FirstFree(who);
            for (int i = 0; i < 300 && left > 0.01; i++, d = cal.NextWorkingDay(d))
            {
                double free = perPerson(d) - (used[who].TryGetValue(d, out var u) ? u : 0);
                if (free <= 0.5) continue;
                double take = Math.Min(free, left);
                used[who][d] = (used[who].TryGetValue(d, out var u2) ? u2 : 0) + take;
                j.Days[d] = take;
                left -= take;
            }
            if (j.Short && j.PriorityName != "High") j.PriorityName = "High";
        }
        plan.Design.AddRange(order);
    }

    // ------------------------------------------------------------------ learning from finished work
    /// <summary>For every section of finished orders: the working time from the previous section's Done to its own Done
    /// (it includes waiting, so it is the most the section took) against today's estimate.</summary>
    public static List<BbHistoryRow> Learn(BbConfig cfg, BbCalendar cal, IEnumerable<BbOrder> orders)
    {
        var samples = new List<(string Dept, string Cat, double Est, double Act)>();
        foreach (var o in orders)
        {
            if (o.StageDone == null || o.StageDone.Count == 0 || !o.Work.HasQuantities) continue;
            DateTimeOffset? prev = o.ApprovedAt;
            foreach (var stage in o.Stages)
            {
                if (!o.StageDone.TryGetValue(stage, out var at)) continue;
                var dept = BbConfig.DeptOfStage(stage);
                if (dept != null && prev is { } p && at > p)
                {
                    var (est, _, unknown) = Minutes(cfg, o, dept);
                    double act = cal.WorkingMinutes(p, at);
                    if (!unknown && est > 1 && act > 1) samples.Add((dept, o.Work.MainCategory, est, act));
                }
                prev = at;
            }
        }
        return samples.GroupBy(s => (s.Dept, s.Cat)).Select(g =>
        {
            var ratios = g.Select(x => x.Act / x.Est).OrderBy(x => x).ToList();
            double median = ratios[ratios.Count / 2];
            return new BbHistoryRow
            {
                Dept = g.Key.Dept, Category = g.Key.Cat, Samples = g.Count(),
                EstimateHours = g.Average(x => x.Est) / 60, ActualHours = g.Average(x => x.Act) / 60, Factor = median,
            };
        }).OrderBy(r => Array.FindIndex(BbConfig.DeptOrder, d => d.Key == r.Dept)).ThenBy(r => r.Category).ToList();
    }
}

/// <summary>
/// v0.6.14 Build Brain in plain words: a simple status for each order and department, the short reason and the next
/// action - the calculations stay in the engine; people only see what to do.
/// </summary>
public static class BbSimple
{
    /// <summary>On schedule · Busy · Needs attention · Delayed · Done.</summary>
    public static string Status(BbOrderPlan op, DateTime today) => op.Risk switch
    {
        "done" => "Done",
        "critical" => op.Order.DeliveryDate is { } d && (d < today || op.Predicted is not { } p || p > d) ? "Delayed" : "Needs attention",
        "rush" => "Needs attention",
        "busy" => "Busy",
        _ => "On schedule",
    };

    /// <summary>The heat level a status is shown with.</summary>
    public static string StatusLevel(string status) => status switch
    {
        "Delayed" => "over", "Needs attention" => "full", "Busy" => "high", "Done" => "none", _ => "low",
    };

    /// <summary>The headline of an order needing attention ("Critical: Delivery at risk").</summary>
    public static string Headline(BbOrderPlan op, DateTime today) => Status(op, today) switch
    {
        "Delayed" => "Critical: Delivery at risk",
        "Needs attention" => "Needs attention",
        "Busy" => "Busy",
        "Done" => "Done",
        _ => "On schedule",
    };

    private static string Low(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];

    /// <summary>A short reason and the next action for an order.</summary>
    public static (string Reason, string Action) Explain(BbOrderPlan op, BbPlan plan)
    {
        var today = plan.Today;
        var cur = op.Current;
        string dept = cur?.DeptName ?? "";
        if (op.Risk == "done") return ("All production work is done.", "Deliver the order.");
        if (op.Order.FinanceHold) return ("Waiting for Finance to approve the order.", "Ask Finance to check the payment (FIN. OK).");
        if (op.Order.DeliveryDate is not { } delivery) return ("The order has no delivery date.", "Add the delivery date to the order.");
        var late = op.Remaining.FirstOrDefault(x => !x.NotConfigured && x.SimEnd != null && x.LatestEnd != default && x.SimEnd > x.LatestEnd);
        var shortage = op.Remaining.FirstOrDefault(x => !x.NotConfigured && x.Minutes > x.FreeBeforeDeadline + 0.5);
        var notSet = op.Remaining.FirstOrDefault(x => x.NotConfigured);
        switch (op.Risk)
        {
            case "critical":
                if (delivery < today) return ($"The delivery date has passed - {Low(dept)} is not finished.", $"Complete {Low(dept)} and agree a new delivery date with the customer.");
                if (shortage != null && shortage != cur) return ($"{shortage.DeptName} workload is higher than the available capacity.", "Move some orders to the next available production day or approve additional capacity.");
                return ($"{dept} has not been completed.", $"Complete {Low(dept)}.");
            case "rush":
                if (late != null) return ($"{late.DeptName} is behind schedule.", $"Review the {Low(late.DeptName)} queue.");
                if (shortage != null) return ($"{shortage.DeptName} workload is higher than the available capacity.", "Move some orders to the next available production day or approve additional capacity.");
                return ("There is no spare time before delivery.", $"Keep {Low(dept)} moving today.");
            case "busy":
                if (cur != null && op.WaitingDays > plan.Config.Rush.MaxWaitDays) return ($"Waiting in {Low(dept)} for {op.WaitingDays} days.", $"Start {Low(dept)}.");
                return ($"{dept} is busy on the planned days.", $"Keep {Low(dept)} moving.");
        }
        if (notSet != null) return ($"{notSet.DeptName} is not set up in Build Brain settings.", "Ask the Admin to enter its capacity.");
        return ("On schedule.", cur != null ? $"Next: {Low(dept)}." : "");
    }

    /// <summary>A department's day in words: No active jobs · Light · Normal · Busy · Very busy · Over capacity.</summary>
    public static string DeptStatus(BbPlan plan, string dept, DateTime date)
    {
        if (!(plan.Config.Dept(dept)?.Configured ?? false)) return plan.Orders.Any(o => o.Remaining.Any(s => s.Dept == dept)) ? "Not set up" : "No active jobs";
        var d = plan.Day(dept, date);
        if (d.Load <= 0.5) return "No active jobs";
        return LevelName(plan.Config.Thresholds.Level(d.Utilization));
    }

    public static string LevelName(string level) => level switch
    {
        "low" => "Light", "moderate" => "Normal", "high" => "Busy", "full" => "Very busy", "over" => "Over capacity", _ => "No work",
    };

    /// <summary>A plain sentence about a department's load on a day (no percentages).</summary>
    public static string DeptSentence(BbPlan plan, string dept, DateTime date)
    {
        var d = plan.Day(dept, date);
        var name = BbConfig.DeptName(dept);
        if (d.Load <= 0.5) return $"No {Low(name)} work planned.";
        var level = plan.Config.Thresholds.Level(d.Utilization);
        return level switch
        {
            "over" => $"{name} workload is higher than the day's available capacity. Move some orders to the next available production day or approve additional capacity.",
            "full" => $"{name} is at full planned capacity.",
            "high" => $"{name} is busy.",
            _ => $"{name} has room for more work.",
        };
    }
}
