using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>v0.3 Finance Checking section.</summary>
public partial class FinanceView : UserControl
{
    public FinanceView() { InitializeComponent(); }

    /// <summary>v0.6.11 the "Sort ▾" menu of the list.</summary>
    private void OnFinanceSort(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || sender is not FrameworkElement fe) return;
        var icons = new Dictionary<string, string> { ["sent"] = "", ["sent_old"] = "", ["modified"] = "", ["number"] = "", ["delivery"] = "" };
        OptionsMenu.Show(fe, MainViewModel.FinanceSorts.Select(s => new MenuChoice(s.Key, s.Name, icons.GetValueOrDefault(s.Key, ""))), vm.FinanceSort,
            k => vm.FinanceSort = k,
            new (string, bool, Action<bool>)[] { ("Compact view", vm.FinanceCompact, on => vm.FinanceCompact = on) });
    }
}
