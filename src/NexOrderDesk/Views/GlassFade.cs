using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using NexOrderDesk.Core;
namespace NexOrderDesk.Views;

/// <summary>
/// 1.0.5 a smooth change between glass looks: each open window keeps a picture of how it looked for a moment and fades it out
/// over the new look (about a fifth of a second). Skipped with "Reduce animation" or with animations off.
/// </summary>
public static class GlassFade
{
    public static void Run(Action change)
    {
        var shots = new List<(AdornerLayer Layer, Adorner Shot)>();
        if (!ShellTheme.GlassCfg.ReduceMotion && !Motion.Off && Application.Current != null)
        {
            foreach (Window w in Application.Current.Windows)
            {
                try
                {
                    if (!w.IsVisible || w.WindowState == WindowState.Minimized || w.Content is not FrameworkElement root || root.ActualWidth < 20 || root.ActualHeight < 20) continue;
                    var layer = AdornerLayer.GetAdornerLayer(root);
                    if (layer == null) continue;
                    var shot = new Shot(root, Snapshot(root));
                    layer.Add(shot);
                    shots.Add((layer, shot));
                }
                catch (Exception) { /* a window that cannot be pictured simply changes at once */ }
            }
        }
        change();
        foreach (var (layer, shot) in shots)
        {
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            fade.Completed += (_, _) => layer.Remove(shot);
            shot.BeginAnimation(UIElement.OpacityProperty, fade);
        }
    }

    private static BitmapSource Snapshot(FrameworkElement root)
    {
        var dpi = VisualTreeHelper.GetDpi(root);
        int w = (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY);
        var rtb = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        rtb.Render(root);
        rtb.Freeze();
        return rtb;
    }

    private sealed class Shot : Adorner
    {
        private readonly BitmapSource _image;
        public Shot(UIElement on, BitmapSource image) : base(on) { _image = image; IsHitTestVisible = false; }
        protected override void OnRender(DrawingContext dc)
        {
            if (AdornedElement is FrameworkElement f) dc.DrawImage(_image, new Rect(0, 0, f.ActualWidth, f.ActualHeight));
        }
    }
}
