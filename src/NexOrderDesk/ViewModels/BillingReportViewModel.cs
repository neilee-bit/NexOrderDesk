using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>A line of the Customer History / Total Outstanding report: one invoice, or one customer with all their invoices.</summary>
public sealed class BillingLine
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public string Customer { get; init; } = "";
    public string Phone { get; init; } = "";
    public string InvoiceNo { get; init; } = "";
    public string ProductLine { get; init; } = "";
    public DateTime? InvoiceDate { get; init; }
    public DateTime? DueDate { get; init; }
    public decimal Amount { get; init; }
    public decimal Paid { get; init; }
    public decimal Adjustments { get; init; }
    public decimal Final { get; init; }
    public decimal Outstanding { get; init; }
    public int Invoices { get; init; } = 1;
    public string? CustomerId { get; init; }
    /// <summary>v0.6.9 the invoice behind the line (null for a line per customer).</summary>
    public CustomerInvoiceRow? Source { get; init; }
    /// <summary>Days since the invoice date (age of what is owed); null without a date.</summary>
    public int? AgeDays => InvoiceDate is { } d ? Math.Max(0, (int)(DateTime.Today - d).TotalDays) : null;
    public string AgeBucket => AgeDays switch { null => "nodate", <= 30 => "0-30", <= 60 => "31-60", <= 90 => "61-90", _ => "90+" };

    // as in the reports: 4500.00, 12/1/2026
    public string AmountText => Amount.ToString("0.00", Inv);
    public string PaidText => Paid.ToString("0.00", Inv);
    public string AdjustmentsText => Adjustments.ToString("0.00", Inv);
    public string FinalText => Final.ToString("0.00", Inv);
    public string OutstandingText => Outstanding.ToString("0.00", Inv);
    public string InvoiceDateText => InvoiceDate?.ToString("M/d/yyyy", Inv) ?? "";
    public string DueDateText => DueDate?.ToString("M/d/yyyy", Inv) ?? "";
    public bool HasOutstanding => Outstanding > 0;
    public bool IsOverdue => Outstanding > 0 && DueDate is { } d && d.Date < DateTime.Today;
    /// <summary>For sorting by invoice number: the number itself (000001231 → 1231), else the text.</summary>
    public long InvoiceKey => long.TryParse(InvoiceNo, NumberStyles.None, Inv, out var n) ? n : long.MaxValue;

    public static BillingLine From(CustomerInvoiceRow r) => new()
    {
        Customer = r.Customer, Phone = r.Phone, InvoiceNo = r.InvoiceNo, ProductLine = r.ProductLine,
        InvoiceDate = Day(r.InvoiceDate), DueDate = Day(r.DueDate), Amount = r.Amount, Paid = r.Paid, Adjustments = r.Adjustments,
        Final = r.FinalAmount, Outstanding = r.Outstanding, CustomerId = r.CustomerId, Source = r,
    };
    private static DateTime? Day(string? s) =>
        DateTime.TryParse(s, Inv, DateTimeStyles.AssumeLocal, out var d) ? d.Date : null;
}

/// <summary>A choice in a drop-down: what is shown, and the key behind it.</summary>
public sealed record Choice(string Key, string Text) { public override string ToString() => Text; }

/// <summary>
/// Customers → Customer History Report / Total Outstanding Report: every invoice of the billing system laid out like the
/// printed reports, with search, filters, sorting (also by clicking a column heading), lines per customer, totals,
/// Export to Excel and Update from PDF (a newer report of the billing system updates the cloud, and the company server copy).
/// For the Admin, the Owners and Finance.
/// </summary>
public sealed class BillingReportViewModel : ObservableObject
{
    public enum ReportMode { History, Outstanding }

    private List<CustomerInvoiceRow> _all = new();
    private IReadOnlyList<BillingLine> _lines = Array.Empty<BillingLine>();
    private ReportMode _mode = ReportMode.History;
    private string _search = "", _status = "", _lastUpdate = "";
    private Choice _show, _sort, _productLine, _period;
    private bool _descending, _byCustomer, _busy, _loaded;
    private DateTime _loadedAt;

