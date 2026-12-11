using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>v0.6.14 Financial reports: the table's columns follow the chosen report; Print and Export to Excel.</summary>
public partial class FinancialReportsView : UserControl
{
    private FinancialReportsViewModel? _vm;

    public FinancialReportsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.ColumnsChanged -= BuildColumns;
            _vm = DataContext as FinancialReportsViewModel;
            if (_vm != null) { _vm.ColumnsChanged += BuildColumns; BuildColumns(); }
        };
    }

    private void BuildColumns()
    {
        if (_vm == null) return;
        Table.Columns.Clear();
        foreach (var c in _vm.Columns)
        {
            var col = new DataGridTextColumn
            {
                Header = c.Header, Binding = new Binding(c.Path), SortMemberPath = c.Sort ?? c.Path,
                Width = c.Width >= 2 ? new DataGridLength(c.Width, DataGridLengthUnitType.Star) : new DataGridLength(1, DataGridLengthUnitType.Auto),
                MinWidth = c.Width >= 2 ? 150 : c.IsRight ? 96 : 80,
                ElementStyle = (Style)Resources[c.IsRight ? "CellNum" : "CellText"],
            };
            if (c.IsRight) col.HeaderStyle = (Style)Resources["ReportHeadRight"];
            if (c.Header is "Balance" or "Outstanding Balance") col.ElementStyle = (Style)Resources["CellOutstanding"];
            Table.Columns.Add(col);
        }
    }

    private void OnLineMenu(object sender, RoutedEventArgs e)
    {
        if (_vm != null && sender is FrameworkElement fe) OptionsMenu.Show(fe, _vm.LineChoices.ToArray(), _vm.LineFilter, k => _vm.LineFilter = k);
    }

    private void OnStatusMenu(object sender, RoutedEventArgs e)
    {
        if (_vm != null && sender is FrameworkElement fe) OptionsMenu.Show(fe, _vm.StatusChoices, _vm.StatusFilter, k => _vm.StatusFilter = k);
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm != null && Table.SelectedItem is { } item) _vm.OpenCommand.Execute(item);
    }

    /// <summary>The rows in the order shown (after sorting by a column).</summary>
    private List<object> ShownLines() => Table.Items.Cast<object>().ToList();

    private void OnExcel(object sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        if (_vm.Lines.Count == 0) { MessageBox.Show(Window.GetWindow(this), "There is nothing in this report yet - press Generate first.", AppInfo.ProductName); return; }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = $"{_vm.ReportTitle} {DateTime.Today:yyyy-MM-dd}.xlsx".Replace("&", "and"),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            _vm.WriteExcel(dlg.FileName);
            if (MessageBox.Show(Window.GetWindow(this), $"Saved:\n{dlg.FileName}\n\nOpen it now?", AppInfo.ProductName, MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), "The Excel file could not be saved: " + ex.Message, AppInfo.ProductName); }
    }

    private void OnPrint(object sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        if (_vm.Lines.Count == 0) { MessageBox.Show(Window.GetWindow(this), "There is nothing in this report yet - press Generate first.", AppInfo.ProductName); return; }
        try
        {
            var pd = new PrintDialog();
            try
            {
                pd.PrintTicket.PageMediaSize = new System.Printing.PageMediaSize(System.Printing.PageMediaSizeName.ISOA4);
                pd.PrintTicket.PageOrientation = _vm.Columns.Count > 7 ? System.Printing.PageOrientation.Landscape : System.Printing.PageOrientation.Portrait;
            }
            catch { }
            if (pd.ShowDialog() != true) return;
            var doc = BuildDocument(_vm, ShownLines(), pd.PrintableAreaWidth, pd.PrintableAreaHeight);
            pd.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, _vm.ReportTitle);
        }
        catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), "Could not print: " + ex.Message, AppInfo.ProductName); }
    }

    /// <summary>The printed report: company, title, period, the table with a dark heading row, shaded rows and the totals.</summary>
    internal static FlowDocument BuildDocument(FinancialReportsViewModel vm, IReadOnlyList<object> lines, double width, double height)
    {
        var ink = new SolidColorBrush(Color.FromRgb(0x1E, 0x25, 0x30));
        var navy = new SolidColorBrush(Color.FromRgb(0x1F, 0x2A, 0x44));
        var band = new SolidColorBrush(Color.FromRgb(0xF3, 0xF6, 0xFA));
        var doc = new FlowDocument
        {
            PageWidth = width, PageHeight = height, ColumnWidth = width, PagePadding = new Thickness(36, 32, 36, 32),
            FontFamily = new FontFamily("Segoe UI"), FontSize = 9.5, Foreground = ink, Background = Brushes.White,
        };
        doc.Blocks.Add(new Paragraph(new Run(XlsxWriter.Company)) { FontSize = 15, FontWeight = FontWeights.Bold, Foreground = navy, Margin = new Thickness(0) });
        doc.Blocks.Add(new Paragraph(new Run(vm.ReportTitle)) { FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0) });
        doc.Blocks.Add(new Paragraph(new Run(vm.Subtitle)) { FontSize = 8.5, Foreground = Brushes.DimGray, Margin = new Thickness(0, 2, 0, 10) });
        var t = new Table { CellSpacing = 0, BorderBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0xDE, 0xE6)), BorderThickness = new Thickness(0.5) };
        foreach (var c in vm.Columns) t.Columns.Add(new TableColumn { Width = new GridLength(c.Width >= 2 ? c.Width : 1, GridUnitType.Star) });
        var head = new TableRowGroup();
        var hr = new TableRow { Background = navy };
        foreach (var c in vm.Columns)
            hr.Cells.Add(new TableCell(new Paragraph(new Run(c.Header)) { TextAlignment = c.IsRight ? TextAlignment.Right : TextAlignment.Left })
                         { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, Padding = new Thickness(4, 4, 4, 4) });
        head.Rows.Add(hr);
        t.RowGroups.Add(head);
        var body = new TableRowGroup();
        int i = 0;
        foreach (var l in lines)
        {
            var row = new TableRow { Background = i++ % 2 == 1 ? band : Brushes.White };
            foreach (var c in vm.Columns)
            {
                var text = l.GetType().GetProperty(c.Path)?.GetValue(l)?.ToString() ?? "";
                row.Cells.Add(new TableCell(new Paragraph(new Run(text)) { TextAlignment = c.IsRight ? TextAlignment.Right : TextAlignment.Left })
                              { Padding = new Thickness(4, 2.5, 4, 2.5), BorderBrush = new SolidColorBrush(Color.FromRgb(0xE3, 0xE7, 0xEE)), BorderThickness = new Thickness(0, 0, 0, 0.5) });
            }
            body.Rows.Add(row);
        }
        t.RowGroups.Add(body);
        doc.Blocks.Add(t);
        doc.Blocks.Add(new Paragraph(new Run(vm.TotalsText)) { FontWeight = FontWeights.Bold, FontSize = 10.5, Margin = new Thickness(0, 10, 0, 0) });
        return doc;
    }
}
