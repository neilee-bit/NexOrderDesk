using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>One size group on PAYS: its quantity (from the size table), the unit price Marketing enters and the amount.</summary>
public class PriceLine : ObservableObject
{
    private int _qty;
    private string _unitText = "", _label;
    private List<SizeQty> _sizes = new();
    public PriceLine(string key, string label) { Key = key; _label = label; }
    public string Key { get; }
    /// <summary>v0.7 "adultShort:xs" → "adultShort" (a size group split by price).</summary>
    public string BaseKey => Key.Split(':')[0];
    /// <summary>v0.7 a kids line: the small split button (K2XL-K3XL priced apart) shows on it.</summary>
    public bool IsKids => BaseKey is "kids" or "kidsLong";
    public string Label { get => _label; set => Set(ref _label, value ?? ""); }
    /// <summary>"manual": an order without a size table - the quantity is typed on PAYS.</summary>
    public bool IsManual => Key == "manual" || IsItem;
    /// <summary>v0.6.5 an item added on PAYS (no sizes on the sheet, or something extra): own name and quantity.</summary>
    public bool IsItem => Key.StartsWith("item", StringComparison.Ordinal);
    public int Qty
    {
        get => _qty;
        set { if (Set(ref _qty, Math.Max(0, value))) { OnPropertyChanged(nameof(QtyText)); Changed(); } }
    }
    public string QtyText
    {
        get => _qty.ToString();
        set { if (IsManual) Qty = int.TryParse(new string((value ?? "").Where(char.IsDigit).ToArray()), out var n) ? n : 0; }
    }
    /// <summary>What the unit price box shows / edits ("1350", "1,350.00").</summary>
    public string UnitText
    {
        get => _unitText;
        set { if (Set(ref _unitText, value ?? "")) Changed(); }
    }
    public decimal Unit => Money.Parse(_unitText) ?? 0;
    public decimal Amount => Math.Round(_qty * Unit, 2);
    public string AmountText => Money.Text(Amount);
    public string UnitDisplay => Unit > 0 ? Money.Text(Unit) : "-";
    /// <summary>The sizes with a quantity (PAYS "Order items").</summary>
    public List<SizeQty> Sizes { get => _sizes; set => Set(ref _sizes, value); }
    public event Action? AmountChanged;
    private void Changed() { OnPropertyChanged(nameof(Amount)); OnPropertyChanged(nameof(AmountText)); OnPropertyChanged(nameof(UnitDisplay)); AmountChanged?.Invoke(); }
}

public sealed record SizeQty(string Size, int Qty);

public partial class OrderViewModel
{
    private readonly Dictionary<string, PriceLine> _priceLines = new();
    private bool _paysWired;
    private string _discountText = "", _extraText = "";
    private decimal _paid, _pendingPaid;
    private string _payStatus = "unpaid";
    private DateTimeOffset? _orderCreatedAt;
    private ICommand? _paymentsCmd, _saveDraftCmd, _addItemCmd, _removeItemCmd, _savePricesCmd;

    // ---- v0.6.5 added items and saving prices (Finance, the Order Clerk)
    /// <summary>Adds a priced item with its own name and quantity (when the sheet has no sizes, or for something extra).</summary>
    public ICommand AddItemCommand => _addItemCmd ??= new RelayCommand(_ =>
    {
        EnsurePays();
        int n = Enumerable.Range(1, 30).FirstOrDefault(i => !_priceLines.ContainsKey("item" + i));
        if (n == 0) return;
        var l = Line("item" + n, HasPriceLines ? "Extra item" : (OrderName.Trim().Length > 0 ? OrderName.Trim() : Type.Name));
        l.Qty = TotalQuantity > 0 && !_visibleLines.Any() ? TotalQuantity : 1;
        RefreshPriceLines();
    }, _ => FinanceEditable);
    public ICommand RemoveItemCommand => _removeItemCmd ??= new RelayCommand(p =>
    {
        if (p is not PriceLine { IsItem: true } l) return;
        l.AmountChanged -= RaiseTotals;
        _priceLines.Remove(l.Key);
        RefreshPriceLines();
    }, _ => FinanceEditable);
    /// <summary>Finance / the Order Clerk: save the unit prices of an order that is already online.</summary>
    public ICommand SavePricesCommand => _savePricesCmd ??= new RelayCommand(_ => { if (Cloud != null) _ = Cloud.SavePricesAsync(this); },
        _ => ShowSavePrices && !IsCloudBusy);
    public bool ShowSavePrices => FinanceEditable && CloudId != null && !IsMarketingSheet;
    public bool NoSizesToPrice => FinanceEditable && _visibleLines.Count == 0;

