using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>Order Progress dashboard (DataContext of the inner grid: MainViewModel.Progress).</summary>
public partial class ProgressView : UserControl
{
    public ProgressView() { InitializeComponent(); }

    private ProgressViewModel? Vm => (DataContext as MainViewModel)?.Progress;

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Vm?.SearchCommand.Execute(null); e.Handled = true; }
        else if (e.Key == Key.Escape && Vm != null) { Vm.SearchText = ""; e.Handled = true; }
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel m) await m.RefreshAsync();
    }

    private void OnShowAll(object sender, RoutedEventArgs e) { if (Vm != null) Vm.CompletedView = false; }
    private void OnShowCompleted(object sender, RoutedEventArgs e) { if (Vm != null) Vm.CompletedView = true; }
}
