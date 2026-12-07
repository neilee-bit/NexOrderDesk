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

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(Table, d) is DataGridRow { Item: BillingLine line })
            _vm?.OpenCustomerCommand.Execute(line);
    }
}
