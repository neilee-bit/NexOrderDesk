using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.5 letterheads (Pro / Iro) for quotations: the settings come from app_settings "letterheads" (Admin), the page
/// pictures are kept like the sheet pictures (company server / online, cached on the PC). A PDF letterhead is turned into
/// a 300 dpi picture of its first page when the Admin uploads it.
/// </summary>
public static class LetterheadStore
{
    public const string Key = "letterheads";
    /// <summary>A4 at 300 dpi.</summary>
    public const int PageWidthPx = 2480, PageHeightPx = 3508;

    private static LetterheadSettings _settings = new();
    private static DateTime _loaded = DateTime.MinValue;
    private static readonly Dictionary<string, ImageSource> _images = new();
    public static LetterheadSettings Settings => _settings;
    public static event Action? Changed;
    private static bool _cloudChecked;

    public static async Task LoadAsync(bool force = false)
    {
        if (!AppSession.IsOnline || (!force && DateTime.UtcNow - _loaded < TimeSpan.FromMinutes(5))) return;
        try
        {
            _settings = await PromoApi.Instance.SettingAsync<LetterheadSettings>(Key) ?? new LetterheadSettings();
            _loaded = DateTime.UtcNow;
            await LoadImagesAsync();
            Changed?.Invoke();
            // v0.6.1: letterheads saved before v0.6.1 may only be on the company server - the Admin's PC puts them online once
            if (AppSession.IsAdmin && !_cloudChecked)
            {
                _cloudChecked = true;
                try { await AssetStore.UploadToCloudAsync(new[] { _settings.Pro.Image, _settings.Iro.Image }.Where(h => _images.ContainsKey(h))); }
                catch (CloudException) { _cloudChecked = false; }
            }
        }
        catch (CloudException) { }
    }

    /// <summary>The page picture of a letterhead (null when none was uploaded or it cannot be loaded). UI thread.</summary>
    public static async Task<ImageSource?> ImageAsync(LetterheadDef d)
    {
        if (!d.HasImage) return null;
        if (_images.TryGetValue(d.Image, out var img)) return img;
        var loaded = await AssetStore.LoadAsync(new[] { d.Image });
        if (loaded.TryGetValue(d.Image, out img)) { _images[d.Image] = img; return img; }
        return null;
    }

    /// <summary>v0.7 lets the page pictures go (they stay on disk and load again in a moment when needed).</summary>
    public static void Release()
    {
        if (Core.SelfTest.IsRunning) return;
        _images.Clear();
    }

    public static ImageSource? CachedImage(LetterheadDef d) => d.HasImage && _images.TryGetValue(d.Image, out var i) ? i : null;

    private static async Task LoadImagesAsync()
    {
        foreach (var d in new[] { _settings.Pro, _settings.Iro }) await ImageAsync(d);
    }

    /// <summary>Admin: saves the letterheads (uploads new page pictures first).</summary>
    public static async Task SaveAsync(LetterheadSettings s)
    {
        s.Pro.ClampArea(); s.Iro.ClampArea();
        var images = new[] { s.Pro.Image, s.Iro.Image }.Where(h => h.Length >= 8).ToList();
        await AssetStore.UploadAsync(images);
        await AssetStore.UploadToCloudAsync(images);          // v0.6.1: online too (PromoSys used outside the company)
        await PromoApi.Instance.SaveSettingAsync(Key, s);
        _settings = s; _loaded = DateTime.UtcNow;
        Changed?.Invoke();
    }

    /// <summary>
    /// Reads a letterhead file: a PDF (first page drawn at 300 dpi) or a picture. Returns the page picture registered as an
    /// asset (hash) or throws with a message for the Admin.
    /// </summary>
    public static (string Hash, ImageSource Image) Import(string file)
    {
        BitmapSource bmp;
        if (file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) bmp = RenderPdfPage(File.ReadAllBytes(file));
        else bmp = ImageLoader.Decode(File.ReadAllBytes(file)) ?? throw new InvalidOperationException("The picture could not be read.");
        bmp = OnWhite(bmp);
        var hash = AssetStore.Register(bmp);
        _images[hash] = bmp;
        return (hash, bmp);
    }

    private static readonly object PdfGate = new();

    /// <summary>First page of a PDF as a 300 dpi picture (Windows' PDF engine pdfium through Docnet).</summary>
    public static BitmapSource RenderPdfPage(byte[] pdf)
    {
        lock (PdfGate)
        {
            try
            {
                using var doc = Docnet.Core.DocLib.Instance.GetDocReader(pdf, new Docnet.Core.Models.PageDimensions(PageWidthPx, PageHeightPx));
                if (doc.GetPageCount() < 1) throw new InvalidOperationException("The PDF has no pages.");
                using var page = doc.GetPageReader(0);
                int w = page.GetPageWidth(), h = page.GetPageHeight();
                var raw = page.GetImage();
                var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, raw, w * 4);
                bmp.Freeze();
                return bmp;
            }
            catch (InvalidOperationException) { throw; }
            catch (Exception ex)
            {
                throw new InvalidOperationException("The PDF could not be read (" + ex.Message + "). Save the letterhead as a PNG or JPG picture and upload that.", ex);
            }
        }
    }

    /// <summary>Transparent parts (PDF pages have none of their own) become white, like paper.</summary>
    private static BitmapSource OnWhite(BitmapSource src)
    {
        int w = src.PixelWidth, h = src.PixelHeight;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new System.Windows.Rect(0, 0, w, h));
            dc.DrawImage(src, new System.Windows.Rect(0, 0, w, h));
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        // stored as JPEG (no transparency left) - a full A4 page stays small
        var conv = new FormatConvertedBitmap(rtb, PixelFormats.Bgr24, null, 0);
        conv.Freeze();
        return conv;
    }
}
