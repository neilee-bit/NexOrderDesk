using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.ViewModels;

/// <summary>A tick box for one production section in the Admin user editor.</summary>
public sealed class StagePermission : ObservableObject
{
    private bool _on, _allowed = true;
    public StagePermission(StageInfo s) { Stage = s; }
    public StageInfo Stage { get; }
    public string Name => $"{Stage.Seq}. {Stage.Name}";
    public bool IsOn { get => _on; set => Set(ref _on, value && _allowed); }
    /// <summary>False when the department may not hold this section (Production Manager rules).</summary>
    public bool IsAllowed { get => _allowed; set { if (Set(ref _allowed, value) && !value) IsOn = false; } }
}

/// <summary>Admin: users, access codes, departments and permissions.</summary>
public sealed partial class AdminViewModel : ObservableObject
{
    private Profile? _selected;
    private Profile _edit = new();
    private bool _busy, _isNew;
    private string _message = "", _newDeptName = "";

    /// <param name="leaderMode">A section leader (not Admin): manages the people of the own department only.</param>
    /// <param name="viceMode">1.0.3 a Vice-Admin: sees everyone and adds new users (no codes, deleting or company settings).</param>
    public AdminViewModel(bool leaderMode = false, bool viceMode = false)
    {
        IsLeaderMode = leaderMode || viceMode;
        IsViceMode = viceMode;
        InitExtras();
        Sections = new ObservableCollection<StagePermission>(Workflow.Stages.Where(s => s.Key != Workflow.OrderReceived).Select(s => new StagePermission(s)));
        NewUserCommand = new RelayCommand(_ => StartNew(), _ => !IsLeaderMode || IsViceMode);
        SaveCommand = new RelayCommand(async _ => await SaveAsync(), _ => !_busy && _edit.DisplayName.Trim().Length > 0 && (!IsViceMode || _isNew));
        ResetCodeCommand = new RelayCommand(async _ => await ResetCodeAsync(), _ => !IsLeaderMode && !_busy && !_isNew && _selected != null);
        MakeLoginCommands();                                                            // 1.0.3
        DeleteCommand = new RelayCommand(async _ => await DeleteAsync(), _ => !IsLeaderMode && !_busy && !_isNew && _selected != null && _selected.Id != AppSession.User?.Id);
        PresetCommand = new RelayCommand(_ => ApplyPreset());
        AddDepartmentCommand = new RelayCommand(async _ => await AddDepartmentAsync(), _ => !_busy && _newDeptName.Trim().Length > 1);
        RefreshCommand = new RelayCommand(async _ => await LoadAsync());
    }

    /// <summary>Shows a newly created / reset access code (set by the window).</summary>
    /// <summary>Shows a new access code once: (name, code, login name).</summary>
    public Action<string, string, string>? ShowCode { get; set; }

    public ObservableCollection<Profile> Users { get; } = new();
    public ObservableCollection<Department> Departments { get; } = new();
    public ObservableCollection<StagePermission> Sections { get; }
    public IReadOnlyList<string> SheetRoles { get; } = new[] { "none", "clerk", "marketing" };

    public ICommand NewUserCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand ResetCodeCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand PresetCommand { get; }
    public ICommand AddDepartmentCommand { get; }
    public ICommand RefreshCommand { get; }

    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public string Message { get => _message; private set { if (Set(ref _message, value)) OnPropertyChanged(nameof(HasMessage)); } }
    public bool HasMessage => _message.Length > 0;
    public bool IsNew { get => _isNew; private set { if (Set(ref _isNew, value)) { OnPropertyChanged(nameof(EditTitle)); OnPropertyChanged(nameof(SaveText)); OnPropertyChanged(nameof(CanEditDetails)); } } }
    public string EditTitle => _isNew ? "New user" : "Edit user";
    public string SaveText => _isNew ? "Create user + access code" : "Save changes";
    public string NewDepartmentName { get => _newDeptName; set { if (Set(ref _newDeptName, value ?? "")) CommandManager.InvalidateRequerySuggested(); } }

