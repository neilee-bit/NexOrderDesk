using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.6.9 right-click menu on an order in Payment Management (cards, lists, payments to verify, history):
/// Payments…, Order details &amp; PAYS, Order sheet, Payment terms (as the customer / advance / pay after the job / sample),
/// Copy order number. Usage on the item's root element:  h:PayMenu.Order="True"  (DataContext: an item with Row = PayOrderRow
/// or PaymentRow).
/// </summary>
public static class PayMenu
{
    /// <summary>Set by the main window: opens the order (true = on its PAYS side).</summary>
    public static Func<string, bool, Task>? OpenOrder { get; set; }
    /// <summary>Raised after the payment terms of an order changed (lists refresh).</summary>
    public static event Action<string>? TermsChanged;

    public static readonly DependencyProperty OrderProperty = DependencyProperty.RegisterAttached(
        "Order", typeof(bool), typeof(PayMenu), new PropertyMetadata(false, OnChanged));
    public static bool GetOrder(DependencyObject d) => (bool)d.GetValue(OrderProperty);
    public static void SetOrder(DependencyObject d, bool v) => d.SetValue(OrderProperty, v);

    /// <summary>Who may change payment terms (also checked online).</summary>
    public static bool CanSetTerms => AppSession.User is { Active: true } u && (u.IsAdmin || u.CanFinanceCheck || u.Department == Workflow.OwnerDept || AppSession.CanUseClerk);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || e.NewValue is not true) return;
        fe.ContextMenu = new ContextMenu();                   // filled when it opens (the line may be reused for another order)
        fe.ContextMenuOpening += (_, args) =>
        {
            var info = Info(fe.DataContext);
            if (info == null) { args.Handled = true; return; }
            fe.ContextMenu = Build(info.Value);
        };
    }

    private readonly record struct OrderInfo(string Id, string Number, string Title, string Terms, bool TermsSet);

    private static OrderInfo? Info(object? dc)
    {
        var row = dc?.GetType().GetProperty("Row")?.GetValue(dc);
        return row switch
        {
            PayOrderRow o => new OrderInfo(o.Id, o.OrderNumber, $"{(o.OrderNumber.Length > 0 ? "#" + o.OrderNumber + "  ·  " : "")}{(o.OrderName.Length > 0 ? o.OrderName : o.OrderTypeName)}  ·  {o.Customer}", o.Terms, o.TermsSet),
            PaymentRow p => new OrderInfo(p.OrderId, p.OrderNumber, $"{(p.OrderNumber.Length > 0 ? "#" + p.OrderNumber + "  ·  " : "")}{p.OrderName}  ·  {p.Customer}", "", false),
            _ => null
        };
    }

    private static ContextMenu Build(OrderInfo o)
    {
        var m = new ContextMenu();
        MenuItem Item(string header, string icon, Action click, string? tip = null)
        {
            var i = new MenuItem { Header = header, ToolTip = tip,
                Icon = new TextBlock { Text = icon, FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13 } };
            i.Click += (_, _) => click();
            return i;
        }
        m.Items.Add(Item("Payments…", "", () =>
        {
            Views.PaymentsWindow.ShowFor(Application.Current.MainWindow, o.Id, o.Title);
        }, "Add, check, edit or delete the payments of this order"));
        // v0.6.14 an invoice on the quotation letterheads (Finance / Admin) - no payment is added
        if (ViewModels.InvoiceEditorViewModel.CanIssue)
            m.Items.Add(Item("Generate invoice…", "\uE8A5", () => Views.InvoiceWindow.Show(Application.Current.MainWindow, o.Id),
                "Make the invoice of this order on the Pro / Iro letterhead (preview, PDF, print) - it does not add a payment"));
        m.Items.Add(Item("Order details & PAYS", "", () => { if (OpenOrder != null) _ = OpenOrder(o.Id, true); },
            "Open the order on its PAYS side: unit prices, totals, payment sheet"));
        m.Items.Add(Item("Order sheet", "", () => { if (OpenOrder != null) _ = OpenOrder(o.Id, false); }, "Open the order sheet (sizes, pictures, details)"));
        if (CanSetTerms)
        {
            m.Items.Add(new Separator());
            var terms = new MenuItem { Header = "Payment terms",
                Icon = new TextBlock { Text = "", FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13 } };
            foreach (var (key, text, tip) in new[]
            {
                ("", "As the customer", "The customer's own terms (Customers)"),
                ("advance", "Advance", "An advance before production, the rest by delivery"),
                ("credit", "Pay after the job", "No advance - pays when the job is done (dealers: cut & print, print & press)"),
                ("sample", "Sample (nothing owed)", "Free or token payment - no balance to collect"),
            })
            {
                var t = new MenuItem { Header = text, ToolTip = tip, IsCheckable = true, IsChecked = o.TermsSet ? o.Terms == key : key == "" };
                var k = key;
                t.Click += async (_, _) => await SetTermsAsync(o, k, text);
                terms.Items.Add(t);
            }
            m.Items.Add(terms);
        }
        if (o.Number.Length > 0)
        {
            m.Items.Add(new Separator());
            m.Items.Add(Item("Copy order number", "", () => { try { Clipboard.SetText(o.Number); } catch { /* clipboard busy */ } }));
        }
        return m;
    }

    private static async Task SetTermsAsync(OrderInfo o, string terms, string text)
    {
        try
        {
            await PromoApi.Instance.SetOrderTermsAsync(o.Id, terms);
            TermsChanged?.Invoke(o.Id);
            Views.PaymentsWindow.RaiseChanged(o.Id);
        }
        catch (CloudException ex)
        {
            MessageBox.Show(Application.Current.MainWindow, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
