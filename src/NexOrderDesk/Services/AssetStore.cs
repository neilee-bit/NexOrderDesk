using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.Services;

/// <summary>
/// Pictures on order sheets, shared online: every picture is saved once in the "sheet-assets" bucket under the SHA-256 of
/// its bytes, and the sheet JSON only stores that hash. A local cache (%LocalAppData%\PromoSys\cache\assets) avoids
/// downloading or uploading the same picture twice.
/// </summary>
public static class AssetStore
{
    public const string Bucket = "sheet-assets";
    private static readonly ConditionalWeakTable<ImageSource, string> Known = new();
    private static readonly HashSet<string> Uploaded = new();
    private static readonly object Gate = new();

    public static string CacheDir => Path.Combine(AppInfo.DataDir, "cache", "assets");
    private static string CachePath(string hash) => Path.Combine(CacheDir, hash);
    private static string RemotePath(string hash) => $"{hash[..2]}/{hash}";

    /// <summary>Hash of a picture (encodes it once and keeps the bytes in the local cache). Must run on the UI thread.</summary>
    public static string Register(ImageSource img)
    {
        if (Known.TryGetValue(img, out var known)) return known;
        var bytes = Encode(img);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        try
        {
            Directory.CreateDirectory(CacheDir);
            var p = CachePath(hash);
            if (!File.Exists(p)) File.WriteAllBytes(p, bytes);
        }
        catch { /* cache is optional */ }
        Known.AddOrUpdate(img, hash);
        return hash;
    }

    /// <summary>PNG for pictures with transparency, JPEG (quality 92) for photos - smaller files, print quality kept.</summary>
    private static byte[] Encode(ImageSource img)
    {
        BitmapSource bmp = img as BitmapSource ?? Rasterize(img);
        bool alpha = bmp.Format == PixelFormats.Bgra32 || bmp.Format == PixelFormats.Pbgra32 || bmp.Format == PixelFormats.Prgba64
                     || bmp.Format == PixelFormats.Rgba64 || bmp.Format == PixelFormats.Indexed8 || bmp.Format == PixelFormats.Rgba128Float
                     || img is not BitmapSource;
        BitmapEncoder enc = alpha ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 92 };
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>Vector pictures (SVG) are stored as a sharp 2400 px picture.</summary>
    private static BitmapSource Rasterize(ImageSource img)
    {
        double w = Math.Max(1, img.Width), h = Math.Max(1, img.Height);
        double k = 2400 / Math.Max(w, h);
        int pw = Math.Max(1, (int)Math.Round(w * k)), ph = Math.Max(1, (int)Math.Round(h * k));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawImage(img, new Rect(0, 0, pw, ph));
        var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>Uploads the pictures that are not on the server yet.</summary>
    public static async Task UploadAsync(IEnumerable<string> hashes)
    {
        foreach (var hash in hashes.Distinct())
        {
            lock (Gate) if (Uploaded.Contains(hash)) continue;
            var p = CachePath(hash);
            if (!File.Exists(p)) continue;                       // registered before the cache existed: nothing to send
            var bytes = await File.ReadAllBytesAsync(p).ConfigureAwait(false);
            bool png = bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50;
            await CloudClient.Instance.UploadAsync(Bucket, RemotePath(hash), bytes, png ? "image/png" : "image/jpeg", upsert: false).ConfigureAwait(false);
            lock (Gate) Uploaded.Add(hash);
        }
    }

    /// <summary>Loads pictures by hash (cache first, then the server). Missing pictures are left out. Call from the UI thread.</summary>
    public static async Task<Dictionary<string, ImageSource>> LoadAsync(IEnumerable<string> hashes)
    {
        var result = new Dictionary<string, ImageSource>();
        foreach (var hash in hashes.Distinct())
        {
            if (hash.Length < 8 || !hash.All(Uri.IsHexDigit)) continue;
            byte[]? bytes = null;
            try { if (File.Exists(CachePath(hash))) bytes = await File.ReadAllBytesAsync(CachePath(hash)); } catch { }
            if (bytes == null)
            {
                try
                {
                    bytes = await CloudClient.Instance.DownloadAsync(Bucket, RemotePath(hash));
                    lock (Gate) Uploaded.Add(hash);
                    try { Directory.CreateDirectory(CacheDir); await File.WriteAllBytesAsync(CachePath(hash), bytes); } catch { }
                }
                catch (CloudException) { continue; }
            }
            var img = ImageLoader.Decode(bytes);
            if (img == null) continue;
            Known.AddOrUpdate(img, hash);
            result[hash] = img;
        }
        return result;
    }
}
