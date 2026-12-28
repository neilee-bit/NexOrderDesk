using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>1.0 a person in Admin → Activity → People.</summary>
public sealed class PersonRow
{
    public PersonRow(AdminUserRow u, Profile? p) { User = u; Profile = p; }
    public AdminUserRow User { get; }
    public Profile? Profile { get; }
    public string Name => User.DisplayName.Length > 0 ? User.DisplayName : "(no name)";
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    public string Plan => User.IsAdmin ? "Admin" : DepartmentNames.Of(User.Department) + (Profile?.SheetRole is { Length: > 0 } r && r != "none" ? " · " + Cap(r) : "");
    public string Added => User.CreatedAt is { } d ? d.ToLocalTime().ToString("d MMM yyyy") : "-";
    public string LastSignIn => Ago(User.LastSignInAt);
    public string LastUsed => Ago(User.LastSeenAt);
    public bool IsOnline => User.LastSeenAt is { } t && DateTimeOffset.UtcNow - t < TimeSpan.FromMinutes(15);
    public string Version => User.AppVersion.Length > 0 ? "v" + User.AppVersion : "";
    public string State => !User.Active ? "Switched off" : IsOnline ? "Using PromoSys now" : "";
    public bool Matches(string q) => q.Length == 0 || Name.Contains(q, StringComparison.OrdinalIgnoreCase) || Plan.Contains(q, StringComparison.OrdinalIgnoreCase)
                                     || User.AppVersion.Contains(q, StringComparison.OrdinalIgnoreCase);
    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    public static string Ago(DateTimeOffset? t)
    {
        if (t is not { } x) return "Never";
        var d = DateTimeOffset.UtcNow - x;
        if (d.TotalMinutes < 2) return "Just now";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} min ago";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours} h ago";
        if (d.TotalDays < 7) return $"{(int)d.TotalDays} d ago";
        return x.ToLocalTime().ToString("d MMM yyyy");
    }
}

/// <summary>1.0 one line of "what they see" (read-only).</summary>
public sealed record SeeLine(string Glyph, string Name, string Detail, bool On);

/// <summary>1.0 a feature switch in Admin → Activity.</summary>
public sealed class FeatureSwitch : ObservableObject
{
    private readonly AdminActivityViewModel _vm;
    public FeatureSwitch(AdminActivityViewModel vm, string key, string name, string glyph, string hint) { _vm = vm; Key = key; Name = name; Glyph = glyph; Hint = hint; }
    public string Key { get; }
    public string Name { get; }
    public string Glyph { get; }
    public string Hint { get; }
    public bool IsOn { get => Features.Switch(Key); set { if (value != Features.Switch(Key)) _ = _vm.SetFeatureAsync(this, value); } }
    public void Raise() => OnPropertyChanged(nameof(IsOn));
}

