using System.Windows.Controls;
namespace NexOrderDesk.Views;

/// <summary>v0.5 Home dashboard (bound to the MainViewModel).</summary>
public partial class HomeView : UserControl
{
    public HomeView() { InitializeComponent(); }

    /// <summary>1.0.2 the calendar opens in the Home area (over the dashboard, under the side menu and top bar).</summary>
    internal Grid CalendarHost => HomeRoot;

    /// <summary>v0.6.5: 4 shortcuts in a row when there is room, else 2 x 2; the calendar side narrower on small screens.</summary>
    private void OnLayoutSize(object sender, System.Windows.SizeChangedEventArgs e)
    {
        double w = e.NewSize.Width;
        SideCol.Width = new System.Windows.GridLength(w < 980 ? 300 : 360);
        GapCol.Width = new System.Windows.GridLength(w < 980 ? 18 : 26);
        double left = w - SideCol.Width.Value - GapCol.Width.Value;
        int cols = left < 640 ? 2 : 4;
        if (ShortcutsGrid.Columns == cols) return;
        ShortcutsGrid.Columns = cols;
        foreach (var c in ShortcutsGrid.Children.OfType<System.Windows.FrameworkElement>())
            c.Margin = new System.Windows.Thickness(0, 0, 14, cols == 2 ? 14 : 0);
    }
}
