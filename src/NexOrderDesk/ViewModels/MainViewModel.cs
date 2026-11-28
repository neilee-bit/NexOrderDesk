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

public enum AppSection { Progress, Sheets }

/// <summary>A short message at the bottom right (approval / rejection / sync problems).</summary>
public sealed record ToastItem(string Title, string Text, System.Windows.Media.Brush Accent);

/// <summary>
/// The main window: Home (Order Progress first, Order Sheets), Order Clerk / Marketing layouts, the open order tabs, and the
/// background sync that keeps every department on the same data (every 10 seconds while signed in).
/// </summary>
public class MainViewModel : ObservableObject
{
    private OrderViewModel? _selected;
    private AppSection _section;
    private bool _marketingLayout, _showApproved, _syncing, _again;
    private string _syncText = "", _approvedSearch = "";
    private readonly DispatcherTimer _timer;
    private readonly HashSet<long> _toasted = new();
    private int _tick;
    private readonly CloudActions _cloud;
    private readonly Dictionary<string, OrderRow> _approvedCache = new();
    private DateTimeOffset? _approvedStamp;
    private DateTimeOffset _lastFull;

    public MainViewModel()
    {
        Settings = SettingsService.Instance;
        _cloud = new CloudActions(RefreshAsync, o => RemoveTab(o));
        Tabs.CollectionChanged += (_, _) => { OnPropertyChanged(nameof(HasNoTabs)); TabsView.Refresh(); };
        TabsView = new ListCollectionView(Tabs) { Filter = o => o is OrderViewModel t && t.IsMarketingSheet == _marketingLayout };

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
        ShowApprovedCommand = new RelayCommand(_ => { Section = AppSection.Sheets; ShowApproved = !ShowApproved; });
        OpenDocumentCommand = new RelayCommand(async p => { if (p is CloudOrderItem i) await OpenPdfAsync(i); });
        OpenProgressDetailCommand = new RelayCommand(p => { if (p is CloudOrderItem i) OpenDetail(i.Row); });
        DeleteMyOrderCommand = new RelayCommand(async p => { if (p is CloudOrderItem i) await DeleteMineAsync(i); });
        RefreshCommand = new RelayCommand(async _ => await RefreshAsync());
        DismissToastCommand = new RelayCommand(p => { if (p is ToastItem t) Toasts.Remove(t); });

        Progress.OpenDetail = OpenDetail;
        Progress.Reload = RefreshAsync;

        // layout: Marketing users start in the Marketing layout; Order Clerks (and everyone offline) in the Order Clerk layout
        _marketingLayout = AppSession.CanUseMarketing && !AppSession.CanUseClerk;
        _section = CanSeeProgress ? AppSection.Progress : AppSection.Sheets;

        // first sheet (offline / Order Clerk), like NexOrderDesk 2.9
        if (CanSeeSheets && !_marketingLayout && Settings.OrderTypes.Count > 0) NewOrder(Settings.OrderTypes[0], showSheets: false);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _timer.Tick += async (_, _) => await RefreshAsync(quiet: true);
        if (AppSession.IsOnline) { _timer.Start(); _ = RefreshAsync(); }
        SyncText = AppSession.IsOnline ? "Connecting…" : "Offline - order sheets on this PC only";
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
        ["printing"] = "Printing", ["pressing"] = "Sublimation Pressing", ["production_manager"] = "Production Manager"
    };
    public string UserInitials => string.Concat(UserName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
    public bool IsOnline => AppSession.IsOnline;
    public bool IsAdmin => AppSession.IsAdmin;
    public bool CanSeeProgress => AppSession.CanSeeProgress;
    public bool CanSeeSheets => AppSession.CanSeeSheets;
    public bool CanSwitchLayout => AppSession.CanSwitchLayout;
    public bool ShowNav => CanSeeProgress && CanSeeSheets;
    public bool HasNoAccess => !CanSeeProgress && !CanSeeSheets;
    public string SyncText { get => _syncText; private set => Set(ref _syncText, value); }

    // ---------------------------------------------------------------- sections
    public AppSection Section
    {
        get => _section;
        set
        {
            if (value == AppSection.Progress && !CanSeeProgress) value = AppSection.Sheets;
            if (value == AppSection.Sheets && !CanSeeSheets) value = AppSection.Progress;
            if (Set(ref _section, value)) { OnPropertyChanged(nameof(IsProgressSection)); OnPropertyChanged(nameof(IsSheetsSection)); }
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

    /// <summary>Home: Order Progress first (or Order Sheets for accounts without progress).</summary>
    private void GoHome()
    {
        ShowApproved = false;
        Section = CanSeeProgress ? AppSection.Progress : AppSection.Sheets;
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
            OnPropertyChanged(nameof(IsClerkLayout)); OnPropertyChanged(nameof(LayoutName)); OnPropertyChanged(nameof(SideTitle));
            OnPropertyChanged(nameof(EmptyText));
            TabsView.Refresh();
            SelectedTab = Tabs.FirstOrDefault(t => t.IsMarketingSheet == value);
            OnPropertyChanged(nameof(HasNoTabs));
        }
    }
    public bool IsClerkLayout { get => !_marketingLayout; set => IsMarketingLayout = !value; }
    public string LayoutName => _marketingLayout ? "Marketing" : "Order Clerk";
    public string SideTitle => _marketingLayout ? "MY ORDERS" : "INCOMING ORDERS";
    /// <summary>The side list is only useful online.</summary>
    public bool ShowSideList => AppSession.IsOnline;

    // ---------------------------------------------------------------- order lists
    public ObservableCollection<CloudOrderItem> Incoming { get; } = new();
    public ObservableCollection<CloudOrderItem> Mine { get; } = new();
    public ObservableCollection<CloudOrderItem> Approved { get; } = new();
    public ObservableCollection<CloudOrderItem> ApprovedView { get; } = new();
    public ObservableCollection<ToastItem> Toasts { get; } = new();
    public int IncomingCount => Incoming.Count;
    public int ApprovedCount => Approved.Count;
    public int MineUnread => Mine.Count(m => m.HasUnread);
    public bool HasIncoming => Incoming.Count > 0;
    public bool HasMine => Mine.Count > 0;
    public bool ShowApproved
    {
        get => _showApproved;
        set { if (Set(ref _showApproved, value)) OnPropertyChanged(nameof(ShowTabsArea)); }
    }
    public bool ShowTabsArea => !_showApproved;
    public string ApprovedSearch { get => _approvedSearch; set { if (Set(ref _approvedSearch, value ?? "")) FilterApproved(); } }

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
            if (old != null) old.PropertyChanged -= OnSelectedChanged;
            if (value != null) { value.PropertyChanged += OnSelectedChanged; ThemeService.Apply(value.AccentHex); }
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
        if (showSheets) { Section = AppSection.Sheets; ShowApproved = false; }
        if (_marketingLayout)
        {
            var m = MakeOrder(t, 0);
            m.OrderNumber = ""; m.Mode = SheetMode.Marketing; m.Coordinator = AppSession.UserName;
            Tabs.Add(m); SelectedTab = m;
            return;
        }
        // Suggest last submitted number + 1, skipping numbers already used by open tabs and approved orders online.
        int max = Settings.LastOrderNumber;
        foreach (var tab in Tabs) if (int.TryParse(tab.OrderNumber.Trim(), out var n) && n > max) max = n;
        foreach (var a in Approved) if (int.TryParse(a.Row.OrderNumber.Trim(), out var n) && n > max) max = n;
        var order = MakeOrder(t, max + 1);
        Tabs.Add(order); SelectedTab = order;
    }

    private void CloseTab(OrderViewModel o)
    {
        var r = MessageBox.Show(o.IsMarketingSheet && o.CloudStatus is "submitted" or "approved"
                ? $"Close this order? It is saved online - you can open it again from My orders."
                : $"Close order {o.TabTitle}?\nUnsaved changes will be lost.",
            "Close order", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (r != MessageBoxResult.OK) return;
        RemoveTab(o);
    }

    private void RemoveTab(OrderViewModel o)
    {
        int i = Tabs.IndexOf(o); if (i < 0) return;
        Tabs.Remove(o); o.Detach();
        var same = Tabs.Where(t => t.IsMarketingSheet == _marketingLayout).ToList();
        SelectedTab = same.Count == 0 ? null : same[Math.Min(Math.Max(0, i - 1), same.Count - 1)];
        OnPropertyChanged(nameof(HasNoTabs));
    }

    // ---------------------------------------------------------------- open an online order in a tab
    private async Task OpenCloudOrderAsync(CloudOrderItem item)
    {
        Section = AppSection.Sheets; ShowApproved = false;
        var existing = Tabs.FirstOrDefault(t => t.CloudId == item.Id);
        if (existing != null)
        {
            if (existing.IsMarketingSheet != _marketingLayout) IsMarketingLayout = existing.IsMarketingSheet;
            SelectedTab = existing;
            return;
        }
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            var api = PromoApi.Instance;
            var row = await api.OrderAsync(item.Id) ?? throw new CloudException("The order was not found (it may have been deleted).");
            var mode = _marketingLayout ? SheetMode.Marketing : SheetMode.ClerkReview;
            var type = Settings.OrderTypes.FirstOrDefault(t => t.Id == row.OrderTypeId)
                       ?? Settings.OrderTypes.FirstOrDefault(t => t.Layout.ToString() == row.Layout)
                       ?? Settings.OrderTypes.First();
            var o = MakeOrder(type, 0);
            o.Mode = mode;
            o.CloudId = row.Id;
            var dto = SheetDto.FromJson(row.Sheet) ?? new SheetDto();
            OrderFinance? fin = null;
            try { fin = await api.FinanceAsync(row.Id); } catch (CloudException) { }
            var adv = AdvanceDto.FromJson(fin?.Advance);
            var images = await AssetStore.LoadAsync(dto.ImageHashes().Concat(adv.Items.Where(i => i.Image != null).Select(i => i.Image!)));
            o.ApplySheet(dto, images, includeHeader: false);
            o.ApplyAdvance(adv, fin?.Price ?? "", images);

            // header fields come from the order record (the Order Clerk fills them in)
            o.OrderNumber = row.OrderNumber; o.OrderName = row.OrderName; o.Customer = row.Customer; o.CustomerNumber = row.CustomerNumber;
            var coord = row.Coordinator.Length > 0 ? row.Coordinator : row.CreatedByName;
            if (coord.Length > 0)
            {
                if (!Settings.Coordinators.Any(c => c.Equals(coord, StringComparison.OrdinalIgnoreCase))) Settings.Coordinators.Add(coord);
                o.Coordinator = Settings.Coordinators.First(c => c.Equals(coord, StringComparison.OrdinalIgnoreCase));
            }
            if (row.DeliveryDate is { } dd) o.DeliveryDate = dd;
            if (mode == SheetMode.ClerkReview && row.Status == "submitted" && o.OrderNumber.Trim().Length == 0)
            {
                int max = Settings.LastOrderNumber;
                try { max = Math.Max(max, await api.SuggestNumberAsync() - 1); } catch (CloudException) { }
                o.OrderNumber = (max + 1).ToString();
            }
            o.CloudStatus = row.Status; o.DeclineReason = row.DeclineReason;
            bool editable = mode == SheetMode.Marketing ? row.Status is "draft" or "declined" : row.Status == "submitted";
            o.SetEditable(editable);
            if (row.Status == "declined" && mode == SheetMode.Marketing) o.ShowStatus("Declined: " + row.DeclineReason, 15);

            Tabs.Add(o); SelectedTab = o;
            await MarkReadAsync(row.Id);
        }
        catch (CloudException ex) { MessageBox.Show(Application.Current.MainWindow, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { Mouse.OverrideCursor = null; }
    }

    private async Task OpenPdfAsync(CloudOrderItem i)
    {
        try
        {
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
        var vm = new OrderDetailViewModel(row);
        vm.Changed += async (_, _) => await RefreshAsync(quiet: true);
        OrderDetailWindow.Open(vm);
    }

    // ---------------------------------------------------------------- sync (every 10 s)
    public async Task RefreshAsync() => await RefreshAsync(quiet: false);

    private async Task RefreshAsync(bool quiet)
    {
        if (!AppSession.IsOnline || AppSession.User is not { } me) return;
        if (_syncing) { _again = true; return; }          // an action happened during a refresh: refresh once more afterwards
        _syncing = true; _again = false;
        try
        {
            var api = PromoApi.Instance;
            if (++_tick % 6 == 0) await CheckAccountAsync(me);
            if (CanSeeProgress || AppSession.CanUseClerk)
            {
                // full list at the start and every 5 minutes, otherwise only the orders changed since the last refresh
                bool full = _approvedStamp == null || DateTimeOffset.UtcNow - _lastFull > TimeSpan.FromMinutes(5);
                var changed = await api.ApprovedAsync(changedSince: full ? null : _approvedStamp);
                if (full) { _approvedCache.Clear(); _lastFull = DateTimeOffset.UtcNow; }
                foreach (var r in changed) _approvedCache[r.Id] = r;
                if (changed.Count > 0) _approvedStamp = changed.Max(r => r.UpdatedAt);
                else _approvedStamp ??= DateTimeOffset.UtcNow.AddMinutes(-1);
                var approved = _approvedCache.Values.OrderByDescending(r => r.ApprovedAt).ToList();
                Progress.Update(approved);
                Replace(Approved, approved.Select(r => new CloudOrderItem(r)));
                FilterApproved();
            }
            if (AppSession.CanUseClerk) Replace(Incoming, (await api.IncomingAsync()).Select(r => new CloudOrderItem(r)));
            if (AppSession.CanUseMarketing)
            {
                var unread = await api.UnreadAsync(me.Id);
                var unreadOrders = unread.Select(e => e.OrderId).ToHashSet();
                Replace(Mine, (await api.MineAsync(me.Id)).Select(r => new CloudOrderItem(r) { HasUnread = unreadOrders.Contains(r.Id) }));
                foreach (var e in unread.Where(e => _toasted.Add(e.Id)))
                {
                    var row = Mine.FirstOrDefault(m => m.Id == e.OrderId);
                    var title = e.Kind switch
                    {
                        "approved" => "Order approved",
                        "declined" => "Order declined - please correct",
                        "completed" => "Order completed",
                        _ => e.KindText
                    };
                    var name = row != null ? $"{row.TypeName} order" + (row.OrderNumberText.Length > 0 ? " " + row.OrderNumberText : "") : "Your order";
                    Toast(title, $"{name}: {e.Message}", e.Kind == "declined" ? StatusBrushes.Red : StatusBrushes.Green);
                }
                // refresh the open Marketing tabs (status / reason) without touching what is being edited
                foreach (var t in Tabs.Where(t => t.IsMarketingSheet && t.CloudId != null))
                {
                    var r = Mine.FirstOrDefault(m => m.Id == t.CloudId)?.Row;
                    if (r == null || r.Status == t.CloudStatus) continue;
                    t.CloudStatus = r.Status; t.DeclineReason = r.DeclineReason;
                    if (r.Status == "declined") t.SetEditable(true);
                }
            }
            foreach (var n in new[] { nameof(IncomingCount), nameof(ApprovedCount), nameof(MineUnread), nameof(HasIncoming), nameof(HasMine) })
                OnPropertyChanged(n);
            SyncText = "Synced " + DateTime.Now.ToString("HH:mm");
        }
        catch (CloudException ex)
        {
            SyncText = ex.IsOffline ? "Offline - retrying…" : "Sync problem";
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

    /// <summary>Raised when the server ends the session (account switched off / signed out): the window goes back to sign-in.</summary>
    public event EventHandler<string>? SessionEnded;

    private async Task CheckAccountAsync(Profile me)
    {
        var p = await PromoApi.Instance.MyProfileAsync(me.Id);
        if (p == null || !p.Active) { _timer.Stop(); SessionEnded?.Invoke(this, "Your account was switched off by the Admin."); }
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
        var q = _approvedSearch.Trim();
        var list = Approved.Where(a => q.Length == 0 || a.Row.OrderNumber.Contains(q, StringComparison.OrdinalIgnoreCase)
                                       || a.Row.OrderName.Contains(q, StringComparison.OrdinalIgnoreCase)
                                       || a.Row.Customer.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        Replace(ApprovedView, list);
    }

    public void Toast(string title, string text, System.Windows.Media.Brush accent)
    {
        var t = new ToastItem(title, text, accent);
        Toasts.Add(t);
        while (Toasts.Count > 4) Toasts.RemoveAt(0);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        timer.Tick += (_, _) => { timer.Stop(); Toasts.Remove(t); };
        timer.Start();
    }

    /// <summary>Stops the background sync (sign out / window closed).</summary>
    public void Stop() => _timer.Stop();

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
