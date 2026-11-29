using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.Views;

/// <summary>
/// Admin-only AI developer. Flow: chat → the AI prepares a change → Admin approves → committed on branch ai/… and built + tested
/// in the cloud (GitHub Actions, with the app's self-test) → Admin keeps &amp; publishes it (merge + release: every PC is offered the
/// update), keeps it without releasing, or rejects it (branch deleted). Any earlier published version can be republished
/// (roll back). Nothing happens without the Admin pressing a button.
/// </summary>
public partial class AgentWindow : Window
{
    private static AgentWindow? _open;
    private readonly ObservableCollection<AgentLine> _chat = new();
    private Dictionary<string, string> _settings = new();
    private DevAgent? _agent;
    private CancellationTokenSource? _cts;
    private List<DevRelease> _releases = new();
    private const string BranchPrefix = "ai/";

    private static readonly string[] Models = { "claude-opus-5-5", "claude-sonnet-5-5", "claude-fable-5-2", "claude-haiku-5-5" };

    private AgentWindow()
    {
        InitializeComponent();
        ChatList.ItemsSource = _chat;
        ModelBox.ItemsSource = Models;
    }

    public static void Open(Window owner)
    {
        if (!AppSession.IsAdmin) return;
        if (_open != null) { _open.Activate(); return; }
        _open = new AgentWindow { Owner = owner };
        _open.Closed += (_, _) => _open = null;
        _open.Show();
    }

    private string Setting(string k, string def = "") => _settings.TryGetValue(k, out var v) && v.Length > 0 ? v : def;
    private string Repo => Setting("repo", AppInfo.UpdateRepository.Length > 0 ? AppInfo.UpdateRepository : "neilee-bit/NexOrderDesk");
    private string Branch => Setting("branch", "promosys");

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _settings = SecretStore.Load();
        ApiKeyBox.Password = Setting("anthropic");
        TokenBox.Password = Setting("github");
        ModelBox.Text = Setting("model", Models[0]);
        RepoBox.Text = Repo; BranchBox.Text = Branch;
        if (Setting("anthropic").Length == 0 || Setting("github").Length == 0)
        {
            SettingsBox.IsExpanded = true;
            Add("tool", "Enter your Anthropic API key and a GitHub token in Settings (right) to start. They are stored encrypted on this PC only.");
        }
        else
        {
            Add("ai", "Hello! I'm the PromoSys developer. Tell me what to fix or add - for example \"the delivery date should also show the weekday on the Order Progress list\".");
            await RefreshVersionsAsync();
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_agent?.Pending.Count > 0 && MessageBox.Show(this, "Close the AI developer? The prepared change that was not approved is lost.", Title,
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) { e.Cancel = true; return; }
        _cts?.Cancel();
    }

    private void Add(string who, string text)
    {
        _chat.Add(new AgentLine(who, text));
        ChatScroll.ScrollToEnd();
    }

    private void OnSaveSettings(object sender, RoutedEventArgs e)
    {
        _settings["anthropic"] = ApiKeyBox.Password.Trim();
        _settings["github"] = TokenBox.Password.Trim();
        _settings["model"] = ModelBox.Text.Trim();
        _settings["repo"] = RepoBox.Text.Trim();
        _settings["branch"] = BranchBox.Text.Trim();
        try { SecretStore.Save(_settings); StatusText.Text = "✔  Settings saved (encrypted for your Windows account)."; }
        catch (Exception ex) { StatusText.Text = "⚠  " + ex.Message; }
        _agent = null;
        _ = RefreshVersionsAsync();
    }

    private GitHubDev GitHub() => new(Setting("github"), Repo);

    private DevAgent Agent()
    {
        if (_agent != null) { _agent.Model = ModelBox.Text.Trim().Length > 0 ? ModelBox.Text.Trim() : Models[0]; return _agent; }
        if (Setting("anthropic").Length == 0 || Setting("github").Length == 0) throw new InvalidOperationException("Enter the API key and the GitHub token in Settings first.");
        _agent = new DevAgent(Setting("anthropic"), Setting("model", Models[0]), GitHub(), Branch);
        _agent.PendingChanged += () => Dispatcher.InvokeAsync(ShowPending);
        return _agent;
    }

