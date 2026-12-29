using System.Windows;
using System.Collections.ObjectModel;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>An order in a customer's history (money columns only for Owners / Finance / Admin).</summary>
public sealed class CustomerOrderItem
{
    public CustomerOrderItem(OrderRow r, CustomerOrderRow? m) { Row = r; Money = m; }
    public OrderRow Row { get; }
    public CustomerOrderRow? Money { get; }
    public string Number => Row.OrderNumber.Length > 0 ? "#" + Row.OrderNumber : "—";
    public string Name => Row.OrderName.Length > 0 ? Row.OrderName : Row.OrderTypeName;
    public string DateText => (Row.ApprovedAt ?? Row.SubmittedAt ?? Row.CreatedAt).ToLocalTime().ToString("dd MMM yyyy");
    public string DeliveryText => Row.DeliveryDate?.ToString("dd MMM yyyy") ?? "—";
    public string StatusText => Row.Status switch
    {
        "approved" => Row.IsCompleted ? "Completed" : Workflow.NameOf(Row.CurrentStage) is { Length: > 0 } s ? s : "In production",
        "submitted" => Row.FinanceStatus == "pending" ? "At Finance" : "At Order Clerk",
        "declined" => "Declined", _ => Row.Status,
    };
    public string TotalText => Money == null ? "" : Cloud.Money.Rs(Money.Total);
    public string PaidText => Money == null ? "" : Cloud.Money.Rs(Money.Paid);
    public string BalanceText => Money == null ? "" : Money.Pending > 0 ? Cloud.Money.Rs(Money.Pending) : Money.Total > 0 ? "Paid" : "—";
    public bool HasBalance => Money is { Pending: > 0 };
    public string WaitingText => Money is { Waiting: > 0 } m ? Cloud.Money.Rs(m.Waiting) + " waiting" : "";
}

/// <summary>
/// v0.6 Customers: registered customers (name, phone, address) for everyone who works with orders, each with the order
/// history; Owners / Finance / Admin also see the money per order (total, paid, balance) and add payments for balances.
/// </summary>
public sealed class CustomersViewModel : ObservableObject
{
    private string _search = "", _status = "";
    private CustomerRow? _selected;
    private bool _busy;

    public CustomersViewModel()
    {
        NewCommand = new RelayCommand(_ => { Views.CustomersWindow.Show(System.Windows.Application.Current.MainWindow); Fill(); });
        EditCommand = new RelayCommand(_ => { if (_selected != null) { Views.CustomersWindow.Show(System.Windows.Application.Current.MainWindow, null, _selected.Name); Fill(); Select(_selected.Name); } });
        OpenOrderCommand = new RelayCommand(p => { if (p is CustomerOrderItem i) OpenOrder?.Invoke(i.Row); });
        PayCommand = new RelayCommand(p =>
        {
            if (p is not CustomerOrderItem i) return;
            Views.PaymentsWindow.ShowFor(System.Windows.Application.Current.MainWindow, i.Row.Id, $"#{i.Row.OrderNumber}  {i.Name}");
            _ = LoadOrdersAsync();
        });
        DeleteOrderCommand = new RelayCommand(async p =>
        {
            if (p is not CustomerOrderItem i || DeleteOrder == null) return;
            await DeleteOrder(i.Row);
            await LoadOrdersAsync();
        }, _ => AppSession.User?.CanDeleteOrders == true);
        _changed = () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(Fill);
        CustomerStore.Changed += _changed;
    }
    private readonly Action _changed;
    /// <summary>v0.6.4 sign-out: no more updates (and nothing keeps this page in memory).</summary>
    public void Detach() => CustomerStore.Changed -= _changed;

    public Action<OrderRow>? OpenOrder { get; set; }
    /// <summary>v0.6.1: the Admin deletes an order from the customer's history (asks first).</summary>
    public Func<OrderRow, Task>? DeleteOrder { get; set; }
    public bool CanDelete => AppSession.User?.CanDeleteOrders == true;      // 1.0.3 Vice-Admin too
    public ICommand DeleteOrderCommand { get; }
    public ObservableCollection<CustomerRow> List { get; } = new();
    public ObservableCollection<CustomerOrderItem> Orders { get; } = new();
    /// <summary>Invoices from the billing system (Customer History Report import) - Admin / Owners / Finance.</summary>
    public ObservableCollection<CustomerInvoiceRow> Invoices { get; } = new();
    public bool HasInvoices => Invoices.Count > 0;
    public bool NoOrders => Orders.Count == 0 && !IsBusy;
    public string InvoiceSummary => Invoices.Count == 0 ? "" :
        $"{Invoices.Count} invoice{(Invoices.Count == 1 ? "" : "s")}  ·  invoiced {Cloud.Money.Rs(Invoices.Sum(i => i.FinalAmount))}  ·  paid {Cloud.Money.Rs(Invoices.Sum(i => i.Paid))}";
    public string InvoiceOutstandingText => Cloud.Money.Rs(Invoices.Sum(i => i.Outstanding));
    public bool InvoiceHasOutstanding => Invoices.Sum(i => i.Outstanding) > 0;
    public bool CanSeeMoney => AppSession.User is { Active: true } u && (u.IsAdmin || u.Department == "owner" || u.CanFinanceCheck);

