using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
using NexOrderDesk.Views.Sections;
namespace NexOrderDesk.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private bool _signingOut;

    public MainWindow()
    {
        InitializeComponent();
        // v0.6: own thin frame - minimise / maximise (Windows 11 snap layouts) / close in the caption
        CaptionButtons.Children.Add(WindowFrame.CaptionButton("\uE921", "Minimise", () => WindowState = WindowState.Minimized, false));
        var max = WindowFrame.CaptionButton("\uE922", "Maximise", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, false);
        StateChanged += (_, _) => ((TextBlock)max.Content).Text = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        CaptionButtons.Children.Add(max);
        CaptionButtons.Children.Add(WindowFrame.CaptionButton("\uE8BB", "Close", Close, true));
        WindowFrame.AttachCustom(this, max);
        _vm = new MainViewModel();
        DataContext = _vm;
        _vm.SessionEnded += (_, msg) => Dispatcher.BeginInvoke(new Action(() => SignOut(msg, ask: false)));
        // v0.6.1 start-up reveal (by the animation level in My profile)
        Motion.Skeleton = SkeletonPane;
        SkeletonPane.Tag = (SkeletonPane.Resources["Shimmer"] as System.Windows.Media.LinearGradientBrush)?.RelativeTransform;
        if (!Motion.Off && !SelfTest.IsRunning)
        {
            // Showcase: logo reveal; Flow: the side bar icons come in; Simple: nothing extra (like v0.6.0)
            if (Motion.Effective == Motion.Showcase) Splash.Visibility = Visibility.Visible;
            ContentRendered += (_, _) => StartReveal();
        }
        Closed += (_, _) => { if (Motion.Skeleton == SkeletonPane) Motion.Skeleton = null; };
        // v0.6.2: WhatsApp gets the whole panel (no top bar); it starts the first time it is opened, then stays connected
        _vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.IsWhatsAppSection)) WhatsAppMode(_vm.IsWhatsAppSection); };
        // v0.6.3: switched off by the Admin, signing out or closing = WhatsApp's browser ends; minimised = least memory
        _vm.WhatsAppDisabled += () => Dispatcher.BeginInvoke(new Action(() => WaPane.Shutdown()));
        Closed += (_, _) => WaPane.Shutdown();
        StateChanged += (_, _) => { WaPane.Minimised(WindowState == WindowState.Minimized); _vm.SetPace(IsActive, WindowState == WindowState.Minimized); };
        // v0.6.4: the background sync slows down while PromoSys is behind other programs or minimised
        Activated += (_, _) => _vm.SetPace(true, WindowState == WindowState.Minimized);
        Deactivated += (_, _) => _vm.SetPace(false, WindowState == WindowState.Minimized);
    }

    /// <summary>v0.6.4 the person picked another place for WhatsApp: close the current one (it opens in the new place next time,
    /// or right away when WhatsApp is the open section).</summary>
    public void ResetWhatsApp()
    {
        WaPane.Shutdown();
        if (_vm.IsWhatsAppSection) _ = WaPane.OpenAsync();
    }

    private void WhatsAppMode(bool on)
    {
        TopRow.Height = new GridLength(on ? 0 : 66);
        TopBar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
    }

    private void StartReveal() => Motion.Reveal(Splash, SplashLogo, LogoBox, () =>
    {
        // side bar icons one after the other, then the open section's cards
        int i = 0;
        foreach (var rb in FindNav(this)) Motion.SlideIn(rb, 40 + 35 * i++);
        Motion.Stagger(Sections);
    });

    private static IEnumerable<RadioButton> FindNav(DependencyObject d)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            if (c is RadioButton { IsVisible: true } rb && rb.GroupName is "Nav" or "NavAcc") { yield return rb; continue; }
            foreach (var x in FindNav(c)) yield return x;
        }
    }

    /// <summary>Set by App: called after sign-out to show the sign-in window again.</summary>
    public Action<string?>? SignedOut { get; set; }
    /// <summary>True while the window closes because of a sign-out (the app keeps running).</summary>
    public bool IsSigningOut => _signingOut;

    // ---------------------------------------------------------------- online updates
    private UpdateCheckResult? _startupResult;

    /// <summary>Start-up check (if switched on): quiet - only a small "Update available" button appears. Offline = nothing happens.</summary>
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!AppInfo.UpdatesConfigured || !SettingsService.Instance.AutoCheckUpdates) return;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3));            // let the app finish starting first
            var r = await UpdateService.CheckAsync();
            if (r.State != UpdateState.Available || r.Manifest == null) return;
            if (string.Equals(SettingsService.Instance.SkippedVersion, r.Manifest.Version, StringComparison.OrdinalIgnoreCase)) return;
            _startupResult = r;
            UpdatePill.Content = $"⬆  Update {r.Manifest.Version} available";
            UpdatePill.Visibility = Visibility.Visible;
        }
        catch { /* no internet / GitHub unavailable: keep working silently */ }
    }

    private void OnUpdatePill(object sender, RoutedEventArgs e) => UpdateWindow.Open(_startupResult);

    private void OnCheckUpdates(object sender, RoutedEventArgs e) => UpdateWindow.Open();

    // ---------------------------------------------------------------- account
    private static void Uncheck(object sender) { if (sender is RadioButton r) r.IsChecked = false; }

    /// <summary>Enter opens the first search result, Esc closes the list.</summary>
    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { _vm.SearchOpen = false; _vm.SearchText = ""; e.Handled = true; }
        else if (e.Key == Key.Enter && _vm.SearchHits.FirstOrDefault() is { } hit) { _vm.OpenHitCommand.Execute(hit); e.Handled = true; }
        else if (e.Key == Key.Down && _vm.SearchHits.Count > 0) _vm.SearchOpen = true;
    }

    private void OnAdmin(object sender, RoutedEventArgs e)
    {
        Uncheck(sender);
        if (AppSession.IsAdmin) new AdminWindow { Owner = this }.ShowDialog();
        else if (AppSession.User?.CanManageUsers == true) new AdminWindow(leaderMode: true) { Owner = this }.ShowDialog();
        else return;
        _ = _vm.RefreshAsync();
    }

    private void OnSignOut(object sender, RoutedEventArgs e) { Uncheck(sender); SignOut(null, ask: true); }

    /// <summary>v0.3: profile (picture, access, keep me signed in).</summary>
    private void OnProfile(object sender, RoutedEventArgs e)
    {
        Uncheck(sender);
        if (!AppSession.IsOnline) { MessageBox.Show(this, "Working offline - sign in to see your profile.", AppInfo.ProductName); return; }
        var w = new ProfileWindow(_vm.DepartmentName, _vm.AvatarChanged) { Owner = this };
        w.ShowDialog();
        if (w.SignOutRequested) SignOut(null, ask: true);
    }

    private void SignOut(string? message, bool ask)
    {
        if (_signingOut) return;
        if (ask && _vm.HasUnsavedSheets &&
            MessageBox.Show(this, "Sign out? Order sheets that are open and not submitted are closed without saving.", AppInfo.ProductName,
                            MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _signingOut = true;
        _vm.Stop();
        AppSession.SignOut();
        var after = SignedOut;
        Close();
        after?.Invoke(message);
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_signingOut) return;
        if (_vm.HasUnsavedSheets &&
            MessageBox.Show(this, "Close PromoSys? Order sheets that are open and not submitted are lost.", AppInfo.ProductName,
                            MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) { e.Cancel = true; return; }
        _vm.Stop();
    }

    // ---------------------------------------------------------------- keyboard
    // Ctrl+P opens Print / PDF. Ctrl+V:
    //  - typing in any text field (incl. a workspace text box) with text on the clipboard -> normal paste into that field
    //  - a free workspace on screen (back side, advance sheet, DTF, flag artwork) -> pictures / text become movable objects there
    //  - otherwise a picture goes to the selected image card (or the first empty one) on the front side
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Ctrl+K / Ctrl+F (outside the order sheets): search
        if ((e.Key == Key.K || (e.Key == Key.F && !_vm.IsSheetsSection)) && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; return; }
        if (!_vm.IsSheetsSection) return;                       // keys belong to the order sheets only
        var tab = _vm.SelectedTab;
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (e.Key == Key.P && ctrl && tab != null) { if (tab.ShowPrintPdf) tab.PrintCommand.Execute(null); e.Handled = true; return; }
        // Ctrl+N: new order (opens the order-type menu); Ctrl+Shift+N: new order of the same type as this tab
        if (e.Key == Key.N && ctrl)
        {
            e.Handled = true;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (shift && tab != null) _vm.NewOrderCommand.Execute(tab.Type);
            else SheetsPane.OpenNewOrderMenu();
            return;
        }
        // Ctrl+C on a selected picture (front cards, back side, DTF, flags) copies it; in a text field it copies text as usual
        if (e.Key == Key.C && ctrl && tab?.IsEditable == true)
        {
            if (Keyboard.FocusedElement is TextBox) return;
            if (FreeCanvasView.ActiveVisible()?.CopySelected() == true) e.Handled = true;
            return;
        }
        if (e.Key != Key.V || !ctrl || tab == null) return;
        bool advanceEditable = tab.IsAdvanceSide && tab.FinanceEditable;
        if (!tab.IsEditable && !advanceEditable) return;
        try
        {
            bool hasImage = ImageLoader.ClipboardHasImage();
            bool inTextField = Keyboard.FocusedElement is TextBox;
            if (inTextField && !hasImage) return;                          // ordinary text paste

            var canvas = FreeCanvasView.ActiveVisible();
            if (canvas != null && (!inTextField || FreeCanvasView.IsCanvasTextBox(Keyboard.FocusedElement) || !tab.IsGarment || tab.IsBackSide || tab.IsAdvanceSide))
            {
                if (canvas.Paste()) e.Handled = true;
                return;
            }
            if (hasImage && tab.IsFrontSide && ImageUploadPanel.PasteFromClipboard()) e.Handled = true;
        }
        catch (System.Runtime.InteropServices.COMException) { /* clipboard busy */ }
    }
}
