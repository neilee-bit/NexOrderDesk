using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>v0.7.1 how an order is ranked in the Order advantage report. A company setting ("advantage_rules"),
/// changed by the Admin. Words are matched against the order type and the layout.</summary>
public sealed class AdvantageRules
{
    /// <summary>Garment (GMT) orders - High.</summary>
    public List<string> High { get; set; } = new() { "t-shirt", "tshirt", "shirt", "emb", "jacket", "bottom", "short", "polo", "hoodie", "trouser", "uniform", "gmt" };
    /// <summary>Cut &amp; Print and Print &amp; Press - Medium.</summary>
    public List<string> Medium { get; set; } = new() { "cut and print", "cut & print", "c&p", "print and press", "print & press", "p&p" };
    /// <summary>Flags, DTF, caps, applique logos, numbers - Low. Anything not matched at all is Low too (uncommon orders).</summary>
    public List<string> Low { get; set; } = new() { "flag", "dtf", "cap", "applic", "number" };
    /// <summary>At least this many pieces makes any order (except Low types) High.</summary>
    public int HighQty { get; set; } = 100;
    /// <summary>At least this many 2XL and bigger makes any order (except Low types) High.</summary>
    public int BigQty { get; set; } = 20;

    public static AdvantageRules Current { get; private set; } = new();
    public static void Use(AdvantageRules? r) => Current = Clean(r ?? new());

    public static AdvantageRules Clean(AdvantageRules r) => new()
    {
        High = Words(r.High), Medium = Words(r.Medium), Low = Words(r.Low),
        HighQty = Math.Clamp(r.HighQty, 1, 100000), BigQty = Math.Clamp(r.BigQty, 1, 100000),
    };

    private static List<string> Words(IEnumerable<string>? w) =>
        (w ?? Array.Empty<string>()).Select(x => (x ?? "").Trim().ToLowerInvariant()).Where(x => x.Length > 0).Distinct().Take(40).ToList();

    public static List<string> Split(string text) => Words(text.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries));
    public static string Join(IEnumerable<string> w) => string.Join(", ", w);

    /// <summary>The level (3 High, 2 Medium, 1 Low) and why.</summary>
    public (int Level, string Why) Rank(string orderType, string layout, decimal qty, decimal bigQty)
    {
        var text = ((orderType ?? "") + " | " + (layout ?? "")).ToLowerInvariant();
        bool Has(List<string> w) => w.Any(x => text.Contains(x, StringComparison.Ordinal));
        string What() => string.IsNullOrWhiteSpace(orderType) ? (layout ?? "") : orderType.Trim();
        // Low first: a "cap" or "flag" order stays Low however big
        if (Has(Low)) return (1, What());
        if (qty >= HighQty) return (3, $"{qty:#,##0} pcs");
        if (bigQty >= BigQty) return (3, $"{bigQty:#,##0} in 2XL+");
        if (Has(Medium)) return (2, What());
        if (Has(High)) return (3, "GMT · " + What());
        return (1, What().Length > 0 ? What() + " (uncommon)" : "Uncommon order");
    }
}

/// <summary>v0.7.1 one order in the Designer / Marketing / Advantage reports.</summary>
public sealed class PerfLine : ObservableObject
{
    private ImageSource? _preview;
    public PerfLine(PerfRow r, int level = 0, string why = "") { Row = r; Level = level; Why = why; }
    public PerfRow Row { get; }
    public string Id => Row.Id;
    public string NumberText => Row.OrderNumber.Length > 0 ? "#" + Row.OrderNumber : "";
    public string OrderName => Row.OrderName.Length > 0 ? Row.OrderName : "(no name)";
    public string Customer => Row.Customer;
    public string Kind => string.Join(" · ", new[] { Row.OrderType, Row.Layout }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase));
    public string Coordinator => Row.Coordinator;
    public string Designer => Row.Designer;
    public decimal Qty => Row.Qty;
    public string QtyText => Row.Qty.ToString("#,##0", CultureInfo.InvariantCulture) + " pcs";
    public string BigText => Row.BigQty > 0 ? Row.BigQty.ToString("#,##0", CultureInfo.InvariantCulture) + " in 2XL+" : "";
    public string TotalText => "Rs " + Money.Text(Row.Total);
    public string PaidText => "Rs " + Money.Text(Row.Paid);
    public string OutstandingText => "Rs " + Money.Text(Row.Outstanding);
    public bool HasOutstanding => Row.Outstanding > 0.004m;
    public bool HasPending => Row.Pending > 0.004m;
    public string PendingText => "Rs " + Money.Text(Row.Pending) + " waiting";
    public string DateText => Money.ShortDate(Row.OrderDate);
    public string DesignDateText => Money.ShortDate(Row.DesignDoneOn ?? Row.CompletedOn);
    public string StateText => Row.IsCompleted ? "Completed" : Row.Status == "submitted" ? "Waiting approval" : Row.ProductionStatus switch
    {
        "in_production" => "In production", "on_hold" => "On hold", "" => "Approved", var s => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.Replace('_', ' ')),
    };
    public bool IsCompleted => Row.IsCompleted;
    /// <summary>3 High, 2 Medium, 1 Low.</summary>
    public int Level { get; }
    public string LevelText => Level switch { 3 => "HIGH", 2 => "MEDIUM", 1 => "LOW", _ => "" };
    public string Why { get; }
    public ImageSource? Preview { get => _preview; set { if (Set(ref _preview, value)) OnPropertyChanged(nameof(HasPreview)); } }
    public bool HasPreview => _preview != null;
}

