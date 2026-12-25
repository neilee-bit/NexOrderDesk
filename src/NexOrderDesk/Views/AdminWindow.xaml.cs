using System.Windows;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>Admin: create users (each gets an access code), departments, layouts and section permissions.</summary>
public partial class AdminWindow : Window
{
    private readonly AdminViewModel _vm;

    /// <param name="leaderMode">Section leader (not Admin): only the people of the own department.</param>
    public AdminWindow(bool leaderMode = false)
    {
        _vm = new AdminViewModel(leaderMode);
        InitializeComponent();
        NexOrderDesk.Core.WindowFrame.Attach(this);
        DataContext = _vm;
        _vm.ShowCode = (name, code) => PromptWindow.ShowCode(this, name, code);
        // v0.6.14 Build Brain production configuration (the database saves it for the Admin only)
        // 1.0 Activity: people, errors, feature switches, change log
        _vm.ActivityOpened = () =>
        {
            if (ActivityPane.DataContext is not AdminActivityViewModel act)
            {
                ActivityPane.DataContext = act = new AdminActivityViewModel { ShowCode = (name, code) => PromptWindow.ShowCode(this, name, code) };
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

}
