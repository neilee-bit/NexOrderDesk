using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.Views;
namespace NexOrderDesk.ViewModels;

public enum AppSection { Progress, Sheets, Finance, Payments, Home, Quotes, Customers, Reports, Tasks, Calendar, Products, BuildBrain, Approvals }

/// <summary>A short message at the bottom right (approval / rejection / sync problems).</summary>
/// <summary>An in-app message (bottom right). v0.6.11: an order message shows a round picture, number, name and customer, and View on hover.</summary>
public sealed class ToastItem : ObservableObject
{
    private System.Windows.Media.ImageSource? _preview;
    public ToastItem(string title, string text, System.Windows.Media.Brush accent) { Title = title; Text = text; Accent = accent; }
    public string Title { get; }
    public string Text { get; }
    public System.Windows.Media.Brush Accent { get; }
    public OrderNotice? Order { get; init; }
    public AppSection? Section { get; init; }
    public bool IsOrder => Order != null;
    public bool IsText => Order == null;
    public string NumberText => Order?.NumberText ?? "";
    public string Name => Order is { } o ? (o.Name.Length > 0 ? o.Name : o.Text) : "";
    public string Customer => Order?.Customer ?? "";
    public bool HasCustomer => Customer.Length > 0;
    public string Kind => Title.ToUpperInvariant();
    public System.Windows.Media.ImageSource? Preview { get => _preview; set { if (Set(ref _preview, value)) OnPropertyChanged(nameof(HasPreview)); } }
    public bool HasPreview => _preview != null;
    // v0.7.4 the time left (a thin bar at the bottom); it stops while the mouse is on the message
    private double _left = 1;
    public double Left { get => _left; set => Set(ref _left, Math.Clamp(value, 0, 1)); }
    public bool Hovered { get; set; }
}

