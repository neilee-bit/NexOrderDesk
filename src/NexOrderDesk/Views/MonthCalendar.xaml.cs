using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>v0.6 month calendar (Home panel and the Calendar section). Click selects a day, double-click opens its orders.</summary>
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
        Loaded += (_, _) => { Clock.Text = DateTime.Now.ToString("hh:mm tt"); _clock.Start(); };
        Unloaded += (_, _) => _clock.Stop();
    }

    private void OnDayDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not CalendarViewModel vm || (sender as FrameworkElement)?.DataContext is not DayCell d) return;
        if (e.ClickCount >= 2) vm.OpenDayCommand.Execute(d);
        else vm.SelectDayCommand.Execute(d);
    }
}
