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
        CodeBox.Focus();
        // v0.3: signed in before with "Keep me signed in" - sign in by itself
        var saved = Services.LoginStore.Load();
        if (saved == null || !CloudConfig.IsConfigured || _skipAuto) return;
        _busy = true;
        SignInButton.IsEnabled = false; CodeBox.IsEnabled = false;
        Busy(saved.Value.Name.Length > 0 ? $"Signing in as {saved.Value.Name}…" : "Signing in…");
        try
        {
            var me = await Core.StartupTrace.Time("restore sign-in (server)", Services.LoginStore.TryResumeAsync());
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