/// <summary>v0.7.1 a person (designer or marketing member) or a level, to switch between.</summary>
public sealed class PerfTab : ObservableObject
{
    private bool _selected;
    public PerfTab(string key, string name, int count, string sub) { Key = key; Name = name; Count = count; Sub = sub; }
    public string Key { get; }
    public string Name { get; }
    public int Count { get; }
    public string Sub { get; }
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    public bool Selected { get => _selected; set => Set(ref _selected, value); }
}

/// <summary>A sort choice of the Designer / Marketing lists.</summary>
public sealed record PerfSort(string Key, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// v0.7.1 Reports → Designers and Marketing (one month at a time). v0.7.2 no separate Order advantage tab: every order carries
/// its level (High / Medium / Low), the month's High / Medium / Low counts are shown per person, and the list sorts by
/// newest, advantage, order number or quantity.
/// </summary>
public sealed class PerformanceReportsViewModel : ObservableObject
{
    public const string Designers = "designers", Marketing = "marketing";
    public const string SortNewest = "newest", SortAdvantage = "advantage", SortNumber = "number", SortQty = "qty";
    private string _sort = SortNewest;
    private string _mode = Designers, _status = "", _key = "";
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private List<PerfRow> _rows = new();
    private bool _busy, _loaded, _editRules;
    private int _round;
    private string _highWords = "", _mediumWords = "", _lowWords = "", _highQty = "", _bigQty = "";

    public PerformanceReportsViewModel()
    {
        PrevMonthCommand = new RelayCommand(_ => Month = _month.AddMonths(-1));
        NextMonthCommand = new RelayCommand(_ => Month = _month.AddMonths(1), _ => _month < new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1));
        ThisMonthCommand = new RelayCommand(_ => Month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1));
        PickCommand = new RelayCommand(p => { if (p is PerfTab t) Pick(t.Key); });
        OpenCommand = new RelayCommand(p => { if (p is PerfLine l) OpenOrder?.Invoke(l.Id, l.Row.OrderNumber); });
        RefreshCommand = new RelayCommand(async _ => await LoadAsync());
        EditRulesCommand = new RelayCommand(_ => { FillRuleBoxes(); EditingRules = !EditingRules; });
        SaveRulesCommand = new RelayCommand(async _ => await SaveRulesAsync());
        ResetRulesCommand = new RelayCommand(_ => { var d = new AdvantageRules(); FillRuleBoxes(d); });
        MarketingTeam.Changed += () => { if (_mode == Marketing && _loaded) Build(); };
    }

    public Action<string, string>? OpenOrder { get; set; }
    public ICommand PrevMonthCommand { get; }
    public ICommand NextMonthCommand { get; }
    public ICommand ThisMonthCommand { get; }
    public ICommand PickCommand { get; }
    public ICommand OpenCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand EditRulesCommand { get; }
    public ICommand SaveRulesCommand { get; }
    public ICommand ResetRulesCommand { get; }

    public ObservableCollection<PerfTab> Tabs { get; } = new();
    public ObservableCollection<PerfLine> Lines { get; } = new();

    public string Mode
    {
        get => _mode;
        set
        {
            if (!Set(ref _mode, value)) return;
            _key = "";
            foreach (var n in new[] { nameof(IsDesigners), nameof(IsMarketing), nameof(ShowRulesButton), nameof(Title), nameof(Hint), nameof(EmptyText), nameof(CountLabel) }) OnPropertyChanged(n);
            EditingRules = false;
            if (_loaded) Build();
        }
    }
    public bool IsDesigners => _mode == Designers;
    public bool IsMarketing => _mode == Marketing;
    /// <summary>v0.7.2 how the list is sorted.</summary>
    public IReadOnlyList<PerfSort> Sorts { get; } = new[]
    {
        new PerfSort(SortNewest, "Newest first"), new PerfSort(SortAdvantage, "Advantage (High → Low)"),
        new PerfSort(SortNumber, "Order number"), new PerfSort(SortQty, "Quantity (most first)"),
    };
    public string Sort
    {
        get => _sort;
        set { if (Set(ref _sort, Sorts.Any(x => x.Key == value) ? value : SortNewest) && _loaded) Pick(_key); }
    }
    public bool IsLoaded => _loaded;
    public bool IsBusy { get => _busy; private set => Set(ref _busy, value); }
    public string Status { get => _status; set => Set(ref _status, value ?? ""); }

    public DateTime Month
    {
        get => _month;
        set { if (Set(ref _month, new DateTime(value.Year, value.Month, 1))) { OnPropertyChanged(nameof(MonthText)); _ = LoadAsync(); } }
    }
    public string MonthText => _month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    public string Title => _mode == Designers ? "Designer performance" : "Marketing sales";
    public string Hint => _mode == Designers
        ? "Orders whose design each designer finished this month, with how many were High, Medium and Low advantage."
        : "Orders the marketing team brought in this month: sales, payments received and still to collect.";
    public string CountLabel => _mode == Designers ? "Designs done" : "Orders";
    public string EmptyText => _mode switch
    {
        Designers => "No finished designs for this designer in " + MonthText + ".",
        Marketing when MarketingTeam.Members.Count == 0 => "No marketing team yet. Mark coordinators as Marketing team members in Order sheet → Coordinator → Add / edit list.",
        _ => "No orders from this member in " + MonthText + ".",
    };
    public bool IsEmpty => _loaded && Lines.Count == 0 && !_busy;

    // ---- totals for the chosen person / level
    private int _count; private decimal _qty, _sales, _paid, _outstanding, _pending; private int _done;
    public string CountText => _count.ToString(CultureInfo.InvariantCulture);
    public string QtyText => _qty.ToString("#,##0", CultureInfo.InvariantCulture);
    public string SalesText => "Rs " + Money.Text(_sales);
    public string PaidText => "Rs " + Money.Text(_paid);
    public string OutstandingText => "Rs " + Money.Text(_outstanding);
    public string PendingText => _pending > 0.004m ? "Rs " + Money.Text(_pending) + " waiting for Finance" : "";
    public string DoneText => _done.ToString(CultureInfo.InvariantCulture) + " fully completed";
    public string SelectedName => Tabs.FirstOrDefault(t => t.Selected)?.Name ?? "";
    // v0.7.2 the month's orders of the chosen person by advantage level
    private int _high, _medium, _low;
    public int HighCount => _high;
    public int MediumCount => _medium;
    public int LowCount => _low;

    // ---- advantage rules (Admin)
    public bool CanEditRules => AppSession.IsAdmin && AppSession.IsOnline;
    public bool ShowRulesButton => CanEditRules;
    public bool EditingRules { get => _editRules; set => Set(ref _editRules, value); }
    public string HighWords { get => _highWords; set => Set(ref _highWords, value ?? ""); }
    public string MediumWords { get => _mediumWords; set => Set(ref _mediumWords, value ?? ""); }
    public string LowWords { get => _lowWords; set => Set(ref _lowWords, value ?? ""); }
    public string HighQtyText { get => _highQty; set => Set(ref _highQty, value ?? ""); }
    public string BigQtyText { get => _bigQty; set => Set(ref _bigQty, value ?? ""); }
    public string RulesText
    {
        get
        {
            var r = AdvantageRules.Current;
            return $"High: {r.HighQty}+ pcs, {r.BigQty}+ in 2XL and bigger, or garment orders ({AdvantageRules.Join(r.High.Take(6))}…).  Medium: {AdvantageRules.Join(r.Medium.Take(4))}.  Low: {AdvantageRules.Join(r.Low)} and uncommon orders.";
        }
    }

    private void FillRuleBoxes(AdvantageRules? r = null)
    {
        r ??= AdvantageRules.Current;
        HighWords = AdvantageRules.Join(r.High); MediumWords = AdvantageRules.Join(r.Medium); LowWords = AdvantageRules.Join(r.Low);
        HighQtyText = r.HighQty.ToString(CultureInfo.InvariantCulture); BigQtyText = r.BigQty.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The rules from the boxes (null and a message when a number is wrong).</summary>
    public AdvantageRules? RulesFromBoxes(out string error)
    {
        error = "";
        if (!int.TryParse(_highQty.Trim(), out var hq) || hq < 1) { error = "High quantity must be a whole number (1 or more)."; return null; }
        if (!int.TryParse(_bigQty.Trim(), out var bq) || bq < 1) { error = "2XL+ quantity must be a whole number (1 or more)."; return null; }
        return AdvantageRules.Clean(new AdvantageRules
        {
            High = AdvantageRules.Split(_highWords), Medium = AdvantageRules.Split(_mediumWords), Low = AdvantageRules.Split(_lowWords), HighQty = hq, BigQty = bq,
        });
    }

    private async Task SaveRulesAsync()
    {
        var r = RulesFromBoxes(out var err);
        if (r == null) { Status = err; return; }
        try
        {
            await PromoApi.Instance.SaveSettingAsync("advantage_rules", r);
            AdvantageRules.Use(r);
            EditingRules = false; Status = "";
            OnPropertyChanged(nameof(RulesText));
            Build();
        }
        catch (Exception ex) { Status = "Could not save the rules: " + ex.Message; }
    }

    public async Task LoadAsync()
    {
        if (!AppSession.IsOnline) { Status = "Reports need the internet."; return; }
        int round = ++_round;
        IsBusy = true; Status = ""; OnPropertyChanged(nameof(IsEmpty));
        try
        {
            var from = _month; var to = _month.AddMonths(1).AddDays(-1);
            var rows = PromoApi.Instance.PerfReportAsync(from, to);
            var rules = PromoApi.Instance.SettingAsync<AdvantageRules>("advantage_rules");
            var team = MarketingTeam.LoadAsync();
            await DesignerMenu.NamesAsync();
            try { AdvantageRules.Use(await rules); } catch (CloudException) { }
            try { await team; } catch (CloudException) { }
            var list = await rows;
            if (round != _round) return;
            _rows = list; _loaded = true;
            OnPropertyChanged(nameof(IsLoaded)); OnPropertyChanged(nameof(RulesText)); OnPropertyChanged(nameof(CanEditRules)); OnPropertyChanged(nameof(ShowRulesButton));
            Build();
        }
        catch (Exception ex) { if (round == _round) Status = "Could not load the report: " + ex.Message; }
        finally { if (round == _round) { IsBusy = false; OnPropertyChanged(nameof(IsEmpty)); } }
    }

    /// <summary>For the self-test: rows as if loaded.</summary>
    internal void UseRows(List<PerfRow> rows, DateTime month)
    {
        _month = new DateTime(month.Year, month.Month, 1); _rows = rows; _loaded = true;
        OnPropertyChanged(nameof(MonthText));
        Build();
    }

    private bool InMonth(DateTime? d) => d is { } x && x.Date >= _month && x.Date < _month.AddMonths(1);

    /// <summary>The designs a designer finished in the month (design stage done; or the order completed when no stage was recorded).</summary>
    public IEnumerable<PerfRow> DesignerRows(string designer) =>
        _rows.Where(r => string.Equals(r.Designer.Trim(), designer, StringComparison.OrdinalIgnoreCase) && InMonth(r.DesignDoneOn ?? r.CompletedOn));

    /// <summary>The orders a marketing member brought in during the month (by coordinator, never the clerk who typed them).</summary>
    public IEnumerable<PerfRow> MarketingRows(string member) =>
        _rows.Where(r => string.Equals(r.Coordinator.Trim(), member, StringComparison.OrdinalIgnoreCase) && InMonth(r.OrderDate));

    public IEnumerable<PerfRow> MonthOrders => _rows.Where(r => InMonth(r.OrderDate));

    private static bool IsCustomerDesign(string d) => d.Contains("customer", StringComparison.OrdinalIgnoreCase);

    private void Build()
    {
        var tabs = new List<PerfTab>();
        if (_mode == Designers)
        {
            // the two main designers first (company list), then anyone else who finished designs this month
            var names = DesignerMenu.Names.Where(n => !IsCustomerDesign(n)).ToList();
            foreach (var extra in _rows.Select(r => r.Designer.Trim()).Where(d => d.Length > 0 && !IsCustomerDesign(d)).Distinct(StringComparer.OrdinalIgnoreCase))
                if (!names.Contains(extra, StringComparer.OrdinalIgnoreCase) && DesignerRows(extra).Any()) names.Add(extra);
            foreach (var n in names)
            {
                var rs = DesignerRows(n).ToList();
                tabs.Add(new PerfTab(n, n, rs.Count, rs.Sum(r => r.Qty).ToString("#,##0", CultureInfo.InvariantCulture) + " pcs"));
            }
        }
        else
        {
            foreach (var n in MarketingTeam.Members.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var rs = MarketingRows(n).ToList();
                tabs.Add(new PerfTab(n, n, rs.Count, "Rs " + Money.Text(rs.Sum(r => r.Total))));
            }
        }
        Tabs.Clear();
        foreach (var t in tabs) Tabs.Add(t);
        var keep = tabs.FirstOrDefault(t => t.Key == _key) ?? tabs.FirstOrDefault();
        Pick(keep?.Key ?? "");
    }

    public void Pick(string key)
    {
        _key = key;
        foreach (var t in Tabs) t.Selected = t.Key == key;
        var rows = (_mode == Designers ? DesignerRows(key) : MarketingRows(key))
            .Select(r => { var k = AdvantageRules.Current.Rank(r.OrderType, r.Layout, r.Qty, r.BigQty); return new PerfLine(r, k.Level, k.Why); }).ToList();
        Lines.Clear();
        foreach (var l in Sorted(rows)) Lines.Add(l);
        _high = Lines.Count(l => l.Level == 3); _medium = Lines.Count(l => l.Level == 2); _low = Lines.Count(l => l.Level == 1);
        _count = Lines.Count; _qty = Lines.Sum(l => l.Row.Qty); _sales = Lines.Sum(l => l.Row.Total); _paid = Lines.Sum(l => l.Row.Paid);
        _outstanding = Lines.Sum(l => l.Row.Outstanding); _pending = Lines.Sum(l => l.Row.Pending); _done = Lines.Count(l => l.IsCompleted);
        foreach (var n in new[] { nameof(CountText), nameof(QtyText), nameof(SalesText), nameof(PaidText), nameof(OutstandingText), nameof(PendingText), nameof(DoneText), nameof(SelectedName), nameof(IsEmpty), nameof(EmptyText),
                                 nameof(HighCount), nameof(MediumCount), nameof(LowCount) })
            OnPropertyChanged(n);
        _ = LoadPreviewsAsync(Lines.ToList());
    }

    /// <summary>v0.7.2 the chosen order: newest · advantage (High first, then most pieces) · order number · quantity.</summary>
    private IEnumerable<PerfLine> Sorted(List<PerfLine> rows)
    {
        static long Num(string n) => long.TryParse(new string(n.Where(char.IsDigit).ToArray()), out var x) ? x : 0;
        DateTime? When(PerfLine l) => _mode == Designers ? l.Row.DesignDoneOn ?? l.Row.CompletedOn : l.Row.OrderDate;
        return _sort switch
        {
            SortAdvantage => rows.OrderByDescending(l => l.Level).ThenByDescending(l => l.Row.Qty).ThenByDescending(l => Num(l.Row.OrderNumber)),
            SortNumber => rows.OrderByDescending(l => Num(l.Row.OrderNumber)),
            SortQty => rows.OrderByDescending(l => l.Row.Qty).ThenByDescending(l => Num(l.Row.OrderNumber)),
            _ => rows.OrderByDescending(When).ThenByDescending(l => Num(l.Row.OrderNumber)),
        };
    }

    private async Task LoadPreviewsAsync(List<PerfLine> lines)
    {
        var want = lines.Where(l => l.Row.Preview.Length > 0 && l.Preview == null).ToList();
        if (want.Count == 0 || !AppSession.IsOnline) return;
        foreach (var chunk in want.Chunk(12))
        {
            try
            {
                var imgs = await AssetStore.LoadThumbsAsync(chunk.Select(l => l.Row.Preview).Distinct(), 140);
                foreach (var l in chunk) if (imgs.TryGetValue(l.Row.Preview, out var img)) l.Preview = img;
            }
            catch (Exception) { /* a missing picture leaves the placeholder */ }
            if (!ReferenceEquals(lines.FirstOrDefault(), Lines.FirstOrDefault())) return;   // switched person
        }
    }
}
