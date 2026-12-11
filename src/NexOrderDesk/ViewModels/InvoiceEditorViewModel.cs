using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>An editable invoice line.</summary>
public sealed class InvoiceItemEdit : ObservableObject
{
    private string _desc = "", _qty = "", _unit = "";
    public string Description { get => _desc; set { if (Set(ref _desc, value ?? "")) Changed?.Invoke(); } }
    public string QtyText { get => _qty; set { if (Set(ref _qty, value ?? "")) { OnPropertyChanged(nameof(AmountText)); Changed?.Invoke(); } } }
    public string UnitText { get => _unit; set { if (Set(ref _unit, value ?? "")) { OnPropertyChanged(nameof(AmountText)); Changed?.Invoke(); } } }
    public decimal Qty => Money.Parse(_qty) ?? 0;
    public decimal Unit => Money.Parse(_unit) ?? 0;
    public decimal Amount => Math.Round(Qty * Unit, 2);
    public string AmountText => Money.Text(Amount);
    public Action? Changed { get; set; }
    public InvoiceItem ToItem() => new() { Description = _desc.Trim(), Qty = Qty, Unit = Unit };
}

/// <summary>
/// v0.6.14 Payments → right-click → Generate invoice: the invoice is filled from the order (customer, phone, address,
/// order name, the PAYS prices, discount and additional charges) and the next financial invoice number - or the
/// invoice already issued for the order. Finance / the Admin can change everything before saving. Saving issues the
/// invoice number (never used twice); it does NOT add a payment or mark the order as paid.
/// </summary>
public sealed class InvoiceEditorViewModel : ObservableObject
{
    private string _no = "", _customer = "", _phone = "", _address = "", _title = "", _notes = "", _discount = "", _extra = "", _status = "", _letterhead = "pro";
    private DateTime _date = DateTime.Today;
    private bool _showPaid = true, _busy, _saved;

    public InvoiceEditorViewModel(string orderId)
    {
        OrderId = orderId;
        Items.CollectionChanged += (_, _) => Recalc();
        AddItemCommand = new RelayCommand(_ => Add(new InvoiceItemEdit()));
        RemoveItemCommand = new RelayCommand(p => { if (p is InvoiceItemEdit i) Items.Remove(i); });
    }

    public string OrderId { get; }
    public string OrderNumber { get; private set; } = "";
    public DateTime? DeliveryDate { get; private set; }
    public decimal PaidSoFar { get; private set; }
    public decimal OrderTotal { get; private set; }
    public bool IsExisting { get; private set; }
    /// <summary>Only Finance and the Admin issue invoices (the database checks it too).</summary>
    public static bool CanIssue => AppSession.User is { Active: true } u && (u.IsAdmin || u.CanFinanceCheck);
    public bool CanEdit => CanIssue;

    public string InvoiceNo { get => _no; set { if (Set(ref _no, value ?? "")) Changed(); } }
    public string InvoiceHint { get; private set; } = "";
    public DateTime IssueDate { get => _date; set { if (Set(ref _date, value.Date)) Changed(); } }
    public string Customer { get => _customer; set { if (Set(ref _customer, value ?? "")) Changed(); } }
    public string Phone { get => _phone; set { if (Set(ref _phone, value ?? "")) Changed(); } }
    public string Address { get => _address; set { if (Set(ref _address, value ?? "")) Changed(); } }
    public string Title { get => _title; set { if (Set(ref _title, value ?? "")) Changed(); } }
    public string Notes { get => _notes; set { if (Set(ref _notes, value ?? "")) Changed(); } }
    public string DiscountText { get => _discount; set { if (Set(ref _discount, value ?? "")) Recalc(); } }
    public string ExtraText { get => _extra; set { if (Set(ref _extra, value ?? "")) Recalc(); } }
    public bool ShowPaid { get => _showPaid; set { if (Set(ref _showPaid, value)) Changed(); } }
    public bool IsPro { get => _letterhead == "pro"; set { if (value && _letterhead != "pro") { _letterhead = "pro"; OnPropertyChanged(); OnPropertyChanged(nameof(IsIro)); Changed(); } } }
    public bool IsIro { get => _letterhead == "iro"; set { if (value && _letterhead != "iro") { _letterhead = "iro"; OnPropertyChanged(); OnPropertyChanged(nameof(IsPro)); Changed(); } } }
    public string Letterhead => _letterhead;
    public string ProName => LetterheadStore.Settings.Pro.Name.Length > 0 ? LetterheadStore.Settings.Pro.Name : "Pro";
    public string IroName => LetterheadStore.Settings.Iro.Name.Length > 0 ? LetterheadStore.Settings.Iro.Name : "Iro";

