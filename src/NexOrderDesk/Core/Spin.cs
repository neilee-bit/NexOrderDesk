using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.7.3 h:Spin.On="True": a slow, endless turn (1.6 s a round) for a small "pending" icon, e.g. an order number that is not
/// given yet. Runs only while the element is on screen; still when animations are off. The element needs a RotateTransform.
/// </summary>
public static class Spin
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(Spin),
        new PropertyMetadata(false, (d, e) =>
        {
            if (d is not FrameworkElement fe) return;
            fe.Loaded -= Start; fe.Unloaded -= Stop;
            if ((bool)e.NewValue) { fe.Loaded += Start; fe.Unloaded += Stop; if (fe.IsLoaded) Start(fe, null!); }
        }));
    public static bool GetOn(DependencyObject d) => (bool)d.GetValue(OnProperty);
    public static void SetOn(DependencyObject d, bool v) => d.SetValue(OnProperty, v);

    private static void Start(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || Motion.Off) return;
        if (fe.RenderTransform is not RotateTransform r || r.IsFrozen) { r = new RotateTransform(); fe.RenderTransform = r; fe.RenderTransformOrigin = new Point(0.5, 0.5); }
        var a = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(a, 30);
        r.BeginAnimation(RotateTransform.AngleProperty, a);
    }

    private static void Stop(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { RenderTransform: RotateTransform r } && !r.IsFrozen) r.BeginAnimation(RotateTransform.AngleProperty, null);
    }
}
