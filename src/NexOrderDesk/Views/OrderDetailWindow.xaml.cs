using System.Windows;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>One order's complete progress history: every section with the date and time it was completed, PDFs, events.</summary>
public partial class OrderDetailWindow : Window
{
    private OrderDetailWindow(OrderDetailViewModel vm)
    {
        InitializeComponent();
        NexOrderDesk.Core.WindowFrame.Attach(this);
        DataContext = vm;
        Title = $"Order #{vm.OrderNumber} - {AppInfo.Title}";
    }

    public static void Open(OrderDetailViewModel vm)
    {
        var w = new OrderDetailWindow(vm);
        var owner = Application.Current.MainWindow;
        if (owner != null && owner.IsVisible) w.Owner = owner; else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.Loaded += async (_, _) => await vm.LoadAsync();
        w.Show();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
