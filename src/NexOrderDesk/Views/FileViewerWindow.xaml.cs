using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.Views;

/// <summary>One file to show: a name and how to get it as a local file (downloads happen only when it is shown).</summary>
public sealed record ViewerFile(string Name, Func<Task<string>> LoadAsync)
{
    public static ViewerFile Local(string path, string? name = null) => new(name ?? Path.GetFileName(path), () => Task.FromResult(path));
}

/// <summary>
/// v0.5 in-app viewer: PDFs (Windows' own PDF engine through WebView2) and pictures (zoom, fit, rotate, drag) are shown
/// inside PromoSys. Several files (e.g. all slips of a payment) are paged with the arrows. Any other file type, or a PC
/// without WebView2, offers "Open in its program".
/// </summary>
public partial class FileViewerWindow : Window
{
    private readonly IReadOnlyList<ViewerFile> _files;
    private int _index;
    private string? _current;
    private Microsoft.Web.WebView2.Wpf.WebView2? _web;
    private BitmapSource? _bitmap;
    private double _zoom = 1;
    private bool _fit = true;
    private int _rotation;
    private Point? _panFrom;
    private Point _panOffset;
    private int _loadVersion;

    private FileViewerWindow(IReadOnlyList<ViewerFile> files, int index)
    {
        _files = files;
        _index = Math.Clamp(index, 0, Math.Max(0, files.Count - 1));
        InitializeComponent();
        NexOrderDesk.Core.WindowFrame.Attach(this);
        Pager.Visibility = files.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        Loaded += async (_, _) => await ShowCurrentAsync();
    }

    // ------------------------------------------------------------------ opening
    /// <summary>Shows one local file inside PromoSys.</summary>
    public static void Open(string path, string? name = null) => OpenMany(new[] { ViewerFile.Local(path, name) }, 0);

