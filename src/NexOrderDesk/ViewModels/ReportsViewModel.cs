using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.ViewModels;

/// <summary>A bar of the income chart.</summary>
public sealed class IncomeBar
{
    public IncomeBar(IncomeRow r, string label, decimal max)
    {
        Row = r; Label = label;
        double m = (double)Math.Max(1, max);
        ReceivedRatio = (double)r.Received / m;
        WaitingRatio = (double)r.Waiting / m;
    }
    public IncomeRow Row { get; }
    public string Label { get; }
    public double ReceivedRatio { get; }
    public double WaitingRatio { get; }
    public string ReceivedText => Money.Rs(Row.Received);
    public string WaitingText => Row.Waiting > 0 ? "+" + Money.Rs(Row.Waiting) + " waiting" : "";
    public string OrdersText => Row.Orders > 0 ? $"{Row.Orders} order(s) · {Money.Rs(Row.OrderValue)}" : "";
    public string Tip => $"{Label}\nReceived (verified): {Money.Rs(Row.Received)}\nWaiting for Finance: {Money.Rs(Row.Waiting)}\n{Row.Payments} payment(s)\nNew orders: {Row.Orders} worth {Money.Rs(Row.OrderValue)}";
}

/// <summary>
/// v0.6 Reports (Owners, Finance, Admin): money received today / this week / month / year, waiting payments, outstanding
/// balances, income by day, month or year, and every payment with its order.
/// </summary>
public sealed class ReportsViewModel : ObservableObject
{
    private string _group = "day", _status = "", _search = "", _payFilter = "all";
    private bool _busy;
    private DateTime _from = DateTime.Today.AddDays(-30), _to = DateTime.Today;
    private JsonElement? _sum;
    private List<PaymentRow> _payments = new();

    public ReportsViewModel()
    {
        GroupCommand = new RelayCommand(p => { if (p is string g) { Group = g; _ = LoadIncomeAsync(); } });
        RefreshCommand = new RelayCommand(async _ => await LoadAsync());
        ExportCommand = new RelayCommand(_ => Export());
        PayFilterCommand = new RelayCommand(p => { if (p is string f) PayFilter = f; });
        OpenOrderCommand = new RelayCommand(p => { if (p is PaymentRow r && r.OrderId.Length > 0) OpenOrder?.Invoke(r.OrderId, r.OrderNumber); });
        PayCommand = new RelayCommand(p => { if (p is OutstandingRow o) OpenCustomer?.Invoke(o.Customer); });
    }

    public Action<string, string>? OpenOrder { get; set; }

    /// <summary>v0.6.14 Reports → Financial reports.</summary>
    public FinancialReportsViewModel Financial { get; } = new();
    /// <summary>v0.7.1 Reports → Designers, Marketing, Order advantage.</summary>
    public PerformanceReportsViewModel Performance { get; } = new();

    // v0.7.1 the tab: income | financial | designers | marketing | advantage
    private string _tab = "income";
    public string Tab
    {
        get => _tab;
        set
        {
            if (!Set(ref _tab, value)) return;
            foreach (var n in new[] { nameof(ShowIncome), nameof(ShowFinancial), nameof(ShowDesigners), nameof(ShowMarketing), nameof(ShowAdvantage), nameof(ShowPerformance), nameof(ShowIncomeTools) })
                OnPropertyChanged(n);
            if (value == "financial" && !Financial.IsLoaded) _ = Financial.LoadAsync();
            if (value is PerformanceReportsViewModel.Designers or PerformanceReportsViewModel.Marketing or PerformanceReportsViewModel.Advantage)
            {
                Performance.Mode = value;
                if (!Performance.IsLoaded) _ = Performance.LoadAsync();
            }
        }
    }
    public bool ShowFinancial { get => _tab == "financial"; set { if (value) Tab = "financial"; } }
    public bool ShowIncome { get => _tab == "income"; set { if (value) Tab = "income"; } }
    public bool ShowDesigners { get => _tab == PerformanceReportsViewModel.Designers; set { if (value) Tab = PerformanceReportsViewModel.Designers; } }
    public bool ShowMarketing { get => _tab == PerformanceReportsViewModel.Marketing; set { if (value) Tab = PerformanceReportsViewModel.Marketing; } }
    public bool ShowAdvantage { get => _tab == PerformanceReportsViewModel.Advantage; set { if (value) Tab = PerformanceReportsViewModel.Advantage; } }
    public bool ShowPerformance => ShowDesigners || ShowMarketing || ShowAdvantage;
    /// <summary>Refresh / Export to Excel / the income note belong to the Income tab.</summary>
    public bool ShowIncomeTools => ShowIncome;
    public Action<string>? OpenCustomer { get; set; }

