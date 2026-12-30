using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>Order Progress dashboard: All Orders (ongoing) / Completed Orders, filters, counts, quick "done" buttons.</summary>
public sealed class ProgressViewModel : ObservableObject
{
    private List<OrderRow> _all = new();
    private bool _completedView;
    private string _filter = "all", _search = "";
    private bool _busy;

    public ProgressViewModel()
    {
        Pager.PageChanged += () => { Rebuild(); PageShown?.Invoke(); };
        ShowAllCommand = new RelayCommand(_ => CompletedView = false);
        ShowCompletedCommand = new RelayCommand(_ => CompletedView = true);
        FilterCommand = new RelayCommand(p => { if (p is string f) Filter = f; });
        OpenCommand = new RelayCommand(p => { if (p is ProgressItem i) OpenDetail?.Invoke(i.Row); });
        DoneCommand = new RelayCommand(async p => { if (p is ProgressItem i) await MarkDoneAsync(i); }, _ => !_busy);
        SearchCommand = new RelayCommand(async _ => await OpenByNumberAsync());
        ViewCommand = new RelayCommand(p => { if (RowOf(p) is { } r) OpenView?.Invoke(r); });
        OpenPdfCommand = new RelayCommand(async p => { if (RowOf(p) is { } r) await OpenRowPdfAsync(r); });
        _archiveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _archiveTimer.Tick += async (_, _) => { _archiveTimer.Stop(); await SearchArchiveAsync(); };
        DesignerMenu.Changed += (id, _) => { foreach (var i in Items.Where(i => i.Id == id)) i.DesignerChanged(); };
        var prefs = Services.UiPrefs.Instance;
        _viewMode = ViewChoices.Any(c => c.Key == prefs.ProgressView) ? prefs.ProgressView : prefs.ProgressGrid ? "medium" : "list";
        _compact = prefs.ProgressCompact;
        _isGrid = _viewMode != "list";
        _sort = SortChoices.Any(c => c.Key == prefs.ProgressSort) ? prefs.ProgressSort : "urgent";
    }

    // ---- v0.6.11 Explorer-style View ▾ and Sort ▾ menus (remembered on this PC)
    public static readonly MenuChoice[] ViewChoices =
    {
        new("large", "Large cards", "\uE8B9"), new("medium", "Medium cards", "\uE71D"), new("small", "Small cards", "\uE8A9"),
        new("tiles", "Tiles", "\uECA5"), new("list", "List (details)", "\uE8FD"),
    };
    public static readonly MenuChoice[] SortChoices =
    {
        new("urgent", "Most urgent first", "\uE7BA"), new("delivery", "Delivery date", "\uE787"), new("newest", "Newest approved", "\uE823"),
        new("number", "Order number", "\uE8EF"), new("name", "Order name", "\uE8D2"), new("progress", "Progress (most done)", "\uE9D2"),
    };
    private string _viewMode, _sort;
    private bool _compact;
    public string ViewMode
    {
        get => _viewMode;
        set
        {
            if (value == null || !ViewChoices.Any(c => c.Key == value) || !Set(ref _viewMode, value)) return;
            var grid = value != "list";
            if (_isGrid != grid) { _isGrid = grid; OnPropertyChanged(nameof(IsGrid)); OnPropertyChanged(nameof(IsList)); }
            foreach (var n in new[] { nameof(IsCards), nameof(IsTiles), nameof(CardMin), nameof(PictureHeight), nameof(ViewText) }) OnPropertyChanged(n);
            try { Services.UiPrefs.Instance.ProgressView = value; Services.UiPrefs.Instance.ProgressGrid = grid; Services.UiPrefs.Instance.Save(); } catch { }
            Pager.Reset(); Rebuild();          // 1.0.2 every view shows 30 orders a page
        }
    }
    public string ViewText => "View: " + ViewChoices.First(c => c.Key == _viewMode).Name + (_compact ? " · compact" : "");
    public bool IsCards => _viewMode is "large" or "medium" or "small";
    public bool IsTiles => _viewMode == "tiles";
    /// <summary>The narrowest a card may get (the cards fill the width in as many columns as fit).</summary>
    public double CardMin => _viewMode switch { "large" => 330, "small" => 200, _ => 250 };
    public double PictureHeight => _viewMode switch { "large" => 176, "small" => 92, _ => 132 };
    /// <summary>Compact view: less space between cards / rows.</summary>
    public bool Compact
    {
        get => _compact;
        set
        {
            if (!Set(ref _compact, value)) return;
            OnPropertyChanged(nameof(ViewText));
            try { Services.UiPrefs.Instance.ProgressCompact = value; Services.UiPrefs.Instance.Save(); } catch { }
        }
    }
    public string SortKey
    {
        get => _sort;
        set
        {
            if (value == null || !SortChoices.Any(c => c.Key == value) || !Set(ref _sort, value)) return;
            OnPropertyChanged(nameof(SortText));
            try { Services.UiPrefs.Instance.ProgressSort = value; Services.UiPrefs.Instance.Save(); } catch { }
            Pager.Reset(); Rebuild();
        }
    }
    public string SortText => SortChoices.First(c => c.Key == _sort).Name;

