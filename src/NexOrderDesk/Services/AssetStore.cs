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
    /// <summary>v0.6.10 the small cloud copy of a picture (outside the company).</summary>
    private static string SmallPath(string hash) => Path.Combine(CacheDir, hash + ".small");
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

    /// <summary>Stores the pictures that are not stored yet: on the company server when it is set up (no cloud use),
    /// otherwise online. Runs up to 4 at once.</summary>
    public static async Task UploadAsync(IEnumerable<string> hashes)
    {
        var todo = hashes.Distinct().Where(h => { lock (Gate) return !Uploaded.Contains(h); }).ToList();
        using var gate = new SemaphoreSlim(4);
        await Task.WhenAll(todo.Select(async hash =>
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var p = CachePath(hash);
                if (!File.Exists(p)) return;                       // registered before the cache existed: nothing to send
                var bytes = await File.ReadAllBytesAsync(p).ConfigureAwait(false);
                bool png = bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50;
                await FileStore.SaveAsync(Bucket, RemotePath(hash), bytes, png ? "image/png" : "image/jpeg").ConfigureAwait(false);
                lock (Gate) Uploaded.Add(hash);
            }
            finally { gate.Release(); }
        })).ConfigureAwait(false);
    }

    /// <summary>
    /// v0.6.1: pictures everyone needs wherever they work (letterheads) are also kept online, not only on the company
    /// server, so PromoSys outside the company still has them.
    /// </summary>
    public static async Task UploadToCloudAsync(IEnumerable<string> hashes)
    {
        foreach (var hash in hashes.Distinct().Where(h => h.Length >= 8))
        {
            var p = CachePath(hash);
            if (!File.Exists(p)) continue;
            var bytes = await File.ReadAllBytesAsync(p).ConfigureAwait(false);
            bool png = bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50;
            try { await CloudClient.Instance.UploadAsync(Bucket, RemotePath(hash), bytes, png ? "image/png" : "image/jpeg", upsert: true).ConfigureAwait(false); }
            catch (CloudException ex) when (ex.Message.Contains("exists", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("Duplicate", StringComparison.OrdinalIgnoreCase)) { }
        }
    }

    /// <summary>Loads pictures by hash: this PC's cache first, then the company server, then online (4 at once).
    /// Missing pictures are left out. Call from the UI thread (decoding needs it).</summary>
    public static async Task<Dictionary<string, ImageSource>> LoadAsync(IEnumerable<string> hashes)
    {
        var list = hashes.Distinct().Where(h => h.Length >= 8 && h.All(Uri.IsHexDigit)).ToList();
        using var gate = new SemaphoreSlim(4);
        var bytesByHash = await Task.WhenAll(list.Select(async hash =>
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try { return (hash, bytes: await ReadAsync(hash).ConfigureAwait(false)); }
            finally { gate.Release(); }
        }));
        // v0.7 pictures are decoded away from the screen thread (a few big pictures used to freeze PromoSys for seconds)
        var decoded = await Task.Run(() => bytesByHash.Where(x => x.bytes != null).AsParallel().WithDegreeOfParallelism(2)
            .Select(x => (x.hash, img: ImageLoader.Decode(x.bytes!))).ToList()).ConfigureAwait(true);
        var result = new Dictionary<string, ImageSource>();
        foreach (var (hash, img) in decoded)
        {
            if (img == null) continue;
            Known.AddOrUpdate(img, hash);
            result[hash] = img;
        }
        return result;
    }

    /// <summary>
    /// v0.7 small pictures for cards (Order Progress, Payments, notifications): read like LoadAsync but decoded straight to
    /// at most <paramref name="maxSide"/> px, away from the screen thread. They are never used for printing.
    /// </summary>
    public static async Task<Dictionary<string, ImageSource>> LoadThumbsAsync(IEnumerable<string> hashes, int maxSide = 360)
    {
        var list = hashes.Distinct().Where(h => h.Length >= 8 && h.All(Uri.IsHexDigit)).ToList();
        using var gate = new SemaphoreSlim(4);
        var bytesByHash = await Task.WhenAll(list.Select(async hash =>
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try { return (hash, bytes: await ReadAsync(hash).ConfigureAwait(false)); }
            finally { gate.Release(); }
        }));
        var decoded = await Task.Run(() => bytesByHash.Where(x => x.bytes != null)
            .Select(x => (x.hash, img: ImageLoader.DecodeThumb(x.bytes!, maxSide))).ToList()).ConfigureAwait(true);
        var result = new Dictionary<string, ImageSource>();
        foreach (var (hash, img) in decoded) if (img != null) result[hash] = img;
        return result;
    }

    private static async Task<byte[]?> ReadAsync(string hash)
    {
        try { if (File.Exists(CachePath(hash))) return await File.ReadAllBytesAsync(CachePath(hash)).ConfigureAwait(false); } catch { }
        // company storage first (PromoSys Server / shared folder, also this PC's outbox), then online (older orders)
        byte[]? bytes = FileStore.UseServer && FileStore.ServerOnline == false ? null
                        : await FileStore.TryLoadCompanyAsync(Bucket, RemotePath(hash)).ConfigureAwait(false);
        if (bytes == null)
        {
            try { bytes = await CloudClient.Instance.DownloadAsync(Bucket, RemotePath(hash)).ConfigureAwait(false); }
            catch (CloudException)
            {
                // v0.6.10 outside the company: the small cloud copy (kept 90 days), cached apart from the full picture
                var small = SmallPath(hash);
                try { if (File.Exists(small)) return await File.ReadAllBytesAsync(small).ConfigureAwait(false); } catch { }
                var copy = await CloudMirror.TryDownloadAsync(Bucket, RemotePath(hash)).ConfigureAwait(false);
                if (copy == null && FileStore.UseServer && FileStore.ServerOnline == false)
                    copy = await FileStore.TryLoadCompanyAsync(Bucket, RemotePath(hash)).ConfigureAwait(false);   // the server may be back
                if (copy == null) return null;
                try { Directory.CreateDirectory(CacheDir); await File.WriteAllBytesAsync(small, copy).ConfigureAwait(false); } catch { }
                return copy;
            }
        }
        lock (Gate) Uploaded.Add(hash);
        try { Directory.CreateDirectory(CacheDir); await File.WriteAllBytesAsync(CachePath(hash), bytes).ConfigureAwait(false); } catch { }
        return bytes;
    }
}
