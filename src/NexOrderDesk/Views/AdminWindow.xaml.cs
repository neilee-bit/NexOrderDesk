using System.Windows;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>Admin: create users (each gets an access code), departments, layouts and section permissions.</summary>
public partial class AdminWindow : Window
{
    private readonly AdminViewModel _vm;

    /// <param name="leaderMode">Section leader (not Admin): only the people of the own department.</param>
    public AdminWindow(bool leaderMode = false, bool viceMode = false)
    {
        _vm = new AdminViewModel(leaderMode, viceMode);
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
        while (d != null && d is not System.Windows.Controls.ListBoxItem) d = NexOrderDesk.Core.CopyGuard.Parent(d);      // 1.0.3 a Run (text) is not a Visual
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

}