    public Profile? SelectedUser
    {
        get => _selected;
        set { if (Set(ref _selected, value) && value != null) Edit(value.Clone(), false); }
    }

    // ---- fields of the user being edited
    public string EditName { get => _edit.DisplayName; set { _edit.DisplayName = value ?? ""; OnPropertyChanged(); CommandManager.InvalidateRequerySuggested(); } }
    public Department? EditDepartment
    {
        get => Departments.FirstOrDefault(d => d.Key == _edit.Department);
        set
        {
            if (value == null || value.Key == _edit.Department) return;
            _edit.Department = value.Key;
            if (value.Key == Workflow.OwnerDept)
            {
                // v0.6 Owners: the access of the preset (everything except the Admin / developer parts)
                var o = Workflow.Preset(value.Key, _edit.DisplayName);
                _edit.CanViewSheets = o.CanViewSheets; _edit.SheetRole = o.SheetRole; _edit.CanSwitchLayout = o.CanSwitchLayout;
                _edit.CanFinanceCheck = o.CanFinanceCheck; _edit.CanViewProgress = o.CanViewProgress;
                _edit.CanViewApproved = o.CanViewApproved; _edit.CanViewDeclined = o.CanViewDeclined; _edit.CanViewHistory = o.CanViewHistory;
                OnPropertyChanged(string.Empty);
            }
            OnPropertyChanged();
            UpdateAllowedSections();
            OnPropertyChanged(nameof(IsProductionManager));
        }
    }
    public bool IsProductionManager => _edit.Department == Workflow.ProductionManagerDept;
    public bool EditIsAdmin { get => _edit.IsAdmin; set { _edit.IsAdmin = value; OnPropertyChanged(); } }
    public bool EditActive { get => _edit.Active; set { _edit.Active = value; OnPropertyChanged(); } }
    // 1.0.3 Vice-Admin (adds users, deletes orders), copying from order sheets, approving new orders
    public bool EditViceAdmin { get => _edit.IsViceAdmin; set { _edit.IsViceAdmin = value; OnPropertyChanged(); } }
    public bool EditCopy { get => _edit.CanCopySheets; set { _edit.CanCopySheets = value; OnPropertyChanged(); } }
    public bool EditApprover { get => _edit.CanApproveOrders; set { _edit.CanApproveOrders = value; OnPropertyChanged(); } }
    public bool EditSheets { get => _edit.CanViewSheets; set { _edit.CanViewSheets = value; OnPropertyChanged(); } }
    public bool EditProgress { get => _edit.CanViewProgress; set { _edit.CanViewProgress = value; OnPropertyChanged(); } }
    public bool RoleNone { get => _edit.SheetRole == "none"; set { if (value) SetRole("none"); } }
    public bool RoleClerk { get => _edit.SheetRole == "clerk"; set { if (value) SetRole("clerk"); } }
    public bool RoleMarketing { get => _edit.SheetRole == "marketing"; set { if (value) SetRole("marketing"); } }
    public bool EditApproved { get => _edit.CanViewApproved; set { _edit.CanViewApproved = value; OnPropertyChanged(); } }
    public bool EditDeclined { get => _edit.CanViewDeclined; set { _edit.CanViewDeclined = value; OnPropertyChanged(); } }
    public bool EditHistory { get => _edit.CanViewHistory; set { _edit.CanViewHistory = value; OnPropertyChanged(); } }
    public bool EditLeader { get => _edit.IsSectionLeader; set { _edit.IsSectionLeader = value; OnPropertyChanged(); } }
    /// <summary>v0.3 Finance Checking: checks price, advance and payment documents before the Order Clerk.</summary>
    public bool EditFinance { get => _edit.CanFinanceCheck; set { _edit.CanFinanceCheck = value; OnPropertyChanged(); } }
    public bool EditSwitch { get => _edit.CanSwitchLayout; set { _edit.CanSwitchLayout = value && _edit.SheetRole != "none"; OnPropertyChanged(); } }
    public bool CanSwitchEnabled => _edit.SheetRole != "none";
    public string EditCodeHint => _isNew ? "A code is created when you save" : (_edit.CodeHint.Length > 0 ? "Code ends with …" + _edit.CodeHint : "");

