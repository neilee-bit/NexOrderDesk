using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>An order card / row in Payment Management.</summary>
public sealed class PayOrderItem : ObservableObject
{
    private ImageSource? _preview;
    public PayOrderItem(PayOrderRow row) { Row = row; }
    /// <summary>1.0.3 a search result from any payment section: the section is shown on it.</summary>
    public bool ShowSection { get; init; }
    public PayOrderRow Row { get; }
    public string Id => Row.Id;
    public string NumberText => Row.OrderNumber.Length > 0 ? "#" + Row.OrderNumber : "No number yet";
    public bool HasNumber => Row.OrderNumber.Length > 0;
    public string Title => Row.OrderName.Length > 0 ? Row.OrderName : Row.OrderTypeName;
    public string CustomerText => Row.Customer.Length > 0 ? Row.Customer : "-";
    public string CoordinatorText => Row.Coordinator.Length > 0 ? Row.Coordinator : "-";
    public string DeliveryText => Money.ShortDate(Row.DeliveryDate);
    public string TotalText => Money.Text(Row.Total);
    public string PaidText => Money.Text(Row.Paid);
    public string BalanceText => Money.Text(Row.Balance);
    public string PendingText => Row.Pending > 0 ? "Waiting for Finance " + Money.Text(Row.Pending) : "";
    public bool HasWaiting => Row.Waiting > 0;
    public string WaitingText => Row.Waiting == 1 ? "1 payment to verify" : $"{Row.Waiting} payments to verify";
    public bool IsFull => Row.PayStatus == "full";
    public string PayText => IsFull ? "FULL PAID" : "PAY. PENDING";
    public string CompletedText => Money.ShortDate(Row.FullPaidAt) + (Row.FullPaidByName.Length > 0 ? " · " + Row.FullPaidByName : "");
    /// <summary>Production state from Order Progress.</summary>
    public string ProductionText => Row.Status == "submitted" ? "Waiting for approval"
        : Row.ProductionStatus switch
        {
            "completed" => "Production completed",
            "awaiting_final" => "Final approval",
            "in_production" => "In production · " + Workflow.ShortNameOf(Row.CurrentStage),
            _ => "Approved"
        };
    public bool ProductionDone => Row.ProductionStatus == "completed";
    // v0.6.9 payment terms on the card: pay after the job (with the due date), sample, or "looks like a sample" (Rs 1.00)
    public bool HasTerms => Row.IsCredit || Row.IsSampleOrder || Row.LooksLikeSample;
    public string TermsText => Row.IsCredit ? (Row.DueDate is { } d ? (Row.IsOverdue ? "OVERDUE · due " : "PAY AFTER JOB · due ") + d.ToString("dd-MMM") : "PAY AFTER JOB")
                             : Row.IsSampleOrder ? "SAMPLE" : Row.LooksLikeSample ? "Rs 1 - sample?" : "";
    public string TermsTip => Row.IsCredit ? $"Pays after the job is done - {Row.CreditDays} days" + (Row.CreditLimit > 0 ? $", credit limit Rs {Money.Text(Row.CreditLimit)}" : "") + ". Right-click to change."
                            : Row.IsSampleOrder ? "Sample - nothing owed (free or a token payment). Right-click to change."
                            : "The total or the payment is Rs 1.00 or less - right-click → Payment terms → Sample if it is a sample.";
    public Brush TermsBrush => Row.IsOverdue ? StatusBrushes.Red : Row.IsCredit ? StatusBrushes.Blue : Row.IsSampleOrder ? StatusBrushes.Purple : StatusBrushes.Amber;
    public Brush ProductionBrush => ProductionDone ? StatusBrushes.Green : Row.Status == "submitted" ? StatusBrushes.Grey : StatusBrushes.Amber;
    public ImageSource? Preview { get => _preview; set { if (Set(ref _preview, value)) OnPropertyChanged(nameof(HasPreview)); } }
    public bool HasPreview => _preview != null;
}

