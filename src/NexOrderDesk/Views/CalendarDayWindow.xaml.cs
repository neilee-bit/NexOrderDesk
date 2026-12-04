using System.Windows;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>An order to deliver on a calendar day, with the notes of the sections.</summary>
public sealed class DayOrderLine
{
    public DayOrderLine(ProgressItem i, List<OrderNoteRow> notes) { Item = i; Notes = notes; }
    public ProgressItem Item { get; }
    public List<OrderNoteRow> Notes { get; }
    public string Number => "#" + Item.OrderNumber;
    public string Name => Item.OrderName;
    public string Customer => Item.Customer;
    public string Holder => Item.Row.IsCompleted ? "Completed" : Item.CurrentStageFull;
}

/// <summary>v0.6 calendar: double-click a day → its deliveries, the section that holds each order, notes on delays.</summary>
public partial class CalendarDayWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly DateTime _day;

    private CalendarDayWindow(MainViewModel vm, DateTime day)
    {
        _vm = vm; _day = day;
        InitializeComponent();
        WindowFrame.Attach(this);
        Title = "Deliveries " + day.ToString("dd MMM yyyy");
        TitleText.Text = day.ToString("dddd, d MMMM yyyy");
        Loaded += async (_, _) => await LoadAsync();
    }

    public static void Show(MainViewModel vm, DateTime day)
    {
        var w = new CalendarDayWindow(vm, day) { Owner = Application.Current.MainWindow };
        w.Show();
    }

    private async Task LoadAsync()
    {
        var items = _vm.Calendar.OrdersOn(_day);
        var notes = new List<OrderNoteRow>();
        if (AppSession.IsOnline && items.Count > 0)
        {
            try { notes = await PromoApi.Instance.RecentOrderNotesAsync(500); } catch (CloudException) { }
        }
        var lines = items.Select(i => new DayOrderLine(i, notes.Where(n => n.OrderId == i.Id).Take(4).ToList())).ToList();
        List.ItemsSource = lines;
        int open = items.Count(i => !i.Row.IsCompleted);
        SubText.Text = items.Count == 0 ? "" : $"{items.Count} order(s) to deliver · {open} still in production" + (_day < DateTime.Today && open > 0 ? " · LATE" : "");
        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnView(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is DayOrderLine l) _ = _vm.ViewOrderAsync(l.Item.Row);
    }

    private async void OnNote(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not DayOrderLine l) return;
        var text = PromptWindow.Ask(this, $"Note on #{l.Item.OrderNumber}", "Why does the order wait / what is missing? Everyone sees it with the order.", "", multiline: true, okText: "Save note");
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            var stage = AppSession.User?.StagePermissions.FirstOrDefault(s => l.Item.Row.Stages.Contains(s)) ?? l.Item.Row.CurrentStage ?? "";
            await PromoApi.Instance.AddOrderNoteAsync(l.Item.Id, stage, text.Trim());
            await LoadAsync();
        }
        catch (CloudException ex) { MessageBox.Show(this, ex.Message, AppInfo.ProductName); }
    }
}
