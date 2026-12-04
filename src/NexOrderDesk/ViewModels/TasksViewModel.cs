using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>A task / message in the list (tick = done).</summary>
public sealed class TaskItem : ObservableObject
{
    private TaskRow _row;
    public TaskItem(TaskRow r) { _row = r; }
    public TaskRow Row { get => _row; set { _row = value; foreach (var n in new[] { nameof(Row), nameof(IsDone), nameof(DoneText), nameof(DueText), nameof(IsOverdue), nameof(DueBrush) }) OnPropertyChanged(n); } }
    public string Id => _row.Id;
    public bool IsDone => _row.Done;
    public bool HasBody => _row.Body.Trim().Length > 0;
    public bool HasOrder => _row.OrderNumber.Length > 0;
    public string OrderText => "#" + _row.OrderNumber;
    public string FromText => $"{_row.CreatedByName} → {(_row.ToDepartment is { Length: > 0 } d ? DepartmentNames.Of(d) : "Everyone")}";
    public string WhenText => _row.CreatedAt.ToLocalTime().ToString("dd MMM HH:mm");
    public string DoneText => _row.Done ? $"Done by {_row.DoneByName} · {_row.DoneAt?.ToLocalTime():dd MMM HH:mm}" : "";
    public bool IsOverdue => !_row.Done && _row.DueDate is { } d && d < DateTime.Today;
    public bool IsToday => !_row.Done && (_row.DueDate == DateTime.Today || (_row.DueDate == null && _row.CreatedAt.LocalDateTime.Date == DateTime.Today));
    public string DueText => _row.DueDate is { } d ? (d == DateTime.Today ? "Today" : d == DateTime.Today.AddDays(1) ? "Tomorrow" : d.ToString("dd MMM")) : "";
    public bool HasDue => _row.DueDate != null;
    public Brush DueBrush => IsOverdue ? StatusBrushes.Red : _row.DueDate == DateTime.Today ? StatusBrushes.Amber : StatusBrushes.Grey;
    public bool CanDelete => AppSession.IsAdmin || AppSession.User?.Department == "owner" || _row.CreatedBy == AppSession.User?.Id;
}

/// <summary>
/// v0.6 Tasks: short messages / jobs for a section (e.g. "Print #256 first - urgent"), with a tick when done.
/// Everyone sees what is for their section, for everyone, or what they sent; Owners and the Admin see all.
/// </summary>
public sealed class TasksViewModel : ObservableObject
{
    private string _title = "", _body = "", _to = "", _orderNo = "", _status = "", _view = "open";
    private bool _important, _busy;
    private DateTime? _due;
    private HashSet<string> _known = new();
    private bool _first = true;

    public TasksViewModel()
    {
        AddCommand = new RelayCommand(async _ => await AddAsync(), _ => !_busy && _title.Trim().Length > 0 && AppSession.IsOnline);
        ToggleCommand = new RelayCommand(async p => { if (p is TaskItem t) await ToggleAsync(t); });
        DeleteCommand = new RelayCommand(async p => { if (p is TaskItem t) await DeleteAsync(t); });
        ViewCommand = new RelayCommand(p => { if (p is string v) View = v; });
    }

    public List<TaskItem> All { get; private set; } = new();
    public ObservableCollection<TaskItem> Items { get; } = new();
    public ObservableCollection<KeyValuePair<string, string>> Targets { get; } = new();
    public event Action<TaskRow>? NewForMe;

    public string NewTitle { get => _title; set { Set(ref _title, value ?? ""); CommandManager.InvalidateRequerySuggested(); } }
    public string NewBody { get => _body; set => Set(ref _body, value ?? ""); }
    public string NewTo { get => _to; set => Set(ref _to, value ?? ""); }
    public string NewOrderNumber { get => _orderNo; set => Set(ref _orderNo, value ?? ""); }
    public bool NewImportant { get => _important; set => Set(ref _important, value); }
    public DateTime? NewDue { get => _due; set => Set(ref _due, value); }
    public string Status { get => _status; set => Set(ref _status, value ?? ""); }

    /// <summary>"open", "mine" (for my section), "sent", "done".</summary>
    public string View { get => _view; set { if (Set(ref _view, value)) { Rebuild(); foreach (var n in new[] { nameof(IsOpenView), nameof(IsMineView), nameof(IsSentView), nameof(IsDoneView) }) OnPropertyChanged(n); } } }
    public bool IsOpenView { get => _view == "open"; set { if (value) View = "open"; } }
    public bool IsMineView { get => _view == "mine"; set { if (value) View = "mine"; } }
    public bool IsSentView { get => _view == "sent"; set { if (value) View = "sent"; } }
    public bool IsDoneView { get => _view == "done"; set { if (value) View = "done"; } }

