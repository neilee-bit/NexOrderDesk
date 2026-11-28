using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views.Sections;

/// <summary>
/// Advance payment sheet (Marketing). Pictures dropped on the workspace become movable pictures (handled by the workspace);
/// any other file - PDFs, documents, receipts - dropped anywhere on the sheet becomes an attachment.
/// </summary>
public partial class AdvanceSheetView : UserControl
{
    public AdvanceSheetView() { InitializeComponent(); }

    private OrderViewModel? Order => DataContext as OrderViewModel;

    private static string[] NonPictureFiles(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files
            ? files.Where(f => !ImageLoader.IsImageFile(f)).ToArray()
            : Array.Empty<string>();

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (Order?.FinanceEditable != true || NonPictureFiles(e).Length == 0) return;   // pictures: the workspace decides
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        var files = NonPictureFiles(e);
        if (Order?.FinanceEditable != true || files.Length == 0) return;
        Order.AddAttachments(files);
        e.Handled = true;
    }
}
