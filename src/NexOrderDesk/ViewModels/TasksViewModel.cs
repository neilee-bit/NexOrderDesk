using System.Collections.ObjectModel;
using System.Text;
using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>A task card (board) / row (list).</summary>
public sealed class TaskItem : ObservableObject
{
    private TaskRow _row;
    private bool _isSelected, _isDragging;
    public TaskItem(TaskRow r) { _row = r; }
    public TaskRow Row
    {
        get => _row;
        set
        {
            _row = value;
            foreach (var n in new[] { nameof(Row), nameof(IsDone), nameof(DoneText), nameof(DueText), nameof(IsOverdue), nameof(DueBrush), nameof(Status), nameof(StatusName),
                                      nameof(PriorityName), nameof(PriorityBrush), nameof(HasCategory), nameof(AssigneeText), nameof(Initials), nameof(HasAssignee),
                                      nameof(HasComments), nameof(CanApprove), nameof(WaitsForApproval), nameof(CanEdit), nameof(CanDelete), nameof(CanMove), nameof(HasDue), nameof(HasOrder), nameof(OrderText) })
                OnPropertyChanged(n);
        }
    }
    public string Id => _row.Id;
    public string Status => _row.Status;
    public string StatusName => TasksViewModel.ColumnName(_row.Status);
    public bool IsDone => _row.Status == "done";
    public bool HasBody => _row.Body.Trim().Length > 0;
    public bool HasOrder => _row.OrderNumber.Length > 0;
    public string OrderText => "#" + _row.OrderNumber;
    public string FromText => $"{_row.CreatedByName} → {(_row.ToDepartment is { Length: > 0 } d ? DepartmentNames.Of(d) : "Everyone")}";
    public string SectionText => _row.ToDepartment is { Length: > 0 } d ? DepartmentNames.Of(d) : "Everyone";
    public string WhenText => _row.CreatedAt.ToLocalTime().ToString("dd MMM HH:mm");
    public string DoneText => IsDone ? $"Done by {_row.DoneByName} · {_row.DoneAt?.ToLocalTime():dd MMM HH:mm}" : "";
    public bool IsOverdue => !IsDone && _row.DueDate is { } d && d < DateTime.Today;
    public bool IsToday => !IsDone && (_row.DueDate == DateTime.Today || (_row.DueDate == null && _row.CreatedAt.LocalDateTime.Date == DateTime.Today));
    public string DueText => _row.DueDate is { } d ? (d == DateTime.Today ? "Today" : d == DateTime.Today.AddDays(1) ? "Tomorrow" : d.ToString("dd MMM")) : "";
    public bool HasDue => _row.DueDate != null;
    public Brush DueBrush => IsOverdue ? StatusBrushes.Red : _row.DueDate == DateTime.Today ? StatusBrushes.Amber : StatusBrushes.Grey;
    public string PriorityName => TasksViewModel.PriorityName(_row.Priority);
    public Brush PriorityBrush => TasksViewModel.PriorityBrush(_row.Priority);
    public int PriorityRank => _row.Priority switch { "urgent" => 3, "high" => 2, "medium" => 1, _ => 0 };
    public bool HasCategory => _row.Category.Length > 0;
    public bool HasAssignee => _row.AssignedName.Length > 0;
    public string AssigneeText => HasAssignee ? _row.AssignedName : "Not assigned";
    public string Initials => string.Concat(_row.AssignedName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
    public bool HasComments => _row.CommentCount > 0;
    public bool WaitsForApproval => _row.NeedsApproval && _row.Status == "checking";
    public bool IsMine => _row.AssignedTo != null && _row.AssignedTo == AppSession.User?.Id;

    public bool CanEdit => TasksViewModel.IsManager || _row.CreatedBy == AppSession.User?.Id;
    public bool CanDelete => CanEdit;
    public bool CanMove => TasksViewModel.IsManager || _row.CreatedBy == AppSession.User?.Id || IsMine
                           || _row.ToDepartment == null || _row.ToDepartment == AppSession.User?.Department;
    /// <summary>Checking → Done of a task that needs approval: managers (and the writer).</summary>
    public bool CanApprove => WaitsForApproval && (TasksViewModel.IsManager || _row.CreatedBy == AppSession.User?.Id);

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    public bool IsDragging { get => _isDragging; set => Set(ref _isDragging, value); }
}

/// <summary>A board column: To-do, In Progress, Checking, Done.</summary>
public sealed class TaskColumn : ObservableObject
{
    private bool _isDropTarget;
    public TaskColumn(string key, string name, Brush accent, string hint) { Key = key; Name = name; Accent = accent; Hint = hint; }
    public string Key { get; }
    public string Name { get; }
    public Brush Accent { get; }
    public string Hint { get; }
    public ObservableCollection<TaskItem> Items { get; } = new();
    public int Count => Items.Count;
    public bool IsEmpty => Items.Count == 0;
    public bool IsDropTarget { get => _isDropTarget; set => Set(ref _isDropTarget, value); }
    internal void Changed() { OnPropertyChanged(nameof(Count)); OnPropertyChanged(nameof(IsEmpty)); }
}

/// <summary>A line of the details panel: a comment or what happened.</summary>
public sealed class TaskActivityItem
{
    public TaskActivityItem(TaskActivityRow r) { Row = r; }
    public TaskActivityRow Row { get; }
    public bool IsComment => Row.Kind == "comment";
    public string Who => Row.ActorName.Length > 0 ? Row.ActorName : "Someone";
    public string WhenText => Row.CreatedAt.ToLocalTime().ToString("dd MMM HH:mm");
    public string Text => Row.Kind switch
    {
        "comment" => Row.Message,
        "created" => $"created the task in {TasksViewModel.ColumnName(Row.ToStatus ?? "todo")}",
        "moved" => $"moved it {TasksViewModel.ColumnName(Row.FromStatus ?? "")} → {TasksViewModel.ColumnName(Row.ToStatus ?? "")}",
        "approved" => "approved it (Checking → Done)",
        "sent_back" => $"sent it back to {TasksViewModel.ColumnName(Row.ToStatus ?? "")}",
        "assigned" => Row.Message == "nobody" ? "removed the assignee" : $"assigned it to {Row.Message}",
        "edited" => $"changed {Row.Message}",
        _ => Row.Message,
    };
    public string Glyph => Row.Kind switch { "comment" => "", "created" => "", "approved" => "", "sent_back" => "", "assigned" => "", "edited" => "", _ => "" };
}

/// <summary>
/// v0.6.12 Tasks as a board: To-do, In Progress, Checking, Done. Cards are dragged between columns (asked first, Undo
/// after), filtered by search, category, priority and "assigned to me", or shown as a sortable list. A card opens its
/// details: fields, comments and the history. Everyone sees what is for everyone, for their section, assigned to them
/// or written by them; managers (Admin, Owners, section leaders) see and change everything and approve tasks.
/// </summary>
public sealed class TasksViewModel : ObservableObject
{
    public static readonly string[] Statuses = { "todo", "in_progress", "checking", "done" };
    public static readonly string[] Priorities = { "urgent", "high", "medium", "low" };
    public static readonly string[] DefaultCategories = { "Design", "Printing", "Production", "Finance", "Delivery", "Customer", "Admin", "General" };
    public static string ColumnName(string key) => key switch { "todo" => "To-do", "in_progress" => "In Progress", "checking" => "Checking", "done" => "Done", _ => key };
    public static string PriorityName(string key) => key switch { "urgent" => "Urgent", "high" => "High", "low" => "Low", _ => "Medium" };
    public static Brush PriorityBrush(string key) => key switch { "urgent" => StatusBrushes.Red, "high" => StatusBrushes.Amber, "low" => StatusBrushes.Grey, _ => StatusBrushes.Blue };
    /// <summary>Admin, Owners and section leaders.</summary>
    public static bool IsManager => AppSession.User is { } u && (u.IsAdmin || u.Department == "owner" || u.IsSectionLeader);

