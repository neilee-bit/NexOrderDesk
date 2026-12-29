using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>One line of the notification list (the bell). v0.6.15: read / unread, an icon, the time in words, grouped by day.</summary>
public sealed class NoticeItem : ObservableObject
{
    private bool _read;
    private string _group = "";
    public NoticeItem(string title, string text, Brush accent, DateTime at) { Title = title; Text = text; Accent = accent; At = at; }
    public string Title { get; }
    public string Text { get; }
    public Brush Accent { get; }
    public DateTime At { get; }
    public string? OrderId { get; init; }
    public AppSection? Section { get; init; }
    public bool Read { get => _read; set { if (Set(ref _read, value)) OnPropertyChanged(nameof(Unread)); } }
    public bool Unread => !_read;
    /// <summary>"Today", "Yesterday" or "Earlier" on the first line of each day.</summary>
    public string GroupHeader { get => _group; set { if (Set(ref _group, value)) OnPropertyChanged(nameof(HasGroup)); } }
    public bool HasGroup => _group.Length > 0;
    public string Group => At.Date == DateTime.Today ? "Today" : At.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : "Earlier";
    public string TimeText
    {
        get
        {
            var ago = DateTime.Now - At;
            if (ago.TotalMinutes < 1) return "now";
            if (ago.TotalMinutes < 60) return $"{(int)ago.TotalMinutes} min";
            if (At.Date == DateTime.Today) return At.ToString("h:mm tt");
            return At.Date == DateTime.Today.AddDays(-1) ? At.ToString("h:mm tt") : At.ToString("dd MMM");
        }
    }
    public string Glyph
    {
        get
        {
            var t = Title.ToLowerInvariant();
            if (t.Contains("reject") || t.Contains("declined") || t.Contains("correct") || t.Contains("not answering")) return "\uE7BA";
            if (t.Contains("payment") || t.Contains("paid")) return "\uE8C7";
            if (t.Contains("approved") || t.Contains("ok") || t.Contains("completed") || t.Contains("verified")) return "\uE73E";
            if (t.Contains("sublimation") || t.Contains("new order") || t.Contains("order to")) return "\uE7B8";
            if (t.Contains("server") || t.Contains("file")) return "\uE8B7";
            return "\uEA8F";
        }
    }
    public bool CanOpen => OrderId != null || Section != null;
    public void Touch() { OnPropertyChanged(nameof(TimeText)); OnPropertyChanged(nameof(RemindText)); }
    /// <summary>v0.7.4 orders, approvals, payments, tasks or other (filter chips, muted pop-ups).</summary>
    public string Kind => NoticeKinds.Of(Title, Text);
    private DateTime? _remindAt;
    /// <summary>v0.7.4 "Remind me in 1 hour": it comes back unread at this time.</summary>
    public DateTime? RemindAt { get => _remindAt; set { if (Set(ref _remindAt, value)) { OnPropertyChanged(nameof(IsSnoozed)); OnPropertyChanged(nameof(RemindText)); } } }
    public bool IsSnoozed => _remindAt != null;
    public string RemindText => _remindAt is { } t ? "Reminds you at " + t.ToString("h:mm tt") : "";
    // v0.7.3 the order's picture, like the pop-up notifications
    private ImageSource? _preview;
    public ImageSource? Preview { get => _preview; set { if (Set(ref _preview, value)) { OnPropertyChanged(nameof(HasPreview)); OnPropertyChanged(nameof(NoPreview)); } } }
    public bool HasPreview => _preview != null;
    public bool NoPreview => _preview == null;
    /// <summary>The picture was looked for (found or not).</summary>
    internal bool PreviewTried { get; set; }
}

/// <summary>A search result in the top bar.</summary>
public sealed record SearchHit(string Kind, string Title, string Sub, string Glyph, object Target);

/// <summary>
/// v0.6 shell: side bar (collapsible), the new sections, day / night mode, the connection ring around the profile picture,
/// the bell (recent notifications), the search box and the 12-hour sign-in rule.
/// </summary>
public partial class MainViewModel
{
    private bool _sideCollapsed = UiPrefs.Instance.SideCollapsed, _searchOpen, _noticesOpen;
    private string _conn = "offline", _search = "";
    private int _unseenNotices;
    private DispatcherTimer? _topSearchTimer, _sessionTimer;
    private Action? _themeChanged;
    private ICommand? _toggleSideCmd, _themeCmd, _openHitCmd, _noticesCmd;
    private string _noticeFilter = "all";
    private bool _noticeSettings;
    private DispatcherTimer? _remindTimer;

    /// <summary>The sync details (shown in the profile, not in the bar any more).</summary>
    public static string ConnectionText { get; private set; } = "";

    // ------------------------------------------------------------------ side bar
    public bool IsSideCollapsed
    {
        get => _sideCollapsed || _narrowFold;
        set
        {
            if (_narrowFold && !value) { _narrowFold = false; _narrowOpened = true; OnPropertyChanged(); return; }   // opened by hand on a small window
            if (Set(ref _sideCollapsed, value)) { UiPrefs.Instance.SideCollapsed = value; UiPrefs.Instance.Save(); }
        }
    }
    public ICommand ToggleSideCommand => _toggleSideCmd ??= new RelayCommand(_ => IsSideCollapsed = !IsSideCollapsed);

    // v0.6.5 a small window (under 1180 wide) folds the side bar to icons by itself, without changing the saved choice
    private bool _narrowFold, _narrowOpened;
    public void SetNarrow(bool narrow)
    {
        if (!narrow) _narrowOpened = false;
        bool fold = narrow && !_narrowOpened;
        if (fold == _narrowFold) return;
        _narrowFold = fold;
        OnPropertyChanged(nameof(IsSideCollapsed));
    }

