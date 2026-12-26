using System.Windows;
using NexOrderDesk.Core;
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

    private void OnCardsSize(object sender, SizeChangedEventArgs e) => FitCards();

    /// <summary>1.0.1 near the end of the cards: the next page of orders is drawn.</summary>
    private void OnCardsScroll(object sender, ScrollChangedEventArgs e)
    {
        if (sender is ScrollViewer sv && sv.ExtentHeight > 0 && sv.VerticalOffset + sv.ViewportHeight > sv.ExtentHeight - 500) Pvm?.ShowMoreCards();
    }
    private void OnMoreCards(object sender, RoutedEventArgs e) => Pvm?.ShowMoreCards();

    // ---- v0.6.11 View ▾ (card sizes, tiles, list, compact) and Sort ▾
    public static readonly DependencyProperty TileWidthProperty = DependencyProperty.Register(nameof(TileWidth), typeof(double), typeof(ProgressView), new PropertyMetadata(340.0));
    public double TileWidth { get => (double)GetValue(TileWidthProperty); set => SetValue(TileWidthProperty, value); }
    public static readonly DependencyProperty CardMarginProperty = DependencyProperty.Register(nameof(CardMargin), typeof(Thickness), typeof(ProgressView), new PropertyMetadata(new Thickness(6)));
    public Thickness CardMargin { get => (Thickness)GetValue(CardMarginProperty); set => SetValue(CardMarginProperty, value); }
    private ProgressViewModel? _watched;

    private ProgressViewModel? Pvm => (DataContext as MainViewModel)?.Progress ?? DataContext?.GetType().GetProperty("Progress")?.GetValue(DataContext) as ProgressViewModel;

    private void FitCards()
    {
        var vm = Pvm;
        if (vm != null && !ReferenceEquals(vm, _watched))
        {
            if (_watched != null) _watched.PropertyChanged -= OnVmChanged;
            _watched = vm; vm.PropertyChanged += OnVmChanged;
        }
        double min = vm?.CardMin ?? CardMin, gap = vm?.Compact == true ? 6 : CardGap;
        CardMargin = new Thickness(gap / 2);
        double avail = CardScroll.ActualWidth - SystemParameters.VerticalScrollBarWidth - 2;
        if (avail > 0)
        {
            if (avail <= min) CardWidth = Math.Max(180, avail - gap);
            else { int cols = Math.Max(1, (int)(avail / (min + gap))); CardWidth = Math.Floor(avail / cols) - gap; }
        }
        double tAvail = TileScroll.ActualWidth - SystemParameters.VerticalScrollBarWidth - 2;
        if (tAvail > 0)
        {
            const double tMin = 330;
            if (tAvail <= tMin) TileWidth = Math.Max(240, tAvail - gap);
            else { int cols = Math.Max(1, (int)(tAvail / (tMin + gap))); TileWidth = Math.Floor(tAvail / cols) - gap; }
        }
    }

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProgressViewModel.ViewMode) or nameof(ProgressViewModel.Compact)) Dispatcher.BeginInvoke(FitCards, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnTilesSize(object sender, SizeChangedEventArgs e) => FitCards();

    private void OnViewMenu(object sender, RoutedEventArgs e)
    {
        if (Pvm is not { } vm || sender is not FrameworkElement fe) return;
        OptionsMenu.Show(fe, ProgressViewModel.ViewChoices, vm.ViewMode, k => vm.ViewMode = k,
            new (string, bool, Action<bool>)[] { ("Compact view", vm.Compact, on => vm.Compact = on) });
    }

    private void OnSortMenu(object sender, RoutedEventArgs e)
    {
        if (Pvm is not { } vm || sender is not FrameworkElement fe) return;
        OptionsMenu.Show(fe, ProgressViewModel.SortChoices, vm.SortKey, k => vm.SortKey = k);
    }

    private ProgressViewModel? Vm => (DataContext as MainViewModel)?.Progress;

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Vm?.SearchCommand.Execute(null); e.Handled = true; }
        else if (e.Key == Key.Escape && Vm != null) { Vm.SearchText = ""; e.Handled = true; }
    }

    /// <summary>1.0 the daily production schedule (print / PDF).</summary>
    private void OnDailySchedule(object sender, RoutedEventArgs e) =>
        DailyScheduleWindow.Open(Window.GetWindow(this), () => { if (DataContext is MainViewModel m) _ = m.RefreshAsync(); });     // 1.0.1 completed → Order progress updates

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