    private IEnumerable<ProgressItem> Sorted(IEnumerable<ProgressItem> items, bool completed) => _sort switch
    {
        "delivery" => items.OrderBy(i => i.Row.DeliveryDate ?? DateTime.MaxValue).ThenBy(i => i.Row.ApprovedAt),
        "newest" => items.OrderByDescending(i => i.Row.ApprovedAt),
        "number" => items.OrderBy(i => long.TryParse(i.Row.OrderNumber, out var n) ? n : long.MaxValue).ThenBy(i => i.Row.OrderNumber),
        "name" => items.OrderBy(i => i.Row.OrderName, StringComparer.CurrentCultureIgnoreCase),
        "progress" => items.OrderByDescending(i => i.Percent).ThenBy(i => i.Row.DeliveryDate ?? DateTime.MaxValue),
        _ => completed ? items.OrderByDescending(i => i.Row.CompletedAt)
                       : items.OrderBy(i => i.Health == OrderHealth.Delayed ? 0 : 1).ThenBy(i => i.Row.DeliveryDate ?? DateTime.MaxValue).ThenBy(i => i.Row.ApprovedAt),
    };

    // ---- v0.6.9 picture cards (grid) or lines (list), remembered on this PC
    private bool _isGrid;
    private readonly Dictionary<string, System.Windows.Media.ImageSource> _previews = new();
    public bool IsGrid
    {
        get => _isGrid;
        set { if (value && !_isGrid) ViewMode = "medium"; else if (!value && _isGrid) ViewMode = "list"; }
    }
    public bool IsList { get => !_isGrid; set { if (value) ViewMode = "list"; } }

    /// <summary>The first picture of each order on the cards (loaded only for the grid; cached for the session).</summary>
    private async Task LoadPreviewsAsync(List<ProgressItem> items)
    {
        foreach (var i in items.Where(i => i.Row.Preview.Length > 0 && _previews.ContainsKey(i.Row.Preview))) i.Preview = _previews[i.Row.Preview];
        var missing = items.Where(i => i.Preview == null && i.Row.Preview.Length > 0).Select(i => i.Row.Preview).Distinct().ToList();
        foreach (var chunk in missing.Chunk(12))
        {
            try
            {
                var imgs = await Services.AssetStore.LoadThumbsAsync(chunk, 480);
                if (_previews.Count > 300) _previews.Clear();      // v0.7 a bounded cache of small pictures
                foreach (var (k, v) in imgs) _previews[k] = v;
                foreach (var i in items.Where(i => i.Preview == null && imgs.ContainsKey(i.Row.Preview))) i.Preview = imgs[i.Row.Preview];
            }
            catch { /* no picture: the card shows the order number instead */ }
        }
    }

    private static OrderRow? RowOf(object? p) => p switch { ProgressItem i => i.Row, CloudOrderItem c => c.Row, OrderRow r => r, _ => null };

    /// <summary>v0.3 "View": the order and its PDF inside the app (set by the main window).</summary>
    public Action<OrderRow>? OpenView { get; set; }
    public ICommand ViewCommand { get; }
    public ICommand OpenPdfCommand { get; }

    // ---- v0.3: older orders from the company server archive also appear when searching
    private readonly System.Windows.Threading.DispatcherTimer _archiveTimer;
    public ObservableCollection<CloudOrderItem> ArchiveResults { get; } = new();
    public bool HasArchiveResults => ArchiveResults.Count > 0;
    public string ArchiveTitle => $"OLDER ORDERS ON THE COMPANY SERVER ({ArchiveResults.Count})";