    public ObservableCollection<InvoiceItemEdit> Items { get; } = new();
    public decimal Subtotal => Items.Sum(i => i.Amount);
    public decimal Discount => Math.Max(0, Money.Parse(_discount) ?? 0);
    public decimal Extra => Math.Max(0, Money.Parse(_extra) ?? 0);
    public decimal Total => Math.Max(0, Subtotal - Discount + Extra);
    public string SubtotalText => Money.Rs(Subtotal);
    public string TotalText => Money.Rs(Total);
    public string PaidText => PaidSoFar > 0 ? $"Paid so far (verified): {Money.Rs(PaidSoFar)}  ·  balance {Money.Rs(Math.Max(0, Total - PaidSoFar))}" : "No verified payments yet";
    public bool DiffersFromOrder => OrderTotal > 0 && Math.Abs(Total - OrderTotal) > 0.5m;
    public string DiffersText => DiffersFromOrder ? $"The order total on PAYS is {Money.Rs(OrderTotal)} - check before saving." : "";

    public string Status { get => _status; set => Set(ref _status, value ?? ""); }
    public bool IsBusy { get => _busy; private set { Set(ref _busy, value); CommandManager.InvalidateRequerySuggested(); } }
    public bool IsSaved { get => _saved; private set { Set(ref _saved, value); OnPropertyChanged(nameof(SaveText)); } }
    public string SaveText => IsExisting ? "Save changes" : "Save invoice";
    public string WindowTitle => (IsExisting ? "Invoice " + _no : "New invoice") + (OrderNumber.Length > 0 ? "  ·  order #" + OrderNumber : "");

    /// <summary>Raised when the preview should be drawn again.</summary>
    public event Action? PreviewChanged;
    public ICommand AddItemCommand { get; }
    public ICommand RemoveItemCommand { get; }

    private void Add(InvoiceItemEdit i) { i.Changed = Recalc; Items.Add(i); }
    private void Changed() { IsSaved = false; PreviewChanged?.Invoke(); }
    private void Recalc()
    {
        foreach (var n in new[] { nameof(Subtotal), nameof(Total), nameof(SubtotalText), nameof(TotalText), nameof(PaidText), nameof(DiffersFromOrder), nameof(DiffersText) }) OnPropertyChanged(n);
        Changed();
    }