/// <summary>A payment in Payment History / Finance's list to verify.</summary>
public sealed class PayHistoryItem
{
    public PayHistoryItem(PaymentRow row) { Row = row; }
    public PaymentRow Row { get; }
    public string NumberText => Row.OrderNumber.Length > 0 ? "#" + Row.OrderNumber : "-";
    public string OrderText => Row.OrderName.Length > 0 ? Row.OrderName : "-";
    public string DateText => Money.ShortDate(Row.PaidOn);
    public string AmountText => Money.Text(Row.Amount);
    public string StatusText => Row.Status switch { "approved" => "Verified · " + Row.ReviewedByName, "rejected" => "Rejected · " + Row.ReviewNote, _ => "Waiting for Finance" };
    public string ByText => (Row.Reference.Length > 0 ? "INV " + Row.Reference + " · " : "") + Row.CreatedByName + " · " + Row.CreatedAt.ToLocalTime().ToString("dd-MMM-yy HH:mm");
    public string FilesText => Row.Files.Count == 0 ? "no slip" : Row.Files.Count == 1 ? "1 slip" : $"{Row.Files.Count} slips";
    public string BalanceText => Row.Total > 0 ? "Balance " + Money.Text(Math.Max(0, Row.Total - Row.Paid)) : "";
}

/// <summary>
/// v0.4 Payment Management: Payment Pending (list / grid with the order picture), payments Finance has to verify,
/// Full Payment Completed and the searchable Payment History.
/// </summary>
public sealed class PaymentsViewModel : ObservableObject
{
    private string _tab = "pending", _search = "", _status = "";
    private bool _isGrid = true, _busy;
    private readonly DispatcherTimer _searchTimer;
    private readonly Dictionary<string, ImageSource> _previews = new();

    public PaymentsViewModel()
    {
        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _searchTimer.Tick += async (_, _) => { _searchTimer.Stop(); await LoadAsync(); };
        Pager.PageChanged += () => { ShowPage(); PageShown?.Invoke(); };   // 1.0.2
        RefreshCommand = new RelayCommand(async _ => await LoadAsync());
        OpenCommand = new RelayCommand(p => Open(p));
        VerifyCommand = new RelayCommand(async p => await ReviewAsync(p as PayHistoryItem, true), _ => !_busy);
        RejectCommand = new RelayCommand(async p => await ReviewAsync(p as PayHistoryItem, false), _ => !_busy);
        DeleteCommand = new RelayCommand(async p => await DeleteAsync(p as PayHistoryItem), _ => !_busy);
        TabCommand = new RelayCommand(p => { if (p is string t) Tab = t; });
        _changed = id => { if (IsVisible) _ = LoadAsync(); };
        try
        {
            var prefs = UiPrefs.Instance;
            if (ViewChoices.Any(c => c.Key == prefs.PaymentsView)) { _viewMode = prefs.PaymentsView; _isGrid = _viewMode != "list"; }
            if (SortChoices.Any(c => c.Key == prefs.PaymentsSort)) _sort = prefs.PaymentsSort;
            _compact = prefs.PaymentsCompact;
        }
        catch { }
        Views.PaymentsWindow.PaymentsChanged += _changed;
        PayMenu.TermsChanged += _changed;
    }
    private readonly Action<string> _changed;
    /// <summary>v0.6.4 sign-out: no more updates (and nothing keeps this page in memory).</summary>
    public void Detach() { Views.PaymentsWindow.PaymentsChanged -= _changed; PayMenu.TermsChanged -= _changed; _searchTimer.Stop(); }

    public bool IsVisible { get; set; }
    /// <summary>The orders of the Payment Pending, Pay after job and Samples tabs (one list, shown as cards or lines).</summary>
    public ObservableCollection<PayOrderItem> Pending { get; } = new();
    public ObservableCollection<PayOrderItem> Completed { get; } = new();
    public ObservableCollection<PayHistoryItem> History { get; } = new();
    public ObservableCollection<PayHistoryItem> ToVerify { get; } = new();
    // 1.0.2 the whole lists; the tabs show one page of 30 (the floating page bar)
    private List<PayOrderItem> _pendingAll = new(), _completedAll = new();
    private List<PayHistoryItem> _historyAll = new();
    public Core.Pager Pager { get; } = new();
    /// <summary>Another page was chosen: the view scrolls back to the top.</summary>
    public event Action? PageShown;

