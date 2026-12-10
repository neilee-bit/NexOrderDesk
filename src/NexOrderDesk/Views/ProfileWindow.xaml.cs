using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Services;
namespace NexOrderDesk.Views;

/// <summary>v0.3: the signed-in user's profile - picture, department, access, "keep me signed in", sign out.</summary>
public partial class ProfileWindow : Window
{
    private readonly Action _changed;
    public bool SignOutRequested { get; private set; }

    public ProfileWindow(string department, Action changed)
    {
        _changed = changed;
        InitializeComponent();
        NexOrderDesk.Core.WindowFrame.Attach(this);
        // v0.6.10 compact: never more than 560 px high (less on small screens) - the page scrolls inside
        Height = Math.Min(560, Math.Max(380, SystemParameters.WorkArea.Height - 120));
        var me = AppSession.User!;
        NameText.Text = me.DisplayName;
        DeptText.Text = department + (me.IsAdmin ? " · Admin" : "") + (me.IsSectionLeader ? " · Section leader" : "");
        Initials.Text = string.Concat(me.DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
        void Fact(string k, string v, Brush? dot = null)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var key = new TextBlock { Text = k, FontSize = 11.5, Width = 104 };
            key.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
            row.Children.Add(key);
            if (dot != null) row.Children.Add(new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = dot, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
            var val = new TextBlock { Text = v, FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
            val.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
            row.Children.Add(val);
            FactsPanel.Children.Add(row);
        }
        void Chip(Panel into, string text)
        {
            var t = new TextBlock { Text = text, FontSize = 11 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
            var b = new Border { Child = t, CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 6, 6) };
            b.SetResourceReference(Border.BackgroundProperty, "ShellCardHover");
            into.Children.Add(b);
        }
        var see = new List<string>();
        if (me.Department == Workflow.OwnerDept) see.Add("Owners");
        if (me.SeesProgress) see.Add("Order Progress");
        if (me.SeesSheets) see.Add(me.SheetRole == "marketing" ? "Order Sheets (Marketing)" : me.SheetRole == "clerk" ? "Order Sheets (Order Clerk)" : "Order Sheets");
        if (me.SeesFinance || me.CanFinanceCheck) see.Add("Finance Checking");
        if (me.SeesApproved) see.Add("Approved");
        if (me.SeesDeclined) see.Add("Declined");
        if (me.SeesHistory) see.Add("History");
        if (me.IsAdmin || me.Department == Workflow.OwnerDept) see.AddRange(new[] { "Reports", "Customers & payments", "Tasks", "Calendar (on Home)" });
        if (me.IsAdmin) see.Add("Admin");
        if (see.Count == 0) see.Add("-");
        foreach (var a in see) Chip(AccessChips, a);
        if (me.StagePermissions.Count > 0) foreach (var st in me.StagePermissions) Chip(StageChips, Workflow.NameOf(st));
        else { StagesLabel.Visibility = Visibility.Collapsed; StageChips.Visibility = Visibility.Collapsed; }
        if (me.CodeHint.Length > 0) Fact("Access code", "…" + me.CodeHint);
        Fact("Company server", FileStore.Description, FileStore.UseServer ? (FileStore.ServerOnline == false ? ViewModels.StatusBrushes.Amber : ViewModels.StatusBrushes.Green) : null);
        Fact("Sync", AppSession.IsOnline ? (ViewModels.MainViewModel.ConnectionText.Length > 0 ? ViewModels.MainViewModel.ConnectionText : "Online") : "Offline - working on this PC only",
             AppSession.IsOnline ? ViewModels.StatusBrushes.Green : ViewModels.StatusBrushes.Red);
        NightBox.IsChecked = Core.ShellTheme.IsDark;
        ShowAnimationLevel();
        ShowLiteAndWhatsApp();
        RememberBox.IsChecked = LoginStore.HasSaved;
        if (!LoginStore.MayStaySignedIn(me))
        {
            RememberBox.IsEnabled = false; RememberBox.IsChecked = false;
            RememberHint.Text = "Only the Admin and the Owners can stay signed in; you are signed out automatically after a while.";
        }
        BuildNotifications();
        Notifier.Changed += ShowNotifications;                    // the tray menu can switch them off while this is open
        Closed += (_, _) => Notifier.Changed -= ShowNotifications;
        ShowPicture(me.Avatar);
    }

    private void ShowPicture(string? avatar)
    {
        var img = AvatarService.Image(avatar);
        Picture.Fill = img != null ? new ImageBrush(img) { Stretch = Stretch.UniformToFill } : null;
        Picture.Visibility = img != null ? Visibility.Visible : Visibility.Collapsed;
        RemoveButton.Visibility = img != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnPick(object sender, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "Profile picture", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            var b64 = AvatarService.FromFile(d.FileName);
            await PromoApi.Instance.SetAvatarAsync(b64);
            AppSession.User!.Avatar = b64;
            ShowPicture(b64);
            _changed();
            StatusText.Text = "✔  Picture saved.";
        }
        catch (Exception ex) { StatusText.Text = "⚠  " + ex.Message; }
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        try
        {
            await PromoApi.Instance.SetAvatarAsync("");
            AppSession.User!.Avatar = "";
            ShowPicture(null);
            _changed();
        }
        catch (CloudException ex) { StatusText.Text = "⚠  " + ex.Message; }
    }

    /// <summary>v0.6 day / night mode for the whole app (order sheets always stay white).</summary>
    /// <summary>v0.6.1 animation level: off / subtle / full (this PC, this person).</summary>
    private void OnAnimation(object sender, RoutedEventArgs e)
    {
        Core.Motion.Enabled = AnimBox.IsChecked == true;
        ShowAnimationLevel();
    }

    private void ShowAnimationLevel()
    {
        AnimBox.IsChecked = Core.Motion.Enabled;
        AnimStyleText.Text = !Core.Motion.Enabled ? "Off - everything appears at once."
            : Core.Motion.Lite ? "Style: Simple (Lite mode is on)."
            : "Style: " + Core.Motion.StyleName(Core.Motion.Style) + " - the Admin picks it for everyone.";
    }

    // ---------------------------------------------------------------- v0.6.5 desktop notifications
    private readonly RadioButton[] _corners = new RadioButton[4];
    private static readonly string[] CornerKeys = { "tl", "tr", "bl", "br" };
    private static readonly int[] SecondsChoices = { 4, 6, 10, 15, 30 };
    private bool _showingNotify;

    private void BuildNotifications()
    {
        for (int i = 0; i < 4; i++)
        {
            var key = CornerKeys[i];
            var rb = new RadioButton { GroupName = "NotifyCorner", Tag = key, Cursor = System.Windows.Input.Cursors.Hand, Focusable = true,
                                       ToolTip = key switch { "tl" => "Top left", "tr" => "Top right", "bl" => "Bottom left", _ => "Bottom right" } };
            System.Windows.Automation.AutomationProperties.SetName(rb, (string)rb.ToolTip);
            rb.Template = CornerTemplate(key);
            rb.Click += (_, _) => { if (!_showingNotify) Notifier.Corner = key; };
            Grid.SetRow(rb, i / 2); Grid.SetColumn(rb, i % 2);
            CornerGrid.Children.Add(rb);
            _corners[i] = rb;
        }
        for (int n = 1; n <= 5; n++)
        {
            int v = n;
            var rb = new RadioButton { Style = (Style)FindResource("SegButton"), GroupName = "NotifyCount", Content = n.ToString(), Height = 28, ToolTip = $"{n} at once" };
            rb.Click += (_, _) => { if (!_showingNotify) Notifier.MaxShown = v; };
            CountBar.Children.Add(rb);
        }
        foreach (var sec in SecondsChoices)
        {
            int v = sec;
            var rb = new RadioButton { Style = (Style)FindResource("SegButton"), GroupName = "NotifySeconds", Content = sec + " s", Height = 28 };
            rb.Click += (_, _) => { if (!_showingNotify) Notifier.Seconds = v; };
            SecondsBar.Children.Add(rb);
        }
        ShowNotifications();
    }

    /// <summary>One corner of the screen preview: a click area with the notification cards drawn in its corner.</summary>
    private static ControlTemplate CornerTemplate(string key)
    {
        bool left = key[1] == 'l', top = key[0] == 't';
        var t = new ControlTemplate(typeof(RadioButton));
        var bd = new FrameworkElementFactory(typeof(Border), "Bd");
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        bd.SetValue(Border.MarginProperty, new Thickness(2));
        var stack = new FrameworkElementFactory(typeof(StackPanel), "Cards");
        stack.SetValue(FrameworkElement.HorizontalAlignmentProperty, left ? HorizontalAlignment.Left : HorizontalAlignment.Right);
        stack.SetValue(FrameworkElement.VerticalAlignmentProperty, top ? VerticalAlignment.Top : VerticalAlignment.Bottom);
        stack.SetValue(FrameworkElement.MarginProperty, new Thickness(6));
        bd.AppendChild(stack);
        t.VisualTree = bd;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("ShellHover"), "Bd"));
        t.Triggers.Add(hover);
        var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("ShellSelect"), "Bd"));
        t.Triggers.Add(focus);
        return t;
    }

    /// <summary>Shows the saved choices: the chosen corner holds as many cards as are shown at once, the others one faint outline.</summary>
    private void ShowNotifications()
    {
        _showingNotify = true;
        NotifyBox.IsChecked = Notifier.Enabled;
        SoundBox.IsChecked = Notifier.Sound;
        NotifyOptions.IsEnabled = Notifier.Enabled;
        NotifyOptions.Opacity = Notifier.Enabled ? 1 : 0.5;
        for (int i = 0; i < 4; i++)
        {
            var rb = _corners[i];
            bool chosen = CornerKeys[i] == Notifier.Corner;
            rb.IsChecked = chosen;
            rb.ApplyTemplate();
            if (rb.Template.FindName("Cards", rb) is not StackPanel cards) continue;
            cards.Children.Clear();
            int count = chosen ? Notifier.MaxShown : 1;
            for (int c = 0; c < count; c++)
            {
                var card = new Border { Width = 50, Height = 9, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(0, 0, 0, 3) };
                if (chosen) card.SetResourceReference(Border.BackgroundProperty, "Brand");
                else { card.SetResourceReference(Border.BorderBrushProperty, "ShellFaint"); card.BorderThickness = new Thickness(1); card.Opacity = 0.7; }
                cards.Children.Add(card);
            }
        }
        foreach (RadioButton rb in CountBar.Children) rb.IsChecked = rb.Content as string == Notifier.MaxShown.ToString();
        int near = SecondsChoices.OrderBy(v => Math.Abs(v - Notifier.Seconds)).First();
        foreach (RadioButton rb in SecondsBar.Children) rb.IsChecked = rb.Content as string == near + " s";
        _showingNotify = false;
    }

    private void OnNotify(object sender, RoutedEventArgs e)
    {
        Notifier.Enabled = NotifyBox.IsChecked == true;
        ShowNotifications();
    }

    private void OnNotifySound(object sender, RoutedEventArgs e)
    {
        Notifier.Sound = SoundBox.IsChecked == true;
        if (Notifier.Sound) Notifier.PlaySound(force: true);
    }

    private void OnTestNotify(object sender, RoutedEventArgs e)
    {
        Notifier.ShowOrder(new OrderNotice("Test notification", "1001", "Sample order", "Customer name", "", ViewModels.StatusBrushes.Green),
                           () => { }, "test-" + DateTime.UtcNow.Ticks, test: true);
        StatusText.Text = Notifier.WindowsAllows() ? "" : "Windows \"Do not disturb\" is on - real notifications wait until it is off.";
    }

    // ---------------------------------------------------------------- v0.6.4 Lite mode, WhatsApp browser
    private bool _showingWa;

    private void ShowLiteAndWhatsApp()
    {
        LiteBox.IsChecked = Core.LiteMode.On;
        _showingWa = true;
        var items = new List<KeyValuePair<string, string>> { new(WhatsAppBrowsers.Auto, "Automatic - inside PromoSys (recommended)") };
        items.AddRange(WhatsAppBrowsers.Installed.Select(b => new KeyValuePair<string, string>(b.Key, b.Name + " - its own window")));
        WaBrowser.ItemsSource = items;
        var key = UiPrefs.Instance.WhatsAppBrowser;
        WaBrowser.SelectedValue = items.Any(i => i.Key == key) ? key : WhatsAppBrowsers.Auto;
        _showingWa = false;
        // only when the Admin switched WhatsApp on
        WaRow.Visibility = Application.Current?.MainWindow?.DataContext is ViewModels.MainViewModel { CanSeeWhatsApp: true } ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnLite(object sender, RoutedEventArgs e)
    {
        Core.LiteMode.Set(LiteBox.IsChecked == true);
        ShowAnimationLevel();
    }

    private void OnWaBrowser(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_showingWa || WaBrowser.SelectedValue is not string key || key == UiPrefs.Instance.WhatsAppBrowser) return;
        UiPrefs.Instance.WhatsAppBrowser = key; UiPrefs.Instance.Save();
        // close the one in use; WhatsApp opens in the new place the next time it is opened
        if (Application.Current?.MainWindow is Views.MainWindow mw) mw.ResetWhatsApp();
    }

    private void OnNight(object sender, RoutedEventArgs e)
    {
        Core.ThemeRipple.Switch(NightBox.IsChecked == true, Application.Current?.MainWindow);   // v0.6.3 the water ripple
        UiPrefs.Instance.NightMode = Core.ShellTheme.IsDark; UiPrefs.Instance.Save();
    }

    private void OnRemember(object sender, RoutedEventArgs e)
    {
        LoginStore.Remember(RememberBox.IsChecked == true);
        StatusText.Text = RememberBox.IsChecked == true ? "✔  You stay signed in on this PC." : "Next time PromoSys asks for your access code.";
    }

    private void OnSignOut(object sender, RoutedEventArgs e) { SignOutRequested = true; Close(); }
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
