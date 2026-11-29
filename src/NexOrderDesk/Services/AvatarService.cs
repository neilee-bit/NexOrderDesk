using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace NexOrderDesk.Services;

/// <summary>
/// Profile pictures: the chosen picture is cut to a square, made 160 x 160 px and saved as a small JPEG (about 8 KB) in the
/// user's profile - no file storage is used, so the free online plan is not affected.
/// </summary>
public static class AvatarService
{
    private static readonly Dictionary<string, ImageSource> Cache = new();

    public static ImageSource? Image(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) return null;
        lock (Cache) if (Cache.TryGetValue(base64, out var c)) return c;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = new MemoryStream(Convert.FromBase64String(base64));
            img.EndInit();
            img.Freeze();
            lock (Cache) Cache[base64] = img;
            return img;
        }
        catch { return null; }
    }

    /// <summary>Picture file → base64 JPEG (square, 160 px). Throws for files that are not pictures.</summary>
    public static string FromFile(string path)
    {
        var src = new BitmapImage();
        src.BeginInit();
        src.CacheOption = BitmapCacheOption.OnLoad;
        src.UriSource = new Uri(path);
        src.DecodePixelWidth = 640;
        src.EndInit();
        int side = Math.Min(src.PixelWidth, src.PixelHeight);
        var crop = new CroppedBitmap(src, new Int32Rect((src.PixelWidth - side) / 2, (src.PixelHeight - side) / 2, side, side));
        const int size = 160;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, size, size));
            RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
            dc.DrawImage(crop, new Rect(0, 0, size, size));
        }
        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var enc = new JpegBitmapEncoder { QualityLevel = 82 };
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return Convert.ToBase64String(ms.ToArray());
    }
}
