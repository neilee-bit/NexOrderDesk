using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>v0.5 Quotations section: live A4 preview on the letterhead (v0.6.1: zoom, floating assistant), PDF / picture export.</summary>
public partial class QuotationsView : UserControl
{
    private QuotationsViewModel? _vm;
    private List<FrameworkElement> _pages = new();
    private int _version;

    public QuotationsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Wire();
        PreviewKeyDown += OnKeys;
        // v0.6.4: listens only while it is on screen (a closed window is not kept in memory)
        Action letterheads = () => Dispatcher.BeginInvoke(new Action(() => _ = RebuildAsync()));
        Loaded += (_, _) => { LetterheadStore.Changed -= letterheads; LetterheadStore.Changed += letterheads; _ = RebuildAsync(); };
        Unloaded += (_, _) => LetterheadStore.Changed -= letterheads;
        PreviewScroll.SizeChanged += (_, _) => ApplyZoom();
        // v0.7 another section open: the page pictures and the 300 dpi letterheads (about 25 MB each) are let go;
        // they come back in a moment when Quotations is opened again
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) { _ = RebuildAsync(); return; }
            ++_version;
            _pages = new(); Pages.Children.Clear();
            LetterheadStore.Release();
            MemoryTrim.AfterBigWork();
        };
    }

    // ---------------------------------------------------------------- v0.6.1 preview zoom (100 % = page width)
    private double _zoom = 1.0;
    private void ApplyZoom()
    {
        var w = PreviewScroll.ViewportWidth > 0 ? PreviewScroll.ViewportWidth : PreviewScroll.ActualWidth;
        Pages.Width = Math.Max(200, (w - 24) * _zoom);
        ZoomText.Text = $"{_zoom * 100:0}%";
    }
    private void OnZoomIn(object sender, RoutedEventArgs e) { _zoom = Math.Min(2.5, _zoom + 0.25); ApplyZoom(); }
    private void OnZoomOut(object sender, RoutedEventArgs e) { _zoom = Math.Max(0.5, _zoom - 0.25); ApplyZoom(); }

    // ---------------------------------------------------------------- v0.6.1 floating assistant
    private void OnToggleChat(object sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        _vm.IsAssistant = !_vm.IsAssistant;
        if (_vm.IsAssistant) Dispatcher.BeginInvoke(new Action(() => ChatBox.Focus()), System.Windows.Threading.DispatcherPriority.Input);
    }
    private void OnCloseChat(object sender, RoutedEventArgs e) { if (_vm != null) _vm.IsAssistant = false; }

    private void Wire()
    {
        if (_vm != null) { _vm.PreviewChanged -= OnPreviewChanged; _vm.Chat.CollectionChanged -= OnChat; }
        _vm = DataContext as QuotationsViewModel;
        if (_vm == null) return;
        _vm.PreviewChanged += OnPreviewChanged;
        _vm.Chat.CollectionChanged += OnChat;
        _ = RebuildAsync();
    }

    private void OnChat(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        Dispatcher.BeginInvoke(new Action(() => ChatScroll.ScrollToEnd()), System.Windows.Threading.DispatcherPriority.Background);

    private void OnPreviewChanged() => _ = RebuildAsync();

    /// <summary>Draws the pages again (letterhead picture loaded first).</summary>
    private async Task RebuildAsync()
    {
        if (_vm == null || !IsLoaded || !IsVisible) return;
        var v = ++_version;
        var lh = _vm.CurrentLetterhead;
        var img = await LetterheadStore.ImageAsync(lh);
        if (v != _version) return;
        _pages = QuoteRenderer.BuildPages(_vm.Snapshot(), lh, img);
        Pages.Children.Clear();
        foreach (var p in _pages)
        {
            // the page element itself is kept for export: the preview shows a picture of it
            var bmp = QuoteRenderer.Render(p, 170);
            Pages.Children.Add(new Border
            {
                Background = Brushes.White, Margin = new Thickness(0, 0, 0, 12), Effect = TryFindResource("SoftShadow") as System.Windows.Media.Effects.Effect,
                Child = new Image { Source = bmp, Stretch = Stretch.Uniform },
            });
        }
        ApplyZoom();
    }

    /// <summary>v0.7 leaving the box closes its suggestions (a click on a suggestion is handled first).</summary>
    private void OnSuggestBoxLeft(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is DependencyObject d && (IsInside(d, CustomerPopup) || IsInside(d, SignerPopup))) return;
        Dispatcher.BeginInvoke(new Action(() => _vm?.CloseSuggestions()), System.Windows.Threading.DispatcherPriority.Input);
    }
    private static bool IsInside(DependencyObject d, System.Windows.Controls.Primitives.Popup p)
    {
        for (var x = d; x != null; x = LogicalTreeHelper.GetParent(x) ?? (x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : null)) if (x == p || x == p.Child) return true;
        return false;
    }

    private async Task<List<FrameworkElement>?> PagesForExportAsync()
    {
        if (_vm == null) return null;
        _vm.RememberSignature();          // v0.7 the signer is remembered also when only a PDF / picture is made
        if (_vm.IsDirty && _vm.CanEdit)
        {
            var r = MessageBox.Show(Window.GetWindow(this), "Save the quotation first? (Yes = save and export, No = export without saving)", AppInfo.ProductName,
                                    MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return null;
            if (r == MessageBoxResult.Yes && !await _vm.SaveAsync()) return null;
        }
        var lh = _vm.CurrentLetterhead;
        return QuoteRenderer.BuildPages(_vm.Snapshot(), lh, await LetterheadStore.ImageAsync(lh));
    }

    private async void OnPdf(object sender, RoutedEventArgs e)
    {
        var pages = await PagesForExportAsync();
        if (pages == null || _vm == null) return;
        var dlg = new SaveFileDialog { Filter = "PDF document|*.pdf", FileName = _vm.FileBaseName + ".pdf",
                                       InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            QuoteRenderer.WritePdf(dlg.FileName, pages);
            Mouse.OverrideCursor = null;
            _vm.Status = $"✔  PDF saved: {Path.GetFileName(dlg.FileName)}";
            FileViewerWindow.Open(dlg.FileName);
        }
        catch (Exception ex) { Mouse.OverrideCursor = null; MessageBox.Show(Window.GetWindow(this), "The PDF could not be saved: " + ex.Message, AppInfo.ProductName); }
    }

    private async void OnPng(object sender, RoutedEventArgs e)
    {
        var pages = await PagesForExportAsync();
        if (pages == null || _vm == null) return;
        var dlg = new SaveFileDialog { Filter = "PNG picture|*.png", FileName = _vm.FileBaseName + ".png",
                                       InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            var files = QuoteRenderer.WritePng(dlg.FileName, pages);
            Mouse.OverrideCursor = null;
            _vm.Status = files.Count == 1 ? $"✔  Picture saved: {Path.GetFileName(files[0])}" : $"✔  {files.Count} pictures saved ({Path.GetFileName(files[0])} …)";
            FileViewerWindow.OpenMany(files.Select(f => ViewerFile.Local(f)).ToList());
        }
        catch (Exception ex) { Mouse.OverrideCursor = null; MessageBox.Show(Window.GetWindow(this), "The picture could not be saved: " + ex.Message, AppInfo.ProductName); }
    }

    private void OnCopyPicture(object sender, RoutedEventArgs e)
    {
        if (_vm == null || _pages.Count == 0) return;
        try
        {
            Clipboard.SetImage(QuoteRenderer.Render(_pages[0], 150));
            _vm.Status = "✔  Page 1 copied as a picture - paste it in WhatsApp or e-mail.";
        }
        catch (Exception ex) { _vm.Status = "The clipboard is busy - try again. " + ex.Message; }
    }

    /// <summary>v0.7.3 More: picture, copy picture, delete (rarely used, so out of the way).</summary>
    private void OnMore(object sender, RoutedEventArgs e)
    {
        if (_vm == null || sender is not FrameworkElement fe) return;
        var m = new ContextMenu { PlacementTarget = fe, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        MenuItem Item(string text, string glyph, RoutedEventHandler click, bool enabled = true)
        {
            var i = new MenuItem { Header = text, IsEnabled = enabled, Icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13 } };
            i.Click += click; return i;
        }
        m.Items.Add(Item("Save as picture", "\uE8B9", OnPng, _vm.IsLocked));
        m.Items.Add(Item("Copy page 1 as a picture", "\uE8C8", OnCopyPicture, _vm.IsLocked));
        m.Items.Add(Item("Open pages full size", "\uE740", OnFullSize));
        m.Items.Add(new Separator());
        var del = Item("Delete quotation", "\uE74D", (_, _) => { if (_vm.DeleteCommand.CanExecute(null)) _vm.DeleteCommand.Execute(null); }, _vm.DeleteCommand.CanExecute(null));
        del.SetResourceReference(ForegroundProperty, "ShellRed");
        m.Items.Add(del);
        m.IsOpen = true;
    }

    /// <summary>v0.7.3 Print (only after saving): the pages through the Windows print dialog.</summary>
    private async void OnPrint(object sender, RoutedEventArgs e)
    {
        var pages = await PagesForExportAsync();
        if (pages == null || _vm == null) return;
        var dlg = new PrintDialog();
        if (dlg.ShowDialog() != true) return;
        try
        {
            var doc = new System.Windows.Documents.FixedDocument();
            foreach (var p in pages)
            {
                var fp = new System.Windows.Documents.FixedPage { Width = QuoteRenderer.A4W, Height = QuoteRenderer.A4H };
                fp.Children.Add(p);
                var pc = new System.Windows.Documents.PageContent();
                ((System.Windows.Markup.IAddChild)pc).AddChild(fp);
                doc.Pages.Add(pc);
            }
            dlg.PrintDocument(doc.DocumentPaginator, _vm.FileBaseName);
            _vm.Status = "✔  Sent to the printer.";
            MemoryTrim.AfterBigWork();
        }
        catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), "The quotation could not be printed: " + ex.Message, AppInfo.ProductName); }
    }

    /// <summary>v0.7.3 WhatsApp: page 1 goes to the clipboard as a picture and WhatsApp opens for the customer's number.</summary>
    private void OnWhatsApp(object sender, RoutedEventArgs e)
    {
        if (_vm == null || _pages.Count == 0) return;
        try { Clipboard.SetImage(QuoteRenderer.Render(_pages[0], 150)); }
        catch (Exception ex) { _vm.Status = "The clipboard is busy - try again. " + ex.Message; return; }
        var phone = WhatsAppNumber(_vm.Phone);
        var app = phone.Length > 0 ? $"whatsapp://send?phone={phone}" : "whatsapp://";
        var web = phone.Length > 0 ? $"https://wa.me/{phone}" : "https://web.whatsapp.com/";
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(app) { UseShellExecute = true }); }
        catch (Exception)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(web) { UseShellExecute = true }); }
            catch (Exception ex) { _vm.Status = "WhatsApp could not be opened: " + ex.Message; return; }
        }
        _vm.Status = "✔  Page 1 is copied - paste it in the WhatsApp chat (Ctrl+V).";
    }

    /// <summary>"077 123 4567" → "94771234567" (Sri Lanka numbers get 94; others are used as typed).</summary>
    internal static string WhatsAppNumber(string phone)
    {
        var d = new string(phone.Where(char.IsDigit).ToArray());
        if (d.Length == 10 && d.StartsWith('0')) return "94" + d[1..];
        if (d.Length == 9 && d[0] == '7') return "94" + d;
        return d.Length >= 9 ? d : "";
    }

    /// <summary>v0.6: the pages large (in the PromoSys viewer).</summary>
    private void OnFullSize(object sender, RoutedEventArgs e)
    {
        if (_vm == null || _pages.Count == 0) return;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            var dir = Path.Combine(Path.GetTempPath(), "PromoSys", "quote-preview");
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.GetFiles(dir, "*.png")) { try { File.Delete(old); } catch { } }
            var files = QuoteRenderer.WritePng(Path.Combine(dir, $"{_vm.FileBaseName}-{DateTime.Now:HHmmss}.png"), _pages, 170);
            Mouse.OverrideCursor = null;
            FileViewerWindow.OpenMany(files.Select(f => ViewerFile.Local(f)).ToList());
        }
        catch (Exception ex) { Mouse.OverrideCursor = null; _vm.Status = "The preview could not be opened: " + ex.Message; }
    }

    private void OnPagesClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) OnFullSize(sender, e);
    }

    private void OnChatKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        e.Handled = true;
        if (_vm?.SendCommand.CanExecute(null) == true) _vm.SendCommand.Execute(null);
    }

    /// <summary>v0.6.5 small screens: smaller minimum widths for the editor and the preview.</summary>
    private void OnLayoutSize(object sender, SizeChangedEventArgs e) => ApplyLayout(e.NewSize.Width);

    /// <summary>
    /// v0.7.4 two columns (the list became Quotation History): wide screens share the width about evenly; square (5:4, 1280 x 1024)
    /// and 4:3 screens (1024 x 768) give the editor more, so the item rows never get cut.
    /// </summary>
    internal void ApplyLayout(double w)
    {
        if (w >= 1400) { EditCol.Width = new GridLength(1.1, GridUnitType.Star); PreviewCol.Width = new GridLength(1, GridUnitType.Star); EditCol.MinWidth = 460; PreviewCol.MinWidth = 460; }
        else if (w >= 1100) { EditCol.Width = new GridLength(1.2, GridUnitType.Star); PreviewCol.Width = new GridLength(1, GridUnitType.Star); EditCol.MinWidth = 440; PreviewCol.MinWidth = 320; }
        else if (w >= 820) { EditCol.Width = new GridLength(1.45, GridUnitType.Star); PreviewCol.Width = new GridLength(1, GridUnitType.Star); EditCol.MinWidth = 420; PreviewCol.MinWidth = 220; }
        else { EditCol.Width = new GridLength(1, GridUnitType.Star); PreviewCol.Width = new GridLength(0.55, GridUnitType.Star); EditCol.MinWidth = 380; PreviewCol.MinWidth = 140; }
    }

    // ---------------------------------------------------------------- v0.7.4 keys: Ctrl+S save · Ctrl+N new · Ctrl+P print (saved) · Ctrl+H history
    private void OnKeys(object sender, KeyEventArgs e)
    {
        if (_vm == null || (Keyboard.Modifiers & ModifierKeys.Control) == 0 || (Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;
        switch (e.Key)
        {
            case Key.S when _vm.IsEditing: if (_vm.SaveCommand.CanExecute(null)) _vm.SaveCommand.Execute(null); e.Handled = true; break;
            case Key.N: if (_vm.NewCommand.CanExecute(null)) _vm.NewCommand.Execute(null); e.Handled = true; break;
            case Key.P when _vm.IsLocked: OnPrint(this, new RoutedEventArgs()); e.Handled = true; break;
            case Key.H: _vm.IsHistoryOpen = !_vm.IsHistoryOpen; e.Handled = true; break;
        }
    }
}
