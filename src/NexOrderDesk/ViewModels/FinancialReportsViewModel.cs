using System.Collections.ObjectModel;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>A column of a financial report (on screen, printed and in Excel).</summary>
public sealed record FinColumn(string Header, string Path, XlsxKind Kind = XlsxKind.Text, double Width = 0, string? Sort = null)
{
    public bool IsMoney => Kind == XlsxKind.Money;
    public bool IsRight => Kind is XlsxKind.Money or XlsxKind.Number;
}

/// <summary>v0.6.14 one order in a financial report.</summary>
public sealed class FinLine
{
    public FinLine(FinRow r) { Row = r; }
    public FinRow Row { get; }
    public string InvoiceNo => Row.InvoiceNo.Length > 0 ? Row.InvoiceNo : "—";
    public long InvoiceKey => long.TryParse(Row.InvoiceNo.TrimStart('0'), out var n) ? n : long.MaxValue;
    public DateTime? InvoiceDate => Row.InvoiceDay;
    public string InvoiceDateText => Money.ShortDate(Row.InvoiceDay);
    public string OrderNumber => Row.OrderNumber.Length > 0 ? "#" + Row.OrderNumber : "";
    public long OrderKey => long.TryParse(Row.OrderNumber, out var n) ? n : 0;
    public string Customer => Row.Customer;
    public string Contact => Row.CustomerNumber;
    public string Project => Row.OrderName;
    public string ProductLine => Row.ProductLine;
    public string Seller => Row.Seller;
    public decimal Total => Row.Total;
    public decimal Advance => Row.Advance;
    public decimal Discount => Row.Discount;
    public decimal Additional => Row.Extra;
    public decimal Paid => Row.Paid;
    public decimal Balance => Row.Balance;
    public string TotalText => Money.Text(Total);
    public string AdvanceText => Money.Text(Advance);
    public string DiscountText => Money.Text(Discount);
    public string AdditionalText => Money.Text(Additional);
    public string PaidText => Money.Text(Paid);
    public string BalanceText => Money.Text(Balance);
    public bool HasBalance => Balance > 0.004m;
    public string Status => Row.ApprovalText;
    public string PaymentStatus => Row.PaymentStatusText;
    public DateTime? CompletedOn => Row.CompletedOn;
    public string CompletedText => Money.ShortDate(Row.CompletedOn);
    public string CompletionType => Row.IsSample ? "Sample" : Balance <= 0.004m ? "Fully paid" : Row.Terms == "credit" ? "Pay after the job" : "Balance to collect";
}

/// <summary>v0.6.14 one payment of the chosen invoice (Invoice Payment History).</summary>
public sealed class FinPayLine
{
    public FinPayLine(FinRow order, FinPayment p) { Order = order; P = p; }
    public FinRow Order { get; }
    public FinPayment P { get; }
    public long PaymentNo => P.PaymentNo;
    public string InvoiceNo => P.Reference.Length > 0 ? P.Reference : Order.InvoiceNo;
    public DateTime? PaidOn => P.PaidOn;
    public string PaidOnText => Money.ShortDate(P.PaidOn);
    public decimal Amount => P.Amount;
    public string AmountText => Money.Text(P.Amount);
    public string Type => P.KindText;
    public string Status => P.StatusText;
    public string Note => P.Note;
    public string Receipt => P.HasReceipt ? (P.Files > 1 ? $"Yes ({P.Files})" : "Yes") : "No";
    public bool HasBalance => false;
}

/// <summary>v0.6.14 something Finance should check (Matching). Nothing is changed automatically.</summary>
public sealed class MatchLine
{
    public FinRow Order { get; init; } = null!;
    public string Check { get; init; } = "";
    public string Detail { get; init; } = "";
    public decimal Expected { get; init; }
    public decimal Found { get; init; }
    public decimal Difference => Found - Expected;
    public string Severity { get; init; } = "Check";
    public string OrderNumber => Order.OrderNumber.Length > 0 ? "#" + Order.OrderNumber : "";
    public long OrderKey => long.TryParse(Order.OrderNumber, out var n) ? n : 0;
    public string InvoiceNo => Order.InvoiceNo.Length > 0 ? Order.InvoiceNo : "—";
    public string Customer => Order.Customer;
    public string ExpectedText => Money.Text(Expected);
    public string FoundText => Money.Text(Found);
    public string DifferenceText => Difference == 0 ? "" : (Difference > 0 ? "+" : "") + Money.Text(Difference);
    public bool HasBalance => Severity == "Important";
}

