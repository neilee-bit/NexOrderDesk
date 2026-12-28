using System.Collections.ObjectModel;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.ViewModels;

/// <summary>
/// 1.0.3 Admin → Users &amp; Permissions → LOGIN: the login name (name + serial code) of every user, the password of Admin accounts
/// (with a strong one made on request, and a recovery key shown once), and the people who asked for help signing in.
/// </summary>
public sealed partial class AdminViewModel
{
    private string _loginName = "";
    private bool _loginCommandsMade;

    /// <summary>The login name being edited ("kamal-7K2Q").</summary>
    public string EditLoginName { get => _loginName; set { if (Set(ref _loginName, (value ?? "").Trim())) { OnPropertyChanged(nameof(LoginNameProblem)); OnPropertyChanged(nameof(LoginChanged)); } } }
    public string LoginNameProblem => _loginName.Length == 0 || LoginRules.IsValidLoginName(_loginName) ? "" : "3 to 41 letters, digits, dots, dashes or underscores (no spaces).";
    public bool LoginChanged => !_isNew && _selected != null && !string.Equals(_loginName, _selected.LoginName ?? "", StringComparison.Ordinal);
    /// <summary>The login card is for saved accounts (a new account gets its login name when it is created).</summary>
    public bool ShowLoginCard => !_isNew && !IsLeaderMode && IsFullAdmin && _selected != null;
    /// <summary>Admin accounts sign in with a password.</summary>
    public bool ShowPasswordCard => ShowLoginCard && _selected!.IsAdmin;
    public string SignInWithText => _selected == null || _isNew ? "" :
        _selected.IsAdmin && _selected.HasPassword ? "Signs in with the login name and a password." :
        _selected.IsAdmin ? "Signs in with the login name and the access code. Set a password below." :
        $"Signs in with the login name and the access code{(_selected.CodeHint.Length > 0 ? " (…" + _selected.CodeHint + ")" : "")}.";

    public ICommand NewSerialCommand { get; private set; } = null!;
    public ICommand SaveLoginCommand { get; private set; } = null!;
    public ICommand ResetForRequestCommand { get; private set; } = null!;
    public ICommand DismissRequestCommand { get; private set; } = null!;

    /// <summary>Shows a secret once: (title, message, secret).</summary>
    public Action<string, string, string>? ShowSecret { get; set; }

    public ObservableCollection<LoginHelpRow> LoginRequests { get; } = new();
    public bool HasLoginRequests => LoginRequests.Count > 0;
    public string LoginRequestsText => LoginRequests.Count == 1 ? "1 person asked for help signing in" : $"{LoginRequests.Count} people asked for help signing in";

    private void MakeLoginCommands()
    {
        if (_loginCommandsMade) return;
        _loginCommandsMade = true;
        NewSerialCommand = new RelayCommand(_ =>
        {
            var (name, _) = LoginRules.Split(_loginName);
            EditLoginName = LoginRules.Compose(name.Length > 0 ? name : LoginRules.NamePart(EditName), LoginRules.NewSerial());
        }, _ => ShowLoginCard && !_busy);
        SaveLoginCommand = new RelayCommand(async _ => await SaveLoginAsync(), _ => ShowLoginCard && LoginChanged && LoginNameProblem.Length == 0 && _loginName.Length > 0 && !_busy);
        ResetForRequestCommand = new RelayCommand(async p => await ResetForRequestAsync(p as LoginHelpRow), _ => !_busy);
        DismissRequestCommand = new RelayCommand(async p => await DismissRequestAsync(p as LoginHelpRow), _ => !_busy);
    }

    /// <summary>Called whenever another user is shown in the editor.</summary>
    private void LoginShown()
    {
        MakeLoginCommands();
        _loginName = _isNew ? "" : _selected?.LoginName ?? "";
        foreach (var n in new[] { nameof(EditLoginName), nameof(LoginNameProblem), nameof(LoginChanged), nameof(ShowLoginCard), nameof(ShowPasswordCard), nameof(SignInWithText) })
            OnPropertyChanged(n);
    }

    private async Task SaveLoginAsync()
    {
        if (_selected == null) return;
        IsBusy = true;
        try
        {
            var saved = await PromoApi.Instance.SetLoginNameAsync(_selected.Id, _loginName);
            var who = _selected.DisplayName;
            _selected.LoginName = saved;
            Message = $"{who} now signs in as {saved}.";
            IsBusy = false;
            await LoadAsync();
        }
        catch (CloudException ex) { Message = ex.Message; }
        finally { IsBusy = false; }
    }

    /// <summary>Sets the password of the Admin account shown; the recovery key is shown once. Returns an error text, or null.</summary>
    public async Task<string?> SetPasswordAsync(string password)
    {
        if (_selected is not { IsAdmin: true } admin) return "Only Admin accounts sign in with a password.";
        if (LoginRules.PasswordProblem(password) is { } problem) return problem;
        IsBusy = true;
        try
        {
            var key = await PromoApi.Instance.SetAdminPasswordAsync(admin.Id, password);
            bool self = admin.Id == AppSession.User?.Id;
            Message = self ? "Your password is set. Sign in with your login name and the new password from now on." : $"The password of {admin.DisplayName} is set.";
            IsBusy = false;
            ShowSecret?.Invoke("Recovery key for " + admin.DisplayName,
                $"Login name: {admin.LoginText}\nIf the password is ever forgotten, \"Forgot password?\" on the sign-in screen sets a new one with this key:", key);
            await LoadAsync();
            return null;
        }
        catch (CloudException ex) { return ex.Message; }
        finally { IsBusy = false; }
    }

    /// <summary>For the self-test: shows these requests.</summary>
    internal void SetLoginRequests(IEnumerable<LoginHelpRow> rows)
    {
        LoginRequests.Clear(); foreach (var r in rows) LoginRequests.Add(r);
        OnPropertyChanged(nameof(HasLoginRequests)); OnPropertyChanged(nameof(LoginRequestsText));
    }

    private async Task LoadLoginRequestsAsync()
    {
        try
        {
            var rows = await PromoApi.Instance.LoginRequestsAsync();
            LoginRequests.Clear(); foreach (var r in rows.OrderBy(r => r.AskedAt)) LoginRequests.Add(r);
        }
        catch (CloudException) { LoginRequests.Clear(); }                // server not updated yet
        OnPropertyChanged(nameof(HasLoginRequests)); OnPropertyChanged(nameof(LoginRequestsText));
    }

    /// <summary>A new access code for someone who asked (shown once, with their login name), then the request is closed.</summary>
    private async Task ResetForRequestAsync(LoginHelpRow? r)
    {
        if (r == null) return;
        var user = Users.FirstOrDefault(u => u.Id == r.UserId);
        if (user == null) return;
        SelectedUser = user;
        await ResetCodeAsync();
        try { await PromoApi.Instance.CloseLoginRequestAsync(r.UserId); } catch (CloudException) { }
        await LoadLoginRequestsAsync();
    }

    private async Task DismissRequestAsync(LoginHelpRow? r)
    {
        if (r == null) return;
        try { await PromoApi.Instance.CloseLoginRequestAsync(r.UserId); } catch (CloudException ex) { Message = ex.Message; }
        await LoadLoginRequestsAsync();
    }
}
