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
        var me = AppSession.User!;
        NameText.Text = me.DisplayName;
        DeptText.Text = department + (me.IsAdmin ? " · Admin" : "") + (me.IsSectionLeader ? " · Section leader" : "");
        Initials.Text = string.Concat(me.DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
        void Fact(string k, string v)
        {
            var t = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
            var key = new System.Windows.Documents.Run(k + ":  ");
            key.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "ShellMuted");
            t.Inlines.Add(key);
            t.Inlines.Add(new System.Windows.Documents.Run(v));
            FactsPanel.Children.Add(t);
        }
        var see = new List<string>();
        if (me.SeesProgress) see.Add("Order Progress");
        if (me.SeesSheets) see.Add(me.SheetRole == "marketing" ? "Order Sheets (Marketing)" : me.SheetRole == "clerk" ? "Order Sheets (Order Clerk)" : "Order Sheets");
        if (me.SeesFinance) see.Add("Finance Checking");
        if (me.SeesApproved) see.Add("Approved");
        if (me.SeesDeclined) see.Add("Declined");
        if (me.SeesHistory) see.Add("History");
        if (me.IsAdmin || me.Department == Workflow.OwnerDept) see.Add("Reports, Customers (with payments), Tasks, Calendar");
        if (me.Department == Workflow.OwnerDept) see.Insert(0, "Owners");
        Fact("Access", see.Count > 0 ? string.Join(", ", see) : "-");
        Fact("Sections", me.StagePermissions.Count > 0 ? string.Join(", ", me.StagePermissions.Select(Workflow.NameOf)) : "-");
        if (me.CodeHint.Length > 0) Fact("Access code", "…" + me.CodeHint);
        Fact("Company server", FileStore.Description);
        Fact("Connection", ViewModels.MainViewModel.ConnectionText);           // v0.6: the sync details live here now
        NightBox.IsChecked = Core.ShellTheme.IsDark;
        ShowAnimationLevel();
        ShowLiteAndWhatsApp();
        RememberBox.IsChecked = LoginStore.HasSaved;
        // v0.6: only the Admin and the Owners may stay signed in; others are signed out after 12 hours
        if (!LoginStore.MayStaySignedIn(me))
        {
            RememberBox.IsEnabled = false; RememberBox.IsChecked = false;
            RememberBox.Content = "Signed out automatically after 12 hours (only the Admin and Owners stay signed in)";
        }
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
        if (sender is not System.Windows.Controls.RadioButton { Tag: string v }) return;
        Core.Motion.Enabled = v == "on";
    }

    private void ShowAnimationLevel()
    {
        AnimOn.IsChecked = Core.Motion.Enabled; AnimOff.IsChecked = !Core.Motion.Enabled;
        AnimStyleText.Text = Core.Motion.Lite
            ? "Style: Simple (Lite mode)"
            : "Style: " + Core.Motion.StyleName(Core.Motion.Style) + " (the Admin picks it for everyone)";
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