    // ------------------------------------------------------------------ day / night
    public bool IsNight
    {
        get => ShellTheme.IsDark;
        set { ThemeRipple.Switch(value, System.Windows.Application.Current?.MainWindow); UiPrefs.Instance.NightMode = value; UiPrefs.Instance.Save(); OnPropertyChanged(); OnPropertyChanged(nameof(ThemeGlyph)); }
    }
    public string ThemeGlyph => ShellTheme.IsDark ? "" : "";     // sun in the night mode, moon in the day mode
    public ICommand ToggleThemeCommand => _themeCmd ??= new RelayCommand(_ => IsNight = !IsNight);

    // ------------------------------------------------------------------ new sections
    public bool CanSeeReports => Services.Features.On("reports") && AppSession.User is { Active: true } u && (u.IsAdmin || u.Department == "owner" || u.CanFinanceCheck);
    public bool CanSeeTasks => Services.Features.On("tasks") && AppSession.User is { Active: true };
    public bool CanSeeCalendar => Services.Features.On("calendar") && AppSession.User is { Active: true } u && (u.IsAdmin || u.SeesProgress || u.SeesSheets || u.Department == "owner");
    public bool CanSeeProducts => Services.Features.On("products") && (CanSeeQuotes || CanSeeReports);
    public bool CanSeeCustomers => Services.Features.On("customers") && (CanUseCustomers || CanSeeReports);
    public bool IsOwner => AppSession.User?.Department == "owner";

    public bool IsCustomersSection { get => _section == AppSection.Customers; set { if (value) Section = AppSection.Customers; else OnPropertyChanged(); } }
    public bool IsReportsSection { get => _section == AppSection.Reports; set { if (value) Section = AppSection.Reports; else OnPropertyChanged(); } }
    public bool IsTasksSection { get => _section == AppSection.Tasks; set { if (value) Section = AppSection.Tasks; else OnPropertyChanged(); } }
    public bool IsCalendarSection { get => _section == AppSection.Calendar; set { if (value) Section = AppSection.Calendar; else OnPropertyChanged(); } }
    /// <summary>v0.6.14 a department employee sees "My work" (their section's orders) instead of the factory overview.</summary>
    public string BuildBrainNavText => AppSession.User?.IsDeptWorker == true ? "My work" : "Build Brain";
    public string BuildBrainNavTip => AppSession.User?.IsDeptWorker == true ? "My work" : "Build Brain";
    /// <summary>v0.7 Build Brain is for the Admin only (the calendar and order progress stay for everyone who had them).</summary>
    public bool CanSeeBuildBrain => Services.Features.On("buildbrain") && AppSession.User is { Active: true, IsAdmin: true };
    public bool IsBuildBrainSection { get => _section == AppSection.BuildBrain; set { if (value) Section = AppSection.BuildBrain; else OnPropertyChanged(); } }
    public bool IsProductsSection { get => _section == AppSection.Products; set { if (value) Section = AppSection.Products; else OnPropertyChanged(); } }

    public ReportsViewModel Reports { get; } = new();
    public TasksViewModel Tasks { get; } = new();
    public CalendarViewModel Calendar { get; } = new();
    public CustomersViewModel CustomersPage { get; } = new();
    public ProductsViewModel Products { get; } = new();

    /// <summary>Connects the v0.6 parts (called once from the constructor).</summary>
    private void WireV06()
    {
        Calendar.Orders = () => CanSeeProgress ? Progress.AllRows : Mine.Select(m => m.Row);
        Calendar.TaskRows = () => Tasks.All.Select(t => t.Row);
        // v0.6.13 Build Brain: the calendar is its workload heatmap; a day opens its department breakdown
        Calendar.DayOpened = day =>
        {
            if (BuildBrainService.Instance.Plan is { } plan)
                Views.BuildBrainDayWindow.Show(System.Windows.Application.Current.MainWindow, new BbDayViewModel(plan, day, Calendar.DeptFilter, id => _ = OpenProgressByIdAsync(id)));
            else _ = BuildBrainService.Instance.RefreshAsync();
        };
        Calendar.OpenOrder = id => _ = OpenProgressByIdAsync(id);
        BuildBrain.OpenOrder = id => _ = OpenProgressByIdAsync(id);
        BuildBrain.OpenDay = day => Calendar.DayOpened?.Invoke(day);
        BuildBrainService.Instance.Changed += () =>
        {
            Calendar.Rebuild();
            if (Calendar.Selected is { } sel) Calendar.Select(sel.Date);
            BuildBrain.Refresh();
        };
        Tasks.NewForMe += t => Toast(t.Important ? "Important task" : "New task", $"{t.CreatedByName}: {t.Title}" + (t.OrderNumber.Length > 0 ? $" (#{t.OrderNumber})" : ""),
                                     t.Important ? StatusBrushes.Red : StatusBrushes.Amber);
        Reports.OpenOrder = (id, number) => _ = ViewOrderByIdAsync(id);
        Reports.Performance.OpenOrder = (id, number) => _ = ViewOrderByIdAsync(id);
        // v0.6.14 Financial reports: a double-click opens the order's payments (where Finance acts)
        Reports.Financial.OpenOrder = (id, title) => Views.PaymentsWindow.ShowFor(System.Windows.Application.Current?.MainWindow, id, title);
        Reports.OpenCustomer = name => { Section = AppSection.Customers; CustomersPage.Select(name); };
        CustomersPage.OpenOrder = r => _ = ViewOrderAsync(r);
        CustomersPage.DeleteOrder = DeleteOrderAsync;
        Progress.Updated += () =>
        {
            // v0.6.13 an order added / changed / cancelled or a stage done → Build Brain plans again (only when something changed)
            var sig = string.Join("|", Progress.AllRows.Select(r => $"{r.Id}:{r.UpdatedAt.Ticks}:{r.CurrentStage}:{r.ProductionStatus}:{r.DeliveryDateText}"));
            if (sig != _bbSignature) { _bbSignature = sig; BuildBrainService.Instance.RequestRefresh(); }
            Calendar.Rebuild(); Calendar.RefreshDay();                           // 1.0.3 the list under the calendar follows the chosen day
            OnPropertyChanged(nameof(ActiveOrders)); OnPropertyChanged(nameof(DeliveringToday)); OnPropertyChanged(nameof(DeliveringTodayCount));
            CheckForgottenOrders();                                             // v0.7.1 old orders not marked done
        };
        _themeChanged = () => { OnPropertyChanged(nameof(IsNight)); OnPropertyChanged(nameof(ThemeGlyph)); };
        ShellTheme.Changed += _themeChanged;
    }

