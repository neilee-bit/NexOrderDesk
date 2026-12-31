using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>
/// v0.5 Home dashboard (what needs attention, quick actions, the company's web links) and the Quotations section.
/// </summary>
public partial class MainViewModel
{
    public const string LinksKey = "links";
    private ICommand? _goCmd, _linkCmd, _editLinksCmd, _customersCmd, _newQuoteCmd;

    public bool CanSeeHome => AppSession.User is { Active: true };
    /// <summary>Quotations: the Admin, Marketing / the Order Clerk (order sheets) and Finance.</summary>
    public bool CanSeeQuotes => Services.Features.On("quotations") && AppSession.User is { Active: true } u && (u.IsAdmin || u.CanUseMarketing || u.CanUseClerk || u.CanFinanceCheck || u.Department == "owner" || AppSession.CanSeeSheets);
    public bool CanUseCustomers => AppSession.User is { Active: true } u && (u.IsAdmin || u.CanUseMarketing || u.CanUseClerk || u.CanFinanceCheck || u.Department == "owner");

    public bool IsHomeSection
    {
        get => _section == AppSection.Home && CanSeeHome;
        set { if (value) Section = AppSection.Home; else OnPropertyChanged(); }
    }
    public bool IsQuotesSection
    {
        get => _section == AppSection.Quotes && CanSeeQuotes;
        set { if (value) Section = AppSection.Quotes; else OnPropertyChanged(); }
    }

    public QuotationsViewModel Quotes { get; } = new();
    public ObservableCollection<QuickLink> QuickLinks { get; } = new();
    public bool HasQuickLinks => QuickLinks.Count > 0;

    public string Greeting => (DateTime.Now.Hour switch { < 12 => "Good morning", < 17 => "Good afternoon", _ => "Good evening" })
                              + (AppSession.User?.DisplayName is { Length: > 0 } n ? ", " + n.Split(' ')[0] : "");
    /// <summary>v0.6.2: "Welcome, Neilee" the first time today on this PC, "Welcome back, Neilee" after that (like before v0.6.1).</summary>
    public string WelcomeText => GreetingFor(AppSession.User?.DisplayName ?? "", _firstToday);
    private readonly bool _firstToday = FirstOpenToday();

    private static bool FirstOpenToday()
    {
        var today = DateTime.Now.ToString("yyyy-MM-dd") + "|" + (AppSession.User?.Id ?? "");
        if (UiPrefs.Instance.LastWelcome == today) return false;
        UiPrefs.Instance.LastWelcome = today; UiPrefs.Instance.Save();
        return true;
    }

    public static string GreetingFor(string displayName, bool firstToday)
    {
        var n = displayName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        var word = firstToday ? "Welcome" : "Welcome back";
        return n.Length > 0 ? $"{word}, {n}" : word;
    }

