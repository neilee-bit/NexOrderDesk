using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>v0.6.14 Payments → right-click → Generate invoice (Finance / Admin): edit, preview on the letterhead, save, PDF, print.</summary>
public partial class InvoiceWindow : Window
{
    private readonly InvoiceEditorViewModel _vm;
    private readonly DispatcherTimer _redraw = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private List<FrameworkElement> _pages = new();

    private InvoiceWindow(InvoiceEditorViewModel vm)
    {
        InitializeComponent();
        WindowFrame.Attach(this);
        _vm = vm;
        DataContext = vm;
        _vm.PreviewChanged += () => { _redraw.Stop(); _redraw.Start(); };
        _redraw.Tick += async (_, _) => { _redraw.Stop(); await RedrawAsync(); };
        Closing += (_, e) =>
        {
            if (!_vm.IsSaved && _vm.CanEdit && !SelfTest.IsRunning &&
                MessageBox.Show(this, "The invoice is not saved yet. Close without saving?", AppInfo.ProductName, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                e.Cancel = true;
        };
    }

    public static void Show(Window? owner, string orderId)
    {
        var w = new InvoiceWindow(new InvoiceEditorViewModel(orderId)) { Owner = owner };
        w.Loaded += async (_, _) => { await w._vm.LoadAsync(); await w.RedrawAsync(); };
        w.ShowDialog();
    }

    /// <summary>Self-test: the window with a filled invoice (no cloud).</summary>
    internal static InvoiceWindow ForTest(InvoiceEditorViewModel vm) => new(vm);

    internal async Task RedrawAsync()
    {
        try
        {
            var lh = _vm.CurrentLetterhead;
            var img = SelfTest.IsRunning ? null : await LetterheadStore.ImageAsync(lh);
            NoLetterhead.Visibility = img == null && !SelfTest.IsRunning ? Visibility.Visible : Visibility.Collapsed;
            _pages = QuoteRenderer.BuildInvoicePages(_vm.Snapshot(), _vm.Context, lh, img);
            Pages.ItemsSource = _pages.Select(p => (ImageSource)QuoteRenderer.Render(p, 110)).ToList();
        }
        catch (Exception ex) { _vm.Status = "The preview could not be drawn: " + ex.Message; }
    }

    internal IReadOnlyList<FrameworkElement> PagesForTest => _pages;

    private async Task<List<FrameworkElement>?> ReadyPagesAsync()
    {
        if (_vm.Problem() is { } p) { _vm.Status = "⚠  " + p; return null; }
        if (!_vm.IsSaved && _vm.CanEdit)
        {
            var r = MessageBox.Show(this, "Save the invoice first so its number is kept? (Yes = save, No = only print / save the file)", AppInfo.ProductName,
                                    MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return null;
            if (r == MessageBoxResult.Yes && !await _vm.SaveAsync()) return null;
        }
        var lh = _vm.CurrentLetterhead;
        return QuoteRenderer.BuildInvoicePages(_vm.Snapshot(), _vm.Context, lh, await LetterheadStore.ImageAsync(lh));
    }

    private async void OnSave(object sender, RoutedEventArgs e) { if (await _vm.SaveAsync()) await RedrawAsync(); }

    private async void OnPdf(object sender, RoutedEventArgs e)
    {
        var pages = await ReadyPagesAsync();
        if (pages == null) return;
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "PDF document|*.pdf", FileName = _vm.FileBaseName + ".pdf",
                                                       InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            QuoteRenderer.WritePdf(dlg.FileName, pages);
            Mouse.OverrideCursor = null;
            _vm.Status = $"✔  PDF saved: {Path.GetFileName(dlg.FileName)}";
            FileViewerWindow.Open(dlg.FileName);
        }
        catch (Exception ex) { Mouse.OverrideCursor = null; MessageBox.Show(this, "The PDF could not be saved: " + ex.Message, AppInfo.ProductName); }
    }

    private async void OnPrint(object sender, RoutedEventArgs e)
    {
        var pages = await ReadyPagesAsync();
        if (pages == null) return;
        Mouse.OverrideCursor = Cursors.Wait;
        var specs = pages.Select(p =>
        {
            var spec = new PageSpec(QuoteRenderer.A4W, QuoteRenderer.A4H);
            spec.Items.Add(new Placement(QuoteRenderer.Render(p, 300), new Rect(0, 0, QuoteRenderer.A4W, QuoteRenderer.A4H)));
            return spec;
        }).ToList();
        Mouse.OverrideCursor = null;
        SheetOutput.PrintPages(specs, "Invoice " + _vm.InvoiceNo);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