    /// <summary>Fills the invoice from the order (or the invoice already issued for it).</summary>
    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            await LetterheadStore.LoadAsync();
            var api = PromoApi.Instance;
            var rowT = api.OrderHeaderAsync(OrderId);
            var finT = api.FinanceAsync(OrderId);
            var invT = api.OrderInvoiceAsync(OrderId);
            var payT = api.PaymentsAsync(OrderId);
            await Task.WhenAll(rowT, finT, invT, payT);
            var row = rowT.Result;
            CustomerRow? cust = null;
            try
            {
                var all = await api.CustomersAsync();
                cust = all.FirstOrDefault(c => row != null && c.Phone.Length > 0 && c.Phone == row.CustomerNumber)
                       ?? all.FirstOrDefault(c => row != null && c.Name.Trim().Equals(row.Customer.Trim(), StringComparison.OrdinalIgnoreCase));
            }
            catch (CloudException) { }
            Fill(row, finT.Result, invT.Result, payT.Result, cust, invT.Result == null ? await api.NextInvoiceNoAsync() : "");
        }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; }
        finally { IsBusy = false; }
    }

    /// <summary>Fills the form (also used by the self-test).</summary>
    internal void Fill(OrderRow? row, OrderFinance? fin, OrderInvoiceRow? existing, List<PaymentRow> payments, CustomerRow? cust, string nextNo)
    {
        OrderNumber = row?.OrderNumber ?? "";
        DeliveryDate = row?.DeliveryDate;
        PaidSoFar = fin?.Paid ?? payments.Where(p => p.IsApproved).Sum(p => p.Amount);
        var pricing = PricingDto.FromJson(fin?.Pricing);
        OrderTotal = fin?.Total ?? 0;
        Items.Clear();
        if (existing != null)
        {
            IsExisting = true;
            _no = existing.InvoiceNo; _date = existing.IssueDate; _customer = existing.Customer; _phone = existing.CustomerPhone; _address = existing.CustomerAddress;
            _title = existing.Title; _notes = existing.Notes; _discount = existing.Discount > 0 ? Money.Text(existing.Discount) : ""; _extra = existing.Extra > 0 ? Money.Text(existing.Extra) : "";
            _letterhead = existing.Letterhead is "iro" ? "iro" : "pro";
            foreach (var i in existing.Items) Add(new InvoiceItemEdit { Description = i.Description, QtyText = Num(i.Qty), UnitText = Money.Text(i.Unit) });
            InvoiceHint = $"issued {existing.IssueDate:dd MMM yyyy}" + (existing.CreatedByName.Length > 0 ? " by " + existing.CreatedByName : "");
        }
        else
        {
            IsExisting = false;
            // the order's own invoice number (from its first payment) when it has one, otherwise the next number
            var payNo = payments.Where(p => !p.IsRejected && p.Reference.Length > 0).OrderBy(p => p.PaymentNo).Select(p => p.Reference).FirstOrDefault();
            _no = payNo ?? nextNo;
            InvoiceHint = payNo != null ? "the order's invoice number (first payment)" : nextNo.Length > 0 ? "next number" : "type the invoice number";
            _date = DateTime.Today;
            _customer = row?.Customer ?? "";
            _phone = (row?.CustomerNumber ?? "").Length > 0 ? row!.CustomerNumber : cust?.Phone ?? "";
            _address = cust?.Address ?? "";
            _title = row?.OrderName ?? "";
            _letterhead = LetterheadStore.Settings.Default is "iro" ? "iro" : "pro";
            var typeName = row?.OrderTypeName ?? "";
            foreach (var l in pricing.Lines.Where(l => l.Qty != 0 || l.Unit != 0))
            {
                var label = l.Label.Length > 0 ? l.Label : l.Key;
                var desc = typeName.Length > 0 && !label.Contains(typeName, StringComparison.OrdinalIgnoreCase) ? $"{typeName} - {label}" : label;
                Add(new InvoiceItemEdit { Description = desc, QtyText = l.Qty.ToString(), UnitText = Money.Text(l.Unit) });
            }
            _discount = pricing.Discount > 0 ? Money.Text(pricing.Discount) : "";
            _extra = pricing.Extra > 0 ? Money.Text(pricing.Extra) : "";
            if (Items.Count == 0 && OrderTotal > 0) Add(new InvoiceItemEdit { Description = row?.OrderName is { Length: > 0 } n ? n : typeName, QtyText = "1", UnitText = Money.Text(OrderTotal) });
            if (Items.Count == 0) Add(new InvoiceItemEdit());
        }
        foreach (var n in new[] { nameof(InvoiceNo), nameof(InvoiceHint), nameof(IssueDate), nameof(Customer), nameof(Phone), nameof(Address), nameof(Title), nameof(Notes),
                     nameof(DiscountText), nameof(ExtraText), nameof(IsPro), nameof(IsIro), nameof(IsExisting), nameof(SaveText), nameof(WindowTitle), nameof(ProName), nameof(IroName) })
            OnPropertyChanged(n);
        Recalc();
        IsSaved = existing != null;
    }

    private static string Num(decimal q) => q == Math.Round(q) ? ((long)q).ToString() : q.ToString("0.##");

    /// <summary>The invoice as it will be saved / printed.</summary>
    public OrderInvoiceRow Snapshot() => new()
    {
        OrderId = OrderId, InvoiceNo = _no.Trim(), Letterhead = _letterhead, IssueDate = _date, Customer = _customer.Trim(), CustomerPhone = _phone.Trim(),
        CustomerAddress = _address.Trim(), Title = _title.Trim(), Notes = _notes.Trim(), Discount = Discount, Extra = Extra, Total = Total,
        Items = Items.Where(i => i.Description.Trim().Length > 0 || i.Amount != 0).Select(i => i.ToItem()).ToList(),
        CreatedByName = AppSession.UserName,
    };

    public InvoiceContext Context => new(OrderNumber, DeliveryDate, PaidSoFar, _showPaid);
    public LetterheadDef CurrentLetterhead => LetterheadStore.Settings.Get(_letterhead);

    /// <summary>Checks the invoice before it is saved; null = fine.</summary>
    public string? Problem()
    {
        if (_no.Trim().Length == 0) return "Enter the invoice number.";
        if (_customer.Trim().Length == 0) return "Enter the customer's name.";
        if (!Items.Any(i => i.Description.Trim().Length > 0 && i.Amount > 0)) return "Add at least one item with a quantity and unit price.";
        if (Items.Any(i => i.Qty < 0 || i.Unit < 0)) return "Quantities and prices cannot be below zero.";
        return null;
    }

    /// <summary>Issues (or corrects) the invoice - no payment is created and nothing is marked as paid.</summary>
    public async Task<bool> SaveAsync()
    {
        if (!CanIssue) { Status = "Only Finance or the Admin can issue invoices."; return false; }
        if (Problem() is { } p) { Status = "⚠  " + p; return false; }
        IsBusy = true;
        try
        {
            var saved = await PromoApi.Instance.SaveOrderInvoiceAsync(OrderId, Snapshot());
            IsExisting = true; _no = saved.InvoiceNo;
            InvoiceHint = $"issued {saved.IssueDate:dd MMM yyyy}";
            foreach (var n in new[] { nameof(InvoiceNo), nameof(InvoiceHint), nameof(IsExisting), nameof(SaveText), nameof(WindowTitle) }) OnPropertyChanged(n);
            IsSaved = true;
            Status = $"✔  Invoice {saved.InvoiceNo} saved. No payment was added - the order's balance is unchanged.";
            return true;
        }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; return false; }
        finally { IsBusy = false; }
    }

    public string FileBaseName => string.Concat(("Invoice " + _no.Trim() + " " + _customer.Trim()).Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
}
