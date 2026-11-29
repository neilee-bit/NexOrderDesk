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
    private bool _wfActive = true, _storageNetwork;

    public bool IsLeaderMode { get; }

    // ---- tabs: Users · Workflows · Storage & backups · Default options · AI developer
    private string _tab = "users";
    private void SetTab(string t)
    {
        _tab = t;
        foreach (var n in new[] { nameof(TabUsers), nameof(TabWorkflows), nameof(TabStorage), nameof(TabOptions), nameof(TabAgent) }) OnPropertyChanged(n);
        if (t == "storage") OnPropertyChanged(nameof(ArchiveText));
    }
    public bool TabUsers { get => _tab == "users"; set { if (value) SetTab("users"); } }
    public bool TabWorkflows { get => _tab == "workflows"; set { if (value) SetTab("workflows"); } }
    public bool TabStorage { get => _tab == "storage"; set { if (value) SetTab("storage"); } }
    public bool TabOptions { get => _tab == "options"; set { if (value) SetTab("options"); } }
    public bool TabAgent { get => _tab == "agent"; set { if (value) SetTab("agent"); } }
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

    private void InitExtras()
    {
        NewWorkflowCommand = new RelayCommand(_ => EditWorkflow(new WorkflowDef { Key = "", Name = "New workflow",
            Stages = new() { Workflow.OrderReceived, Workflow.Design, Workflow.FinalApproval }, Sort = (Workflows.Count + 1) * 10 }), _ => !_busy);
        SaveWorkflowCommand = new RelayCommand(async _ => await SaveWorkflowAsync(), _ => !_busy && _wf != null && _wfName.Trim().Length > 1);
        DeleteWorkflowCommand = new RelayCommand(async _ => await DeleteWorkflowAsync(), _ => !_busy && _wf is { Key.Length: > 0 } && _wf.Key != "full");
        MoveStageUpCommand = new RelayCommand(p => Move(p as WorkflowStageItem, -1));
        MoveStageDownCommand = new RelayCommand(p => Move(p as WorkflowStageItem, +1));
        AddStageCommand = new RelayCommand(async _ => await AddStageAsync(), _ => !_busy && _newStageName.Trim().Length > 1);
        BrowseStorageCommand = new RelayCommand(_ => BrowseStorage());
        TestStorageCommand = new RelayCommand(async _ => await TestStorageAsync(), _ => _storagePath.Trim().Length > 2);
        SaveStorageCommand = new RelayCommand(async _ => await SaveStorageAsync(), _ => !_busy);
        BackupNowCommand = new RelayCommand(async _ => await BackupNowAsync(), _ => !_busy && FileStore.UseNetwork);
        OpenServerFolderCommand = new RelayCommand(_ => { if (FileStore.UseNetwork) SheetOutput.OpenFile(FileStore.Root); }, _ => FileStore.UseNetwork);
        ImportOldPdfsCommand = new RelayCommand(async _ => await ImportOldPdfsAsync(), _ => !_busy && FileStore.UseNetwork);
        PublishOptionsCommand = new RelayCommand(async _ => await PublishOptionsAsync(), _ => !_busy);
        ImportAndPublishCommand = new RelayCommand(async _ => await ImportAndPublishAsync(), _ => !_busy);
        _storageNetwork = FileStore.Config.Mode == "network";
        _storagePath = FileStore.Config.Path;
    }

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
            StorageNetwork = FileStore.Config.Mode == "network";
            StoragePath = FileStore.Config.Path;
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
        if (MessageBox.Show(ActiveWindow(), $"Delete the workflow \"{_wf.Name}\"?\n\nOrders already in production keep their stages. Its order types use the T-Shirt / Jacket workflow from now on.",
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

    // ================================================================ company server storage
    public bool StorageNetwork { get => _storageNetwork; set { if (Set(ref _storageNetwork, value)) OnPropertyChanged(nameof(StorageCloud)); } }
    public bool StorageCloud { get => !_storageNetwork; set => StorageNetwork = !value; }
    public string StoragePath { get => _storagePath; set { if (Set(ref _storagePath, value ?? "")) CommandManager.InvalidateRequerySuggested(); } }
    public string StorageStatus { get => _storageStatus; private set => Set(ref _storageStatus, value); }
    public string ArchiveText => FileStore.UseNetwork ? $"{OrderArchive.Count} orders in the archive index on this PC." : "Set up the company server first.";

    private void BrowseStorage()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Company server folder for PromoSys (shared folder, e.g. \\\\192.168.1.20\\PromoSys)" };
        if (_storagePath.Length > 2) d.InitialDirectory = _storagePath;
        if (d.ShowDialog() == true) StoragePath = d.FolderName;
    }

    private async Task TestStorageAsync()
    {
        StorageStatus = "Testing…";
        var (ok, msg) = await FileStore.TestAsync(_storagePath);
        StorageStatus = (ok ? "✔  " : "⚠  ") + msg + (ok && _storagePath.Length > 1 && char.IsLetter(_storagePath[0]) && _storagePath[1] == ':'
            ? "  Tip: use the network path (\\\\server-IP\\share) rather than a drive letter, so every PC finds it." : "");
    }

    private async Task SaveStorageAsync()
    {
        var c = new StorageConfig { Mode = _storageNetwork ? "network" : "cloud", Path = _storagePath.Trim() };
        if (c.Mode == "network")
        {
            var (ok, msg) = await FileStore.TestAsync(c.Path);
            if (!ok) { StorageStatus = "⚠  " + msg; return; }
        }
        IsBusy = true;
        try
        {
            await CentralSync.SaveStorageAsync(c);
            StorageStatus = c.Mode == "network"
                ? $"✔  Saved. Every PC keeps new order files (PDFs, pictures, attachments) in {c.Path}. Only order details and progress stay online."
                : "✔  Saved. New order files are kept online.";
            OnPropertyChanged(nameof(ArchiveText));
        }
        catch (CloudException ex) { StorageStatus = "⚠  " + ex.Message; }
        finally { IsBusy = false; CommandManager.InvalidateRequerySuggested(); }
    }

    private async Task BackupNowAsync()
    {
        IsBusy = true;
        StorageStatus = "Making a backup…";
        try
        {
            var dir = Path.Combine(FileStore.Root, "backups");
            var data = await PromoApi.Instance.BackupAsync();
            var path = Path.Combine(dir, $"promosys-{DateTime.Now:yyyy-MM-dd-HHmm}-manual.json");
            await Task.Run(() => FileStore.WriteAtomicText(path, System.Text.Json.JsonSerializer.Serialize(new { made_at = DateTimeOffset.Now, made_by = AppSession.UserName, data })));
            StorageStatus = "✔  Backup saved: " + path;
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
            StorageStatus = $"✔  {n} old order PDFs imported into the order history (Approved / Declined → History).";
            OnPropertyChanged(nameof(ArchiveText));
        }
        catch (Exception ex) { StorageStatus = "⚠  " + ex.Message; }
        finally { IsBusy = false; }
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
