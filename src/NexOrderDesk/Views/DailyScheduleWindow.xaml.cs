using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Microsoft.Win32;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>1.0 the daily production schedule (Order progress → Daily schedule): print it or save it as PDF.</summary>
public partial class DailyScheduleWindow : Window
{
    private readonly DailyScheduleViewModel _vm;

    public DailyScheduleWindow(DailyScheduleViewModel vm, bool load = true)
    {
        InitializeComponent();
        WindowFrame.Attach(this);
        DataContext = _vm = vm;
        if (load) Loaded += async (_, _) => await _vm.LoadAsync();
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key == Key.P) { e.Handled = true; OnPrint(this, new RoutedEventArgs()); }
            else if (e.Key == Key.S) { e.Handled = true; OnPdf(this, new RoutedEventArgs()); }
        };
    }

    public static void Open(Window? owner, Action? completed = null)
    {
        var vm = new DailyScheduleViewModel();
        var w = new DailyScheduleWindow(vm);
        // 1.0.1 Complete asks first (it moves the order to Completed for everyone)
        vm.Confirm = l => MessageBox.Show(w, $"Complete order #{l.Row.OrderNumber} {l.Row.OrderName}?\n\nEvery section left is marked done and the order moves to Order progress → Completed.",
                                          "Complete order", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        if (completed != null) vm.Completed += completed;
        if (owner is { IsVisible: true }) w.Owner = owner;
        w.Show();
    }

    private void OnPrint(object sender, RoutedEventArgs e)
    {
        var pages = _vm.PagesForOutput();
        var dlg = new PrintDialog();
        try { dlg.PrintTicket.PageOrientation = _vm.Landscape ? PageOrientation.Landscape : PageOrientation.Portrait; } catch { }
        if (dlg.ShowDialog() != true) return;
        try
        {
            var doc = new FixedDocument();
            foreach (var p in pages)
            {
                var fp = new FixedPage { Width = p.Width, Height = p.Height };
                fp.Children.Add(p);
                var pc = new PageContent();
                ((System.Windows.Markup.IAddChild)pc).AddChild(fp);
                doc.Pages.Add(pc);
            }
            dlg.PrintDocument(doc.DocumentPaginator, _vm.FileBaseName);
            _vm.MarkPrinted();
            _vm.Status = "Sent to the printer.";
            MemoryTrim.AfterBigWork();
        }
        catch (Exception ex) { MessageBox.Show(this, "The schedule could not be printed: " + ex.Message, AppInfo.ProductName); }
    }

    private void OnPdf(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "PDF document|*.pdf", FileName = _vm.FileBaseName + ".pdf",
                                       InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            DailySchedule.WritePdf(dlg.FileName, _vm.PagesForOutput());
            Mouse.OverrideCursor = null;
            _vm.MarkPrinted();
            _vm.Status = "PDF saved: " + Path.GetFileName(dlg.FileName);
            FileViewerWindow.Open(dlg.FileName);
        }
        catch (Exception ex) { Mouse.OverrideCursor = null; MessageBox.Show(this, "The PDF could not be saved: " + ex.Message, AppInfo.ProductName); }
    }
}

/// <summary>1.0 the preview list: the pages are elements themselves, so without this they would skip the template (no scaling to fit).</summary>
public sealed class PagePreviewList : ItemsControl
{
    protected override bool IsItemItsOwnContainerOverride(object item) => false;
}