    public int OverdueCount => All.Count(t => t.IsOverdue);
    public int TodayCount => All.Count(t => t.IsToday);
    public int OpenCount => All.Count(t => !t.IsDone);
    public int ClosedCount => All.Count(t => t.IsDone);
    public int MineOpenCount => All.Count(t => !t.IsDone && ForMe(t.Row));
    public bool IsEmpty => Items.Count == 0;
    /// <summary>Open tasks for the Home calendar panel (most important first).</summary>
    public IEnumerable<TaskItem> TodayTasks => All.Where(t => !t.IsDone).OrderByDescending(t => t.IsOverdue).ThenByDescending(t => t.Row.Important).ThenBy(t => t.Row.DueDate ?? DateTime.MaxValue).Take(6);

    public ICommand AddCommand { get; }
    public ICommand ToggleCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand ViewCommand { get; }

    private static bool ForMe(TaskRow r) => r.ToDepartment == null || r.ToDepartment == AppSession.User?.Department;

    public async Task LoadAsync(bool quiet = false)
    {
        if (!AppSession.IsOnline) return;
        try
        {
            if (Targets.Count == 0)
            {
                Targets.Add(new("", "Everyone"));
                var depts = await PromoApi.Instance.DepartmentsAsync();
                DepartmentNames.Set(depts);
                foreach (var d in depts.Where(d => d.Key != "admin").OrderBy(d => d.Sort)) Targets.Add(new(d.Key, d.Name));
            }
            var rows = await PromoApi.Instance.TasksAsync(includeDone: true, 400);
            // new tasks for my section → a notification (not on the first load)
            foreach (var r in rows.Where(r => !_known.Contains(r.Id) && !r.Done && r.CreatedBy != AppSession.User?.Id && ForMe(r)))
                if (!_first) NewForMe?.Invoke(r);
            _known = rows.Select(r => r.Id).ToHashSet();
            _first = false;
            All = rows.Select(r => new TaskItem(r)).ToList();
            Rebuild();
        }
        catch (CloudException ex) { if (!quiet) Status = ex.Message; }
    }

    private void Rebuild()
    {
        var me = AppSession.User?.Id;
        IEnumerable<TaskItem> v = _view switch
        {
            "mine" => All.Where(t => !t.IsDone && ForMe(t.Row)),
            "sent" => All.Where(t => t.Row.CreatedBy == me),
            "done" => All.Where(t => t.IsDone).OrderByDescending(t => t.Row.DoneAt),
            _ => All.Where(t => !t.IsDone),
        };
        if (_view != "done") v = v.OrderBy(t => t.IsDone).ThenByDescending(t => t.IsOverdue).ThenByDescending(t => t.Row.Important).ThenBy(t => t.Row.DueDate ?? DateTime.MaxValue).ThenByDescending(t => t.Row.CreatedAt);
        Items.Clear();
        foreach (var t in v) Items.Add(t);
        foreach (var n in new[] { nameof(OverdueCount), nameof(TodayCount), nameof(OpenCount), nameof(ClosedCount), nameof(MineOpenCount), nameof(IsEmpty), nameof(TodayTasks) })
            OnPropertyChanged(n);
    }

    private async Task AddAsync()
    {
        _busy = true;
        try
        {
            string? orderId = null; var no = _orderNo.Trim().TrimStart('#');
            if (no.Length > 0)
            {
                var hit = (await PromoApi.Instance.SearchOrdersAsync(no, 5)).FirstOrDefault(r => r.OrderNumber.Equals(no, StringComparison.OrdinalIgnoreCase));
                orderId = hit?.Id;
            }
            var row = await PromoApi.Instance.SaveTaskAsync(new
            {
                title = _title.Trim(), body = _body.Trim(), to_department = _to, order_id = orderId, order_number = no,
                important = _important, due_date = _due?.ToString("yyyy-MM-dd"),
            });
            _known.Add(row.Id);
            All.Insert(0, new TaskItem(row));
            NewTitle = ""; NewBody = ""; NewOrderNumber = ""; NewImportant = false; NewDue = null;
            Status = $"✔  Sent to {(row.ToDepartment is { Length: > 0 } d ? DepartmentNames.Of(d) : "everyone")}.";
            Rebuild();
        }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; }
        finally { _busy = false; CommandManager.InvalidateRequerySuggested(); }
    }

    private async Task ToggleAsync(TaskItem t)
    {
        try { t.Row = await PromoApi.Instance.SetTaskDoneAsync(t.Id, !t.IsDone); Rebuild(); }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; t.Row = t.Row; }
    }

    private async Task DeleteAsync(TaskItem t)
    {
        try { await PromoApi.Instance.DeleteTaskAsync(t.Id); All.Remove(t); Rebuild(); }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; }
    }
}