    /// <summary>For the self-test: answers "move this card?" instead of a window (null = ask).</summary>
    internal static Func<string, bool>? TestConfirm;
    /// <summary>For the self-test: no server - moves, saves and comments stay on this PC.</summary>
    internal bool TestOffline;
    /// <summary>Offline (self-test): the comments kept on this PC.</summary>
    private readonly Dictionary<string, List<TaskActivityRow>> _offlineActivity = new();

    private string _status = "", _view = "board", _search = "", _category = "", _priority = "", _sort = "priority", _comment = "", _undoText = "";
    private bool _assignedToMe, _sortDesc, _busy;
    private TaskItem? _selected;
    private HashSet<string> _known = new();
    private bool _first = true;
    private (TaskItem Item, string Status, double Position)? _undo;
    private readonly System.Windows.Threading.DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(8) };

    public TasksViewModel()
    {
        Columns = new[]
        {
            new TaskColumn("todo", "To-do", StatusBrushes.Grey, "New and waiting tasks"),
            new TaskColumn("in_progress", "In Progress", StatusBrushes.Blue, "Someone is working on it"),
            new TaskColumn("checking", "Checking", StatusBrushes.Amber, "Done - to be checked or approved"),
            new TaskColumn("done", "Done", StatusBrushes.Green, "Finished"),
        };
        ToggleCommand = new RelayCommand(async p => { if (p is TaskItem t) await MoveAsync(t, t.IsDone ? "todo" : "done", null, ask: false); });
        DeleteCommand = new RelayCommand(async p => { if (p is TaskItem t) await DeleteAsync(t); });
        OpenCommand = new RelayCommand(p => Selected = p as TaskItem);
        CloseDetailsCommand = new RelayCommand(_ => Selected = null);
        NewTaskCommand = new RelayCommand(_ => EditRequested?.Invoke(null), _ => AppSession.IsOnline || TestOffline);
        EditCommand = new RelayCommand(p => { if ((p as TaskItem ?? _selected) is { CanEdit: true } t) EditRequested?.Invoke(t); });
        MoveToCommand = new RelayCommand(async p =>
        {
            if (p is string key && _selected is { } t) await MoveAsync(t, key, null, ask: false);
        });
        ApproveCommand = new RelayCommand(async p => { if ((p as TaskItem ?? _selected) is { CanApprove: true } t) await MoveAsync(t, "done", null, ask: false); });
        UndoCommand = new RelayCommand(async _ => await UndoAsync(), _ => _undo != null);
        AddCommentCommand = new RelayCommand(async _ => await AddCommentAsync(), _ => _selected != null && _comment.Trim().Length > 0 && !_busy);
        ExportCommand = new RelayCommand(_ => ExportRequested?.Invoke());
        SortByCommand = new RelayCommand(p => { if (p is string k) { if (k == _sort) SortDescending = !_sortDesc; else SortKey = k; } });
        ClearFiltersCommand = new RelayCommand(_ => { Search = ""; Category = ""; Priority = ""; AssignedToMe = false; });
        _undoTimer.Tick += (_, _) => { _undoTimer.Stop(); ClearUndo(); };
        try
        {
            var p = UiPrefs.Instance;
            _view = p.TasksView is "list" ? "list" : "board";
            _sort = p.TasksSort.Length > 0 ? p.TasksSort : "priority";
            _confirmMoves = p.TasksConfirmMoves;
        }
        catch { }
    }

