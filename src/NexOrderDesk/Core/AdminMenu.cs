using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.3: right-click menu on an order in any list - only for the Admin: "Delete order…" (other users get no menu at all).
/// Usage on the item's root element:  h:AdminMenu.DeleteOrder="True"  (its DataContext has a Row property: OrderRow).
/// </summary>
public static class AdminMenu
{
    /// <summary>Set by the main window: deletes the order (asks first).</summary>
    public static Func<OrderRow, Task>? DeleteRequested { get; set; }

    public static readonly DependencyProperty DeleteOrderProperty = DependencyProperty.RegisterAttached(
        "DeleteOrder", typeof(bool), typeof(AdminMenu), new PropertyMetadata(false, OnChanged));
    public static bool GetDeleteOrder(DependencyObject d) => (bool)d.GetValue(DeleteOrderProperty);
    public static void SetDeleteOrder(DependencyObject d, bool v) => d.SetValue(DeleteOrderProperty, v);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || e.NewValue is not true) return;
        fe.ContextMenuOpening += (_, args) =>
        {
            if (!CanDelete || RowOf(fe.DataContext) == null) { args.Handled = true; return; }
        };
        if (!CanDelete) return;
        var item = new MenuItem { Header = "Delete order…", FontWeight = FontWeights.SemiBold,
                                  ToolTip = "Delete order (Admin / Vice-Admin)" };
        item.SetResourceReference(Control.ForegroundProperty, "ShellRed");
        item.Click += async (_, _) =>
        {
            if (RowOf(fe.DataContext) is { } row && DeleteRequested != null) await DeleteRequested(row);
        };
        fe.ContextMenu = new ContextMenu { Items = { item } };
    }

    /// <summary>1.0.3 the Admin and a Vice-Admin delete orders.</summary>
    private static bool CanDelete => AppSession.User?.CanDeleteOrders == true;

    private static OrderRow? RowOf(object? dc) => dc switch
    {
        OrderRow r => r,
        _ => dc?.GetType().GetProperty("Row")?.GetValue(dc) as OrderRow
    };
}