    private string _bbSignature = "";
    /// <summary>v0.6.13 Build Brain section (production intelligence).</summary>
    public BuildBrainViewModel BuildBrain { get; } = new();

    /// <summary>Opens an order's Order Progress details (from Build Brain).</summary>
    public async Task OpenProgressByIdAsync(string id)
    {
        var row = Progress.AllRows.FirstOrDefault(r => r.Id == id);
        if (row == null) try { row = await PromoApi.Instance.OrderHeaderAsync(id); } catch (CloudException) { }
        if (row != null) OpenDetail(row);
    }

    /// <summary>v0.6.14 a department employee's Home lists the orders of their own sections.</summary>
    public string ActiveOrdersTitle => AppSession.User?.IsDeptWorker == true ? "My orders - most urgent first" : "Active orders";
    /// <summary>The Home "Active orders" rows: the most urgent orders in production.</summary>
    public IEnumerable<ProgressItem> ActiveOrders =>
        Progress.AllRows.Where(r => !r.IsCompleted && (AppSession.User == null || AppSession.User.IsRelevant(r))).Select(r => new ProgressItem(r, AppSession.User, DateTime.Today))
            .OrderBy(i => i.Health == OrderHealth.Delayed ? 0 : 1).ThenBy(i => i.Row.DeliveryDate ?? DateTime.MaxValue).Take(8);

    /// <summary>Orders to deliver today (Home, right panel).</summary>
    public List<ProgressItem> DeliveringToday => Calendar.OrdersOn(DateTime.Today);
    public int DeliveringTodayCount => DeliveringToday.Count;

    /// <summary>Called by the Section setter: what each new section loads when it opens.</summary>
    private void OnSectionShown(AppSection s)
    {
        foreach (var n in new[] { nameof(IsCustomersSection), nameof(IsReportsSection), nameof(IsTasksSection), nameof(IsCalendarSection), nameof(IsBuildBrainSection), nameof(IsProductsSection), nameof(IsApprovalsSection), nameof(SectionTitle) })
            OnPropertyChanged(n);
        // v0.6.4: switching back to a section shows what it already has; its data is loaded again only when it is a little old
        // (the sections that change often are kept up to date by the background sync anyway)
        switch (s)
        {
            case AppSection.Reports: if (Stale("reports", 90)) _ = Reports.LoadAsync(); break;
            case AppSection.Tasks: if (Stale("tasks", 30)) _ = Tasks.LoadAsync(); break;
            case AppSection.Calendar: if (Stale("calendar", 120)) _ = Calendar.LoadAsync(); break;
            case AppSection.BuildBrain: BuildBrain.Refresh(); _ = BuildBrainService.Instance.EnsureAsync(60); break;
            case AppSection.Customers: if (Stale("customers", 120)) _ = CustomersPage.LoadAsync(); break;
            case AppSection.Products: if (Stale("products", 120)) _ = Products.LoadAsync(); break;
            case AppSection.Approvals: _ = LoadApprovalsAsync(); break;
        }
    }

    // ------------------------------------------------------------------ v0.6.4 no repeated loading
    private readonly Dictionary<string, DateTime> _loadedAt = new();

    /// <summary>True (and remembered as "loading now") when <paramref name="key"/> was not loaded in the last <paramref name="seconds"/>.</summary>
    internal bool Stale(string key, int seconds)
    {
        var now = DateTime.UtcNow;
        if (_loadedAt.TryGetValue(key, out var at) && now - at < TimeSpan.FromSeconds(seconds)) return false;
        _loadedAt[key] = now;
        return true;
    }

    /// <summary>Something changed the data (e.g. a payment was added): the next visit loads it again.</summary>
    internal void MarkStale(params string[] keys) { foreach (var k in keys) _loadedAt.Remove(k); }

    // ------------------------------------------------------------------ v0.6.4 background sync pace
    private DateTime _lastSync = DateTime.MinValue;
    private bool _active = true, _minimised;

    /// <summary>
    /// The window tells how it is used: in front = every 10 s, behind other programs (Photoshop, Illustrator...) = every 30 s,
    /// minimised = every 60 s. Coming back to the front syncs at once when the last sync is older than 10 s.
    /// </summary>
    public void SetPace(bool active, bool minimised)
    {
        _active = active; _minimised = minimised;
        var every = minimised ? TimeSpan.FromSeconds(60) : active ? TimeSpan.FromSeconds(10) : TimeSpan.FromSeconds(30);
        if (_timer.Interval != every) _timer.Interval = every;
        if (active && !minimised && AppSession.IsOnline && DateTime.UtcNow - _lastSync > TimeSpan.FromSeconds(10)) _ = RefreshAsync(quiet: true);
    }

