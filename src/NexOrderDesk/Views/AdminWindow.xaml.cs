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
        DataContext = _vm;
        _vm.ShowCode = (name, code) => PromptWindow.ShowCode(this, name, code);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await _vm.LoadAsync();
    private void OnClose(object sender, RoutedEventArgs e) => Close();
    private void OnOpenAgent(object sender, RoutedEventArgs e) => AgentWindow.Open(this);
}