    /// <summary>The size groups with a quantity (and their prices) - only these show on PAYS.</summary>
    public ObservableCollection<PriceLine> PriceLines { get { EnsurePays(); return _visibleLines; } }
    private readonly ObservableCollection<PriceLine> _visibleLines = new();
    public bool HasPriceLines => PriceLines.Count > 0;

    private void EnsurePays()
    {
        if (_paysWired) return;
        _paysWired = true;
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(TotalQuantity) or nameof(FlagTotal) or nameof(SizeRowCount)) RefreshPriceLines();
            else if (e.PropertyName is nameof(DeliveryDate)) OnPropertyChanged(nameof(DeliveryShort));
        };
        foreach (var c in new[] { AdultShortColumn, AdultLongColumn, BottomAdultColumn })
            c.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SizeColumn.Header)) RefreshPriceLines(); };
        FlagSizes.CollectionChanged += (_, _) => RefreshPriceLines();
        Attachments.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasAttachments));
        foreach (var f in FlagSizes) f.PropertyChanged += (_, _) => RefreshPriceLines();
        RefreshPriceLines();
    }

    private PriceLine Line(string key, string label)
    {
        if (!_priceLines.TryGetValue(key, out var l))
        {
            l = new PriceLine(key, label);
            l.AmountChanged += RaiseTotals;
            _priceLines[key] = l;
        }
        else l.Label = label;
        return l;
    }

    /// <summary>v0.7 sizes priced apart: 4XS-2XS ("Extra Small") from XS-5XL, and - when switched on - K2XL-K3XL from K3XS-KXL.</summary>
    public static readonly string[] ExtraSmallSizes = { "4XS", "3XS", "2XS" };
    public static readonly string[] KidsBigSizes = { "K2XL", "K3XL" };
    private bool _splitKids;
    /// <summary>v0.7 the small check button on a kids line: K2XL-K3XL get their own unit price (default: one price K3XS-K3XL).</summary>
    public bool SplitKidsPrice
    {
        get => _splitKids;
        set
        {
            if (!Set(ref _splitKids, value)) return;
            RefreshPriceLines();
        }
    }
    private ICommand? _splitKidsCmd;
    public ICommand ToggleKidsSplitCommand => _splitKidsCmd ??= new RelayCommand(_ => SplitKidsPrice = !SplitKidsPrice, _ => FinanceEditable);

    /// <summary>Quantities per size group, straight from the size table (the server computes the same).</summary>
    public void RefreshPriceLines()
    {
        var wanted = new List<PriceLine>();
        void Group(string key, string label, IEnumerable<SizeEntry> rows)
        {
            var list = rows.Where(r => r.IsActive && (r.Quantity ?? 0) > 0).Select(r => new SizeQty(r.Label, r.Quantity!.Value)).ToList();
            var l = Line(key, label);
            l.Qty = list.Sum(x => x.Qty);
            l.Sizes = list;
            if (l.Qty > 0) wanted.Add(l);
        }
        static bool In(SizeEntry r, string[] set) => set.Contains(r.Label.Trim(), StringComparer.OrdinalIgnoreCase);
        static string Sleeve(string header) { int i = header.IndexOf('('); return i >= 0 ? " " + header[i..] : ""; }
        // adults: 4XS-2XS priced apart from XS-5XL as soon as the order has any of them
        void Adults(string key, string header, ObservableCollection<SizeEntry> rows)
        {
            if (rows.Any(r => r.IsActive && (r.Quantity ?? 0) > 0 && In(r, ExtraSmallSizes)))
            {
                Group(key + ":main", header, rows.Where(r => !In(r, ExtraSmallSizes)));
                Group(key + ":xs", "Extra Small" + Sleeve(header), rows.Where(r => In(r, ExtraSmallSizes)));
            }
            else Group(key, header, rows);
        }
        // kids: one price K3XS-K3XL, or (split button) K2XL-K3XL apart
        void KidsGroup(string key, string label, ObservableCollection<SizeEntry> rows)
        {
            if (_splitKids && rows.Any(r => r.IsActive && (r.Quantity ?? 0) > 0 && In(r, KidsBigSizes)))
            {
                Group(key + ":small", label + " K3XS-KXL", rows.Where(r => !In(r, KidsBigSizes)));
                Group(key + ":big", label + " K2XL-K3XL", rows.Where(r => In(r, KidsBigSizes)));
            }
            else Group(key, label, rows);
        }
        if (IsGarment)
        {
            if (IsBottoms)
            {
                Adults("bottom", BottomAdultColumn.Category.Length > 0 ? BottomAdultColumn.Category : "Adults", BottomSizes);
                Group("optional", "Other sizes", OptionalSizes);
            }
            else
            {
                Adults("adultShort", AdultShortColumn.Header, AdultShort);
                Adults("adultLong", AdultLongColumn.Header, AdultLong);
            }
            KidsGroup("kids", IncludeKidsLong ? "Kids (S/S)" : "Kids", Kids);
            KidsGroup("kidsLong", "Kids (L/S)", KidsLong);          // v0.6.11
            Group("ps", "Pre-Schools", Preschool);
            if (!IsBottoms) Group("optional", "Other sizes", OptionalSizes);      // v0.6.16 typed sizes (3B to 18B ...)
            // a newly split / joined line starts with the price of the line it came from
            foreach (var l in wanted.Where(l => l.UnitText.Length == 0))
            {
                var from = _priceLines.Values.FirstOrDefault(o => o != l && o.BaseKey == l.BaseKey && o.UnitText.Length > 0 && !wanted.Contains(o)
                                                                  && (o.Key == l.BaseKey || l.Key == l.BaseKey || o.Key.EndsWith(":main") || o.Key.EndsWith(":small")));
                if (from != null) l.UnitText = from.UnitText;
            }
        }
        else if (IsFlags)
        {
            var l = Line("flags", "Flags");
            l.Qty = FlagTotal;
            l.Sizes = FlagSizes.Where(f => (f.Quantity ?? 0) > 0).Select(f => new SizeQty($"{f.WidthText} x {f.HeightText}".Trim(' ', 'x'), f.Quantity!.Value)).ToList();
            if (l.Qty > 0) wanted.Add(l);
        }
        else wanted.Add(Line("manual", "Order"));                   // DTF and other free layouts: quantity typed on PAYS
        // v0.6.5 items added on PAYS (e.g. no sizes on the sheet), in the order they were added
        foreach (var it in _priceLines.Values.Where(l => l.IsItem).OrderBy(l => int.TryParse(l.Key[4..], out var n) ? n : 99)) wanted.Add(it);

        if (!wanted.SequenceEqual(_visibleLines))
        {
            _visibleLines.Clear();
            foreach (var l in wanted) _visibleLines.Add(l);
            OnPropertyChanged(nameof(HasPriceLines)); OnPropertyChanged(nameof(NoSizesToPrice));
        }
        RaiseTotals();
    }

    public string DiscountText { get => _discountText; set { if (Set(ref _discountText, value ?? "")) RaiseTotals(); } }
    public string ExtraText { get => _extraText; set { if (Set(ref _extraText, value ?? "")) RaiseTotals(); } }
    public decimal Subtotal => PriceLines.Sum(l => l.Amount);
    public decimal Discount => Money.Parse(_discountText) ?? 0;
    public decimal Extra => Money.Parse(_extraText) ?? 0;
    public decimal OrderTotal => Math.Max(0, Subtotal - Discount + Extra);
    public int PaysQuantity => PriceLines.Sum(l => l.Qty);
    /// <summary>Payments verified by Finance / waiting for Finance (from the server).</summary>
    public decimal Paid { get => _paid; set { if (Set(ref _paid, value)) RaiseTotals(); } }
    public decimal PendingPaid { get => _pendingPaid; set { if (Set(ref _pendingPaid, value)) RaiseTotals(); } }
    /// <summary>
    /// v0.6.16 payments added on PAYS before the order is submitted: kept with the sheet, sent to Finance (with their slips)
    /// once the order is online. They count as "waiting for Finance" straight away.
    /// </summary>
    public System.Collections.ObjectModel.ObservableCollection<QueuedPayment> QueuedPayments { get; } = new();
    public bool HasQueuedPayments => QueuedPayments.Count > 0;
    public decimal QueuedPaid => QueuedPayments.Where(q => !q.Row.IsSample).Sum(q => q.Row.Amount);
    /// <summary>Waiting for Finance: sent and not yet checked, plus the ones still on this sheet.</summary>
    public decimal WaitingPaid => _pendingPaid + QueuedPaid;
    /// <summary>Everything paid so far (verified + waiting) - the balance is calculated from it as soon as a payment is added.</summary>
    public decimal Covered => _paid + WaitingPaid;

    public void QueuePayment(QueuedPayment q) { QueuedPayments.Add(q); AfterQueueChange(); }
    public void UnqueuePayment(QueuedPayment q) { if (QueuedPayments.Remove(q)) AfterQueueChange(); }
    private void AfterQueueChange()
    {
        RaiseTotals();
        foreach (var n in new[] { nameof(HasQueuedPayments), nameof(QueuedPaid), nameof(HasAdvPayment), nameof(HasFullPayment), nameof(PaymentsButtonText) }) OnPropertyChanged(n);
    }

    public decimal Balance => Math.Max(0, OrderTotal - Covered);
    /// <summary>v0.6.14 what the balance bar says (no price yet, fully paid, paid more than the total).</summary>
    public string BalanceLabel => OrderTotal <= 0 ? (Covered > 0 ? "Paid - add the unit prices" : "No price yet")
                                : Covered > OrderTotal + 0.004m ? "Paid more than the total" : IsFullyPaid ? "Fully paid"
                                : Balance <= 0.004m ? "Paid - waiting for Finance" : "Balance";
    public string SubtotalText => Money.Text(Subtotal);
    public string TotalText => Money.Text(OrderTotal);
    public string PaidText => Money.Text(_paid);
    public string PendingPaidText => Money.Text(WaitingPaid);
    public string BalanceText => OrderTotal <= 0 ? (Covered > 0 ? Money.Text(Covered) : "—") : Covered > OrderTotal + 0.004m ? "+ " + Money.Text(Covered - OrderTotal) : Money.Text(Balance);
    /// <summary>v0.6.14 the old Payments button shows only before the order is online (afterwards: the Payment section on PAYS).</summary>
    public bool ShowPaysPaymentsButton => CanUsePayments && CloudId == null;
    public bool HasPendingPaid => WaitingPaid > 0;
    /// <summary>unpaid, partial, full.</summary>
    public string PayStatus { get => _payStatus; set { if (Set(ref _payStatus, value ?? "unpaid")) RaiseTotals(); } }
    public bool IsFullyPaid => _payStatus == "full" || (OrderTotal > 0 && _paid >= OrderTotal);
    public string PayStatusText => IsFullyPaid ? "FULL PAYMENT COMPLETED" : WaitingPaid > 0 ? "PAYMENT WAITING FOR FINANCE"
                                   : _paid > 0 ? "PAY. PENDING - balance due" : OrderTotal > 0 ? "PAY. PENDING" : "No price yet";

    private void RaiseTotals()
    {
        foreach (var n in new[] { nameof(Subtotal), nameof(SubtotalText), nameof(OrderTotal), nameof(TotalText), nameof(Balance), nameof(BalanceText),
                     nameof(PaidText), nameof(PendingPaidText), nameof(HasPendingPaid), nameof(IsFullyPaid), nameof(PayStatusText),
                     nameof(PaysQuantity), nameof(Discount), nameof(Extra), nameof(BalanceLabel), nameof(ShowPaysPaymentsButton), nameof(Covered), nameof(WaitingPaid) })
            OnPropertyChanged(n);
    }

    // ---- dates on PAYS ("02-Dec-26"); the order placed date is set by the server when the order is first saved
    public DateTimeOffset? OrderCreatedAt { get => _orderCreatedAt; set { if (Set(ref _orderCreatedAt, value)) OnPropertyChanged(nameof(PlacedShort)); } }
    public string PlacedShort => _orderCreatedAt == null ? Money.ShortDate(DateTime.Today) : Money.ShortDate(_orderCreatedAt);
    public string DeliveryShort => Money.ShortDate(DeliveryDate);

    // ---- v0.5: PAYS is one page (the "Payment Sheet" back side was removed; slips live in Payments)
    public bool IsPaysBack => false;
    public bool IsPaysFront => true;
    public bool HasAttachments { get { EnsurePays(); return Attachments.Count > 0; } }

    // ---- payments (ADV purple / FULL green), loaded with the order
    public ObservableCollection<PaymentRow> Payments { get; } = new();
    public bool HasAdvPayment => Payments.Any(p => !p.IsFull && !p.IsRejected) || QueuedPayments.Any(q => !q.Row.IsFull);
    public bool HasFullPayment => Payments.Any(p => p.IsFull && !p.IsRejected) || QueuedPayments.Any(q => q.Row.IsFull);
    /// <summary>Indicator state: "approved" once Finance verified one, else "pending" (a submission is not a verified payment).</summary>
    public string AdvBadgeStatus => Payments.Any(p => !p.IsFull && p.IsApproved) ? "approved" : "pending";
    public string FullBadgeStatus => Payments.Any(p => p.IsFull && p.IsApproved) ? "approved" : "pending";
    public int PaymentsWaiting => Payments.Count(p => p.IsPending);
    public string PaymentsButtonText => Payments.Count == 0 ? "Payments" : $"Payments ({Payments.Count})";
    /// <summary>Payments can be added once the order is saved online (Marketing for own orders, the Order Clerk, the Admin).</summary>
    public bool CanUsePayments => Cloud != null && (IsMarketingSheet || IsClerkReview || IsFinanceReview || AppSession.IsAdmin);
    public ICommand PaymentsCommand => _paymentsCmd ??= new RelayCommand(_ => { if (Cloud != null) _ = Cloud.OpenPaymentsAsync(this); },
        _ => CanUsePayments && !IsCloudBusy);

    public void SetPayments(IEnumerable<PaymentRow> list)
    {
        Payments.Clear();
        foreach (var p in list) Payments.Add(p);
        foreach (var n in new[] { nameof(HasAdvPayment), nameof(HasFullPayment), nameof(PaymentsWaiting), nameof(PaymentsButtonText),
                     nameof(AdvBadgeStatus), nameof(FullBadgeStatus) }) OnPropertyChanged(n);
    }

    /// <summary>Marketing: save the order online without sending it (Draft Orders).</summary>
    private ICommand? _duplicateCmd;
    /// <summary>v0.6.1: Duplicate - the same order details as a new sheet, with the size quantities cleared.</summary>
    public ICommand DuplicateCommand => _duplicateCmd ??= new RelayCommand(_ => Cloud?.Duplicate(this), _ => Cloud != null && (AppSession.CanUseMarketing || AppSession.CanUseClerk || AppSession.IsAdmin));
    public bool ShowDuplicate => Cloud != null && (AppSession.CanUseMarketing || AppSession.CanUseClerk || AppSession.IsAdmin);

    public ICommand SaveDraftCommand => _saveDraftCmd ??= new RelayCommand(_ => { if (Cloud != null) _ = Cloud.SaveDraftAsync(this, quiet: false); },
        _ => IsMarketingSheet && IsEditable && !IsCloudBusy && Cloud != null);
    public bool ShowSaveDraft => IsMarketingSheet && IsEditable;

    // ---- snapshot
    public PricingDto CapturePricing()
    {
        EnsurePays();
        return new PricingDto
        {
            // v0.7 a hidden line is kept for its price only when no shown line covers the same sizes (a split line and the
            // whole group never both count)
            Lines = _priceLines.Values.Where(l => _visibleLines.Contains(l) || (l.Unit > 0 && !_visibleLines.Any(v => v.BaseKey == l.BaseKey)))
                .Select(l => new PriceLineDto { Key = l.Key, Label = l.Label, Unit = l.Unit, Qty = l.Qty }).ToList(),
            Discount = Discount, Extra = Extra,
        };
    }

    /// <summary>Fills PAYS from the server (prices, payments summary). Old orders without lines keep their price text.</summary>
    public void ApplyPricing(PricingDto p, OrderFinance? f)
    {
        EnsurePays();
        if (p.Lines.Any(l => l.Key.EndsWith(":big", StringComparison.Ordinal))) _splitKids = true;      // v0.7 saved with K2XL-K3XL apart
        foreach (var d in p.Lines)
        {
            var l = Line(d.Key, d.Label);
            l.UnitText = d.Unit > 0 ? Money.Text(d.Unit) : "";
            if (l.IsManual) l.Qty = d.Qty;
        }
        DiscountText = p.Discount > 0 ? Money.Text(p.Discount) : "";
        ExtraText = p.Extra > 0 ? Money.Text(p.Extra) : "";
        if (f != null) { Paid = f.Paid; PendingPaid = f.Pending; PayStatus = f.PayStatus; }
        RefreshPriceLines();
        OnPropertyChanged(nameof(OldPriceText)); OnPropertyChanged(nameof(HasOldPrice));
    }

    /// <summary>The old price text (orders from v0.3) when no unit prices were entered.</summary>
    public string OldPriceText => !_priceLines.Values.Any(l => l.Unit > 0) && Price.Trim().Length > 0 ? Price.Trim() : "";
    public bool HasOldPrice => OldPriceText.Length > 0;
}