    private AppSection CheckSection(AppSection value) => value switch
    {
        AppSection.Reports when !CanSeeReports => AppSection.Home,
        AppSection.Customers when !CanSeeCustomers => AppSection.Home,
        AppSection.Calendar when !CanSeeCalendar => AppSection.Home,
        AppSection.BuildBrain when !CanSeeBuildBrain => AppSection.Home,
        AppSection.Products when !CanSeeProducts => AppSection.Home,
        AppSection.Approvals when !CanSeeApprovals => AppSection.Home,
        _ => value,
    };

    public string SectionTitle => _section switch
    {
        AppSection.Home => "Home", AppSection.Sheets => "Orders", AppSection.Progress => "Active orders", AppSection.Quotes => "Quotations",
        AppSection.Payments => "Payments", AppSection.Finance => "Finance check", AppSection.Customers => "Customers", AppSection.Reports => "Reports",
        AppSection.Tasks => "Tasks", AppSection.Calendar => "Calendar", AppSection.BuildBrain => BuildBrainNavText, AppSection.Products => "Products",
        AppSection.Approvals => "Approvals", _ => "",
    };

    // ------------------------------------------------------------------ connection ring around the profile picture
    /// <summary>"online" (green), "server" (purple: online, company server offline), "waiting" (yellow: files not on the server yet), "offline" (red).</summary>
    public string ConnState { get => _conn; private set { if (Set(ref _conn, value)) { OnPropertyChanged(nameof(RingBrush)); OnPropertyChanged(nameof(ConnTip)); } } }
    public Brush RingBrush => _conn switch
    {
        "online" => Frozen("#3FB950"), "server" => Frozen("#A371F7"), "waiting" => Frozen("#F5B841"), _ => Frozen("#F85149"),
    };
    public string ConnTip => _conn switch
    {
        "online" => "Online - everything is synced",
        "server" => "Online - the company server is not reachable (files wait on this PC)",
        "waiting" => "Online - files are waiting to go to the company server",
        _ => "Offline - working on this PC only",
    } + (ConnectionText.Length > 0 ? "\n" + ConnectionText : "");

    private static Brush Frozen(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }

    /// <summary>After every sync: the ring colour and the details for the profile.</summary>
    private void UpdateConnection(bool online)
    {
        ConnectionText = SyncText;
        if (!online || !AppSession.IsOnline) { ConnState = "offline"; return; }
        if (FileStore.ServerOnline == false) ConnState = "server";
        else if (FileStore.OutboxCount > 0) ConnState = "waiting";
        else ConnState = "online";
        OnPropertyChanged(nameof(ConnTip));
    }

    // ------------------------------------------------------------------ bell: recent notifications
    public ObservableCollection<NoticeItem> Notices { get; } = new();
    public int UnseenNotices { get => _unseenNotices; private set { if (Set(ref _unseenNotices, value)) OnPropertyChanged(nameof(HasUnseenNotices)); } }
    public bool HasUnseenNotices => _unseenNotices > 0;
    public bool HasNotices => Notices.Count > 0;
    /// <summary>v0.6.15 / v0.7.4 opening the bell clears the red count (seen); the messages stay unread until opened or marked read.</summary>
    public bool NoticesOpen
    {
        get => _noticesOpen;
        set
        {
            if (!Set(ref _noticesOpen, value)) return;
            foreach (var n in Notices) n.Touch();
            if (value)
            {
                _ = LoadNoticePreviewsAsync();                    // v0.7.3 order pictures in the list
                NoticeStore.LastOpened = DateTime.Now;
                RefreshNoticeView(); RaisePause();
            }
            else NoticeSettingsOpen = false;
            UnseenNotices = CountUnseen();
            CommandManager.InvalidateRequerySuggested();
        }
    }
    private int CountUnseen() => _noticesOpen ? 0 : Notices.Count(n => n.Unread && !n.IsSnoozed && n.At > NoticeStore.LastOpened);

    // ------------------------------------------------------------------ v0.7.4 the upgraded bell: filters, unread, remind later, pause, settings
    /// <summary>The list as shown: the chosen filter (All, Unread or a kind), grouped Today / Yesterday / Earlier.</summary>
    public ObservableCollection<NoticeItem> NoticesView { get; } = new();
    public ObservableCollection<NoticeChip> NoticeChips { get; } = new();
    public bool HasNoticesView => NoticesView.Count > 0;
    public int UnreadNotices => Notices.Count(n => n.Unread);
    public bool HasUnreadNotices => UnreadNotices > 0;
    public string UnreadText => UnreadNotices == 0 ? "" : $"{UnreadNotices} unread";
    public string NoticeFilter { get => _noticeFilter; set { if (Set(ref _noticeFilter, value ?? "all")) RefreshNoticeView(); } }
    public string EmptyNoticesTitle => !HasNotices ? "You're all caught up" : _noticeFilter == "unread" ? "No unread messages" : "Nothing here";
    public string EmptyNoticesText => !HasNotices ? "New messages about your orders show here." : _noticeFilter == "unread" ? "Everything is read."
        : "No " + NoticeKinds.NameOf(_noticeFilter).ToLowerInvariant() + " messages yet.";

