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

    private void OnPdf(object sender, RoutedEventArgs e) => OrderViewWindow.Show(_row);
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
