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
        // v0.6.9 the designer chosen here or on the Order Progress page
        Action<string, string> onDesigner = async (id, d) => { if (id == vm.Row.Id) await vm.DesignerChangedAsync(d); };
        NexOrderDesk.Core.DesignerMenu.Changed += onDesigner;
        Closed += (_, _) => NexOrderDesk.Core.DesignerMenu.Changed -= onDesigner;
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

    /// <summary>v0.6.9 choose or add the designer of this order.</summary>
    private async void OnDesigner(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && DataContext is OrderDetailViewModel vm && NexOrderDesk.Core.DesignerMenu.CanSet)
            await NexOrderDesk.Core.DesignerMenu.ShowAsync(fe, vm.Row);
    }
}
