using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.7.1 day / night switch as a soft radial wave: one picture of the old look lies on top, the new colours are applied
/// underneath in one go (every surface, text, icon and border together), and the picture is revealed away in a widening
/// circle that starts at the day / night button. The wave front is feathered in two layers (a wide soft band and a thin
/// brighter edge), so there is no hard line and no flash. Only a gradient mask is animated - nothing moves or resizes, and
/// the cost is one window picture per switch (cheap on older PCs).
/// Reduced motion (Windows animations off, Lite mode, or animations off in My profile): a short cross-fade instead.
/// Clicks during a switch are remembered and played after it, never on top of it.
/// </summary>
public static class ThemeRipple
{
    public const double Ms = 1150;           // v0.7.3 the wave (kept for "Wave" in My profile → Appearance)
    public const double FadeMs = 280;        // 1.0 the default: one picture of the old look fades out over the new colours
    /// <summary>
    /// 1.0 double-buffered snapshot fade (default): the old look is one picture, the new colours are applied underneath at once,
    /// and only that one picture fades - no control re-colours itself over time. Off: the wave from the button.
    /// </summary>
    public static bool SnapshotFade { get; set; } = true;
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
        // reduced motion (animations off in PromoSys or in Windows): a short cross-fade. Lite mode keeps the wave at 30 frames a second.
        bool reduced = SnapshotFade || Motion.Off || !SystemParameters.ClientAreaAnimation;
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

        // where it starts: the day / night button (the mouse when it was clicked), kept inside the window
        var p = from ?? Mouse.GetPosition(root);
        if (p.X < 0 || p.Y < 0 || p.X > w || p.Y > h) p = new Point(w - 140, 36);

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
        var guard = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Ms + 600) };
        guard.Tick += (_, _) => { guard.Stop(); Done(); };
        guard.Start();

        if (reduced)
        {
            // the simpler transition: the old look fades out over the new one
            root.Children.Add(layer);
            ShellTheme.Apply(dark);
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(Motion.Off ? 1 : FadeMs)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            if (fps != null) Timeline.SetDesiredFrameRate(fade, fps);
            fade.Completed += (_, _) => Done();
            old.BeginAnimation(UIElement.OpacityProperty, fade);
            return;
        }

        // 2) the mask: see-through inside a circle that grows from the button; the edge is feathered in two layers
        double reach = Math.Sqrt(Math.Pow(Math.Max(p.X, w - p.X), 2) + Math.Pow(Math.Max(p.Y, h - p.Y), 2));
        var mask = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, Center = p, GradientOrigin = p, RadiusX = reach * 1.25, RadiusY = reach * 1.25 };
        // offsets are fractions of the radius; the band (inner → outer) travels from 0 to past the farthest corner
        var inner = new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.0);
        var edge = new GradientStop(Color.FromArgb(110, 0, 0, 0), 0.0);
        var outer = new GradientStop(Color.FromArgb(255, 0, 0, 0), 0.0);
        mask.GradientStops.Add(inner); mask.GradientStops.Add(edge); mask.GradientStops.Add(outer);
        old.OpacityMask = mask;
        root.Children.Add(layer);

        // 3) the new colours underneath, all at once
        ShellTheme.Apply(dark);

        // 4) the wave
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };     // v0.7.3 a gentle S-curve: slow start, glide, slow finish
        var dur = TimeSpan.FromMilliseconds(Ms);
        const double band = 0.24, end = 1.0;               // v0.7.3 a wider, softer band (24 % of the radius)
        DoubleAnimation Wave(double a, double b)
        {
            var x = new DoubleAnimation(a, b, dur) { EasingFunction = ease };
            if (fps != null) Timeline.SetDesiredFrameRate(x, fps);
            return x;
        }
        inner.BeginAnimation(GradientStop.OffsetProperty, Wave(0, end));
        edge.BeginAnimation(GradientStop.OffsetProperty, Wave(band * 0.35, end + band * 0.35));
        var last = Wave(band, end + band);
        last.Completed += (_, _) => Done();
        outer.BeginAnimation(GradientStop.OffsetProperty, last);
    }
}
