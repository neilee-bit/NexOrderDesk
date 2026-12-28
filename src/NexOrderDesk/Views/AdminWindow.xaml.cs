using System.Windows;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>Admin: create users (each gets an access code), departments, layouts and section permissions.</summary>
public partial class AdminWindow : Window
{
    private readonly AdminViewModel _vm;

    /// <param name="leaderMode">Section leader (not Admin): only the people of the own department.</param>
    public AdminWindow(bool leaderMode = false)
    {
        _vm = new AdminViewModel(leaderMode);
        InitializeComponent();
        NexOrderDesk.Core.WindowFrame.Attach(this);
        DataContext = _vm;
        _vm.ShowCode = (name, code, login) => PromptWindow.ShowCode(this, name, code, login);
        _vm.ShowSecret = (title, message, secret) => PromptWindow.ShowSecret(this, title, message, secret, "recovery key");
        // v0.6.14 Build Brain production configuration (the database saves it for the Admin only)
        // 1.0 Activity: people, errors, feature switches, change log
        _vm.ActivityOpened = () =>
        {
            if (ActivityPane.DataContext is not AdminActivityViewModel act)
            {
                ActivityPane.DataContext = act = new AdminActivityViewModel { ShowCode = (name, code, login) => PromptWindow.ShowCode(this, name, code, login) };
                act.KnownOrders = () => (Owner?.DataContext as MainViewModel)?.Progress.AllRows ?? Array.Empty<NexOrderDesk.Cloud.OrderRow>();
            }
            _ = act.LoadAsync();
        };
        _vm.BuildBrainOpened = () =>
        {
            if (BbSettings.DataContext is not BuildBrainViewModel bb) BbSettings.DataContext = bb = new BuildBrainViewModel();
            bb.OpenSettings();
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await _vm.LoadAsync();
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>Opens Admin settings at the Build Brain tab.</summary>
    public static void ShowBuildBrain(Window? owner)
    {
        var w = new AdminWindow { Owner = owner };
        w._vm.TabBuildBrain = true;
        w.ShowDialog();
    }


    // ---- 1.0.2 right-click a user: Edit User · Permissions · Add Daily Lines
    private void OnUserRightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        DependencyObject? d = e.OriginalSource as DependencyObject;
        while (d != null && d is not System.Windows.Controls.ListBoxItem) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        if (d is not System.Windows.Controls.ListBoxItem item || item.DataContext is not NexOrderDesk.Cloud.Profile p) return;
        _vm.SelectedUser = p;
        UserMenu(item, p).IsOpen = true;
        e.Handled = true;
    }

    internal System.Windows.Controls.ContextMenu UserMenu(FrameworkElement at, NexOrderDesk.Cloud.Profile p)
    {
        var m = new System.Windows.Controls.ContextMenu { PlacementTarget = at };
        System.Windows.Controls.MenuItem Item(string text, string glyph, Action click)
        {
            var mi = new System.Windows.Controls.MenuItem { Header = text, Icon = new System.Windows.Controls.TextBlock { Text = glyph, FontFamily = NexOrderDesk.Core.Ui.IconFont, FontSize = 12 } };
            mi.Click += (_, _) => click();
            return mi;
        }
        m.Items.Add(Item("Edit User", "\uE70F", () => { NameBox.Focus(); NameBox.SelectAll(); NameBox.BringIntoView(); }));
        m.Items.Add(Item("Permissions", "\uE8D7", () => PermsHead.BringIntoView()));
        if (_vm.IsFullAdmin)
            m.Items.Add(Item("Add Daily Lines", "\uE8BD", () => DailyLinesWindow.Open(this, p)));
        return m;
    }

    // ---- 1.0.3 the Admin password (kept in the boxes only; never in the view model)
    private bool _adminShown, _adminSync;
    internal string AdminPassword => _adminShown ? AdminPassText.Text : AdminPassBox.Password;

    internal void OnAdminEye(object? sender, RoutedEventArgs? e)
    {
        _adminSync = true;
        if (_adminShown) { AdminPassBox.Password = AdminPassText.Text; AdminPassText.Text = ""; }
        else { AdminPassText.Text = AdminPassBox.Password; AdminPassBox.Password = ""; }
        _adminSync = false;
        _adminShown = !_adminShown;
        AdminPassText.Visibility = _adminShown ? Visibility.Visible : Visibility.Collapsed;
        AdminPassBox.Visibility = _adminShown ? Visibility.Collapsed : Visibility.Visible;
        AdminEye.Content = _adminShown ? "\uED1A" : "\uE7B3";
        AdminEye.ToolTip = _adminShown ? "Hide password" : "Show password";
        ShowStrength();
    }

    /// <summary>A long random password, shown in the box (the eye opens).</summary>
    internal void OnMakePassword(object? sender, RoutedEventArgs? e)
    {
        if (!_adminShown) OnAdminEye(null, null);
        AdminPassText.Text = Core.LoginRules.GeneratePassword();
        AdminPassText.Focus(); AdminPassText.SelectAll();
    }

    private void OnAdminPassChanged(object sender, RoutedEventArgs e) { if (!_adminSync) ShowStrength(); }
    private void OnAdminPassTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) { if (!_adminSync) ShowStrength(); }

    private void ShowStrength()
    {
        var pw = AdminPassword;
        var (level, text) = Core.LoginRules.Strength(pw);
        var key = level >= 3 ? "ShellGreen" : level == 2 ? "ShellBlue" : "ShellAmber";
        int i = 0;
        foreach (var b in StrengthBars.Children.OfType<System.Windows.Controls.Border>())
            b.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, pw.Length > 0 && i++ < Math.Max(1, level) ? key : "ShellLine");
        StrengthText.Text = text;
        StrengthText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, pw.Length == 0 ? "ShellMuted" : key);
        var problem = pw.Length == 0 ? null : Core.LoginRules.PasswordProblem(pw);
        PasswordHint.Text = problem ?? (pw.Length == 0
            ? "At least 12 characters with upper and lower case letters, digits and a symbol. \"Make a strong one\" makes a 20-character password and shows it. After setting it you get a recovery key for \"Forgot password?\"."
            : "Good. Copy it somewhere safe before you press Set password.");
        PasswordHint.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, problem != null ? "ShellAmber" : "ShellMuted");
    }

    private async void OnSetPassword(object sender, RoutedEventArgs e)
    {
        var pw = AdminPassword;
        if (Core.LoginRules.PasswordProblem(pw) is { } problem) { PasswordHint.Text = problem; return; }
        bool self = _vm.SelectedUser?.Id == NexOrderDesk.Cloud.AppSession.User?.Id;
        if (MessageBox.Show(this, self
                ? "Set this as YOUR password?\n\nFrom now on you sign in with your login name and this password (your access code no longer works). Make sure you have it written down or copied."
                : $"Set this password for {_vm.SelectedUser?.DisplayName}?\n\nTheir access code stops working; they sign in with the login name and this password.",
                "Admin password", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        SetPasswordButton.IsEnabled = false;
        try
        {
            var error = await _vm.SetPasswordAsync(pw);
            if (error != null) { PasswordHint.Text = error; PasswordHint.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "ShellAmber"); return; }
            _adminSync = true; AdminPassBox.Password = ""; AdminPassText.Text = ""; _adminSync = false;
            ShowStrength();
        }
        finally { SetPasswordButton.IsEnabled = true; }
    }
}
