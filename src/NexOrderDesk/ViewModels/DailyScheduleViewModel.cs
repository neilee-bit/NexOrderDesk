using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>
/// 1.0 the daily production schedule window: the unfinished orders from the server and a live preview of the pages that print
/// or save as PDF. 1.0.1 just the schedule: the paper's columns, the text sized to fill A4, portrait or landscape, the order of
/// the rows - and Complete (Admin, Production Manager, Final approval) sends an order to Completed in Order progress.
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
        _rebuild = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _rebuild.Tick += (_, _) => { _rebuild.Stop(); BuildPages(); };
        RefreshCommand = new RelayCommand(async _ => await LoadAsync(), _ => !_busy);
        MoveUpCommand = new RelayCommand(p => Move(p as ScheduleLine, -1));
        MoveDownCommand = new RelayCommand(p => Move(p as ScheduleLine, 1));
        CompleteCommand = new RelayCommand(async p => await CompleteAsync(p as ScheduleLine), p => CanComplete && p is ScheduleLine { IsCompleting: false });
    }

    public ObservableCollection<ScheduleLine> Lines { get; } = new();
    public ScheduleOptions Options => _mem.Options;
    public ICommand RefreshCommand { get; }
    public ICommand MoveUpCommand { get; }
    public ICommand MoveDownCommand { get; }
    public ICommand CompleteCommand { get; }
    /// <summary>1.0.1 Admin, Production Manager or Final approval.</summary>
    public bool CanComplete => AppSession.User?.CanCompleteOrders ?? false;
    /// <summary>Asks before completing (the window shows a question; the self-test answers itself).</summary>
    public Func<ScheduleLine, bool> Confirm { get; set; } = _ => true;
    /// <summary>For the self-test: what Complete sends (by default the server).</summary>
    internal Func<string, Task> SendComplete { get; set; } = id => PromoApi.Instance.CompleteOrderAsync(id);
    /// <summary>Raised after an order was completed (Order progress refreshes).</summary>
    public event Action? Completed;

    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public string Status { get => _status; set => Set(ref _status, value ?? ""); }
    public IReadOnlyList<FrameworkElement> Pages { get => _pages; private set { _pages = value; OnPropertyChanged(); OnPropertyChanged(nameof(PageCountText)); } }
    public string PageCountText => $"{_pages.Count} page{(_pages.Count == 1 ? "" : "s")}";

    // ---- how it looks
    public DateTime ScheduleDate { get => Options.Date; set { if (Options.Date != value) { Options.Date = value; Changed(); OnPropertyChanged(); } } }
    public bool Landscape { get => Options.Landscape; set { if (Options.Landscape != value) { Options.Landscape = value; Changed(); OnPropertyChanged(); OnPropertyChanged(nameof(Portrait)); } } }
    public bool Portrait { get => !Options.Landscape; set { if (value) Landscape = false; } }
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
    public string SummaryText => $"{Lines.Count} orders on the schedule  ·  {Lines.Sum(l => l.Row.Qty):N0} pcs"
                                 + (Lines.Count(l => l.IsLate) is var late and > 0 ? $"  ·  {late} late" : "");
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
        var rows = _rows.ToList();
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
            Lines.Add(new ScheduleLine(r) { IsNew = printed.Count > 0 && !printed.Contains(r.Id) });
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

    /// <summary>
    /// 1.0.1 Complete: the whole order goes to Completed (Order progress → Completed). It leaves the schedule once the server
    /// has said yes; if it says no, the order stays and the reason shows.
    /// </summary>
    private async Task CompleteAsync(ScheduleLine? l)
    {
        if (l == null || !CanComplete || l.IsCompleting || !Confirm(l)) return;
        l.IsCompleting = true;
        Status = $"Completing #{l.Row.OrderNumber}…";
        try
        {
            await SendComplete(l.Row.Id);
            _rows.RemoveAll(r => r.Id == l.Row.Id);
            Fill();
            Status = $"✔  #{l.Row.OrderNumber} {l.Row.OrderName} completed - it is in Order progress → Completed.";
            Completed?.Invoke();
        }
        catch (Exception ex) { Status = $"#{l.Row.OrderNumber} was not completed: {ex.Message}"; }
        finally { l.IsCompleting = false; CommandManager.InvalidateRequerySuggested(); }
    }

    private void Changed()
    {
        if (_loading) return;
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
        var on = Lines.ToList();
        _mem.LastPrinted = on.Select(l => l.Row.Id).ToList();
        _mem.Known = _rows.Select(r => r.Id).ToList();
        _mem.LastPrintedNames = on.ToDictionary(l => l.Row.Id, l => $"{l.Row.OrderNumber} {l.Row.OrderName}".Trim());
        _mem.LastPrintedAt = DateTime.Now;
        DailySchedule.Save(_mem);
        Fill();
    }

    public string FileBaseName => $"Daily schedule {Options.Date:yyyy-MM-dd}";
}
