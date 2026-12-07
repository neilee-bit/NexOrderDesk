using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>Order Progress dashboard (DataContext of the inner grid: MainViewModel.Progress).</summary>
public partial class ProgressView : UserControl
{
    public ProgressView() { InitializeComponent(); }

    // ---- v0.6.9 the cards fill the width: as many columns as fit (at least 250 px each), no empty strip on the right
    public static readonly DependencyProperty CardWidthProperty = DependencyProperty.Register(nameof(CardWidth), typeof(double), typeof(ProgressView), new PropertyMetadata(268.0));
    public double CardWidth { get => (double)GetValue(CardWidthProperty); set => SetValue(CardWidthProperty, value); }
    private const double CardMin = 250, CardGap = 12;

    private void OnCardsSize(object sender, SizeChangedEventArgs e)
    {
        double avail = e.NewSize.Width - SystemParameters.VerticalScrollBarWidth - 2;
        if (avail <= CardMin) { CardWidth = Math.Max(200, avail - CardGap); return; }
        int cols = Math.Max(1, (int)(avail / (CardMin + CardGap)));
        CardWidth = Math.Floor(avail / cols) - CardGap;
    }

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

    /// <summary>v0.6.9 the designer chip: choose or add the designer of the order.</summary>
    private async void OnDesigner(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement fe && fe.DataContext is ProgressItem i && Core.DesignerMenu.CanSet) await Core.DesignerMenu.ShowAsync(fe, i.Row);
    }

    private void OnShowAll(object sender, RoutedEventArgs e) { if (Vm != null) Vm.CompletedView = false; }
    private void OnShowCompleted(object sender, RoutedEventArgs e) { if (Vm != null) Vm.CompletedView = true; }
}