    // ---- v0.6 quote of the day and shortcut numbers
    private string _quote = DailyQuote.Fallback().Text, _quoteAuthor = "";
    private int _ordersToday, _ordersWeek, _ordersMonth, _quotesMonth;
    private List<OrderRow> _recentOrders = new();
    public string QuoteText { get => _quote; private set => Set(ref _quote, value); }
    public bool HasQuoteAuthor => _quoteAuthor.Length > 0;
    /// <summary>v0.7.1 the welcome in two parts: "Welcome back, " and the first name (shown in the accent colour).</summary>
    public string WelcomeWord => _firstToday ? "Welcome" : "Welcome back";
    public string WelcomeName => (AppSession.User?.DisplayName ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
    public string WelcomeSep => WelcomeName.Length > 0 ? ", " : "";
    public string QuoteAuthor { get => _quoteAuthor; private set { if (Set(ref _quoteAuthor, value)) OnPropertyChanged(nameof(HasQuoteAuthor)); } }
    public int OrdersToday { get => _ordersToday; private set => Set(ref _ordersToday, value); }
    public int OrdersWeek { get => _ordersWeek; private set => Set(ref _ordersWeek, value); }
    public int OrdersMonth { get => _ordersMonth; private set => Set(ref _ordersMonth, value); }
    public int QuotesMonth { get => _quotesMonth; private set => Set(ref _quotesMonth, value); }
    public IReadOnlyList<OrderRow> RecentOrders => _recentOrders;

    private string _quoteSlot = "";
    private DailyLineDto? _personal;
    private DateTime _personalDay;
    private string _lineFrom = "";
    /// <summary>1.0.2 under a personal daily line: who wrote it. 1.0.5: no longer shown to the person (only the Admin sees it, in Daily lines).</summary>
    public string LineFrom { get => _lineFrom; private set { if (Set(ref _lineFrom, value)) OnPropertyChanged(nameof(HasLineFrom)); } }
    public bool HasLineFrom => _lineFrom.Length > 0;
    internal static string PersonalFrom(string by) => "";
    /// <summary>v0.6.1: a new AI line when the part of the day changes (morning, afternoon, evening, night).</summary>
    private async Task RefreshQuoteAsync()
    {
        var key = DailyQuote.SlotKey(DateTime.Now);
        if (key == _quoteSlot) return;
        _quoteSlot = key;
        var (q, a) = await DailyQuote.NowAsync(AppSession.User?.DisplayName.Split(' ').FirstOrDefault() ?? "");
        QuoteText = q; QuoteAuthor = a; LineFrom = "";
        // 1.0.2 a line the Admin wrote for this person (one a day, in turn) takes the place of the general line (1.0.5: without the writer's name)
        if (AppSession.IsOnline && _personalDay != DateTime.Today)
        {
            try { _personal = await PromoApi.Instance.MyDailyLineAsync(); } catch { _personal = null; }
            _personalDay = DateTime.Today;
        }
        if (_personal is { Body.Length: > 0 } pl) { QuoteText = pl.Body; QuoteAuthor = ""; LineFrom = PersonalFrom(pl.By); }
        foreach (var n in new[] { nameof(WelcomeText), nameof(Greeting), nameof(WelcomeWord), nameof(WelcomeName), nameof(WelcomeSep) }) OnPropertyChanged(n);
    }

    private async Task LoadHomeStatsAsync()
    {
        await RefreshQuoteAsync();
        // v0.6.4: the Home numbers (31 days of orders, quotations, reports, products) load at most every 2 minutes, not on every visit
        if (!AppSession.IsOnline || !Stale("home", 120)) return;
        try
        {
            // v0.6.3: declined orders are not counted (Orders shortcut, calendar, overview)
            _recentOrders = (await PromoApi.Instance.OrdersSinceAsync(DateTimeOffset.Now.AddDays(-31), 2000)).Where(r => r.Status != "declined").ToList();
            DateTime When(OrderRow r) => (r.SubmittedAt ?? r.CreatedAt).LocalDateTime;
            OrdersToday = _recentOrders.Count(r => When(r).Date == DateTime.Today);
            OrdersWeek = _recentOrders.Count(r => When(r) >= DateTime.Today.AddDays(-6));
            OrdersMonth = _recentOrders.Count(r => When(r) >= DateTime.Today.AddDays(-30));
            if (CanSeeQuotes) QuotesMonth = (await PromoApi.Instance.QuotationsAsync("", 300)).Count(x => x.CreatedAt.LocalDateTime >= new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1));
            if (CanSeeReports && !Reports.IsBusy && Stale("reports", 90)) _ = Reports.LoadAsync();
            if (CanSeeProducts && Stale("products", 120)) _ = Products.LoadAsync();
            _ = Tasks.LoadAsync(quiet: true);
            Calendar.Rebuild();
            OnPropertyChanged(nameof(ActiveOrders));
        }
        catch (CloudException) { }
    }

    /// <summary>The Orders shortcut opens the orders overview (every order of the last weeks, by status).</summary>
    public ICommand OrdersOverviewCommand => _ordersOverviewCmd ??= new RelayCommand(_ => Views.OrdersOverviewWindow.Show(this));
    private ICommand? _ordersOverviewCmd;
    public string TodayText => DateTime.Now.ToString("dddd, d MMMM yyyy");
    public int MyDeclinedCount => Mine.Count(m => m.Row.Status == "declined");
    public bool IsClerk => AppSession.CanUseClerk;
    public bool IsMarketing => AppSession.CanUseMarketing;
    public bool IsFinance => AppSession.User?.CanFinanceCheck == true || AppSession.IsAdmin;

    private static readonly QuickLink[] DefaultLinks =
    {
        new() { Name = "Promotees website", Url = "https://promotees.lk" },
        new() { Name = "Gmail", Url = "https://mail.google.com" },
        new() { Name = "Google Drive", Url = "https://drive.google.com" },
    };

    private async Task LoadHomeAsync()
    {
        foreach (var n in new[] { nameof(Greeting), nameof(WelcomeText), nameof(WelcomeWord), nameof(WelcomeName), nameof(WelcomeSep), nameof(TodayText), nameof(MyDeclinedCount) }) OnPropertyChanged(n);
        _ = LoadHomeStatsAsync();
        if (!AppSession.IsOnline) { if (QuickLinks.Count == 0) SetLinks(DefaultLinks); return; }
        if (CanSeePayments && !Payments.IsVisible && Stale("payments-home", 60)) _ = Payments.LoadAsync();
        if (QuickLinks.Count > 0 && !Stale("links", 600)) return;          // v0.6.4: the links rarely change
        try
        {
            var links = await PromoApi.Instance.SettingAsync<List<QuickLink>>(LinksKey);
            SetLinks(links ?? DefaultLinks.ToList());
        }
        catch (CloudException) { if (QuickLinks.Count == 0) SetLinks(DefaultLinks); }
    }