/// <summary>
/// v0.6.14 Reports → Financial reports (Finance, Owners, Admin): Sales report (invoice wise), Discounts &amp; additional
/// payments, Invoice payment history, Completed orders and Matching. Date, customer / invoice search, product line and
/// status filters, sorting by any column, totals, Print and Export to Excel. Built from the real orders, prices and
/// payments (fin_report); nothing is changed here - Matching only points out what Finance should check.
/// </summary>
public sealed class FinancialReportsViewModel : ObservableObject
{
    private string _report = "sales", _search = "", _status = "", _line = "", _note = "";
    private DateTime _from = new(DateTime.Today.Year, DateTime.Today.Month, 1), _to = DateTime.Today;
    private bool _busy, _loaded;
    private List<FinRow> _rows = new();
    private FinRow? _invoice;

    public FinancialReportsViewModel()
    {
        ReportCommand = new RelayCommand(p => { if (p is string r) Report = r; });
        GenerateCommand = new RelayCommand(async _ => await LoadAsync(), _ => !_busy);
        OpenCommand = new RelayCommand(p => Open(p));
    }

    public static readonly (string Key, string Name, string Hint)[] Reports =
    {
        ("sales", "Sales report - invoice wise", "Every invoice with its total, advance paid, balance and approval."),
        ("discounts", "Discounts & additional payments", "Invoices with a discount or additional charges."),
        ("history", "Invoice payment history", "Choose an invoice to see all its payments and receipts."),
        ("completed", "Completed orders", "Orders finished in production with what was paid and what is still owed."),
        ("matching", "Matching", "Orders, invoices, payments and receipts that do not agree - for Finance to check."),
    };

    /// <summary>Opens an order's payments (the Finance action) - the main window sets it.</summary>
    public Action<string, string>? OpenOrder { get; set; }

    public string Report
    {
        get => _report;
        set
        {
            if (!Set(ref _report, value)) return;
            _status = "";
            foreach (var n in new[] { nameof(ReportTitle), nameof(ReportHint), nameof(IsHistory), nameof(StatusChoices), nameof(StatusFilter), nameof(StatusText),
                         nameof(IsSales), nameof(IsDiscounts), nameof(IsCompleted), nameof(IsMatching), nameof(ShowLineFilter) }) OnPropertyChanged(n);
            Rebuild();
        }
    }
    public bool IsSales { get => _report == "sales"; set { if (value) Report = "sales"; } }
    public bool IsDiscounts { get => _report == "discounts"; set { if (value) Report = "discounts"; } }
    public bool IsHistory { get => _report == "history"; set { if (value) Report = "history"; } }
    public bool IsCompleted { get => _report == "completed"; set { if (value) Report = "completed"; } }
    public bool IsMatching { get => _report == "matching"; set { if (value) Report = "matching"; } }
    public string ReportTitle => Reports.First(r => r.Key == _report).Name;
    public string ReportHint => Reports.First(r => r.Key == _report).Hint;
    public bool ShowLineFilter => _report != "history";

