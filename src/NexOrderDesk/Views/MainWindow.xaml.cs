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
        PlaceOnScreen();                                              // v0.6.5 size that fits this screen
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
        StateChanged += (_, _) => { _vm.SetPace(IsActive, WindowState == WindowState.Minimized); MemoryTrim.WindowState(WindowState == WindowState.Minimized || !IsVisible); };
        // v0.6.4: the background sync slows down while PromoSys is behind other programs or minimised
        Activated += (_, _) => _vm.SetPace(true, WindowState == WindowState.Minimized);
        Deactivated += (_, _) => _vm.SetPace(false, WindowState == WindowState.Minimized);
        // v0.6.5: the tray icon, and desktop notifications while you work in another program (or PromoSys is in the tray)
        if (!SelfTest.IsRunning) Loaded += (_, _) => TrayIcon.Show(ShowFromTray, () => App.Quit());
        SizeChanged += (_, e) => _vm.SetNarrow(e.NewSize.Width < 1180);      // v0.6.5 small screens: side bar as icons
        _vm.DesktopNotify += (n, section) =>
        {
            if (IsVisible && IsActive && WindowState != WindowState.Minimized) return;     // you are looking at PromoSys: the in-app message is enough
            // v0.6.11 round picture, number, name, customer; View (on hover) opens PromoSys at the order
            Notifier.ShowOrder(n, () =>
            {
                ShowFromTray();
                if (section is { } s) _vm.Section = s;
                if (n.OrderId is { Length: > 0 } id && section is AppSection.Sheets or AppSection.Finance) _ = _vm.OpenOrderByIdAsync(id, false);
            });
        };
    }

    // ---------------------------------------------------------------- v0.6.5 size, tray
    /// <summary>Opens where it was when that still fits a screen, else as large as fits (at most 1440 x 900), centred.</summary>
    private void PlaceOnScreen()
    {
        var work = WindowFrame.WorkArea(this);
        var p = UiPrefs.Instance;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var virt = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (p.MainBounds is { Length: 4 } b && b[2] >= MinWidth && b[3] >= MinHeight && b[2] <= work.Width + 1 && b[3] <= work.Height + 1
            && virt.Contains(new Rect(b[0], b[1], b[2], b[3])))
        {
            Left = b[0]; Top = b[1]; Width = b[2]; Height = b[3];
        }
        else
        {
            Width = Math.Max(Math.Min(MinWidth, work.Width), Math.Min(1440, Math.Round(work.Width * 0.94)));
            Height = Math.Max(Math.Min(MinHeight, work.Height), Math.Min(900, Math.Round(work.Height * 0.94)));
            Left = work.Left + (work.Width - Width) / 2;
            Top = work.Top + (work.Height - Height) / 2;
        }
        if (p.MainMaximized && !SelfTest.IsRunning) Loaded += (_, _) => WindowState = WindowState.Maximized;
    }

    private void SaveBounds()
    {
        if (SelfTest.IsRunning) return;
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (r.Width < 100 || r.Height < 100 || double.IsInfinity(r.Width)) return;
        UiPrefs.Instance.MainBounds = new[] { Math.Round(r.Left), Math.Round(r.Top), Math.Round(r.Width), Math.Round(r.Height) };
        UiPrefs.Instance.MainMaximized = WindowState == WindowState.Maximized;
        UiPrefs.Instance.Save();
    }

    /// <summary>Close (X / Alt+F4): PromoSys goes to the tray and keeps syncing and notifying; Quit PromoSys in the tray menu ends it.</summary>
    private void HideToTray()
    {
        SaveBounds();
        Hide();
        _vm.SetPace(false, true);
        MemoryTrim.WindowState(true);
        if (!UiPrefs.Instance.TrayHintShown)
        {
            UiPrefs.Instance.TrayHintShown = true; UiPrefs.Instance.Save();
            Notifier.Show("PromoSys is still running", "It keeps your orders up to date and notifies you. Right-click the PromoSys icon next to the clock to quit.",
                          StatusBrushes.Green, ShowFromTray, test: true);
        }
    }

    /// <summary>Back from the tray (or started again): on screen, in front.</summary>
    public void ShowFromTray()
    {
        if (_signingOut) return;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = UiPrefs.Instance.MainMaximized ? WindowState.Maximized : WindowState.Normal;
        Activate();
        Topmost = true; Topmost = false;          // in front of the program that had the focus
        Focus();
        _vm.SetPace(true, false);
    }

    /// <summary>Quit PromoSys (tray menu): asks about open sheets that are not submitted; false = stay.</summary>
    public bool CloseForQuit()
    {
        if (_vm.HasUnsavedSheets)
        {
            ShowFromTray();
            if (MessageBox.Show(this, "Quit PromoSys? Order sheets that are open and not submitted are lost.", AppInfo.ProductName,
                                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return false;
        }
        _quitting = true;
        SaveBounds();
        _vm.Stop();
        Close();
        return true;
    }
    private bool _quitting;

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
            UpdatePill.Content = $"Update {r.Manifest.Version} available";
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
    /// <summary>v0.7.3 the bug icon: report a problem or request a feature.</summary>
    private void OnFeedback(object sender, RoutedEventArgs e)
    {
        Uncheck(sender);
        FeedbackWindow.Open(this, DataContext is MainViewModel vm ? vm.Section.ToString() : "");
    }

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
        if (_signingOut) { SaveBounds(); TrayIcon.Hide(); return; }
        if (App.Exiting && !_quitting) { SaveBounds(); _vm.Stop(); }
        if (_quitting || App.Exiting || SelfTest.IsRunning) { TrayIcon.Hide(); return; }
        // v0.6.5: Close keeps PromoSys running in the tray (Quit PromoSys in the tray menu ends it)
        e.Cancel = true;
        HideToTray();
    }

    // ---------------------------------------------------------------- keyboard
    // Ctrl+P opens Print / PDF. Ctrl+V:
    //  - typing in any text field (incl. a workspace text box) with text on the clipboard -> normal paste into that field
    //  - a free workspace on screen (back side, advance sheet, DTF, flag artwork) -> pictures / text become movable objects there
    //  - otherwise a picture goes to the selected image card (or the first empty one) on the front side
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // v0.7.4 shortcuts everywhere (Ctrl+K command palette, Alt+N notifications, Ctrl+1…9 sections, F1 the list ...)
        if (e.Handled) return;
        if (GlobalKey(e)) { e.Handled = true; return; }
        // Ctrl+F (outside the order sheets): search
        if (e.Key == Key.F && !_vm.IsSheetsSection && Keyboard.Modifiers == ModifierKeys.Control) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; return; }
        if (e.Key == Key.Escape && (_vm.NoticesOpen || _vm.SearchOpen)) { _vm.NoticesOpen = false; _vm.SearchOpen = false; e.Handled = true; return; }
        if (!_vm.IsSheetsSection) return;                       // keys belong to the order sheets only
        var tab = _vm.SelectedTab;
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        // v0.7.4 Ctrl+Tab / Ctrl+Shift+Tab: the next / previous open order
        if (e.Key == Key.Tab && ctrl)
        {
            var open = _vm.TabsView.Cast<OrderViewModel>().ToList();
            if (open.Count > 1)
            {
                int i = tab == null ? -1 : open.IndexOf(tab);
                int step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1;
                _vm.SelectedTab = open[((i + step) % open.Count + open.Count) % open.Count];
            }
            e.Handled = true; return;
        }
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
