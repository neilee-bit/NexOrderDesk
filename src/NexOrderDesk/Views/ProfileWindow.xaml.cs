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
        // 1.0 pages with a list on the left; never taller than the screen
        Height = Math.Min(620, Math.Max(440, SystemParameters.WorkArea.Height - 100));
        Width = Math.Min(860, Math.Max(720, SystemParameters.WorkArea.Width - 120));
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
        if (me.LoginText.Length > 0) Fact("Login name", me.LoginText);                                  // 1.0.3
        if (me.IsAdmin && me.HasPassword) Fact("Signs in with", "Login name and password");
        else if (me.CodeHint.Length > 0) Fact("Access code", "…" + me.CodeHint);
        Fact("Company server", FileStore.Description, FileStore.UseServer ? (FileStore.ServerOnline == false ? ViewModels.StatusBrushes.Amber : ViewModels.StatusBrushes.Green) : null);
        Fact("Sync", AppSession.IsOnline ? (ViewModels.MainViewModel.ConnectionText.Length > 0 ? ViewModels.MainViewModel.ConnectionText : "Online") : "Offline - working on this PC only",
             AppSession.IsOnline ? ViewModels.StatusBrushes.Green : ViewModels.StatusBrushes.Red);
        ShowAnimationLevel();
        ShowLiteAndStartup();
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
        BuildAccent();
        ShowAbout();
        UpdateNotice.Changed += ShowAboutLater;
        Closed += (_, _) => UpdateNotice.Changed -= ShowAboutLater;
    }

    // ---------------------------------------------------------------- 1.0 pages
    /// <summary>The page names, in the order of the list on the left.</summary>
    internal static readonly string[] PageNames = { "account", "look", "notify", "security", "about" };

    /// <summary>Shows one page (also for the self-test and "Check for updates" from the menu).</summary>
    internal void ShowPage(string name)
    {
        var pages = new (string Name, FrameworkElement Page, RadioButton Nav)[]
        {
            ("account", PageAccount, NavAccount), ("look", PageLook, NavLook), ("notify", PageNotify, NavNotify),
            ("security", PageSecurity, NavSecurity), ("about", PageAbout, NavAbout),
        };
        foreach (var (n, page, nav) in pages)
        {
            bool on = n == name;
            page.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on) nav.IsChecked = true;
        }
        Scroller.ScrollToTop();
        CurrentPage = name;
    }

    internal string CurrentPage { get; private set; } = "account";

    private void OnNav(object sender, RoutedEventArgs e)
    {
        if (sender == NavAccount) ShowPage("account");
        else if (sender == NavLook) ShowPage("look");
        else if (sender == NavNotify) ShowPage("notify");
        else if (sender == NavSecurity) ShowPage("security");
        else ShowPage("about");
    }

    // ---------------------------------------------------------------- 1.0 accent colour
    private void BuildAccent()
    {
        Swatches.Children.Clear();
        foreach (var p in Core.Accent.Palette) Swatches.Children.Add(Swatch(p.Key, p.Name, p.Hex));
        RecentSwatches.Children.Clear();
        foreach (var r in UiPrefs.Instance.AccentRecent.Take(6))
        {
            var parts = r.Split('|');
            if (parts.Length != 2) continue;
            var preset = Core.Accent.Palette.FirstOrDefault(x => x.Key == parts[0]);
            RecentSwatches.Children.Add(Swatch(parts[0], preset?.Name ?? parts[1], parts[1]));
        }
        RecentLabel.Visibility = RecentSwatches.Visibility = RecentSwatches.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var now = Core.Accent.Palette.FirstOrDefault(x => x.Key == Core.ShellTheme.AccentKey);
        AccentName.Text = now?.Name ?? "Custom colour";
    }

    private RadioButton Swatch(string key, string name, string hex)
    {
        var c = Core.Accent.Parse(hex);
        var fill = new SolidColorBrush(c); fill.Freeze();
        var check = new TextBlock { Text = "\uE73E", FontFamily = Core.Ui.IconFont, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                    Foreground = Models.ColorMath.Contrast(Colors.White, c) >= 3 ? Brushes.White : Brushes.Black };
        var rb = new RadioButton
        {
            GroupName = null, Width = 38, Height = 38, Margin = new Thickness(0, 0, 6, 6),
            Cursor = System.Windows.Input.Cursors.Hand, ToolTip = name, Tag = key + "|" + hex, IsChecked = key == Core.ShellTheme.AccentKey,
            Template = SwatchTemplate(fill, check),
        };
        System.Windows.Automation.AutomationProperties.SetName(rb, name);
        rb.Checked += (_, _) => PickAccent(key, hex);
        return rb;
    }

    private static ControlTemplate SwatchTemplate(Brush fill, TextBlock check)
    {
        // a rounded square; the chosen one has a ring and a tick
        var t = new ControlTemplate(typeof(RadioButton));
        var ring = new FrameworkElementFactory(typeof(Border), "Ring");
        ring.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        ring.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        ring.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        ring.SetValue(Border.PaddingProperty, new Thickness(2));
        var box = new FrameworkElementFactory(typeof(Border));
        box.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        box.SetValue(Border.BackgroundProperty, fill);
        var tick = new FrameworkElementFactory(typeof(TextBlock), "Tick");
        tick.SetValue(TextBlock.TextProperty, check.Text);
        tick.SetValue(TextBlock.FontFamilyProperty, check.FontFamily);
        tick.SetValue(TextBlock.FontSizeProperty, check.FontSize);
        tick.SetValue(TextBlock.ForegroundProperty, check.Foreground);
        tick.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        tick.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        tick.SetValue(VisibilityProperty, Visibility.Hidden);
        box.AppendChild(tick);
        ring.AppendChild(box);
        t.VisualTree = ring;
        var chosen = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
        chosen.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("ShellText"), "Ring"));
        chosen.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible, "Tick"));
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("ShellLine"), "Ring"));
        t.Triggers.Add(hover);
        t.Triggers.Add(chosen);
        return t;
    }

    /// <summary>Applies the colour at once and keeps it (with the recent colours) on this PC.</summary>
    internal void PickAccent(string key, string hex)
    {
        if (key == Core.ShellTheme.AccentKey && (hex == Core.ShellTheme.AccentHex || Core.ShellTheme.AccentHex.Length == 0)) { SyncSwatches(); return; }
        Core.ShellTheme.SetAccent(key, hex);
        var p = UiPrefs.Instance;
        p.AccentKey = key; p.AccentHex = hex;
        p.AccentRecent.RemoveAll(x => x.StartsWith(key + "|"));
        p.AccentRecent.Insert(0, key + "|" + hex);
        if (p.AccentRecent.Count > 6) p.AccentRecent.RemoveRange(6, p.AccentRecent.Count - 6);
        p.Save();
        Dispatcher.BeginInvoke(BuildAccent, System.Windows.Threading.DispatcherPriority.Background);
        StatusText.Text = "Accent colour changed.";
    }

    private void SyncSwatches()
    {
        foreach (var panel in new[] { Swatches, RecentSwatches })
            foreach (var rb in panel.Children.OfType<RadioButton>())
                rb.IsChecked = ((string)rb.Tag).StartsWith(Core.ShellTheme.AccentKey + "|");
    }

    // ---------------------------------------------------------------- 1.0 about & updates
    private void ShowAboutLater() => Dispatcher.BeginInvoke(ShowAbout);

    private void ShowAbout()
    {
        VersionText.Text = "PromoSys " + Core.AppInfo.DisplayVersion;
        bool ready = UpdateNotice.Available;
        UpdateDot.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        UpdateStateText.Text = !Core.AppInfo.UpdatesConfigured ? "Updates are not set up on this PC."
                             : ready ? $"Version {UpdateNotice.Version} is ready to install." : "Press the button to look for a new version.";
        CheckUpdateButton.Content = ready ? "Update to " + UpdateNotice.Version : "Check for updates";
        CheckUpdateButton.IsEnabled = Core.AppInfo.UpdatesConfigured;
        StartupText.Text = Core.StartupTrace.Summary;
    }

    private void OnCheckUpdates(object sender, RoutedEventArgs e) => UpdatePanel.Open(UpdateNotice.Latest);

    private void OnShortcuts(object sender, RoutedEventArgs e) => ShortcutsWindow.Open(Owner ?? this);

    /// <summary>1.0.1 the start-up report (text file) in the file viewer.</summary>
    private void OnStartupReport(object sender, RoutedEventArgs e)
    {
        var f = System.IO.Path.Combine(Core.AppInfo.DataDir, "startup-report.txt");
        try { System.IO.File.WriteAllText(f, Core.StartupTrace.Report()); } catch { }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(f) { UseShellExecute = true }); }
        catch { MessageBox.Show(this, Core.StartupTrace.Report(), "Start-up report"); }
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

    // ---------------------------------------------------------------- v0.6.4 Lite mode, v0.7 start with Windows
    private bool _sizeLoading;
    private void ShowLiteAndStartup()
    {
        _sizeLoading = true;
        SizeBox.ItemsSource = Core.DisplaySize.Sizes.Select(Core.DisplaySize.Label).ToList();
        SizeBox.SelectedIndex = Array.IndexOf(Core.DisplaySize.Sizes, Core.DisplaySize.Current);
        _sizeLoading = false;
        LiteBox.IsChecked = Core.LiteMode.On;
        GlassBox.IsChecked = Core.ShellTheme.Glass;
        ShowGlass();
        StartupBox.IsChecked = StartupService.Enabled;
    }

    private void OnStartup(object sender, RoutedEventArgs e)
    {
        UiPrefs.Instance.StartupDecided = true; UiPrefs.Instance.Save();
        StartupService.Enabled = StartupBox.IsChecked == true;
        StartupBox.IsChecked = StartupService.Enabled;
    }

    /// <summary>1.0.4 Liquid glass on / off (kept on this PC), shown at once everywhere.</summary>
    private void OnGlass(object sender, RoutedEventArgs e)
    {
        bool on = GlassBox.IsChecked == true;
        UiPrefs.Instance.LiquidGlass = on; UiPrefs.Instance.Save();
        GlassFade.Run(() => Core.ShellTheme.SetGlass(on));
        ShowGlass();
    }

    // 1.0.5 the six glass looks right here (a click switches the whole app), the full settings in their own window
    private GlassModePicker? _glassPicker;
    internal GlassModePicker? GlassPicker => _glassPicker;

    private void ShowGlass()
    {
        if (_glassPicker == null)
        {
            _glassPicker = new GlassModePicker(compact: true);
            _glassPicker.ModeChosen += m =>
            {
                var cfg = Core.ShellTheme.GlassCfg.Copy();
                cfg.Mode = m;
                GlassFade.Run(() =>
                {
                    Core.ShellTheme.SetGlassConfig(cfg);
                    if (!Core.ShellTheme.Glass) { UiPrefs.Instance.LiquidGlass = true; UiPrefs.Instance.Save(); Core.ShellTheme.SetGlass(true); }
                });
                ShowGlass();
            };
            GlassPickerHost.Content = _glassPicker;
            Core.ShellTheme.GlassChanged += OnGlassChanged;
            Closed += (_, _) => Core.ShellTheme.GlassChanged -= OnGlassChanged;
        }
        var g = Core.ShellTheme.GlassCfg;
        _glassPicker.Refresh(g, Core.ShellTheme.EffectiveDark(Core.ShellTheme.AppDark, true, g));
        GlassBox.IsChecked = Core.ShellTheme.Glass;
        GlassNow.Text = Core.ShellTheme.Glass ? $"On: {Core.GlassStyle.Info(g.Mode).Name}" : $"Off - pick a look to turn it on ({Core.GlassStyle.Info(g.Mode).Name} is chosen).";
    }

    private void OnGlassChanged() => Dispatcher.BeginInvoke(ShowGlass);

    private void OnGlassCustomize(object sender, RoutedEventArgs e)
    {
        GlassSettingsWindow.Open(this);
        ShowGlass();
    }

    /// <summary>1.0.3 the new size shows at once in every PromoSys window.</summary>
    private void OnDisplaySize(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_sizeLoading || SizeBox.SelectedIndex < 0) return;
        Core.DisplaySize.Set(Core.DisplaySize.Sizes[SizeBox.SelectedIndex]);
    }

    private void OnLite(object sender, RoutedEventArgs e)
    {
        Core.LiteMode.Set(LiteBox.IsChecked == true);
        ShowAnimationLevel();
    }

    private void OnRemember(object sender, RoutedEventArgs e)
    {
        LoginStore.Remember(RememberBox.IsChecked == true);
        StatusText.Text = RememberBox.IsChecked == true ? "✔  You stay signed in on this PC." : "Next time PromoSys asks for your login name and password or code.";
    }

    private void OnSignOut(object sender, RoutedEventArgs e) { SignOutRequested = true; Close(); }
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