    public BillingReportViewModel()
    {
        _show = HistoryShows[0]; _sort = HistorySorts[0]; _productLine = LineChoices[0]; _period = PeriodChoices[0];
        RefreshCommand = new RelayCommand(async _ => await LoadAsync(force: true));
        ExportCommand = new RelayCommand(_ => Export(), _ => _lines.Count > 0);
        ImportCommand = new RelayCommand(async _ => await ImportAsync(), _ => CanUpdate && !IsBusy);
        ToggleDirectionCommand = new RelayCommand(_ => Descending = !Descending);
        OpenCustomerCommand = new RelayCommand(p => { if (p is BillingLine l) OpenCustomer?.Invoke(l.Customer); });
    }

    /// <summary>Opens a customer in the Customers list (set by the Customers page).</summary>
    public Action<string>? OpenCustomer { get; set; }

    // ---------------------------------------------------------------- what is shown
    public ReportMode Mode
    {
        get => _mode;
        set
        {
            if (!Set(ref _mode, value)) return;
            _show = Shows[0]; _sort = Sorts[0]; _descending = false;
            foreach (var n in new[] { nameof(Title), nameof(IsHistory), nameof(IsOutstanding), nameof(Shows), nameof(Show), nameof(Sorts), nameof(Sort), nameof(Descending), nameof(DirectionText) })
                OnPropertyChanged(n);
            Apply();
        }
    }
    public bool IsHistory => _mode == ReportMode.History;
    public bool IsOutstanding => _mode == ReportMode.Outstanding;
    public string Title => IsHistory ? "Customer History Report" : "Total Outstanding Report";

    private static readonly IReadOnlyList<Choice> HistoryShows = new[] { new Choice("all", "All invoices"), new Choice("unpaid", "Not fully paid"), new Choice("paid", "Fully paid") };
    private static readonly IReadOnlyList<Choice> OutstandingShows = new[] { new Choice("unpaid", "Not fully paid"), new Choice("dated", "Latest Outstanding Report"), new Choice("all", "All invoices") };
    public IReadOnlyList<Choice> Shows => IsHistory ? HistoryShows : OutstandingShows;

    private static readonly IReadOnlyList<Choice> HistorySorts = new[]
    {
        new Choice("invoice", "Invoice number"), new Choice("customer", "Customer name"), new Choice("phone", "Contact number"),
        new Choice("amount", "Invoice amount"), new Choice("paid", "Paid amount"), new Choice("adjust", "Deductions / additions"),
        new Choice("final", "Final amount"), new Choice("outstanding", "Outstanding"),
    };
    private static readonly IReadOnlyList<Choice> OutstandingSorts = new[]
    {
        new Choice("invoice", "Invoice number"), new Choice("customer", "Customer name"), new Choice("line", "Product line"),
        new Choice("date", "Invoice date"), new Choice("amount", "Invoice amount"), new Choice("paid", "Advanced amount"),
        new Choice("outstanding", "Outstanding amount"), new Choice("due", "Due date"),
    };
    public IReadOnlyList<Choice> Sorts => IsHistory ? HistorySorts : OutstandingSorts;
    public IReadOnlyList<Choice> ProductLines => LineChoices;
    private static readonly IReadOnlyList<Choice> AgeChoices = new[]
    {
        new Choice("", "Any age"), new Choice("0-30", "0 - 30 days"), new Choice("31-60", "31 - 60 days"), new Choice("61-90", "61 - 90 days"),
        new Choice("90+", "Over 90 days"), new Choice("nodate", "No invoice date"),
    };
    public IReadOnlyList<Choice> Ages => AgeChoices;
    private Choice _age = AgeChoices[0];
    /// <summary>v0.6.9 the age of what is owed (days since the invoice date).</summary>
    public Choice Age { get => _age; set { if (value != null && Set(ref _age, value)) Apply(); } }
    /// <summary>Outstanding by age, of the invoices shown (before the age filter): 0-30, 31-60, 61-90, 90+, no date.</summary>
    public IReadOnlyList<AgeingBucket> Ageing { get; private set; } = Array.Empty<AgeingBucket>();
    public IReadOnlyList<Choice> Periods => PeriodChoices;

