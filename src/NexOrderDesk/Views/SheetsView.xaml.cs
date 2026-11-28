using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>Order Sheets: incoming / own orders on the left, the open order tabs (or Approved Orders) on the right.</summary>
public partial class SheetsView : UserControl
{
    public SheetsView() { InitializeComponent(); }

    /// <summary>Ctrl+N: opens the "new order" type menu.</summary>
    public void OpenNewOrderMenu() => AddToggle.IsChecked = true;

    private void OnNewType(object sender, RoutedEventArgs e) => AddToggle.IsChecked = false;

    private void OnManageTypes(object sender, RoutedEventArgs e)
    {
        AddToggle.IsChecked = false;
        // open after the pop-up has closed
        Dispatcher.BeginInvoke(new Action(() => (DataContext as MainViewModel)?.ManageTypesCommand.Execute(null)),
                               System.Windows.Threading.DispatcherPriority.Background);
    }
}