    private async Task SearchArchiveAsync()
    {
        var q = _search.Trim();
        if (q.Length < 2 || !Services.OrderArchive.Available) { ArchiveResults.Clear(); RaiseArchive(); return; }
        var found = await Services.OrderArchive.SearchAsync(q, 100);
        if (q != _search.Trim()) return;                                   // typed on: a newer search follows
        var shown = _all.Select(r => r.Id).ToHashSet();
        ArchiveResults.Clear();
        // v0.5: no second entry for an order that is listed above, or that was imported again as an old PDF
        var online = _all.Select(r => new CloudOrderItem(r)).ToList();
        var merged = CloudOrderItem.Distinct(online.Concat(found.Where(e => !shown.Contains(e.Id)).Select(CloudOrderItem.FromArchive)));
        foreach (var a in merged.Where(i => i.IsArchiveOnly)) ArchiveResults.Add(a);
        RaiseArchive();
    }

    private void RaiseArchive() { OnPropertyChanged(nameof(HasArchiveResults)); OnPropertyChanged(nameof(ArchiveTitle)); }

    /// <summary>An order was deleted by the Admin: take it out of the archive results too.</summary>
    public void RemoveArchived(string id)
    {
        foreach (var a in ArchiveResults.Where(a => a.Id == id).ToList()) ArchiveResults.Remove(a);
        RaiseArchive();
    }

