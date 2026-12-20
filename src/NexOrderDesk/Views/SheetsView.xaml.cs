using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using NexOrderDesk.Models;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>Order Sheets: incoming / own orders on the left, the open order tabs (or Approved Orders) on the right.</summary>
public partial class SheetsView : UserControl
{
    public SheetsView() { InitializeComponent(); }

    /// <summary>Ctrl+N: opens the "new order" type menu.</summary>
    public void OpenNewOrderMenu() => AddToggle.IsChecked = true;

    private void OnNewType(object sender, RoutedEventArgs e) => AddToggle.IsChecked = false;

    // ---------------------------------------------------------------- v0.7.4 many order types: two columns, a search box, a scroll
    private ListCollectionView? _types;
    /// <summary>From this many types the menu gets two columns and the search box.</summary>
    internal const int ManyTypes = 8;

    private void OnNewOrderOpened(object? sender, EventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (_types == null || _types.SourceCollection != vm.OrderTypes) { _types = new ListCollectionView(vm.OrderTypes); TypeList.ItemsSource = _types; }
        bool many = vm.OrderTypes.Count > ManyTypes;
        TypeList.Tag = many ? 2 : 1;
        TypeSearch.Text = "";
        TypeSearch.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
        TypeScroll.ScrollToTop();
        if (many) Dispatcher.BeginInvoke(new Action(() => TypeSearch.Focus()), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OnTypeSearch(object sender, TextChangedEventArgs e)
    {
        if (_types == null) return;
        var q = TypeSearch.Text.Trim();
        _types.Filter = q.Length == 0 ? null : o => o is OrderTypeDef t && t.Name.Contains(q, StringComparison.OrdinalIgnoreCase);
        NoTypeText.Visibility = _types.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Enter opens the first type that matches; Esc closes the menu.</summary>
    private void OnTypeSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { AddToggle.IsChecked = false; e.Handled = true; return; }
        if (e.Key != Key.Enter || _types == null || _types.Count == 0 || DataContext is not MainViewModel vm) return;
        e.Handled = true;
        var first = _types.GetItemAt(0);
        AddToggle.IsChecked = false;
        if (vm.NewOrderCommand.CanExecute(first)) vm.NewOrderCommand.Execute(first);
    }

    // ---------------------------------------------------------------- v0.7.4 open order tabs scroll sideways; the + stays in view
    private void OnTabStripSize(object sender, SizeChangedEventArgs e) => TabScroll.MaxWidth = Math.Max(60, e.NewSize.Width - 34);

    private void OnTabWheel(object sender, MouseWheelEventArgs e)
    {
        if (TabScroll.ScrollableWidth <= 0) return;
        TabScroll.ScrollToHorizontalOffset(TabScroll.HorizontalOffset - e.Delta / 2.0);
        e.Handled = true;
    }

    private void OnTabPicked(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox list || list.SelectedItem == null) return;
        Dispatcher.BeginInvoke(new Action(() => (list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as FrameworkElement)?.BringIntoView()),
                               System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>For the self-test: how the menu looks with these many types.</summary>
    internal (int columns, bool search) NewOrderMenuShape() => (TypeList.Tag is int c ? c : 1, TypeSearch.Visibility == Visibility.Visible);

    private void OnManageTypes(object sender, RoutedEventArgs e)
    {
        AddToggle.IsChecked = false;
        // open after the pop-up has closed
        Dispatcher.BeginInvoke(new Action(() => (DataContext as MainViewModel)?.ManageTypesCommand.Execute(null)),
                               System.Windows.Threading.DispatcherPriority.Background);
    }
}
