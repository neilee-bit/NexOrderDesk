using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Core.BuildBrain;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>An order with its delivery risk (Build Brain overview).</summary>
public sealed class BbRiskRow
{
    public BbOrderPlan Plan { get; init; } = null!;
    public string NumberText => Plan.Order.NumberText;
    public string Title => Plan.Order.Title;
    public string Customer => Plan.Order.Customer;
    public string RiskName => Plan.RiskName;
    public Brush RiskBrush => BbRisk.Brush(Plan.Risk);
    public string DeliveryText => Plan.Order.DeliveryDate is { } d ? d.ToString("ddd dd MMM") : "-";
    public string PredictedText => Plan.Predicted is { } p ? p.ToString("ddd dd MMM") : "-";
    public string StageText => Plan.Current is { } c ? Workflow.NameOf(c.Stage) : "";
    public string WorkText => $"{Plan.Order.Work.Summary} · {Plan.RemainingMinutes / 60:0.#} h of work open";
    public string Reasons => string.Join("\n", Plan.Reasons);
}

/// <summary>A cell of the department × day load grid.</summary>
public sealed class BbLoadCell
{
    public DateTime Date { get; init; }
    public string Level { get; init; } = "none";
    public double Utilization { get; init; }
    public bool Configured { get; init; }
    public string Text => !Configured ? "–" : Level == "none" ? "" : Utilization >= 999 ? "!" : $"{Utilization:0}";
    public Brush Fill => BbColors.Fill(Level);
    public Brush Edge => BbColors.Edge(Level);
    public string Tip { get; init; } = "";
}

public sealed class BbLoadRow
{
    public string Name { get; init; } = "";
    public List<BbLoadCell> Cells { get; init; } = new();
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
    public string ShortText => Job.Short ? "Design capacity shortage: planned finish is after the print-ready deadline." : "";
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

/// <summary>
/// v0.6.13 Build Brain section: delivery risk of every order in production with the reasons, the department load of the
/// coming working days, the automatic daily design schedule (from Order Progress: Design done there = done here, one
/// source of truth), and the Admin's settings (factory, standards, calendar, rules, what finished orders say).
/// </summary>
public sealed class BuildBrainViewModel : ObservableObject
{
    private string _tab = "overview", _riskFilter = "risk", _status = "", _settingsStatus = "";
    private BbConfig? _draft;
    private bool _saving;

    public BuildBrainViewModel()
    {
        OpenOrderCommand = new RelayCommand(p => { var id = p switch { BbRiskRow r => r.Plan.Order.Id, BbDesignRow d => d.Job.Plan.Order.Id, _ => null }; if (id != null) OpenOrder?.Invoke(id); });
        OpenDayCommand = new RelayCommand(p => { if (p is BbLoadCell c) OpenDay?.Invoke(c.Date); });
        RefreshCommand = new RelayCommand(async _ => await BuildBrainService.Instance.RefreshAsync());
        DesignDoneCommand = new RelayCommand(async p => { if (p is BbDesignRow r) await DesignDoneAsync(r); }, p => CanCompleteDesign && p is BbDesignRow { Blocked: false });
        SaveCommand = new RelayCommand(async _ => await SaveAsync(), _ => _draft != null && !_saving && IsAdmin);
        DiscardCommand = new RelayCommand(_ => { _draft = null; LoadDraft(); SettingsStatus = "Changes discarded."; });
        ResetCommand = new RelayCommand(_ => { _draft = BbConfig.Defaults(); FillDraft(); SettingsStatus = "Starting values loaded - Save to use them for every PC."; });
        UseHistoryCommand = new RelayCommand(p => { if (p is BbHistoryEdit h) UseHistory(h); });
        AddHolidayCommand = new RelayCommand(_ => AddHoliday());
        RemoveHolidayCommand = new RelayCommand(p => { if (p is BbHoliday h && _draft != null) { _draft.Holidays.Remove(h); Holidays.Remove(h); } });
        AddDowntimeCommand = new RelayCommand(_ => AddDowntime());
        RemoveDowntimeCommand = new RelayCommand(p => { if (p is BbDowntime d && _draft != null) { _draft.Downtime.Remove(d); Downtime.Remove(d); } });
        RiskFilterCommand = new RelayCommand(p => { if (p is string f) { _riskFilter = f; OnPropertyChanged(nameof(RiskFilter)); FillRisk(); } });
    }