    private static async Task OpenRowPdfAsync(OrderRow r)
    {
        if (Cloud.PrintApproval.PdfWaits(r)) { System.Windows.MessageBox.Show(Cloud.PrintApproval.PdfWaitsText, Core.AppInfo.ProductName); return; }
        try
        {
            string? path = r.PdfPath;
            if (Guid.TryParse(r.Id, out _))
            {
                var docs = await PromoApi.Instance.DocumentsAsync(r.Id);
                path = docs.OrderByDescending(d => d.Version).FirstOrDefault()?.StoragePath ?? path;
            }
            if (string.IsNullOrEmpty(path)) { MessageBox.Show(Application.Current.MainWindow, "No PDF was saved for this order.", AppInfo.ProductName); return; }
            await Services.CloudActions.OpenStoredFileAsync("documents", path, $"Order_{r.OrderNumber}.pdf");
        }
        catch (CloudException ex) { MessageBox.Show(Application.Current.MainWindow, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    /// <summary>Opens the order detail (set by the main window).</summary>
    public Action<OrderRow>? OpenDetail { get; set; }
    /// <summary>Asks the main window to reload everything (after a stage was marked done).</summary>
    public Func<Task>? Reload { get; set; }

    public BulkCollection<ProgressItem> Items { get; } = new();

    // 1.0.1 an order that did not change keeps its item (its card, picture and place stay on screen)
    private readonly Dictionary<string, ProgressItem> _itemCache = new();
    private string _cacheFor = "";
    /// <summary>1.0.2 pages of 30 orders (the floating page bar at the bottom); only one page is drawn.</summary>
    public Core.Pager Pager { get; } = new();
    private int _viewTotal;
    /// <summary>The page was changed: the view scrolls back to the top.</summary>
    public event Action? PageShown;
    public ICommand ShowAllCommand { get; }
    public ICommand ShowCompletedCommand { get; }
    public ICommand FilterCommand { get; }
    public ICommand OpenCommand { get; }
    public ICommand DoneCommand { get; }
    public ICommand SearchCommand { get; }

    public bool CompletedView
    {
        get => _completedView;
        set { if (Set(ref _completedView, value)) { OnPropertyChanged(nameof(AllView)); Pager.Reset(); Rebuild(); } }
    }
    public bool AllView { get => !_completedView; set { if (value) CompletedView = false; } }

    /// <summary>all, delayed, due, awaiting, mine.</summary>
    public string Filter
    {
        get => _filter;
        set
        {
            if (!Set(ref _filter, value ?? "all")) return;
            foreach (var n in new[] { nameof(FilterAll), nameof(FilterDelayed), nameof(FilterDue), nameof(FilterAwaiting), nameof(FilterMine), nameof(FilterDone) }) OnPropertyChanged(n);
            Pager.Reset(); Rebuild();
        }
    }
    // settable for two-way radio buttons (filter chips)
    public bool FilterAll { get => _filter == "all"; set { if (value) Filter = "all"; } }
    public bool FilterDelayed { get => _filter == "delayed"; set { if (value) Filter = "delayed"; } }
    public bool FilterDue { get => _filter == "due"; set { if (value) Filter = "due"; } }
    public bool FilterAwaiting { get => _filter == "awaiting"; set { if (value) Filter = "awaiting"; } }
    public bool FilterMine { get => _filter == "mine"; set { if (value) Filter = "mine"; } }
    /// <summary>1.0 the orders my sections have finished (also the completed ones).</summary>
    public bool FilterDone { get => _filter == "done"; set { if (value) Filter = "done"; } }
    public int DoneCount { get; private set; }

    /// <summary>1.0 one of my sections on this order is finished (the order went past it, or the order is completed).</summary>
    public static bool DoneByMe(OrderRow r, Profile? me)
    {
        var mine = me?.StagePermissions;
        if (mine == null || mine.Count == 0) return false;
        var stages = r.Stages.ToList();
        var idx = stages.Select((k, i) => (k, i)).Where(x => mine.Contains(x.k)).Select(x => x.i).ToList();
        if (idx.Count == 0) return false;
        if (r.IsCompleted) return true;
        int cur = r.CurrentStage == null ? -1 : stages.IndexOf(r.CurrentStage);
        return cur >= 0 && idx.Any(i => i < cur);
    }
    /// <summary>"My section" only makes sense for accounts that complete production sections.</summary>
    public bool ShowMineFilter => AppSession.User?.StagePermissions.Count > 0;

    public string SearchText
    {
        get => _search;
        set
        {
            if (!Set(ref _search, value ?? "")) return;
            Pager.Reset(); Rebuild();
            _archiveTimer.Stop(); _archiveTimer.Start();
        }
    }

    // ---- counts (KPI strip)
    public int OngoingCount { get; private set; }
    public int DelayedCount { get; private set; }
    public int DueSoonCount { get; private set; }
    public int AwaitingCount { get; private set; }
    public int CompletedCount { get; private set; }
    public int MineCount { get; private set; }
    public bool IsEmpty => Items.Count == 0;
    public string EmptyText => _all.Count == 0
        ? "No orders in production yet. Approved orders appear here automatically."
        : _search.Trim().Length > 0 ? "No order matches the search (ongoing or completed)."
        : _completedView ? "No completed orders match." : "No ongoing orders match this filter.";

    private string _signature = "";

    /// <summary>v0.6.1: Design, Printing and Pressing work on the sublimation orders only (the Admin, Owners and the
    /// Production Manager still see every order).</summary>
    public static bool SublimationOnly
    {
        get
        {
            var u = AppSession.User;
            if (u == null || u.IsAdmin) return false;
            return u.Department is "design" or "printing" or "pressing";
        }
    }
    /// <summary>v0.6: every approved order known (Home active orders, calendar).</summary>
    public IReadOnlyList<OrderRow> AllRows => _all;
    public event Action? Updated;

    /// <summary>New data from the server. The list is only rebuilt when something changed (keeps the scroll position).</summary>
    public void Update(List<OrderRow> approved)
    {
        if (SublimationOnly)
        {
            // sublimation orders, and any other order only while it waits for this user's own section (it never gets stuck)
            var mine = AppSession.User?.StagePermissions ?? new();
            approved = approved.Where(r => r.IsSublimation || (!r.IsCompleted && r.CurrentStage is { } c && mine.Contains(c))).ToList();
        }
        var sig = DateTime.Today.ToString("yyyyMMdd") + "|" + string.Join(";", approved.Select(r => r.Id + "@" + r.UpdatedAt.UtcTicks));
        _all = approved;
        if (sig == _signature) return;
        _signature = sig;
        Rebuild();
        Updated?.Invoke();
    }

    public void Rebuild()
    {
        var me = AppSession.User;
        var today = DateTime.Today;
        // v0.6.14 a department employee sees the orders of their own sections only
        var cacheFor = (me?.Id ?? "") + "|" + today.ToString("yyyyMMdd") + "|" + string.Join(",", me?.StagePermissions ?? new());
        if (cacheFor != _cacheFor) { _itemCache.Clear(); _cacheFor = cacheFor; }
        var used = new HashSet<string>();
        ProgressItem ItemFor(Cloud.OrderRow r)
        {
            var key = r.Id + "@" + r.UpdatedAt.UtcTicks + "@" + r.CurrentStage + "@" + r.ProductionStatus;
            used.Add(key);
            if (!_itemCache.TryGetValue(key, out var it)) _itemCache[key] = it = new ProgressItem(r, me, today);
            return it;
        }
        // 1.0.3 an order waiting for approval is not in production yet: only the Admin, the Order Clerk and approvers see it
        bool seesWaiting = me == null || me.IsAdmin || me.CanUseClerk || OrderApproval.CanApprove(me);
        var items = _all.Where(r => (me == null || me.IsRelevant(r)) && (seesWaiting || !r.WaitsForApproval)).Select(ItemFor).ToList();
        foreach (var k in _itemCache.Keys.Where(k => !used.Contains(k)).ToList()) _itemCache.Remove(k);
        var ongoing = items.Where(i => !i.Row.IsCompleted).ToList();
        OngoingCount = ongoing.Count;
        DelayedCount = ongoing.Count(i => i.Health == OrderHealth.Delayed);
        DueSoonCount = ongoing.Count(i => i.Health == OrderHealth.DueSoon);
        AwaitingCount = ongoing.Count(i => i.Row.ProductionStatus == "awaiting_final");
        CompletedCount = items.Count - ongoing.Count;
        MineCount = ongoing.Count(i => i.CanAct);
        DoneCount = items.Count(i => DoneByMe(i.Row, me));

        IEnumerable<ProgressItem> view;
        if (_completedView)
            view = Sorted(items.Where(i => i.Row.IsCompleted), true);
        else if (_filter == "done")
            view = items.Where(i => DoneByMe(i.Row, me)).OrderByDescending(i => i.Row.CompletedAt ?? i.Row.UpdatedAt);      // 1.0 newest finished first
        else
        {
            view = ongoing.Where(i => _filter switch
            {
                "delayed" => i.Health == OrderHealth.Delayed,
                "due" => i.Health == OrderHealth.DueSoon,
                "awaiting" => i.Row.ProductionStatus == "awaiting_final",
                "mine" => i.CanAct,
                _ => true
            })
            ;
            view = Sorted(view, false);              // v0.6.11 the Sort ▾ menu (default: most urgent first)
        }
        var q = _search.Trim();
        if (q.Length > 0)
        {
            // 1.0.3 a search finds the order wherever it is (ongoing or completed, any filter): ongoing ones first
            bool Match(ProgressItem i) => i.Row.OrderNumber.Contains(q, StringComparison.OrdinalIgnoreCase)
                                       || i.Row.OrderName.Contains(q, StringComparison.OrdinalIgnoreCase)
                                       || i.Row.Customer.Contains(q, StringComparison.OrdinalIgnoreCase)
                                       || i.Row.CustomerNumber.Contains(q, StringComparison.OrdinalIgnoreCase)
                                       || i.Row.Coordinator.Contains(q, StringComparison.OrdinalIgnoreCase);
            view = Sorted(ongoing.Where(Match), false).Concat(Sorted(items.Where(i => i.Row.IsCompleted && Match(i)), true));
        }

        var list = view.ToList();
        _viewTotal = list.Count;
        Pager.Total = list.Count;
        Items.SyncTo(Pager.Slice(list));
        if (_isGrid) _ = LoadPreviewsAsync(Items.Where(i => i.Preview == null).ToList());
        foreach (var n in new[] { nameof(OngoingCount), nameof(DelayedCount), nameof(DueSoonCount), nameof(AwaitingCount),
                     nameof(CompletedCount), nameof(MineCount), nameof(DoneCount), nameof(IsEmpty), nameof(EmptyText), nameof(ShowMineFilter) })
            OnPropertyChanged(n);
    }

    /// <summary>Enter in the search box: open the order with exactly this number (also completed ones).</summary>
    private async Task OpenByNumberAsync()
    {
        var q = _search.Trim();
        if (q.Length == 0) return;
        var row = _all.FirstOrDefault(r => r.OrderNumber.Equals(q, StringComparison.OrdinalIgnoreCase));
        if (row == null && AppSession.IsOnline)
        {
            try { row = await PromoApi.Instance.FindApprovedByNumberAsync(q); } catch (CloudException) { }
        }
        if (row != null) OpenDetail?.Invoke(row);
        else if (Items.Count == 1) OpenDetail?.Invoke(Items[0].Row);
        else if (Items.Count == 0) MessageBox.Show(Application.Current.MainWindow, $"No order #{q} in production.", AppInfo.ProductName);
    }

    private async Task MarkDoneAsync(ProgressItem i)
    {
        if (i.ActionStage == null || _busy) return;
        var also = i.AlsoCompletes.Select(Workflow.NameOf).ToList();
        bool finishes = i.AlsoCompletes.Contains(Workflow.FinalApproval);
        var what = finishes
            ? $"Mark \"{Workflow.NameOf(i.ActionStage)}\" as done for order #{i.OrderNumber}?\n\nThis is the last section of this order: it is then completed (final approval)."
            : i.ActionStage == Workflow.FinalApproval
            ? $"Give the final approval for order #{i.OrderNumber}?\n\nThe order is then completed."
            : $"Mark \"{Workflow.NameOf(i.ActionStage)}\" as done for order #{i.OrderNumber}?" +
              (also.Count > 0 ? $"\n\n{string.Join(", ", also)} is completed automatically too." : "");
        if (MessageBox.Show(Application.Current.MainWindow, what, AppInfo.ProductName, MessageBoxButton.OKCancel, MessageBoxImage.Question)
            != MessageBoxResult.OK) return;
        _busy = true;
        // 1.0 optimistic: the order moves on at once; if the server refuses, it moves back and a short message says why
        var r = i.Row;
        var (stage, status) = (r.CurrentStage, r.ProductionStatus);
        var stages = r.Stages.ToList();
        var skip = new HashSet<string>(i.AlsoCompletes.Append(i.ActionStage));
        int at = stages.IndexOf(i.ActionStage);
        var next = at < 0 ? null : stages.Skip(at + 1).FirstOrDefault(k => !skip.Contains(k));
        try
        {
            bool ok = await Optimistic.RunAsync(
                apply: () =>
                {
                    if (i.ActionStage == Workflow.FinalApproval || next == null) { r.ProductionStatus = "completed"; r.CurrentStage = null; r.CompletedAt = DateTimeOffset.Now; }
                    else { r.CurrentStage = next; if (next == Workflow.FinalApproval) r.ProductionStatus = "awaiting_final"; }
                    _signature = ""; Rebuild();
                },
                undo: () => { r.CurrentStage = stage; r.ProductionStatus = status; if (status != "completed") r.CompletedAt = null; _signature = ""; Rebuild(); },
                save: () => PromoApi.Instance.CompleteStageAsync(i.Id, i.ActionStage),
                what: $"\"{Workflow.ShortNameOf(i.ActionStage)} done\" for order #{i.OrderNumber}",
                queue: ("complete_stage", new Dictionary<string, string> { ["order"] = i.Id, ["stage"] = i.ActionStage }));
            if (ok && Reload != null) await Reload();
        }
        finally { _busy = false; CommandManager.InvalidateRequerySuggested(); }
    }
}

/// <summary>One order's complete progress history (opened by clicking an order or typing its number).</summary>
public sealed class OrderDetailViewModel : ObservableObject
{
    private OrderRow _row;
    private List<StageRow> _stages = new();
    private List<OrderEvent> _history = new();
    private List<DocumentRow> _docs = new();
    private bool _busy;
    private string _message = "";

    public OrderDetailViewModel(OrderRow row)
    {
        _row = row;
        CompleteCommand = new RelayCommand(async p => { if (p is StageRow s) await CompleteAsync(s); }, _ => !_busy);
        UndoCommand = new RelayCommand(async _ => await UndoAsync(), _ => !_busy && IsAdmin);
        OpenPdfCommand = new RelayCommand(async p => await OpenPdfAsync(p as DocumentRow), _ => _docs.Count > 0 || !string.IsNullOrEmpty(_row.PdfPath));
        ViewCommand = new RelayCommand(_ =>
        {
            // v0.6: the software sheet (the PDF is only the backup copy)
            if (Application.Current.MainWindow?.DataContext is MainViewModel m) _ = m.ViewOrderAsync(_row);
            else Views.OrderViewWindow.Show(_row);
        });
        RefreshCommand = new RelayCommand(async _ => await LoadAsync());
        AddNoteCommand = new RelayCommand(async _ => await AddNoteAsync(), _ => !_busy && _noteText.Trim().Length > 0 && _row.Status == "approved");
        DeleteNoteCommand = new RelayCommand(async p => { if (p is OrderNoteRow n) await DeleteNoteAsync(n); }, p => p is OrderNoteRow n && CanDeleteNote(n));
    }

    // ---------------------------------------------------------------- v0.6: section notes (why an order is delayed)
    private List<OrderNoteRow> _notes = new();
    private string _noteText = "";
    public IReadOnlyList<OrderNoteRow> Notes => _notes;
    public bool HasNotes => _notes.Count > 0;
    public string NoteText { get => _noteText; set { Set(ref _noteText, value ?? ""); CommandManager.InvalidateRequerySuggested(); } }
    public ICommand AddNoteCommand { get; }
    public ICommand DeleteNoteCommand { get; }
    private static bool CanDeleteNote(OrderNoteRow n) => AppSession.IsAdmin || (AppSession.User?.Id is { } id && n.CreatedBy == id);

    /// <summary>The section a note is for: the user's own section that is current (or next) on this order, else the current one.</summary>
    private string NoteStage()
    {
        var mine = AppSession.User?.StagePermissions ?? new();
        if (_row.CurrentStage is { } cur && mine.Contains(cur)) return cur;
        return _row.Stages.FirstOrDefault(mine.Contains) ?? _row.CurrentStage ?? "";
    }

    private async Task AddNoteAsync()
    {
        IsBusy = true;
        try
        {
            await PromoApi.Instance.AddOrderNoteAsync(_row.Id, NoteStage(), _noteText.Trim());
            NoteText = "";
            await LoadNotesAsync();
        }
        catch (CloudException ex) { Message = ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task DeleteNoteAsync(OrderNoteRow n)
    {
        try { await PromoApi.Instance.DeleteOrderNoteAsync(n.Id); await LoadNotesAsync(); }
        catch (CloudException ex) { Message = ex.Message; }
    }

    private async Task LoadNotesAsync()
    {
        try { _notes = await PromoApi.Instance.OrderNotesAsync(_row.Id); } catch (CloudException) { _notes = new(); }
        OnPropertyChanged(nameof(Notes)); OnPropertyChanged(nameof(HasNotes));
    }

    public event EventHandler? Changed;
    public OrderRow Row => _row;
    public string OrderNumber => _row.OrderNumber;
    public string OrderName => _row.OrderName.Length > 0 ? _row.OrderName : _row.OrderTypeName;
    public string Customer => _row.Customer.Length > 0 ? _row.Customer : "—";
    public string CustomerNumber => _row.CustomerNumber.Length > 0 ? _row.CustomerNumber : "—";
    public string Coordinator => _row.Coordinator.Length > 0 ? _row.Coordinator : "—";
    public string TypeName => _row.OrderTypeName;
    // v0.6.9 the designer
    public bool CanSetDesigner => DesignerMenu.CanSet;
    public string DesignerText => _row.Designer.Length > 0 ? _row.Designer : CanSetDesigner ? "Choose…" : "—";
    public string DesignerTip => CanSetDesigner ? "Designer (click to change)" : "Designer";
    /// <summary>The designer was changed (here or in Order Progress): show it and the new history line.</summary>
    public async Task DesignerChangedAsync(string designer)
    {
        _row.Designer = designer;
        OnPropertyChanged(nameof(DesignerText));
        await LoadAsync();
    }
    public string DeliveryText => TimeText.Date(_row.DeliveryDate);
    public string ApprovedText => _row.ApprovedAt != null ? $"{TimeText.Full(_row.ApprovedAt)}  ·  {_row.ApprovedByName}" : "—";
    public string StatusText => _row.IsCompleted ? $"Completed {TimeText.Full(_row.CompletedAt)}" : "Now at: " + Workflow.NameOf(_row.CurrentStage);
    public string HealthText => Workflow.HealthText(Workflow.Health(_row, DateTime.Today));
    public System.Windows.Media.Brush HealthBrush => new ProgressItem(_row, null, DateTime.Today).HealthBrush;
    public string ProgressText => $"{(int)Math.Round(Workflow.Progress(_row.CurrentStage, _row.ProductionStatus, _row.Stages) * 100)} %";
    public double ProgressValue => Workflow.Progress(_row.CurrentStage, _row.ProductionStatus, _row.Stages) * 100;
    public string WorkflowText => Workflow.FindWorkflow(_row.WorkflowKey)?.Name is { } n ? "Workflow: " + n : "Workflow: all stages";
    public IReadOnlyList<StageRow> Stages => _stages;
    public IReadOnlyList<OrderEvent> History => _history;
    public IReadOnlyList<DocumentRow> Documents => _docs;
    public bool HasDocuments => _docs.Count > 0;
    public bool IsAdmin => AppSession.IsAdmin;
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public string Message { get => _message; private set { if (Set(ref _message, value)) OnPropertyChanged(nameof(HasMessage)); } }
    public bool HasMessage => _message.Length > 0;

    public ICommand CompleteCommand { get; }
    public ICommand UndoCommand { get; }
    public ICommand OpenPdfCommand { get; }
    /// <summary>v0.3: the order and its PDF inside PromoSys.</summary>
    public ICommand ViewCommand { get; }
    public ICommand RefreshCommand { get; }

    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            var api = PromoApi.Instance;
            var row = (await api.OrderAsync(_row.Id)) ?? _row;
            var events = await api.StageEventsAsync(_row.Id);
            List<OrderEvent> history;
            try { history = await api.OrderEventsAsync(_row.Id); } catch (CloudException) { history = new(); }
            List<DocumentRow> docs;
            try { docs = await api.DocumentsAsync(_row.Id); } catch (CloudException) { docs = new(); }
            _row = row; _history = history; _docs = docs;
            BuildStages(events);
            await LoadNotesAsync();
            Message = "";
        }
        catch (CloudException ex) { Message = ex.Message; }
        finally { IsBusy = false; }
        foreach (var n in new[] { nameof(Row), nameof(OrderNumber), nameof(OrderName), nameof(Customer), nameof(CustomerNumber), nameof(Coordinator),
                     nameof(TypeName), nameof(DesignerText), nameof(DeliveryText), nameof(ApprovedText), nameof(StatusText), nameof(HealthText), nameof(HealthBrush),
                     nameof(ProgressText), nameof(ProgressValue), nameof(WorkflowText), nameof(Stages), nameof(History), nameof(Documents), nameof(HasDocuments) })
            OnPropertyChanged(n);
        CommandManager.InvalidateRequerySuggested();
    }

    private void BuildStages(List<StageEvent> events)
    {
        var me = AppSession.User;
        var done = events.Select(e => e.StageKey).ToHashSet();
        var keys = _row.Stages;
        int n = 0;
        _stages = keys.Select(k => Workflow.Find(k) ?? new StageInfo(k, k, k, 99, false)).Select(s =>
        {
            var e = events.FirstOrDefault(x => x.StageKey == s.Key);
            string reason = "";
            bool can = me != null && Workflow.CanComplete(me, s.Key, done, _row.ProductionStatus, out reason, keys);
            return new StageRow(s, e, s.Key == _row.CurrentStage && !_row.IsCompleted, can, e == null ? reason : "", ++n);
        }).ToList();
    }

    private async Task CompleteAsync(StageRow s)
    {
        var done = _stages.Where(x => x.IsDone).Select(x => x.Stage.Key).ToHashSet();
        var also = Workflow.Completes(s.Stage.Key, done, _row.Stages, _row.WorkflowKey).Skip(1).Select(Workflow.NameOf).ToList();
        var q = s.Stage.Key == Workflow.FinalApproval
            ? $"Give the final approval for order #{OrderNumber}? The order is then completed."
            : $"Mark \"{s.Name}\" as done?" + (also.Count > 0 ? $"\n\n{string.Join(", ", also)} is completed automatically too." : "");
        if (MessageBox.Show(Application.Current.MainWindow, q, AppInfo.ProductName, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        IsBusy = true;
        try { await PromoApi.Instance.CompleteStageAsync(_row.Id, s.Stage.Key); }
        catch (CloudException ex) { Message = ex.Message; IsBusy = false; return; }
        IsBusy = false;
        await LoadAsync();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task UndoAsync()
    {
        if (MessageBox.Show(Application.Current.MainWindow, "Undo the most recent section of this order?", AppInfo.ProductName,
                            MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        IsBusy = true;
        try { await PromoApi.Instance.UndoLastStageAsync(_row.Id); }
        catch (CloudException ex) { Message = ex.Message; IsBusy = false; return; }
        IsBusy = false;
        await LoadAsync();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task OpenPdfAsync(DocumentRow? d)
    {
        var path = d?.StoragePath ?? _docs.FirstOrDefault()?.StoragePath ?? _row.PdfPath;
        if (string.IsNullOrEmpty(path)) return;
        var name = d?.FileName ?? _docs.FirstOrDefault()?.FileName ?? $"Order_{_row.OrderNumber}.pdf";
        try { await Services.CloudActions.OpenStoredFileAsync("documents", path, name); }
        catch (Exception ex) { Message = ex.Message; }
    }
}
