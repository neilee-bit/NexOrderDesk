using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>A stage in the workflow editor: in the workflow or not, in the workflow's order.</summary>
public sealed class WorkflowStageItem : ObservableObject
{
    private bool _on;
    public WorkflowStageItem(StageInfo s, bool on) { Stage = s; _on = on; }
    public StageInfo Stage { get; }
    public string Name => Stage.Name + (Stage.Skippable ? "  (done automatically when skipped)" : "");
    public bool IsOn { get => _on; set => Set(ref _on, value); }
}

/// <summary>An order type that uses the workflow being edited.</summary>
public sealed class WorkflowTypeItem : ObservableObject
{
    private bool _on;
    public WorkflowTypeItem(string id, string name, bool on) { Id = id; Name = name; _on = on; }
    public string Id { get; }
    public string Name { get; }
    public bool IsOn { get => _on; set => Set(ref _on, value); }
}

/// <summary>Admin tabs added in v0.2: production workflows, company server storage and backups, default options for all PCs.</summary>
public sealed partial class AdminViewModel
{
    private WorkflowDef? _wf;
    private string _wfName = "", _completeWith = "", _newStageName = "", _storagePath = "", _storageStatus = "", _optionsStatus = "";
    private bool _wfActive = true;

    public bool IsLeaderMode { get; }

    // ---- tabs: Users · Workflows · Storage & backups · Default options
    private string _tab = "users";
    private void SetTab(string t)
    {
        _tab = t;
        foreach (var n in new[] { nameof(TabUsers), nameof(TabWorkflows), nameof(TabStorage), nameof(TabOptions), nameof(TabCustomers), nameof(TabQuotes), nameof(TabBuildBrain), nameof(TabActivity) }) OnPropertyChanged(n);
        if (t == "buildbrain") BuildBrainOpened?.Invoke();
        if (t == "activity") ActivityOpened?.Invoke();
        if (t == "storage") OnPropertyChanged(nameof(ArchiveText));
        if (t == "customers") _ = LoadCustomersAsync();
    }
    public bool TabUsers { get => _tab == "users"; set { if (value) SetTab("users"); } }
    /// <summary>1.0 Admin → Activity (full Admin).</summary>
    public bool TabActivity { get => _tab == "activity"; set { if (value && IsFullAdmin) SetTab("activity"); } }
    public Action? ActivityOpened { get; set; }
    /// <summary>v0.6.14 Admin → Build Brain (only the full Admin sees the tab bar).</summary>
    public bool TabBuildBrain { get => _tab == "buildbrain"; set { if (value && IsFullAdmin) SetTab("buildbrain"); } }
    public Action? BuildBrainOpened { get; set; }
    public bool TabWorkflows { get => _tab == "workflows"; set { if (value) SetTab("workflows"); } }
    public bool TabStorage { get => _tab == "storage"; set { if (value) SetTab("storage"); } }
    public bool TabOptions { get => _tab == "options"; set { if (value) SetTab("options"); } }
    public bool TabCustomers { get => _tab == "customers"; set { if (value) SetTab("customers"); } }
    /// <summary>v0.5: letterheads (Pro / Iro) and the AI quotation assistant.</summary>
    public bool TabQuotes { get => _tab == "quotes"; set { if (value) SetTab("quotes"); } }

    // ---- v0.4 registered customers (name + phone): the Admin corrects, merges by renaming, deletes
    public ObservableCollection<CustomerRow> CustomerList { get; } = new();
    private CustomerRow? _selCustomer;
    private string _custName = "", _custPhone = "", _custFilter = "", _custStatus = "";
    public CustomerRow? SelectedCustomer
    {
        get => _selCustomer;
        set { if (Set(ref _selCustomer, value)) { CustName = value?.Name ?? ""; CustPhone = value?.Phone ?? ""; CustAddress = (value?.Address ?? "").Replace("\n", Environment.NewLine); } }
    }
    public string CustName { get => _custName; set => Set(ref _custName, value ?? ""); }
    public string CustPhone { get => _custPhone; set => Set(ref _custPhone, value ?? ""); }
    private string _custAddress = "";
    public string CustAddress { get => _custAddress; set => Set(ref _custAddress, value ?? ""); }
    public string CustStatus { get => _custStatus; set => Set(ref _custStatus, value ?? ""); }
    public string CustFilter { get => _custFilter; set { if (Set(ref _custFilter, value ?? "")) FillCustomers(); } }
    private System.Windows.Input.ICommand? _custSave, _custNew, _custDelete;
    public System.Windows.Input.ICommand CustSaveCommand => _custSave ??= new RelayCommand(async _ => await SaveCustomerAsync());
    public System.Windows.Input.ICommand CustNewCommand => _custNew ??= new RelayCommand(_ => { SelectedCustomer = null; CustName = ""; CustPhone = ""; CustAddress = ""; CustStatus = "New customer: type the name and phone, then Save."; });
    public System.Windows.Input.ICommand CustDeleteCommand => _custDelete ??= new RelayCommand(async _ => await DeleteCustomerAsync(), _ => _selCustomer != null);

