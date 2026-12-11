using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Core.BuildBrain;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>An order with its delivery risk (Ready for printing list).</summary>
public sealed class BbRiskRow
{
    public BbOrderPlan Plan { get; init; } = null!;
    public string NumberText => Plan.Order.NumberText;
    public string Title => Plan.Order.Title;
    public string Customer => Plan.Order.Customer;
    public string RiskName => BbSimple.Status(Plan, DateTime.Today);
    public Brush RiskBrush => BbColors.Solid(BbSimple.StatusLevel(RiskName));
    public string DeliveryText => Plan.Order.DeliveryDate is { } d ? d.ToString("ddd dd MMM") : "-";
    public string PredictedText => Plan.Predicted is { } p ? p.ToString("ddd dd MMM") : "-";
    public string StageText => Plan.Current is { } c ? Workflow.NameOf(c.Stage) : "";
    public string WorkText => Plan.Order.Work.Summary;
    public string Reasons => BbSimple.Explain(Plan, BuildBrainService.Instance.Plan ?? new BbPlan { Config = BbConfig.Defaults(), Calendar = new BbCalendar(BbConfig.Defaults()), Today = DateTime.Today }).Reason;
}

/// <summary>v0.6.14 a department and its simple status today ("Printing - Busy").</summary>
public sealed class BbDeptStatusRow
{
    public string Name { get; init; } = "";
    public string Status { get; init; } = "";
    public string Level { get; init; } = "none";
    public int Orders { get; init; }
    public string OrdersText => Orders == 0 ? "" : $"{Orders} order{(Orders == 1 ? "" : "s")} today";
    public Brush LevelBrush => BbColors.Solid(Level);
}

/// <summary>v0.6.14 one production day of the schedule ("Friday – 11 December: Design 3 orders, Printing 4 orders").</summary>
public sealed class BbScheduleDay : ObservableObject
{
    private bool _show;
    public BbScheduleDay() { ToggleCommand = new RelayCommand(_ => ShowDetails = !ShowDetails); }
    public DateTime Date { get; init; }
    public string Title => (Date == DateTime.Today ? "Today · " : Date == DateTime.Today.AddDays(1) ? "Tomorrow · " : "") + Date.ToString("dddd – d MMMM");
    public List<BbDeptCount> Lines { get; init; } = new();
    public bool HasLines => Lines.Count > 0;
    public List<string> Details { get; init; } = new();
    public bool ShowDetails { get => _show; set => Set(ref _show, value); }
    public ICommand ToggleCommand { get; }
}

/// <summary>v0.6.14 an order that needs attention: a headline, a short reason and the next action (details for the Admin).</summary>
public sealed class BbAttentionRow : ObservableObject
{
    private bool _show;
    public BbAttentionRow() { ToggleCommand = new RelayCommand(_ => ShowDetails = !ShowDetails); }
    public BbOrderPlan Plan { get; init; } = null!;
    public DateTime Today { get; init; }
    public string Header => $"{Plan.Order.NumberText} – {Plan.Order.Title}";
    public string Headline => BbSimple.Headline(Plan, Today);
    public Brush HeadBrush => BbColors.Solid(BbSimple.StatusLevel(BbSimple.Status(Plan, Today)));
    public string Reason { get; init; } = "";
    public string Action { get; init; } = "";
    public string Due => Plan.Order.DeliveryDate is { } d ? $"Due {d:ddd dd MMM}" : "No delivery date";
    public string Details => string.Join("\n", Plan.Reasons);
    public bool ShowDetails { get => _show; set => Set(ref _show, value); }
    public ICommand ToggleCommand { get; }
}

/// <summary>v0.6.14 an order in a department worker's list (My work).</summary>
public sealed class BbWorkRow
{
    public BbOrderPlan Plan { get; init; } = null!;
    public string Stage { get; init; } = "";
    public DateTime Today { get; init; }
    public bool IsHere { get; init; }
    public string Line => $"{Plan.Order.NumberText} – {Plan.Order.Title} – {Plan.Order.Work.GarmentText} – {Plan.Order.Work.PiecesText}";
    public string Detail { get; init; } = "";
    public string DueText => Plan.Order.DeliveryDate is { } d ? $"Due {d:ddd dd MMM}" : "No delivery date";
    public string WhereText => IsHere ? "Here now" : Plan.Current is { } c ? "Now at " + Workflow.NameOf(c.Stage) : "";
    public string Status => BbSimple.Status(Plan, Today);
    public Brush StatusBrush => BbColors.Solid(BbSimple.StatusLevel(Status));
    public bool Blocked => Plan.Order.FinanceHold;
    public bool CanDone => IsHere && !Blocked && AppSession.User is { } u && (u.IsAdmin || u.HasStage(Stage));
    public string DoneText => $"{Workflow.NameOf(Stage)} done";
}