    private void ShowPage()
    {
        switch (_tab)
        {
            case "completed": Pager.Total = _completedAll.Count; Fill(Completed, Pager.Slice(_completedAll)); break;
            case "history": Pager.Total = _historyAll.Count; Fill(History, Pager.Slice(_historyAll)); break;
            case "verify": Pager.Total = 0; break;
            default:
                Pager.Total = _pendingAll.Count; Fill(Pending, Pager.Slice(_pendingAll));
                _ = LoadPreviewsAsync(Pending.ToList());
                break;
        }
        OnPropertyChanged(nameof(PendingCount)); OnPropertyChanged(nameof(PendingSum));
    }

    public bool CanVerify => AppSession.User?.CanFinanceCheck == true || AppSession.IsAdmin;
    public string Tab
    {
        get => _tab;
        set
        {
            if (!Set(ref _tab, value)) return;
            foreach (var n in new[] { nameof(IsPendingTab), nameof(IsVerifyTab), nameof(IsCompletedTab), nameof(IsHistoryTab), nameof(ShowLayoutSwitch),
                                      nameof(IsCreditTab), nameof(IsSamplesTab), nameof(IsOrdersTab), nameof(BalanceHeading) }) OnPropertyChanged(n);
            Pending.Clear(); _pendingAll.Clear(); Pager.Reset(); Pager.Total = 0;
            _ = LoadAsync();
        }
    }
    public bool IsPendingTab { get => _tab == "pending"; set { if (value) Tab = "pending"; } }
    public bool IsVerifyTab { get => _tab == "verify"; set { if (value) Tab = "verify"; } }
    public bool IsCompletedTab { get => _tab == "completed"; set { if (value) Tab = "completed"; } }
    public bool IsHistoryTab { get => _tab == "history"; set { if (value) Tab = "history"; } }
    public bool IsCreditTab { get => _tab == "credit"; set { if (value) Tab = "credit"; } }
    public bool IsSamplesTab { get => _tab == "samples"; set { if (value) Tab = "samples"; } }
    /// <summary>A tab that shows orders as cards / lines (Payment Pending, Pay after job, Samples).</summary>
    public bool IsOrdersTab => _tab is "pending" or "credit" or "samples";
    public bool ShowLayoutSwitch => IsOrdersTab;
    public string BalanceHeading => _tab == "credit" ? "TO COLLECT" : _tab == "samples" ? "BALANCE" : "BALANCE";

    public bool IsGrid { get => _isGrid; set { if (value) ViewMode = _viewMode == "list" ? "medium" : _viewMode; else ViewMode = "list"; } }
    public bool IsList { get => !_isGrid; set { if (value) ViewMode = "list"; } }   // radio: only a check counts (no ping-pong between views)

