using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>v0.6.13 one day's production overview (Calendar section panel and the day window).</summary>
public partial class BbDayPanel : UserControl
{
    public BbDayPanel() { InitializeComponent(); }
}

/// <summary>v0.6.13 a calendar day's department breakdown in its own window (Home: click a day).</summary>
public sealed class BuildBrainDayWindow : Window
{
    private BuildBrainDayWindow(BbDayViewModel vm)
    {
        Title = vm.Date.ToString("dddd d MMMM") + " - Production overview";
        Width = 560; Height = 760; MinWidth = 420; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "ShellBg");
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        Content = new BbDayPanel { DataContext = vm, Margin = new Thickness(20, 16, 14, 16) };
    }

    /// <summary>For the self-test: the panel of a day.</summary>
    internal static BuildBrainDayWindow ForTest(BbDayViewModel vm) => new(vm);

    public static void Show(Window? owner, BbDayViewModel vm)
    {
        var w = new BuildBrainDayWindow(vm) { Owner = owner };
        w.Show();
    }
}