    private void SetLinks(IEnumerable<QuickLink> links)
    {
        QuickLinks.Clear();
        foreach (var l in links.Where(l => l.Url.Trim().Length > 0)) QuickLinks.Add(l);
        OnPropertyChanged(nameof(HasQuickLinks));
    }

    /// <summary>"home", "sheets", "progress", "payments", "finance", "quotes", "approved".</summary>
    public ICommand GoCommand => _goCmd ??= new RelayCommand(p =>
    {
        switch (p as string)
        {
            case "sheets": Section = AppSection.Sheets; ShowApproved = false; break;
            case "approved": Section = AppSection.Sheets; ShowApproved = true; break;
            case "progress": Section = AppSection.Progress; break;
            case "payments": Section = AppSection.Payments; break;
            case "finance": Section = AppSection.Finance; break;
            case "quotes": Section = AppSection.Quotes; break;
            case "reports": Section = AppSection.Reports; break;
            case "tasks": Section = AppSection.Tasks; break;
            case "calendar": Section = AppSection.Calendar; break;
            case "products": Section = AppSection.Products; break;
            case "customers": Section = AppSection.Customers; break;
            default: Section = AppSection.Home; break;
        }
    });

    public ICommand OpenLinkCommand => _linkCmd ??= new RelayCommand(p =>
    {
        if (p is not QuickLink l) return;
        var url = l.Url.Trim();
        if (!url.Contains("://")) url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) { Toast("Link", "Only web links (https://…) open here.", StatusBrushes.Amber); return; }
        try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { Toast("Link", ex.Message, StatusBrushes.Amber); }
    });

    public ICommand CustomersCommand => _customersCmd ??= new RelayCommand(_ => Views.CustomersWindow.Show(Application.Current.MainWindow), _ => CanUseCustomers && AppSession.IsOnline);

    public ICommand NewQuoteCommand => _newQuoteCmd ??= new RelayCommand(async _ =>
    {
        Section = AppSection.Quotes;
        await Quotes.NewAsync();
    }, _ => CanSeeQuotes && AppSession.IsOnline);

    /// <summary>Admin: the web links on Home, one per line "Name | https://…".</summary>
    public ICommand EditLinksCommand => _editLinksCmd ??= new RelayCommand(async _ =>
    {
        var text = string.Join(Environment.NewLine, QuickLinks.Select(l => $"{l.Name} | {l.Url}"));
        var edited = AskText("Home links", "One link per line:  Name | https://address\nThey open in the web browser.", text);
        if (edited == null) return;
        var links = edited.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line =>
            {
                var parts = line.Split('|', 2, StringSplitOptions.TrimEntries);
                var url = parts.Length == 2 ? parts[1] : parts[0];
                var name = parts.Length == 2 && parts[0].Length > 0 ? parts[0] : url.Replace("https://", "").Replace("http://", "").TrimEnd('/');
                return new QuickLink { Name = name.Length > 40 ? name[..40] : name, Url = url };
            })
            .Where(l => l.Url.Contains('.')).Take(24).ToList();
        try
        {
            await PromoApi.Instance.SaveSettingAsync(LinksKey, links);
            SetLinks(links);
            Toast("Home links", $"{links.Count} link(s) saved for everyone.", StatusBrushes.Green);
        }
        catch (CloudException ex) { Toast("Home links", ex.Message, StatusBrushes.Red); }
    }, _ => AppSession.IsAdmin && AppSession.IsOnline);

    /// <summary>Small multi-line text dialog in the app's dark style. Null = cancelled.</summary>
    public static string? AskText(string title, string hint, string text)
    {
        var box = new TextBox { Text = text, Height = 220, Margin = new Thickness(0, 10, 0, 14) };
        box.Style = (Style)Application.Current.FindResource("ShellMultiBox");
        var ok = new Button { Content = "Save", Padding = new Thickness(18, 6, 18, 6), IsDefault = false, Margin = new Thickness(8, 0, 0, 0),
                              Style = (Style)Application.Current.FindResource("BrandButton") };
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 6, 14, 6), IsCancel = true, Style = (Style)Application.Current.FindResource("ShellButton") };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel); buttons.Children.Add(ok);
        var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.White });
        panel.Children.Add(new TextBlock { Text = hint, FontSize = 11.5, Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("ShellMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        panel.Children.Add(box); panel.Children.Add(buttons);
        var w = new Window
        {
            Title = title, Width = 520, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = Application.Current.MainWindow, Content = panel,
            Background = (System.Windows.Media.Brush)Application.Current.FindResource("ShellPanel"), FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
        };
        ok.Click += (_, _) => { w.DialogResult = true; };
        return w.ShowDialog() == true ? box.Text : null;
    }
}