/// <summary>v0.6.14 one of a worker's departments: today's amount and the orders here now and coming next.</summary>
public sealed class BbWorkDept
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string TodayText { get; init; } = "";
    public string Status { get; init; } = "";
    public Brush StatusBrush { get; init; } = Brushes.Gray;
    public List<BbWorkRow> Now { get; init; } = new();
    public List<BbWorkRow> Next { get; init; } = new();
    public bool HasNow => Now.Count > 0;
    public bool HasNext => Next.Count > 0;
}

/// <summary>A design job in the daily design schedule.</summary>
public sealed class BbDesignRow
{
    public BbDesignJob Job { get; init; } = null!;
    public DateTime Today { get; init; }
    public string NumberText => Job.Plan.Order.NumberText;
    public string Title => Job.Plan.Order.Title;
    public string Customer => Job.Plan.Order.Customer;
    public string Product => Job.Plan.Order.Work.Summary;
    public string HoursText => $"{Job.Minutes / 60:0.#} h";
    public double TodayHours => (Job.Days.TryGetValue(Today, out var m) ? m : 0) / 60;
    public string TodayText => $"{TodayHours:0.#} h today";
    public string DeadlineText => $"Print-ready by {Job.Deadline:ddd dd MMM}";
    public string FinishText => Job.Finish is { } f ? $"Planned finish {f:ddd dd MMM}" : "";
    public string PriorityName => Job.PriorityName;
    public Brush PriorityBrush => Job.PriorityName == "High" ? BbColors.Solid("over") : Job.PriorityName == "Medium" ? BbColors.Solid("full") : BbColors.Solid("low");
    public string Designer => Job.Designer;
    public bool Short => Job.Short;
    public string ShortText => Job.Short ? "Will not be ready in time - move other design work or get help." : "";
    public bool Blocked => Job.Blocked;
    public string DeliveryText => Job.Plan.Order.DeliveryDate is { } d ? $"Delivery {d:ddd dd MMM}" : "No delivery date";
}

/// <summary>One designer's day.</summary>
public sealed class BbDesignerCard
{
    public string Name { get; init; } = "";
    public double TodayHours { get; init; }
    public double AvailableHours { get; init; }
    public string LoadText => $"{TodayHours:0.#} h of {AvailableHours:0.#} h today";
    public double BarValue => AvailableHours <= 0 ? 0 : Math.Min(1, TodayHours / AvailableHours);
    public List<BbDesignRow> Jobs { get; init; } = new();
    public bool HasJobs => Jobs.Count > 0;
}

/// <summary>An editable standard (Settings).</summary>
public sealed class BbStdEdit : ObservableObject
{
    private readonly BbStandard _s;
    public BbStdEdit(string cat, string dept, BbStandard s) { Category = cat; Dept = dept; _s = s; }
    public string Category { get; }
    public string Dept { get; }
    public string CategoryName => BbConfig.CategoryName(Category);
    public string DeptName => BbConfig.DeptName(Dept);
    public string UnitText => Category == "flag" ? "min / sq ft" : Dept == "printing" ? "(paper ÷ speed)" : "min / piece";
    public bool PerUnitEditable => Dept != "printing";
    public double Setup { get => _s.Setup; set { if (Math.Abs(_s.Setup - value) < 1e-9) return; _s.Setup = Math.Max(0, value); _s.Source = "admin"; OnPropertyChanged(); OnPropertyChanged(nameof(SourceText)); } }
    public double PerUnit { get => _s.PerUnit; set { if (Math.Abs(_s.PerUnit - value) < 1e-9) return; _s.PerUnit = Math.Max(0, value); _s.Source = "admin"; OnPropertyChanged(); OnPropertyChanged(nameof(SourceText)); } }
    public string SourceText => _s.Source switch { "admin" => "Set by Admin", "history" => "From finished orders", _ => "Initial - confirm" };
    public bool IsInitial => _s.Source == "initial";
    internal void Changed() { OnPropertyChanged(nameof(Setup)); OnPropertyChanged(nameof(PerUnit)); OnPropertyChanged(nameof(SourceText)); OnPropertyChanged(nameof(IsInitial)); }
}