    private void RefreshNoticeView()
    {
        var want = Notices.Where(n => _noticeFilter switch { "all" => true, "unread" => n.Unread, var k => n.Kind == k }).ToList();
        if (!want.SequenceEqual(NoticesView)) { NoticesView.Clear(); foreach (var n in want) NoticesView.Add(n); }
        string last = "";
        foreach (var n in NoticesView) { n.GroupHeader = n.Group != last ? n.Group : ""; last = n.Group; }
        // chips: All, Unread, and each kind that has messages (with its count)
        var chips = new List<NoticeChip> { new(this, "all", "All", Notices.Count), new(this, "unread", "Unread", UnreadNotices) };
        foreach (var (key, name, _) in NoticeKinds.All)
        {
            int c = Notices.Count(n => n.Kind == key);
            if (c > 0) chips.Add(new(this, key, name, c));
        }
        if (_noticeFilter != "all" && chips.All(c => c.Key != _noticeFilter)) { _noticeFilter = "all"; OnPropertyChanged(nameof(NoticeFilter)); RefreshNoticeView(); return; }
        NoticeChips.Clear(); foreach (var c in chips) NoticeChips.Add(c);
        foreach (var n in new[] { nameof(HasNoticesView), nameof(UnreadNotices), nameof(HasUnreadNotices), nameof(UnreadText), nameof(EmptyNoticesTitle), nameof(EmptyNoticesText), nameof(HasNotices) })
            OnPropertyChanged(n);
    }

    public ICommand ToggleReadCommand => _toggleReadCmd ??= new RelayCommand(p =>
    {
        if (p is not NoticeItem n) return;
        n.Read = !n.Read; SaveNotices(); RefreshNoticeView(); UnseenNotices = CountUnseen();
    });
    public ICommand RemoveNoticeCommand => _removeNoticeCmd ??= new RelayCommand(p =>
    {
        if (p is not NoticeItem n) return;
        Notices.Remove(n); SaveNotices(); RefreshNoticeView(); UnseenNotices = CountUnseen();
    });
    /// <summary>"Remind me in 1 hour": the message goes quiet and comes back unread (with a pop-up) an hour later.</summary>
    public ICommand RemindLaterCommand => _remindCmd ??= new RelayCommand(p =>
    {
        if (p is not NoticeItem n) return;
        n.RemindAt = n.IsSnoozed ? null : DateTime.Now.AddHours(1);
        if (n.IsSnoozed) n.Read = true;
        SaveNotices(); RefreshNoticeView(); UnseenNotices = CountUnseen();
        EnsureRemindTimer();
    });

    /// <summary>Brings back the messages whose reminder time has come.</summary>
    internal void CheckReminders(DateTime now)
    {
        var due = Notices.Where(n => n.RemindAt is { } t && t <= now).ToList();
        if (due.Count == 0) return;
        foreach (var n in due)
        {
            n.RemindAt = null; n.Read = false;
            Notices.Move(Notices.IndexOf(n), 0);
            if (Notifier.MayPopUp(n.Title, n.Text)) ShowToastOnly(new ToastItem("Reminder: " + n.Title, n.Text, n.Accent) { Section = n.Section });
        }
        Notifier.PlaySound();
        SaveNotices(); RefreshNoticeView(); UnseenNotices = CountUnseen();
    }

    private void EnsureRemindTimer()
    {
        if (_remindTimer != null) return;
        _remindTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _remindTimer.Tick += (_, _) => { CheckReminders(DateTime.Now); RaisePause(); };
        _remindTimer.Start();
    }

    // ---- pause (do not disturb), sound, and which kinds pop up
    public bool IsPaused => Notifier.Paused;
    public string PausedText => Notifier.PausedUntil is { } t
        ? "Pop-ups paused until " + (t.Date == DateTime.Today ? t.ToString("h:mm tt") : t.ToString("ddd h:mm tt")) : "";
    /// <summary>30, 60, 120 (minutes), "tomorrow", or "0" to resume.</summary>
    public ICommand PauseNoticesCommand => _pauseCmd ??= new RelayCommand(p =>
    {
        var arg = p as string ?? "0";
        TimeSpan? span = arg switch { "tomorrow" => Notifier.UntilTomorrow(), _ when int.TryParse(arg, out var m) && m > 0 => TimeSpan.FromMinutes(m), _ => null };
        Notifier.PauseFor(span);
        if (Notifier.Paused) foreach (var t in Toasts.ToList()) Toasts.Remove(t);
        RaisePause();
    });
    private void RaisePause() { OnPropertyChanged(nameof(IsPaused)); OnPropertyChanged(nameof(PausedText)); }
    public bool SoundOn { get => Notifier.Sound; set { Notifier.Sound = value; OnPropertyChanged(); } }
    public bool PopupsOn { get => Notifier.Enabled; set { Notifier.Enabled = value; OnPropertyChanged(); } }
    public bool NoticeSettingsOpen { get => _noticeSettings; set { if (Set(ref _noticeSettings, value) && value) { foreach (var k in NoticeKindSettings) k.Raise(); OnPropertyChanged(nameof(SoundOn)); OnPropertyChanged(nameof(PopupsOn)); OnPropertyChanged(nameof(NoticeSeconds)); } } }
    public ICommand ToggleNoticeSettingsCommand => _noticeSettingsCmd ??= new RelayCommand(_ => NoticeSettingsOpen = !NoticeSettingsOpen);
    public IReadOnlyList<NoticeKindSetting> NoticeKindSettings => _kindSettings ??= NoticeKinds.All.Select(k => new NoticeKindSetting(k.Key, k.Name, k.Glyph)).ToList();
    private List<NoticeKindSetting>? _kindSettings;
    public int[] NoticeSecondChoices { get; } = { 5, 10, 15, 20, 30 };
    public int NoticeSeconds { get => Notifier.Seconds; set { Notifier.Seconds = value; OnPropertyChanged(); } }
    private ICommand? _toggleReadCmd, _removeNoticeCmd, _remindCmd, _pauseCmd, _noticeSettingsCmd;