    // ---------------------------------------------------------------- v0.6.6 tabs: Customers | Customer History | Total Outstanding
    private int _tab;
    private BillingReportViewModel? _report;
    /// <summary>The billing-system reports (made when first shown).</summary>
    public BillingReportViewModel Report => _report ??= new BillingReportViewModel { OpenCustomer = name => { SetTab(0); Select(name); } };
    public bool IsListTab { get => _tab == 0; set { if (value) SetTab(0); } }
    public bool IsHistoryTab { get => _tab == 1; set { if (value) SetTab(1); } }
    public bool IsOutstandingTab { get => _tab == 2; set { if (value) SetTab(2); } }
    public bool IsReportTab => _tab != 0;
    public void SetTab(int tab)
    {
        if (tab != 0 && !CanSeeMoney) tab = 0;
        if (_tab == tab) return;
        _tab = tab;
        foreach (var n in new[] { nameof(IsListTab), nameof(IsHistoryTab), nameof(IsOutstandingTab), nameof(IsReportTab) }) OnPropertyChanged(n);
        if (tab == 0) return;
        Report.Mode = tab == 1 ? BillingReportViewModel.ReportMode.History : BillingReportViewModel.ReportMode.Outstanding;
        _ = Report.LoadAsync();
    }
    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) Fill(); } }
    public string Status { get => _status; set => Set(ref _status, value ?? ""); }
    public bool IsBusy { get => _busy; private set => Set(ref _busy, value); }
    public CustomerRow? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) { OnPropertyChanged(nameof(HasSelected)); OnPropertyChanged(nameof(AddressText)); OnPropertyChanged(nameof(TermsText)); OnPropertyChanged(nameof(IsCreditCustomer)); _ = LoadOrdersAsync(); } }
    }
    public bool HasSelected => _selected != null;
    public string AddressText => _selected?.Address.Replace("\n", ", ") ?? "";
    public string CountText => $"{List.Count} customers";

    public int OrderCount => Orders.Count;
    public string TotalText => Cloud.Money.Rs(Orders.Sum(o => o.Money?.Total ?? 0));
    public string PaidText => Cloud.Money.Rs(Orders.Sum(o => o.Money?.Paid ?? 0));
    public string BalanceText => Cloud.Money.Rs(Orders.Sum(o => o.Money?.Pending ?? 0));
    public bool HasBalance => Orders.Any(o => o.HasBalance);
    public string FirstOrderText => Orders.Count == 0 ? "—" : Orders.Min(o => o.Row.CreatedAt).ToLocalTime().ToString("dd MMM yyyy");

    public ICommand NewCommand { get; }
    public ICommand EditCommand { get; }
    public ICommand OpenOrderCommand { get; }
    public ICommand PayCommand { get; }

    // ---------------------------------------------------------------- v0.6.9 Finance tools on a customer
    public string TermsText => _selected?.TermsText ?? "";
    public bool IsCreditCustomer => _selected?.IsCredit == true;
    /// <summary>Payments received and corrections of this customer's invoices (newest first).</summary>
    public ObservableCollection<InvoiceChangeRow> InvoiceChanges { get; } = new();
    public bool HasInvoiceChanges => InvoiceChanges.Count > 0;
    public ICommand TermsCommand => _termsCmd ??= new RelayCommand(async _ =>
    {
        if (_selected is not { } c || !CanSeeMoney) return;
        if (!InvoiceTools.Terms(Application.Current?.MainWindow, c)) return;
        var id = c.Id;
        Fill();
        if (List.FirstOrDefault(x => x.Id == id) is { } again) { _selected = again; OnPropertyChanged(nameof(Selected)); }
        OnPropertyChanged(nameof(TermsText)); OnPropertyChanged(nameof(IsCreditCustomer));
        Status = "✔ Payment terms saved";
        await Task.CompletedTask;
    }, _ => CanSeeMoney && _selected != null);
    public ICommand ReceiveCommand => _receiveCmd ??= new RelayCommand(async p =>
    {
        // v0.6.15 a payment is added to the order itself (the invoice line comes from the order)
        if (p is CustomerInvoiceRow { OrderId: { } id } inv) { Views.PaymentsWindow.ShowFor(Application.Current?.MainWindow, id, inv.OrderTitle + "  ·  " + inv.Customer); await LoadOrdersAsync(); }
    }, _ => CanSeeMoney);
    public ICommand EditInvoiceCommand => _editInvCmd ??= new RelayCommand(async p =>
    {
        if (p is CustomerInvoiceRow { OrderId: { } id }) { Views.InvoiceWindow.Show(Application.Current?.MainWindow, id); await LoadOrdersAsync(); }
    }, _ => InvoiceEditorViewModel.CanIssue);
    public ICommand StatementCommand => _statementCmd ??= new RelayCommand(_ =>
    {
        if (_selected is not { } c) return;
        try { InvoiceTools.Statement(Application.Current?.MainWindow, c.Name, c.Phone, c.TermsText, Invoices.ToList()); }
        catch (Exception ex) { Status = "The statement could not be saved: " + ex.Message; }
    }, _ => Invoices.Count > 0);
    private ICommand? _termsCmd, _receiveCmd, _editInvCmd, _statementCmd, _mergeCmd;
    /// <summary>v0.6.15 Finance / Admin merge a duplicate customer into the selected one.</summary>
    public bool CanMerge => AppSession.User is { Active: true } u && (u.IsAdmin || u.CanFinanceCheck);
    public ICommand MergeCommand => _mergeCmd ??= new RelayCommand(async _ =>
    {
        if (_selected is not { } c) return;
        var msg = Views.MergeCustomersWindow.Show(Application.Current?.MainWindow, c);
        if (msg == null) return;
        Fill(); Select(c.Name);
        await LoadOrdersAsync();
        Status = msg;
    }, _ => CanMerge && _selected != null);

    public async Task LoadAsync()
    {
        await CustomerStore.LoadAsync(force: true);
        Fill();
        if (_selected == null && List.Count > 0) Selected = List[0];
    }

    private void Fill()
    {
        var words = _search.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var keep = _selected?.Id;
        List.Clear();
        foreach (var c in CustomerStore.All.Where(c => words.All(w => $"{c.Name} {c.Phone} {c.Address}".ToLowerInvariant().Contains(w)))) List.Add(c);
        OnPropertyChanged(nameof(CountText));
        if (keep != null && List.FirstOrDefault(c => c.Id == keep) is { } again && !ReferenceEquals(again, _selected)) { _selected = again; OnPropertyChanged(nameof(Selected)); }
    }

    public void Select(string name)
    {
        Search = "";
        var c = CustomerStore.Find(name) is { } f ? List.FirstOrDefault(x => x.Id == f.Id) : null;
        if (c != null) Selected = c;
    }

    private async Task LoadOrdersAsync()
    {
        Orders.Clear(); Invoices.Clear(); InvoiceChanges.Clear(); Raise();
        if (_selected is not { } c || !AppSession.IsOnline) return;
        IsBusy = true;
        try
        {
            var rowsTask = PromoApi.Instance.OrdersOfCustomerAsync(c.Name);
            List<CustomerInvoiceRow> invoices = new();
            if (CanSeeMoney)
            {
                // v0.6.15 the customer's invoices and outstanding come from their PromoSys orders
                try
                {
                    var all = await PromoApi.Instance.OrderBillingAsync();
                    invoices = all.Where(i => i.CustomerId == c.Id || (i.CustomerId == null && i.Customer.Trim().Equals(c.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
                                  .OrderByDescending(i => i.InvoiceDate).ToList();
                }
                catch (CloudException) { }
            }
            List<CustomerOrderRow> money = new();
            if (CanSeeMoney) { try { money = await PromoApi.Instance.CustomerOrdersAsync(c.Name); } catch (CloudException) { } }
            var rows = await rowsTask;
            if (!ReferenceEquals(c, _selected)) return;
            var byId = money.ToDictionary(m => m.OrderId);
            foreach (var r in rows) Orders.Add(new CustomerOrderItem(r, byId.GetValueOrDefault(r.Id)));
            foreach (var i in invoices) Invoices.Add(i);

        }
        catch (CloudException ex) { Status = ex.Message; }
        finally { IsBusy = false; Raise(); }
    }

    private void Raise()
    {
        foreach (var n in new[] { nameof(OrderCount), nameof(TotalText), nameof(PaidText), nameof(BalanceText), nameof(HasBalance), nameof(FirstOrderText),
                                  nameof(HasInvoices), nameof(NoOrders), nameof(InvoiceSummary), nameof(InvoiceOutstandingText), nameof(InvoiceHasOutstanding),
                                  nameof(HasInvoiceChanges) })
            OnPropertyChanged(n);
    }
}
