using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.6.10 cloud copies for PromoSys outside the company (online only). Pictures on order sheets and payment slips are kept
/// in full quality on the company server; a small copy of each also goes online under "mirror/&lt;same path&gt;" and is kept
/// 90 days (removed once a day by the first PC that asks). PCs that cannot reach the company server show the small copy.
/// </summary>
public static class CloudMirror
{
    public const string Prefix = "mirror/";
    /// <summary>Sheet pictures: small preview (long edge 640 px, JPEG 60).</summary>
    public const int PreviewEdge = 640, PreviewQuality = 60;
    /// <summary>Payment slips: still readable (long edge 1400 px, JPEG 70); PDFs up to 1.5 MB as they are.</summary>
    public const int SlipEdge = 1400, SlipQuality = 70;
    private const int SlipPdfMax = 1_500_000;

    /// <summary>Which files get a cloud copy: sheet pictures and files attached to orders / payments (slips).</summary>
    public static bool Wanted(string bucket) => bucket is AssetStore.Bucket or "attachments";

    /// <summary>Uploads the small copy (best effort: a failure only means no copy for online-only PCs).</summary>
    public static async Task UploadAsync(string bucket, string rel, byte[] data)
    {
        if (!Wanted(bucket) || !AppSession.IsOnline || AppSession.User == null) return;
        try
        {
            var copy = await Task.Run(() => Make(bucket, data)).ConfigureAwait(false);
            if (copy == null) return;
            await CloudClient.Instance.UploadAsync(bucket, Prefix + rel, copy.Value.Data, copy.Value.Type, upsert: true).ConfigureAwait(false);
        }
        catch (Exception) { /* best effort: no cloud copy (bad picture, offline ...) */ }
    }

    /// <summary>The small copy of a file, or null when it gets none (big PDFs, other files).</summary>
    public static (byte[] Data, string Type)? Make(string bucket, byte[] data)
    {
        if (IsPdf(data)) return bucket == "attachments" && data.Length <= SlipPdfMax ? (data, "application/pdf") : null;
        if (!LooksLikeImage(data)) return null;
        bool preview = bucket == AssetStore.Bucket;
        return Shrink(data, preview ? PreviewEdge : SlipEdge, preview ? PreviewQuality : SlipQuality);
    }

    /// <summary>Scales a picture down (never up): JPEG, or PNG when it has transparency. Keeps the original when that is smaller.</summary>
    public static (byte[] Data, string Type)? Shrink(byte[] data, int maxEdge, int quality)
    {
        using var ms = new MemoryStream(data, writable: false);
        var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (dec.Frames.Count == 0) return null;
        BitmapSource f = dec.Frames[0];
        double k = Math.Min(1.0, maxEdge / (double)Math.Max(1, Math.Max(f.PixelWidth, f.PixelHeight)));
        if (k < 1) f = new TransformedBitmap(f, new ScaleTransform(k, k));
        bool alpha = f.Format == PixelFormats.Bgra32 || f.Format == PixelFormats.Pbgra32 || f.Format == PixelFormats.Prgba64
                     || f.Format == PixelFormats.Rgba64 || f.Format == PixelFormats.Rgba128Float || f.Format == PixelFormats.Indexed8;
        BitmapEncoder enc = alpha ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = quality };
        enc.Frames.Add(BitmapFrame.Create(f));
        using var outMs = new MemoryStream();
        enc.Save(outMs);
        var small = outMs.ToArray();
        if (small.Length >= data.Length) return (data, IsPng(data) ? "image/png" : "image/jpeg");
        return (small, alpha ? "image/png" : "image/jpeg");
    }

    /// <summary>Reads the small copy (null when there is none - older than 90 days, or never made).</summary>
    public static async Task<byte[]?> TryDownloadAsync(string bucket, string rel)
    {
        if (!AppSession.IsOnline) return null;
        try { return await CloudClient.Instance.DownloadAsync(bucket, Prefix + rel).ConfigureAwait(false); }
        catch (CloudException) { return null; }
    }

    /// <summary>Once a day (the first PC that asks): removes the cloud copies older than 90 days.</summary>
    public static async Task<int> CleanUpAsync()
    {
        if (!AppSession.IsOnline || AppSession.User == null) return 0;
        try
        {
            var old = await PromoApi.Instance.MirrorExpiredAsync().ConfigureAwait(false);
            foreach (var g in old.Where(o => o.Name.StartsWith(Prefix, StringComparison.Ordinal)).GroupBy(o => o.Bucket))
                await CloudClient.Instance.DeleteObjectsAsync(g.Key, g.Select(o => o.Name)).ConfigureAwait(false);
            return old.Count;
        }
        catch (CloudException) { return 0; }
    }

    /// <summary>
    /// Orders approved before v0.6.10 have no cloud copy of their preview picture: a PC that reaches the company server sends
    /// the small copy of the first picture of each order from the last 90 days (up to 150 a day; remembered on this PC).
    /// </summary>
    public static async Task<int> BackfillPreviewsAsync(IEnumerable<OrderRow> rows)
    {
        if (!AppSession.IsOnline || !FileStore.UseServer || FileStore.ServerOnline != true) return 0;
        var done = LoadDone();
        var since = DateTimeOffset.UtcNow.AddDays(-90);
        var todo = rows.Where(r => r.Preview.Length >= 8 && (r.ApprovedAt ?? r.CreatedAt) > since && !done.Contains(r.Preview))
                       .Select(r => r.Preview).Distinct().Take(150).ToList();
        int n = 0;
        foreach (var hash in todo)
        {
            var rel = $"{hash[..2]}/{hash}";
            var bytes = await FileStore.TryLoadCompanyAsync(AssetStore.Bucket, rel).ConfigureAwait(false);
            if (bytes != null) { await UploadAsync(AssetStore.Bucket, rel, bytes).ConfigureAwait(false); n++; }
            done.Add(hash);
        }
        if (todo.Count > 0) SaveDone(done);
        return n;
    }

    private static string DonePath => Path.Combine(Core.AppInfo.DataDir, "mirror_previews.txt");
    private static HashSet<string> LoadDone()
    {
        try { return File.Exists(DonePath) ? File.ReadAllLines(DonePath).Where(l => l.Length >= 8).ToHashSet() : new(); }
        catch { return new(); }
    }
    private static void SaveDone(HashSet<string> done)
    {
        try { File.WriteAllLines(DonePath, done.TakeLast(5000)); } catch { }
    }

    private static bool IsPdf(byte[] d) => d.Length > 4 && d[0] == 0x25 && d[1] == 0x50 && d[2] == 0x44 && d[3] == 0x46;
    private static bool IsPng(byte[] d) => d.Length > 4 && d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47;
    private static bool LooksLikeImage(byte[] d) =>
        IsPng(d) || (d.Length > 3 && d[0] == 0xFF && d[1] == 0xD8)                                   // PNG, JPEG
        || (d.Length > 2 && d[0] == 0x42 && d[1] == 0x4D)                                            // BMP
        || (d.Length > 4 && d[0] == 0x47 && d[1] == 0x49 && d[2] == 0x46)                             // GIF
        || (d.Length > 4 && ((d[0] == 0x49 && d[1] == 0x49) || (d[0] == 0x4D && d[1] == 0x4D)))      // TIFF
        || (d.Length > 12 && d[8] == 0x57 && d[9] == 0x45 && d[10] == 0x42 && d[11] == 0x50);         // WEBP
}