/// <summary>1.0 one change in the log, ready to read.</summary>
public sealed class AuditLine
{
    public AuditLine(AuditRow r) { Row = r; }
    public AuditRow Row { get; }
    public string When => Row.At.ToLocalTime().ToString("d MMM, h:mm tt");
    public string Who => Row.ActorName.Length > 0 ? Row.ActorName : "System";
    public string What => $"{Verb} {Thing}{(Row.Target.Length > 0 ? ": " + Row.Target : "")}";
    private string Verb => Row.Op switch { "insert" => "Added", "delete" => "Removed", _ => "Changed" };
    private string Thing => Row.Table switch
    {
        "profiles" => "user", "departments" => "department", "stages" => "stage", "workflows" => "workflow", "app_settings" => "setting", _ => Row.Table,
    };
    public string Changes
    {
        get
        {
            if (Row.Changes.ValueKind != JsonValueKind.Object) return "";
            var parts = new List<string>();
            foreach (var p in Row.Changes.EnumerateObject())
            {
                if (Row.Op != "update") { parts.Add(p.Name); continue; }
                string V(string k) => p.Value.TryGetProperty(k, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString() ?? "", JsonValueKind.Null => "-", _ => v.ToString() } : "";
                parts.Add($"{p.Name}: {Short(V("from"))} → {Short(V("to"))}");
            }
            return Row.Op == "update" ? string.Join("   ·   ", parts) : (parts.Count > 0 ? $"{parts.Count} fields" : "");
        }
    }
    private static string Short(string s) => s.Length > 40 ? s[..39] + "…" : s;
    public bool Matches(string q) => q.Length == 0 || Who.Contains(q, StringComparison.OrdinalIgnoreCase) || What.Contains(q, StringComparison.OrdinalIgnoreCase)
                                     || Changes.Contains(q, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 1.0 Admin → Activity: People (every user, added on, last sign-in, last used, what they are, a search, what they see, a new
/// access code), Errors (every error and who hit it), Feature switches, and the Change log.
/// </summary>
public sealed class AdminActivityViewModel : ObservableObject
{
    private string _page = "people", _search = "", _status = "";
    private bool _busy;
    private List<PersonRow> _people = new();
    private List<AuditLine> _audit = new();
    private PersonRow? _selected;
    private ClientErrorRow? _selectedError;

    public AdminActivityViewModel()
    {
        RefreshCommand = new RelayCommand(async _ => await LoadAsync(), _ => !_busy);
        ClearErrorsCommand = new RelayCommand(async _ => await ClearErrorsAsync(), _ => Errors.Count > 0 && !_busy);
        NewCodeCommand = new RelayCommand(async _ => await NewCodeAsync(), _ => _selected != null && !_busy);
        Switches = Features.All.Select(f => new FeatureSwitch(this, f.Key, f.Name, f.Glyph, f.Hint)).ToList();
        Features.Changed += () => { foreach (var s in Switches) s.Raise(); };
    }

    public ICommand RefreshCommand { get; }
    public ICommand ClearErrorsCommand { get; }
    public ICommand NewCodeCommand { get; }
    public Action<string, string, string>? ShowCode { get; set; }
    /// <summary>The approved orders known on this PC (for "what they see" in Order progress).</summary>
    public Func<IReadOnlyList<OrderRow>>? KnownOrders { get; set; }

    public string Page { get => _page; set { if (Set(ref _page, value ?? "people")) foreach (var n in new[] { nameof(IsPeople), nameof(IsErrors), nameof(IsSwitches), nameof(IsLog) }) OnPropertyChanged(n); } }
    public bool IsPeople { get => _page == "people"; set { if (value) Page = "people"; } }
    public bool IsErrors { get => _page == "errors"; set { if (value) Page = "errors"; } }
    public bool IsSwitches { get => _page == "switches"; set { if (value) Page = "switches"; } }
    public bool IsLog { get => _page == "log"; set { if (value) Page = "log"; } }

    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public string Status { get => _status; set => Set(ref _status, value ?? ""); }

    /// <summary>Finds anyone (name, department, version) - and in the change log, anything.</summary>
    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) { OnPropertyChanged(nameof(People)); OnPropertyChanged(nameof(AuditLines)); } } }
    public IEnumerable<PersonRow> People => _people.Where(p => p.Matches(_search.Trim()));
    public int OnlineCount => _people.Count(p => p.IsOnline);
    public string PeopleSummary => $"{_people.Count} users  ·  {OnlineCount} using PromoSys now";

    public PersonRow? SelectedPerson
    {
        get => _selected;
        set { if (Set(ref _selected, value)) { OnPropertyChanged(nameof(SeeLines)); OnPropertyChanged(nameof(HasSelected)); OnPropertyChanged(nameof(SeeOrdersText)); CommandManager.InvalidateRequerySuggested(); } }
    }
    public bool HasSelected => _selected != null;

    /// <summary>A read-only view of what the selected person sees: the sections, their production sections, what they can do.</summary>
    public IReadOnlyList<SeeLine> SeeLines => _selected?.Profile is { } p ? WhatTheySee(p) : Array.Empty<SeeLine>();
    public string SeeOrdersText
    {
        get
        {
            if (_selected?.Profile is not { } p || KnownOrders?.Invoke() is not { } rows) return "";
            var mine = rows.Where(r => !r.IsCompleted && p.IsRelevant(r)).ToList();
            var act = mine.Count(r => r.CurrentStage is { } c && p.StagePermissions.Contains(c));
            return p.SeesProgress ? $"In Order progress now: {mine.Count} orders, {act} waiting for their sections." : "";
        }
    }

    public static IReadOnlyList<SeeLine> WhatTheySee(Profile p)
    {
        bool owner = p.Department == Workflow.OwnerDept;
        bool quotes = p.IsAdmin || p.CanUseMarketing || p.CanUseClerk || p.CanFinanceCheck || owner || p.SeesSheets;
        bool reports = p.IsAdmin || owner || p.CanFinanceCheck;
        var stages = p.StagePermissions.Select(Workflow.ShortNameOf).ToList();
        var role = p.IsAdmin ? "everything" : p.CanSwitch ? "Order Clerk and Marketing" : p.CanUseClerk ? "Order Clerk" : p.CanUseMarketing ? "Marketing" : "view only";
        return new[]
        {
            new SeeLine("\uE80F", "Home", "Welcome, shortcuts, active orders", p.Active),
            new SeeLine("\uE7BF", "Orders (order sheets)", p.SeesSheets ? "As " + role : "Hidden", p.SeesSheets),
            new SeeLine("\uE916", "Active orders (Order progress)", p.SeesProgress ? (stages.Count > 0 ? "Completes: " + string.Join(", ", stages) : "Sees progress, completes nothing") : "Hidden", p.SeesProgress),
            new SeeLine("\uE8A5", "Quotations", quotes && Features.Switch("quotations") ? "Yes" : "Hidden", quotes && Features.Switch("quotations")),
            new SeeLine("\uE8C7", "Payments", p.IsAdmin || p.CanFinanceCheck ? "Checks and verifies" : p.CanUseMarketing || p.CanUseClerk ? "Adds payments" : "Hidden",
                        p.IsAdmin || p.CanFinanceCheck || p.CanUseMarketing || p.CanUseClerk),
            new SeeLine("\uE9D5", "Finance check", p.SeesFinance ? "Yes" : "Hidden", p.SeesFinance),
            new SeeLine("\uE9F9", "Reports", reports && Features.Switch("reports") ? "Yes" : "Hidden", reports && Features.Switch("reports")),
            new SeeLine("\uE73A", "Tasks", Features.Switch("tasks") ? "Yes" : "Switched off", Features.Switch("tasks") && p.Active),
            new SeeLine("\uE7C1", "Approved / declined / history", string.Join(", ", new[] { p.SeesApproved ? "approved" : "", p.SeesDeclined ? "declined" : "", p.SeesHistory ? "history" : "" }.Where(x => x.Length > 0)) is { Length: > 0 } x ? x : "Hidden",
                        p.SeesApproved || p.SeesDeclined || p.SeesHistory),
            new SeeLine("\uE716", "Users (Admin)", p.IsAdmin ? "Full Admin" : p.IsSectionLeader ? "Section leader (own section)" : "Hidden", p.CanManageUsers),
        };
    }

