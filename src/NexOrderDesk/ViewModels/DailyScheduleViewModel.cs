using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>1.0 a column of the daily schedule the person can switch on or off.</summary>
public sealed class ColumnToggle : ObservableObject
{
    private bool _on;
    private readonly Action _changed;
    public ColumnToggle(ScheduleColumn c, bool on, Action changed) { Column = c; _on = on; _changed = changed; }
    public ScheduleColumn Column { get; }
    public string Header => Column.Header;
    public bool On { get => _on; set { if (Set(ref _on, value)) _changed(); } }
}

/// <summary>
/// 1.0 the daily production schedule window: the unfinished orders from the server, today's changes (left out, notes, order),
/// how it looks (columns, size, portrait / landscape, marks), and a live preview of the pages that print or save as PDF.
/// </summary>
public sealed class DailyScheduleViewModel : ObservableObject
{
    private readonly DailySchedule.Memory _mem;
    private List<ScheduleRow> _rows = new();
    private readonly DispatcherTimer _rebuild;
    private bool _busy, _loading;
    private string _status = "", _search = "";
    private IReadOnlyList<FrameworkElement> _pages = Array.Empty<FrameworkElement>();

    public DailyScheduleViewModel()
    {
        _mem = DailySchedule.Load();
        _mem.Options.Date = DateTime.Today;
        Columns = DailySchedule.AllColumns.Select(c => new ColumnToggle(c, _mem.Options.Columns.Contains(c.Key), OnColumns)).ToList();
        _rebuild = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _rebuild.Tick += (_, _) => { _rebuild.Stop(); BuildPages(); };
        RefreshCommand = new RelayCommand(async _ => await LoadAsync(), _ => !_busy);
        MoveUpCommand = new RelayCommand(p => Move(p as ScheduleLine, -1));
        MoveDownCommand = new RelayCommand(p => Move(p as ScheduleLine, 1));
        IncludeAllCommand = new RelayCommand(_ => { foreach (var l in Lines) l.Include = true; });
        LateFirstCommand = new RelayCommand(_ => { Sort = "delivery"; });
    }

    public ObservableCollection<ScheduleLine> Lines { get; } = new();
    public IReadOnlyList<ColumnToggle> Columns { get; }
    public ScheduleOptions Options => _mem.Options;
    public ICommand RefreshCommand { get; }
    public ICommand MoveUpCommand { get; }
    public ICommand MoveDownCommand { get; }
    public ICommand IncludeAllCommand { get; }
    public ICommand LateFirstCommand { get; }

    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public string Status { get => _status; set => Set(ref _status, value ?? ""); }
    public IReadOnlyList<FrameworkElement> Pages { get => _pages; private set { _pages = value; OnPropertyChanged(); OnPropertyChanged(nameof(PageCountText)); } }
    public string PageCountText => $"{_pages.Count} page{(_pages.Count == 1 ? "" : "s")}";

    // ---- how it looks
    public string Title { get => Options.Title; set { if (Options.Title != value) { Options.Title = value ?? ""; Changed(); OnPropertyChanged(); } } }
    public DateTime ScheduleDate { get => Options.Date; set { if (Options.Date != value) { Options.Date = value; Changed(); OnPropertyChanged(); } } }
    public bool Landscape { get => Options.Landscape; set { if (Options.Landscape != value) { Options.Landscape = value; Changed(); OnPropertyChanged(); OnPropertyChanged(nameof(Portrait)); } } }
    public bool Portrait { get => !Options.Landscape; set { if (value) Landscape = false; } }
    public double[] Scales { get; } = { 0.85, 1.0, 1.15, 1.3 };
    public double Scale { get => Options.Scale; set { if (Math.Abs(Options.Scale - value) > 0.001) { Options.Scale = value; Changed(); OnPropertyChanged(); } } }
    public bool MarkLate { get => Options.MarkLate; set { if (Options.MarkLate != value) { Options.MarkLate = value; Changed(); OnPropertyChanged(); } } }
    public bool MarkNew { get => Options.MarkNew; set { if (Options.MarkNew != value) { Options.MarkNew = value; Changed(); OnPropertyChanged(); } } }
    public bool Stripes { get => Options.Stripes; set { if (Options.Stripes != value) { Options.Stripes = value; Changed(); OnPropertyChanged(); } } }
    public bool IncludeFinalOk { get => Options.IncludeFinalOk; set { if (Options.IncludeFinalOk != value) { Options.IncludeFinalOk = value; OnPropertyChanged(); Fill(); } } }
    public string[] SortChoices { get; } = { "delivery", "number", "customer", "ocd", "manual" };
    public string Sort { get => Options.Sort; set { if (Options.Sort != value) { Options.Sort = value ?? "delivery"; OnPropertyChanged(); Fill(); } } }