    public Action<string>? OpenOrder { get; set; }
    public Action<DateTime>? OpenDay { get; set; }

    public bool IsAdmin => AppSession.User?.IsAdmin == true;
    public bool CanCompleteDesign => AppSession.User is { } u && (u.IsAdmin || u.HasStage(Workflow.Design));
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string SettingsStatus { get => _settingsStatus; private set => Set(ref _settingsStatus, value); }

    // ---- tabs
    private void SetTab(string t)
    {
        _tab = t;
        foreach (var n in new[] { nameof(TabOverview), nameof(TabDesign), nameof(TabSettings) }) OnPropertyChanged(n);
        if (t == "settings" && _draft == null) LoadDraft();
        else Refresh();
    }
    public bool TabOverview { get => _tab == "overview"; set { if (value) SetTab("overview"); } }
    public bool TabDesign { get => _tab == "design"; set { if (value) SetTab("design"); } }
    public bool TabSettings { get => _tab == "settings"; set { if (value) SetTab("settings"); } }

    // ---- overview
    public int InProduction { get; private set; }
    public int CriticalCount { get; private set; }
    public int RushCount { get; private set; }
    public int BusyCount { get; private set; }
    public int NormalCount { get; private set; }
    public string BusiestText { get; private set; } = "";
    public string RiskFilter => _riskFilter;
    public ObservableCollection<BbRiskRow> RiskRows { get; } = new();
    public bool HasRiskRows => RiskRows.Count > 0;
    public ObservableCollection<BbLoadRow> LoadRows { get; } = new();
    public ObservableCollection<string> LoadDays { get; } = new();
    public string PlanText { get; private set; } = "";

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
    public ICommand SaveCommand { get; }
    public ICommand DiscardCommand { get; }
    public ICommand ResetCommand { get; }
    public ICommand UseHistoryCommand { get; }
    public ICommand AddHolidayCommand { get; }
    public ICommand RemoveHolidayCommand { get; }
    public ICommand AddDowntimeCommand { get; }
    public ICommand RemoveDowntimeCommand { get; }
    public ICommand RiskFilterCommand { get; }

