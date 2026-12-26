using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>
/// v0.6.13 month calendar = Build Brain's production workload heatmap (Home panel and the Calendar section).
/// Home (compact): a click opens the day's department breakdown. Calendar section: a click shows it beside the month,
/// a double-click opens it in its own window.
/// </summary>
public partial class MonthCalendar : UserControl
{
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(nameof(Compact), typeof(bool), typeof(MonthCalendar), new PropertyMetadata(false,
        (d, _) => ((MonthCalendar)d).CellHeight = (bool)_.NewValue ? 40 : 86));
    public static readonly DependencyProperty CellHeightProperty = DependencyProperty.Register(nameof(CellHeight), typeof(double), typeof(MonthCalendar), new PropertyMetadata(86.0));
    public bool Compact { get => (bool)GetValue(CompactProperty); set => SetValue(CompactProperty, value); }
    public double CellHeight { get => (double)GetValue(CellHeightProperty); set => SetValue(CellHeightProperty, value); }

    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(20) };

    public MonthCalendar()
    {
        InitializeComponent();
        _clock.Tick += (_, _) => Clock.Text = DateTime.Now.ToString("hh:mm tt");
        // 1.0 on Home the big clock card sits above the calendar, so the small clock is not shown there
        Loaded += (_, _) => { Clock.Visibility = Compact ? Visibility.Collapsed : Visibility.Visible; if (Compact) return; Clock.Text = DateTime.Now.ToString("hh:mm tt"); _clock.Start(); };
        Unloaded += (_, _) => _clock.Stop();
    }

    private void OnDayDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not CalendarViewModel vm || (sender as FrameworkElement)?.DataContext is not DayCell d) return;
        if (Compact || e.ClickCount >= 2) vm.OpenDayCommand.Execute(d);
        else vm.SelectDayCommand.Execute(d);
    }

    private void OnDeptMenu(object sender, RoutedEventArgs e)
    {
        if (DataContext is not CalendarViewModel vm || sender is not FrameworkElement fe) return;
        OptionsMenu.Show(fe, CalendarViewModel.DeptChoices, vm.DeptFilter, k => vm.DeptFilter = k);
    }

    /// <summary>1.0.2 the big calendar (Month / Year) inside the Home area; elsewhere over the window. Close or Esc returns.</summary>
    private void OnYear(object sender, RoutedEventArgs e)
    {
        DependencyObject? p = this;
        while (p != null && p is not HomeView) p = System.Windows.Media.VisualTreeHelper.GetParent(p);
        var host = (p as HomeView)?.CalendarHost ?? Window.GetWindow(this)?.Content as Grid;
        if (host != null) CalendarPage.Show(host, DataContext as CalendarViewModel);
    }
}
