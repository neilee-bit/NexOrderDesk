using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>v0.7.3 Report a problem / request a feature (the bug icon in the side bar).</summary>
public partial class FeedbackWindow : Window
{
    public FeedbackWindow(FeedbackViewModel vm)
    {
        InitializeComponent();
        NexOrderDesk.Core.WindowFrame.Attach(this);
        DataContext = vm;
        Loaded += async (_, _) => await vm.LoadAsync();
    }

    /// <summary>Opens the window; the picture is taken of the main window before the window opens.</summary>
    public static void Open(Window? owner, string section)
    {
        byte[]? shot = owner != null ? Snapshot(owner) : null;
        var w = new FeedbackWindow(new FeedbackViewModel(section, shot != null ? () => shot : null));
        if (owner != null && owner.IsVisible) w.Owner = owner;
        w.Show();
    }

    /// <summary>A PNG of the window's content at screen size (at most 1600 px wide).</summary>
    internal static byte[]? Snapshot(Window w)
    {
        try
        {
            if (w.Content is not FrameworkElement root || root.ActualWidth < 10) return null;
            double k = Math.Min(1.0, 1600 / root.ActualWidth);
            var bmp = new RenderTargetBitmap((int)(root.ActualWidth * k), (int)(root.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream(); enc.Save(ms);
            return ms.ToArray();
        }
        catch (Exception) { return null; }
    }
}