    public bool IsBusy { get => _busy; private set => Set(ref _busy, value); }
    public string Status { get => _status; set => Set(ref _status, value ?? ""); }
    public string Group { get => _group; set { if (Set(ref _group, value)) { var (f, t) = RangeFor(value); _from = f; _to = t; foreach (var n in new[] { nameof(IsDaily), nameof(IsMonthly), nameof(IsYearly), nameof(From), nameof(To), nameof(ChartTitle) }) OnPropertyChanged(n); } } }
    public bool IsDaily { get => _group == "day"; set { if (value) { Group = "day"; _ = LoadIncomeAsync(); } } }
    public bool IsMonthly { get => _group == "month"; set { if (value) { Group = "month"; _ = LoadIncomeAsync(); } } }
    public bool IsYearly { get => _group == "year"; set { if (value) { Group = "year"; _ = LoadIncomeAsync(); } } }
    public DateTime From { get => _from; set { if (Set(ref _from, value.Date)) _ = LoadIncomeAsync(); } }
    public DateTime To { get => _to; set { if (Set(ref _to, value.Date)) _ = LoadIncomeAsync(); } }
    public string ChartTitle => _group switch { "month" => "Income by month", "year" => "Income by year", _ => "Daily income" };

    private static (DateTime, DateTime) RangeFor(string g) => g switch
    {
        "month" => (new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-11), DateTime.Today),
        "year" => (new DateTime(DateTime.Today.Year - 4, 1, 1), DateTime.Today),
        _ => (DateTime.Today.AddDays(-30), DateTime.Today),
    };

    // ---- summary
    private decimal N(string k) => _sum is { } s && s.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : 0;
    public string TodayText => Money.Rs(N("today"));
    public string WeekText => Money.Rs(N("week"));
    public string MonthText => Money.Rs(N("month"));
    public string YearText => Money.Rs(N("year"));
    public string WaitingText => Money.Rs(N("waiting"));
    public string WaitingCountText => $"{N("waiting_count"):0} payment(s) to verify";
    public string OutstandingText => Money.Rs(N("outstanding"));
    public string OutstandingCountText => $"{N("outstanding_orders"):0} order(s) with a balance";
    public string OrderValueMonthText => Money.Rs(N("order_value_month"));
    public decimal MonthReceived => N("month");

    public ObservableCollection<IncomeBar> Bars { get; } = new();
    public string PeriodTotalText => Money.Rs(Bars.Sum(b => b.Row.Received));
    public string PeriodWaitingText => Money.Rs(Bars.Sum(b => b.Row.Waiting));
    public string PeriodOrdersText => $"{Bars.Sum(b => b.Row.Orders)} orders · {Money.Rs(Bars.Sum(b => b.Row.OrderValue))}";
    public string AverageText => Bars.Count == 0 ? "-" : Money.Rs(Math.Round(Bars.Sum(b => b.Row.Received) / Math.Max(1, PeriodCount()), 0));
    public string AverageLabel => _group switch { "month" => "Average per month", "year" => "Average per year", _ => "Average per day" };

    private int PeriodCount() => _group switch
    {
        "month" => (_to.Year - _from.Year) * 12 + _to.Month - _from.Month + 1,
        "year" => _to.Year - _from.Year + 1,
        _ => (int)(_to - _from).TotalDays + 1,
    };

    public ObservableCollection<OutstandingRow> Outstanding { get; } = new();
    public bool HasOutstanding => Outstanding.Count > 0;
    public ObservableCollection<PaymentRow> Payments { get; } = new();
    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) FilterPayments(); } }
    public string PayFilter { get => _payFilter; set { if (Set(ref _payFilter, value)) FilterPayments(); } }
    public string PaymentsTotalText => $"{Payments.Count} payments · {Money.Rs(Payments.Where(p => p.IsApproved).Sum(p => p.Amount))} verified";

    public ICommand GroupCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand PayFilterCommand { get; }
    public ICommand OpenOrderCommand { get; }
    public ICommand PayCommand { get; }

    public async Task LoadAsync()
    {
        if (!AppSession.IsOnline || _busy) return;
        IsBusy = true; Status = "";
        try
        {
            var api = PromoApi.Instance;
            var sumTask = api.ReportSummaryAsync();
            var outTask = api.OutstandingAsync();
            var payTask = api.PaymentHistoryAsync("", 600);
            _sum = await sumTask;
            foreach (var n in new[] { nameof(TodayText), nameof(WeekText), nameof(MonthText), nameof(YearText), nameof(WaitingText), nameof(WaitingCountText),
                         nameof(OutstandingText), nameof(OutstandingCountText), nameof(OrderValueMonthText), nameof(MonthReceived) })
                OnPropertyChanged(n);
            Outstanding.Clear(); foreach (var o in await outTask) Outstanding.Add(o);
            OnPropertyChanged(nameof(HasOutstanding));
            _payments = await payTask;
            FilterPayments();
            await LoadIncomeAsync();
        }
        catch (CloudException ex) { Status = ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task LoadIncomeAsync()
    {
        if (!AppSession.IsOnline) return;
        try
        {
            var rows = await PromoApi.Instance.IncomeAsync(_from, _to, _group);
            // every period shows (also the ones without money)
            var all = new List<IncomeRow>();
            var byDate = rows.ToDictionary(r => r.Period);
            for (var d = Start(_from); d <= _to; d = Step(d))
                all.Add(byDate.TryGetValue(d, out var r) ? r : new IncomeRow { PeriodText = d.ToString("yyyy-MM-dd") });
            var max = all.Count == 0 ? 1 : all.Max(r => r.Received + r.Waiting);
            Bars.Clear();
            foreach (var r in all.AsEnumerable().Reverse()) Bars.Add(new IncomeBar(r, Label(r.Period), max));
            foreach (var n in new[] { nameof(PeriodTotalText), nameof(PeriodWaitingText), nameof(PeriodOrdersText), nameof(AverageText), nameof(AverageLabel) })
                OnPropertyChanged(n);
        }
        catch (CloudException ex) { Status = ex.Message; }
    }

    private DateTime Start(DateTime d) => _group switch { "month" => new DateTime(d.Year, d.Month, 1), "year" => new DateTime(d.Year, 1, 1), _ => d.Date };
    private DateTime Step(DateTime d) => _group switch { "month" => d.AddMonths(1), "year" => d.AddYears(1), _ => d.AddDays(1) };
    private string Label(DateTime d) => _group switch
    {
        "month" => d.ToString("MMMM yyyy"), "year" => d.Year.ToString(),
        _ => d == DateTime.Today ? "Today" : d == DateTime.Today.AddDays(-1) ? "Yesterday" : d.ToString("ddd dd MMM"),
    };

    private void FilterPayments()
    {
        var q = _search.Trim();
        Payments.Clear();
        foreach (var p in _payments.Where(p => _payFilter switch { "verified" => p.IsApproved, "waiting" => p.IsPending, "rejected" => p.IsRejected, _ => true })
                     .Where(p => q.Length == 0 || $"{p.OrderNumber} {p.OrderName} {p.Customer} {p.Reference} {p.PaymentNo}".Contains(q, StringComparison.OrdinalIgnoreCase)))
            Payments.Add(p);
        OnPropertyChanged(nameof(PaymentsTotalText));
    }

    /// <summary>v0.6.14 saves the income, the payments shown and the outstanding balances as a formatted Excel workbook.</summary>
    private void Export()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = $"PromoSys report {DateTime.Today:yyyy-MM-dd}.xlsx" };
        if (dlg.ShowDialog() != true) return;
        try { WriteExcel(dlg.FileName); Status = "✔  Saved " + System.IO.Path.GetFileName(dlg.FileName); }
        catch (System.IO.IOException ex) { Status = "⚠  " + ex.Message; }
    }

    internal void WriteExcel(string path)
    {
        var made = "Generated " + DateTime.Now.ToString("dd MMM yyyy, hh:mm tt") + " by " + AppSession.UserName;
        var bars = Bars.Reverse().ToList();
        var income = new Services.XlsxSheet
        {
            Name = ChartTitle, Title = ChartTitle, Subtitle = $"{_from:dd MMM yyyy} - {_to:dd MMM yyyy}   ·   {made}",
            Columns = new Services.XlsxColumn[] { new("Period", 18), new("Received (verified)", 0, Services.XlsxKind.Money), new("Waiting for Finance", 0, Services.XlsxKind.Money),
                      new("Payments", 0, Services.XlsxKind.Number), new("New orders", 0, Services.XlsxKind.Number), new("Order value", 0, Services.XlsxKind.Money) },
            Rows = bars.Select(b => new object?[] { b.Label, b.Row.Received, b.Row.Waiting, b.Row.Payments, b.Row.Orders, b.Row.OrderValue }),
            Totals = new object?[] { $"Total ({bars.Count} periods)", bars.Sum(b => b.Row.Received), bars.Sum(b => b.Row.Waiting), bars.Sum(b => b.Row.Payments), bars.Sum(b => b.Row.Orders), bars.Sum(b => b.Row.OrderValue) },
        };
        var pays = Payments.ToList();
        var payments = new Services.XlsxSheet
        {
            Name = "Payments", Title = "Payments", Subtitle = (PayFilter == "all" ? "All payments" : PayFilter switch { "verified" => "Verified payments", "waiting" => "Waiting for Finance", _ => "Rejected payments" })
                                                         + (Search.Length > 0 ? $"   ·   search \"{Search}\"" : "") + "   ·   " + made,
            Columns = new Services.XlsxColumn[] { new("Payment No", 0, Services.XlsxKind.Number), new("Paid On", 0, Services.XlsxKind.Date), new("Order", 0), new("Order Name", 28), new("Customer", 26),
                      new("Type", 0), new("Amount", 0, Services.XlsxKind.Money), new("Status", 0), new("Invoice No", 0), new("Entered By", 0) },
            Rows = pays.Select(p => new object?[] { p.PaymentNo, p.PaidOn, p.OrderNumber, p.OrderName, p.Customer, p.Kind switch { "advance" => "ADV", "full" => "FULL", "sample" => "SAMPLE", _ => p.Kind },
                                                    p.Amount, p.Status switch { "approved" => "Verified", "rejected" => "Rejected", _ => "Waiting" }, p.Reference, p.CreatedByName }),
            Totals = new object?[] { $"Total ({pays.Count} payments)", null, null, null, null, null, pays.Sum(p => p.Amount), null, null, null },
        };
        var outs = Outstanding.ToList();
        var outstanding = new Services.XlsxSheet
        {
            Name = "Outstanding", Title = "Outstanding balances by customer", Subtitle = made,
            Columns = new Services.XlsxColumn[] { new("Customer", 30), new("Orders", 0, Services.XlsxKind.Number), new("Total", 0, Services.XlsxKind.Money), new("Paid", 0, Services.XlsxKind.Money), new("Balance", 0, Services.XlsxKind.Money) },
            Rows = outs.Select(o => new object?[] { o.Customer, o.Orders, o.Total, o.Paid, o.Pending }),
            Totals = new object?[] { $"Total ({outs.Count} customers)", outs.Sum(o => o.Orders), outs.Sum(o => o.Total), outs.Sum(o => o.Paid), outs.Sum(o => o.Pending) },
        };
        Services.XlsxWriter.WriteBook(path, "PromoSys report", new[] { income, payments, outstanding });
    }
}
