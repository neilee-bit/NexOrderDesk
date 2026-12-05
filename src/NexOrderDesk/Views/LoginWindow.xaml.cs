using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.Views;

/// <summary>
/// Sign-in with an access code (created by the Admin). "Work offline" is offered on PCs where an Order Clerk has signed in
/// before, so order sheets can still be made, printed and saved as PDF when the internet is down.
/// </summary>
public partial class LoginWindow : Window
{
    private bool _busy;

    public LoginWindow(string? message = null)
    {
        InitializeComponent();
        VersionRun.Text = " " + AppInfo.DisplayVersion;
        Stage.SizeChanged += (_, _) => Stage.Clip = new RectangleGeometry(new Rect(0, 0, Stage.ActualWidth, Stage.ActualHeight), 21, 21);
        StartFox();
        if (!string.IsNullOrEmpty(message)) ShowError(message);
        OfflineButton.Visibility = LastUser.Read()?.Clerk == true || !CloudConfig.IsConfigured ? Visibility.Visible : Visibility.Collapsed;
        if (!CloudConfig.IsConfigured) ShowError("This build has no server address, so only offline work is possible.");
    }

    /// <summary>True = signed in (AppSession.User is set) or offline chosen.</summary>
    public bool Accepted { get; private set; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        CodeBox.Focus();
        // v0.3: signed in before with "Keep me signed in" - sign in by itself
        var saved = Services.LoginStore.Load();
        if (saved == null || !CloudConfig.IsConfigured || _skipAuto) return;
        _busy = true;
        SignInButton.IsEnabled = false; CodeBox.IsEnabled = false;
        Busy(saved.Value.Name.Length > 0 ? $"Signing in as {saved.Value.Name}…" : "Signing in…");
        try
        {
            var me = await Services.LoginStore.TryResumeAsync();
            if (me != null)
            {
                AppSession.SignedIn(me);
                LastUser.Write(me);
                Accepted = true;
                Close();
                return;
            }
            ShowError(Services.LoginStore.HasSaved
                ? "No connection to the server right now. Try again, or work offline."
                : "Please sign in again with your access code.");
        }
        finally { _busy = false; SignInButton.IsEnabled = true; CodeBox.IsEnabled = true; Busy(null); CodeBox.Focus(); }
    }

    private bool _skipAuto;
    /// <summary>After signing out the code is asked again (no automatic sign-in).</summary>
    public bool SkipAutoSignIn { set => _skipAuto = value; }

    private void OnCodeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; OnSignIn(sender, e); }
    }

    private void OnCodeChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        ErrorBox.Visibility = Visibility.Collapsed;
        Placeholder.Visibility = CodeBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>"Signing in…" under the code box (null = hide).</summary>
    private void Busy(string? text)
    {
        SignInText.Text = text ?? "";
        SignInText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---------------------------------------------------------------- v0.6.1 the running fox and the five dots
    private DispatcherTimer? _foxTimer;
    private static BitmapImage[]? _foxFrames;
    private int _frame, _tickCount;

    private void StartFox()
    {
        try
        {
            _foxFrames ??= Enumerable.Range(0, 9).Select(i =>
            {
                var b = new BitmapImage(new Uri($"pack://application:,,,/Assets/Login/fox_{i}.png"));
                b.Freeze();
                return b;
            }).ToArray();
        }
        catch { return; }          // no pictures: the screen still works
        Fox.Source = _foxFrames[0];
        if (Motion.Off) { ShowDots(4); return; }
        _foxTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(Motion.Full ? 90 : 120) };
        _foxTimer.Tick += (_, _) =>
        {
            _frame = (_frame + 1) % _foxFrames.Length;
            Fox.Source = _foxFrames[_frame];
            if (++_tickCount % 3 == 0) ShowDots((_tickCount / 3) % 6);
        };
        _foxTimer.Start();
        Closed += (_, _) => _foxTimer?.Stop();
    }

    /// <summary>The dots light up one after the other (like a loading bar), brightest at the front.</summary>
    private void ShowDots(int lit)
    {
        for (int i = 0; i < Dots.Children.Count; i++)
        {
            if (Dots.Children[i] is not System.Windows.Shapes.Ellipse e) continue;
            e.Fill = i > lit ? DotOff : i == lit ? DotOn : DotMid;
        }
    }
    private static readonly Brush DotOff = Frozen("#1D4A1A"), DotMid = Frozen("#2E9E25"), DotOn = Frozen("#6CFF5A");
    private static Brush Frozen(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }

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
        var code = CodeBox.Text;
        if (!AccessCode.LooksValid(code)) { ShowError("Enter your full access code, e.g. K7QM-4XRT-9PWD."); return; }
        _busy = true;
        SignInButton.IsEnabled = false; Busy("Signing in…");
        try
        {
            var me = await PromoApi.Instance.SignInAsync(code);
            AppSession.SignedIn(me);
            // v0.6.1: the Admin and the Owners stay signed in on this PC (until they sign out); everyone else for 12 hours
            Services.LoginStore.Remember(Services.LoginStore.MayStaySignedIn(me));
            Services.LoginStore.StartSession(me);
            LastUser.Write(me);
            Accepted = true;
            Close();
        }
        catch (CloudException ex) { ShowError(ex.Message); CodeBox.SelectAll(); CodeBox.Focus(); }
        catch (Exception ex) { ShowError("Sign-in failed: " + ex.Message); }
        finally { _busy = false; SignInButton.IsEnabled = true; Busy(null); }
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
                File.WriteAllText(FilePath, JsonSerializer.Serialize(new LastUser { Name = p.DisplayName, Clerk = p.CanUseClerk || old?.Clerk == true }));
            }
            catch { }
        }
    }
}
