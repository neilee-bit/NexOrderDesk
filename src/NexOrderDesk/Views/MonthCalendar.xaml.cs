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

    /// <summary>1.0.3 Home: the week strip first (the whole month on demand), with a small date header.</summary>
    public static readonly DependencyProperty WeekModeProperty = DependencyProperty.Register(nameof(WeekMode), typeof(bool), typeof(MonthCalendar),
        new PropertyMetadata(false, (d, _) => ((MonthCalendar)d).ApplyMode(false)));
    public bool WeekMode { get => (bool)GetValue(WeekModeProperty); set => SetValue(WeekModeProperty, value); }
    private bool _expanded;
    /// <summary>The whole month is shown (Home); the week strip otherwise.</summary>
    public bool IsExpanded => _expanded;
    public double CellHeight { get => (double)GetValue(CellHeightProperty); set => SetValue(CellHeightProperty, value); }

    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(20) };

    public MonthCalendar()
    {
        InitializeComponent();
        ApplyMode(false);
        _clock.Tick += (_, _) => Clock.Text = DateTime.Now.ToString("hh:mm tt");
        // 1.0 on Home the big clock card sits above the calendar, so the small clock is not shown there
        Loaded += (_, _) =>
        {
            ApplyMode(false);
            if (WeekMode && DataContext is CalendarViewModel vm && vm.Selected == null) vm.Select(vm.SelectedDate);   // 1.0.3 today first
            Clock.Visibility = Compact ? Visibility.Collapsed : Visibility.Visible; if (Compact) return; Clock.Text = DateTime.Now.ToString("hh:mm tt"); _clock.Start();
        };
        Unloaded += (_, _) => _clock.Stop();
    }

    private void OnDayDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not CalendarViewModel vm || (sender as FrameworkElement)?.DataContext is not DayCell d) return;
        if (WeekMode) { if (e.ClickCount >= 2) vm.OpenDayCommand.Execute(d); else vm.SelectDayCommand.Execute(d); return; }   // 1.0.3 click chooses, double-click opens
        if (Compact || e.ClickCount >= 2) vm.OpenDayCommand.Execute(d);
        else vm.SelectDayCommand.Execute(d);
    }

    // ---------------------------------------------------------------- 1.0.3 week strip / whole month
    /// <summary>Shows the week strip or the month (Home), or the classic month header elsewhere; animated when switched by hand.</summary>
    private void ApplyMode(bool animate)
    {
        if (WeekHeader == null) return;
        bool week = WeekMode;
        WeekHeader.Visibility = week ? Visibility.Visible : Visibility.Collapsed;
        MonthHeader.Visibility = week ? Visibility.Collapsed : Visibility.Visible;
        WeekStrip.Visibility = week && !_expanded ? Visibility.Visible : Visibility.Collapsed;
        var month = !week || _expanded ? Visibility.Visible : Visibility.Collapsed;
        WeekHead.Visibility = month; DaysGrid.Visibility = month; LegendRow.Visibility = month;
        ExpandButton.Content = _expanded ? "\uE70E" : "\uE70D";
        ExpandButton.ToolTip = _expanded ? "Back to the week" : "Show the whole month";
        System.Windows.Automation.AutomationProperties.SetName(ExpandButton, (string)ExpandButton.ToolTip);
        PrevButton.ToolTip = _expanded ? "Previous month" : "Previous week";
        NextButton.ToolTip = _expanded ? "Next month" : "Next week";
        if (animate && Motion.Enabled) FadeIn(_expanded ? DaysGrid : WeekStrip);
    }

    /// <summary>Opacity and a small slide only (200 ms, ease-out): calm and cheap.</summary>
    private static void FadeIn(FrameworkElement e)
    {
        var dur = TimeSpan.FromMilliseconds(200);
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        var t = new System.Windows.Media.TranslateTransform(0, -6);
        e.RenderTransform = t;
        e.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, dur) { EasingFunction = ease });
        t.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(-6, 0, dur) { EasingFunction = ease });
    }

    internal void SetExpanded(bool on)
    {
        if (_expanded == on) return;
        _expanded = on;
        if (on && DataContext is CalendarViewModel vm) vm.Month = vm.SelectedDate;          // the month of the chosen day
        ApplyMode(true);
    }

    private void OnExpand(object sender, RoutedEventArgs e) => SetExpanded(!_expanded);

    private void OnPrev(object sender, RoutedEventArgs e)
    {
        if (DataContext is not CalendarViewModel vm) return;
        (_expanded ? vm.PrevCommand : vm.PrevWeekCommand).Execute(null);
    }

    private void OnNext(object sender, RoutedEventArgs e)
    {
        if (DataContext is not CalendarViewModel vm) return;
        (_expanded ? vm.NextCommand : vm.NextWeekCommand).Execute(null);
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
        while (p != null && p is not HomeView) p = CopyGuard.Parent(p);
        var host = (p as HomeView)?.CalendarHost ?? Window.GetWindow(this)?.Content as Grid;
        if (host != null) CalendarPage.Show(host, DataContext as CalendarViewModel);
    }
}