    public ICommand ToggleNoticesCommand => _noticesCmd ??= new RelayCommand(_ => NoticesOpen = !NoticesOpen);
    public ICommand MarkAllReadCommand => _markAllCmd ??= new RelayCommand(_ => MarkAllNoticesRead(), _ => Notices.Any(n => n.Unread));
    public ICommand ClearNoticesCommand => _clearNoticesCmd ??= new RelayCommand(async _ =>
    {
        Notices.Clear(); SaveNotices(); UnseenNotices = 0; OnPropertyChanged(nameof(HasNotices)); RefreshNoticeView();
        // the server's unread messages are marked read too, so they never pop up again on any PC
        if (AppSession.User is { } me && AppSession.IsOnline)
        {
            try { var ids = (await PromoApi.Instance.UnreadAsync(me.Id)).Select(e => e.Id).ToList(); if (ids.Count > 0) await PromoApi.Instance.MarkReadAsync(ids); foreach (var m in Mine) m.HasUnread = false; OnPropertyChanged(nameof(MineUnread)); }
            catch (CloudException) { }
        }
    }, _ => Notices.Count > 0);
    /// <summary>v0.7.3 a notice about an order opens the order's preview card (picture, details, where it is) with buttons for
    /// Order progress, the order sheet and the details; other notices open their section as before.</summary>
    public ICommand OpenNoticeCommand => _openNoticeCmd ??= new RelayCommand(async p =>
    {
        if (p is not NoticeItem n) return;
        n.Read = true; n.RemindAt = null; SaveNotices();
        NoticesOpen = false;
        RefreshNoticeView();
        if (n.OrderId is { Length: > 0 } id)
        {
            OrderRow? row = FindKnownRow(id);
            if (row == null) { try { row = await PromoApi.Instance.OrderHeaderAsync(id); } catch (CloudException) { } }
            if (row != null) { ShowPreviewCard(row, n.Preview); return; }
        }
        if (n.Section is { } sec) Section = sec;
        if (n.OrderId is { Length: > 0 } oid)
        {
            if (n.Section is AppSection.Sheets or AppSection.Finance) await OpenOrderByIdAsync(oid, false);
            else if (n.Section is AppSection.Progress) await OpenProgressByIdAsync(oid);
        }
    });

    /// <summary>v0.7.3 the order preview card: Order progress · Order sheet · Details.</summary>
    internal void ShowPreviewCard(OrderRow row, ImageSource? picture)
    {
        var card = new Views.OrderPreviewWindow(row, picture,
            progress: CanSeeProgress && row.Status == "approved" && !row.FinanceHold ? () => _ = OpenProgressByIdAsync(row.Id) : null,
            sheet: CanSeeSheets ? () => _ = OpenOrderByIdAsync(row.Id, false) : null,
            details: row.Status == "approved" ? () => OpenDetail(row) : null);
        card.ShowNear(System.Windows.Application.Current?.MainWindow);
    }

    /// <summary>An order this PC already has in one of its lists (no request needed).</summary>
    private OrderRow? FindKnownRow(string id)
    {
        if (_approvedCache.TryGetValue(id, out var r)) return r;
        foreach (var list in new[] { Incoming, IncomingAtFinance, WaitingFinance, Approved })
            if (list.FirstOrDefault(i => i.Id == id) is { } item) return item.Row;
        return null;
    }

    private async Task LoadNoticePreviewsAsync()
    {
        var want = Notices.Where(n => n.OrderId is { Length: > 0 } && !n.PreviewTried).Take(30).ToList();
        if (want.Count == 0 || !AppSession.IsOnline) return;
        var hashes = new Dictionary<NoticeItem, string>();
        int asked = 0;
        foreach (var n in want)
        {
            n.PreviewTried = true;
            var row = FindKnownRow(n.OrderId!);
            if (row == null && asked++ < 12) { try { row = await PromoApi.Instance.OrderHeaderAsync(n.OrderId!); } catch (CloudException) { } }
            if (row?.Preview is { Length: > 0 } h) hashes[n] = h;
        }
        if (hashes.Count == 0) return;
        try
        {
            var imgs = await AssetStore.LoadThumbsAsync(hashes.Values.Distinct(), 120);
            foreach (var (n, h) in hashes) if (imgs.TryGetValue(h, out var img)) n.Preview = img;
        }
        catch (Exception) { /* the icon stays */ }
    }
    private ICommand? _markAllCmd, _clearNoticesCmd, _openNoticeCmd;

    private void MarkAllNoticesRead()
    {
        if (!Notices.Any(n => n.Unread)) return;
        foreach (var n in Notices) n.Read = true;
        SaveNotices();
        UnseenNotices = 0;
        RefreshNoticeView();
    }

    private void Remember(string title, string text, Brush accent, string? orderId = null, AppSection? section = null)
    {
        Notices.Insert(0, new NoticeItem(title, text, accent, DateTime.Now) { OrderId = orderId, Section = section, Read = _noticesOpen });
        while (Notices.Count > 60) Notices.RemoveAt(Notices.Count - 1);
        Regroup();
        SaveNotices();
        UnseenNotices = CountUnseen();
        OnPropertyChanged(nameof(HasNotices));
        RefreshNoticeView();
        CommandManager.InvalidateRequerySuggested();
    }

    private void Regroup()
    {
        string last = "";
        foreach (var n in Notices) { n.GroupHeader = n.Group != last ? n.Group : ""; last = n.Group; }
    }

