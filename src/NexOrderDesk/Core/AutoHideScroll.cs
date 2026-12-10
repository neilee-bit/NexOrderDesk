using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using System.Windows.Threading;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.6.11 scroll bars that show only while scrolling: a bar fades in (100 ms) when its value changes or the pointer is on
/// it, and fades out (250 ms) about a second after scrolling stops. It keeps its place, so nothing moves when it appears.
/// With animations switched off it simply shows / hides.
/// </summary>
public static class AutoHideScroll
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(AutoHideScroll), new PropertyMetadata(false, OnEnabled));
    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool v) => d.SetValue(EnabledProperty, v);

    private static readonly DependencyProperty TimerProperty = DependencyProperty.RegisterAttached("Timer", typeof(DispatcherTimer), typeof(AutoHideScroll));

    /// <summary>How long the bar stays after the last scroll (also used by the self-test).</summary>
    public static readonly TimeSpan Linger = TimeSpan.FromMilliseconds(900);

    private static void OnEnabled(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollBar bar) return;
        if ((bool)e.NewValue)
        {
            bar.Opacity = 0;
            bar.ValueChanged += OnValueChanged;
            bar.MouseEnter += OnEnter;
            bar.MouseLeave += OnLeave;
        }
        else
        {
            bar.ValueChanged -= OnValueChanged;
            bar.MouseEnter -= OnEnter;
            bar.MouseLeave -= OnLeave;
            bar.BeginAnimation(UIElement.OpacityProperty, null);
            bar.Opacity = 1;
        }
    }

    private static void OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (sender is ScrollBar b) { Show(b); HideLater(b); } }
    private static void OnEnter(object sender, System.Windows.Input.MouseEventArgs e) { if (sender is ScrollBar b) { Show(b); Timer(b).Stop(); } }
    private static void OnLeave(object sender, System.Windows.Input.MouseEventArgs e) { if (sender is ScrollBar b) HideLater(b); }

    /// <summary>Shows the bar now (also used by the self-test).</summary>
    public static void Show(ScrollBar b) => Fade(b, 1, 100);

    private static void HideLater(ScrollBar b)
    {
        var t = Timer(b);
        t.Stop(); t.Start();
    }

    private static DispatcherTimer Timer(ScrollBar b)
    {
        if (b.GetValue(TimerProperty) is DispatcherTimer t) return t;
        t = new DispatcherTimer(DispatcherPriority.Background, b.Dispatcher) { Interval = Linger };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (b.IsMouseOver || b.IsMouseCaptureWithin) return;          // still on it / dragging: stay
            Fade(b, 0, 250);
        };
        b.SetValue(TimerProperty, t);
        return t;
    }

    private static void Fade(ScrollBar b, double to, int ms)
    {
        if (Math.Abs(b.Opacity - to) < 0.01 && b.HasAnimatedProperties == false) return;
        if (Motion.Off) { b.BeginAnimation(UIElement.OpacityProperty, null); b.Opacity = to; return; }
        b.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.HoldEnd,
        });
    }
}