    public TaskColumn[] Columns { get; }
    public List<TaskItem> All { get; private set; } = new();
    /// <summary>The list view (filtered and sorted).</summary>
    public ObservableCollection<TaskItem> Items { get; } = new();
    public ObservableCollection<KeyValuePair<string, string>> Targets { get; } = new();
    public ObservableCollection<TaskPerson> People { get; } = new();
    public ObservableCollection<string> Categories { get; } = new(DefaultCategories);
    public ObservableCollection<TaskActivityItem> Activity { get; } = new();
    public event Action<TaskRow>? NewForMe;
    /// <summary>The view opens the New task / Edit task window (null = new).</summary>
    public event Action<TaskItem?>? EditRequested;
    public event Action? ExportRequested;

    public string Status { get => _status; set => Set(ref _status, value ?? ""); }

    // ---- board / list
    public string ViewMode
    {
        get => _view;
        set
        {
            if (value is not ("board" or "list") || !Set(ref _view, value)) return;
            OnPropertyChanged(nameof(IsBoard)); OnPropertyChanged(nameof(IsList));
            try { UiPrefs.Instance.TasksView = value; UiPrefs.Instance.Save(); } catch { }
        }
    }
    public bool IsBoard { get => _view == "board"; set { if (value) ViewMode = "board"; } }
    public bool IsList { get => _view == "list"; set { if (value) ViewMode = "list"; } }