    // ---------------------------------------------------------------- chat
    private void OnInputKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { e.Handled = true; OnSend(sender, e); }
    }

    private async void OnSend(object sender, RoutedEventArgs e)
    {
        var text = Input.Text.Trim();
        if (text.Length == 0 || _cts != null) return;
        DevAgent agent;
        try { agent = Agent(); } catch (Exception ex) { StatusText.Text = "⚠  " + ex.Message; SettingsBox.IsExpanded = true; return; }
        Input.Text = "";
        Add("you", text);
        _cts = new CancellationTokenSource();
        SendButton.IsEnabled = false; StopButton.IsEnabled = true;
        try { await agent.AskAsync(text, line => Dispatcher.Invoke(() => Add(line.Who, line.Text)), _cts.Token); }
        catch (OperationCanceledException) { Add("tool", "Stopped."); }
        catch (Exception ex) { Add("tool", "⚠  " + ex.Message); }
        finally { _cts.Dispose(); _cts = null; SendButton.IsEnabled = true; StopButton.IsEnabled = false; }
    }

    private void OnStop(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void OnNewChat(object sender, RoutedEventArgs e)
    {
        if (_agent?.Pending.Count > 0 && MessageBox.Show(this, "Start over? The prepared change is discarded.", Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        _agent?.Reset();
        _chat.Clear();
        Add("ai", "New conversation. What should I work on?");
    }

    // ---------------------------------------------------------------- prepared change → approve
    private void ShowPending()
    {
        if (_agent == null || _agent.Pending.Count == 0)
        {
            PendingTitle.Text = "Nothing prepared yet."; PendingSummary.Text = ""; PendingFiles.Text = "";
            ApproveButton.IsEnabled = DiscardButton.IsEnabled = false;
            return;
        }
        PendingTitle.Text = _agent.PendingTitle.Length > 0 ? _agent.PendingTitle : "Change in progress…";
        PendingSummary.Text = _agent.PendingSummary;
        PendingFiles.Text = _agent.PendingText();
        ApproveButton.IsEnabled = _agent.PendingTitle.Length > 0;
        DiscardButton.IsEnabled = true;
    }

    private async void OnApprove(object sender, RoutedEventArgs e)
    {
        if (_agent == null || _agent.Pending.Count == 0) return;
        if (MessageBox.Show(this, $"Build and test this change?\n\n{_agent.PendingTitle}\n\nIt is saved as a test version (branch) and built in the cloud. Users get nothing until you press 'Keep & publish'.",
                Title, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        var branch = BranchPrefix + DateTime.Now.ToString("yyyyMMdd-HHmm") + "-" + Slug(_agent.PendingTitle);
        ApproveButton.IsEnabled = false;
        StatusText.Text = "Saving the change…";
        try
        {
            var gh = _agent.GitHub;
            await gh.CommitAsync(Branch, branch, _agent.Pending, $"AI developer: {_agent.PendingTitle}\n\n{_agent.PendingSummary}\n\nApproved by {AppSession.UserName} in PromoSys.");
            // pushing a branch starts the Build workflow by itself (build + install + self-test on a clean Windows PC)
            Add("tool", $"✔ Saved as test version {branch}. The cloud build and self-test start now - it takes about 10 minutes.");
            _agent.ClearPending(newSource: false);
            StatusText.Text = "Waiting for the cloud build to start…";
            await Task.Delay(TimeSpan.FromSeconds(25));
            if ((await gh.RunsAsync(branch, 3)).Count == 0) await gh.DispatchAsync("build.yml", branch);
            StatusText.Text = "";
            await RefreshVersionsAsync(select: branch);
        }
        catch (Exception ex) { StatusText.Text = "⚠  " + ex.Message; ApproveButton.IsEnabled = true; }
    }

    private void OnDiscard(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Discard the prepared change?", Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        _agent?.ClearPending(newSource: false);
        Add("tool", "The prepared change was discarded.");
    }

    private static string Slug(string s)
    {
        var t = new string(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) && c < 128 ? c : '-').ToArray());
        while (t.Contains("--")) t = t.Replace("--", "-");
        t = t.Trim('-');
        return t.Length > 32 ? t[..32].TrimEnd('-') : t.Length == 0 ? "change" : t;
    }

    // ---------------------------------------------------------------- test versions and releases
    private string? SelectedBranch => BranchList.SelectedItem as string;
    private DevRelease? SelectedRelease => (ReleaseList.SelectedItem as ListBoxItem)?.Tag as DevRelease;

    private void OnRefreshVersions(object sender, RoutedEventArgs e) => _ = RefreshVersionsAsync();

    private async Task RefreshVersionsAsync(string? select = null)
    {
        if (Setting("github").Length == 0) return;
        try
        {
            var gh = GitHub();
            var branches = await gh.BranchesAsync(BranchPrefix);
            var keep = select ?? SelectedBranch;
            BranchList.ItemsSource = branches.OrderByDescending(b => b).ToList();
            BranchList.SelectedItem = branches.Contains(keep ?? "") ? keep : null;
            _releases = await gh.ReleasesAsync();
            ReleaseList.Items.Clear();
            foreach (var r in _releases.OrderByDescending(r => AppInfo.Parse(r.Version)))
                ReleaseList.Items.Add(new ListBoxItem
                {
                    Content = $"{r.Version}   {(r.Draft ? "draft" : r.Published.ToLocalTime().ToString("dd MMM yyyy"))}" + (r.Version == AppInfo.Version ? "   (this PC)" : ""),
                    Tag = r, Foreground = System.Windows.Media.Brushes.Gainsboro,
                });
            await ShowBuildAsync();
        }
        catch (Exception ex) { StatusText.Text = "⚠  " + ex.Message; }
    }

    private async void OnBranchSelected(object sender, SelectionChangedEventArgs e) => await ShowBuildAsync();

    private async Task ShowBuildAsync()
    {
        var b = SelectedBranch;
        PublishButton.IsEnabled = KeepButton.IsEnabled = RejectButton.IsEnabled = b != null;
        if (b == null) { BuildText.Text = "Select a test version to see its cloud build."; return; }
        try
        {
            var runs = await GitHub().RunsAsync(b, 5);
            var build = runs.FirstOrDefault(r => r.Name.Contains("Build", StringComparison.OrdinalIgnoreCase)) ?? runs.FirstOrDefault();
            BuildText.Text = build == null ? "Build not started yet (refresh in a minute)." : $"Cloud build and self-test: {build.Text}  ({build.Created.ToLocalTime():dd MMM HH:mm})";
            PublishButton.IsEnabled = build?.IsOk == true;
            if (build?.IsDone == false) _ = Task.Delay(TimeSpan.FromSeconds(30)).ContinueWith(_ => Dispatcher.InvokeAsync(async () => await ShowBuildAsync()));
        }
        catch (Exception ex) { BuildText.Text = "⚠  " + ex.Message; }
    }

    private async void OnPublish(object sender, RoutedEventArgs e)
    {
        var b = SelectedBranch; if (b == null) return;
        var next = GitHubDev.NextVersion(_releases, AppInfo.Version);
        if (MessageBox.Show(this, $"Keep this test version and publish it to every user as version {next}?\n\n{b}\n\nEvery PC is offered the update. You can go back to an earlier version at any time.",
                Title, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try
        {
            var gh = GitHub();
            StatusText.Text = "Merging…";
            await gh.MergeAsync(Branch, b, $"Keep AI change {b} (approved by {AppSession.UserName})");
            StatusText.Text = "Starting the release…";
            await gh.DispatchAsync("release.yml", Branch, new() { ["tag"] = AppInfo.UpdateTagPrefix + next, ["publish"] = "true", ["msi_only"] = "false" });
            await gh.DeleteBranchAsync(b);
            StatusText.Text = $"✔  Version {next} is being built and published (about 15 minutes). Every PC then sees '⬆ Update {next} available'.";
            Add("tool", $"✔ Kept {b} and started the release of version {next}.");
            await RefreshVersionsAsync();
        }
        catch (Exception ex) { StatusText.Text = "⚠  " + ex.Message; }
    }

    private async void OnKeep(object sender, RoutedEventArgs e)
    {
        var b = SelectedBranch; if (b == null) return;
        try
        {
            var gh = GitHub();
            await gh.MergeAsync(Branch, b, $"Keep AI change {b} (approved by {AppSession.UserName})");
            await gh.DeleteBranchAsync(b);
            _agent?.ClearPending(newSource: true);
            StatusText.Text = "✔  Kept. It goes out with the next published version.";
            await RefreshVersionsAsync();
        }
        catch (Exception ex) { StatusText.Text = "⚠  " + ex.Message; }
    }

    private async void OnReject(object sender, RoutedEventArgs e)
    {
        var b = SelectedBranch; if (b == null) return;
        if (MessageBox.Show(this, $"Reject and delete the test version {b}?", Title, MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        try
        {
            await GitHub().DeleteBranchAsync(b);
            StatusText.Text = "✔  Rejected - nothing changed for users.";
            await RefreshVersionsAsync();
        }
        catch (Exception ex) { StatusText.Text = "⚠  " + ex.Message; }
    }

    private void OnReleaseSelected(object sender, SelectionChangedEventArgs e) => RollbackButton.IsEnabled = SelectedRelease is { Draft: false };

    private async void OnRollback(object sender, RoutedEventArgs e)
    {
        var r = SelectedRelease; if (r == null) return;
        var next = GitHubDev.NextVersion(_releases, AppInfo.Version);
        if (MessageBox.Show(this, $"Go back to version {r.Version}?\n\nIts code is published again as version {next}, so every PC updates back to it. The newer versions stay on GitHub.",
                Title, MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        try
        {
            await GitHub().DispatchAsync("release.yml", r.Tag, new() { ["tag"] = AppInfo.UpdateTagPrefix + next, ["publish"] = "true", ["msi_only"] = "false" });
            StatusText.Text = $"✔  Republishing {r.Version} as {next} (about 15 minutes).";
            Add("tool", $"Rollback started: {r.Version} → published as {next}.");
        }
        catch (Exception ex) { StatusText.Text = "⚠  " + ex.Message; }
    }
}