    private async Task LoadCustomersAsync()
    {
        await CustomerStore.LoadAsync(force: true);
        FillCustomers();
        CustStatus = $"{CustomerStore.All.Count} registered customers. Marketing, the Order Clerk and Finance get them suggested while typing.";
    }

    private void FillCustomers()
    {
        var f = _custFilter.Trim();
        CustomerList.Clear();
        foreach (var c in CustomerStore.All.Where(c => f.Length == 0 || c.Name.Contains(f, StringComparison.OrdinalIgnoreCase) || c.Phone.Contains(f)
                                                     || c.Address.Contains(f, StringComparison.OrdinalIgnoreCase)))
            CustomerList.Add(c);
    }

    private async Task SaveCustomerAsync()
    {
        try
        {
            // v0.5: with the address (save_customer; the Admin can change every customer)
            CustomerRow c;
            if (_selCustomer == null && CustomerStore.Find(CustName) != null) { CustStatus = $"⚠  \"{CustName.Trim()}\" is registered already - pick it in the list to change it."; return; }
            try { c = await CustomerStore.SaveAsync(_selCustomer?.Id, CustName, CustPhone, CustAddress); }
            catch (CloudException ex) when (ex.Message.Contains("save_customer"))
            {
                c = await PromoApi.Instance.AdminSaveCustomerAsync(_selCustomer?.Id, CustName, CustPhone);   // before the v0.5 database update
                CustomerStore.Replace(CustomerStore.All.Where(x => x.Id != c.Id).Append(c).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase));
            }
            FillCustomers();
            SelectedCustomer = CustomerList.FirstOrDefault(x => x.Id == c.Id);
            CustStatus = $"✔  {c.Name} saved.";
        }
        catch (CloudException ex) { CustStatus = "⚠  " + ex.Message; }
    }

    private async Task DeleteCustomerAsync()
    {
        if (_selCustomer is not { } c) return;
        if (System.Windows.MessageBox.Show($"Delete the customer \"{c.Name}\"? Orders keep the name they have.", AppInfo.ProductName,
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;
        try
        {
            await PromoApi.Instance.AdminDeleteCustomerAsync(c.Id);
            CustomerStore.Replace(CustomerStore.All.Where(x => x.Id != c.Id));
            FillCustomers(); SelectedCustomer = null;
            CustStatus = $"✔  {c.Name} deleted.";
        }
        catch (CloudException ex) { CustStatus = "⚠  " + ex.Message; }
    }
    public bool IsFullAdmin => !IsLeaderMode;
    public string WindowTitle => IsLeaderMode ? "My team - sections and access" : "Admin";
    public string WindowHint => IsLeaderMode
        ? "Section leader: give the people of your department the sections you hold, or switch an account off."
        : "Access codes, departments, permissions, production workflows, company server storage and default options.";

    public ObservableCollection<WorkflowDef> Workflows { get; } = new();
    public ObservableCollection<WorkflowStageItem> WorkflowStages { get; } = new();
    public ObservableCollection<WorkflowTypeItem> WorkflowTypes { get; } = new();
    public ObservableCollection<KeyValuePair<string, string>> CompleteWithChoices { get; } = new();

    public ICommand NewWorkflowCommand { get; private set; } = null!;
    public ICommand SaveWorkflowCommand { get; private set; } = null!;
    public ICommand DeleteWorkflowCommand { get; private set; } = null!;
    public ICommand MoveStageUpCommand { get; private set; } = null!;
    public ICommand MoveStageDownCommand { get; private set; } = null!;
    public ICommand AddStageCommand { get; private set; } = null!;
    public ICommand BrowseStorageCommand { get; private set; } = null!;
    public ICommand TestStorageCommand { get; private set; } = null!;
    public ICommand SaveStorageCommand { get; private set; } = null!;
    public ICommand BackupNowCommand { get; private set; } = null!;
    public ICommand OpenServerFolderCommand { get; private set; } = null!;
    public ICommand ImportOldPdfsCommand { get; private set; } = null!;
    public ICommand PublishOptionsCommand { get; private set; } = null!;
    public ICommand ImportAndPublishCommand { get; private set; } = null!;

    // ---- v0.6.1 testing features (company settings)
    // ---- v0.6.10 "Finance first" (company setting, ON after the update)
    private bool _financeFirst = true, _ffLoaded;
    /// <summary>Order Clerk orders wait for FIN. OK: no printing, not in Active orders / Order Progress until Finance says OK.</summary>
    public bool FinanceFirst
    {
        get => _financeFirst;
        set { if (Set(ref _financeFirst, value) && _ffLoaded) _ = SaveFinanceFirstAsync(value); }
    }
    private async Task SaveFinanceFirstAsync(bool on)
    {
        try
        {
            int released = await PromoApi.Instance.SetFinanceFirstAsync(on);
            await Cloud.PrintApproval.LoadAsync();
            Message = on ? "Approval before printing is on: orders the Order Clerk approves wait for the approver before printing and production."
                         : "Approval before printing is off: Print and PDF open right after an order is submitted."
                           + (released > 0 ? $" {released} waiting order(s) were released to production." : "");
        }
        catch (Exception ex)
        {
            Message = "Could not save: " + ex.Message;
            _ffLoaded = false; FinanceFirst = !on; _ffLoaded = true;
        }
    }

    // ---- v0.7.3 approval before printing: the one approver (Finance / an Owner; the Admin always can)
    public sealed record ApproverChoice(string Id, string Name);
    private string _approverId = "";
    private bool _approverLoaded;
    /// <summary>Active Finance and Owner accounts (and "Any Finance / Owner").</summary>
    public IReadOnlyList<ApproverChoice> ApproverChoices => new[] { new ApproverChoice("", "Any Finance / Owner") }
        .Concat(Users.Where(u => u.Active && (u.CanFinanceCheck || u.Department == Cloud.Workflow.OwnerDept || u.IsAdmin))
                     .OrderBy(u => u.DisplayName).Select(u => new ApproverChoice(u.Id, u.DisplayName + (u.IsAdmin ? " (Admin)" : u.Department == Cloud.Workflow.OwnerDept ? " (Owner)" : " (Finance)"))))
        .ToList();
    public string ApproverId
    {
        get => _approverId;
        set { if (Set(ref _approverId, value ?? "") && _approverLoaded) _ = SaveApproverAsync(_approverId); }
    }
    private async Task SaveApproverAsync(string id)
    {
        try
        {
            await PromoApi.Instance.SetPrintApproverAsync(id);
            await Cloud.PrintApproval.LoadAsync();
            Message = id.Length == 0 ? "Any Finance or Owner account can approve orders for printing." : $"{Cloud.PrintApproval.ApproverName} approves orders for printing (the Admin can too).";
        }
        catch (Exception ex) { Message = "Could not save: " + ex.Message; }
    }

    // ---- v0.6.2 animation style for everyone
    private string _animStyle = Core.Motion.Style;
    private bool _animLoaded;
    public IReadOnlyList<string> AnimationStyles { get; } = new[] { "Simple (default, like v0.6.0)", "Flow (smooth view changes, cards lift)", "Showcase (shimmer, cards one by one, logo reveal)" };
    /// <summary>Index into AnimationStyles; saved right away.</summary>
    public int AnimationStyleIndex
    {
        get => Math.Max(0, Array.IndexOf(Core.Motion.Styles, _animStyle));
        set
        {
            var v = Core.Motion.Styles[Math.Clamp(value, 0, Core.Motion.Styles.Length - 1)];
            if (v == _animStyle) return;
            _animStyle = v; OnPropertyChanged();
            if (_animLoaded) _ = SaveAnimationsAsync(v);
        }
    }
    private async Task SaveAnimationsAsync(string style)
    {
        try
        {
            await PromoApi.Instance.SaveSettingAsync("animations", new AnimationSetting { Style = style });
            Core.Motion.Style = style;
            Message = $"Animation style \"{Core.Motion.StyleName(style)}\" is set for everyone (other PCs within a minute).";
        }
        catch (Exception ex) { Message = "Could not save: " + ex.Message; }
    }

    private async Task LoadTestingAsync()
    {
        try { if ((await PromoApi.Instance.SettingAsync<AnimationSetting>("animations"))?.Style is { } st && Core.Motion.Styles.Contains(st)) _animStyle = st; }
        catch { /* offline */ }
        try
        {
            var ff = await PromoApi.Instance.SettingAsync<FinanceFirstSetting>("finance_first");
            _financeFirst = ff?.Enabled ?? true; _approverId = ff?.Approver ?? "";
            Cloud.PrintApproval.Use(ff);
        }
        catch { /* offline */ }
        _ffLoaded = true; OnPropertyChanged(nameof(FinanceFirst));
        _approverLoaded = true; OnPropertyChanged(nameof(ApproverChoices)); OnPropertyChanged(nameof(ApproverId));
        _animLoaded = true;
        OnPropertyChanged(nameof(AnimationStyleIndex));
    }

    private void InitExtras()
    {
        _ = LoadTestingAsync();
        NewWorkflowCommand = new RelayCommand(_ => EditWorkflow(new WorkflowDef { Key = "", Name = "New workflow",
            Stages = new() { Workflow.OrderReceived, Workflow.Design, Workflow.FinalApproval }, Sort = (Workflows.Count + 1) * 10 }), _ => !_busy);
        SaveWorkflowCommand = new RelayCommand(async _ => await SaveWorkflowAsync(), _ => !_busy && _wf != null && _wfName.Trim().Length > 1);
        DeleteWorkflowCommand = new RelayCommand(async _ => await DeleteWorkflowAsync(), _ => !_busy && _wf is { Key.Length: > 0 } && _wf.Key != "full");
        MoveStageUpCommand = new RelayCommand(p => Move(p as WorkflowStageItem, -1));
        MoveStageDownCommand = new RelayCommand(p => Move(p as WorkflowStageItem, +1));
        AddStageCommand = new RelayCommand(async _ => await AddStageAsync(), _ => !_busy && _newStageName.Trim().Length > 1);
        BrowseStorageCommand = new RelayCommand(_ => BrowseStorage());
        TestStorageCommand = new RelayCommand(async _ => await TestStorageAsync(), _ => _storageMode != "cloud");
        SaveStorageCommand = new RelayCommand(async _ => await SaveStorageAsync(), _ => !_busy);
        BackupNowCommand = new RelayCommand(async _ => await BackupNowAsync(), _ => !_busy && FileStore.UseCompany);
        OpenServerFolderCommand = new RelayCommand(_ => OpenServerFolder(), _ => FileStore.UseCompany);
        ImportOldPdfsCommand = new RelayCommand(async _ => await ImportOldPdfsAsync(), _ => !_busy && FileStore.UseCompany);
        MoveOnlineFilesCommand = new RelayCommand(async _ => await MoveOnlineFilesAsync(), _ => !_busy && FileStore.UseCompany);
        ArchiveOldCommand = new RelayCommand(async _ => await ArchiveOldOrdersAsync(), _ => !_busy && FileStore.UseCompany);
        NameFoldersCommand = new RelayCommand(async _ => await NameOrderFoldersAsync(), _ => !_busy && FileStore.UseServer);
        UsageCommand = new RelayCommand(async _ => await LoadUsageAsync());
        PublishOptionsCommand = new RelayCommand(async _ => await PublishOptionsAsync(), _ => !_busy);
        ImportAndPublishCommand = new RelayCommand(async _ => await ImportAndPublishAsync(), _ => !_busy);
        LoadStorageFields();
    }
    public ICommand MoveOnlineFilesCommand { get; private set; } = null!;
    public ICommand ArchiveOldCommand { get; private set; } = null!;
    public ICommand NameFoldersCommand { get; private set; } = null!;
    public ICommand UsageCommand { get; private set; } = null!;

    private async Task LoadExtrasAsync()
    {
        try
        {
            var stages = await PromoApi.Instance.StagesAsync();
            var wfs = await PromoApi.Instance.WorkflowsAsync();
            Workflow.LoadCatalog(stages, wfs);
            Workflows.Clear(); foreach (var w in wfs.OrderBy(w => w.Sort).ThenBy(w => w.Name)) Workflows.Add(w);
            // sections list follows the stages online (new stages added by the Admin appear)
            var keepOn = Sections.Where(x => x.IsOn).Select(x => x.Stage.Key).ToHashSet();
            Sections.Clear();
            foreach (var st in Workflow.Stages.Where(x => x.Key != Workflow.OrderReceived))
                Sections.Add(new StagePermission(st) { IsOn = keepOn.Contains(st.Key) || _edit.StagePermissions.Contains(st.Key) });
            UpdateAllowedSections();
            EditWorkflow(Workflows.FirstOrDefault(w => w.Key == _wf?.Key) ?? Workflows.FirstOrDefault());
        }
        catch (CloudException ex) { Message = "Workflows: " + ex.Message + " (the database upgrade for v0.2 may be missing)"; }
        try
        {
            await CentralSync.PullAsync();
            LoadStorageFields();
            _ = LoadUsageAsync();
            OptionsStatus = CentralSync.OptionsVersion > 0
                ? $"Published version {CentralSync.OptionsVersion} by {CentralSync.OptionsBy} on {TimeText.Full(CentralSync.OptionsAt)}. This PC uses version {SettingsService.Instance.CentralOptionsVersion}."
                : "No default options published yet - every PC uses its own lists.";
        }
        catch (CloudException) { }
    }

    // ================================================================ workflows
    public WorkflowDef? SelectedWorkflow
    {
        get => _wf;
        set { if (value != null && value != _wf) EditWorkflow(value); }
    }
    public string WorkflowName { get => _wfName; set { if (Set(ref _wfName, value ?? "")) CommandManager.InvalidateRequerySuggested(); } }
    public bool WorkflowActive { get => _wfActive; set => Set(ref _wfActive, value); }
    /// <summary>Stage whose Done also completes the order ("" = the final approval is a separate step).</summary>
    public string CompleteWith { get => _completeWith; set => Set(ref _completeWith, value ?? ""); }
    public string NewStageName { get => _newStageName; set { if (Set(ref _newStageName, value ?? "")) CommandManager.InvalidateRequerySuggested(); } }
    public bool HasWorkflow => _wf != null;

    private void EditWorkflow(WorkflowDef? w)
    {
        _wf = w?.Clone();
        OnPropertyChanged(nameof(SelectedWorkflow)); OnPropertyChanged(nameof(HasWorkflow));
        WorkflowStages.Clear(); WorkflowTypes.Clear(); CompleteWithChoices.Clear();
        if (_wf == null) return;
        WorkflowName = _wf.Name; WorkflowActive = _wf.Active;
        foreach (var k in _wf.Stages) if (Workflow.Find(k) is { } st) WorkflowStages.Add(new WorkflowStageItem(st, true));
        foreach (var st in Workflow.Stages.Where(x => !_wf.Stages.Contains(x.Key))) WorkflowStages.Add(new WorkflowStageItem(st, false));
        foreach (var t in SettingsService.Instance.OrderTypes) WorkflowTypes.Add(new WorkflowTypeItem(t.Id, t.Name, _wf.OrderTypes.Contains(t.Id)));
        foreach (var id in _wf.OrderTypes.Where(id => SettingsService.Instance.OrderTypes.All(t => t.Id != id))) WorkflowTypes.Add(new WorkflowTypeItem(id, id, true));
        CompleteWithChoices.Add(new("", "No - the final approval is a separate step"));
        foreach (var st in Workflow.Stages.Where(x => x.Key != Workflow.FinalApproval && x.Key != Workflow.OrderReceived))
            CompleteWithChoices.Add(new(st.Key, $"Yes - {st.Name} done completes the order"));
        CompleteWith = _wf.CompleteWithStage ?? "";
    }

    private void Move(WorkflowStageItem? item, int dir)
    {
        if (item == null) return;
        int i = WorkflowStages.IndexOf(item), j = i + dir;
        if (i < 0 || j < 0 || j >= WorkflowStages.Count) return;
        WorkflowStages.Move(i, j);
    }

    private async Task SaveWorkflowAsync()
    {
        if (_wf == null) return;
        var stages = WorkflowStages.Where(x => x.IsOn).Select(x => x.Stage.Key).ToList();
        if (!stages.Contains(Workflow.OrderReceived)) stages.Insert(0, Workflow.OrderReceived);
        if (stages[0] != Workflow.OrderReceived) { stages.Remove(Workflow.OrderReceived); stages.Insert(0, Workflow.OrderReceived); }
        if (!stages.Contains(Workflow.FinalApproval)) stages.Add(Workflow.FinalApproval);
        if (stages[^1] != Workflow.FinalApproval) { stages.Remove(Workflow.FinalApproval); stages.Add(Workflow.FinalApproval); }
        if (_completeWith.Length > 0 && !stages.Contains(_completeWith)) { Message = $"\"{Workflow.NameOf(_completeWith)}\" is not in this workflow."; return; }
        var types = WorkflowTypes.Where(t => t.IsOn).Select(t => t.Id).ToList();
        // an order type belongs to one workflow: take it out of the others
        var clash = Workflows.Where(w => w.Key != _wf.Key && w.OrderTypes.Intersect(types).Any()).ToList();
        var key = _wf.Key.Length > 0 ? _wf.Key : MakeKey(_wfName);
        var w = new WorkflowDef { Key = key, Name = _wfName.Trim(), Stages = stages, OrderTypes = types,
                                  CompleteWithStage = _completeWith.Length > 0 ? _completeWith : null, Sort = _wf.Sort, Active = _wfActive };
        IsBusy = true;
        try
        {
            foreach (var c in clash)
            {
                var copy = c.Clone(); copy.OrderTypes = copy.OrderTypes.Except(types).ToList();
                await PromoApi.Instance.SaveWorkflowAsync(copy);
            }
            await PromoApi.Instance.SaveWorkflowAsync(w);
            _wf = w;
            Message = $"Workflow \"{w.Name}\" saved: {string.Join(" → ", stages.Select(Workflow.ShortNameOf))}. New approvals use it; orders already in production keep their stages.";
            IsBusy = false;
            await LoadExtrasAsync();
        }
        catch (CloudException ex) { Message = ex.Message; }
        finally { IsBusy = false; }
    }

    private string MakeKey(string name)
    {
        var k = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) && c < 128 ? c : '_').ToArray()).Trim('_');
        while (k.Contains("__")) k = k.Replace("__", "_");
        if (k.Length < 2 || !char.IsLetter(k[0])) k = "wf_" + k;
        var key = k; int n = 2;
        while (Workflows.Any(w => w.Key == key)) key = k + "_" + n++;
        return key;
    }

    private async Task DeleteWorkflowAsync()
    {
        if (_wf == null || _wf.Key.Length == 0) return;
        if (MessageBox.Show(ActiveWindow(), $"Delete the workflow \"{_wf.Name}\"?\n\nOrders already in production keep their stages. Its order types use the GMT workflow from now on.",
                "Delete workflow", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        IsBusy = true;
        try
        {
            await PromoApi.Instance.DeleteWorkflowAsync(_wf.Key);
            _wf = null;
            IsBusy = false;
            await LoadExtrasAsync();
            Message = "Workflow deleted.";
        }
        catch (CloudException ex) { Message = ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task AddStageAsync()
    {
        var name = _newStageName.Trim();
        if (Workflow.Stages.Any(st => st.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { Message = "This section already exists."; return; }
        var key = MakeKey(name).Replace("wf_", "st_");
        // new sections go before the final approval
        int seq = Workflow.Stages.Where(st => st.Key != Workflow.FinalApproval).Select(st => st.Seq).DefaultIfEmpty(0).Max() + 1;
        IsBusy = true;
        try
        {
            await PromoApi.Instance.AddStageAsync(key, name, seq, skippable: false);
            NewStageName = "";
            IsBusy = false;
            await LoadExtrasAsync();
            Message = $"Section \"{name}\" added. Tick it in a workflow and give it to the people who do it (Users tab).";
        }
        catch (CloudException ex) { Message = ex.Message; }
        finally { IsBusy = false; }
    }

    // ================================================================ company storage (PromoSys Server / shared folder), Supabase usage
    private string _storageMode = "cloud", _serverUrl = "", _serverKey = "", _usageText = "", _archiveMonths = "6";
    public bool StorageServer { get => _storageMode == "server"; set { if (value) SetStorageMode("server"); } }
    public bool StorageNetwork { get => _storageMode == "network"; set { if (value) SetStorageMode("network"); } }
    public bool StorageCloud { get => _storageMode == "cloud"; set { if (value) SetStorageMode("cloud"); } }
    private void SetStorageMode(string m)
    {
        _storageMode = m;
        foreach (var n in new[] { nameof(StorageServer), nameof(StorageNetwork), nameof(StorageCloud) }) OnPropertyChanged(n);
        CommandManager.InvalidateRequerySuggested();
    }
    public string StoragePath { get => _storagePath; set { if (Set(ref _storagePath, value ?? "")) CommandManager.InvalidateRequerySuggested(); } }
    public string ServerUrl { get => _serverUrl; set { if (Set(ref _serverUrl, value ?? "")) CommandManager.InvalidateRequerySuggested(); } }
    public string ServerKey { get => _serverKey; set { if (Set(ref _serverKey, value ?? "")) CommandManager.InvalidateRequerySuggested(); } }
    public string StorageStatus { get => _storageStatus; private set => Set(ref _storageStatus, value); }
    public string UsageText { get => _usageText; private set => Set(ref _usageText, value); }
    public string ArchiveMonths { get => _archiveMonths; set => Set(ref _archiveMonths, value ?? ""); }
    public string ArchiveText => FileStore.UseCompany
        ? (FileStore.UseServer ? "Order history: on the PromoSys Server (searched there by every PC)." : $"{OrderArchive.Count} orders in the archive index on this PC.")
          + (FileStore.OutboxCount > 0 ? $"  {FileStore.OutboxCount} file(s) on this PC are waiting for the server." : "")
        : "Set up the company server first.";

    private StorageConfig Draft() => new()
    {
        Mode = _storageMode, Path = _storagePath.Trim(), Url = CompanyServer.NormalizeUrl(_serverUrl), Key = _serverKey.Trim(),
    };

    private void LoadStorageFields()
    {
        var c = FileStore.Config;
        _storagePath = c.Path; _serverUrl = c.Url; _serverKey = c.Key;
        SetStorageMode(c.Mode is "server" or "network" ? c.Mode : "cloud");
        foreach (var n in new[] { nameof(StoragePath), nameof(ServerUrl), nameof(ServerKey), nameof(ArchiveText) }) OnPropertyChanged(n);
    }

    private void BrowseStorage()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Company server folder for PromoSys (shared folder, e.g. \\\\192.168.1.20\\PromoSys)" };
        if (_storagePath.Length > 2) d.InitialDirectory = _storagePath;
        if (d.ShowDialog() == true) StoragePath = d.FolderName;
    }

    private async Task TestStorageAsync()
    {
        StorageStatus = "Testing…";
        var c = Draft();
        if (c.Mode == "cloud") { StorageStatus = "Online only: nothing to test."; return; }
        var (ok, msg) = await FileStore.TestAsync(c);
        StorageStatus = (ok ? "✔  " : "⚠  ") + msg + (ok && c.Mode == "network" && _storagePath.Length > 1 && char.IsLetter(_storagePath[0]) && _storagePath[1] == ':'
            ? "  Tip: use the network path (\\\\server-IP\\share) rather than a drive letter, so every PC finds it." : "");
    }

    private async Task SaveStorageAsync()
    {
        var c = Draft();
        if (c.Mode != "cloud")
        {
            var (ok, msg) = await FileStore.TestAsync(c);
            if (!ok) { StorageStatus = "⚠  " + msg; return; }
        }
        IsBusy = true;
        try
        {
            await CentralSync.SaveStorageAsync(c);
            StorageStatus = c.Mode switch
            {
                "server" => $"✔  Saved. Every PC keeps new order files (PDFs, pictures, attachments) and the order history on the PromoSys Server {c.Url}. Only order details and progress stay online.",
                "network" => $"✔  Saved. Every PC keeps new order files in {c.Path}. Only order details and progress stay online.",
                _ => "✔  Saved. New order files are kept online."
            };
            OnPropertyChanged(nameof(ArchiveText));
            _ = FileStore.FlushOutboxAsync();
        }
        catch (CloudException ex) { StorageStatus = "⚠  " + ex.Message; }
        finally { IsBusy = false; CommandManager.InvalidateRequerySuggested(); }
    }

    private void OpenServerFolder()
    {
        if (FileStore.UseServer) SheetOutput.OpenFile(FileStore.Config.Url);          // the server's status page
        else if (FileStore.UseCompany) SheetOutput.OpenFile(FileStore.Root);
    }

    private async Task BackupNowAsync()
    {
        IsBusy = true;
        StorageStatus = "Making a backup…";
        try
        {
            var data = await PromoApi.Instance.BackupAsync();
            var name = $"promosys-{DateTime.Now:yyyy-MM-dd-HHmm}-manual.json";
            var json = System.Text.Json.JsonSerializer.Serialize(new { made_at = DateTimeOffset.Now, made_by = AppSession.UserName, data });
            if (FileStore.Server is { } srv)
            {
                await srv.PutBackupAsync(name, json);
                var files = await srv.RunBackupAsync();
                StorageStatus = $"✔  Online data saved on the server ({name}). Files: {files}";
            }
            else
            {
                var path = Path.Combine(FileStore.Root, "backups", name);
                await Task.Run(() => FileStore.WriteAtomicText(path, json));
                StorageStatus = "✔  Backup saved: " + path;
            }
        }
        catch (Exception ex) { StorageStatus = "⚠  " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task ImportOldPdfsAsync()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Folder with old order PDFs (e.g. Documents\\NexOrderDesk)" };
        var docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NexOrderDesk");
        if (Directory.Exists(docs)) d.InitialDirectory = docs;
        if (d.ShowDialog() != true) return;
        IsBusy = true;
        StorageStatus = "Importing…";
        try
        {
            var progress = new Progress<string>(s => StorageStatus = s);
            int n = await OrderArchive.ImportOldPdfsAsync(d.FolderName, progress);
            await OrderArchive.RefreshAsync(force: true);
            StorageStatus = $"✔  {n} old order PDFs imported into the order history (Order Progress search, Approved / Declined → History).";
            OnPropertyChanged(nameof(ArchiveText));
        }
        catch (Exception ex) { StorageStatus = "⚠  " + ex.Message; }
        finally { IsBusy = false; }
    }

    /// <summary>Supabase free plan: database and file storage used.</summary>
    private async Task LoadUsageAsync()
    {
        try
        {
            var u = await PromoApi.Instance.UsageAsync();
            double Mb(long b) => b / 1048576.0;
            long db = u.TryGetProperty("database_bytes", out var d) ? d.GetInt64() : 0;
            long files = 0, bytes = 0;
            if (u.TryGetProperty("storage", out var st) && st.ValueKind == System.Text.Json.JsonValueKind.Object)
                foreach (var b in st.EnumerateObject()) { files += b.Value.GetProperty("files").GetInt64(); bytes += b.Value.GetProperty("bytes").GetInt64(); }
            int orders = u.TryGetProperty("orders", out var o) ? o.GetInt32() : 0;
            int withSheet = u.TryGetProperty("orders_with_sheet", out var ws) ? ws.GetInt32() : 0;
            var level = Mb(db) > 700 || Mb(bytes) > 700 ? "⚠  Too high: archive old orders and move files to the server now." :
                        Mb(db) > 400 || Mb(bytes) > 400 ? "Getting close to 500 MB: archive old orders / move files to the server." : "✔  Well below the 500 MB target.";
            UsageText = $"Online database: {Mb(db):0.0} MB  ·  online files: {files} ({Mb(bytes):0.0} MB)  ·  orders: {orders} ({withSheet} with the full sheet online).  {level}";
        }
        catch (CloudException ex) { UsageText = "Usage: " + ex.Message; }
    }

    /// <summary>Copies files kept online (from older versions or when the server was off) to the company server, updates the
    /// orders to point there and removes them online.</summary>
    private async Task MoveOnlineFilesAsync()
    {
        if (!FileStore.UseCompany) { StorageStatus = "Set up the company server first."; return; }
        if (MessageBox.Show(ActiveWindow(), "Move every file stored online to the company server?\n\nThe orders are updated to open them from the server, then the online copies are removed. This can take a while.",
                "Move online files", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        IsBusy = true;
        int moved = 0, failed = 0;
        try
        {
            foreach (var bucket in new[] { "sheet-assets", "documents", "attachments" })
            {
                var list = await CloudClient.Instance.ListObjectsAsync(bucket);
                foreach (var (path, _) in list)
                {
                    StorageStatus = $"Moving {bucket}: {moved} done…";
                    try
                    {
                        var data = await CloudClient.Instance.DownloadAsync(bucket, path);
                        var reference = await FileStore.SaveAsync(bucket, path, data, "application/octet-stream");
                        if (!FileStore.IsLan(reference)) throw new CloudException("The company server is not reachable.", offline: true);
                        if (bucket != "sheet-assets") await PromoApi.Instance.RelocateFileAsync(bucket, path, reference);   // pictures are found by name
                        await CloudClient.Instance.DeleteObjectsAsync(bucket, new[] { path });
                        moved++;
                    }
                    catch (CloudException ex) when (ex.IsOffline) { throw; }
                    catch (CloudException) { failed++; }
                }
            }
            StorageStatus = $"✔  {moved} files moved to the company server" + (failed > 0 ? $", {failed} could not be moved (try again)." : ".");
        }
        catch (CloudException ex) { StorageStatus = $"⚠  {ex.Message} ({moved} moved so far - run it again to continue)."; }
        finally { IsBusy = false; }
        await LoadUsageAsync();
    }

    /// <summary>Sends the details of every order to the PromoSys Server, which makes / renames a readable folder for each one:
    /// Orders\yyyy-MM\"4455 - Customer - Order name - Coordinator" with its PDFs, attachments and "Order details.txt".</summary>
    private async Task NameOrderFoldersAsync()
    {
        if (FileStore.Server is not { } srv) { StorageStatus = "Set up the PromoSys Server first."; return; }
        IsBusy = true;
        int sent = 0;
        try
        {
            for (int offset = 0; ; offset += 500)
            {
                StorageStatus = $"Naming order folders on the server: {sent} orders…";
                var page = await PromoApi.Instance.AllOrdersPageAsync(offset);
                if (page.Count == 0) break;
                var infos = page.Where(r => Guid.TryParse(r.Id, out _)).ToDictionary(r => r.Id, r => new ServerOrderInfo
                {
                    OrderNumber = r.OrderNumber, OrderName = r.OrderName, Customer = r.Customer, CustomerNo = r.CustomerNumber, Coordinator = r.Coordinator,
                    TypeName = r.OrderTypeName.Replace(" Order", "", StringComparison.OrdinalIgnoreCase), DeliveryDate = r.DeliveryDateText ?? "",
                    OrderDate = (r.ApprovedAt ?? r.CreatedAt).ToString("o"),
                    Status = r.ProductionStatus == "completed" ? "completed" : r.Status,
                });
                sent += await srv.PutOrderInfosAsync(infos);
                if (page.Count < 500) break;
            }
            var st = await srv.PingAsync();
            StorageStatus = $"✔  {sent} orders named on the server - {st.OrderFolders} order folders in {st.OrdersPath}.";
        }
        catch (CloudException ex) { StorageStatus = $"⚠  {ex.Message} ({sent} orders done - run it again to continue)."; }
        finally { IsBusy = false; }
    }

    /// <summary>Completed orders older than N months: the full sheet stays on the company server only.</summary>
    private async Task ArchiveOldOrdersAsync()
    {
        if (!FileStore.UseCompany) { StorageStatus = "Set up the company server first."; return; }
        if (!int.TryParse(_archiveMonths, out var months) || months < 1) { StorageStatus = "Enter the number of months (1 or more)."; return; }
        IsBusy = true;
        int n = 0;
        try
        {
            var before = DateTimeOffset.Now.AddMonths(-months);
            while (true)
            {
                var batch = await PromoApi.Instance.ArchivableAsync(before, 50);
                if (batch.Count == 0) break;
                foreach (var r in batch)
                {
                    StorageStatus = $"Archiving old orders: {n} done…";
                    if (r.Sheet is not { } sheet) continue;
                    var header = new OrderHeader
                    {
                        OrderNumber = r.OrderNumber, OrderName = r.OrderName, Customer = r.Customer, CustomerNumber = r.CustomerNumber,
                        Coordinator = r.Coordinator, DeliveryDate = r.DeliveryDate, OrderTypeId = r.OrderTypeId, OrderTypeName = r.OrderTypeName, Layout = r.Layout,
                    };
                    await OrderArchive.SaveAsync(header, r.Id, sheet, r.PdfPath, null, r.ApprovedAt ?? r.CreatedAt);
                    // only when the server really has it
                    if (await OrderArchive.LoadSheetAsync(r.Id) == null) throw new CloudException("The company server did not keep the order - archiving stopped.", offline: true);
                    await PromoApi.Instance.ArchiveSheetAsync(r.Id, "server");
                    n++;
                }
            }
            StorageStatus = $"✔  {n} old orders archived: their full sheets are on the company server; the online rows keep the details for progress and search.";
        }
        catch (CloudException ex) { StorageStatus = $"⚠  {ex.Message} ({n} archived)."; }
        finally { IsBusy = false; }
        await LoadUsageAsync();
    }

    // ================================================================ default options for all PCs
    public string OptionsStatus { get => _optionsStatus; private set => Set(ref _optionsStatus, value); }

    private async Task PublishOptionsAsync()
    {
        if (MessageBox.Show(ActiveWindow(),
                "Publish this PC's option lists and order types (with their icons and colours) as the default for every section?\n\n" +
                "Every PC applies them at its next sync. Orders, customers' order data and order numbers are not changed.",
                "Default options", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        IsBusy = true;
        try
        {
            int v = await CentralSync.PublishOptionsAsync();
            OptionsStatus = $"✔  Published version {v}. Every PC applies it within a minute.";
        }
        catch (CloudException ex) { OptionsStatus = "⚠  " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task ImportAndPublishAsync()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = "Options file (JSON)|*.json", Title = "Options file to import and publish to every PC" };
        if (d.ShowDialog() != true) return;
        try { SettingsService.Instance.ImportOptionsFrom(d.FileName); }
        catch (Exception ex) { OptionsStatus = "⚠  The file could not be read: " + ex.Message; return; }
        await PublishOptionsAsync();
    }

    private static Window? ActiveWindow() => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current.MainWindow;
}
