using System.IO;
using System.Windows;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>
/// v0.3 "View": the order's details and its PDF shown inside PromoSys (no browser, no other program). Works for orders
/// online and for old orders that are only in the company server archive (also imported NEX ORDER DESK PDFs).
/// The PDF is displayed with the Windows built-in PDF engine (WebView2); "Open PDF in its program" stays available.
/// </summary>
public partial class OrderViewWindow : Window
{
    private readonly OrderRow _row;
    private string? _pdfFile;
    private Microsoft.Web.WebView2.Wpf.WebView2? _web;

    private OrderViewWindow(OrderRow row)
    {
        _row = row;
        InitializeComponent();
        NexOrderDesk.Core.WindowFrame.Attach(this);
        Title = $"Order {(row.OrderNumber.Length > 0 ? "#" + row.OrderNumber : "")}  {row.OrderName}";
    }

    public static void Show(OrderRow row)
    {
        if (PrintApproval.PdfWaits(row)) { MessageBox.Show(Application.Current?.MainWindow!, PrintApproval.PdfWaitsText, AppInfo.ProductName); return; }
        var w = new OrderViewWindow(row);
        var owner = Application.Current?.MainWindow;
        if (owner != null && owner.IsVisible) w.Owner = owner; else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.Show();
    }

    private void ShowFacts(OrderRow r, string? extra = null)
    {
        NumberText.Text = r.OrderNumber.Length > 0 ? "#" + r.OrderNumber : "(no number)";
        NameText.Text = r.OrderName.Length > 0 ? r.OrderName : r.OrderTypeName;
        var facts = new List<KeyValuePair<string, string>>();
        void Add(string k, string? v) { if (!string.IsNullOrWhiteSpace(v)) facts.Add(new(k, v!)); }
        Add("CUSTOMER", r.Customer);
        Add("CUSTOMER NO.", r.CustomerNumber);
        Add("COORDINATOR", r.Coordinator);
        Add("ORDER TYPE", r.OrderTypeName);
        Add("DELIVERY DATE", r.DeliveryDate is { } d ? OrderConfirmation.Date(d) : null);
        Add("APPROVED", r.ApprovedAt != null ? $"{TimeText.Full(r.ApprovedAt)}{(r.ApprovedByName.Length > 0 ? " by " + r.ApprovedByName : "")}" : null);
        Add("FINANCE", r.FinanceOk ? $"FIN. OK by {r.FinanceByName} {TimeText.Full(r.FinanceAt)}" : null);
        if (Guid.TryParse(r.Id, out _) && r.Status == "approved")
            Add("PRODUCTION", r.IsCompleted ? $"Completed {TimeText.Full(r.CompletedAt)}" : Workflow.NameOf(r.CurrentStage));
        Add("NOTE", extra);
        Facts.ItemsSource = facts;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ShowFacts(_row);
        _ = LoadServerFilesAsync();
        try
        {
            // the newest PDF: online documents (orders online), or the archive record (old orders on the company server)
            string? reference = _row.PdfPath, fileName = null;
            if (Guid.TryParse(_row.Id, out _) && AppSession.IsOnline)
            {
                try
                {
                    var docs = await PromoApi.Instance.DocumentsAsync(_row.Id);
                    var last = docs.OrderByDescending(d => d.Version).FirstOrDefault();
                    if (last != null) { reference = last.StoragePath; fileName = last.FileName; }
                }
                catch (CloudException) { }
            }
            if (string.IsNullOrEmpty(reference) && await OrderArchive.LoadRecordAsync(_row.Id) is { } rec)
            {
                reference = rec.Entry.PdfRef; fileName = rec.Entry.PdfName;
            }
            if (string.IsNullOrEmpty(reference)) { InfoText.Text = "No PDF was saved for this order."; return; }

            InfoText.Text = "Loading the PDF…";
            var bytes = await FileStore.LoadAsync("documents", reference);
            var dir = Path.Combine(Path.GetTempPath(), "PromoSys", "view");
            Directory.CreateDirectory(dir);
            _pdfFile = Path.Combine(dir, $"{Guid.NewGuid():N}_{CloudActions.StorageSafe(fileName ?? $"Order_{_row.OrderNumber}.pdf")}");
            await File.WriteAllBytesAsync(_pdfFile, bytes);
            ExternalButton.IsEnabled = true;
            await ShowPdfAsync(_pdfFile);
        }
        catch (Exception ex) when (ex is CloudException or IOException)
        {
            InfoText.Text = "The PDF could not be loaded: " + ex.Message;
        }
    }

    /// <summary>The order's folder on the PromoSys Server: every PDF version and attachment, one click to open.</summary>
    private async Task LoadServerFilesAsync()
    {
        if (FileStore.Server is not { } srv || !Guid.TryParse(_row.Id, out _)) return;
        try
        {
            var folder = await srv.OrderFilesAsync(_row.Id);
            if (folder.Files.Count == 0 && folder.Folder == null) return;
            FilesTitle.Visibility = Visibility.Visible;
            if (!string.IsNullOrEmpty(folder.Folder))
            {
                FolderText.Text = "Server folder: " + folder.Folder.Replace('/', '\\');
                FolderText.Visibility = Visibility.Visible;
            }
            FilesList.ItemsSource = folder.Files;
        }
        catch (CloudException) { }
    }

    private async void OnOpenFile(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ServerFile f || FileStore.Server is not { } srv) return;
        try
        {
            var bytes = await srv.GetFileAsync(f.Bucket, f.Path);
            if (bytes == null) { MessageBox.Show(this, "The file is no longer on the server.", AppInfo.ProductName); return; }
            var dir = Path.Combine(Path.GetTempPath(), "PromoSys", "view", Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, f.FileName.Length > 0 ? f.FileName : "file");
            await File.WriteAllBytesAsync(file, bytes);
            if (file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                _pdfFile = file; ExternalButton.IsEnabled = true;
                await ShowPdfAsync(file);
            }
            else FileViewerWindow.Open(file, f.FileName);   // v0.5: pictures and other files in the viewer
        }
        catch (Exception ex) when (ex is CloudException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "The file could not be opened: " + ex.Message, AppInfo.ProductName);
        }
    }

    private async Task ShowPdfAsync(string file)
    {
        if (_web?.CoreWebView2 != null)
        {
            _web.CoreWebView2.Navigate(new Uri(file).AbsoluteUri);
            return;
        }
        try
        {
            var dataDir = Path.Combine(AppInfo.DataDir, "WebView2");
            var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, dataDir);
            _web = new Microsoft.Web.WebView2.Wpf.WebView2();
            ViewerHost.Content = _web;
            await _web.EnsureCoreWebView2Async(env);
            _web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            _web.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _web.CoreWebView2.Navigate(new Uri(file).AbsoluteUri);
            InfoPanel.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            // WebView2 runtime missing (very old Windows 10): the PDF still opens in its program
            ViewerHost.Content = null;
            InfoText.Text = "This PC cannot show PDFs inside PromoSys (Microsoft Edge WebView2 is missing). Use \"Open PDF in its program\".\n\n" + ex.Message;
        }
    }

    private void OnOpenExternal(object sender, RoutedEventArgs e) { if (_pdfFile != null) SheetOutput.OpenFile(_pdfFile); }
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnClosed(object? sender, EventArgs e)
    {
        try { _web?.Dispose(); } catch { }
    }
}