/// <summary>
/// The main window: Home (Order Progress first, Order Sheets), Order Clerk / Marketing layouts, the open order tabs, and the
/// background sync that keeps every department on the same data (every 10 seconds while signed in).
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private OrderViewModel? _selected;
    private AppSection _section;
    private bool _marketingLayout, _showApproved, _syncing, _again;
    private string _syncText = "", _approvedSearch = "";
    private readonly DispatcherTimer _timer;
    private readonly HashSet<long> _toasted = new();
    /// <summary>v0.6.5 a desktop notification (title, text, colour, section to open on click); the window decides when to show it.</summary>
    /// <summary>v0.6.11 the order's round picture, number, name and customer; the window shows it with a View button.</summary>
    public event Action<OrderNotice, AppSection?>? DesktopNotify;
    /// <summary>v0.6.11 orders looked up for a notification (picture, number, name, customer).</summary>
    private readonly Dictionary<string, OrderRow> _noticeRows = new();

    private static OrderNotice NoticeFor(string title, OrderRow? r, System.Windows.Media.Brush accent, string fallback = "") =>
        r == null ? new OrderNotice(title, "", fallback, "", "", accent)
                  : new OrderNotice(title, r.OrderNumber, r.OrderName.Length > 0 ? r.OrderName : r.OrderTypeName + " order", r.Customer, r.Preview, accent, r.Id);

    private async Task<OrderRow?> NoticeRowAsync(string orderId)
    {
        if (string.IsNullOrEmpty(orderId)) return null;
        if (_noticeRows.TryGetValue(orderId, out var r)) return r;
        try { r = await PromoApi.Instance.OrderHeaderAsync(orderId); } catch (CloudException) { return null; }
        if (r != null) { if (_noticeRows.Count > 200) _noticeRows.Clear(); _noticeRows[orderId] = r; }
        return r;
    }
    private HashSet<string>? _seenIncoming, _seenFinance;       // null until the first list: what is already there is not "new"

    /// <summary>Raises DesktopNotify for the orders in a list that were not there last time.</summary>
    private void NotifyNew(ref HashSet<string>? seen, IEnumerable<CloudOrderItem> items, string title, AppSection section, System.Windows.Media.Brush accent)
    {
        var now = items.ToList();
        if (seen == null) { seen = now.Select(i => i.Id.ToString()).ToHashSet(); return; }
        var fresh = new List<CloudOrderItem>();
        foreach (var i in now) if (seen.Add(i.Id.ToString())) fresh.Add(i);
        if (fresh.Count == 0) return;
        var first = fresh[0];
        var n = fresh.Count == 1 ? NoticeFor(title, first.Row, accent)
            : new OrderNotice(title, "", $"{fresh.Count} new orders", $"{first.Title} and {fresh.Count - 1} more", first.Row.Preview, accent);
        DesktopNotify?.Invoke(n, section);
    }
    private int _tick;
    private readonly CloudActions _cloud;
    private readonly Dictionary<string, OrderRow> _approvedCache = new();
    /// <summary>Orders being opened right now (by id): a second click while loading does not open a second tab.</summary>
    private readonly HashSet<string> _opening = new();
    private DateTime _lastNew;
    private string _recordsMode = "approved";
    private List<CloudOrderItem> _declined = new();
    private DispatcherTimer? _searchTimer;
    private DateTimeOffset? _approvedStamp;
    private DateTimeOffset _lastFull;

    public MainViewModel()
    {
        Settings = SettingsService.Instance;
        Optimistic.Undone += OnUndone;                          // 1.0 an optimistic change the server refused
        Features.Changed += OnFeatures;
        UpdateNotice.Changed += OnUpdateNotice;
        Optimistic.Queued += OnQueued; OfflineQueue.Note += OnQueued;      // 1.0 kept on this PC / sent later
        _cloud = new CloudActions(RefreshAsync, o => RemoveTab(o), SuggestNumberAsync, Duplicate);
        // v0.2 fix (duplicate tabs): the view follows the collection by itself. Calling Refresh() inside CollectionChanged
        // rebuilt the view before the view handled the same Add, so every new / opened order appeared as two tabs.
        TabsView = new ListCollectionView(Tabs) { Filter = o => o is OrderViewModel t && t.IsMarketingSheet == _marketingLayout };
        Tabs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoTabs));

        NewOrderCommand = new RelayCommand(p => { if (p is OrderTypeDef t) NewOrder(t); }, _ => CanSeeSheets);
        CloseTabCommand = new RelayCommand(p => { if (p is OrderViewModel o) CloseTab(o); });
        ExportCommand = new RelayCommand(_ => Export());
        ImportCommand = new RelayCommand(_ => Import());
        ManageTypesCommand = new RelayCommand(_ => ManageTypes());
        HomeCommand = new RelayCommand(_ => GoHome());
        ShowProgressCommand = new RelayCommand(_ => Section = AppSection.Progress, _ => CanSeeProgress);
        ShowSheetsCommand = new RelayCommand(_ => { Section = AppSection.Sheets; ShowApproved = false; }, _ => CanSeeSheets);
        SetLayoutCommand = new RelayCommand(p => IsMarketingLayout = p as string == "marketing", _ => CanSwitchLayout);
        OpenCloudOrderCommand = new RelayCommand(async p => { if (p is CloudOrderItem i) await OpenCloudOrderAsync(i); });
        PayMenu.OpenOrder = OpenOrderByIdAsync;                          // v0.6.9 right-click in Payment Management, Payments window
        OrderViewModel.ReopenRequested -= OnReopenRequested;
        OrderViewModel.ReopenRequested += OnReopenRequested;            // v0.6.9 Finance cancelled its changes: load the order again
        ShowApprovedCommand = new RelayCommand(_ => { Section = AppSection.Sheets; ShowApproved = !ShowApproved; }, _ => CanSeeRecords);
        OpenDocumentCommand = new RelayCommand(async p => { if (p is CloudOrderItem i) await OpenPdfAsync(i); });
        OpenProgressDetailCommand = new RelayCommand(p => { if (p is CloudOrderItem i) OpenDetail(i.Row); });
        DeleteMyOrderCommand = new RelayCommand(async p => { if (p is CloudOrderItem i) await DeleteMineAsync(i); });
        RefreshCommand = new RelayCommand(async _ => await RefreshAsync());
        DismissToastCommand = new RelayCommand(p => { if (p is ToastItem t) Toasts.Remove(t); });
        ViewToastCommand = new RelayCommand(async p => { if (p is ToastItem t) await ViewToastAsync(t); });

        _fallback = msg => Application.Current?.Dispatcher.InvokeAsync(() => Toast("Company server", msg, StatusBrushes.Amber));
        FileStore.Fallback += _fallback;
        Progress.OpenDetail = OpenDetail;
        Progress.OpenView = row => _ = ViewOrderAsync(row);                // v0.6: the software sheet, not the PDF
        WireV06();
        AdminMenu.DeleteRequested = DeleteOrderAsync;
        ViewOrderCommand = new RelayCommand(p => { if (p is CloudOrderItem i) { if (i.IsArchiveOnly) _ = OpenPdfAsync(i); else _ = ViewOrderAsync(i.Row); } });
        OpenFinanceOrderCommand = new RelayCommand(async p => { if (p is CloudOrderItem i) await OpenFinanceOrderAsync(i); });
        ShowFinanceCommand = new RelayCommand(_ => Section = AppSection.Finance, _ => CanSeeFinance);
        Progress.Reload = RefreshAsync;

        // layout: Marketing users start in the Marketing layout; Order Clerks (and everyone offline) in the Order Clerk layout
        _marketingLayout = AppSession.CanUseMarketing && !AppSession.CanUseClerk;
        // Finance Checking accounts start in Finance Check; everyone else in Order Progress (or Order Sheets)
        _section = AppSession.User is { CanFinanceCheck: true, IsAdmin: false } ? AppSection.Finance
                 : CanSeeProgress ? AppSection.Progress : CanSeeSheets ? AppSection.Sheets : CanSeeFinance ? AppSection.Finance : AppSection.Progress;
        // v0.5: everyone signed in starts on the Home dashboard
        if (CanSeeHome) _section = AppSection.Home;

        // first sheet (offline / Order Clerk), like NexOrderDesk 2.9
        if (CanSeeSheets && !_marketingLayout && Settings.OrderTypes.Count > 0) NewOrder(Settings.OrderTypes[0], showSheets: false);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _timer.Tick += async (_, _) => await RefreshAsync(quiet: true);
        if (AppSession.IsOnline) { _timer.Start(); _ = StartOnlineAsync(); }
        else StartupTrace.Ready();                                          // 1.0.1 offline: ready at once
        SyncText = AppSession.IsOnline ? "Connecting…" : "Offline - order sheets on this PC only";
        UpdateConnection(AppSession.IsOnline);
        StartSessionWatch();                                                // v0.6: 12-hour sign-in (not Admin / Owners)
        if (_section == AppSection.Home) _ = LoadHomeAsync();
    }

    public SettingsService Settings { get; }
    public ProgressViewModel Progress { get; } = new();

    // ---------------------------------------------------------------- user / permissions
    public string UserName => AppSession.UserName;
    public string DepartmentName => AppSession.User?.Department switch
    {
        null => "Offline",
        var d => _departmentNames.TryGetValue(d, out var n) ? n : d.Replace('_', ' ')
    };
    private static readonly Dictionary<string, string> _departmentNames = new()
    {
        ["admin"] = "Admin", ["order_clerk"] = "Order Clerk", ["marketing"] = "Marketing", ["design"] = "Design",
        ["printing"] = "Printing", ["pressing"] = "Sublimation Pressing", ["production_manager"] = "Production Manager",
        ["finance"] = "Finance Checking"
    };
    public string UserInitials => string.Concat(UserName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
    public bool IsOnline => AppSession.IsOnline;
    public bool IsAdmin => AppSession.IsAdmin;
    /// <summary>Admin, or a section leader (manages the own department).</summary>
    public bool CanManageUsers => AppSession.User?.CanManageUsers ?? false;
    public string AdminButtonText => AppSession.IsAdmin ? "Admin" : "My team";
    public bool CanSeeProgress => AppSession.CanSeeProgress;
    public bool CanSeeSheets => AppSession.CanSeeSheets;
    public bool CanSwitchLayout => AppSession.CanSwitchLayout;
    public bool CanSeeFinance => AppSession.User?.SeesFinance ?? false;
    public bool ShowNav => (CanSeeProgress ? 1 : 0) + (CanSeeSheets ? 1 : 0) + (CanSeeFinance ? 1 : 0) + (CanSeePayments ? 1 : 0) + (CanSeeHome ? 1 : 0) + (CanSeeQuotes ? 1 : 0) >= 2;
    public bool HasNoAccess => !CanSeeProgress && !CanSeeSheets && !CanSeeFinance && !CanSeePayments;
    /// <summary>v0.4 Payment Management: Marketing, the Order Clerk, Finance and the Admin.</summary>
    public bool CanSeePayments => AppSession.User is { Active: true } u && (u.IsAdmin || u.CanFinanceCheck || u.CanUseMarketing || u.CanUseClerk);
    public PaymentsViewModel Payments { get; } = new();
    public string SyncText { get => _syncText; private set => Set(ref _syncText, value); }

    // ---------------------------------------------------------------- sections
    public AppSection Section
    {
        get => _section;
        set
        {
            value = CheckSection(value);                                    // v0.6 sections
            if (value == AppSection.Home && !CanSeeHome) value = AppSection.Progress;
            if (value == AppSection.Quotes && !CanSeeQuotes) value = CanSeeHome ? AppSection.Home : AppSection.Progress;
            if (value == AppSection.Payments && !CanSeePayments) value = AppSection.Progress;
            if (value == AppSection.Finance && !CanSeeFinance) value = AppSection.Progress;
            if (value == AppSection.Progress && !CanSeeProgress) value = CanSeeSheets ? AppSection.Sheets : AppSection.Finance;
            if (value == AppSection.Sheets && !CanSeeSheets) value = CanSeeProgress ? AppSection.Progress : AppSection.Finance;
            if (Set(ref _section, value))
            {
                OnPropertyChanged(nameof(IsProgressSection)); OnPropertyChanged(nameof(IsSheetsSection)); OnPropertyChanged(nameof(IsFinanceSection));
                OnPropertyChanged(nameof(IsPaymentsSection)); OnPropertyChanged(nameof(IsHomeSection)); OnPropertyChanged(nameof(IsQuotesSection));
                Payments.IsVisible = value == AppSection.Payments;
                if (value == AppSection.Quotes) _ = Quotes.EnterAsync();          // v0.6.1: always a new quotation
                if (value == AppSection.Home) _ = LoadHomeAsync();
                if (value == AppSection.Finance && DateTime.UtcNow - _lastSync > TimeSpan.FromSeconds(8)) _ = RefreshAsync(quiet: true);   // v0.6.4 not twice in a row
                if (value == AppSection.Payments && Stale("payments", 20)) _ = Payments.LoadAsync();     // v0.6.4: not again within 20 s
                OnSectionShown(value);
            }
        }
    }
    // settable so the navigation radio buttons can bind two-way (a click selects the section, Home updates the buttons)
    public bool IsProgressSection
    {
        get => _section == AppSection.Progress && CanSeeProgress;
        set { if (value) Section = AppSection.Progress; else OnPropertyChanged(); }
    }
    public bool IsSheetsSection
    {
        get => _section == AppSection.Sheets && CanSeeSheets;
        set { if (value) { Section = AppSection.Sheets; } else OnPropertyChanged(); }
    }

    public bool IsPaymentsSection
    {
        get => _section == AppSection.Payments && CanSeePayments;
        set { if (value) Section = AppSection.Payments; else OnPropertyChanged(); }
    }

    public bool IsFinanceSection
    {
        get => _section == AppSection.Finance && CanSeeFinance;
        set { if (value) Section = AppSection.Finance; else OnPropertyChanged(); }
    }

    // ---------------------------------------------------------------- v0.3 Finance Checking
    public ObservableCollection<CloudOrderItem> FinanceQueue { get; } = new();
    public ObservableCollection<CloudOrderItem> FinanceChecked { get; } = new();
    public int FinanceCheckedCount => FinanceChecked.Count;

    // ---- v0.6.11 Finance Checking: sort and compact rows (remembered on this PC), "checked recently" folded at the bottom
    public static readonly (string Key, string Name)[] FinanceSorts =
    {
        ("sent", "Date sent (newest first)"), ("sent_old", "Date sent (oldest first)"), ("modified", "Last modified"),
        ("number", "Order number"), ("delivery", "Delivery date"),
    };
    public string FinanceSort
    {
        get => Services.UiPrefs.Instance.FinanceSort;
        set
        {
            if (Services.UiPrefs.Instance.FinanceSort == value) return;
            Services.UiPrefs.Instance.FinanceSort = value; SavePrefs();
            OnPropertyChanged(); OnPropertyChanged(nameof(FinanceSortText));
            Replace(FinanceQueue, SortFinance(FinanceQueue.ToList()));
        }
    }
    public string FinanceSortText => FinanceSorts.FirstOrDefault(s => s.Key == FinanceSort).Name ?? FinanceSorts[0].Name;
    public bool FinanceCompact
    {
        get => Services.UiPrefs.Instance.FinanceCompact;
        set { if (Services.UiPrefs.Instance.FinanceCompact == value) return; Services.UiPrefs.Instance.FinanceCompact = value; SavePrefs(); OnPropertyChanged(); }
    }
    private bool _financeCheckedOpen;
    /// <summary>"Checked recently" is a folded box at the bottom of the list (open = the whole list, in its own scroll box).</summary>
    public bool FinanceCheckedOpen { get => _financeCheckedOpen; set => Set(ref _financeCheckedOpen, value); }
    private static void SavePrefs() { try { Services.UiPrefs.Instance.Save(); } catch { /* not important */ } }

    internal IEnumerable<CloudOrderItem> SortFinance(IEnumerable<CloudOrderItem> items) => FinanceSort switch
    {
        "sent_old" => items.OrderBy(i => i.Row.SubmittedAt ?? i.Row.UpdatedAt),
        "modified" => items.OrderByDescending(i => i.Row.UpdatedAt),
        "number" => items.OrderBy(i => i.Row.OrderNumber.Length == 0).ThenBy(i => long.TryParse(i.Row.OrderNumber, out var n) ? n : long.MaxValue).ThenBy(i => i.Row.OrderNumber),
        "delivery" => items.OrderBy(i => i.Row.DeliveryDate ?? DateTime.MaxValue),
        _ => items.OrderByDescending(i => i.Row.SubmittedAt ?? i.Row.UpdatedAt),
    };
    public int FinanceCount => FinanceQueue.Count;
    public bool HasFinanceQueue => FinanceQueue.Count > 0;
    public bool HasNoFinanceOrder => _financeOrder == null;
    public ICommand OpenFinanceOrderCommand { get; }
    public ICommand ViewOrderCommand { get; }
    public ICommand ShowFinanceCommand { get; }
    private OrderViewModel? _financeOrder;
    /// <summary>The Marketing order Finance is checking now (read-only sheet, price, advance, payment documents).</summary>
    public OrderViewModel? FinanceOrder
    {
        get => _financeOrder;
        private set
        {
            var old = _financeOrder;
            if (!Set(ref _financeOrder, value)) return;
            old?.Detach();
            if (value != null) { value.IsSelectedTab = true; ThemeService.Apply(value.AccentHex); }
            OnPropertyChanged(nameof(HasNoFinanceOrder));
        }
    }

    /// <summary>v0.6.10 closes the order Finance has open (asks first while it is being edited).</summary>
    public ICommand CloseFinanceOrderCommand => _closeFinCmd ??= new RelayCommand(_ =>
    {
        if (FinanceOrder is not { } o) return;
        if (o.FinanceEditing && MessageBox.Show(Application.Current.MainWindow, "Close this order? Your changes to it are not saved.", AppInfo.ProductName,
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        FinanceOrder = null;
    });
    private ICommand? _closeFinCmd;

    private Task OpenFinanceOrderAsync(CloudOrderItem item) => OpenFinanceOrderByIdAsync(item.Id, true);

    /// <summary>
    /// v0.6.9 from Payment Management (right-click) and the Payments window: open an order - Finance in Finance Checking
    /// (on its PAYS side, or the sheet), everyone else in Order Sheets.
    /// </summary>
    public async Task OpenOrderByIdAsync(string id, bool pays)
    {
        if (string.IsNullOrEmpty(id)) return;
        if (CanSeeFinance)
        {
            Section = AppSection.Finance;
            if (FinanceOrder?.CloudId == id) { FinanceOrder.IsAdvanceSide = pays; return; }
            await OpenFinanceOrderByIdAsync(id, pays);
            return;
        }
        try
        {
            var row = await PromoApi.Instance.OrderAsync(id);
            if (row == null) return;
            await OpenCloudOrderAsync(new CloudOrderItem(row));
            if (pays && SelectedTab is { } t && t.CloudId == id && t.ShowFinance) t.IsAdvanceSide = true;
        }
        catch (CloudException ex) { MessageBox.Show(Application.Current.MainWindow, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void OnReopenRequested(OrderViewModel o)
    {
        if (o != FinanceOrder || o.CloudId is not { } id) return;
        var pays = o.IsAdvanceSide;
        FinanceOrder = null;
        await OpenFinanceOrderByIdAsync(id, pays);
    }

    private async Task OpenFinanceOrderByIdAsync(string id, bool pays)
    {
        if (FinanceOrder?.CloudId == id) return;
        if (!_opening.Add(id)) return;
        Mouse.OverrideCursor = Cursors.AppStarting;
        try
        {
            var o = await LoadOrderAsync(id, SheetMode.FinanceReview);
            if (o == null) return;
            o.SetEditable(false);
            o.IsAdvanceSide = pays;                                       // Finance starts on the price / advance side
            FinanceOrder = o;
        }
        catch (CloudException ex) { MessageBox.Show(Application.Current.MainWindow, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { _opening.Remove(id); Mouse.OverrideCursor = null; }
    }

    // ---------------------------------------------------------------- v0.3 Admin: delete a complete order (right-click)
    private async Task DeleteOrderAsync(OrderRow row)
    {
        if (AppSession.User?.CanDeleteOrders != true) return;                 // 1.0.3 Admin or Vice-Admin
        var name = $"{(row.OrderNumber.Length > 0 ? "#" + row.OrderNumber + "  " : "")}{(row.OrderName.Length > 0 ? row.OrderName : row.OrderTypeName)}";
        if (MessageBox.Show(Application.Current.MainWindow,
                $"Delete this order completely?\n\n{name}\nCustomer: {row.Customer}\n\nIts sheet, price / advance sheet, production progress, history, PDFs and attachments are removed for everyone. This cannot be undone.",
                "Delete order", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var typed = Views.PromptWindow.Ask(Application.Current.MainWindow, "Delete order", "To confirm, type DELETE:", "", okText: "Delete for good");
        if (!string.Equals(typed?.Trim(), "DELETE", StringComparison.OrdinalIgnoreCase)) { Toast("Not deleted", "The order was kept.", StatusBrushes.Grey); return; }
        try
        {
            bool isOnline = Guid.TryParse(row.Id, out _);
            var files = new List<(string Bucket, string Path)>();
            if (isOnline) files = (await PromoApi.Instance.AdminDeleteOrderAsync(row.Id)).Files;
            else if (row.PdfPath is { Length: > 0 } p) files.Add(("documents", p));
            // close it wherever it is open
            foreach (var t in Tabs.Where(t => t.CloudId == row.Id).ToList()) RemoveTab(t);
            if (FinanceOrder?.CloudId == row.Id) FinanceOrder = null;
            int failed = 0;
            foreach (var (bucket, path) in files)
            {
                try { await FileStore.DeleteAsync(bucket, path); } catch (CloudException) { failed++; }
            }
            try { await OrderArchive.DeleteAsync(row.Id); } catch (CloudException) { failed++; }
            Toast("Order deleted", name + (failed > 0 ? $" - {failed} file(s) could not be removed now (server not reachable)." : ""), StatusBrushes.Grey);
            _approvedCache.Remove(row.Id);
            await RefreshAsync();
            if (_showApproved && _recordsMode == "history") ScheduleHistorySearch(immediate: true);
            Progress.RemoveArchived(row.Id);
        }
        catch (CloudException ex) { MessageBox.Show(Application.Current.MainWindow, ex.Message, "Delete order", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // ---------------------------------------------------------------- v0.3 profile picture
    public System.Windows.Media.ImageSource? Avatar => Services.AvatarService.Image(AppSession.User?.Avatar);
    public bool HasAvatar => Avatar != null;
    public bool NoAvatar => Avatar == null;
    public void AvatarChanged() { OnPropertyChanged(nameof(Avatar)); OnPropertyChanged(nameof(HasAvatar)); OnPropertyChanged(nameof(NoAvatar)); }

    /// <summary>Home: Order Progress first (or Order Sheets for accounts without progress).</summary>
    private void GoHome()
    {
        ShowApproved = false;
        Section = CanSeeHome ? AppSection.Home : CanSeeProgress ? AppSection.Progress : AppSection.Sheets;   // v0.5: the dashboard
    }

    // ---------------------------------------------------------------- layouts
    public bool IsMarketingLayout
    {
        get => _marketingLayout;
        set
        {
            if (value && !AppSession.CanUseMarketing || !value && !AppSession.CanUseClerk) return;
            if (!Set(ref _marketingLayout, value)) return;
            ShowApproved = false;
            OnPropertyChanged(nameof(IsClerkLayout)); OnPropertyChanged(nameof(LayoutName)); OnPropertyChanged(nameof(SideTitle)); OnPropertyChanged(nameof(ShowSideCount)); OnPropertyChanged(nameof(SideCount));
            OnPropertyChanged(nameof(ShowClerkPanel)); OnPropertyChanged(nameof(ShowMarketingPanel));
            OnPropertyChanged(nameof(EmptyText));
            TabsView.Refresh();
            SelectedTab = Tabs.FirstOrDefault(t => t.IsMarketingSheet == value);
            OnPropertyChanged(nameof(HasNoTabs));
        }
    }
    public bool IsClerkLayout { get => !_marketingLayout; set { if (value) IsMarketingLayout = false; } }
    public string LayoutName => _marketingLayout ? "Marketing" : "Order Clerk";
    public string SideTitle => IsSideWaiting ? "WAITING FOR APPROVAL" : IsSideApproved ? "APPROVED FOR PRINTING" : _marketingLayout ? "MY ORDERS" : "INCOMING ORDERS";
    /// <summary>The side list is only useful online.</summary>
    public bool ShowSideList => AppSession.IsOnline || TestApprovalTabs;

    // ---------------------------------------------------------------- order lists
    public ObservableCollection<CloudOrderItem> Incoming { get; } = new();
    /// <summary>v0.5 Order Clerk: Marketing orders still at Finance ("Pending (Finance)") - visible, not to approve yet.</summary>
    public ObservableCollection<CloudOrderItem> IncomingAtFinance { get; } = new();
    /// <summary>v0.6.10 "Finance first": orders the Order Clerk approved that wait for FIN. OK (not printed / in production yet).</summary>
    public ObservableCollection<CloudOrderItem> WaitingFinance { get; } = new();
    public bool HasWaitingFinance => WaitingFinance.Count > 0;
    public int WaitingFinanceCount => WaitingFinance.Count;
    public bool HasIncomingAtFinance => IncomingAtFinance.Count > 0;
    public int AtFinanceCount => IncomingAtFinance.Count;
    public ObservableCollection<CloudOrderItem> Mine { get; } = new();
    /// <summary>v0.4 Marketing: Draft Orders (saved, not sent) and Submitted Orders (everything sent, with its checks).</summary>
    public ObservableCollection<CloudOrderItem> MineDrafts { get; } = new();
    public ObservableCollection<CloudOrderItem> MineSubmitted { get; } = new();

    /// <summary>v0.5 Marketing: copies the customer message of an approved order and shows it (text + picture).</summary>
    private ICommand? _additionalCmd;
    /// <summary>v0.6: "Additional qty" - an approved order copied with empty size quantities as a new order.</summary>
    public ICommand AdditionalQtyCommand => _additionalCmd ??= new RelayCommand(async p =>
    {
        var row = p switch { CloudOrderItem i => i.Row, OrderRow r => r, _ => null };
        if (row == null) return;
        var ok = MessageBox.Show(Application.Current.MainWindow, $"Make an additional quantity order from #{row.OrderNumber} ({row.OrderName})?\n\n" +
            "A new sheet opens with the same details and pictures, but every size quantity is empty. It is processed as a new order with a new order number.",
            "Additional quantity", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (ok == MessageBoxResult.OK) await AdditionalQuantityAsync(row.Id);
    }, p => CanSeeSheets && p switch { CloudOrderItem i => i.Row.Status == "approved", OrderRow r => r.Status == "approved", _ => false });

    public ICommand CustomerMessageCommand => _customerMsgCmd ??= new RelayCommand(p =>
    {
        if (p is not CloudOrderItem i || !i.CanCopyMessage) return;
        var info = i.MessageInfo;
        if (OrderConfirmation.CopyText(OrderConfirmation.Text(info)))
            Toast("Customer message copied", $"#{i.Row.OrderNumber} - paste it in WhatsApp, SMS or e-mail", StatusBrushes.Green);
        Views.ConfirmationWindow.Show(info, i.TypeName);
    });
    private ICommand? _customerMsgCmd;
    private readonly Dictionary<string, OrderFinance> _paySums = new();
    public int DraftCount => MineDrafts.Count;
    public int SubmittedCount => MineSubmitted.Count;
    private bool _showDrafts;
    public bool ShowDrafts { get => _showDrafts; set { if (Set(ref _showDrafts, value)) OnPropertyChanged(nameof(ShowSubmitted)); } }
    public bool ShowSubmitted { get => !_showDrafts; set { if (value) ShowDrafts = false; } }
    public ObservableCollection<CloudOrderItem> Approved { get; } = new();
    public ObservableCollection<CloudOrderItem> ApprovedView { get; } = new();
    public ObservableCollection<ToastItem> Toasts { get; } = new();
    public ICommand ViewToastCommand { get; }
    public int IncomingCount => Incoming.Count;
    public int ApprovedCount => Approved.Count;
    public int MineUnread => Mine.Count(m => m.HasUnread);
    public bool HasIncoming => Incoming.Count > 0;
    public bool HasMine => Mine.Count > 0;
    public bool ShowApproved
    {
        get => _showApproved;
        set
        {
            if (value && !CanSeeRecords) value = false;
            if (!Set(ref _showApproved, value)) return;
            OnPropertyChanged(nameof(ShowTabsArea));
            if (!value) return;
            // first available view for this account
            if (_recordsMode == "approved" && !CanSeeApproved) RecordsMode = CanSeeDeclined ? "declined" : "history";
            else if (_recordsMode == "declined") _ = LoadDeclinedAsync();
            else if (_recordsMode == "history") ScheduleHistorySearch(immediate: true);
        }
    }
    public bool ShowTabsArea => !_showApproved;
    public string ApprovedSearch
    {
        get => _approvedSearch;
        set
        {
            if (!Set(ref _approvedSearch, value ?? "")) return;
            if (_recordsMode == "history") ScheduleHistorySearch(); else FilterApproved();
        }
    }

    // v0.2: Approved Orders section with a switch: Approved / Declined / Order history (search all old orders)
    public bool CanSeeApproved => AppSession.User?.SeesApproved ?? false;
    public bool CanSeeDeclined => AppSession.User?.SeesDeclined ?? false;
    public bool CanSeeHistory => AppSession.User?.SeesHistory ?? false;
    public bool CanSeeRecords => CanSeeApproved || CanSeeDeclined || CanSeeHistory;
    public string RecordsMode
    {
        get => _recordsMode;
        set
        {
            if (!Set(ref _recordsMode, value)) return;
            foreach (var n in new[] { nameof(IsApprovedMode), nameof(IsDeclinedMode), nameof(IsHistoryMode), nameof(RecordsTitle), nameof(RecordsHint),
                         nameof(SearchHint), nameof(CanOpenSheetInList) })
                OnPropertyChanged(n);
            ApprovedView.Clear();
            if (value == "declined") _ = LoadDeclinedAsync();
            else if (value == "history") ScheduleHistorySearch(immediate: true);
            else FilterApproved();
        }
    }
    public bool IsApprovedMode { get => _recordsMode == "approved"; set { if (value) RecordsMode = "approved"; } }
    public bool IsDeclinedMode { get => _recordsMode == "declined"; set { if (value) RecordsMode = "declined"; } }
    public bool IsHistoryMode { get => _recordsMode == "history"; set { if (value) RecordsMode = "history"; } }
    public string RecordsTitle => _recordsMode switch { "declined" => "Declined Orders", "history" => "Order History", _ => "Approved Orders" };
    public string RecordsHint => _recordsMode switch
    {
        "declined" => "Every order the Order Clerk declined, with the reason - the status shows what happened next. The full history is kept.",
        "history" => OrderArchive.Available
            ? "All orders - online and in the company server archive (also old imported PDFs). Search by customer, order number, order name or phone."
            : "All orders online. Search by customer, order number, order name or phone. (Admin can set up the company server archive.)",
        _ => "Documents: every approval is saved as a PDF (with versions when corrected). Open an order for its full history."
    };
    public string SearchHint => _recordsMode == "history" ? "Customer, order number, order name or phone…" : "Search…";
    public bool CanOpenSheetInList => _recordsMode != "history" || true;
    public bool HasNoRecords => ApprovedView.Count == 0;

    // ---------------------------------------------------------------- tabs
    public ObservableCollection<OrderViewModel> Tabs { get; } = new();
    /// <summary>Tabs of the current layout (Order Clerk sheets or Marketing sheets).</summary>
    public ICollectionView TabsView { get; }
    /// <summary>Order types offered in the New Order menu (user-editable, each with its own theme colour).</summary>
    public ObservableCollection<OrderTypeDef> OrderTypes => Settings.OrderTypes;
    public bool HasNoTabs => !Tabs.Any(t => t.IsMarketingSheet == _marketingLayout);
    public string EmptyText => _marketingLayout ? "Press  +  to start a new order for the Order Clerk" :
        AppSession.IsOnline ? "Open an incoming order on the left, or press  +  for a new order" : "Press  +  to start a new order";

    public ICommand NewOrderCommand { get; }
    public ICommand CloseTabCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand ImportCommand { get; }
    public ICommand ManageTypesCommand { get; }
    public ICommand HomeCommand { get; }
    public ICommand ShowProgressCommand { get; }
    public ICommand ShowSheetsCommand { get; }
    public ICommand SetLayoutCommand { get; }
    public ICommand OpenCloudOrderCommand { get; }
    public ICommand ShowApprovedCommand { get; }
    public ICommand OpenDocumentCommand { get; }
    public ICommand OpenProgressDetailCommand { get; }
    public ICommand DeleteMyOrderCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand DismissToastCommand { get; }

    public OrderViewModel? SelectedTab
    {
        get => _selected;
        set
        {
            var old = _selected;
            if (!Set(ref _selected, value)) return;
            if (old != null) { old.PropertyChanged -= OnSelectedChanged; old.IsSelectedTab = false; }
            if (value != null) { value.PropertyChanged += OnSelectedChanged; value.IsSelectedTab = true; ThemeService.Apply(value.AccentHex); }
        }
    }

    // The theme follows the selected order's colour live (per-order colour, or the type colour being edited).
    private void OnSelectedChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OrderViewModel.AccentHex) && sender is OrderViewModel o && o == _selected) ThemeService.Apply(o.AccentHex);
    }

    private OrderViewModel MakeOrder(OrderTypeDef t, int number)
    {
        var o = new OrderViewModel(t, Settings, number);
        if (AppSession.IsOnline) o.Cloud = _cloud;
        return o;
    }

    private void NewOrder(OrderTypeDef t, bool showSheets = true)
    {
        // one click = one new sheet (a double click / key repeat within half a second is ignored)
        if (DateTime.UtcNow - _lastNew < TimeSpan.FromMilliseconds(500)) return;
        _lastNew = DateTime.UtcNow;
        if (showSheets) { Section = AppSection.Sheets; ShowApproved = false; }
        if (_marketingLayout)
        {
            var m = MakeOrder(t, 0);
            m.OrderNumber = ""; m.Mode = SheetMode.Marketing;
            m.Coordinator = PickCoordinator(AppSession.UserName);          // Marketing can pick another coordinator from the list
            Tabs.Add(m); SelectedTab = m;
            return;
        }
        // Suggest last submitted number + 1, skipping numbers already used by open tabs and approved orders online.
        int max = Settings.LastOrderNumber;
        foreach (var tab in Tabs) if (int.TryParse(tab.OrderNumber.Trim(), out var n) && n > max) max = n;
        foreach (var a in Approved) if (int.TryParse(a.Row.OrderNumber.Trim(), out var n) && n > max) max = n;
        var order = MakeOrder(t, max + 1);
        order.SetSuggestedNumber((max + 1).ToString());
        Tabs.Add(order); SelectedTab = order;
        if (AppSession.IsOnline && AppSession.CanUseClerk) _ = SuggestNumberAsync(order);       // the server knows every order number
    }

    /// <summary>The coordinator from the list (added to the list when it is a new name).</summary>
    private string PickCoordinator(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var found = Settings.Coordinators.FirstOrDefault(c => c.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (found != null) return found;
        Settings.Coordinators.Add(name.Trim());
        return name.Trim();
    }

    private void CloseTab(OrderViewModel o)
    {
        if (o.SendFailed)
        {
            // v0.6.14 it stays safe on this PC and opens again at the next start
            if (MessageBox.Show($"Order #{o.OrderNumber} is NOT in production yet - other sections cannot see it.\n\nClose it anyway? It stays saved on this PC and opens again the next time PromoSys starts.",
                    "Close order", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK) RemoveTab(o);
            return;
        }
        var r = MessageBox.Show(o.HasQueuedPayments
                ? $"Close order {o.TabTitle}?\n\n{o.QueuedPayments.Count} payment(s) on its PAYS sheet have not been sent to Finance yet - they go with the order when you press Submit. Closing it now loses them."
                : o.IsMarketingSheet && o.CloudStatus is "submitted" or "approved"
                ? $"Close this order? It is saved online - you can open it again from My orders."
                : $"Close order {o.TabTitle}?\nUnsaved changes will be lost.",
            "Close order", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (r != MessageBoxResult.OK) return;
        RemoveTab(o);
    }

    private void RemoveTab(OrderViewModel o)
    {
        if (o == FinanceOrder) { FinanceOrder = null; return; }
        int i = Tabs.IndexOf(o); if (i < 0) return;
        Tabs.Remove(o); o.Detach();
        if (o.CloudId != null) MarkOpen(o.CloudId, false);                 // 1.0.3 Marketing can edit it again without asking
        MemoryTrim.AfterBigWork();          // v0.7 the closed order's pictures are freed right away
        var same = Tabs.Where(t => t.IsMarketingSheet == _marketingLayout).ToList();
        SelectedTab = same.Count == 0 ? null : same[Math.Min(Math.Max(0, i - 1), same.Count - 1)];
        OnPropertyChanged(nameof(HasNoTabs));
    }

    // ---------------------------------------------------------------- open an online order in a tab
    private async Task OpenCloudOrderAsync(CloudOrderItem item)
    {
        if (item.IsArchiveOnly) { await OpenPdfAsync(item); return; }
        Section = AppSection.Sheets; ShowApproved = false;
        if (SelectExisting(item.Id)) return;
        if (!_opening.Add(item.Id)) return;                    // already loading (double click): one tab only
        Mouse.OverrideCursor = Cursors.AppStarting;
        try
        {
            var mode = _marketingLayout ? SheetMode.Marketing : SheetMode.ClerkReview;
            var o = await LoadOrderAsync(item.Id, mode);
            if (o == null || SelectExisting(item.Id)) { o?.Detach(); return; }      // opened meanwhile (another way): keep that one
            Tabs.Add(o); SelectedTab = o;
            // 1.0.3 the Order Clerk may correct and approve it before FIN. OK too (production and printing then wait for Finance)
            if (o.AwaitingFinance) o.ShowStatus("Finance has not checked this order yet. You can edit and approve it; printing waits for FIN. OK.", 10);
            if (mode == SheetMode.ClerkReview && o.CloudStatus == "submitted" && o.CloudId != null) MarkOpen(o.CloudId, true);   // 1.0.3 "Ask for edit"
            _ = MarkReadAsync(item.Id);
        }
        catch (CloudException ex) { MessageBox.Show(Application.Current.MainWindow, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { _opening.Remove(item.Id); Mouse.OverrideCursor = null; }
    }

    /// <summary>Loads an order from online (sheet, price / advance sheet and pictures at the same time) into a sheet in the
    /// given mode. Old orders whose sheet is on the company server archive are loaded from there.</summary>
    private async Task<OrderViewModel?> LoadOrderAsync(string id, SheetMode mode)
    {
        var api = PromoApi.Instance;
        var rowTask = api.OrderAsync(id);
        var finTask = AppSession.CanUseClerk || AppSession.CanUseMarketing || CanSeeFinance || CanSeeApprovals ? SafeFinanceAsync(id) : Task.FromResult<OrderFinance?>(null);
        var row = await rowTask ?? throw new CloudException("The order was not found (it may have been deleted).");
        var sheetJson = row.SheetArchived ? await OrderArchive.LoadSheetAsync(row.Id) ?? throw new CloudException(
            "This old order's sheet is kept on the company server, which cannot be reached right now.") : row.Sheet;
        var dto = SheetDto.FromJson(sheetJson) ?? new SheetDto();
        var type = ResolveType(row.OrderTypeId, row.OrderTypeName, row.Layout, dto);
        var fin = await finTask;
        var adv = AdvanceDto.FromJson(fin?.Advance);
        var images = await AssetStore.LoadAsync(dto.ImageHashes().Concat(adv.Items.Where(i => i.Image != null).Select(i => i.Image!)));

        var o = MakeOrder(type, 0);
        o.Mode = mode;
        o.CloudId = row.Id;
        o.ApplySheet(dto, images, includeHeader: false);
        o.TitleOverride = dto.SheetTitle;                               // v0.7.3 the title the order was sent with
        o.ClerkChanges = row.ClerkChanges;                              // v0.7.3 what the Order Clerk changed (Marketing orders)
        o.ApplyAdvance(adv, fin?.Price ?? "", images);
        o.ApplyPricing(PricingDto.FromJson(fin?.Pricing), fin);
        o.OrderCreatedAt = row.CreatedAt;
        if (fin != null) o.SetPayments(await SafePaymentsAsync(id));

        // header fields come from the order record (Marketing fills them in, the Order Clerk adds the order number)
        o.OrderNumber = row.OrderNumber; o.OrderName = row.OrderName; o.Customer = row.Customer; o.CustomerNumber = row.CustomerNumber;
        var coord = row.Coordinator.Length > 0 ? row.Coordinator : row.CreatedByName;
        if (coord.Length > 0) o.Coordinator = PickCoordinator(coord);
        if (row.DeliveryDate is { } dd) o.DeliveryDate = dd;
        // v0.7.3 a Marketing order the Order Clerk reviews: remember it as Marketing sent it (to list her changes when she approves)
        if (mode == SheetMode.ClerkReview && row.Status == "submitted" && row.Origin == "marketing")
        {
            var baseline = SheetDto.FromJson(sheetJson) ?? new SheetDto();
            baseline.OrderName = row.OrderName; baseline.Customer = row.Customer; baseline.CustomerNumber = row.CustomerNumber;
            baseline.Coordinator = row.Coordinator.Length > 0 ? row.Coordinator : row.CreatedByName;
            baseline.DeliveryDate = row.DeliveryDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? baseline.DeliveryDate;
            o.ReviewBaseline = baseline;
        }
        if (mode == SheetMode.ClerkReview && row.Status == "submitted" && o.OrderNumber.Trim().Length == 0)
            await SuggestNumberAsync(o);
        o.CloudStatus = row.Status; o.DeclineReason = row.DeclineReason;
        o.FinanceStatus = row.FinanceStatus; o.FinanceOk = row.FinanceOk; o.FinanceHold = row.FinanceHold;
        o.CloudUpdatedAt = row.UpdatedAt; o.OrderDate = row.ApprovedAt;
        bool editable = mode switch
        {
            SheetMode.Marketing => row.Status is "draft" or "declined",
            SheetMode.ClerkReview => row.Status == "submitted",
            _ => false
        };
        o.CloudCreatedBy = row.CreatedBy;                       // v0.6.13 only the Admin, Order Clerk and the Marketing person who sent it edit
        o.ApprovalState = row.ApprovalState;                    // 1.0.3 approval mode
        if (mode == SheetMode.Marketing && row.Status == "submitted" && row.IsOpenElsewhere && row.OpenedBy != AppSession.User?.Id)
            o.OpenedByOther = row.OpenedByName.Length > 0 ? row.OpenedByName : "The Order Clerk";
        o.SetEditable(editable && o.CanEditSheet);
        if (row.Status == "declined" && mode == SheetMode.Marketing) o.ShowStatus("Declined: " + row.DeclineReason, 15);
        return o;
    }

    /// <summary>v0.6 "Additional quantity": a new sheet with the same details as an old order (pictures, materials, styles)
    /// but every size quantity cleared. It is processed as a new order with a new order number.</summary>
    public async Task AdditionalQuantityAsync(string orderId)
    {
        if (!CanSeeSheets) return;
        Mouse.OverrideCursor = Cursors.AppStarting;
        try
        {
            var row = await PromoApi.Instance.OrderAsync(orderId) ?? throw new CloudException("The order was not found (it may have been deleted).");
            var sheetJson = row.SheetArchived ? await OrderArchive.LoadSheetAsync(row.Id) ?? throw new CloudException(
                "This old order's sheet is kept on the company server, which cannot be reached right now.") : row.Sheet;
            var dto = SheetDto.FromJson(sheetJson) ?? new SheetDto();
            var type = ResolveType(row.OrderTypeId, row.OrderTypeName, row.Layout, dto);
            ClearQuantities(dto);
            var images = await AssetStore.LoadAsync(dto.ImageHashes());

            Section = AppSection.Sheets; ShowApproved = false;
            var o = MakeOrder(type, 0);
            if (_marketingLayout) { o.Mode = SheetMode.Marketing; o.OrderNumber = ""; }
            o.ApplySheet(dto, images, includeHeader: false);
            o.OrderName = row.OrderName; o.Customer = row.Customer; o.CustomerNumber = row.CustomerNumber;
            var coord = _marketingLayout ? AppSession.UserName : (row.Coordinator.Length > 0 ? row.Coordinator : row.CreatedByName);
            if (coord.Length > 0) o.Coordinator = PickCoordinator(coord);
            var tag = AdditionalNote(row.OrderNumber);
            if (!o.Notes.Contains(tag)) o.Notes = o.Notes.Trim().Length == 0 ? tag : tag + "\n" + o.Notes;
            o.SetEditable(true);
            Tabs.Add(o); SelectedTab = o;
            if (!_marketingLayout && AppSession.IsOnline && AppSession.CanUseClerk) await SuggestNumberAsync(o);
            o.ShowStatus($"Additional quantity for #{row.OrderNumber}: same details, enter the new size quantities and the delivery date.", 12);
        }
        catch (CloudException ex) { MessageBox.Show(Application.Current.MainWindow, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { Mouse.OverrideCursor = null; }
    }

    internal static string AdditionalNote(string number) => $"Additional quantity for #{number}";

    /// <summary>v0.6.1 Duplicate: a copy of an open sheet (any state) with the same details and pictures, the size
    /// quantities empty, no order number - it becomes a separate order.</summary>
    public void Duplicate(OrderViewModel src)
    {
        var images = new Dictionary<string, System.Windows.Media.ImageSource>();
        var dto = src.CaptureSheet(img => { var k = "dup" + images.Count; images[k] = img; return k; });
        ClearQuantities(dto);
        Section = AppSection.Sheets; ShowApproved = false;
        var o = MakeOrder(src.Type, 0);
        if (src.IsMarketingSheet || _marketingLayout) { o.Mode = SheetMode.Marketing; o.OrderNumber = ""; }
        o.ApplySheet(dto, images, includeHeader: false);
        o.OrderName = src.OrderName; o.Customer = src.Customer; o.CustomerNumber = src.CustomerNumber;
        if (src.Coordinator.Length > 0) o.Coordinator = PickCoordinator(src.Coordinator);
        o.SetEditable(true);
        Tabs.Add(o); SelectedTab = o;
        if (!o.IsMarketingSheet && AppSession.IsOnline && AppSession.CanUseClerk) _ = SuggestNumberAsync(o);
        o.ShowStatus("Duplicate: same details and pictures - enter the sizes (change the colour or logo if needed).", 10);
    }

    /// <summary>Clears every size and flag quantity (the sizes stay ticked), and the header order number.</summary>
    internal static void ClearQuantities(SheetDto dto)
    {
        dto.OrderNumber = ""; dto.DeliveryDate = null;
        foreach (var list in dto.Sizes.Values) foreach (var s in list) s.Quantity = null;
        foreach (var f in dto.FlagSizes) f.Quantity = null;
    }

    private static async Task<List<PaymentRow>> SafePaymentsAsync(string id)
    {
        try { return await PromoApi.Instance.PaymentsAsync(id); } catch (CloudException) { return new(); }
    }

    /// <summary>v0.4: the next order number in the format of the last one (server), never one already used; the Order Clerk confirms it.</summary>
    internal async Task SuggestNumberAsync(OrderViewModel o)
    {
        string next = "";
        var api = PromoApi.Instance;
        try { next = await api.NextOrderNumberAsync(); } catch (CloudException) { }
        if (next.Length == 0)
        {
            int max = Settings.LastOrderNumber;
            foreach (var a in Approved) if (int.TryParse(a.Row.OrderNumber.Trim(), out var n) && n > max) max = n;
            try { max = Math.Max(max, await api.SuggestNumberAsync() - 1); } catch (CloudException) { }
            next = (max + 1).ToString();
        }
        // v0.7.3 however many sheets are open: the latest number no open sheet uses (never one below a number already taken here)
        next = LatestFree(next, Tabs.Where(t => t != o).Select(t => t.OrderNumber));
        o.SetSuggestedNumber(next);
    }

    /// <summary>
    /// v0.7.3 the order type of an online order: this PC's type with the same id; else the type as the order was sent (its name,
    /// sheet title, colour and icon are in the sheet) - added to this PC's list, so a type the Order Clerk made on her PC shows
    /// the same everywhere; else a type with the same layout.
    /// </summary>
    internal OrderTypeDef ResolveType(string id, string rowName, string layout, SheetDto dto)
    {
        var local = Settings.OrderTypes.FirstOrDefault(t => t.Id == id);
        if (local != null)
        {
            // 1.0.1 the order shows as it was made: the sheet's own colour and icon win over an older copy on this PC
            bool changed = false;
            if (CentralSync.IsHex(dto.TypeAccent) && !string.Equals(local.AccentHex, dto.TypeAccent, StringComparison.OrdinalIgnoreCase)) { local.AccentHex = dto.TypeAccent!; changed = true; }
            if (dto.TypeIcon is { Length: > 0 } ic && ic != local.IconKey && Models.OrderIcons.Keys.Contains(ic)) { local.IconKey = ic; changed = true; }
            if (changed) Settings.Save();
            return local;
        }
        var name = dto.TypeName.Trim().Length > 0 ? dto.TypeName.Trim() : rowName.Trim();
        if (id.Trim().Length > 0 && name.Length > 0 && Enum.TryParse<Models.SheetLayout>(layout.Length > 0 ? layout : dto.Layout, true, out var lay))
        {
            var title = dto.SheetTitle?.Trim() is { Length: > 0 } st ? st : name.ToUpperInvariant() + " SPECIFICATION SHEET";
            var t = new OrderTypeDef(id.Trim(), name, title, dto.TypeAccent ?? "#FFC914", lay, dto.TypeIcon ?? "tshirt");
            Settings.OrderTypes.Add(t);
            Settings.Save();
            return t;
        }
        return Settings.OrderTypes.FirstOrDefault(t => t.Layout.ToString() == layout) ?? Settings.OrderTypes.First();
    }

    /// <summary>v0.7.3 the suggestion moved past every number the open sheets already hold ("1338" with sheets 1338 and 1340 → "1341").</summary>
    internal static string LatestFree(string next, IEnumerable<string> taken)
    {
        static (string pre, long n, int width, string post)? Parse(string v)
        {
            var m = System.Text.RegularExpressions.Regex.Match(v.Trim(), @"^(.*?)(\d+)(\D*)$");
            return m.Success && long.TryParse(m.Groups[2].Value, out var n) ? (m.Groups[1].Value, n, m.Groups[2].Value.Length, m.Groups[3].Value) : null;
        }
        var used = taken.Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
        if (Parse(next) is { } p)
        {
            long top = used.Select(Parse).Where(x => x is { } q && q.pre.Equals(p.pre, StringComparison.OrdinalIgnoreCase)).Select(x => x!.Value.n).DefaultIfEmpty(0).Max();
            if (top >= p.n) next = p.pre + (top + 1).ToString().PadLeft(p.width, '0') + p.post;
        }
        while (used.Any(t => t.Equals(next, StringComparison.OrdinalIgnoreCase))) next = Increment(next);
        return next;
    }

    /// <summary>"PT-1090" → "PT-1091", "0099" → "0100".</summary>
    internal static string Increment(string number)
    {
        var m = System.Text.RegularExpressions.Regex.Match(number, @"^(.*?)(\d+)(\D*)$");
        if (!m.Success) return number + "-2";
        var digits = m.Groups[2].Value;
        var n = (long.Parse(digits) + 1).ToString().PadLeft(digits.Length, '0');
        return m.Groups[1].Value + n + m.Groups[3].Value;
    }

    private static async Task<OrderFinance?> SafeFinanceAsync(string id)
    {
        try { return await PromoApi.Instance.FinanceAsync(id); } catch (CloudException) { return null; }
    }

    /// <summary>Selects the tab of an order that is already open (in its layout). True when found.</summary>
    private bool SelectExisting(string id)
    {
        var existing = Tabs.FirstOrDefault(t => t.CloudId == id);
        if (existing == null) return false;
        if (existing.IsMarketingSheet != _marketingLayout) IsMarketingLayout = existing.IsMarketingSheet;
        SelectedTab = existing;
        return true;
    }

    private async Task OpenPdfAsync(CloudOrderItem i)
    {
        if (PrintApproval.PdfWaits(i.Row)) { MessageBox.Show(Application.Current.MainWindow, PrintApproval.PdfWaitsText, AppInfo.ProductName); return; }
        try
        {
            if (i.IsArchiveOnly)
            {
                if (string.IsNullOrEmpty(i.Row.PdfPath)) { MessageBox.Show(Application.Current.MainWindow, "This old order has no PDF.", AppInfo.ProductName); return; }
                await CloudActions.OpenStoredFileAsync("documents", i.Row.PdfPath, i.PdfName ?? $"Order_{i.Row.OrderNumber}.pdf");
                return;
            }
            var docs = await PromoApi.Instance.DocumentsAsync(i.Id);
            var d = docs.FirstOrDefault();
            var path = d?.StoragePath ?? i.Row.PdfPath;
            if (string.IsNullOrEmpty(path)) { MessageBox.Show(Application.Current.MainWindow, "This order has no PDF yet.", AppInfo.ProductName); return; }
            await CloudActions.OpenStoredFileAsync("documents", path, d?.FileName ?? $"Order_{i.Row.OrderNumber}.pdf");
        }
        catch (Exception ex) { MessageBox.Show(Application.Current.MainWindow, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async Task DeleteMineAsync(CloudOrderItem i)
    {
        if (MessageBox.Show(Application.Current.MainWindow, "Delete this order? It has not been approved and is removed for everyone.",
                AppInfo.ProductName, MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        try
        {
            await PromoApi.Instance.DeleteMyOrderAsync(i.Id);
            var tab = Tabs.FirstOrDefault(t => t.CloudId == i.Id);
            if (tab != null) RemoveTab(tab);
            await RefreshAsync();
        }
        catch (CloudException ex) { MessageBox.Show(Application.Current.MainWindow, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void OpenDetail(OrderRow row)
    {
        if (!Guid.TryParse(row.Id, out _)) return;            // old imported order: PDF only
        var vm = new OrderDetailViewModel(row);
        vm.Changed += async (_, _) => await RefreshAsync(quiet: true);
        OrderDetailWindow.Open(vm);
    }

    // ---------------------------------------------------------------- sync (every 10 s)
    public async Task RefreshAsync() => await RefreshAsync(quiet: false);

    private bool _serverCheckRunning, _outboxRunning;

    private async Task RefreshAsync(bool quiet)
    {
        if (!AppSession.IsOnline || AppSession.User is not { } me) return;
        if (_syncing) { _again = true; return; }          // an action happened during a refresh: refresh once more afterwards
        _syncing = true; _again = false;
        if (_approvalLoaded == DateTime.MinValue || DateTime.Now - _approvalLoaded > TimeSpan.FromSeconds(60))
        { _approvalLoaded = DateTime.Now; EnsureApprovalHooks(); _ = PrintApproval.LoadAsync(); _ = OrderApproval.LoadAsync(); }            // v0.7.3 approval before printing (every PC within a minute)
        _lastSync = DateTime.UtcNow;
        try
        {
            var api = PromoApi.Instance;
            if (OfflineQueue.Count > 0) await OfflineQueue.FlushAsync();          // 1.0 what was done while offline
            // 1.0.1 the orders list is asked for at once and arrives while the smaller checks below run (they used to wait in a row)
            bool wantsApproved = CanSeeProgress || AppSession.CanUseClerk || CanSeeApproved;
            bool full = _approvedStamp == null || DateTimeOffset.UtcNow - _lastFull > TimeSpan.FromMinutes(5);
            var approvedTask = wantsApproved ? StartupTrace.Time("orders in production (server)", api.ApprovedAsync(changedSince: full ? null : _approvedStamp)) : null;
            approvedTask?.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);       // never an unobserved error
            var customersTask = StartupTrace.Time("customers (server)", CustomerStore.LoadAsync());
            customersTask.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            if (++_tick % 6 == 0)
            {
                await CheckAccountAsync(me);
                try { if (await CentralSync.PullAsync() is { } note) SyncNote(note); }
                catch (CloudException) { /* central settings not available: keep this PC's settings */ }
            }
            if (_tick % 30 == 0) await LoadCatalogAsync();
            if (_tick % 6 == 3 && _openForReview.Count > 0) KeepOpenMarks();                              // 1.0.3 "Ask for edit"
            if (CanSeeApprovals && (_tick % 3 == 2 || _section == AppSection.Approvals)) await LoadApprovalsAsync();   // 1.0.3
            if (_tick % 60 == 0) { try { await api.TouchPresenceAsync(); } catch (CloudException) { } }      // 1.0 last used (Admin)
            if (_tick % 6 == 1) await LoadCompanySettingsAsync();
            // v0.4: registered customers (every 10 minutes) and Payment Management (open section / Finance's count)
            await customersTask;
            if (CanSeePayments && (_tick % 3 == 1) && (Payments.IsVisible || Payments.CanVerify)) await Payments.LoadAsync();
            if (approvedTask != null)
            {
                // full list at the start and every 5 minutes, otherwise only the orders changed since the last refresh
                var changed = await approvedTask;
                if (full) { _approvedCache.Clear(); _lastFull = DateTimeOffset.UtcNow; }
                foreach (var r in changed) _approvedCache[r.Id] = r;
                if (changed.Count > 0) _approvedStamp = changed.Max(r => r.UpdatedAt);
                else _approvedStamp ??= DateTimeOffset.UtcNow.AddMinutes(-1);
                var approved = _approvedCache.Values.OrderByDescending(r => r.ApprovedAt).ToList();
                // v0.6.10 "Finance first": orders waiting for FIN. OK are not in Active orders / Order Progress yet
                // v0.6.10 cloud copies: old ones out (90 days) and the preview pictures of recent orders in - once a day
                if (_tick == 4 || _tick % 8640 == 4)
                    _ = Task.Run(async () => { await CloudMirror.CleanUpAsync(); await CloudMirror.BackfillPreviewsAsync(approved); });
                Progress.Update(approved.Where(r => !r.FinanceHold).ToList());
                ScreenCache.Save(me.Id, "approved", approved);                       // 1.0 shown first at the next start
                ShowingCached = false;
                Replace(WaitingFinance, approved.Where(r => r.FinanceHold).OrderBy(r => r.ApprovedAt).Select(r => new CloudOrderItem(r)));
                OnPropertyChanged(nameof(HasWaitingFinance)); OnPropertyChanged(nameof(WaitingFinanceCount)); OnPropertyChanged(nameof(SideCount));
                UpdateApprovals(approved);                                       // v0.7.3 the approver's lists
                // open sheets: FIN. OK given (or Finance asked for a correction) meanwhile
                foreach (var t in Tabs.Where(t => t.CloudId != null && t.CloudStatus == "approved"))
                    if (_approvedCache.TryGetValue(t.CloudId!, out var ar) && (ar.FinanceHold != t.FinanceHold || ar.FinanceStatus != t.FinanceStatus))
                    {
                        t.FinanceHold = ar.FinanceHold;
                        if (!t.ShowFinanceTools) t.FinanceStatus = ar.FinanceStatus;
                        if (!ar.FinanceHold && (ar.FinanceOk || ar.PrintApprovedAt != null)) t.ShowStatus("✔  Approved - the order is in production. You can print it now.", 10);
                    }
                Replace(Approved, approved.Select(r => new CloudOrderItem(r)));
                if (_recordsMode == "approved") FilterApproved();
            }
            if (AppSession.CanUseClerk)
            {
                Replace(Incoming, (await api.IncomingAsync()).Select(r => new CloudOrderItem(r)));
                NotifyNew(ref _seenIncoming, Incoming, "New order to process", AppSection.Sheets, StatusBrushes.Green);
                Replace(IncomingAtFinance, (await api.AtFinanceAsync()).Select(r => new CloudOrderItem(r)));
                OnPropertyChanged(nameof(HasIncomingAtFinance)); OnPropertyChanged(nameof(AtFinanceCount));
            }
            if (CanSeeFinance && (_section == AppSection.Finance || _tick % 3 == 0 || FinanceQueue.Count == 0))
            {
                Replace(FinanceQueue, SortFinance((await api.FinanceQueueAsync()).Select(r => new CloudOrderItem(r))));
                NotifyNew(ref _seenFinance, FinanceQueue, "Order to check - payment", AppSection.Finance, StatusBrushes.Amber);
                if (_section == AppSection.Finance && (_tick % 3 == 0 || FinanceChecked.Count == 0))
                {
                    Replace(FinanceChecked, (await api.FinanceCheckedAsync()).Select(r => new CloudOrderItem(r)));
                    OnPropertyChanged(nameof(FinanceCheckedCount));
                }
                if (FinanceOrder is { } fo && FinanceQueue.All(q => q.Id != fo.CloudId) && fo.ShowFinanceTools)
                    fo.FinanceStatus = "";                               // checked / changed elsewhere meanwhile: no buttons
            }
            // the company server: answering? (wakes it with Wake-on-LAN when not)
            // 1.0.1 in the background: a slow or switched-off company server never holds up the orders (it used to, for minutes)
            if (FileStore.UseServer && (_tick % 6 == 1 || FileStore.ServerOnline == false && _tick % 3 == 0) && !_serverCheckRunning)
            {
                _serverCheckRunning = true;
                var before = FileStore.ServerOnline;
                _ = StartupTrace.Time("company server check", FileStore.CheckServerAsync()).ContinueWith(_ => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    _serverCheckRunning = false;
                    if (before == true && FileStore.ServerOnline == false)
                        Toast("Company server", "The company server is not answering - files wait on this PC and are sent when it is back. Trying to switch it on…", StatusBrushes.Amber);
                }), TaskScheduler.Default);
            }
            // files that waited on this PC for the company server
            if (_tick % 3 == 0 && FileStore.OutboxCount > 0 && FileStore.ServerOnline != false && !_outboxRunning)
            {
                _outboxRunning = true;
                _ = FileStore.FlushOutboxAsync().ContinueWith(t => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    _outboxRunning = false;
                    if (t.Status == TaskStatus.RanToCompletion && t.Result == 0) Toast("Company server", "All waiting files were sent to the company server.", StatusBrushes.Green);
                }), TaskScheduler.Default);
            }
            // v0.6.10 personal notifications for everyone else (Order Clerk: FIN. OK / Finance notes; Printing + Design: new
            // sublimation orders): shown once, then marked read. Old ones (from before this version) are only marked read.
            // 1.0.3 with an order open for review, every sync (so "Ask for edit" reaches the Order Clerk within seconds)
            if (!AppSession.CanUseMarketing && (_tick % 2 == 0 || _openForReview.Count > 0)) await PersonalNotificationsAsync(me);
            if (AppSession.CanUseMarketing)
            {
                var unread = await api.UnreadAsync(me.Id);
                var unreadOrders = unread.Select(e => e.OrderId).ToHashSet();
                var mineRows = await api.MineAsync(me.Id);
                Replace(Mine, mineRows.Select(r => new CloudOrderItem(r) { HasUnread = unreadOrders.Contains(r.Id) }));
                UpdateOpenedBy(mineRows);                                          // 1.0.3 "Ask for edit"
                // v0.4: Draft Orders / Submitted Orders with their Finance, Order Clerk and payment state
                if (_tick % 3 == 1 && Mine.Any(m => m.Row.Status != "draft"))
                {
                    try { foreach (var f in await api.PaySummariesAsync(Mine.Where(m => m.Row.Status != "draft").Take(150).Select(m => m.Id))) _paySums[f.OrderId] = f; }
                    catch (CloudException) { }
                }
                foreach (var m in Mine) if (_paySums.TryGetValue(m.Id, out var ps)) m.Pay = ps;
                Replace(MineDrafts, Mine.Where(m => m.Row.Status == "draft").Select(m => m));
                Replace(MineSubmitted, Mine.Where(m => m.Row.Status != "draft").Select(m => m));
                UpdateDeclineNotices();                                            // v0.6.1
                OnPropertyChanged(nameof(DraftCount)); OnPropertyChanged(nameof(SubmittedCount)); OnPropertyChanged(nameof(MyDeclinedCount));
                // v0.6.15 a message pops up once (remembered on this PC across restarts) and only while it is recent
                foreach (var e in unread.Where(e => _toasted.Add(e.Id) && NoticeStore.FirstTime(e.Id) && e.CreatedAt > DateTimeOffset.UtcNow.AddDays(-2)))
                {
                    if (e.Kind is "edit_allowed" or "edit_refused") EditAnswered(e);  // 1.0.3 the answer to "Ask for edit"
                    var row = Mine.FirstOrDefault(m => m.Id == e.OrderId);
                    if (row == null && e.Kind is not ("approved" or "declined" or "completed" or "payment_ok" or "payment_rejected" or "full_paid"))
                    {
                        // v0.6.15 a message about someone else's order (e.g. a new sublimation order): its own words, not "Your order"
                        var (t2, a2, sec2) = e.Kind switch
                        {
                            "new_sublimation" => ("New sublimation order", StatusBrushes.Purple, AppSection.Progress),
                            "finance_released" => ("FIN. OK - ready to print", StatusBrushes.Green, AppSection.Sheets),
                            "finance_note" => ("Finance - please correct the order", StatusBrushes.Red, AppSection.Sheets),
                            _ => (e.KindText, StatusBrushes.Blue, AppSection.Progress)
                        };
                        var other = NoticeFor(t2, await NoticeRowAsync(e.OrderId), a2, e.Message);
                        OrderToast(other, sec2, e.Message);
                        DesktopNotify?.Invoke(other, sec2);
                        continue;
                    }
                    var title = e.Kind switch
                    {
                        "approved" => "Order approved",
                        "declined" when e.Message.StartsWith("Finance:") => "Payment rejected by Finance - please correct",
                        "declined" => "Order declined - please correct",
                        "completed" => "Order completed",
                        "payment_ok" => "Payment verified by Finance",
                        "payment_rejected" => "Payment rejected by Finance - please check",
                        "full_paid" => "FULL PAYMENT COMPLETED",
                        "edit_allowed" => "You can edit the order now",
                        "edit_refused" => "The Order Clerk is still working on it",
                        _ => e.KindText
                    };
                    var name = row != null ? $"{row.TypeName} order" + (row.OrderNumberText.Length > 0 ? " " + row.OrderNumberText : "") : "Your order";
                    var accent = e.Kind is "declined" or "payment_rejected" or "edit_refused" ? StatusBrushes.Red : StatusBrushes.Green;
                    var notice = NoticeFor(title, row?.Row, accent, name);
                    OrderToast(notice, AppSection.Sheets, $"{name}: {e.Message}");
                    DesktopNotify?.Invoke(notice, AppSection.Sheets);
                }
                // refresh the open Marketing tabs (status / reason) without touching what is being edited
                foreach (var t in Tabs.Where(t => t.IsMarketingSheet && t.CloudId != null))
                {
                    var r = Mine.FirstOrDefault(m => m.Id == t.CloudId)?.Row;
                    if (r == null || r.Status == t.CloudStatus) continue;
                    t.CloudStatus = r.Status; t.DeclineReason = r.DeclineReason; t.CloudUpdatedAt = r.UpdatedAt;
                    if (r.OrderNumber.Length > 0) t.OrderNumber = r.OrderNumber;      // the number the Order Clerk gave
                    if (r.Status == "declined") t.SetEditable(true);
                }
            }
            if (_showApproved && _recordsMode == "declined" && _tick % 3 == 0) await LoadDeclinedAsync();
            if (_tick % 3 == 1) _ = Tasks.LoadAsync(quiet: true);                  // v0.6: new tasks for my section
            if (_section == AppSection.Home) _ = RefreshQuoteAsync();             // v0.6.1: new line each part of the day
            foreach (var n in new[] { nameof(IncomingCount), nameof(SideCount), nameof(ApprovedCount), nameof(MineUnread), nameof(HasIncoming), nameof(HasMine),
                         nameof(FinanceCount), nameof(HasFinanceQueue) })
                OnPropertyChanged(n);
            var waiting = FileStore.OutboxCount;
            SyncText = "Synced " + DateTime.Now.ToString("HH:mm")
                       + (FileStore.ServerOnline == true ? " · Server ✓" : FileStore.ServerOnline == false ? " · Server offline" : "")
                       + (waiting > 0 ? $" · {waiting} file(s) waiting for the server" : "");
            UpdateConnection(true);
        }
        catch (CloudException ex)
        {
            SyncText = ex.IsOffline ? "Offline - retrying…" : "Sync problem";
            UpdateConnection(!ex.IsOffline);
            if (!quiet && !ex.IsOffline) Toast("Sync problem", ex.Message, StatusBrushes.Amber);
            if (ex.Status == System.Net.HttpStatusCode.Unauthorized) SessionEnded?.Invoke(this, ex.Message);
        }
        catch (Exception ex) { SyncText = "Sync problem"; if (!quiet) Toast("Sync problem", ex.Message, StatusBrushes.Amber); }
        finally
        {
            _syncing = false;
            if (_again) { _again = false; _ = RefreshAsync(quiet: true); }
        }
    }

    private bool _showingCached;
    /// <summary>1.0 the lists show the copy kept on this PC while the fresh ones load.</summary>
    public bool ShowingCached { get => _showingCached; private set => Set(ref _showingCached, value); }

    /// <summary>Raised when the server ends the session (account switched off / signed out): the window goes back to sign-in.</summary>
    public event EventHandler<string>? SessionEnded;

    /// <summary>First sync after sign-in: workflows, the Admin's central settings (storage, options), then the order lists.
    /// The daily backup to the company server runs in the background.</summary>
    private async Task StartOnlineAsync()
    {
        LoadNotices();
        StartupTrace.Mark("notifications loaded");
        // 1.0 the last screens first (from this PC), then the fresh data from the server
        if (AppSession.User is { } u0 && (CanSeeProgress || AppSession.CanUseClerk) && ScreenCache.Load<List<OrderRow>>(u0.Id, "approved", TimeSpan.FromDays(3)) is { Count: > 0 } cached)
        {
            ShowingCached = true;
            Progress.Update(cached.Where(r => !r.FinanceHold).ToList());
            StartupTrace.Mark("last orders shown (from this PC)");
        }
        _ = Task.Run(async () => { try { await PromoApi.Instance.TouchPresenceAsync(); } catch { } });        // 1.0 last used (Admin)
        // 1.0.1 the workflow catalogue and the company settings load together (they do not depend on each other)
        var catalog = StartupTrace.Time("workflows and sections (server)", LoadCatalogAsync());
        var central = StartupTrace.Time("company settings (server)", CentralSync.PullAsync());
        try { await catalog; } catch (CloudException) { }
        try { if (await central is { } note) SyncNote(note); } catch (CloudException) { }
        await StartupTrace.Time("first refresh (server)", RefreshAsync());
        StartupTrace.Ready();
        await ReopenUnsentAsync();
        _ = Task.Run(async () =>
        {
            await OrderArchive.DailyBackupAsync();
            await OrderArchive.RefreshAsync();
        });
    }

    private void SyncNote(string note) => Toast("Admin update", note, StatusBrushes.Green);
    private void OnQueued(string message) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => ShowToastOnly(new ToastItem("Offline", message, StatusBrushes.Blue))));
    private void OnUndone(string message) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => ShowToastOnly(new ToastItem("Not saved", message, StatusBrushes.Red))));

    /// <summary>
    /// v0.6.14 orders the Order Clerk submitted on this PC that never reached production (the send failed, the tab or
    /// PromoSys was closed): opened again with the red "NOT in production yet" banner and "Send into production".
    /// </summary>
    internal async Task ReopenUnsentAsync()
    {
        if (!AppSession.CanUseClerk) return;
        foreach (var e in UnsentStore.All())
        {
            if (Tabs.Any(t => t.UnsentKey == e.Key)) continue;
            try
            {
                // already online (sent from another PC, or the answer was lost): nothing to do
                if (e.OrderNumber.Trim().Length > 0 && await PromoApi.Instance.OrderNumberOwnerAsync(e.OrderNumber.Trim(), null) is { } owner
                    && owner.OrderName.Trim().Equals(e.OrderName.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    try { System.IO.File.Delete(System.IO.Path.Combine(UnsentStore.Dir, e.Key + ".json")); } catch { }
                    continue;
                }
                var dto = SheetDto.FromJson(e.Sheet) ?? new SheetDto();
                var images = await AssetStore.LoadAsync(dto.ImageHashes());
                var type = Settings.OrderTypes.FirstOrDefault(t => t.Id == e.OrderTypeId) ?? Settings.OrderTypes.First();
                var o = MakeOrder(type, 0);
                o.ApplySheet(dto, images, includeHeader: true);
                o.OrderNumber = e.OrderNumber; o.OrderName = e.OrderName; o.Customer = e.Customer; o.CustomerNumber = e.CustomerNumber;
                if (e.Coordinator.Length > 0) o.Coordinator = PickCoordinator(e.Coordinator);
                o.LastPdfPath = e.Pdf != null && System.IO.File.Exists(e.Pdf) ? e.Pdf : null;
                o.UnsentKey = e.Key;
                o.SetEditable(false);
                o.SendFailedText = $"Order #{e.OrderNumber} was submitted on {e.SavedAt.ToLocalTime():dd MMM HH:mm} but did NOT reach production - other sections cannot see it. Last problem: {e.Error}";
                o.SendFailed = true;
                Tabs.Add(o);
                Toast("Order not in production", $"#{e.OrderNumber} {e.OrderName} was saved on this PC but not sent - open Order sheets and press Send into production.", StatusBrushes.Red);
            }
            catch (Exception ex) { AppLog.Write($"Unsent order #{e.OrderNumber} could not be opened again", ex); }
        }
    }

    private static async Task LoadCatalogAsync()
    {
        var api = PromoApi.Instance;
        var stages = api.StagesAsync();
        var workflows = api.WorkflowsAsync();
        try { Workflow.LoadCatalog(await stages, await workflows); }
        catch (CloudException) { /* database not upgraded yet: all stages, as in v0.1 */ }
    }

    private async Task LoadDeclinedAsync()
    {
        if (!CanSeeDeclined || !AppSession.IsOnline) return;
        try
        {
            _declined = (await PromoApi.Instance.DeclinedAsync()).Select(r => new CloudOrderItem(r)).ToList();
            if (_recordsMode == "declined") FilterApproved();
        }
        catch (CloudException ex) { Toast("Declined orders", ex.Message, StatusBrushes.Amber); }
    }

    private void ScheduleHistorySearch(bool immediate = false)
    {
        _searchTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _searchTimer.Stop();
        _searchTimer.Tick -= OnSearchTick;
        _searchTimer.Tick += OnSearchTick;
        if (immediate) OnSearchTick(null, EventArgs.Empty); else _searchTimer.Start();
    }

    private async void OnSearchTick(object? sender, EventArgs e)
    {
        _searchTimer?.Stop();
        var q = _approvedSearch.Trim();
        var local = OrderArchive.Available ? Task.Run(() => OrderArchive.SearchAsync(q)) : Task.FromResult(new List<ArchiveEntry>());
        List<OrderRow> online = new();
        if (AppSession.IsOnline && CanSeeHistory)
        {
            try { online = q.Length == 0 ? await PromoApi.Instance.ApprovedAsync(limit: 200) : await PromoApi.Instance.SearchOrdersAsync(q); }
            catch (CloudException ex) { Toast("Order history", ex.Message, StatusBrushes.Amber); }
        }
        var archived = await local;
        if (_recordsMode != "history" || q != _approvedSearch.Trim()) return;     // the user typed on: a newer search follows
        var ids = online.Select(r => r.Id).ToHashSet();
        // v0.5: an order is listed once (online copy first; its archive record / imported PDF is not shown again)
        var items = CloudOrderItem.Distinct(online.Select(r => new CloudOrderItem(r))
                .Concat(archived.Where(a => !ids.Contains(a.Id)).Select(CloudOrderItem.FromArchive)))
            .OrderByDescending(i => i.SortDate).Take(400).ToList();
        Replace(ApprovedView, items);
        OnPropertyChanged(nameof(HasNoRecords));
    }

    private async Task CheckAccountAsync(Profile me)
    {
        var p = await PromoApi.Instance.MyProfileAsync(me.Id);
        if (p == null || !p.Active) { _timer.Stop(); SessionEnded?.Invoke(this, "Your account was switched off by the Admin."); }
    }

    private async Task PersonalNotificationsAsync(Profile me)
    {
        try
        {
            var unread = await PromoApi.Instance.UnreadAsync(me.Id);
            if (unread.Count == 0) return;
            // 1.0.3 "Ask for edit": answered here (a locked card); not marked read with the rest, the answer does that
            var asks = unread.Where(e => e.Kind == "edit_request" && e.CreatedAt > DateTimeOffset.UtcNow.AddMinutes(-10)).ToList();
            unread = unread.Where(e => e.Kind != "edit_request" || e.CreatedAt <= DateTimeOffset.UtcNow.AddMinutes(-10)).ToList();
            foreach (var a in asks) _ = HandleEditRequestAsync(a);
            foreach (var e in unread.Where(e => _toasted.Add(e.Id) && NoticeStore.FirstTime(e.Id) && e.CreatedAt > DateTimeOffset.UtcNow.AddDays(-2)))
            {
                if (e.Kind is "approval_ok" or "declined")                        // 1.0.3 approval mode: the open tab follows
                    foreach (var t in Tabs.Where(t => t.CloudId == e.OrderId)) { if (e.Kind == "approval_ok") t.ApprovalState = "approved"; }
                var (title, accent, section) = e.Kind switch
                {
                    "needs_approval" => ("New order to approve", StatusBrushes.Blue, AppSection.Approvals),
                    "approval_ok" => ("Order approved - you can print it", StatusBrushes.Green, AppSection.Sheets),
                    "new_sublimation" => ("New sublimation order", StatusBrushes.Purple, AppSection.Progress),
                    "finance_released" => ("FIN. OK - ready to print", StatusBrushes.Green, AppSection.Sheets),
                    "finance_note" => ("Finance - please correct the order", StatusBrushes.Red, AppSection.Sheets),
                    "declined" => ("Order declined", StatusBrushes.Red, AppSection.Sheets),
                    "completed" => ("Order completed", StatusBrushes.Green, AppSection.Progress),
                    _ => (e.KindText, StatusBrushes.Blue, AppSection.Progress)
                };
                var notice = NoticeFor(title, await NoticeRowAsync(e.OrderId), accent, e.Message);
                OrderToast(notice, section, e.Message);
                DesktopNotify?.Invoke(notice, section);
            }
            if (unread.Count > 0) await PromoApi.Instance.MarkReadAsync(unread.Select(e => e.Id));
        }
        catch (CloudException) { /* next time */ }
    }

    private async Task MarkReadAsync(string orderId)
    {
        if (AppSession.User is not { } me) return;
        try
        {
            var ids = (await PromoApi.Instance.UnreadAsync(me.Id)).Where(e => e.OrderId == orderId).Select(e => e.Id).ToList();
            if (ids.Count > 0) await PromoApi.Instance.MarkReadAsync(ids);
            foreach (var m in Mine.Where(m => m.Id == orderId)) m.HasUnread = false;
            OnPropertyChanged(nameof(MineUnread));
        }
        catch (CloudException) { }
    }

    private static void Replace(ObservableCollection<CloudOrderItem> target, IEnumerable<CloudOrderItem> items)
    {
        var list = items.ToList();
        // unchanged list (same orders, same versions): keep the items so the selection / scroll position stays
        if (list.Count == target.Count && list.Zip(target).All(p => p.First.Id == p.Second.Id && p.First.Row.UpdatedAt == p.Second.Row.UpdatedAt
                                                                     && p.First.HasUnread == p.Second.HasUnread)) return;
        target.Clear();
        foreach (var i in list) target.Add(i);
    }

    private void FilterApproved()
    {
        if (_recordsMode == "history") return;
        var q = _approvedSearch.Trim();
        var source = _recordsMode == "declined" ? _declined : (IEnumerable<CloudOrderItem>)Approved;
        var list = source.Where(a => q.Length == 0 || a.Row.OrderNumber.Contains(q, StringComparison.OrdinalIgnoreCase)
                                       || a.Row.OrderName.Contains(q, StringComparison.OrdinalIgnoreCase)
                                       || a.Row.Customer.Contains(q, StringComparison.OrdinalIgnoreCase)
                                       || a.Row.CustomerNumber.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        Replace(ApprovedView, list);
        OnPropertyChanged(nameof(HasNoRecords));
    }

    public void Toast(string title, string text, System.Windows.Media.Brush accent) => AddToast(new ToastItem(title, text, accent));

    /// <summary>v0.6.11 an order message: round picture, number, name, customer (the full text stays under the bell); with the sound.</summary>
    public void OrderToast(OrderNotice n, AppSection? section, string bellText)
    {
        var t = new ToastItem(n.Title, bellText, n.Accent) { Order = n, Section = section };
        AddToast(t);
        Notifier.PlaySound();
        if (n.Preview.Length > 0) _ = LoadToastPictureAsync(t, n.Preview);
    }

    private static async Task LoadToastPictureAsync(ToastItem t, string key)
    {
        try { var imgs = await AssetStore.LoadThumbsAsync(new[] { key }, 160); if (imgs.TryGetValue(key, out var img)) t.Preview = img; }
        catch { /* the fox stays */ }
    }

    /// <summary>View on an order message: its section, and the order itself where it opens as a sheet.</summary>
    private async Task ViewToastAsync(ToastItem t)
    {
        Toasts.Remove(t);
        if (t.Section is { } s) Section = s;
        if (t.Order?.OrderId is { Length: > 0 } id && t.Section is AppSection.Sheets or AppSection.Finance) await OpenOrderByIdAsync(id, false);
    }

    private void AddToast(ToastItem t)
    {
        var (title, text, accent) = (t.Title, t.Text, t.Accent);
        Remember(title, text, accent, t.Order?.OrderId, t.Section);         // v0.6: kept under the bell
        if (!Notifier.MayPopUp(title, text)) return;                        // v0.7.4 paused or this kind muted: only under the bell
        ShowToastOnly(t);
    }

    /// <summary>v0.7.4 shows a message for the chosen seconds; the time stops while the mouse is on it (a thin bar shows what is left).</summary>
    internal void ShowToastOnly(ToastItem t)
    {
        Toasts.Add(t);
        while (Toasts.Count > 4) Toasts.RemoveAt(0);
        var total = TimeSpan.FromSeconds(Notifier.Seconds);
        var left = total;
        var last = DateTime.UtcNow;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            var now = DateTime.UtcNow;
            if (!t.Hovered) left -= now - last;
            last = now;
            t.Left = left.TotalMilliseconds / total.TotalMilliseconds;
            if (left <= TimeSpan.Zero || !Toasts.Contains(t)) { timer.Stop(); Toasts.Remove(t); }
        };
        timer.Start();
    }

    /// <summary>Stops the background sync (sign out / window closed).</summary>
    public void Stop()
    {
        _timer.Stop();
        Features.Changed -= OnFeatures;
        UpdateNotice.Changed -= OnUpdateNotice;
        Optimistic.Undone -= OnUndone; Optimistic.Queued -= OnQueued; OfflineQueue.Note -= OnQueued;
        // v0.6.4: let go of everything this session holds (after a sign-out the old window, its sheets and lists were kept in
        // memory by these app-wide events, and timers kept running)
        _sessionTimer?.Stop(); _topSearchTimer?.Stop(); _searchTimer?.Stop(); _remindTimer?.Stop();
        if (_fallback != null) FileStore.Fallback -= _fallback;
        if (_themeChanged != null) ShellTheme.Changed -= _themeChanged;
        CustomersPage.Detach(); Payments.Detach();
        foreach (var t in Toasts.ToList()) Toasts.Remove(t);
    }
    private Action<string>? _fallback;

    public bool HasUnsavedSheets => Tabs.Any(t => t.IsEditable && (t.IsMarketingSheet || t.CloudId == null));

    // ---------------------------------------------------------------- order types / options (unchanged from NexOrderDesk)
    private void ManageTypes()
    {
        try
        {
            new OrderTypesWindow { Owner = Application.Current.MainWindow }.ShowDialog();
        }
        catch (Exception ex) { MessageBox.Show("Could not open the order types editor: " + ex.Message, "Order types"); }
        Settings.Save();
        if (_selected != null) ThemeService.Apply(_selected.AccentHex);
    }

    private void Export()
    {
        var d = new SaveFileDialog { Filter = "JSON backup|*.json", FileName = "promosys_settings.json" };
        if (d.ShowDialog() == true) { try { Settings.ExportTo(d.FileName); } catch (Exception ex) { MessageBox.Show(ex.Message, "Export failed"); } }
    }
    private void Import()
    {
        var d = new OpenFileDialog { Filter = "JSON backup|*.json" };
        if (d.ShowDialog() == true) { try { Settings.ImportFrom(d.FileName); } catch (Exception ex) { MessageBox.Show(ex.Message, "Import failed"); } }
    }
}
