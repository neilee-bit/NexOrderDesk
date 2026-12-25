using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
namespace NexOrderDesk.Core;

/// <summary>
/// 1.0 every button (and toggle, radio, check box) gives a small press: it sinks a little while pressed and springs back,
/// both under 150 ms. One class handler for the whole app, so no button style is touched. Big buttons (cards) sink only a few
/// pixels; a button that already has its own transform is left alone. Off with reduced motion.
/// </summary>
public static class PressFeedback
{
    private static bool _on;
    public const int DownMs = 70, UpMs = 120;

    public static void Enable()
    {
        if (_on) return;
        _on = true;
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((s, _) => Press(s as FrameworkElement, true)), true);
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((s, _) => Press(s as FrameworkElement, false)), true);
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.MouseLeaveEvent, new MouseEventHandler((s, _) => Press(s as FrameworkElement, false)), true);
    }

    /// <summary>How far an element of this size sinks: 4 % for a button, a few pixels for a large card.</summary>
    public static double ScaleFor(double w, double h)
    {
        double size = Math.Max(1, Math.Max(w, h));
        return 1 - Math.Min(0.04, 5.0 / size);
    }

    internal static void Press(FrameworkElement? e, bool down)
    {
        if (e == null || Motion.Off || !e.IsEnabled) return;
        if (!down && e.RenderTransform is not ScaleTransform) return;
        ScaleTransform st;
        if (e.RenderTransform is ScaleTransform s && !s.IsFrozen) st = s;
        else if (e.RenderTransform == null || e.RenderTransform == Transform.Identity || (e.RenderTransform is MatrixTransform m && m.Matrix.IsIdentity))
        {
            st = new ScaleTransform(1, 1);
            e.RenderTransformOrigin = new Point(0.5, 0.5);
            e.RenderTransform = st;
        }
        else return;                                  // the element animates its own transform
        double to = down ? ScaleFor(e.ActualWidth, e.ActualHeight) : 1;
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(down ? DownMs : UpMs))
        { EasingFunction = new CubicEase { EasingMode = down ? EasingMode.EaseOut : EasingMode.EaseOut } };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }
}