    /// <summary>Shows Build Brain's current plan.</summary>
    public void Refresh()
    {
        var plan = BuildBrainService.Instance.Plan;
        Status = BuildBrainService.Instance.Status;
        if (plan == null) return;
        var ops = plan.Orders;
        InProduction = ops.Count;
        CriticalCount = ops.Count(o => o.Risk == "critical");
        RushCount = ops.Count(o => o.Risk == "rush");
        BusyCount = ops.Count(o => o.Risk == "busy");
        NormalCount = ops.Count(o => o.Risk == "normal");
        var week = plan.Calendar.WorkingDays(plan.Today, plan.Today.AddDays(9)).Take(6).ToList();
        var busiest = BbConfig.DeptOrder.Where(d => plan.Config.Dept(d.Key)?.Configured ?? false)
            .Select(d => (d.Name, Load: week.Sum(x => plan.Day(d.Key, x).Load), Cap: week.Sum(x => plan.Day(d.Key, x).Capacity)))
            .Where(x => x.Cap > 0).OrderByDescending(x => x.Load / x.Cap).FirstOrDefault();
        BusiestText = busiest.Name == null ? "-" : $"{busiest.Name} {busiest.Load / busiest.Cap * 100:0}%";
        PlanText = $"Planned {plan.MadeAt.ToLocalTime():HH:mm} from {ops.Count} orders in production · {BuildBrainService.Instance.SavedText}";
        FillRisk();

        LoadDays.Clear(); LoadRows.Clear();
        var days = plan.Calendar.WorkingDays(plan.Today, plan.Today.AddDays(30)).Take(12).ToList();
        foreach (var d in days) LoadDays.Add(d.ToString("ddd dd"));
        foreach (var (key, name, _) in BbConfig.DeptOrder)
        {
            bool cfg = plan.Config.Dept(key)?.Configured ?? false;
            LoadRows.Add(new BbLoadRow
            {
                Name = name,
                Cells = days.Select(d =>
                {
                    var x = plan.Day(key, d);
                    var lvl = cfg ? plan.Config.Thresholds.Level(x.Utilization) : "none";
                    return new BbLoadCell
                    {
                        Date = d, Configured = cfg, Utilization = x.Utilization, Level = lvl,
                        Tip = cfg ? $"{name} · {d:ddd dd MMM}\n{x.Load / 60:0.#} h of {x.Capacity / 60:0.#} h ({Math.Min(999, x.Utilization):0}%)\n{x.Work.Select(w => w.Order).Distinct().Count()} order(s) · click for the day" : $"{name} is not set up in Build Brain settings",
                    };
                }).ToList(),
            });
        }

        // design schedule
        Designers.Clear(); Upcoming.Clear(); Overdue.Clear(); Blocked.Clear(); ReadyForPrinting.Clear();
        var today = plan.Calendar.OnOrAfter(plan.Today);
        var rows = plan.Design.Select(j => new BbDesignRow { Job = j, Today = today }).ToList();
        var dept = plan.Config.Dept("design");
        double avail = plan.Calendar.DayMinutes(today) * (dept?.Efficiency ?? 0.75) / 60;
        foreach (var name in rows.Select(r => r.Designer).Concat(Enumerable.Range(0, Math.Max(1, dept?.Workers ?? 2))
                     .Select(i => dept?.People.ElementAtOrDefault(i) is { Length: > 0 } n ? n : $"Designer {i + 1:00}")).Distinct())
        {
            var mine = rows.Where(r => r.Designer == name && !r.Blocked && r.TodayHours > 0.01).OrderByDescending(r => r.Job.PriorityName == "High").ThenBy(r => r.Job.Deadline).ToList();
            Designers.Add(new BbDesignerCard { Name = name, TodayHours = mine.Sum(r => r.TodayHours), AvailableHours = avail, Jobs = mine });
        }
        foreach (var r in rows.Where(r => !r.Blocked && r.TodayHours <= 0.01).OrderBy(r => r.Job.Days.Keys.FirstOrDefault())) Upcoming.Add(r);
        foreach (var r in rows.Where(r => r.Job.Overdue(plan.Today))) Overdue.Add(r);
        foreach (var r in rows.Where(r => r.Blocked)) Blocked.Add(r);
        foreach (var op in ops.Where(o => o.Current?.Dept == "printing" && o.Stages.Any(s => s.Dept == "design" && s.Done)).OrderBy(o => o.Priority))
            ReadyForPrinting.Add(new BbRiskRow { Plan = op });
        double total = rows.Sum(r => r.Job.Minutes) / 60;
        DesignSummary = $"{rows.Count} order(s) need design · {total:0.#} h of design work · {Designers.Count} designer(s) × {avail:0.#} h a day";

        foreach (var n in new[] { nameof(InProduction), nameof(CriticalCount), nameof(RushCount), nameof(BusyCount), nameof(NormalCount), nameof(BusiestText), nameof(PlanText),
                                  nameof(HasOverdue), nameof(HasBlocked), nameof(HasUpcoming), nameof(HasReady), nameof(DesignSummary), nameof(IsAdmin), nameof(CanCompleteDesign) })
            OnPropertyChanged(n);
        if (_draft == null && TabSettings) LoadDraft();
        else if (TabSettings) FillHistory();
    }

    private void FillRisk()
    {
        var plan = BuildBrainService.Instance.Plan;
        RiskRows.Clear();
        if (plan == null) return;
        var rank = new Dictionary<string, int> { ["critical"] = 0, ["rush"] = 1, ["busy"] = 2, ["normal"] = 3 };
        foreach (var op in plan.Orders.Where(o => _riskFilter == "all" || (_riskFilter == "risk" ? o.Risk is "critical" or "rush" or "busy" : o.Risk == _riskFilter))
                     .OrderBy(o => rank.TryGetValue(o.Risk, out var r) ? r : 9).ThenBy(o => o.Priority))
            RiskRows.Add(new BbRiskRow { Plan = op });
        OnPropertyChanged(nameof(HasRiskRows));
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

    // ------------------------------------------------------------------ settings (Admin)
    public BbConfig? Draft => _draft;
    public ObservableCollection<BbDeptEdit> DeptEdits { get; } = new();
    public ObservableCollection<BbStdEdit> StdEdits { get; } = new();
    public ObservableCollection<BbDayToggle> DayToggles { get; } = new();
    public ObservableCollection<BbHoliday> Holidays { get; } = new();
    public ObservableCollection<BbDowntime> Downtime { get; } = new();
    public ObservableCollection<BbHistoryEdit> HistoryRows { get; } = new();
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
                if (c.Standards.TryGetValue(cat, out var m) && m.TryGetValue(dept, out var s)) StdEdits.Add(new BbStdEdit(cat, dept, s));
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
