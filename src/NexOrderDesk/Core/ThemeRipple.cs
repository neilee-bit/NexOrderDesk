using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.6.3 day / night switch with a calm water ripple: a picture of the old look lies on top, the new colours are applied
/// underneath and the picture dissolves in a soft, widening circle from the point you clicked, with a few faint rings
/// spreading out like waves. Only opacity, a gradient mask and scale are animated (cheap for the graphics card);
/// one picture of the window is taken per switch. Animations off (My profile) = the old instant switch.
/// </summary>
public static class ThemeRipple
{
    private const double Ms = 1150;      // slow and relaxing, but not in the way

    /// <summary>Switches to day or night: with the ripple in <paramref name="window"/> when possible, else instantly.</summary>
    public static void Switch(bool dark, Window? window)
    {
        if (dark == ShellTheme.IsDark) return;
        if (window?.Content is not Grid root || Motion.Off || !window.IsVisible || window.WindowState == WindowState.Minimized
            || root.ActualWidth < 50 || root.ActualHeight < 50)
        {
            ShellTheme.Apply(dark);
            return;
        }

        // 1) the old look, as a picture (device pixels, so it stays sharp)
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

        // where it starts: the mouse (the day / night button), kept inside the window
        var p = Mouse.GetPosition(root);
        if (p.X < 0 || p.Y < 0 || p.X > w || p.Y > h) p = new Point(w - 140, 40);
        double reach = Math.Sqrt(Math.Pow(Math.Max(p.X, w - p.X), 2) + Math.Pow(Math.Max(p.Y, h - p.Y), 2)) + 120;

        // 2) the picture on top; its mask is see-through inside a soft circle that grows
        var mask = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            Center = p, GradientOrigin = p, RadiusX = 1, RadiusY = 1,
        };
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.0));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.55));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(150, 0, 0, 0), 0.78));    // a soft wave front, no hard edge
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 1.0));
        var old = new Image
        {
            Source = shot, Width = w, Height = h, Stretch = Stretch.Fill, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, OpacityMask = mask,
        };
        RenderOptions.SetBitmapScalingMode(old, BitmapScalingMode.LowQuality);

        // a few faint rings in the colour of the new look, spreading out like water
        var rings = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        var ringColour = dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(60, 30, 40, 55);

        var layer = new Grid { IsHitTestVisible = false };
        layer.Children.Add(old);
        layer.Children.Add(rings);
        Grid.SetRowSpan(layer, Math.Max(1, root.RowDefinitions.Count));
        Grid.SetColumnSpan(layer, Math.Max(1, root.ColumnDefinitions.Count));
        Panel.SetZIndex(layer, 1000);
        root.Children.Add(layer);

        // 3) the new colours underneath
        ShellTheme.Apply(dark);

        // 4) the ripple
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        var grow = new DoubleAnimation(1, reach / 0.55, TimeSpan.FromMilliseconds(Ms)) { EasingFunction = ease };
        mask.BeginAnimation(RadialGradientBrush.RadiusXProperty, grow);
        mask.BeginAnimation(RadialGradientBrush.RadiusYProperty, grow.Clone());
        // the last part of the old look fades away gently instead of being cut
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(Ms * 0.45)) { BeginTime = TimeSpan.FromMilliseconds(Ms * 0.6), EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            root.Children.Remove(layer);
            old.Source = null;          // let the picture go
        };
        old.BeginAnimation(UIElement.OpacityProperty, fade);

        for (int i = 0; i < 3; i++)
        {
            // a thin circle that widens (only its geometry changes: no layout work)
            var circle = new EllipseGeometry(p, 1, 1);
            var ring = new Path { Data = circle, Stroke = new SolidColorBrush(ringColour), StrokeThickness = 1.6 - i * 0.3, Opacity = 0 };
            rings.Children.Add(ring);
            var begin = TimeSpan.FromMilliseconds(i * 170);
            var d = TimeSpan.FromMilliseconds(Ms * 0.95);
            var r = new DoubleAnimation(1, reach * (0.62 + i * 0.08), d) { BeginTime = begin, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            circle.BeginAnimation(EllipseGeometry.RadiusXProperty, r);
            circle.BeginAnimation(EllipseGeometry.RadiusYProperty, r.Clone());
            var op = new DoubleAnimationUsingKeyFrames { BeginTime = begin };
            op.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            op.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180)), ease));
            op.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(d), ease));
            ring.BeginAnimation(UIElement.OpacityProperty, op);
        }
    }
}