/// <summary>An editable department (Settings).</summary>
public sealed class BbDeptEdit
{
    public BbDeptEdit(BbDepartment d) { D = d; }
    public BbDepartment D { get; }
    public string Name => BbConfig.DeptName(D.Key);
    public bool IsPrinting => D.Key == "printing";
    public bool IsMachine => D.IsMachineDept;
    public bool IsDesign => D.Key == "design";
    public double EfficiencyPct { get => Math.Round(D.Efficiency * 100, 1); set => D.Efficiency = Math.Clamp(value, 0, 100) / 100.0; }
    public string PeopleText { get => string.Join(", ", D.People); set => D.People = (value ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList(); }
    public string WorkersLabel => IsMachine ? "Operators" : "People";
}

/// <summary>A history row with the "use it" action (Settings).</summary>
public sealed class BbHistoryEdit
{
    public BbHistoryRow Row { get; init; } = null!;
    public string DeptName => BbConfig.DeptName(Row.Dept);
    public string CategoryName => BbConfig.CategoryName(Row.Category);
    public string Text => $"{Row.Samples} order(s) · estimate {Row.EstimateHours:0.#} h · took up to {Row.ActualHours:0.#} h · × {Row.Factor:0.##} · {Row.Confidence} confidence";
}

/// <summary>A working-day checkbox (Settings).</summary>
public sealed class BbDayToggle
{
    private readonly BbConfig _c;
    public BbDayToggle(BbConfig c, int day, string name) { _c = c; Day = day; Name = name; }
    public int Day { get; }
    public string Name { get; }
    public bool IsOn
    {
        get => _c.Workday.Days.Contains(Day);
        set { _c.Workday.Days.Remove(Day); if (value) _c.Workday.Days.Add(Day); _c.Workday.Days.Sort(); }
    }
}

/// <summary>v0.6.14 pressing units per garment of one category (Settings).</summary>
public sealed class BbPressFactor
{
    private readonly BbPressing _p;
    public BbPressFactor(BbPressing p, string cat) { _p = p; Category = cat; }
    public string Category { get; }
    public string Name => BbConfig.CategoryName(Category);
    public double Value { get => _p.Factor(Category); set => _p.Factors[Category] = Math.Clamp(value, 0, 50); }
}

/// <summary>
/// v0.6.14 Build Brain, simple: the Admin sees three summaries (in production, needing attention, production status),
/// each department's status, the coming production days and the orders needing attention with a short reason and the
/// next action ("View details" for the figures). A department employee sees "My work": the orders at their section now
/// and coming next, today's amount and the completion action. The settings live in Admin → Build Brain (Admin only).
/// The engine still does every calculation in the background.
/// </summary>
public sealed class BuildBrainViewModel : ObservableObject
{
    private string _status = "", _settingsStatus = "";
    private BbConfig? _draft;
    private bool _saving, _showDesign;

    public BuildBrainViewModel()
    {
        OpenOrderCommand = new RelayCommand(p => { var id = p switch { BbRiskRow r => r.Plan.Order.Id, BbDesignRow d => d.Job.Plan.Order.Id, BbAttentionRow a => a.Plan.Order.Id, BbWorkRow w => w.Plan.Order.Id, _ => null }; if (id != null) OpenOrder?.Invoke(id); });
        OpenDayCommand = new RelayCommand(p => { if (p is BbScheduleDay d) OpenDay?.Invoke(d.Date); });
        RefreshCommand = new RelayCommand(async _ => await BuildBrainService.Instance.RefreshAsync());
        DesignDoneCommand = new RelayCommand(async p => { if (p is BbDesignRow r) await DesignDoneAsync(r); }, p => CanCompleteDesign && p is BbDesignRow { Blocked: false });
        StageDoneCommand = new RelayCommand(async p => { if (p is BbWorkRow r) await StageDoneAsync(r); }, p => p is BbWorkRow { CanDone: true });
        ToggleDesignCommand = new RelayCommand(_ => ShowDesign = !ShowDesign);
        SaveCommand = new RelayCommand(async _ => await SaveAsync(), _ => _draft != null && !_saving && IsAdmin);
        DiscardCommand = new RelayCommand(_ => { _draft = null; LoadDraft(); SettingsStatus = "Changes discarded."; });
        ResetCommand = new RelayCommand(_ => { _draft = BbConfig.Defaults(); FillDraft(); SettingsStatus = "Starting values loaded - Save to use them for every PC."; });
        UseHistoryCommand = new RelayCommand(p => { if (p is BbHistoryEdit h) UseHistory(h); });
        AddHolidayCommand = new RelayCommand(_ => AddHoliday());
        RemoveHolidayCommand = new RelayCommand(p => { if (p is BbHoliday h && _draft != null) { _draft.Holidays.Remove(h); Holidays.Remove(h); } });
        AddDowntimeCommand = new RelayCommand(_ => AddDowntime());
        RemoveDowntimeCommand = new RelayCommand(p => { if (p is BbDowntime d && _draft != null) { _draft.Downtime.Remove(d); Downtime.Remove(d); } });
    }