    /// <summary>The bell's list of this user from this PC (at sign-in).</summary>
    private void LoadNotices()
    {
        if (AppSession.User is not { } me) return;
        NoticeStore.Load(me.Id);
        Notices.Clear();
        foreach (var s in NoticeStore.Items)
        {
            Brush accent;
            try { accent = (Brush)new BrushConverter().ConvertFromString(s.Accent)!; } catch { accent = StatusBrushes.Green; }
            Notices.Add(new NoticeItem(s.Title, s.Text, accent, s.At)
                { OrderId = s.OrderId, Section = Enum.TryParse<AppSection>(s.Section, out var sec) ? sec : null, Read = s.Read, RemindAt = s.RemindAt });
        }
        Regroup();
        UnseenNotices = CountUnseen();
        OnPropertyChanged(nameof(HasNotices));
        RefreshNoticeView();
        EnsureRemindTimer();                           // v0.7.4 reminders, and the bell's moon when a pause ends
    }

    private void SaveNotices() => NoticeStore.Put(Notices.Select(n => new NoticeStore.Saved
    {
        Title = n.Title, Text = n.Text, Accent = n.Accent is SolidColorBrush b ? b.Color.ToString() : "#22C55E", At = n.At,
        OrderId = n.OrderId, Section = n.Section?.ToString(), Read = n.Read, RemindAt = n.RemindAt,
    }));

    // ------------------------------------------------------------------ search (orders, quotations, customers, tasks)
    public ObservableCollection<SearchHit> SearchHits { get; } = new();
    public bool SearchOpen { get => _searchOpen; set => Set(ref _searchOpen, value); }
    public string SearchText
    {
        get => _search;
        set
        {
            if (!Set(ref _search, value ?? "")) return;
            _topSearchTimer ??= NewTimer(TimeSpan.FromMilliseconds(320), async () => await SearchAsync());
            _topSearchTimer.Stop(); _topSearchTimer.Start();
        }
    }

    private static DispatcherTimer NewTimer(TimeSpan every, Func<Task> run)
    {
        var t = new DispatcherTimer { Interval = every };
        t.Tick += async (_, _) => { t.Stop(); await run(); };
        return t;
    }

    private async Task SearchAsync()
    {
        var text = _search.Trim();
        SearchHits.Clear();
        if (text.Length < 2) { SearchOpen = false; return; }
        if (AppSession.IsOnline)
        {
            try
            {
                foreach (var r in await PromoApi.Instance.SearchOrdersAsync(text, 8))
                    SearchHits.Add(new SearchHit("Order", $"#{r.OrderNumber}  {r.OrderName}".Trim(), $"{r.Customer} · {StatusName(r)}", "", r));
                if (CanSeeQuotes)
                    foreach (var q in (await PromoApi.Instance.QuotationsAsync(text, 4)))
                        SearchHits.Add(new SearchHit("Quotation", $"{q.QuoteNo}  {q.Customer}", q.Title, "", q));
            }
            catch (CloudException) { }
        }
        foreach (var c in CustomerStore.All.Where(c => c.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || c.Phone.Contains(text)).Take(4))
            SearchHits.Add(new SearchHit("Customer", c.Name, c.Phone, "", c));
        foreach (var t in Tasks.All.Where(t => t.Row.Title.Contains(text, StringComparison.OrdinalIgnoreCase)).Take(3))
            SearchHits.Add(new SearchHit("Task", t.Row.Title, t.Row.ToText, "", t));
        SearchOpen = SearchHits.Count > 0 || text.Length >= 2;
    }

    private static string StatusName(OrderRow r) => r.Status switch
    {
        "approved" => r.ProductionStatus == "completed" ? "Completed" : "In production",
        "submitted" => r.FinanceStatus == "pending" ? "At Finance" : "Waiting for the Order Clerk",
        "declined" => "Declined", "draft" => "Draft", _ => r.Status,
    };

    public ICommand OpenHitCommand => _openHitCmd ??= new RelayCommand(async p =>
    {
        SearchOpen = false;
        switch ((p as SearchHit)?.Target)
        {
            case OrderRow r: await ViewOrderAsync(r); break;
            case QuotationRow q: Section = AppSection.Quotes; await Quotes.OpenAsync(q.Id); break;
            case CustomerRow c: Section = AppSection.Customers; CustomersPage.Select(c.Name); break;
            case TaskItem: Section = AppSection.Tasks; break;
        }
    });

    // ------------------------------------------------------------------ v0.6 "View" opens the order in PromoSys (not the PDF)
    /// <summary>
    /// Shows an order as the software sheet (read-only): people with Order Sheets get it as a tab, everyone else in a sheet
    /// window. The PDF stays the backup / history copy (Open PDF).
    /// </summary>
    public async Task ViewOrderAsync(OrderRow row)
    {
        if (row.Id.Length == 0) return;
        if (!_opening.Add(row.Id)) return;
        System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.AppStarting;
        try
        {
            if (CanSeeSheets)
            {
                Section = AppSection.Sheets; ShowApproved = false;
                if (SelectExisting(row.Id)) return;
                var mode = _marketingLayout ? SheetMode.Marketing : SheetMode.ClerkReview;
                var o = await LoadOrderAsync(row.Id, mode);
                if (o == null) return;
                if (SelectExisting(row.Id)) { o.Detach(); return; }
                if (!(mode == SheetMode.Marketing && row.Status is "draft" or "declined")) o.SetEditable(false);
                Tabs.Add(o); SelectedTab = o;
            }
            else
            {
                var o = await LoadOrderAsync(row.Id, SheetMode.ClerkReview);
                if (o == null) return;
                o.SetEditable(false);
                Views.OrderSheetWindow.Show(o, row);
            }
        }
        catch (CloudException ex)
        {
            // the sheet cannot be loaded (very old order / server unreachable): the PDF copy is the fallback
            if (row.PdfPath is { Length: > 0 }) Views.OrderViewWindow.Show(row);
            else System.Windows.MessageBox.Show(System.Windows.Application.Current.MainWindow, ex.Message, AppInfo.ProductName);
        }
        finally { _opening.Remove(row.Id); System.Windows.Input.Mouse.OverrideCursor = null; }
    }

