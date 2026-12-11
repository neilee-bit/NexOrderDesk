using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>v0.4 Payment Management (DataContext: MainViewModel.Payments).</summary>
public partial class PaymentsView : UserControl
{
    public PaymentsView() { InitializeComponent(); }

    /// <summary>v0.6.11 View ▾: card sizes or a list, plus a compact view (no pictures, tighter spacing).</summary>
    private void OnViewMenu(object sender, RoutedEventArgs e)
    {
        if (DataContext is not PaymentsViewModel vm || sender is not FrameworkElement fe) return;
        OptionsMenu.Show(fe, PaymentsViewModel.ViewChoices, vm.ViewMode, k => vm.ViewMode = k,
            new (string, bool, Action<bool>)[] { ("Compact view (no pictures)", vm.Compact, on => vm.Compact = on) });
    }

    /// <summary>v0.6.14 the cards share the full width (no empty strip on the right).</summary>
    private void OnCardAreaSize(object sender, SizeChangedEventArgs e)
    {
        if (DataContext is PaymentsViewModel vm) vm.AreaWidth = Math.Max(0, CardScroll.ActualWidth - 24 - 14);
    }

    private void OnSortMenu(object sender, RoutedEventArgs e)
    {
        if (DataContext is not PaymentsViewModel vm || sender is not FrameworkElement fe) return;
        OptionsMenu.Show(fe, PaymentsViewModel.SortChoices, vm.SortKey, k => vm.SortKey = k);
    }
}