    public DateTime From { get => _from; set { if (Set(ref _from, value.Date)) OnPropertyChanged(nameof(PeriodText)); } }
    public DateTime To { get => _to; set { if (Set(ref _to, value.Date)) OnPropertyChanged(nameof(PeriodText)); } }
    public string PeriodText => $"{_from:dd MMM yyyy} - {_to:dd MMM yyyy}";
    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) Rebuild(); } }
    public string Note { get => _note; private set => Set(ref _note, value); }
    public bool IsBusy { get => _busy; private set { Set(ref _busy, value); CommandManager.InvalidateRequerySuggested(); } }
    public bool IsLoaded => _loaded;

    // ---- product line / status filters
    public List<MenuChoice> LineChoices => new[] { new MenuChoice("", "All product lines") }
        .Concat(_rows.Select(r => r.ProductLine).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).Select(x => new MenuChoice(x, x))).ToList();
    public string LineFilter { get => _line; set { if (Set(ref _line, value ?? "")) { OnPropertyChanged(nameof(LineText)); Rebuild(); } } }
    public string LineText => _line.Length == 0 ? "All product lines" : _line;
    public MenuChoice[] StatusChoices => _report switch
    {
        "sales" => new MenuChoice[] { new("", "All invoices"), new("approved", "Approved"), new("not", "Not approved"), new("balance", "With a balance"), new("paid", "Fully paid") },
        "discounts" => new MenuChoice[] { new("", "Discount or additional"), new("discount", "With a discount"), new("extra", "With additional payment") },
        "completed" => new MenuChoice[] { new("", "All completed"), new("paid", "Fully paid"), new("balance", "With outstanding balance"), new("sample", "Samples") },
        "matching" => new[] { new MenuChoice("", "Everything to check") }.Concat(MatchKinds.Select(k => new MenuChoice(k, k))).ToArray(),
        _ => new MenuChoice[] { new("", "All payments") },
    };
    public string StatusFilter { get => _status; set { if (Set(ref _status, value ?? "")) { OnPropertyChanged(nameof(StatusText)); Rebuild(); } } }
    public string StatusText => StatusChoices.FirstOrDefault(c => c.Key == _status)?.Name ?? StatusChoices[0].Name;

    // ---- invoice payment history: the chosen invoice
    public List<FinRow> Invoices => _rows.Where(r => r.InvoiceNo.Length > 0).OrderBy(r => long.TryParse(r.InvoiceNo.TrimStart('0'), out var n) ? n : long.MaxValue).ToList();
    public FinRow? Invoice { get => _invoice; set { if (Set(ref _invoice, value)) Rebuild(); } }

    // ---- the table
    public List<FinColumn> Columns { get; private set; } = new();
    public ObservableCollection<object> Lines { get; } = new();
    public bool IsEmpty => Lines.Count == 0 && !_busy;
    public string EmptyText => !_loaded ? "Choose the dates and press Generate." : IsHistory && _invoice == null ? "Choose an invoice above." : "Nothing in this report for the chosen filters.";
    public string TotalsText { get; private set; } = "";
    public ObservableCollection<string> MatchSummary { get; } = new();
    public bool HasMatchSummary => IsMatching && MatchSummary.Count > 0;
    /// <summary>Raised after the columns changed (the view rebuilds the table).</summary>
    public event Action? ColumnsChanged;

    public ICommand ReportCommand { get; }
    public ICommand GenerateCommand { get; }
    public ICommand OpenCommand { get; }

    public async Task LoadAsync()
    {
        if (!AppSession.IsOnline || _busy) return;
        if (_to < _from) (_from, _to) = (_to, _from);
        IsBusy = true; Note = "";
        try { SetRows(await PromoApi.Instance.FinReportAsync(_from, _to)); }
        catch (CloudException ex) { Note = "⚠  " + ex.Message; }
        finally { IsBusy = false; OnPropertyChanged(nameof(IsEmpty)); }
    }

    /// <summary>Uses these rows (the self-test gives its own).</summary>
    internal void SetRows(List<FinRow> rows)
    {
        _rows = rows; _loaded = true;
        if (_invoice != null) _invoice = _rows.FirstOrDefault(r => r.Id == _invoice.Id);
        foreach (var n in new[] { nameof(LineChoices), nameof(Invoices), nameof(Invoice), nameof(IsLoaded) }) OnPropertyChanged(n);
        Rebuild();
        Note = $"Generated {DateTime.Now:dd MMM yyyy, hh:mm tt} from {_rows.Count} orders · {PeriodText}";
    }

    private bool InPeriod(DateTime? d) => d is { } x && x.Date >= _from && x.Date <= _to;

    private IEnumerable<FinRow> Filtered()
    {
        var words = _search.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return _rows.Where(r => _line.Length == 0 || r.ProductLine.Equals(_line, StringComparison.OrdinalIgnoreCase))
                    .Where(r => words.All(w => $"{r.InvoiceNo} {r.InvoiceNo.TrimStart('0')} {r.OrderNumber} {r.Customer} {r.CustomerNumber} {r.OrderName} {r.Seller}".ToLowerInvariant().Contains(w)));
    }

    public void Rebuild()
    {
        Lines.Clear(); MatchSummary.Clear();
        switch (_report)
        {
            case "sales":
            {
                Columns = new()
                {
                    new("Invoice No", nameof(FinLine.InvoiceNo), Sort: nameof(FinLine.InvoiceKey)), new("Invoice Date", nameof(FinLine.InvoiceDateText), XlsxKind.Date, Sort: nameof(FinLine.InvoiceDate)),
                    new("Customer", nameof(FinLine.Customer), Width: 2), new("Project / Order", nameof(FinLine.Project), Width: 2), new("Product Line", nameof(FinLine.ProductLine)),
                    new("Total Amount", nameof(FinLine.TotalText), XlsxKind.Money, Sort: nameof(FinLine.Total)), new("Advance Paid", nameof(FinLine.AdvanceText), XlsxKind.Money, Sort: nameof(FinLine.Advance)),
                    new("Balance", nameof(FinLine.BalanceText), XlsxKind.Money, Sort: nameof(FinLine.Balance)), new("Approval", nameof(FinLine.Status)),
                };
                var q = Filtered().Where(r => InPeriod(r.InvoiceDay) || InPeriod(r.OrderDate)).Select(r => new FinLine(r));
                q = _status switch { "approved" => q.Where(l => l.Row.FinanceStatus == "approved"), "not" => q.Where(l => l.Row.FinanceStatus != "approved"),
                                     "balance" => q.Where(l => l.HasBalance), "paid" => q.Where(l => !l.HasBalance && l.Total > 0), _ => q };
                var list = q.OrderBy(l => l.InvoiceKey).ThenBy(l => l.OrderKey).ToList();
                foreach (var l in list) Lines.Add(l);
                TotalsText = $"Invoices: {list.Count}    Total: Rs {Money.Text(list.Sum(l => l.Total))}    Advance: Rs {Money.Text(list.Sum(l => l.Advance))}    Balance: Rs {Money.Text(list.Sum(l => l.Balance))}";
                break;
            }
            case "discounts":
            {
                Columns = new()
                {
                    new("Invoice No", nameof(FinLine.InvoiceNo), Sort: nameof(FinLine.InvoiceKey)), new("Customer", nameof(FinLine.Customer), Width: 2), new("Contact", nameof(FinLine.Contact)),
                    new("Invoice Date", nameof(FinLine.InvoiceDateText), XlsxKind.Date, Sort: nameof(FinLine.InvoiceDate)), new("Product Line", nameof(FinLine.ProductLine)),
                    new("Total Amount", nameof(FinLine.TotalText), XlsxKind.Money, Sort: nameof(FinLine.Total)), new("Discount", nameof(FinLine.DiscountText), XlsxKind.Money, Sort: nameof(FinLine.Discount)),
                    new("Additional Payment", nameof(FinLine.AdditionalText), XlsxKind.Money, Sort: nameof(FinLine.Additional)), new("Paid Amount", nameof(FinLine.PaidText), XlsxKind.Money, Sort: nameof(FinLine.Paid)),
                    new("Balance", nameof(FinLine.BalanceText), XlsxKind.Money, Sort: nameof(FinLine.Balance)),
                };
                var q = Filtered().Where(r => InPeriod(r.InvoiceDay) || InPeriod(r.OrderDate)).Where(r => r.Discount > 0 || r.Extra > 0).Select(r => new FinLine(r));
                q = _status switch { "discount" => q.Where(l => l.Discount > 0), "extra" => q.Where(l => l.Additional > 0), _ => q };
                var list = q.OrderBy(l => l.InvoiceDate).ThenBy(l => l.InvoiceKey).ToList();
                foreach (var l in list) Lines.Add(l);
                TotalsText = $"Records: {list.Count}    Total discount: Rs {Money.Text(list.Sum(l => l.Discount))}    Total additional payment: Rs {Money.Text(list.Sum(l => l.Additional))}";
                break;
            }
            case "history":
            {
                Columns = new()
                {
                    new("Payment No", nameof(FinPayLine.PaymentNo), XlsxKind.Number), new("Invoice No", nameof(FinPayLine.InvoiceNo)),
                    new("Payment Date", nameof(FinPayLine.PaidOnText), XlsxKind.Date, Sort: nameof(FinPayLine.PaidOn)), new("Amount", nameof(FinPayLine.AmountText), XlsxKind.Money, Sort: nameof(FinPayLine.Amount)),
                    new("Type", nameof(FinPayLine.Type)), new("Status", nameof(FinPayLine.Status)), new("Note", nameof(FinPayLine.Note), Width: 2), new("Receipt Attached", nameof(FinPayLine.Receipt)),
                };
                var pays = _invoice?.Payments.OrderBy(p => p.PaidOn).ThenBy(p => p.PaymentNo).Select(p => new FinPayLine(_invoice, p)).ToList() ?? new();
                foreach (var l in pays) Lines.Add(l);
                TotalsText = _invoice == null ? "" : $"Payments: {pays.Count}    Total paid (verified): Rs {Money.Text(pays.Where(p => p.P.IsApproved).Sum(p => p.Amount))}"
                    + (pays.Any(p => p.P.IsPending) ? $"    Waiting: Rs {Money.Text(pays.Where(p => p.P.IsPending).Sum(p => p.Amount))}" : "")
                    + $"    Invoice total: Rs {Money.Text(_invoice.Total)}    Balance: Rs {Money.Text(_invoice.Balance)}";
                break;
            }
            case "completed":
            {
                Columns = new()
                {
                    new("Completed Date", nameof(FinLine.CompletedText), XlsxKind.Date, Sort: nameof(FinLine.CompletedOn)), new("Invoice No", nameof(FinLine.InvoiceNo), Sort: nameof(FinLine.InvoiceKey)),
                    new("Customer", nameof(FinLine.Customer), Width: 2), new("Product Line", nameof(FinLine.ProductLine)), new("Seller / Coordinator", nameof(FinLine.Seller)),
                    new("Total", nameof(FinLine.TotalText), XlsxKind.Money, Sort: nameof(FinLine.Total)), new("Discount", nameof(FinLine.DiscountText), XlsxKind.Money, Sort: nameof(FinLine.Discount)),
                    new("Additional Payment", nameof(FinLine.AdditionalText), XlsxKind.Money, Sort: nameof(FinLine.Additional)), new("Paid Amount", nameof(FinLine.PaidText), XlsxKind.Money, Sort: nameof(FinLine.Paid)),
                    new("Outstanding Balance", nameof(FinLine.BalanceText), XlsxKind.Money, Sort: nameof(FinLine.Balance)), new("Payment Status", nameof(FinLine.CompletionType)),
                };
                var q = Filtered().Where(r => r.IsCompleted && InPeriod(r.CompletedOn)).Select(r => new FinLine(r));
                q = _status switch { "paid" => q.Where(l => !l.HasBalance && !l.Row.IsSample), "balance" => q.Where(l => l.HasBalance), "sample" => q.Where(l => l.Row.IsSample), _ => q };
                var list = q.OrderByDescending(l => l.CompletedOn).ThenBy(l => l.InvoiceKey).ToList();
                foreach (var l in list) Lines.Add(l);
                TotalsText = $"Completed: {list.Count}    Fully paid: {list.Count(l => !l.HasBalance)}    With outstanding balance: {list.Count(l => l.HasBalance)}    Total outstanding: Rs {Money.Text(list.Sum(l => l.Balance))}";
                break;
            }
            case "matching":
            {
                Columns = new()
                {
                    new("Check", nameof(MatchLine.Check)), new("Order", nameof(MatchLine.OrderNumber), Sort: nameof(MatchLine.OrderKey)), new("Invoice No", nameof(MatchLine.InvoiceNo)),
                    new("Customer", nameof(MatchLine.Customer), Width: 2), new("What is wrong", nameof(MatchLine.Detail), Width: 3),
                    new("Expected", nameof(MatchLine.ExpectedText), XlsxKind.Money, Sort: nameof(MatchLine.Expected)), new("Found", nameof(MatchLine.FoundText), XlsxKind.Money, Sort: nameof(MatchLine.Found)),
                    new("Difference", nameof(MatchLine.DifferenceText), XlsxKind.Money, Sort: nameof(MatchLine.Difference)),
                };
                var all = Match(Filtered().Where(r => InPeriod(r.OrderDate) || InPeriod(r.CompletedOn) || InPeriod(r.InvoiceDate) || r.Payments.Any(p => InPeriod(p.PaidOn)))).ToList();
                foreach (var g in all.GroupBy(m => m.Check).OrderBy(g => Array.IndexOf(MatchKinds, g.Key))) MatchSummary.Add($"{g.Key}: {g.Count()}");
                var list = all.Where(m => _status.Length == 0 || m.Check == _status).OrderBy(m => m.Severity == "Important" ? 0 : 1).ThenBy(m => Array.IndexOf(MatchKinds, m.Check)).ThenBy(m => m.OrderKey).ToList();
                foreach (var l in list) Lines.Add(l);
                TotalsText = all.Count == 0 ? "Everything matches - nothing to check." : $"To check: {list.Count}    Important: {list.Count(m => m.Severity == "Important")}";
                break;
            }
        }
        foreach (var n in new[] { nameof(Columns), nameof(IsEmpty), nameof(EmptyText), nameof(TotalsText), nameof(HasMatchSummary) }) OnPropertyChanged(n);
        ColumnsChanged?.Invoke();
    }

    public static readonly string[] MatchKinds =
    {
        "Invoice total differs", "Paid more than the total", "Paid amount does not match payments", "Possible duplicate payment",
        "Completed with balance", "No invoice number", "Payment without receipt", "Waiting for verification", "Payments but no price",
    };

    /// <summary>
    /// Compares orders, invoices, payments and receipts. Order total vs issued invoice; recorded payments vs the paid
    /// amount and the total; receipts attached; completed orders with a balance; the same amount paid twice on one day.
    /// </summary>
    public static IEnumerable<MatchLine> Match(IEnumerable<FinRow> rows)
    {
        var today = DateTime.Today;
        foreach (var r in rows)
        {
            var live = r.Payments.Where(p => !p.IsRejected).ToList();
            var verified = r.Payments.Where(p => p.IsApproved).Sum(p => p.Amount);
            if (r.HasIssuedInvoice && r.InvoiceTotal is { } it && Math.Abs(it - r.Total) > 0.5m)
                yield return new MatchLine { Order = r, Check = MatchKinds[0], Severity = "Important", Expected = r.Total, Found = it,
                    Detail = $"Invoice {r.IssuedInvoiceNo} is Rs {Money.Text(it)} but the order total is Rs {Money.Text(r.Total)}." };
            if (!r.IsSample && r.Total > 0 && verified > r.Total + 0.5m)
                yield return new MatchLine { Order = r, Check = MatchKinds[1], Severity = "Important", Expected = r.Total, Found = verified,
                    Detail = $"Verified payments are Rs {Money.Text(verified - r.Total)} more than the total." };
            if (Math.Abs(verified - r.Paid) > 0.5m)
                yield return new MatchLine { Order = r, Check = MatchKinds[2], Severity = "Important", Expected = verified, Found = r.Paid,
                    Detail = "The order's paid amount is not the sum of its verified payments." };
            foreach (var g in live.Where(p => p.Amount > 1).GroupBy(p => (p.Amount, p.PaidOn)).Where(g => g.Count() > 1))
                yield return new MatchLine { Order = r, Check = MatchKinds[3], Severity = "Important", Expected = g.Key.Amount, Found = g.Key.Amount * g.Count(),
                    Detail = $"{g.Count()} payments of Rs {Money.Text(g.Key.Amount)} on {Money.ShortDate(g.Key.PaidOn)} (#{string.Join(", #", g.Select(p => p.PaymentNo))})." };
            if (r.IsCompleted && r.Balance > 0.5m)
                yield return new MatchLine { Order = r, Check = MatchKinds[4], Expected = r.Total, Found = r.Paid,
                    Detail = r.Terms == "credit" ? $"Pay after the job - Rs {Money.Text(r.Balance)} to collect." : $"Finished in production with Rs {Money.Text(r.Balance)} still owed." };
            if (r.IsCompleted && !r.IsSample && r.InvoiceNo.Length == 0)
                yield return new MatchLine { Order = r, Check = MatchKinds[5], Expected = r.Total, Found = 0, Detail = "Completed order without an invoice number - issue the invoice." };
            foreach (var p in live.Where(p => p.Amount > 1 && !p.HasReceipt))
                yield return new MatchLine { Order = r, Check = MatchKinds[6], Expected = p.Amount, Found = p.Amount,
                    Detail = $"Payment #{p.PaymentNo} (Rs {Money.Text(p.Amount)}, {Money.ShortDate(p.PaidOn)}) has no slip or receipt." };
            foreach (var p in live.Where(p => p.IsPending && p.PaidOn is { } d && (today - d.Date).TotalDays > 3))
                yield return new MatchLine { Order = r, Check = MatchKinds[7], Expected = p.Amount, Found = 0,
                    Detail = $"Payment #{p.PaymentNo} has waited {(int)(today - p.PaidOn!.Value.Date).TotalDays} days for Finance." };
            if (r.Total <= 0 && !r.IsSample && live.Any(p => p.Amount > 1))
                yield return new MatchLine { Order = r, Check = MatchKinds[8], Expected = 0, Found = live.Sum(p => p.Amount), Detail = "Payments were added but the order has no prices yet." };
        }
    }

    private void Open(object? p)
    {
        var row = p switch { FinLine l => l.Row, FinPayLine pl => pl.Order, MatchLine m => m.Order, _ => null };
        if (row != null) OpenOrder?.Invoke(row.Id, (row.OrderNumber.Length > 0 ? "#" + row.OrderNumber + "  ·  " : "") + row.OrderName + (row.Customer.Length > 0 ? "  ·  " + row.Customer : ""));
    }

    // ------------------------------------------------------------------ Excel / print
    public string Subtitle => (IsHistory && _invoice != null ? $"Invoice {_invoice.InvoiceNo} · {_invoice.Customer} · {_invoice.OrderName}" : PeriodText)
        + (_line.Length > 0 && !IsHistory ? " · " + _line : "") + (_status.Length > 0 ? " · " + StatusText : "") + (_search.Trim().Length > 0 ? $" · search \"{_search.Trim()}\"" : "")
        + $" · generated {DateTime.Now:dd MMM yyyy, hh:mm tt} by {AppSession.UserName}";

    /// <summary>The value of a column for Excel (numbers and dates as real values).</summary>
    public static object? Value(object line, FinColumn c)
    {
        var name = c.Sort ?? c.Path;
        if (c.Kind == XlsxKind.Money || c.Kind == XlsxKind.Date || c.Kind == XlsxKind.Number)
        {
            var v = line.GetType().GetProperty(name)?.GetValue(line);
            if (v is DateTime or decimal or long or int) return v;
        }
        var t = line.GetType().GetProperty(c.Path)?.GetValue(line);
        return t is string s && s == "—" ? "" : t;
    }

    public void WriteExcel(string path)
    {
        var lines = Lines.ToList();
        var totals = new object?[Columns.Count];
        totals[0] = $"Total ({lines.Count})";
        for (int i = 1; i < Columns.Count; i++)
            if (Columns[i].Kind == XlsxKind.Money && Columns[i].Path != nameof(MatchLine.DifferenceText))
                totals[i] = lines.Sum(l => Value(l, Columns[i]) is decimal d ? d : 0);
        XlsxWriter.Write(path, ReportTitle, ReportTitle, Subtitle,
            Columns.Select(c => new XlsxColumn(c.Header, c.Width >= 2 ? 24 + 6 * (c.Width - 2) : 0, c.Kind)).ToList(),
            lines.Select(l => Columns.Select(c => Value(l, c)).ToArray()), totals);
    }
}