    /// <summary>Shows several files (paged), starting at <paramref name="index"/>.</summary>
    public static void OpenMany(IReadOnlyList<ViewerFile> files, int index = 0)
    {
        if (files.Count == 0) return;
        var w = new FileViewerWindow(files, index);
        var owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive) ?? Application.Current?.MainWindow;
        if (owner != null && owner != w && owner.IsVisible) w.Owner = owner; else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.Show();
    }

    /// <summary>True for the file types the viewer draws itself (PDF and pictures).</summary>
    public static bool CanShow(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext == ".pdf" || IsPicture(ext);
    }

    private static bool IsPicture(string ext) => ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tif" or ".tiff" or ".webp" or ".jfif" or ".ico";

    private async Task ShowCurrentAsync()
    {
        var version = ++_loadVersion;
        var f = _files[_index];
        NameText.Text = f.Name;
        Title = f.Name + " - " + AppInfo.ProductName;
        PageText.Text = $"{_index + 1} / {_files.Count}";
        InfoLine.Text = "";
        Message("", "Loading " + f.Name + " …", false);
        ImageScroll.Visibility = Visibility.Collapsed;
        ImageTools.Visibility = Visibility.Collapsed;
        if (_web != null) _web.Visibility = Visibility.Collapsed;
        _current = null;
        string path;
        try { path = await f.LoadAsync(); }
        catch (Exception ex)
        {
            if (version == _loadVersion) Message("", "The file could not be loaded:\n" + ex.Message, false);
            return;
        }
        if (version != _loadVersion) return;   // the user moved on
        _current = path;
        var info = new FileInfo(path);
        InfoLine.Text = info.Exists ? $"{Path.GetExtension(path).TrimStart('.').ToUpperInvariant()}  ·  {SizeText(info.Length)}" : "";
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".pdf") await ShowPdfAsync(path);
        else if (IsPicture(ext)) ShowPicture(path);
        else Message("", $"PromoSys shows PDFs and pictures. This file ({ext.TrimStart('.').ToUpperInvariant()}) opens in its own program.", true);
    }

    private void Message(string glyph, string text, bool externalButton)
    {
        MessageIcon.Text = glyph;
        MessageText.Text = text;
        MessageButton.Visibility = externalButton ? Visibility.Visible : Visibility.Collapsed;
        MessagePanel.Visibility = Visibility.Visible;
    }

    // ------------------------------------------------------------------ PDF
    private async Task ShowPdfAsync(string file)
    {
        try
        {
            if (_web == null)
            {
                var dataDir = Path.Combine(AppInfo.DataDir, "WebView2");
                var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, dataDir);
                _web = new Microsoft.Web.WebView2.Wpf.WebView2();
                PdfHost.Content = _web;
                await _web.EnsureCoreWebView2Async(env);
                _web.CoreWebView2.Settings.AreDevToolsEnabled = false;
                _web.CoreWebView2.Settings.IsStatusBarEnabled = false;
            }
            _web.Visibility = Visibility.Visible;
            _web.CoreWebView2.Navigate(new Uri(file).AbsoluteUri);
            MessagePanel.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            PdfHost.Content = null; _web = null;
            Message("", "This PC cannot show PDFs inside PromoSys (Microsoft Edge WebView2 is missing).\n" + ex.Message, true);
        }
    }

    // ------------------------------------------------------------------ pictures
    private void ShowPicture(string path)
    {
        BitmapSource? bmp = null;
        try { bmp = ImageLoader.Decode(File.ReadAllBytes(path)); } catch { }
        if (bmp == null) { Message("", "This picture could not be read.", true); return; }
        _bitmap = bmp;
        Picture.Source = bmp;
        _rotation = 0; _fit = true;
        Picture.LayoutTransform = Transform.Identity;
        ImageScroll.Visibility = Visibility.Visible;
        ImageTools.Visibility = Visibility.Visible;
        MessagePanel.Visibility = Visibility.Collapsed;
        InfoLine.Text += $"  ·  {bmp.PixelWidth} × {bmp.PixelHeight} px";
        Dispatcher.BeginInvoke(new Action(ApplyZoom), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private (double w, double h) PictureSize()
    {
        if (_bitmap == null) return (1, 1);
        double w = _bitmap.PixelWidth, h = _bitmap.PixelHeight;
        return _rotation % 180 == 0 ? (w, h) : (h, w);
    }

    private double FitZoom()
    {
        var (w, h) = PictureSize();
        double vw = Math.Max(50, ImageScroll.ActualWidth - 30), vh = Math.Max(50, ImageScroll.ActualHeight - 30);
        return Math.Min(1.0, Math.Min(vw / w, vh / h));   // never blow small pictures up beyond 100 %
    }

    private void ApplyZoom()
    {
        if (_bitmap == null) return;
        if (_fit) _zoom = FitZoom();
        _zoom = Math.Clamp(_zoom, 0.05, 8);
        Picture.Width = _bitmap.PixelWidth * _zoom;
        Picture.Height = _bitmap.PixelHeight * _zoom;
        Picture.LayoutTransform = new RotateTransform(_rotation);
        ZoomText.Text = $"{Math.Round(_zoom * 100)}%";
    }

    private void ZoomBy(double factor) { _fit = false; _zoom *= factor; ApplyZoom(); }
    private void OnZoomIn(object sender, RoutedEventArgs e) => ZoomBy(1.25);
    private void OnZoomOut(object sender, RoutedEventArgs e) => ZoomBy(0.8);
    private void OnFit(object sender, RoutedEventArgs e) { _fit = true; ApplyZoom(); }
    private void OnActual(object sender, RoutedEventArgs e) { _fit = false; _zoom = 1; ApplyZoom(); }
    private void OnRotate(object sender, RoutedEventArgs e) { _rotation = (_rotation + 90) % 360; ApplyZoom(); }
    private void OnViewportChanged(object sender, SizeChangedEventArgs e) { if (_fit) ApplyZoom(); }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        ZoomBy(e.Delta > 0 ? 1.15 : 1 / 1.15);
        e.Handled = true;
    }

    private void OnPanStart(object sender, MouseButtonEventArgs e)
    {
        if (ImageScroll.ScrollableWidth <= 0 && ImageScroll.ScrollableHeight <= 0) return;
        if (e.OriginalSource is FrameworkElement fe && fe.TemplatedParent is System.Windows.Controls.Primitives.ScrollBar) return;
        _panFrom = e.GetPosition(ImageScroll);
        _panOffset = new Point(ImageScroll.HorizontalOffset, ImageScroll.VerticalOffset);
        ImageScroll.CaptureMouse();
        Cursor = Cursors.SizeAll;
    }

    private void OnPanMove(object sender, MouseEventArgs e)
    {
        if (_panFrom is not { } from) return;
        var p = e.GetPosition(ImageScroll);
        ImageScroll.ScrollToHorizontalOffset(_panOffset.X - (p.X - from.X));
        ImageScroll.ScrollToVerticalOffset(_panOffset.Y - (p.Y - from.Y));
    }

    private void OnPanEnd(object sender, MouseButtonEventArgs e)
    {
        if (_panFrom == null) return;
        _panFrom = null; ImageScroll.ReleaseMouseCapture(); Cursor = null;
    }

    // ------------------------------------------------------------------ paging, keys, buttons
    private async void OnPrev(object sender, RoutedEventArgs e) => await MoveAsync(-1);
    private async void OnNext(object sender, RoutedEventArgs e) => await MoveAsync(1);

    private async Task MoveAsync(int step)
    {
        if (_files.Count < 2) return;
        _index = (_index + step + _files.Count) % _files.Count;
        await ShowCurrentAsync();
    }

    private async void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox) return;
        switch (e.Key)
        {
            case Key.Left when _files.Count > 1: e.Handled = true; await MoveAsync(-1); break;
            case Key.Right when _files.Count > 1: e.Handled = true; await MoveAsync(1); break;
            case Key.Add or Key.OemPlus when _bitmap != null && ImageScroll.IsVisible: e.Handled = true; ZoomBy(1.25); break;
            case Key.Subtract or Key.OemMinus when _bitmap != null && ImageScroll.IsVisible: e.Handled = true; ZoomBy(0.8); break;
            case Key.D0 or Key.NumPad0 when ImageScroll.IsVisible: e.Handled = true; _fit = true; ApplyZoom(); break;
            case Key.D1 or Key.NumPad1 when ImageScroll.IsVisible: e.Handled = true; _fit = false; _zoom = 1; ApplyZoom(); break;
            case Key.R when ImageScroll.IsVisible && Keyboard.Modifiers == ModifierKeys.None: e.Handled = true; _rotation = (_rotation + 90) % 360; ApplyZoom(); break;
        }
    }

    private void OnExternal(object sender, RoutedEventArgs e) { if (_current != null) SheetOutput.OpenFile(_current); }

    private void OnSaveCopy(object sender, RoutedEventArgs e)
    {
        if (_current == null || !File.Exists(_current)) return;
        var ext = Path.GetExtension(_current);
        var dlg = new SaveFileDialog
        {
            FileName = Path.GetFileName(_files[_index].Name).Length > 0 ? Path.GetFileName(_files[_index].Name) : Path.GetFileName(_current),
            Filter = $"{ext.TrimStart('.').ToUpperInvariant()} file|*{ext}|All files|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dlg.ShowDialog(this) != true) return;
        try { File.Copy(_current, dlg.FileName, true); }
        catch (Exception ex) { MessageBox.Show(this, "The copy could not be saved: " + ex.Message, AppInfo.ProductName); }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
    private void OnClosed(object? sender, EventArgs e) { try { _web?.Dispose(); } catch { } }

    private static string SizeText(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes / 1024.0 / 1024.0:0.0} MB"
    };
}