    // ---- errors
    public ObservableCollection<ClientErrorRow> Errors { get; } = new();
    public bool HasErrors => Errors.Count > 0;
    public ClientErrorRow? SelectedError { get => _selectedError; set => Set(ref _selectedError, value); }

    // ---- switches
    public IReadOnlyList<FeatureSwitch> Switches { get; }
    internal async Task SetFeatureAsync(FeatureSwitch f, bool on)
    {
        try { await Features.SetAsync(f.Key, on); Status = $"{f.Name} is {(on ? "on" : "off")} for everyone" + (on ? "." : " except the Admin."); }
        catch (Exception ex) { Status = "Not saved: " + ex.Message; }
        f.Raise();
    }

    // ---- change log
    public IEnumerable<AuditLine> AuditLines => _audit.Where(a => a.Matches(_search.Trim()));

    public async Task LoadAsync()
    {
        if (_busy) return;
        IsBusy = true; Status = "";
        try
        {
            var api = PromoApi.Instance;
            var users = await api.AdminUsersAsync();
            var profiles = (await api.ProfilesAsync()).ToDictionary(p => p.Id);
            Use(users.Select(u => new PersonRow(u, profiles.TryGetValue(u.Id, out var p) ? p : null)).ToList(),
                await api.ClientErrorsAsync(), (await api.AuditAsync()).Select(a => new AuditLine(a)).ToList());
            await Features.LoadAsync();
        }
        catch (Exception ex) { Status = "Could not load: " + ex.Message; }
        finally { IsBusy = false; }
    }

    /// <summary>For the self-test (no server).</summary>
    internal void Use(List<PersonRow> people, List<ClientErrorRow> errors, List<AuditLine> audit)
    {
        var keep = _selected?.User.Id;
        _people = people;
        Errors.Clear(); foreach (var e in errors) Errors.Add(e);
        _audit = audit;
        foreach (var n in new[] { nameof(People), nameof(PeopleSummary), nameof(OnlineCount), nameof(HasErrors), nameof(AuditLines) }) OnPropertyChanged(n);
        SelectedPerson = _people.FirstOrDefault(p => p.User.Id == keep) ?? _people.FirstOrDefault();
    }

    private async Task ClearErrorsAsync()
    {
        if (MessageBox.Show(Application.Current.MainWindow, $"Remove all {Errors.Count} errors from the list?", AppInfo.ProductName, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try { await PromoApi.Instance.ClearClientErrorsAsync(); Errors.Clear(); OnPropertyChanged(nameof(HasErrors)); Status = "Errors cleared."; }
        catch (Exception ex) { Status = "Not cleared: " + ex.Message; }
    }

    /// <summary>"Send a password reset": a new access code for the person (the old one stops working; shown once).</summary>
    private async Task NewCodeAsync()
    {
        if (_selected == null) return;
        var name = _selected.Name;
        bool self = _selected.User.Id == AppSession.User?.Id;
        var ask = self ? "This is YOUR OWN account. Your current access code stops working at once, and the new one is shown ONLY ONCE.\n\nMake a new access code?"
                       : $"Make a new access code for {name}?\n\nTheir old code stops working at once. Give them the new one (it is shown only once).";
        if (MessageBox.Show(Application.Current.MainWindow, ask, "New access code", MessageBoxButton.OKCancel, self ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.OK) return;
        IsBusy = true;
        try { var code = await PromoApi.Instance.ResetCodeAsync(_selected.User.Id); ShowCode?.Invoke(name, code, ""); Status = $"New access code made for {name}."; }
        catch (Exception ex) { Status = "No new code: " + ex.Message; }
        finally { IsBusy = false; }
    }
}