    private static readonly IReadOnlyList<Choice> LineChoices = new[] { new Choice("", "All product lines"), new Choice("GMT", "GMT"), new Choice("Subli", "Subli"), new Choice("EMB", "EMB") };
    private static readonly IReadOnlyList<Choice> PeriodChoices = new[]
    {
        new Choice("", "Any invoice date"), new Choice("7", "Last 7 days"), new Choice("month", "This month"), new Choice("lastmonth", "Last month"), new Choice("year", "This year"),
    };

    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) Apply(); } }
    public Choice Show { get => _show; set { if (value != null && Set(ref _show, value)) Apply(); } }
    public Choice ProductLine { get => _productLine; set { if (value != null && Set(ref _productLine, value)) Apply(); } }
    public Choice Period { get => _period; set { if (value != null && Set(ref _period, value)) Apply(); } }
    public Choice Sort
    {
        get => _sort;
        set
        {
            if (value == null || !Set(ref _sort, value)) return;
            _descending = value.Key is "amount" or "paid" or "adjust" or "final" or "outstanding";   // biggest first
            OnPropertyChanged(nameof(Descending)); OnPropertyChanged(nameof(DirectionText));
            Apply();
        }
    }
    public bool Descending { get => _descending; set { if (Set(ref _descending, value)) { OnPropertyChanged(nameof(DirectionText)); Apply(); } } }
    public string DirectionText => _descending ? "" : "";     // arrow down / up
    public string DirectionTip => "Change the order (smallest first / biggest first)";
    public bool ByCustomer { get => _byCustomer; set { if (Set(ref _byCustomer, value)) Apply(); } }

    /// <summary>A click on a column heading: sort by that column; a second click turns the order round.</summary>
    public void SortByColumn(string key)
    {
        var c = Sorts.FirstOrDefault(s => s.Key == key);
        if (c == null) return;
        if (c == _sort) Descending = !Descending; else Sort = c;
    }

    public IReadOnlyList<BillingLine> Lines { get => _lines; private set { _lines = value; OnPropertyChanged(); RaiseTotals(); } }
    public string Status { get => _status; set => Set(ref _status, value ?? ""); }
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) { OnPropertyChanged(nameof(ShowLoading)); CommandManager.InvalidateRequerySuggested(); } } }
    public bool ShowLoading => _busy && _lines.Count == 0;
    public string LastUpdateText { get => _lastUpdate; private set => Set(ref _lastUpdate, value); }
    public bool CanUpdate => AppSession.User is { Active: true } u && (u.IsAdmin || u.Department == "owner" || u.CanFinanceCheck);
    public bool IsEmpty => _loaded && _lines.Count == 0;

    // ---------------------------------------------------------------- totals (of what is shown)
    public string CountText => _byCustomer
        ? $"{_lines.Count:N0} customer{(_lines.Count == 1 ? "" : "s")}  ·  {_lines.Sum(l => l.Invoices):N0} invoices"
        : $"{_lines.Count:N0} invoice{(_lines.Count == 1 ? "" : "s")}  ·  {_lines.Select(l => l.Customer.ToLowerInvariant()).Distinct().Count():N0} customers";
    public string TotalAmountText => Money.Rs(_lines.Sum(l => IsHistory ? l.Final : l.Amount));
    public string TotalPaidText => Money.Rs(_lines.Sum(l => l.Paid));
    public string TotalOutstandingText => Money.Rs(_lines.Sum(l => l.Outstanding));
    public string AmountLabel => IsHistory ? "Final amount" : "Invoice amount";
    public string PaidLabel => IsHistory ? "Paid" : "Advanced";
    public string GeneratedText => "Generated on: " + DateTime.Now.ToString("dd MMM yyyy, hh:mm tt", CultureInfo.InvariantCulture);
    private void RaiseTotals()
    {
        foreach (var n in new[] { nameof(CountText), nameof(TotalAmountText), nameof(TotalPaidText), nameof(TotalOutstandingText), nameof(AmountLabel),
                                  nameof(PaidLabel), nameof(GeneratedText), nameof(IsEmpty), nameof(ShowLoading) })
            OnPropertyChanged(n);
    }

    public ICommand RefreshCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand ImportCommand { get; }
    public ICommand ToggleDirectionCommand { get; }
    public ICommand OpenCustomerCommand { get; }
    public ICommand AgeCommand => _ageCmd ??= new RelayCommand(p => { if (p is AgeingBucket b) Age = Age.Key == b.Choice.Key ? AgeChoices[0] : b.Choice; });
    private ICommand? _ageCmd;

    // ---------------------------------------------------------------- v0.6.9 Finance tools on a line
    /// <summary>Receive a payment for the invoice of a line.</summary>
    public async Task ReceivePaymentAsync(BillingLine l)
    {
        if (l.Source is not { } inv || !CanUpdate) return;
        if (InvoiceTools.ReceivePayment(Application.Current?.MainWindow, inv)) { await LoadAsync(force: true); Status = $"✔ Payment received for invoice {inv.InvoiceNo.TrimStart('0')}"; }
    }
    /// <summary>Correct the invoice of a line.</summary>
    public async Task EditInvoiceAsync(BillingLine l)
    {
        if (l.Source is not { } inv || !CanUpdate) return;
        if (InvoiceTools.Edit(Application.Current?.MainWindow, inv)) { await LoadAsync(force: true); Status = $"✔ Invoice {inv.InvoiceNo.TrimStart('0')} corrected"; }
    }
    /// <summary>The statement of the customer of a line (every invoice) as Excel.</summary>
    public void Statement(BillingLine l)
    {
        var key = l.Customer.ToLowerInvariant();
        var invoices = _all.Where(i => i.Customer.ToLowerInvariant() == key).ToList();
        var c = CustomerStore.Find(l.Customer);
        try { InvoiceTools.Statement(Application.Current?.MainWindow, l.Customer, c?.Phone ?? l.Phone, c?.TermsText ?? "", invoices); }
        catch (Exception ex) { Status = "The statement could not be saved: " + ex.Message; }
    }

    // ---------------------------------------------------------------- loading
    /// <summary>Loads the invoices (again only when older than 2 minutes, or when asked).</summary>
    public async Task LoadAsync(bool force = false)
    {
        if (!force && _loaded && DateTime.UtcNow - _loadedAt < TimeSpan.FromMinutes(2)) return;
        if (!AppSession.IsOnline) { Status = "Offline - the reports need the connection."; return; }
        IsBusy = true;
        try
        {
            var rows = await PromoApi.Instance.AllInvoicesAsync();
            _all = rows; _loaded = true; _loadedAt = DateTime.UtcNow;
            Status = "";
            Apply();
            try
            {
                var last = await PromoApi.Instance.BillingImportsAsync(5);
                LastUpdateText = last.Count == 0 ? "" : string.Join("   ·   ", last
                    .GroupBy(i => i.Kind).Select(g => g.First())
                    .Select(i => $"{i.KindName} of {i.GeneratedOn} - updated {i.ImportedAt.ToLocalTime():dd MMM yyyy, hh:mm tt}"));
            }
            catch (CloudException) { LastUpdateText = ""; }
        }
        catch (CloudException ex) { Status = ex.Message; }
        finally { IsBusy = false; }
    }

    /// <summary>Sets the invoices directly (self-test).</summary>
    public void SetRows(IEnumerable<CustomerInvoiceRow> rows) { _all = rows.ToList(); _loaded = true; _loadedAt = DateTime.UtcNow; Apply(); }

    // ---------------------------------------------------------------- filter, group, sort
    private void Apply()
    {
        IEnumerable<BillingLine> q = _all.Select(BillingLine.From);
        q = _show.Key switch
        {
            "unpaid" => q.Where(l => l.Outstanding > 0),
            "paid" => q.Where(l => l.Outstanding <= 0),
            "dated" => q.Where(l => l.DueDate != null || l.InvoiceDate != null),
            _ => q,
        };
        if (IsOutstanding && _productLine.Key.Length > 0) q = q.Where(l => string.Equals(l.ProductLine, _productLine.Key, StringComparison.OrdinalIgnoreCase));
        if (IsOutstanding && _period.Key.Length > 0)
        {
            var today = DateTime.Today;
            var (from, to) = _period.Key switch
            {
                "7" => (today.AddDays(-6), today),
                "month" => (new DateTime(today.Year, today.Month, 1), today),
                "lastmonth" => (new DateTime(today.Year, today.Month, 1).AddMonths(-1), new DateTime(today.Year, today.Month, 1).AddDays(-1)),
                _ => (new DateTime(today.Year, 1, 1), today),
            };
            q = q.Where(l => l.InvoiceDate is { } d && d >= from && d <= to);
        }
        var words = _search.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 0)
            q = q.Where(l => words.All(w => $"{l.Customer} {l.Phone} {l.InvoiceNo} {l.InvoiceNo.TrimStart('0')} {l.ProductLine}".ToLowerInvariant().Contains(w)));

        var invoices = q.ToList();
        Ageing = AgeChoices.Skip(1).Select(a =>
        {
            var inBucket = invoices.Where(l => l.Outstanding > 0 && l.AgeBucket == a.Key).ToList();
            return new AgeingBucket(a, Money.Rs(inBucket.Sum(l => l.Outstanding)), inBucket.Count, a.Key == "90+" || a.Key == "61-90");
        }).ToList();
        OnPropertyChanged(nameof(Ageing));
        if (_age.Key.Length > 0) invoices = invoices.Where(l => l.AgeBucket == _age.Key && l.Outstanding > 0).ToList();
        var list = invoices;
        if (_byCustomer)
            list = list.GroupBy(l => l.Customer.ToLowerInvariant()).Select(g => new BillingLine
            {
                Customer = g.First().Customer, CustomerId = g.First().CustomerId,
                Phone = g.Select(x => x.Phone).FirstOrDefault(p => p.Length > 0) ?? "",
                InvoiceNo = g.Count() == 1 ? g.First().InvoiceNo : $"{g.Count()} invoices",
                ProductLine = string.Join(", ", g.Select(x => x.ProductLine).Where(p => p.Length > 0).Distinct()),
                InvoiceDate = g.Max(x => x.InvoiceDate), DueDate = g.Where(x => x.Outstanding > 0).Min(x => x.DueDate),
                Amount = g.Sum(x => x.Amount), Paid = g.Sum(x => x.Paid), Adjustments = g.Sum(x => x.Adjustments),
                Final = g.Sum(x => x.Final), Outstanding = g.Sum(x => x.Outstanding), Invoices = g.Count(),
            }).ToList();

        Func<BillingLine, object> key = _sort.Key switch
        {
            "customer" => l => l.Customer.ToLowerInvariant(),
            "phone" => l => l.Phone,
            "line" => l => l.ProductLine,
            "date" => l => l.InvoiceDate ?? DateTime.MaxValue,
            "due" => l => l.DueDate ?? DateTime.MaxValue,
            "amount" => l => IsHistory ? l.Amount : l.Amount,
            "paid" => l => l.Paid,
            "adjust" => l => l.Adjustments,
            "final" => l => l.Final,
            "outstanding" => l => l.Outstanding,
            _ => l => _byCustomer ? (object)-l.Invoices : l.InvoiceKey,
        };
        var sorted = _descending ? list.OrderByDescending(key).ThenBy(l => l.InvoiceKey) : list.OrderBy(key).ThenBy(l => l.InvoiceKey);
        Lines = sorted.ToList();
    }

    // ---------------------------------------------------------------- Excel
    /// <summary>The report as it is shown (filters, order, lines per customer) as an Excel workbook.</summary>
    public void WriteExcel(string path)
    {
        var cols = Columns();
        var rows = _lines.Select(Cells);
        var totals = new object?[cols.Count];
        totals[0] = $"Total ({CountText})";
        for (int i = 0; i < cols.Count; i++) if (cols[i].Kind == XlsxKind.Money) totals[i] = _lines.Sum(l => MoneyOf(l, cols[i].Heading));
        var filters = new List<string>();
        if (_show.Key != "all") filters.Add(_show.Text);
        if (IsOutstanding && _productLine.Key.Length > 0) filters.Add(_productLine.Text);
        if (IsOutstanding && _period.Key.Length > 0) filters.Add(_period.Text);
        if (_age.Key.Length > 0) filters.Add("age " + _age.Text);
        if (_search.Length > 0) filters.Add($"search \"{_search}\"");
        if (_byCustomer) filters.Add("one line per customer");
        var sub = GeneratedText + "   ·   sorted by " + _sort.Text.ToLowerInvariant() + (_descending ? " (biggest first)" : "")
                  + (filters.Count > 0 ? "   ·   " + string.Join(", ", filters) : "");
        XlsxWriter.Write(path, Title, Title, sub, cols, rows, totals);
    }

    private List<XlsxColumn> Columns() => IsHistory
        ? new()
        {
            new("Customer Name", 30), new("Contact Number", 15), new(_byCustomer ? "Invoices" : "Invoice No", 13),
            new("Invoice Amount", 15, XlsxKind.Money), new("Paid Amount", 15, XlsxKind.Money), new("Deductions / Additions", 14, XlsxKind.Money),
            new("Final Amount", 15, XlsxKind.Money), new("Outstanding", 15, XlsxKind.Money),
        }
        : new()
        {
            new("Customer Name", 30), new("Product Line", 12), new(_byCustomer ? "Invoices" : "Invoice Number", 15), new(_byCustomer ? "Last Invoice Date" : "Invoice Date", 13, XlsxKind.Date),
            new("Invoice Amount", 15, XlsxKind.Money), new("Advanced Amount", 15, XlsxKind.Money), new("Outstanding Amount", 16, XlsxKind.Money),
            new(_byCustomer ? "First Due Date" : "Due Date", 13, XlsxKind.Date),
        };

    private object?[] Cells(BillingLine l) => IsHistory
        ? new object?[] { l.Customer, l.Phone, l.InvoiceNo, l.Amount, l.Paid, l.Adjustments, l.Final, l.Outstanding }
        : new object?[] { l.Customer, l.ProductLine, l.InvoiceNo, l.InvoiceDate, l.Amount, l.Paid, l.Outstanding, l.DueDate };

    private static decimal MoneyOf(BillingLine l, string heading) => heading switch
    {
        "Invoice Amount" => l.Amount,
        "Paid Amount" or "Advanced Amount" => l.Paid,
        "Deductions / Additions" => l.Adjustments,
        "Final Amount" => l.Final,
        _ => l.Outstanding,
    };

    private void Export()
    {
        var d = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export to Excel", Filter = "Excel workbook (*.xlsx)|*.xlsx",
            FileName = $"{Title}{(_byCustomer ? " by customer" : "")} {DateTime.Today:yyyy-MM-dd}.xlsx",
        };
        if (d.ShowDialog(Application.Current?.MainWindow) != true) return;
        try
        {
            WriteExcel(d.FileName);
            Status = $"✔ Saved {Path.GetFileName(d.FileName)} ({_lines.Count:N0} lines).";
            if (MessageBox.Show(Application.Current?.MainWindow!, $"Saved:\n{d.FileName}\n\nOpen it now?", "Export to Excel", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(d.FileName) { UseShellExecute = true });
        }
        catch (Exception ex) { Status = "The Excel file could not be saved: " + ex.Message; }
    }

    // ---------------------------------------------------------------- update from a report PDF
    private async Task ImportAsync()
    {
        var d = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Update from a billing-system report (Customer History Report or Total Outstanding Report)",
            Filter = "Report PDF (*.pdf)|*.pdf",
        };
        if (d.ShowDialog(Application.Current?.MainWindow) != true) return;
        IsBusy = true; Status = "Reading the report…";
        try
        {
            var path = d.FileName;
            var report = await Task.Run(() => BillingReportReader.ReadPdf(path));
            if (report.Rows.Count == 0)
            {
                Status = "";
                MessageBox.Show(Application.Current?.MainWindow!, "No invoices were found in this PDF. Use the Customer History Report or the Total Outstanding Report of the billing system, saved with \"Microsoft Print to PDF\".",
                                "Update from PDF", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!_loaded) await LoadAsync(force: true);
            var have = _all.ToDictionary(i => i.InvoiceNo);
            int added = report.Rows.Count(r => !have.ContainsKey(r.InvoiceNo));
            int changed = report.Rows.Count(r => have.TryGetValue(r.InvoiceNo, out var h) && Differs(h, r, report.Kind));
            var known = CustomerStore.All.Select(c => c.Name.ToLowerInvariant()).ToHashSet();
            int newCustomers = report.Rows.Select(r => r.Customer.ToLowerInvariant()).Distinct().Count(n => !known.Contains(n));
            var msg = $"{report.KindName}{(report.GeneratedOn.Length > 0 ? " - generated on " + report.GeneratedOn : "")}\n" +
                      $"{report.Rows.Count:N0} invoices of {report.Customers:N0} customers ({report.Pages} pages).\n\n" +
                      $"Compared with PromoSys:\n   • {added:N0} new invoices\n   • {changed:N0} invoices with changed amounts or details\n   • {report.Rows.Count - added - changed:N0} the same\n   • {newCustomers:N0} new customers (registered with their phone number)\n" +
                      (report.Warnings.Count > 0 ? "\nNote: " + string.Join("\n", report.Warnings.Take(5)) + "\n" : "") +
                      "\nUpdate the cloud (and the copy on the company server) now?";
            if (MessageBox.Show(Application.Current?.MainWindow!, msg, "Update from PDF", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) { Status = ""; return; }

            Status = "Updating the cloud…";
            var rows = report.Rows.Select(r => (object)new Dictionary<string, object?>
            {
                ["invoice_no"] = r.InvoiceNo, ["customer"] = r.Customer, ["phone"] = r.Phone, ["product_line"] = r.ProductLine,
                ["invoice_date"] = r.InvoiceDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["due_date"] = r.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["amount"] = r.Amount, ["paid"] = r.Paid, ["adjustments"] = r.Adjustments, ["final_amount"] = r.FinalAmount, ["outstanding"] = r.Outstanding,
            });
            var res = await PromoApi.Instance.ImportBillingReportAsync(report.KindKey, rows, Path.GetFileName(path), report.GeneratedOn);
            await CustomerStore.LoadAsync(force: true);
            await LoadAsync(force: true);
            Mode = report.Kind == BillingReportKind.TotalOutstanding ? ReportMode.Outstanding : ReportMode.History;
            var backup = await OrderArchive.DailyCustomersBackupAsync(force: true);
            Status = $"✔ Updated from the {report.KindName}: {res.Added:N0} new, {res.Updated:N0} changed, {res.Unchanged:N0} the same" +
                     (res.NewCustomers > 0 ? $", {res.NewCustomers:N0} new customers" : "") + (res.PhonesAdded > 0 ? $", {res.PhonesAdded:N0} phone numbers added" : "") +
                     (backup != null ? ". Saved on the company server too." : ".");
        }
        catch (CloudException ex) { Status = ex.Message; }
        catch (Exception ex) { Status = "The PDF could not be read: " + ex.Message; }
        finally { IsBusy = false; }
    }

    private static bool Differs(CustomerInvoiceRow h, BillingInvoice r, BillingReportKind kind)
    {
        bool same = string.Equals(h.Customer.Trim(), r.Customer, StringComparison.Ordinal) && h.Amount == r.Amount && h.Paid == r.Paid && h.Outstanding == r.Outstanding;
        if (kind == BillingReportKind.TotalOutstanding)
            same &= h.ProductLine == r.ProductLine && BillingLineDay(h.InvoiceDate) == r.InvoiceDate && BillingLineDay(h.DueDate) == r.DueDate;
        else
            same &= h.Adjustments == r.Adjustments && h.FinalAmount == (r.FinalAmount ?? r.Amount + r.Adjustments) && (r.Phone.Length == 0 || h.Phone == r.Phone);
        return !same;
    }
    private static DateTime? BillingLineDay(string? s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : null;
}

/// <summary>v0.6.9 one age group of what is owed (clicking it shows only those invoices).</summary>
public sealed record AgeingBucket(Choice Choice, string AmountText, int Count, bool Old)
{
    public string Label => Choice.Key == "nodate" ? "No date" : Choice.Key + " days";
    public string CountText => Count == 1 ? "1 invoice" : $"{Count} invoices";
}