    // ---- filters
    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) Rebuild(); } }
    public string Category { get => _category; set { if (Set(ref _category, value ?? "")) { OnPropertyChanged(nameof(CategoryText)); Rebuild(); } } }
    public string Priority { get => _priority; set { if (Set(ref _priority, value ?? "")) { OnPropertyChanged(nameof(PriorityText)); Rebuild(); } } }
    public bool AssignedToMe { get => _assignedToMe; set { if (Set(ref _assignedToMe, value)) Rebuild(); } }
    public string CategoryText => _category.Length > 0 ? _category : "All categories";
    public string PriorityText => _priority.Length > 0 ? PriorityName(_priority) : "All priorities";
    public bool HasFilters => _search.Length > 0 || _category.Length > 0 || _priority.Length > 0 || _assignedToMe;

    // ---- list sorting
    public static readonly MenuChoice[] SortChoices =
    {
        new("priority", "Priority", ""), new("due", "Due date", ""), new("status", "Column", ""), new("title", "Title", ""),
        new("assignee", "Assigned to", ""), new("category", "Category", ""), new("created", "Created", ""),
    };
    public string SortKey
    {
        get => _sort;
        set
        {
            if (!SortChoices.Any(c => c.Key == value) || !Set(ref _sort, value)) return;
            _sortDesc = false;
            OnPropertyChanged(nameof(SortDescending)); OnPropertyChanged(nameof(SortText));
            try { UiPrefs.Instance.TasksSort = value; UiPrefs.Instance.Save(); } catch { }
            Rebuild();
        }
    }
    public bool SortDescending { get => _sortDesc; set { if (Set(ref _sortDesc, value)) { OnPropertyChanged(nameof(SortText)); Rebuild(); } } }
    public string SortText => (SortChoices.FirstOrDefault(c => c.Key == _sort)?.Name ?? "") + (_sortDesc ? " ↓" : " ↑");

    private bool _confirmMoves = true;
    /// <summary>Ask before a card moves to another column (remembered on this PC).</summary>
    public bool ConfirmMoves
    {
        get => _confirmMoves;
        set { if (Set(ref _confirmMoves, value)) try { UiPrefs.Instance.TasksConfirmMoves = value; UiPrefs.Instance.Save(); } catch { } }
    }

    // ---- counts (dashboard)
    public int TotalCount => All.Count;
    public int OverdueCount => All.Count(t => t.IsOverdue);
    public int TodayCount => All.Count(t => t.IsToday);
    public int OpenCount => All.Count(t => !t.IsDone);
    public int ClosedCount => All.Count(t => t.IsDone);
    public int InProgressCount => All.Count(t => t.Status == "in_progress");
    public int CheckingCount => All.Count(t => t.Status == "checking");
    public int MyCount => All.Count(t => t.IsMine && !t.IsDone);
    public int MineOpenCount => All.Count(t => !t.IsDone && ForMe(t.Row));
    public int ShownCount => Items.Count;
    public bool IsEmpty => Items.Count == 0;
    /// <summary>Open tasks for the Home calendar panel (most important first).</summary>
    public IEnumerable<TaskItem> TodayTasks => All.Where(t => !t.IsDone).OrderByDescending(t => t.IsOverdue).ThenByDescending(t => t.PriorityRank).ThenBy(t => t.Row.DueDate ?? DateTime.MaxValue).Take(6);

    // ---- details
    public TaskItem? Selected
    {
        get => _selected;
        set
        {
            var old = _selected;
            if (!Set(ref _selected, value)) return;
            if (old != null) old.IsSelected = false;
            if (value != null) value.IsSelected = true;
            OnPropertyChanged(nameof(HasSelected));
            NewComment = "";
            Activity.Clear();
            if (value != null) _ = LoadActivityAsync(value);
        }
    }
    public bool HasSelected => _selected != null;
    public string NewComment { get => _comment; set { Set(ref _comment, value ?? ""); CommandManager.InvalidateRequerySuggested(); } }

    // ---- undo
    public bool HasUndo => _undo != null;
    public string UndoText { get => _undoText; private set => Set(ref _undoText, value); }

    public ICommand ToggleCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand OpenCommand { get; }
    public ICommand CloseDetailsCommand { get; }
    public ICommand NewTaskCommand { get; }
    public ICommand EditCommand { get; }
    public ICommand MoveToCommand { get; }
    public ICommand ApproveCommand { get; }
    public ICommand UndoCommand { get; }
    public ICommand AddCommentCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand SortByCommand { get; }
    public ICommand ClearFiltersCommand { get; }

    private static bool ForMe(TaskRow r) => r.ToDepartment == null || r.ToDepartment == AppSession.User?.Department || (r.AssignedTo != null && r.AssignedTo == AppSession.User?.Id);

    // ------------------------------------------------------------------ load
    public async Task LoadAsync(bool quiet = false)
    {
        if (!AppSession.IsOnline || TestOffline) return;
        try
        {
            if (Targets.Count == 0)
            {
                Targets.Add(new("", "Everyone"));
                var depts = await PromoApi.Instance.DepartmentsAsync();
                DepartmentNames.Set(depts);
                foreach (var d in depts.Where(d => d.Key != "admin").OrderBy(d => d.Sort)) Targets.Add(new(d.Key, d.Name));
            }
            if (People.Count == 0)
                try { foreach (var p in await PromoApi.Instance.TaskPeopleAsync()) People.Add(p); } catch (CloudException) { }
            var rows = await PromoApi.Instance.TasksAsync(includeDone: true, 500);
            // new tasks for me → a notification (not on the first load)
            foreach (var r in rows.Where(r => !_known.Contains(r.Id) && r.Status != "done" && r.CreatedBy != AppSession.User?.Id && ForMe(r)))
                if (!_first) NewForMe?.Invoke(r);
            _known = rows.Select(r => r.Id).ToHashSet();
            _first = false;
            SetRows(rows);
        }
        catch (CloudException ex) { if (!quiet) Status = ex.Message; }
    }

    /// <summary>Shows these tasks (keeps the open card and the cards' objects where the task is still there).</summary>
    internal void SetRows(IEnumerable<TaskRow> rows)
    {
        var byId = All.ToDictionary(t => t.Id);
        var list = new List<TaskItem>();
        foreach (var r in rows)
        {
            if (byId.TryGetValue(r.Id, out var t)) { if (!Same(t.Row, r)) t.Row = r; list.Add(t); }
            else list.Add(new TaskItem(r));
        }
        All = list;
        foreach (var c in All.Select(t => t.Row.Category).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!Categories.Contains(c, StringComparer.OrdinalIgnoreCase)) Categories.Add(c);
        if (_selected != null && !All.Contains(_selected)) Selected = null;
        Rebuild();
    }

    private static bool Same(TaskRow a, TaskRow b) => a.UpdatedAt == b.UpdatedAt && a.Status == b.Status && a.Position.Equals(b.Position) && a.CommentCount == b.CommentCount && a.Title == b.Title;

    private bool Matches(TaskItem t)
    {
        if (_assignedToMe && !t.IsMine) return false;
        if (_category.Length > 0 && !t.Row.Category.Equals(_category, StringComparison.OrdinalIgnoreCase)) return false;
        if (_priority.Length > 0 && t.Row.Priority != _priority) return false;
        var q = _search.Trim();
        if (q.Length > 0)
        {
            var hay = $"{t.Row.Title} {t.Row.Body} #{t.Row.OrderNumber} {t.Row.Category} {t.Row.AssignedName} {t.Row.CreatedByName} {t.SectionText}";
            if (!hay.Contains(q.TrimStart('#'), StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    internal void Rebuild()
    {
        var shown = All.Where(Matches).ToList();
        foreach (var c in Columns)
        {
            var want = shown.Where(t => t.Status == c.Key).OrderBy(t => t.Row.Position).ThenByDescending(t => t.Row.CreatedAt).ToList();
            if (!want.SequenceEqual(c.Items)) { c.Items.Clear(); foreach (var t in want) c.Items.Add(t); }
            c.Changed();
        }
        IEnumerable<TaskItem> sorted = _sort switch
        {
            "due" => shown.OrderBy(t => t.Row.DueDate ?? DateTime.MaxValue),
            "status" => shown.OrderBy(t => Array.IndexOf(Statuses, t.Status)).ThenBy(t => t.Row.Position),
            "title" => shown.OrderBy(t => t.Row.Title, StringComparer.OrdinalIgnoreCase),
            "assignee" => shown.OrderBy(t => t.HasAssignee ? 0 : 1).ThenBy(t => t.Row.AssignedName, StringComparer.OrdinalIgnoreCase),
            "category" => shown.OrderBy(t => t.HasCategory ? 0 : 1).ThenBy(t => t.Row.Category, StringComparer.OrdinalIgnoreCase),
            "created" => shown.OrderByDescending(t => t.Row.CreatedAt),
            _ => shown.OrderByDescending(t => t.PriorityRank).ThenBy(t => t.Row.DueDate ?? DateTime.MaxValue),
        };
        var list = sorted.ToList();
        if (_sortDesc) list.Reverse();
        Items.Clear();
        foreach (var t in list) Items.Add(t);
        foreach (var n in new[] { nameof(TotalCount), nameof(OverdueCount), nameof(TodayCount), nameof(OpenCount), nameof(ClosedCount), nameof(InProgressCount),
                                  nameof(CheckingCount), nameof(MyCount), nameof(MineOpenCount), nameof(ShownCount), nameof(IsEmpty), nameof(TodayTasks), nameof(HasFilters) })
            OnPropertyChanged(n);
    }

    // ------------------------------------------------------------------ move (drag and drop)
    /// <summary>The position for a card put at <paramref name="index"/> of a column (between its neighbours).</summary>
    internal double PositionAt(TaskColumn col, int? index, TaskItem moving)
    {
        var items = col.Items.Where(t => t != moving).ToList();
        if (items.Count == 0) return 0;
        int i = Math.Clamp(index ?? 0, 0, items.Count);
        if (i == 0) return items[0].Row.Position - 1;
        if (i >= items.Count) return items[^1].Row.Position + 1;
        return (items[i - 1].Row.Position + items[i].Row.Position) / 2;
    }

    public TaskColumn ColumnOf(string key) => Columns.First(c => c.Key == key);

    /// <summary>
    /// Moves a card to a column (index = where in it; null = on top). Asks first when moving to another column (unless
    /// switched off), shows it at once, then saves; on an error it goes back. Undo for a few seconds after.
    /// </summary>
    public async Task<bool> MoveAsync(TaskItem t, string status, int? index, bool ask = true)
    {
        if (!Statuses.Contains(status) || _busy) return false;
        if (!t.CanMove) { Status = "⚠  This task is for another section."; return false; }
        bool otherColumn = status != t.Status;
        if (otherColumn && t.Row.NeedsApproval && (status == "done" || t.Status == "done") && !t.CanApproveOrWriter())
        {
            Status = "⚠  A manager approves this task: move it to Checking.";
            return false;
        }
        if (ask && otherColumn && _confirmMoves && !Confirm($"Move \"{t.Row.Title}\" from {ColumnName(t.Status)} to {ColumnName(status)}?")) return false;
        var col = ColumnOf(status);
        var before = (t.Status, t.Row.Position);
        double pos = PositionAt(col, index, t);
        if (!otherColumn && Math.Abs(pos - t.Row.Position) < 1e-9) return false;
        var row = t.Row.Copy(); row.Status = status; row.Position = pos;
        t.Row = row; Rebuild();
        _busy = true;
        try
        {
            if (!TestOffline) t.Row = await PromoApi.Instance.MoveTaskAsync(t.Id, status, pos, before.Status);
            Rebuild();
            if (otherColumn)
            {
                _undo = (t, before.Status, before.Position);
                UndoText = $"Moved \"{Trim(t.Row.Title)}\" to {ColumnName(status)}";
                OnPropertyChanged(nameof(HasUndo));
                _undoTimer.Stop(); _undoTimer.Start();
                CommandManager.InvalidateRequerySuggested();
                if (_selected == t) _ = LoadActivityAsync(t);
            }
            return true;
        }
        catch (CloudException ex)
        {
            var back = t.Row.Copy(); back.Status = before.Status; back.Position = before.Position; t.Row = back; Rebuild();
            Status = "⚠  " + ex.Message;
            _ = LoadAsync(true);
            return false;
        }
        finally { _busy = false; }
    }

    private static string Trim(string s) => s.Length > 40 ? s[..40] + "…" : s;

    private bool Confirm(string question)
    {
        if (TestConfirm != null) return TestConfirm(question);
        var owner = System.Windows.Application.Current?.MainWindow;
        return System.Windows.MessageBox.Show(owner!, question + "\n\n(Turn this question off under View ▾ → Ask before moving.)", "Move task",
                   System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) == System.Windows.MessageBoxResult.Yes;
    }

    private async Task UndoAsync()
    {
        if (_undo is not { } u) return;
        ClearUndo();
        _busy = true;
        var col = ColumnOf(u.Status);
        try
        {
            var row = u.Item.Row.Copy(); var from = row.Status; row.Status = u.Status; row.Position = u.Position;
            u.Item.Row = row; Rebuild();
            if (!TestOffline) u.Item.Row = await PromoApi.Instance.MoveTaskAsync(u.Item.Id, u.Status, u.Position, from);
            Rebuild();
            Status = $"Moved back to {col.Name}.";
        }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; _ = LoadAsync(true); }
        finally { _busy = false; }
    }

    private void ClearUndo()
    {
        _undo = null; UndoText = "";
        OnPropertyChanged(nameof(HasUndo));
        CommandManager.InvalidateRequerySuggested();
    }

    // ------------------------------------------------------------------ new / edit / delete
    /// <summary>Saves the New task / Edit task window (null = done, else the message to show).</summary>
    public async Task<string?> SaveAsync(TaskItem? editing, TaskDraft d)
    {
        if (d.Title.Trim().Length == 0) return "Write the task.";
        try
        {
            string? orderId = null; var no = d.OrderNumber.Trim().TrimStart('#');
            if (no.Length > 0 && !TestOffline)
            {
                var hit = (await PromoApi.Instance.SearchOrdersAsync(no, 5)).FirstOrDefault(r => r.OrderNumber.Equals(no, StringComparison.OrdinalIgnoreCase));
                orderId = hit?.Id;
            }
            TaskRow row;
            if (TestOffline)
            {
                row = editing?.Row.Copy() ?? new TaskRow { Id = Guid.NewGuid().ToString(), CreatedAt = DateTimeOffset.Now, CreatedBy = AppSession.User?.Id, CreatedByName = AppSession.UserName, Status = d.Status };
                row.Title = d.Title.Trim(); row.Body = d.Body.Trim(); row.Category = d.Category.Trim(); row.Priority = d.Priority; row.ToDepartment = d.ToDepartment.Length > 0 ? d.ToDepartment : null;
                row.AssignedTo = d.AssignedTo; row.AssignedName = People.FirstOrDefault(p => p.Id == d.AssignedTo)?.DisplayName ?? ""; row.NeedsApproval = d.NeedsApproval;
                row.OrderNumber = no; row.DueDateText = d.Due?.ToString("yyyy-MM-dd"); row.UpdatedAt = DateTimeOffset.Now;
                if (editing == null) row.Position = All.Where(t => t.Status == row.Status).Select(t => t.Row.Position).DefaultIfEmpty(1).Min() - 1;
            }
            else
            {
                row = await PromoApi.Instance.SaveTaskAsync(new
                {
                    id = editing?.Id, title = d.Title.Trim(), body = d.Body.Trim(), to_department = d.ToDepartment, order_id = orderId, order_number = no,
                    priority = d.Priority, category = d.Category.Trim(), due_date = d.Due?.ToString("yyyy-MM-dd"), assigned_to = d.AssignedTo,
                    needs_approval = d.NeedsApproval, status = d.Status,
                });
            }
            _known.Add(row.Id);
            if (editing != null) editing.Row = row;
            else All.Insert(0, new TaskItem(row));
            if (row.Category.Length > 0 && !Categories.Contains(row.Category, StringComparer.OrdinalIgnoreCase)) Categories.Add(row.Category);
            Status = editing != null ? "✔  Task saved." : $"✔  Task added to {ColumnName(row.Status)}" + (row.AssignedName.Length > 0 ? $" for {row.AssignedName}." : ".");
            Rebuild();
            if (editing != null && _selected == editing) _ = LoadActivityAsync(editing);
            return null;
        }
        catch (CloudException ex) { return ex.Message; }
    }

    private async Task DeleteAsync(TaskItem t)
    {
        if (!t.CanDelete) return;
        if (TestConfirm == null)
        {
            var owner = System.Windows.Application.Current?.MainWindow;
            if (System.Windows.MessageBox.Show(owner!, $"Delete the task \"{t.Row.Title}\"?\n\nIts comments and history are deleted too.", "Delete task",
                    System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.Yes) return;
        }
        else if (!TestConfirm("delete")) return;
        try
        {
            if (!TestOffline) await PromoApi.Instance.DeleteTaskAsync(t.Id);
            All.Remove(t);
            if (_selected == t) Selected = null;
            Rebuild();
            Status = "Task deleted.";
        }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; }
    }

    // ------------------------------------------------------------------ details: history and comments
    private async Task LoadActivityAsync(TaskItem t)
    {
        if (TestOffline)
        {
            if (_offlineActivity.TryGetValue(t.Id, out var kept)) foreach (var r in kept) Activity.Add(new TaskActivityItem(r));
            return;
        }
        if (!AppSession.IsOnline) return;
        try
        {
            var rows = await PromoApi.Instance.TaskActivityAsync(t.Id);
            if (_selected != t) return;
            Activity.Clear();
            foreach (var r in rows) Activity.Add(new TaskActivityItem(r));
        }
        catch (CloudException ex) { Status = ex.Message; }
    }

    private async Task AddCommentAsync()
    {
        if (_selected is not { } t || _comment.Trim().Length == 0) return;
        _busy = true;
        try
        {
            var a = TestOffline
                ? new TaskActivityRow { TaskId = t.Id, Kind = "comment", Message = _comment.Trim(), ActorName = AppSession.UserName, CreatedAt = DateTimeOffset.Now }
                : await PromoApi.Instance.AddTaskCommentAsync(t.Id, _comment.Trim());
            Activity.Add(new TaskActivityItem(a));
            if (TestOffline) { if (!_offlineActivity.TryGetValue(t.Id, out var kept)) _offlineActivity[t.Id] = kept = new(); kept.Add(a); }
            var row = t.Row.Copy(); row.CommentCount++; t.Row = row;
            NewComment = "";
        }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; }
        finally { _busy = false; CommandManager.InvalidateRequerySuggested(); }
    }

    // ------------------------------------------------------------------ export
    /// <summary>The shown tasks as CSV (opens in Excel).</summary>
    public string ExportCsv()
    {
        static string C(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
        var sb = new StringBuilder();
        sb.AppendLine("Title,Column,Priority,Category,Assigned to,Section,Order,Due,Needs approval,Created by,Created,Done,Details");
        foreach (var t in Items)
            sb.AppendLine(string.Join(",", C(t.Row.Title), C(t.StatusName), C(t.PriorityName), C(t.Row.Category), C(t.Row.AssignedName), C(t.SectionText),
                C(t.Row.OrderNumber), C(t.Row.DueDate?.ToString("yyyy-MM-dd") ?? ""), t.Row.NeedsApproval ? "Yes" : "No", C(t.Row.CreatedByName),
                C(t.Row.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm")), C(t.Row.DoneAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? ""), C(t.Row.Body)));
        return sb.ToString();
    }

    /// <summary>v0.6.14 the shown tasks as a formatted Excel sheet.</summary>
    public void ExportExcel(string path)
    {
        var items = Items.ToList();
        Services.XlsxWriter.Write(path, "Tasks", "Tasks", $"{items.Count} tasks   ·   generated {DateTime.Now:dd MMM yyyy, hh:mm tt} by {AppSession.UserName}",
            new Services.XlsxColumn[] { new("Title", 30), new("Column", 0), new("Priority", 0), new("Category", 0), new("Assigned To", 0), new("Section", 0), new("Order", 0),
                new("Due", 0, Services.XlsxKind.Date), new("Needs Approval", 0), new("Created By", 0), new("Created", 0, Services.XlsxKind.Date), new("Done", 0, Services.XlsxKind.Date), new("Details", 40) },
            items.Select(t => new object?[] { t.Row.Title, t.StatusName, t.PriorityName, t.Row.Category, t.Row.AssignedName, t.SectionText, t.Row.OrderNumber, t.Row.DueDate,
                t.Row.NeedsApproval ? "Yes" : "No", t.Row.CreatedByName, t.Row.CreatedAt.LocalDateTime, t.Row.DoneAt?.LocalDateTime, t.Row.Body }),
            new object?[] { $"Total ({items.Count} tasks)" });
    }
}

/// <summary>What the New task / Edit task window gives back.</summary>
public sealed record TaskDraft(string Title, string Body, string Category, string Priority, string? AssignedTo, string ToDepartment,
                               string OrderNumber, DateTime? Due, bool NeedsApproval, string Status);

internal static class TaskItemRules
{
    /// <summary>Managers or the writer may move a task that needs approval into or out of Done.</summary>
    public static bool CanApproveOrWriter(this TaskItem t) => TasksViewModel.IsManager || t.Row.CreatedBy == AppSession.User?.Id;
}