    private void SetRole(string r)
    {
        _edit.SheetRole = r;
        if (r == "none") _edit.CanSwitchLayout = false;
        foreach (var n in new[] { nameof(RoleNone), nameof(RoleClerk), nameof(RoleMarketing), nameof(EditSwitch), nameof(CanSwitchEnabled) }) OnPropertyChanged(n);
    }

    private void Edit(Profile p, bool isNew)
    {
        _edit = p; IsNew = isNew;
        foreach (var s in Sections) s.IsAllowed = true;
        foreach (var s in Sections) s.IsOn = p.StagePermissions.Contains(s.Stage.Key);
        UpdateAllowedSections();
        foreach (var n in new[] { nameof(EditName), nameof(EditDepartment), nameof(IsProductionManager), nameof(EditIsAdmin), nameof(EditActive),
                     nameof(EditSheets), nameof(EditProgress), nameof(RoleNone), nameof(RoleClerk), nameof(RoleMarketing), nameof(EditSwitch),
                     nameof(CanSwitchEnabled), nameof(EditCodeHint), nameof(EditApproved), nameof(EditDeclined), nameof(EditHistory), nameof(EditLeader), nameof(EditFinance),
                     nameof(EditViceAdmin), nameof(EditCopy), nameof(EditApprover) })
            OnPropertyChanged(n);
        LoginShown();
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>v0.2: every section - including the final approval - can be given to anyone (e.g. the Order Clerk marks
    /// orders OK when the Production Manager asks). A section leader can only hand out the sections they hold themselves.</summary>
    private void UpdateAllowedSections()
    {
        var mine = AppSession.User?.StagePermissions ?? new List<string>();
        foreach (var s in Sections) s.IsAllowed = !IsLeaderMode || IsViceMode || mine.Contains(s.Stage.Key);
    }

    private void StartNew()
    {
        _selected = null; OnPropertyChanged(nameof(SelectedUser));
        var dept = Departments.FirstOrDefault(d => d.Key == "marketing") ?? Departments.FirstOrDefault();
        Edit(Workflow.Preset(dept?.Key ?? "marketing", ""), true);
        Message = "Enter the name, choose the department (Apply department defaults fills the permissions) and save.";
    }

    private void ApplyPreset()
    {
        var p = Workflow.Preset(_edit.Department, _edit.DisplayName);
        p.Id = _edit.Id; p.CodeHint = _edit.CodeHint; p.Active = _edit.Active;
        Edit(p, _isNew);
    }

    private Profile Collect()
    {
        _edit.StagePermissions = Workflow.CleanPermissions(_edit.Department, Sections.Where(s => s.IsOn).Select(s => s.Stage.Key));
        return _edit;
    }

    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            var depts = await PromoApi.Instance.DepartmentsAsync();
            var users = await PromoApi.Instance.ProfilesAsync();
            if (IsViceMode) users = users.Where(u => !u.IsAdmin).ToList();               // 1.0.3 Vice-Admin
            else if (IsLeaderMode)
                users = users.Where(u => u.Department == AppSession.User?.Department && !u.IsAdmin).ToList();
            Departments.Clear(); foreach (var d in depts) Departments.Add(d);
            var keep = _selected?.Id;
            foreach (var u in users) u.DepartmentLabel = depts.FirstOrDefault(d => d.Key == u.Department)?.Name ?? u.Department;
            Users.Clear(); foreach (var u in users) Users.Add(u); OnPropertyChanged(nameof(ApproverChoices)); OnPropertyChanged(nameof(ApproverId));
            var sel = Users.FirstOrDefault(u => u.Id == keep) ?? Users.FirstOrDefault();
            _selected = sel; OnPropertyChanged(nameof(SelectedUser));
            if (sel != null) Edit(sel.Clone(), false); else if (!IsLeaderMode || IsViceMode) StartNew();
            OnPropertyChanged(nameof(EditDepartment));
            if (!IsLeaderMode) await LoadExtrasAsync();
        }
        catch (CloudException ex) { Message = ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task SaveAsync()
    {
        var p = Collect();
        if (p.DisplayName.Trim().Length == 0) { Message = "Enter the user's name."; return; }
        IsBusy = true;
        try
        {
            if (_isNew)
            {
                var (id, code) = await PromoApi.Instance.CreateUserAsync(p);
                _selected = new Profile { Id = id };
                Message = $"{p.DisplayName} created.";
                IsBusy = false;
                await LoadAsync();
                ShowCode?.Invoke(p.DisplayName, code, PromoApi.Instance.LastCreatedLoginName);
            }
            else if (IsLeaderMode)
            {
                await PromoApi.Instance.LeaderUpdateAsync(p.Id, p.StagePermissions, p.Active);
                Message = $"Saved. {p.DisplayName} sees the changes the next time they sign in.";
                IsBusy = false;
                await LoadAsync();
            }
            else
            {
                await PromoApi.Instance.UpdateProfileAsync(p);
                Message = $"Saved. {p.DisplayName} sees the changes the next time they sign in.";
                IsBusy = false;
                await LoadAsync();
            }
        }
        catch (CloudException ex) { Message = ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task ResetCodeAsync()
    {
        if (_selected == null) return;
        bool self = _selected.Id == AppSession.User?.Id;
        var question = self
            ? "This is YOUR OWN account.\n\nYour current access code" + (_selected.HasPassword ? " and password stop" : " stops") + " working immediately. The new code is shown ONLY ONCE - " +
              "write it down or press 'Copy code' before closing, or you cannot sign in again.\n\nMake a new code for yourself?"
            : $"Make a new access code for {_selected.DisplayName}?\n\nThe old code stops working immediately.";
        if (MessageBox.Show(Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive), question,
                "New access code", MessageBoxButton.OKCancel, self ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.OK) return;
        IsBusy = true;
        try
        {
            var code = await PromoApi.Instance.ResetCodeAsync(_selected.Id);
            var name = _selected.DisplayName;
            var login = _selected.LoginText;
            IsBusy = false;
            await LoadAsync();
            ShowCode?.Invoke(name, code, login);
        }
        catch (CloudException ex) { Message = ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task DeleteAsync()
    {
        if (_selected == null) return;
        if (MessageBox.Show(Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive), $"Delete the account of {_selected.DisplayName}?\n\nTheir orders and history stay. To only block the account, untick Active instead.",
                "Delete user", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        IsBusy = true;
        try
        {
            await PromoApi.Instance.DeleteUserAsync(_selected.Id);
            _selected = null;
            IsBusy = false;
            await LoadAsync();
            Message = "User deleted.";
        }
        catch (CloudException ex) { Message = ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task AddDepartmentAsync()
    {
        var name = _newDeptName.Trim();
        var key = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) && c < 128 ? c : '_').ToArray()).Trim('_');
        while (key.Contains("__")) key = key.Replace("__", "_");
        if (key.Length < 2 || !char.IsLetter(key[0])) key = "dept_" + key;
        if (Departments.Any(d => d.Key == key || d.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { Message = "This department already exists."; return; }
        IsBusy = true;
        try
        {
            await PromoApi.Instance.AddDepartmentAsync(key, name, (Departments.Count + 1) * 10 + 100);
            NewDepartmentName = "";
            Message = $"Department \"{name}\" added.";
            IsBusy = false;
            await LoadAsync();
        }
        catch (CloudException ex) { Message = ex.Message; }
        finally { IsBusy = false; }
    }
}
