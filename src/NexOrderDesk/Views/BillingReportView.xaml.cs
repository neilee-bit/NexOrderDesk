using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>The Customer History / Total Outstanding report table: the columns of the chosen report, sorting by heading.</summary>
public partial class BillingReportView : UserControl
{
    private BillingReportViewModel? _vm;

    public BillingReportView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as BillingReportViewModel);
        Table.Sorting += OnSorting;
        Table.MouseDoubleClick += OnDoubleClick;
        Table.ContextMenu = new ContextMenu();
        Table.ContextMenuOpening += OnMenu;
        Unloaded += (_, _) => Attach(null);
        Loaded += (_, _) => Attach(DataContext as BillingReportViewModel);
    }

    private void Attach(BillingReportViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        if (_vm != null) _vm.PropertyChanged -= OnVmChanged;
        _vm = vm;
        if (_vm != null) { _vm.PropertyChanged += OnVmChanged; ShowColumns(); }
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BillingReportViewModel.Mode) or nameof(BillingReportViewModel.ByCustomer) or nameof(BillingReportViewModel.Sort)
            or nameof(BillingReportViewModel.Descending) or nameof(BillingReportViewModel.Lines))
        {
            ShowColumns();
            // a new list makes the table forget its sort arrow: put it back once the table has the new lines
            Dispatcher.BeginInvoke(ShowColumns, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>The columns of the printed report, with its headings; the arrow on the column it is sorted by.</summary>
    private void ShowColumns()
    {
        if (_vm == null) return;
        bool h = _vm.IsHistory, byCustomer = _vm.ByCustomer;
        void Show(DataGridColumn c, bool on) => c.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        Show(ColPhone, h); Show(ColAdjust, h); Show(ColFinal, h);
        Show(ColLine, !h); Show(ColDate, !h); Show(ColDue, !h);
        ColInvoice.Header = byCustomer ? "Invoices" : h ? "Invoice No" : "Invoice Number";
        ColPaid.Header = h ? "Paid Amount" : "Advanced Amount";
        ColOutstanding.Header = h ? "Outstanding" : "Outstanding Amount";
        ColDate.Header = byCustomer ? "Last Invoice Date" : "Invoice Date";
        ColDue.Header = byCustomer ? "First Due Date" : "Due Date";
        foreach (var c in Table.Columns)
            c.SortDirection = c.SortMemberPath == _vm.Sort.Key ? (_vm.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending) : null;
    }

    private void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;                      // the view model sorts (amounts as numbers, invoice numbers in order)
        _vm?.SortByColumn(e.Column.SortMemberPath);
    }

    /// <summary>v0.6.9 right-click a line: open the customer, receive payment, edit the invoice, the customer statement.</summary>
    private void OnMenu(object sender, ContextMenuEventArgs e)
    {
        if (_vm == null || NexOrderDesk.Core.CopyGuard.VisualOf(e.OriginalSource) is not { } d || ItemsControl.ContainerFromElement(Table, d) is not DataGridRow { Item: BillingLine line })
        { e.Handled = true; return; }
        Table.SelectedItem = line;
        var m = new ContextMenu();
        MenuItem Item(string header, string icon, Action click, bool enabled = true)
        {
            var i = new MenuItem { Header = header, IsEnabled = enabled,
                Icon = new TextBlock { Text = icon, FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13 } };
            i.Click += (_, _) => click();
            return i;
        }
        var vm = _vm;
        m.Items.Add(Item("Open customer", "\uE77B", () => vm.OpenCustomerCommand.Execute(line)));
        if (vm.CanUpdate && line.Source != null)
        {
            m.Items.Add(new Separator());
            m.Items.Add(Item($"Payments of this order…   (outstanding {line.OutstandingText})", "\uE8C7", () => _ = vm.ReceivePaymentAsync(line), line.Source?.OrderId != null));
            if (InvoiceEditorViewModel.CanIssue) m.Items.Add(Item("Invoice of this order…", "\uE8A5", () => _ = vm.EditInvoiceAsync(line), line.Source?.OrderId != null));
        }
        m.Items.Add(new Separator());
        m.Items.Add(Item("Customer statement (Excel)…", "\uE9F9", () => vm.Statement(line)));
        m.Items.Add(Item("Copy invoice number", "\uE8C8", () => { try { Clipboard.SetText(line.InvoiceNo); } catch { } }, line.Source != null));
        Table.ContextMenu = m;
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (NexOrderDesk.Core.CopyGuard.VisualOf(e.OriginalSource) is { } d && ItemsControl.ContainerFromElement(Table, d) is DataGridRow { Item: BillingLine line })
            _vm?.OpenCustomerCommand.Execute(line);
    }
}
