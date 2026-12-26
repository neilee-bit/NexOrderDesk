using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
namespace NexOrderDesk.Core;

/// <summary>
/// Day / night switch as a double-buffered snapshot fade (1.0.1 the only way, for everyone): one picture of the old look lies
/// on top, the new colours are applied underneath in one go, and only that one picture fades out (250 ms) - no control
/// re-colours itself over time, so it is smooth on older PCs too. Animations off: an instant swap.
/// Clicks during a switch are remembered and played after it, never on top of it.
/// </summary>
public static class ThemeRipple
{
    public const double FadeMs = 250;        // the picture of the old look fades out over the new colours
    private static bool _busy;
    private static bool? _then;
    /// <summary>For the self-test: switches waiting while one is playing.</summary>
    internal static bool IsBusy => _busy;

    /// <summary>Switches to day or night: with the wave in <paramref name="window"/> when possible, else instantly.</summary>
    public static void Switch(bool dark, Window? window, Point? from = null)
    {
        if (_busy) { _then = dark; return; }          // a fast second click: played after this one
        if (dark == ShellTheme.IsDark) return;
        if (window?.Content is not Grid root || !window.IsVisible || window.WindowState == WindowState.Minimized
            || root.ActualWidth < 50 || root.ActualHeight < 50)
        {
            ShellTheme.Apply(dark);
            return;
        }
        if (Motion.Off) { ShellTheme.Apply(dark); return; }       // animations off: an instant swap
        int? fps = LiteMode.On ? 30 : null;

        // 1) the old look, as a picture (device pixels, so text stays sharp)
        var dpi = VisualTreeHelper.GetDpi(root);
        double w = root.ActualWidth, h = root.ActualHeight;
        RenderTargetBitmap shot;
        try
        {
            shot = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(w * dpi.DpiScaleX)), Math.Max(1, (int)Math.Ceiling(h * dpi.DpiScaleY)),
                                          dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            shot.Render(root);
            shot.Freeze();
        }
        catch { ShellTheme.Apply(dark); return; }

        var old = new Image
        {
            Source = shot, Width = w, Height = h, Stretch = Stretch.Fill, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        RenderOptions.SetBitmapScalingMode(old, BitmapScalingMode.LowQuality);
        var layer = new Grid { IsHitTestVisible = false };
        layer.Children.Add(old);
        Grid.SetRowSpan(layer, Math.Max(1, root.RowDefinitions.Count));
        Grid.SetColumnSpan(layer, Math.Max(1, root.ColumnDefinitions.Count));
        Panel.SetZIndex(layer, 1000);

        _busy = true;
        bool finished = false;
        void Done()
        {
            if (finished) return;
            finished = true;
            root.Children.Remove(layer);
            old.Source = null;                 // the picture is let go at once
            _busy = false;
            if (_then is bool next) { _then = null; if (next != ShellTheme.IsDark) Switch(next, window); }
        }

        // a safety net: whatever happens to the animation (window closed, minimised), the switch never stays locked
        var guard = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(FadeMs + 600) };
        guard.Tick += (_, _) => { guard.Stop(); Done(); };
        guard.Start();

        // the old look fades out over the new one
        root.Children.Add(layer);
        ShellTheme.Apply(dark);
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(FadeMs)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        if (fps != null) Timeline.SetDesiredFrameRate(fade, fps);
        fade.Completed += (_, _) => Done();
        old.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}
