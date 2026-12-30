using System.Windows;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>v0.6: an order as the PromoSys sheet (read-only) for people without the Order Sheets section.</summary>
public partial class OrderSheetWindow : Window
{
    private readonly OrderViewModel _o;
    private readonly OrderRow _row;

    private OrderSheetWindow(OrderViewModel o, OrderRow row)
    {
        _o = o; _row = row;
        InitializeComponent();
        WindowFrame.Attach(this);
        DataContext = o;
        Title = $"Order #{row.OrderNumber} - {row.OrderName}";
        TitleText.Text = $"#{row.OrderNumber}  {row.OrderName}";
        SubText.Text = string.Join("  ·  ", new[] { row.Customer, row.OrderTypeName, row.DeliveryDate is { } d ? "Delivery " + d.ToString("dd MMM yyyy") : "" }.Where(x => x.Length > 0));
        PdfButton.Visibility = row.PdfPath is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        ThemeService.Apply(o.AccentHex);
        Closed += (_, _) => _o.Detach();
    }

    public static void Show(OrderViewModel o, OrderRow row)
    {
        var w = new OrderSheetWindow(o, row);
        if (Application.Current.MainWindow is { IsVisible: true } m && m != w) w.Owner = m;
        w.Show();
    }

    // ---------------------------------------------------------------- 1.0.4 Approvals: the order, its back and PAYS, Approve / Decline
    private Func<bool, string, Task<bool>>? _decide;

    /// <summary>Opens the order for the approver: the sheet, the back and PAYS in one window; Approve / Decline answer it here.</summary>
    public static OrderSheetWindow ShowForApproval(OrderViewModel o, OrderRow row, Func<bool, string, Task<bool>> decide)
    {
        var w = new OrderSheetWindow(o, row) { _decide = decide };
        w.ApprovalBar.Visibility = Visibility.Visible;
        w.ViewBar.Visibility = Visibility.Collapsed;
        w.ApprovalStatus.Text = $"Waiting for your approval · approved by {(row.ApprovedByName is { Length: > 0 } n ? n : "the Order Clerk")}"
                                + (row.CreatedByName.Length > 0 ? $" · sent by {row.CreatedByName}" : "");
        w.ApprovalStatus.Visibility = Visibility.Visible;
        w.PaysTab.Visibility = o.HasFinance || o.ShowFinance || o.Payments.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        w.Title = $"Approve order #{row.OrderNumber} - {row.OrderName}";
        if (Application.Current.MainWindow is { IsVisible: true } m && m != w) w.Owner = m;
        w.Show();
        return w;
    }

    internal void OnSheetTab(object? sender, RoutedEventArgs? e) { _o.IsAdvanceSide = false; _o.IsBackSide = false; }
    internal void OnBackTab(object? sender, RoutedEventArgs? e) { _o.IsAdvanceSide = false; _o.IsBackSide = true; }
    internal void OnPaysTab(object? sender, RoutedEventArgs? e) => _o.IsAdvanceSide = true;

    private async void OnApprove(object sender, RoutedEventArgs e)
    {
        if (_decide == null) return;
        ApproveButton.IsEnabled = DeclineButton.IsEnabled = false;
        if (await _decide(true, "")) Close(); else ApproveButton.IsEnabled = DeclineButton.IsEnabled = true;
    }

    private async void OnDecline(object sender, RoutedEventArgs e)
    {
        if (_decide == null) return;
        var note = PromptWindow.Ask(this, "Decline order", $"Why is order #{_row.OrderNumber} not approved? It goes back with your note.", "", multiline: true, okText: "Decline");
        if (note == null) return;
        if (note.Trim().Length == 0) { MessageBox.Show(this, "Please write why, so the order can be corrected.", "Decline order"); return; }
        ApproveButton.IsEnabled = DeclineButton.IsEnabled = false;
        if (await _decide(false, note.Trim())) Close(); else ApproveButton.IsEnabled = DeclineButton.IsEnabled = true;
    }

    /// <summary>For the self-test.</summary>
    internal bool IsApprovalView => ApprovalBar.Visibility == Visibility.Visible;

    private void OnPdf(object sender, RoutedEventArgs e) => OrderViewWindow.Show(_row);
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