    public Action<string>? OpenOrder { get; set; }
    public Action<DateTime>? OpenDay { get; set; }

    public bool IsAdmin => AppSession.User?.IsAdmin == true;
    /// <summary>A department employee: "My work" instead of the factory overview.</summary>
    public bool IsWorkerView => AppSession.User?.IsDeptWorker == true;
    public bool IsManagerView => !IsWorkerView;
    public string PageTitle => IsWorkerView ? "My work" : "Build Brain";
    public bool CanCompleteDesign => AppSession.User is { } u && (u.IsAdmin || u.HasStage(Workflow.Design));
    /// <summary>The design schedule shows for the Admin / managers (collapsed) and for designers.</summary>
    public bool ShowsDesignSchedule => IsManagerView || AppSession.User?.HasStage(Workflow.Design) == true;
    public bool ShowDesign { get => _showDesign; set => Set(ref _showDesign, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string SettingsStatus { get => _settingsStatus; private set => Set(ref _settingsStatus, value); }

    /// <summary>Admin → Build Brain opens the production configuration.</summary>
    public void OpenSettings() { if (_draft == null) LoadDraft(); }

    // ---- the Admin's page
    public int InProduction { get; private set; }
    public int AttentionCount { get; private set; }
    public string ProductionStatusText { get; private set; } = "";
    public Brush ProductionStatusBrush { get; private set; } = BbColors.Solid("none");
    public ObservableCollection<BbDeptStatusRow> DeptStatuses { get; } = new();
    public ObservableCollection<BbScheduleDay> Schedule { get; } = new();
    public ObservableCollection<BbAttentionRow> Attention { get; } = new();
    public bool HasAttention => Attention.Count > 0;
    public string PlanText { get; private set; } = "";

    // ---- My work (department employees)
    public ObservableCollection<BbWorkDept> WorkDepts { get; } = new();
    public bool HasWorkDepts => WorkDepts.Count > 0;
    public bool ShowNoSections => IsWorkerView && !HasWorkDepts;

    // ---- design schedule
    public ObservableCollection<BbDesignerCard> Designers { get; } = new();
    public ObservableCollection<BbDesignRow> Upcoming { get; } = new();
    public ObservableCollection<BbDesignRow> Overdue { get; } = new();
    public ObservableCollection<BbRiskRow> ReadyForPrinting { get; } = new();
    public ObservableCollection<BbDesignRow> Blocked { get; } = new();
    public bool HasOverdue => Overdue.Count > 0;
    public bool HasBlocked => Blocked.Count > 0;
    public bool HasUpcoming => Upcoming.Count > 0;
    public bool HasReady => ReadyForPrinting.Count > 0;
    public string DesignSummary { get; private set; } = "";

    public ICommand OpenOrderCommand { get; }
    public ICommand OpenDayCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand DesignDoneCommand { get; }
    public ICommand StageDoneCommand { get; }
    public ICommand ToggleDesignCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand DiscardCommand { get; }
    public ICommand ResetCommand { get; }
    public ICommand UseHistoryCommand { get; }
    public ICommand AddHolidayCommand { get; }
    public ICommand RemoveHolidayCommand { get; }
    public ICommand AddDowntimeCommand { get; }
    public ICommand RemoveDowntimeCommand { get; }

    /// <summary>Shows Build Brain's current plan.</summary>
    public void Refresh()
    {
        var plan = BuildBrainService.Instance.Plan;
        Status = BuildBrainService.Instance.Status;
        if (plan == null) return;
        var ops = plan.Orders;
        var today = plan.Calendar.OnOrAfter(plan.Today);
        InProduction = ops.Count(o => o.Risk != "done");
        var attention = ops.Where(o => BbSimple.Status(o, plan.Today) is "Needs attention" or "Delayed").ToList();
        AttentionCount = attention.Count;

        // production status: the worst department today, in words
        DeptStatuses.Clear();
        string worst = "none"; string worstName = "";
        var rank = new[] { "none", "low", "moderate", "high", "full", "over" };
        foreach (var (key, name, _) in BbConfig.DeptOrder)
        {
            var day = plan.Day(key, today);
            bool cfg = plan.Config.Dept(key)?.Configured ?? false;
            string lvl = cfg && day.Load > 0.5 ? plan.Config.Thresholds.Level(day.Utilization) : "none";
            DeptStatuses.Add(new BbDeptStatusRow { Name = name, Status = BbSimple.DeptStatus(plan, key, today), Level = lvl,
                Orders = day.Work.Where(w => w.Minutes > 0.01).Select(w => w.Order).Distinct().Count() });
            if (Array.IndexOf(rank, lvl) > Array.IndexOf(rank, worst)) { worst = lvl; worstName = name; }
        }
        ProductionStatusText = worst switch
        {
            "over" => $"{worstName}: over capacity",
            "full" => $"{worstName}: very busy",
            "high" => $"Busy - {worstName}",
            "none" => InProduction == 0 ? "No orders in production" : "Running normally",
            _ => "Running normally",
        };
        ProductionStatusBrush = BbColors.Solid(worst == "moderate" || worst == "none" ? "low" : worst);
        PlanText = $"Updated {plan.MadeAt.ToLocalTime():HH:mm}";

        // the coming production days
        Schedule.Clear();
        foreach (var d in plan.Calendar.WorkingDays(today, today.AddDays(21)).Take(6))
        {
            var lines = new List<BbDeptCount>(); var details = new List<string>();
            foreach (var (key, name, _) in BbConfig.DeptOrder)
            {
                var day = plan.Day(key, d);
                int n = day.Work.Where(w => w.Minutes > 0.01).Select(w => w.Order).Distinct().Count();
                if (n == 0) continue;
                var lvl = plan.Config.Thresholds.Level(day.Utilization);
                lines.Add(new BbDeptCount { Name = name, Orders = n, Level = lvl == "none" ? "low" : lvl, Status = BbSimple.LevelName(lvl) });
                details.Add(key == "pressing"
                    ? $"{name}: {plan.PressUnits(day.Load):0} of {plan.PressUnits(day.Capacity):0} pressing units"
                    : $"{name}: {day.Load / 60:0.#} h planned of {day.Capacity / 60:0.#} h available");
            }
            Schedule.Add(new BbScheduleDay { Date = d, Lines = lines, Details = details });
        }

        // orders needing attention: short and actionable
        Attention.Clear();
        foreach (var op in attention.OrderBy(o => BbSimple.Status(o, plan.Today) == "Delayed" ? 0 : 1).ThenBy(o => o.Priority))
        {
            var (reason, action) = BbSimple.Explain(op, plan);
            Attention.Add(new BbAttentionRow { Plan = op, Today = plan.Today, Reason = reason, Action = action });
        }

        FillWork(plan, today);
        FillDesign(plan, today);
        foreach (var n in new[] { nameof(InProduction), nameof(AttentionCount), nameof(ProductionStatusText), nameof(ProductionStatusBrush), nameof(PlanText), nameof(HasAttention),
                                  nameof(HasOverdue), nameof(HasBlocked), nameof(HasUpcoming), nameof(HasReady), nameof(DesignSummary), nameof(IsAdmin), nameof(CanCompleteDesign),
                                  nameof(IsWorkerView), nameof(IsManagerView), nameof(PageTitle), nameof(ShowsDesignSchedule), nameof(HasWorkDepts), nameof(ShowNoSections), nameof(ShowDesign) })
            OnPropertyChanged(n);
        if (_draft != null) FillHistory();
    }

    /// <summary>My work: for each of the employee's sections, the orders there now and coming next (most urgent first).</summary>
    private void FillWork(BbPlan plan, DateTime today)
    {
        WorkDepts.Clear();
        var me = AppSession.User;
        if (me is not { IsDeptWorker: true }) return;
        foreach (var (key, name, stage) in BbConfig.DeptOrder.Where(d => me.HasStage(d.Stage)))
        {
            var day = plan.Day(key, today);
            var withStage = plan.Orders.Where(o => o.Remaining.Any(s => s.Stage == stage)).ToList();
            BbWorkRow Row(BbOrderPlan o, bool here)
            {
                var st = o.Remaining.First(s => s.Stage == stage);
                string detail = key == "pressing" ? $"About {plan.PressUnits(st.Minutes):0} pressing units" : o.Order.Work.Summary;
                return new BbWorkRow { Plan = o, Stage = stage, Today = plan.Today, IsHere = here, Detail = detail };
            }
            static int Urgency(BbOrderPlan o) => o.Risk switch { "critical" => 0, "rush" => 1, "busy" => 2, _ => 3 };
            var now = withStage.Where(o => o.Current?.Stage == stage).OrderBy(Urgency).ThenBy(o => o.Priority).Select(o => Row(o, true)).ToList();
            var next = withStage.Where(o => o.Current?.Stage != stage).OrderBy(o => o.Priority).Take(15).Select(o => Row(o, false)).ToList();
            // today = what is planned today and what is already waiting here
            int todayOrders = day.Work.Where(w => w.Minutes > 0.01).Select(w => w.Order).Union(now.Select(r => r.Plan)).Distinct().Count();
            string todayText = key == "pressing"
                ? $"Today: {todayOrders} order{(todayOrders == 1 ? "" : "s")} · about {plan.PressUnits(day.Load):0} of {plan.PressUnits(day.Capacity):0} pressing units"
                : $"Today: {todayOrders} order{(todayOrders == 1 ? "" : "s")} planned";
            var lvl = day.Load > 0.5 ? plan.Config.Thresholds.Level(day.Utilization) : now.Count > 0 ? "low" : "none";
            var status = day.Load > 0.5 || now.Count == 0 ? BbSimple.DeptStatus(plan, key, today) : "Light";
            WorkDepts.Add(new BbWorkDept { Key = key, Name = name, TodayText = todayText, Status = status, StatusBrush = BbColors.Solid(lvl), Now = now, Next = next });
        }
    }

    private void FillDesign(BbPlan plan, DateTime today)
    {
        Designers.Clear(); Upcoming.Clear(); Overdue.Clear(); Blocked.Clear(); ReadyForPrinting.Clear();
        var rows = plan.Design.Select(j => new BbDesignRow { Job = j, Today = today }).ToList();
        var dept = plan.Config.Dept("design");
        double avail = plan.Calendar.DayMinutes(today) * (dept?.Efficiency ?? 0.75) / 60;
        var names = rows.Select(r => r.Designer).Concat(Enumerable.Range(0, Math.Max(1, dept?.Workers ?? 2))
                         .Select(i => dept?.People.ElementAtOrDefault(i) is { Length: > 0 } n ? n : $"Designer {i + 1:00}")).Distinct().ToList();
        // a designer sees their own day first (by name), the Admin sees everyone
        var meName = AppSession.User?.DisplayName ?? "";
        if (IsWorkerView && names.Any(n => n.Equals(meName, StringComparison.OrdinalIgnoreCase))) names = names.Where(n => n.Equals(meName, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var name in names)
        {
            var mine = rows.Where(r => r.Designer == name && !r.Blocked && r.TodayHours > 0.01).OrderByDescending(r => r.Job.PriorityName == "High").ThenBy(r => r.Job.Deadline).ToList();
            Designers.Add(new BbDesignerCard { Name = name, TodayHours = mine.Sum(r => r.TodayHours), AvailableHours = avail, Jobs = mine });
        }
        foreach (var r in rows.Where(r => !r.Blocked && r.TodayHours <= 0.01).OrderBy(r => r.Job.Days.Keys.FirstOrDefault())) Upcoming.Add(r);
        foreach (var r in rows.Where(r => r.Job.Overdue(plan.Today))) Overdue.Add(r);
        foreach (var r in rows.Where(r => r.Blocked)) Blocked.Add(r);
        foreach (var op in plan.Orders.Where(o => o.Current?.Dept == "printing" && o.Stages.Any(s => s.Dept == "design" && s.Done)).OrderBy(o => o.Priority))
            ReadyForPrinting.Add(new BbRiskRow { Plan = op });
        int todayJobs = Designers.Sum(d => d.Jobs.Count);
        DesignSummary = $"{rows.Count} order{(rows.Count == 1 ? "" : "s")} need design · {todayJobs} planned for today";
        if (IsWorkerView && AppSession.User?.HasStage(Workflow.Design) == true) _showDesign = true;
    }

    private async Task DesignDoneAsync(BbDesignRow r)
    {
        if (System.Windows.MessageBox.Show(System.Windows.Application.Current?.MainWindow!, $"Mark the design of {r.NumberText} {r.Title} as done?\n\nOrder Progress shows it as done too and the order goes on to the next section.",
                "Design done", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;
        try
        {
            await PromoApi.Instance.CompleteStageAsync(r.Job.Plan.Order.Id, Workflow.Design);
            Status = $"✔  Design of {r.NumberText} done.";
            await BuildBrainService.Instance.RefreshAsync();
        }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; }
    }

    /// <summary>My work: the employee marks their section done (the same as in Order Progress).</summary>
    private async Task StageDoneAsync(BbWorkRow r)
    {
        if (System.Windows.MessageBox.Show(System.Windows.Application.Current?.MainWindow!, $"Mark {Workflow.NameOf(r.Stage)} of {r.Plan.Order.NumberText} {r.Plan.Order.Title} as done?\n\nThe order goes on to the next section.",
                r.DoneText, System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;
        try
        {
            await PromoApi.Instance.CompleteStageAsync(r.Plan.Order.Id, r.Stage);
            Status = $"✔  {r.DoneText}: {r.Plan.Order.NumberText}.";
            await BuildBrainService.Instance.RefreshAsync();
        }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; }
    }

    // ------------------------------------------------------------------ settings (Admin)
    public BbConfig? Draft => _draft;
    public ObservableCollection<BbDeptEdit> DeptEdits { get; } = new();
    public ObservableCollection<BbStdEdit> StdEdits { get; } = new();
    public ObservableCollection<BbDayToggle> DayToggles { get; } = new();
    public ObservableCollection<BbHoliday> Holidays { get; } = new();
    public ObservableCollection<BbDowntime> Downtime { get; } = new();
    public ObservableCollection<BbHistoryEdit> HistoryRows { get; } = new();
    public ObservableCollection<BbPressFactor> PressFactors { get; } = new();
    public ObservableCollection<KeyValuePair<string, string>> PaperRows { get; } = new();
    public bool HasHistory => HistoryRows.Count > 0;
    public int InitialCount => StdEdits.Count(s => s.IsInitial);
    public string InitialText => InitialCount == 0 ? "All production standards are confirmed." : $"{InitialCount} production standard(s) still use starting values - confirm them with real factory timings.";
    public DateTime? NewHolidayDate { get; set; } = DateTime.Today;
    public string NewHolidayName { get; set; } = "";
    public string NewDowntimeDept { get; set; } = "printing";
    public DateTime? NewDowntimeFrom { get; set; } = DateTime.Today;
    public DateTime? NewDowntimeTo { get; set; } = DateTime.Today;
    public int NewDowntimeUnits { get; set; } = 1;
    public string NewDowntimeNote { get; set; } = "";
    public static IReadOnlyList<KeyValuePair<string, string>> DeptKeys { get; } = BbConfig.DeptOrder.Select(d => new KeyValuePair<string, string>(d.Key, d.Name)).ToList();
    /// <summary>Paper per piece (sq ft) by category - set on the draft.</summary>
    public double PaperSs { get => P("tshirt_ss"); set => SetP("tshirt_ss", value); }
    public double PaperLs { get => P("tshirt_ls"); set => SetP("tshirt_ls", value); }
    public double PaperJacket { get => P("jacket"); set => SetP("jacket", value); }
    public double PaperBottoms { get => P("bottoms"); set => SetP("bottoms", value); }
    private double P(string k) => _draft != null && _draft.PaperSqFt.TryGetValue(k, out var v) ? v : 0;
    private void SetP(string k, double v) { if (_draft != null) _draft.PaperSqFt[k] = Math.Max(0, v); }

    private void LoadDraft() { _draft = BuildBrainService.Instance.Config.Clone(); FillDraft(); }

    private void FillDraft()
    {
        var c = _draft!;
        DeptEdits.Clear();
        foreach (var (key, _, _) in BbConfig.DeptOrder) if (c.Dept(key) is { } d) DeptEdits.Add(new BbDeptEdit(d));
        StdEdits.Clear();
        foreach (var (cat, _) in BbConfig.Categories)
            foreach (var (dept, _, _) in BbConfig.DeptOrder)
                if (dept != "pressing" && c.Standards.TryGetValue(cat, out var m) && m.TryGetValue(dept, out var s)) StdEdits.Add(new BbStdEdit(cat, dept, s));
        // v0.6.14 pressing is planned in units (its own card)
        PressFactors.Clear();
        foreach (var cat in new[] { "tshirt_ss", "tshirt_ls", "jacket", "bottoms", "dtf" }) PressFactors.Add(new BbPressFactor(c.Pressing, cat));
        DayToggles.Clear();
        foreach (var (d, n) in new[] { (1, "Mon"), (2, "Tue"), (3, "Wed"), (4, "Thu"), (5, "Fri"), (6, "Sat"), (0, "Sun") }) DayToggles.Add(new BbDayToggle(c, d, n));
        Holidays.Clear(); foreach (var h in c.Holidays.OrderBy(h => h.Date)) Holidays.Add(h);
        Downtime.Clear(); foreach (var d in c.Downtime.OrderBy(d => d.From)) Downtime.Add(d);
        FillHistory();
        foreach (var n in new[] { nameof(Draft), nameof(PaperSs), nameof(PaperLs), nameof(PaperJacket), nameof(PaperBottoms), nameof(InitialText) }) OnPropertyChanged(n);
    }

    private void FillHistory()
    {
        HistoryRows.Clear();
        foreach (var h in BuildBrainService.Instance.Plan?.History ?? new()) HistoryRows.Add(new BbHistoryEdit { Row = h });
        OnPropertyChanged(nameof(HasHistory));
    }

    /// <summary>Uses what finished orders say for one standard (in the draft - nothing changes until Save).</summary>
    private void UseHistory(BbHistoryEdit h)
    {
        if (_draft == null) return;
        if (h.Row.Dept == "pressing")
        {
            // pressing: finished orders tell how many units the department really presses (kept between conservative and upper)
            var pp = _draft.Pressing;
            double fp = Math.Clamp(h.Row.Factor, 0.25, 4);
            pp.PlanUnits = Math.Round(Math.Clamp(pp.PlanUnits / fp, pp.ConservativeUnits, pp.UpperUnits), 0);
            OnPropertyChanged(nameof(Draft));
            SettingsStatus = $"Pressing planning target {pp.PlanUnits:0} units a day in the draft - press Save to use it.";
            return;
        }
        var cat = h.Row.Category;
        if (!_draft.Standards.TryGetValue(cat, out var m) || !m.TryGetValue(h.Row.Dept, out var s)) return;
        double f = Math.Clamp(h.Row.Factor, 0.25, 4);
        s.Setup = Math.Round(s.Setup * f, 1); s.PerUnit = Math.Round(s.PerUnit * f, 2); s.Source = "history";
        foreach (var e in StdEdits.Where(e => e.Category == cat && e.Dept == h.Row.Dept)) e.Changed();
        if (h.Row.Dept == "printing" && _draft.Dept("printing") is { SqFtPerHour: > 0 } pr) pr.SqFtPerHour = Math.Round(pr.SqFtPerHour / f, 0);
        OnPropertyChanged(nameof(InitialText));
        SettingsStatus = $"{BbConfig.DeptName(h.Row.Dept)} for {BbConfig.CategoryName(cat).ToLowerInvariant()} × {f:0.##} in the draft - press Save to use it. (Finished-order times include waiting, so check the number first.)";
    }

    private void AddHoliday()
    {
        if (_draft == null || NewHolidayDate is not { } d) return;
        if (_draft.Holidays.Any(h => h.Date.Date == d.Date)) { SettingsStatus = "That day is a holiday already."; return; }
        var h = new BbHoliday { Date = d.Date, Name = NewHolidayName.Trim().Length > 0 ? NewHolidayName.Trim() : "Holiday" };
        _draft.Holidays.Add(h); Holidays.Add(h);
        NewHolidayName = ""; OnPropertyChanged(nameof(NewHolidayName));
    }

    private void AddDowntime()
    {
        if (_draft == null || NewDowntimeFrom is not { } f) return;
        var t = NewDowntimeTo ?? f;
        if (t < f) (f, t) = (t, f);
        var d = new BbDowntime { Dept = NewDowntimeDept, From = f.Date, To = t.Date, Units = Math.Max(1, NewDowntimeUnits), Note = NewDowntimeNote.Trim() };
        _draft.Downtime.Add(d); Downtime.Add(d);
        NewDowntimeNote = ""; OnPropertyChanged(nameof(NewDowntimeNote));
    }

    private async Task SaveAsync()
    {
        if (_draft == null) return;
        var pr = _draft.Pressing;
        if (pr.ConservativeUnits <= 0 || pr.UpperUnits < pr.ConservativeUnits || pr.PlanUnits < pr.ConservativeUnits || pr.PlanUnits > pr.UpperUnits)
        { SettingsStatus = "⚠  Pressing: the planning target must be between the conservative and the upper units a day."; return; }
        _saving = true;
        try
        {
            var msg = await BuildBrainService.Instance.SaveConfigAsync(_draft);
            SettingsStatus = msg == null ? "✔  Saved - every PC plans with these settings now." : "⚠  " + msg;
            if (msg == null) LoadDraft();
        }
        finally { _saving = false; CommandManager.InvalidateRequerySuggested(); }
    }
}
