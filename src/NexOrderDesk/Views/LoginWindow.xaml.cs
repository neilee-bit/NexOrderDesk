using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.Views;

/// <summary>
/// 1.0.3 sign-in with the login name ("kamal-7K2Q") and the password (Admins) or the access code (everyone else); the eye shows
/// what was typed; "Forgot password?" asks the Admin for a new code, or lets an Admin set a new password with the recovery key.
/// (Before 1.0.3: the access code alone.) "Work offline" is offered on PCs where an Order Clerk has signed in
/// before, so order sheets can still be made, printed and saved as PDF when the internet is down.
/// </summary>
public partial class LoginWindow : Window
{
    private bool _busy;

    public LoginWindow(string? message = null)
    {
        InitializeComponent();
        VersionRun.Text = " " + AppInfo.DisplayVersion;
        SourceInitialized += (_, _) =>
        {
            try
            {
                var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                int round = 2;                                   // DWMWCP_ROUND (Windows 11)
                DwmSetWindowAttribute(hwnd, 33, ref round, 4);
            }
            catch { /* Windows 10: square corners */ }
        };
        FitToScreen();
        // v0.6.2: the fox runs on WPF's animation clock (it kept still after a sign-out with the old timer)
        Loaded += (_, _) => StartFox();
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) StartFox(); };
        if (!string.IsNullOrEmpty(message)) ShowError(message);
        OfflineButton.Visibility = LastUser.Read()?.Clerk == true || !CloudConfig.IsConfigured ? Visibility.Visible : Visibility.Collapsed;
        if (!CloudConfig.IsConfigured) ShowError("This build has no server address, so only offline work is possible.");
    }

    /// <summary>True = signed in (AppSession.User is set) or offline chosen.</summary>
    public bool Accepted { get; private set; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Core.StartupTrace.Mark("sign-in window shown");
        NameBox.Text = LastUser.Read()?.LoginName ?? "";
        FocusFirstEmpty();
        // v0.3: signed in before with "Keep me signed in" - sign in by itself
        var saved = Services.LoginStore.Load();
        if (saved == null || !CloudConfig.IsConfigured || _skipAuto) return;
        _busy = true;
        SignInButton.IsEnabled = false; PassBox.IsEnabled = false;
        Busy(saved.Value.Name.Length > 0 ? $"Signing in as {saved.Value.Name}…" : "Signing in…");
        try
        {
            var me = await Core.StartupTrace.Time("restore sign-in (server)", Services.LoginStore.TryResumeAsync());
            if (me != null)
            {
                AppSession.SignedIn(me);
                LastUser.Write(me);
                if (NeedsPassword(me)) { ShowCreatePassword(me); return; }        // 1.0.3 still on the access code: make a password
                Accepted = true;
                Close();
                return;
            }
            ShowError(Services.LoginStore.HasSaved
                ? "No connection to the server right now. Try again, or work offline."
                : "Please sign in again with your login name and password or code.");
        }
        finally { _busy = false; SignInButton.IsEnabled = true; PassBox.IsEnabled = true; Busy(null); FocusFirstEmpty(); }
    }

    private bool _skipAuto;
    /// <summary>After signing out the code is asked again (no automatic sign-in).</summary>
    public bool SkipAutoSignIn { set => _skipAuto = value; }

    private void OnCodeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; OnSignIn(sender, e); }
    }

    private void OnNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; FocusSecret(); }
    }

    private void FocusFirstEmpty() { if (NameBox.Text.Trim().Length == 0) NameBox.Focus(); else FocusSecret(); }
    private void FocusSecret() { if (_shown) { PassText.Focus(); PassText.CaretIndex = PassText.Text.Length; } else PassBox.Focus(); }

    private void OnFieldChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        ErrorBox.Visibility = Visibility.Collapsed;
        NamePlaceholder.Visibility = NameBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- 1.0.3 the password box and its eye
    private bool _shown, _syncing;
    /// <summary>What is typed in the password / code box.</summary>
    internal string Secret => _shown ? PassText.Text : PassBox.Password;
    internal bool PasswordShown => _shown;

    private void OnPassChanged(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        ErrorBox.Visibility = Visibility.Collapsed;
        Placeholder.Visibility = PassBox.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnPassTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_syncing) return;
        ErrorBox.Visibility = Visibility.Collapsed;
        Placeholder.Visibility = PassText.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Shows or hides the password (the eye).</summary>
    internal void OnEye(object? sender, RoutedEventArgs? e)
    {
        _syncing = true;
        if (_shown) { PassBox.Password = PassText.Text; PassText.Text = ""; }
        else { PassText.Text = PassBox.Password; PassBox.Password = ""; }
        _syncing = false;
        _shown = !_shown;
        PassText.Visibility = _shown ? Visibility.Visible : Visibility.Collapsed;
        PassBox.Visibility = _shown ? Visibility.Collapsed : Visibility.Visible;
        EyeButton.Content = _shown ? "\uED1A" : "\uE7B3";
        EyeButton.ToolTip = _shown ? "Hide password" : "Show password";
        System.Windows.Automation.AutomationProperties.SetName(EyeButton, _shown ? "Hide password" : "Show password");
        FocusSecret();
    }

    // ---------------------------------------------------------------- 1.0.3 Forgot password?
    internal void OnForgot(object? sender, RoutedEventArgs? e)
    {
        ErrorBox.Visibility = Visibility.Collapsed; Busy(null);
        SignInPanel.Visibility = Visibility.Collapsed; FoxArea.Visibility = Visibility.Collapsed;
        ForgotPanel.Visibility = Visibility.Visible;
        ForgotChoose.Visibility = Visibility.Visible;
        AskAdminPanel.Visibility = RecoverPanel.Visibility = NewKeyBox.Visibility = ForgotInfo.Visibility = Visibility.Collapsed;
        ForgotTitle.Text = "Forgot password?";
        AskAdminChoice.Focus();
    }

    internal void OnAskAdminChoice(object? sender, RoutedEventArgs? e)
    {
        ForgotChoose.Visibility = Visibility.Collapsed; AskAdminPanel.Visibility = Visibility.Visible; AskButton.IsEnabled = true;
        ForgotTitle.Text = "Ask the Admin";
        AskName.Text = NameBox.Text.Trim(); AskName.Focus(); AskName.SelectAll();
    }

    internal void OnRecoverChoice(object? sender, RoutedEventArgs? e)
    {
        ForgotChoose.Visibility = Visibility.Collapsed; RecoverPanel.Visibility = Visibility.Visible; Logo.Visibility = Visibility.Collapsed;
        ForgotTitle.Text = "New Admin password";
        RecName.Text = NameBox.Text.Trim(); RecoverButton.IsEnabled = true;
        (RecName.Text.Length == 0 ? RecName : RecKey).Focus();
    }

    private void OnBackToSignIn(object sender, RoutedEventArgs e)
    {
        ForgotPanel.Visibility = Visibility.Collapsed; NewKeyBox.Visibility = Visibility.Collapsed;
        SignInPanel.Visibility = Visibility.Visible; FoxArea.Visibility = Visibility.Visible; Logo.Visibility = Visibility.Visible;
        ErrorBox.Visibility = Visibility.Collapsed;
        RecKey.Text = ""; RecPassword.Text = "";              // nothing secret stays on screen
        FocusFirstEmpty();
    }

    private async void OnAskAdmin(object sender, RoutedEventArgs e)
    {
        var name = AskName.Text.Trim();
        if (name.Length == 0) { ShowError("Enter your login name."); AskName.Focus(); return; }
        AskButton.IsEnabled = false;
        try
        {
            await PromoApi.Instance.RequestLoginHelpAsync(name);
            ForgotInfo.Text = "Sent. The Admin sees your request and gives you a new access code. If your login name was mistyped, ask the Admin in person.";
            ForgotInfo.Visibility = Visibility.Visible;
            AskAdminPanel.Visibility = Visibility.Collapsed;
        }
        catch (CloudException ex) { ShowError(ex.Message); AskButton.IsEnabled = true; }
    }

    private void OnGenerate(object sender, RoutedEventArgs e) { RecPassword.Text = LoginRules.GeneratePassword(); RecPassword.Focus(); RecPassword.SelectAll(); }

    private void OnRecPasswordChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        var (_, text) = LoginRules.Strength(RecPassword.Text);
        var problem = RecPassword.Text.Length == 0 ? null : LoginRules.PasswordProblem(RecPassword.Text);
        RecStrength.Text = RecPassword.Text.Length == 0 ? "" : problem ?? $"Strength: {text}";
        RecStrength.Foreground = new SolidColorBrush(problem == null ? Color.FromRgb(0x9C, 0xFF, 0x8A) : Color.FromRgb(0xFF, 0xB8, 0x6B));
        ErrorBox.Visibility = Visibility.Collapsed;
    }

    private async void OnRecover(object sender, RoutedEventArgs e)
    {
        if (RecName.Text.Trim().Length == 0) { ShowError("Enter your login name."); RecName.Focus(); return; }
        if (AccessCode.Normalize(RecKey.Text).Length < 16) { ShowError("Enter the whole recovery key (5 groups of 4)."); RecKey.Focus(); return; }
        if (LoginRules.PasswordProblem(RecPassword.Text) is { } problem) { ShowError(problem); RecPassword.Focus(); return; }
        RecoverButton.IsEnabled = false; Busy("Setting the new password…");
        try
        {
            var key = await PromoApi.Instance.RecoverAdminAsync(RecName.Text, RecKey.Text, RecPassword.Text);
            NameBox.Text = RecName.Text.Trim();
            RecKey.Text = "";
            RecoverPanel.Visibility = Visibility.Collapsed;
            NewKeyText.Text = key;
            NewKeyBox.Visibility = Visibility.Visible;
            ForgotTitle.Text = "Password changed";
            ForgotInfo.Text = "Now go back and sign in with your login name and the new password.";
            ForgotInfo.Visibility = Visibility.Visible;
        }
        catch (CloudException ex) { ShowError(ex.Message); RecoverButton.IsEnabled = true; }
        finally { Busy(null); }
    }

    private void OnCopyKey(object sender, RoutedEventArgs e) { try { Clipboard.SetText(NewKeyText.Text); } catch { } }

    /// <summary>"Signing in…" under the code box (null = hide).</summary>
    private void Busy(string? text)
    {
        SignInText.Text = text ?? "";
        SignInText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---------------------------------------------------------------- v0.6.2 size from the screen
    /// <summary>Design size of the screen; the window is scaled to the monitor (about 42% of its width, never taller than 78%).</summary>
    public const double DesignWidth = 900, DesignHeight = 600;

    private void FitToScreen()
    {
        var wa = SystemParameters.WorkArea;
        double w = Math.Clamp(wa.Width * 0.42, 480, 820);
        double h = w * DesignHeight / DesignWidth;
        if (h > wa.Height * 0.78) { h = wa.Height * 0.78; w = h * DesignWidth / DesignHeight; }
        Width = Math.Round(w); Height = Math.Round(h);
    }

    // ---------------------------------------------------------------- the running fox on its line of dots
    private static BitmapImage[]? _foxFrames;
    private const int FrameMs = 55;       // v0.6.2 faster run

    private void StartFox()
    {
        try
        {
            _foxFrames ??= Enumerable.Range(0, 9).Select(i =>
            {
                var b = new BitmapImage();
                b.BeginInit(); b.UriSource = new Uri($"pack://application:,,,/Assets/Login/fox_{i}.png"); b.CacheOption = BitmapCacheOption.OnLoad; b.EndInit();
                b.Freeze();
                return b;
            }).ToArray();
        }
        catch { return; }          // no pictures: the screen still works
        var run = new System.Windows.Media.Animation.ObjectAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(FrameMs * _foxFrames.Length),
            RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
        };
        for (int i = 0; i < _foxFrames.Length; i++)
            run.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteObjectKeyFrame(_foxFrames[i], TimeSpan.FromMilliseconds(FrameMs * i)));
        run.Freeze();
        Fox.Source = _foxFrames[0];
        if (Core.LiteMode.On) Fox.Effect = null;      // v0.6.4 Lite: the glow would be drawn again for every picture of the run
        Fox.BeginAnimation(System.Windows.Controls.Image.SourceProperty, run);

        // v0.6.3 the dots are the ground: they slide to the left under the fox, as fast as its feet move.
        // The track repeats every DotGap pixels, so one short slide repeated forever looks like an endless line.
        DotRow.Children.Clear();
        int count = (int)(DotRow.Width / DotGap) + 3;
        for (int i = 0; i < count; i++)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = DotSize, Height = DotSize, Fill = DotBrush };
            System.Windows.Controls.Canvas.SetLeft(dot, i * DotGap + (DotGap - DotSize) / 2);
            System.Windows.Controls.Canvas.SetTop(dot, (DotRow.Height - DotSize) / 2);
            DotRow.Children.Add(dot);
        }
        var slide = new TranslateTransform();
        DotRow.RenderTransform = slide;
        var ground = new System.Windows.Media.Animation.DoubleAnimation(0, -DotGap, TimeSpan.FromMilliseconds(DotGap / GroundSpeed * 1000))
        {
            RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
        };
        ground.Freeze();
        slide.BeginAnimation(TranslateTransform.XProperty, ground);
    }
    private const double DotGap = 20, DotSize = 7;
    /// <summary>Pixels per second: one stride of the fox (9 pictures) covers about 70 px of ground.</summary>
    private const double GroundSpeed = 70 * 1000.0 / (FrameMs * 9);
    private static readonly Brush DotBrush = MakeDot();
    private static Brush MakeDot() { var b = new SolidColorBrush(Color.FromRgb(0x6C, 0xFF, 0x5A)); b.Freeze(); return b; }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    // ---------------------------------------------------------------- own frame
    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not System.Windows.Controls.TextBox) try { DragMove(); } catch { }
    }
    private void OnMinimise(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnCloseWindow(object sender, RoutedEventArgs e) => Close();

    private async void OnSignIn(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var name = NameBox.Text.Trim();
        var secret = Secret;
        if (name.Length == 0) { ShowError("Enter your login name (e.g. kamal-7K2Q). The Admin can tell you yours."); NameBox.Focus(); return; }
        if (secret.Trim().Length == 0) { ShowError("Enter your password, or your access code."); FocusSecret(); return; }
        _busy = true;
        SignInButton.IsEnabled = false; Busy("Signing in…");
        try
        {
            var me = await PromoApi.Instance.SignInAsync(name, secret);
            AppSession.SignedIn(me);
            // v0.6.1: the Admin and the Owners stay signed in on this PC (until they sign out); everyone else for 12 hours
            Services.LoginStore.Remember(Services.LoginStore.MayStaySignedIn(me));
            Services.LoginStore.StartSession(me);
            LastUser.Write(me);
            if (NeedsPassword(me)) { ShowCreatePassword(me); return; }            // 1.0.3 the first sign-in with the code
            Accepted = true;
            Close();
        }
        catch (CloudException ex) { ShowError(ex.Message); if (_shown) PassText.SelectAll(); else PassBox.SelectAll(); FocusSecret(); }
        catch (Exception ex) { ShowError("Sign-in failed: " + ex.Message); }
        finally { _busy = false; SignInButton.IsEnabled = true; Busy(null); }
    }

    // ---------------------------------------------------------------- 1.0.3 everyone makes their own password
    private Profile? _creating;
    private bool _createShown;

    /// <summary>Signed in with the access code and no own password yet (and the server knows login names).</summary>
    internal static bool NeedsPassword(Profile me) => !me.HasPassword && !string.IsNullOrWhiteSpace(me.LoginName);

    internal void ShowCreatePassword(Profile me)
    {
        _creating = me;
        SignInPanel.Visibility = ForgotPanel.Visibility = Visibility.Collapsed; FoxArea.Visibility = Visibility.Collapsed;
        ErrorBox.Visibility = Visibility.Collapsed; Busy(null);
        CreatePanel.Visibility = Visibility.Visible; CreateFields.Visibility = Visibility.Visible; CreateKeyBox.Visibility = Visibility.Collapsed;
        var first = me.DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        CreateIntro.Text = $"Hi {first}! From now on you sign in with your login name {me.LoginText} and a password you make now. Your access code stops working after this.";
        NewPass.Password = ""; NewPass2.Password = "";
        Dispatcher.BeginInvoke(() => NewPass.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>For the self-test: the new password typed in both boxes.</summary>
    internal void TypeNewPassword(string a, string b) { NewPass.Password = a; NewPass2.Password = b; }
    internal string CreateMessage => CreateStrength.Text;
    internal bool CreateShowing => CreatePanel.Visibility == Visibility.Visible;

    private void OnNewPassChanged(object sender, RoutedEventArgs e)
    {
        ErrorBox.Visibility = Visibility.Collapsed;
        var pw = NewPass.Password;
        var problem = pw.Length == 0 ? null : LoginRules.PasswordProblem(pw);
        var (level, text) = LoginRules.Strength(pw);
        CreateStrength.Text = pw.Length == 0 ? "Letters and at least one digit, and a capital letter or a symbol (! @ # $ …)."
            : problem ?? (NewPass2.Password.Length > 0 && NewPass2.Password != pw ? "The two passwords are not the same yet." : $"Strength: {text}");
        CreateStrength.Foreground = new SolidColorBrush(problem == null && (NewPass2.Password.Length == 0 || NewPass2.Password == pw) && level >= 1
            ? Color.FromRgb(0x9C, 0xFF, 0x8A) : Color.FromRgb(0xFF, 0xB8, 0x6B));
        if (_createShown) ShownPass.Text = pw;
    }

    private void OnCreateEye(object sender, RoutedEventArgs e)
    {
        _createShown = !_createShown;
        ShownPass.Text = NewPass.Password;
        ShownPass.Visibility = _createShown ? Visibility.Visible : Visibility.Collapsed;
        CreateEye.Content = _createShown ? "\uED1A" : "\uE7B3";
        CreateEye.ToolTip = _createShown ? "Hide password" : "Show password";
    }

    private void OnNewPassKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; OnCreatePassword(sender, e); } }

    private async void OnCreatePassword(object sender, RoutedEventArgs e)
    {
        if (_creating == null || _busy) return;
        var pw = NewPass.Password;
        if (LoginRules.PasswordProblem(pw) is { } problem) { ShowError(problem); NewPass.Focus(); return; }
        if (NewPass2.Password != pw) { ShowError("The two passwords are not the same. Type it again."); NewPass2.Focus(); return; }
        _busy = true; CreateButton.IsEnabled = false; Busy("Saving your password…");
        try
        {
            var key = await PromoApi.Instance.CreateOwnPasswordAsync(pw, _creating.IsAdmin);
            NewPass.Password = ""; NewPass2.Password = ""; ShownPass.Text = "";
            if (!string.IsNullOrEmpty(key))
            {
                CreateFields.Visibility = Visibility.Collapsed;
                CreateKeyText.Text = key;
                CreateKeyBox.Visibility = Visibility.Visible;
                return;
            }
            OnCreateDone(sender, e);
        }
        catch (CloudException ex) { ShowError(ex.Message); }
        finally { _busy = false; CreateButton.IsEnabled = true; Busy(null); }
    }

    private void OnCopyCreateKey(object sender, RoutedEventArgs e) { try { Clipboard.SetText(CreateKeyText.Text); } catch { } }

    private void OnCreateDone(object sender, RoutedEventArgs e)
    {
        if (_creating != null) { _creating.HasPassword = true; _creating.PasswordSetAt = DateTimeOffset.Now; }
        CreateKeyText.Text = "";
        Accepted = true;
        Close();
    }

    private void OnOffline(object sender, RoutedEventArgs e)
    {
        AppSession.SignOut();
        Accepted = true;
        Close();
    }

    private void ShowError(string text) { ErrorText.Text = text; ErrorBox.Visibility = Visibility.Visible; }

    /// <summary>Remembers (without the code) whether an Order Clerk used this PC - that allows offline work here.</summary>
    private sealed class LastUser
    {
        public string Name { get; set; } = "";
        /// <summary>1.0.3 the login name is filled in next time (never the password or code).</summary>
        public string LoginName { get; set; } = "";
        public bool Clerk { get; set; }
        private static string FilePath => Path.Combine(AppInfo.DataDir, "last_user.json");

        public static LastUser? Read()
        {
            try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<LastUser>(File.ReadAllText(FilePath)) : null; } catch { return null; }
        }

        public static void Write(Profile p)
        {
            try
            {
                Directory.CreateDirectory(AppInfo.DataDir);
                var old = Read();
                // once an Order Clerk has worked here, offline stays available on this PC
                File.WriteAllText(FilePath, JsonSerializer.Serialize(new LastUser { Name = p.DisplayName, LoginName = p.LoginName ?? old?.LoginName ?? "", Clerk = p.CanUseClerk || old?.Clerk == true }));
            }
            catch { }
        }
    }
}
