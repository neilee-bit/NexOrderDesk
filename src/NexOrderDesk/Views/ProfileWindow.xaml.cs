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
        var me = AppSession.User!;
        NameText.Text = me.DisplayName;
        DeptText.Text = department + (me.IsAdmin ? " · Admin" : "") + (me.IsSectionLeader ? " · Section leader" : "");
        Initials.Text = string.Concat(me.DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
        void Fact(string k, string v)
        {
            var t = new TextBlock { FontSize = 11.5, Foreground = Brushes.Gainsboro, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            t.Inlines.Add(new System.Windows.Documents.Run(k + ":  ") { Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A)) });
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
        Fact("Access", see.Count > 0 ? string.Join(", ", see) : "-");
        Fact("Sections", me.StagePermissions.Count > 0 ? string.Join(", ", me.StagePermissions.Select(Workflow.NameOf)) : "-");
        if (me.CodeHint.Length > 0) Fact("Access code", "…" + me.CodeHint);
        Fact("Company server", FileStore.Description);
        RememberBox.IsChecked = LoginStore.HasSaved;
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

    private void OnRemember(object sender, RoutedEventArgs e)
    {
        LoginStore.Remember(RememberBox.IsChecked == true);
        StatusText.Text = RememberBox.IsChecked == true ? "✔  You stay signed in on this PC." : "Next time PromoSys asks for your access code.";
    }

    private void OnSignOut(object sender, RoutedEventArgs e) { SignOutRequested = true; Close(); }
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