    // ---- v0.6.11 Explorer-style View ▾ and Sort ▾ for the order cards
    public static readonly MenuChoice[] ViewChoices =
    {
        new("large", "Large cards", "\uE739"), new("medium", "Medium cards", "\uE8A9"), new("small", "Small cards", "\uE80A"),
        new("list", "List", "\uE8FD")
    };
    public static readonly MenuChoice[] SortChoices =
    {
        new("balance", "Biggest balance first", "\uE8C7"), new("delivery", "Delivery date", "\uE787"), new("due", "Due date (pay after job)", "\uE823"),
        new("number", "Order number", "\uE8EF"), new("customer", "Customer name", "\uE77B"), new("newest", "Newest orders first", "\uE81C")
    };
    private string _viewMode = "medium", _sort = "delivery";
    private bool _compact;
    public string ViewMode
    {
        get => _viewMode;
        set
        {
            if (!ViewChoices.Any(c => c.Key == value) || !Set(ref _viewMode, value)) return;
            _isGrid = value != "list";
            foreach (var n in new[] { nameof(IsGrid), nameof(IsList), nameof(CardWidth), nameof(PictureHeight), nameof(ViewText), nameof(ShowPicture) }) OnPropertyChanged(n);
            try { UiPrefs.Instance.PaymentsView = value; UiPrefs.Instance.Save(); } catch { }
        }
    }
    private double _area;
    /// <summary>v0.6.14 the width the cards share (set by the view); the cards widen to fill each line.</summary>
    public double AreaWidth { get => _area; set { if (Math.Abs(_area - value) < 1) return; _area = value; OnPropertyChanged(nameof(CardWidth)); } }
    private double BaseCardWidth => _viewMode switch { "large" => 300, "small" => 190, _ => 232 };
    public double CardWidth
    {
        get
        {
            double m = CardMargin.Left * 2, b = BaseCardWidth;
            if (_area < b + m) return b;
            int cols = Math.Max(1, (int)Math.Floor(_area / (b + m)));
            return Math.Min(Math.Round(b * 1.12), Math.Floor(_area / cols - m));
        }
    }
    public double PictureHeight => _viewMode switch { "large" => 176, "small" => 84, _ => 128 };
    public bool ShowPicture => !_compact;
    public string ViewText => "View: " + (ViewChoices.FirstOrDefault(c => c.Key == _viewMode)?.Name ?? "") + (_compact ? " · compact" : "");
    public bool Compact
    {
        get => _compact;
        set
        {
            if (!Set(ref _compact, value)) return;
            OnPropertyChanged(nameof(ShowPicture)); OnPropertyChanged(nameof(ViewText)); OnPropertyChanged(nameof(CardMargin)); OnPropertyChanged(nameof(CardWidth));
            try { UiPrefs.Instance.PaymentsCompact = value; UiPrefs.Instance.Save(); } catch { }
        }
    }
    public System.Windows.Thickness CardMargin => new(_compact ? 3 : 6);
    public string SortKey
    {
        get => _sort;
        set
        {
            if (!SortChoices.Any(c => c.Key == value) || !Set(ref _sort, value)) return;
            OnPropertyChanged(nameof(SortText));
            try { UiPrefs.Instance.PaymentsSort = value; UiPrefs.Instance.Save(); } catch { }
            if (_pendingAll.Count == 0 && Pending.Count > 0) _pendingAll = Pending.ToList();     // a list filled straight in (self-test)
            _pendingAll = Sorted(_pendingAll).ToList(); Pager.Reset(); ShowPage();
        }
    }
    public string SortText => "Sort: " + (SortChoices.FirstOrDefault(c => c.Key == _sort)?.Name ?? "");
    public IEnumerable<PayOrderItem> Sorted(IEnumerable<PayOrderItem> items) => _sort switch
    {
        "balance" => items.OrderByDescending(i => i.Row.Balance),
        "due" => items.OrderBy(i => i.Row.DueDate ?? DateTime.MaxValue).ThenBy(i => i.Row.DeliveryDate ?? DateTime.MaxValue),
        "number" => items.OrderBy(i => i.Row.OrderNumber.Length == 0).ThenBy(i => long.TryParse(i.Row.OrderNumber, out var n) ? n : long.MaxValue).ThenBy(i => i.Row.OrderNumber, StringComparer.OrdinalIgnoreCase),
        "customer" => items.OrderBy(i => i.Row.Customer, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Row.DeliveryDate ?? DateTime.MaxValue),
        "newest" => items.OrderByDescending(i => i.Row.CreatedAt),
        _ => items.OrderBy(i => i.Row.DeliveryDate ?? DateTime.MaxValue).ThenBy(i => i.Row.OrderNumber, StringComparer.OrdinalIgnoreCase)
    };

    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) { Pager.Reset(); _searchTimer.Stop(); _searchTimer.Start(); } } }
    public string StatusText { get => _status; private set => Set(ref _status, value); }
    public bool IsBusy { get => _busy; private set => Set(ref _busy, value); }

    public int PendingCount => _pendingAll.Count;
    public int VerifyCount => ToVerify.Count;
    public bool HasVerify => ToVerify.Count > 0;
    public string PendingSum => Money.Text(_pendingAll.Sum(p => p.Row.Balance));

    public ICommand RefreshCommand { get; }
    public ICommand OpenCommand { get; }
    public ICommand VerifyCommand { get; }
    public ICommand RejectCommand { get; }
    public ICommand DeleteCommand { get; }
    /// <summary>v0.6.8 Finance (and the Admin) delete payments.</summary>
    public bool CanDelete => AppSession.IsAdmin || AppSession.CanFinance;

    private async Task DeleteAsync(PayHistoryItem? item)
    {
        if (item == null || _busy || !CanDelete) return;
        var owner = System.Windows.Application.Current?.MainWindow;
        if (System.Windows.MessageBox.Show(owner!, Views.PaymentsWindow.DeleteQuestion(item.Row) + $"\n\n{item.NumberText}  {item.OrderText}  ·  {item.Row.Customer}", "Delete payment",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.Yes) return;
        try
        {
            var files = await PromoApi.Instance.DeletePaymentAsync(item.Row.Id);
            foreach (var f in files) { try { await FileStore.DeleteAsync("attachments", f.Path); } catch { /* slip already gone */ } }
            Views.PaymentsWindow.RaiseChanged(item.Row.OrderId);
            _ = ServerHistory.SendPaymentsAsync(item.Row.OrderId);
            await LoadAsync();
            StatusText = $"Payment #{item.Row.PaymentNo} deleted";
        }
        catch (CloudException ex) { StatusText = ex.Message; }
    }

    /// <summary>v0.6.7 ✅ / ❎ on a To Verify line: Finance verifies or rejects without opening the order.</summary>
    private async Task ReviewAsync(PayHistoryItem? item, bool ok)
    {
        if (item == null || _busy) return;
        var owner = System.Windows.Application.Current?.MainWindow;
        var what = $"Payment #{item.Row.PaymentNo} - Rs {item.AmountText} on {item.DateText}\n{item.NumberText}  {item.OrderText}  ·  {item.Row.Customer}";
        string note = "";
        if (ok)
        {
            var slip = item.Row.Files.Count == 0 ? "\n\nNo slip is attached." : "";
            if (System.Windows.MessageBox.Show(owner!, what + slip + "\n\nThe amount and the slip are correct?", "Verify payment",
                    System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;
        }
        else
        {
            var reason = Views.PromptWindow.Ask(owner, "Reject payment", what + "\n\nWhy is it rejected? The person who added it sees this.", "", true, "Reject");
            if (string.IsNullOrWhiteSpace(reason)) return;
            note = reason.Trim();
        }
        try
        {
            await PromoApi.Instance.ReviewPaymentAsync(item.Row.Id, ok, note);
            Views.PaymentsWindow.RaiseChanged(item.Row.OrderId);
            await LoadAsync();
            StatusText = ok ? $"✔ Payment #{item.Row.PaymentNo} verified" : $"Payment #{item.Row.PaymentNo} rejected";
        }
        catch (CloudException ex) { StatusText = ex.Message; }
    }
    public ICommand TabCommand { get; }

    public async Task LoadAsync()
    {
        if (!AppSession.IsOnline || _busy) return;
        IsBusy = true;
        try
        {
            var q = _search.Trim();
            // 1.0.3 a search looks in every payment section (Pending, Pay after job, Samples, Fully paid) and says where each order is
            if (q.Length > 0 && _tab is "pending" or "credit" or "samples" or "completed")
            {
                var found = (await PromoApi.Instance.PaymentOrdersAsync("all", q)).Select(r => new PayOrderItem(r) { ShowSection = true }).ToList();
                if (_tab == "completed") _completedAll = found; else _pendingAll = found;
                ShowPage();
                StatusText = found.Count == 0 ? $"No order matches \"{q}\" in any payment section."
                    : $"{found.Count} order{(found.Count == 1 ? "" : "s")} found in all payment sections";
                return;
            }
            switch (_tab)
            {
                case "pending":
                    _pendingAll = Sorted((await PromoApi.Instance.PaymentOrdersAsync("pending", q)).Select(r => new PayOrderItem(r))).ToList();
                    ShowPage();
                    StatusText = _pendingAll.Count == 0 ? "No outstanding balances." : $"{_pendingAll.Count} orders with a balance - Rs {PendingSum} to collect";
                    break;
                case "credit":
                    _pendingAll = Sorted((await PromoApi.Instance.PaymentOrdersAsync("credit", q)).Select(r => new PayOrderItem(r))).ToList();
                    ShowPage();
                    var overdue = _pendingAll.Where(p => p.Row.IsOverdue).ToList();
                    StatusText = _pendingAll.Count == 0 ? "No orders on pay-after-the-job terms with a balance. Set them per customer (Customers) or per order (right-click)."
                        : $"{_pendingAll.Count} orders to collect after the job - Rs {PendingSum}" + (overdue.Count > 0 ? $"  ·  {overdue.Count} overdue: Rs {Money.Text(overdue.Sum(p => p.Row.Balance))}" : "");
                    break;
                case "samples":
                    _pendingAll = Sorted((await PromoApi.Instance.PaymentOrdersAsync("samples", q)).Select(r => new PayOrderItem(r))).ToList();
                    ShowPage();
                    StatusText = _pendingAll.Count == 0 ? "No sample orders. A SAMPLE payment (or Rs 1.00) marks an order as a sample; right-click an order to set it."
                        : $"{_pendingAll.Count} sample orders - nothing to collect";
                    break;
                case "completed":
                    _completedAll = (await PromoApi.Instance.PaymentOrdersAsync("completed", q)).Select(r => new PayOrderItem(r)).ToList();
                    ShowPage();
                    StatusText = _completedAll.Count == 0 ? "No fully paid orders yet." : $"{_completedAll.Count} orders fully paid";
                    break;
                case "history":
                    _historyAll = (await PromoApi.Instance.PaymentHistoryAsync(q)).Select(r => new PayHistoryItem(r)).ToList();
                    ShowPage();
                    StatusText = _historyAll.Count == 0 ? "No payments found." : $"{_historyAll.Count} payments";
                    break;
                case "verify":
                    break;
            }
            if (CanVerify)
            {
                Fill(ToVerify, (await PromoApi.Instance.PaymentsToVerifyAsync()).Select(r => new PayHistoryItem(r))
                    .Where(p => q.Length == 0 || $"{p.Row.OrderNumber} {p.Row.OrderName} {p.Row.Customer} {p.Row.PaymentNo}".Contains(q, StringComparison.OrdinalIgnoreCase)));
                if (_tab == "verify") StatusText = ToVerify.Count == 0 ? "Nothing to verify." : $"{ToVerify.Count} payments to verify";
            }
            OnPropertyChanged(nameof(PendingCount)); OnPropertyChanged(nameof(VerifyCount)); OnPropertyChanged(nameof(HasVerify)); OnPropertyChanged(nameof(PendingSum));
        }
        catch (CloudException ex) { StatusText = "⚠  " + ex.Message; }
        finally { IsBusy = false; }
    }

    private static void Fill<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var i in items) target.Add(i);
    }

    /// <summary>The order's first picture (cached on this PC by AssetStore).</summary>
    private async Task LoadPreviewsAsync(List<PayOrderItem> items)
    {
        foreach (var i in items.Where(i => i.Row.Preview.Length > 0 && _previews.ContainsKey(i.Row.Preview))) i.Preview = _previews[i.Row.Preview];
        var missing = items.Where(i => i.Preview == null && i.Row.Preview.Length > 0).Select(i => i.Row.Preview).Distinct().ToList();
        foreach (var chunk in missing.Chunk(12))
        {
            try
            {
                var imgs = await AssetStore.LoadThumbsAsync(chunk, 360);
                if (_previews.Count > 300) _previews.Clear();      // v0.7 a bounded cache of small pictures
                foreach (var (k, v) in imgs) _previews[k] = v;
                foreach (var i in items.Where(i => i.Preview == null && imgs.ContainsKey(i.Row.Preview))) i.Preview = imgs[i.Row.Preview];
            }
            catch { }
        }
    }

    private void Open(object? p)
    {
        var (id, title) = p switch
        {
            PayOrderItem o => (o.Id, $"{o.NumberText}  ·  {o.Title}  ·  {o.CustomerText}"),
            PayHistoryItem h => (h.Row.OrderId, $"{h.NumberText}  ·  {h.OrderText}  ·  {h.Row.Customer}"),
            _ => ("", "")
        };
        if (id.Length == 0) return;
        Views.PaymentsWindow.ShowFor(System.Windows.Application.Current.MainWindow, id, title);
        _ = LoadAsync();
    }
}