    /// <summary>Opens an order known only by its id (reports, customers, tasks).</summary>
    public async Task ViewOrderByIdAsync(string id)
    {
        try { if (await PromoApi.Instance.OrderAsync(id) is { } r) await ViewOrderAsync(r); }
        catch (CloudException ex) { Toast("Order", ex.Message, StatusBrushes.Amber); }
    }

    // ------------------------------------------------------------------ 12-hour sign-in rule
    private void StartSessionWatch()
    {
        if (AppSession.User is not { } me || LoginStore.MayStaySignedIn(me)) return;
        _sessionTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _sessionTimer.Tick += (_, _) =>
        {
            if (AppSession.User is { } u && LoginStore.SessionExpired(u))
            {
                _sessionTimer.Stop();
                SessionEnded?.Invoke(this, "You were signed out after 12 hours. Sign in again with your access code.");
            }
        };
        _sessionTimer.Start();
        if (LoginStore.SessionExpired(me))
            Dispatcher.CurrentDispatcher.BeginInvoke(() => SessionEnded?.Invoke(this, "You were signed out after 12 hours. Sign in again with your access code."));
    }

    // ---------------------------------------------------------------- v0.6.1 declined orders: "Mark as noticed" / "Edit again"
    public sealed record DeclineNotice(CloudOrderItem Item, string Key, string Title, string Reason, bool IsFinance);
    public ObservableCollection<DeclineNotice> DeclineNotices { get; } = new();
    public bool HasDeclineNotices => DeclineNotices.Count > 0;
    private ICommand? _noticeDeclineCmd, _editDeclinedCmd;
    public ICommand NoticeDeclineCommand => _noticeDeclineCmd ??= new RelayCommand(p => { if (p is DeclineNotice n) MarkNoticed(n); });
    public ICommand EditDeclinedCommand => _editDeclinedCmd ??= new RelayCommand(async p =>
    {
        if (p is not DeclineNotice n) return;
        MarkNoticed(n);
        await OpenCloudOrderAsync(n.Item);
    });

    private static string DeclineKey(OrderRow r) => r.Id + "@" + (r.DeclinedAt?.UtcTicks ?? 0);

    private void MarkNoticed(DeclineNotice n)
    {
        UiPrefs.Instance.NoticedDeclines.Add(n.Key);
        // keep the list short: only declined orders still in "my orders"
        var live = Mine.Where(m => m.Row.Status == "declined").Select(m => DeclineKey(m.Row)).ToHashSet();
        UiPrefs.Instance.NoticedDeclines.RemoveWhere(k => !live.Contains(k) && k != n.Key);
        UiPrefs.Instance.Save();
        DeclineNotices.Remove(n);
        OnPropertyChanged(nameof(HasDeclineNotices));
    }

    /// <summary>My declined orders whose message was not marked as noticed yet (newest first).</summary>
    private void UpdateDeclineNotices()
    {
        var noticed = UiPrefs.Instance.NoticedDeclines;
        var want = Mine.Where(m => m.Row.Status == "declined" && !noticed.Contains(DeclineKey(m.Row)))
                       .OrderByDescending(m => m.Row.DeclinedAt).Take(5)
                       .Select(m => new DeclineNotice(m, DeclineKey(m.Row),
                           $"{m.TypeName} order{(m.OrderNumberText.Length > 0 ? " " + m.OrderNumberText : "")}{(m.Row.OrderName.Length > 0 ? " · " + m.Row.OrderName : "")} was declined",
                           m.Row.DeclineReason.StartsWith("Finance:") ? m.Row.DeclineReason[8..].Trim() : m.Row.DeclineReason,
                           m.Row.DeclineReason.StartsWith("Finance:")))
                       .ToList();
        if (want.Select(w => w.Key).SequenceEqual(DeclineNotices.Select(d => d.Key))) return;
        DeclineNotices.Clear();
        foreach (var w in want) DeclineNotices.Add(w);
        OnPropertyChanged(nameof(HasDeclineNotices));
    }

    /// <summary>1.0 a new version is waiting: a small dot on the profile picture (the menu has "Update to …").</summary>
    public bool UpdateReady => UpdateNotice.Available;
    private void OnUpdateNotice() => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(UpdateReady)));
}


/// <summary>v0.7.4 a filter chip in the bell: All, Unread, Orders, Approvals, Payments, Tasks, Other (with the count).</summary>
public sealed class NoticeChip : ObservableObject
{
    private readonly MainViewModel _vm;
    public NoticeChip(MainViewModel vm, string key, string name, int count) { _vm = vm; Key = key; Name = name; Count = count; }
    public string Key { get; }
    public string Name { get; }
    public int Count { get; }
    public string Label => Count > 0 ? $"{Name}  {Count}" : Name;
    public bool IsSelected { get => _vm.NoticeFilter == Key; set { if (value) _vm.NoticeFilter = Key; } }
}

/// <summary>v0.7.4 a kind of message in the bell's settings: does it pop up? (It always goes under the bell.)</summary>
public sealed class NoticeKindSetting : ObservableObject
{
    public NoticeKindSetting(string key, string name, string glyph) { Key = key; Name = name; Glyph = glyph; }
    public string Key { get; }
    public string Name { get; }
    public string Glyph { get; }
    public bool PopsUp { get => !Notifier.IsMuted(Key); set { Notifier.SetMuted(Key, !value); OnPropertyChanged(); } }
    public void Raise() => OnPropertyChanged(nameof(PopsUp));

}