    /// <summary>Find a row in the list.</summary>
    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) OnPropertyChanged(nameof(VisibleLines)); } }
    public IEnumerable<ScheduleLine> VisibleLines => _search.Trim().Length == 0 ? Lines
        : Lines.Where(l => l.Row.OrderNumber.Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase)
                         || l.Row.OrderName.Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase)
                         || l.Row.Customer.Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase));

    // ---- what changed since the last printed schedule
    public string FinishedText { get; private set; } = "";
    public bool HasFinished => FinishedText.Length > 0;
    public int NewCount => Lines.Count(l => l.IsNew);
    public string SummaryText => $"{Lines.Count(l => l.Include)} of {Lines.Count} orders on the schedule  ·  {Lines.Where(l => l.Include).Sum(l => l.Row.Qty):N0} pcs"
                                 + (Lines.Count(l => l.Include && l.IsLate) is var late and > 0 ? $"  ·  {late} late" : "");
    public string LastPrintedText => _mem.LastPrintedAt is { } t ? "Last printed " + t.ToString("d MMM, h:mm tt") : "Not printed yet";

    public async Task LoadAsync()
    {
        if (_busy) return;
        IsBusy = true; Status = "Loading the unfinished orders…";
        try
        {
            _rows = await PromoApi.Instance.DailyScheduleAsync();
            Status = "";
            Fill();
        }
        catch (Exception ex) { Status = "The schedule could not be loaded: " + ex.Message; }
        finally { IsBusy = false; }
    }

    /// <summary>For the self-test (no server).</summary>
    internal void Use(List<ScheduleRow> rows) { _rows = rows; Fill(); }

    private void Fill()
    {
        _loading = true;
        var keep = Lines.ToDictionary(l => l.Row.Id);
        var rows = _rows.Where(r => Options.IncludeFinalOk || r.ProductionStatus != "awaiting_final").ToList();
        IEnumerable<ScheduleRow> sorted = Options.Sort switch
        {
            "number" => rows.OrderBy(r => int.TryParse(r.OrderNumber, out var n) ? n : int.MaxValue).ThenBy(r => r.OrderNumber),
            "customer" => rows.OrderBy(r => r.Customer, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Delivery ?? DateTime.MaxValue),
            "ocd" => rows.OrderBy(r => r.Ocd ?? DateTime.MaxValue).ThenBy(r => r.OrderNumber),
            "manual" => rows.OrderBy(r => _mem.Order.IndexOf(r.Id) is var i && i >= 0 ? i : int.MaxValue).ThenBy(r => r.Delivery ?? DateTime.MaxValue),
            _ => rows.OrderBy(r => r.Delivery ?? DateTime.MaxValue).ThenBy(r => int.TryParse(r.OrderNumber, out var n) ? n : int.MaxValue),
        };
        var printed = (_mem.Known.Count > 0 ? _mem.Known : _mem.LastPrinted).ToHashSet();
        Lines.Clear();
        foreach (var r in sorted)
        {
            var l = new ScheduleLine(r)
            {
                Include = !_mem.Left.Contains(r.Id),
                Note = _mem.Notes.TryGetValue(r.Id, out var n) ? n : keep.TryGetValue(r.Id, out var old) ? old.Note : "",
                IsNew = printed.Count > 0 && !printed.Contains(r.Id),
            };
            l.Changed += Changed;
            Lines.Add(l);
        }
        var done = DailySchedule.FinishedSince(_mem, _rows);
        FinishedText = done.Count == 0 ? "" : $"{done.Count} finished since the last schedule: " + string.Join(", ", done.Take(12)) + (done.Count > 12 ? " …" : "");
        _loading = false;
        foreach (var n in new[] { nameof(VisibleLines), nameof(FinishedText), nameof(HasFinished), nameof(NewCount), nameof(LastPrintedText) }) OnPropertyChanged(n);
        Changed();
    }

    private void Move(ScheduleLine? l, int by)
    {
        if (l == null) return;
        int i = Lines.IndexOf(l), j = i + by;
        if (i < 0 || j < 0 || j >= Lines.Count) return;
        Lines.Move(i, j);
        _mem.Order = Lines.Select(x => x.Row.Id).ToList();
        if (Options.Sort != "manual") { Options.Sort = "manual"; OnPropertyChanged(nameof(Sort)); }
        OnPropertyChanged(nameof(VisibleLines));
        Changed();
    }

    private void OnColumns()
    {
        Options.Columns = Columns.Where(c => c.On).Select(c => c.Column.Key).ToList();
        Changed();
    }

    private void Changed()
    {
        if (_loading) return;
        _mem.Left = Lines.Where(l => !l.Include).Select(l => l.Row.Id).ToList();
        _mem.Notes = Lines.Where(l => l.Note.Trim().Length > 0).ToDictionary(l => l.Row.Id, l => l.Note.Trim());
        DailySchedule.Save(_mem);
        OnPropertyChanged(nameof(SummaryText));
        _rebuild.Stop(); _rebuild.Start();
    }

    /// <summary>Builds the pages now (the preview, printing and the PDF use the same pages).</summary>
    public IReadOnlyList<FrameworkElement> BuildPages()
    {
        _rebuild.Stop();
        Pages = DailySchedule.Build(Lines.ToList(), Options);
        return Pages;
    }

    /// <summary>Fresh pages for the printer or the PDF (not the ones in the preview).</summary>
    public IReadOnlyList<FrameworkElement> PagesForOutput() => DailySchedule.Build(Lines.ToList(), Options);

    /// <summary>After printing or saving: today's list becomes "the last schedule" (new and finished orders are shown against it).</summary>
    public void MarkPrinted()
    {
        var on = Lines.Where(l => l.Include).ToList();
        _mem.LastPrinted = on.Select(l => l.Row.Id).ToList();
        _mem.Known = _rows.Select(r => r.Id).ToList();
        _mem.LastPrintedNames = on.ToDictionary(l => l.Row.Id, l => $"{l.Row.OrderNumber} {l.Row.OrderName}".Trim());
        _mem.LastPrintedAt = DateTime.Now;
        DailySchedule.Save(_mem);
        Fill();
    }

    public string FileBaseName => $"Daily schedule {Options.Date:yyyy-MM-dd}";
}
