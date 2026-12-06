using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>One order line of the Orders overview.</summary>
public sealed class OverviewItem
{
    private static readonly Brush Red = Frozen("#FF7B72"), Amber = Frozen("#F5B841");
    public OverviewItem(OrderRow r, bool canCopy) { Row = r; CanCopy = canCopy && r.Status == "approved"; }
    public OrderRow Row { get; }
    public bool CanCopy { get; }
    public string Number => Row.OrderNumber.Length > 0 ? "#" + Row.OrderNumber : "—";
    public string Name => Row.OrderName.Length > 0 ? Row.OrderName : Row.OrderTypeName;
    public string Sub => string.Join("  ·  ", new[] { Row.Customer, Row.OrderTypeName, Row.CreatedAt.ToLocalTime().ToString("dd MMM") }.Where(x => x.Length > 0));
    public bool IsOverdue => Row.Status == "approved" && !Row.IsCompleted && Row.DeliveryDate is { } d && d.Date < DateTime.Today;
    public string DeliveryText => Row.DeliveryDate is { } d ? d.ToString("dd MMM yyyy") : "no date";
    public Brush DeliveryBrush => IsOverdue ? Red : Row.DeliveryDate is { } d && d.Date <= DateTime.Today.AddDays(2) && !Row.IsCompleted ? Amber
        : (Brush)Application.Current.FindResource("ShellMuted");
    public string Kind => Row.Status switch
    {
        "approved" => Row.IsCompleted ? "completed" : "production",
        "submitted" => "waiting",
        "declined" => "declined",
        _ => "other"
    };
    public string StatusText => Row.Status switch
    {
        "approved" => Row.IsCompleted ? "Completed" : Workflow.NameOf(Row.CurrentStage) is { Length: > 0 } s ? s : "In production",
        "submitted" => Row.FinanceStatus == "pending" ? "At Finance" : "Waiting approval",
        "declined" => "Declined",
        _ => Row.Status
    };
    public Brush ChipBack => Kind switch
    {
        "completed" => Frozen("#2238B26A"), "waiting" => Frozen("#2258A6FF"), "declined" => Frozen("#22FF7B72"), _ => Frozen("#22FFC914")
    };
    public Brush ChipFore => Kind switch
    {
        "completed" => Frozen("#3FB950"), "waiting" => Frozen("#58A6FF"), "declined" => Red, _ => (Brush)Application.Current.FindResource("BrandText")
    };
    public bool Matches(string q) => q.Length == 0 || Row.OrderNumber.Contains(q, StringComparison.OrdinalIgnoreCase)
        || Row.OrderName.Contains(q, StringComparison.OrdinalIgnoreCase) || Row.Customer.Contains(q, StringComparison.OrdinalIgnoreCase)
        || Row.OrderTypeName.Contains(q, StringComparison.OrdinalIgnoreCase);
    private static Brush Frozen(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
}

/// <summary>v0.6: the Orders shortcut card on Home.</summary>
public partial class OrdersOverviewWindow : Window
{
    private readonly Page _page;

    public sealed class Page : ObservableObject
    {
        private List<OverviewItem> _all = new();
        private string _search = "", _filter = "all";
        public ObservableCollection<OverviewItem> Items { get; } = new();
        public string Search { get => _search; set { if (Set(ref _search, value ?? "")) Fill(); } }
        public string Filter { get => _filter; set { if (Set(ref _filter, value ?? "all")) Fill(); } }
        public int Today => _all.Count(i => i.Row.CreatedAt.ToLocalTime().Date == DateTime.Today);
        public int Week => _all.Count(i => i.Row.CreatedAt.ToLocalTime().Date >= DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7)));
        public int InProduction => _all.Count(i => i.Kind == "production");
        public int Waiting => _all.Count(i => i.Kind == "waiting");
        public int Overdue => _all.Count(i => i.IsOverdue);
        public string CountText => $"{Items.Count} orders";
        public bool IsEmpty => Items.Count == 0;

        public void Load(IEnumerable<OrderRow> rows, bool canCopy)
        {
            // v0.6.3: declined orders are not part of the orders
            _all = rows.Where(r => r.Status is not ("draft" or "declined")).OrderByDescending(r => r.CreatedAt).Select(r => new OverviewItem(r, canCopy)).ToList();
            Fill();
            foreach (var n in new[] { nameof(Today), nameof(Week), nameof(InProduction), nameof(Waiting), nameof(Overdue) }) OnPropertyChanged(n);
        }

        private void Fill()
        {
            var q = _search.Trim();
            Items.Clear();
            foreach (var i in _all.Where(i => (_filter == "all" || i.Kind == _filter) && i.Matches(q))) Items.Add(i);
            OnPropertyChanged(nameof(CountText)); OnPropertyChanged(nameof(IsEmpty));
        }
    }

    private readonly MainViewModel _vm;

    private OrdersOverviewWindow(MainViewModel vm)
    {
        InitializeComponent();
        WindowFrame.Attach(this);
        _vm = vm;
        _page = new Page();
        DataContext = _page;
        _page.Load(vm.RecentOrders, vm.CanSeeSheets);
        if (vm.RecentOrders.Count == 0) Loaded += async (_, _) => await ReloadAsync();
    }

    public static void Show(MainViewModel vm)
    {
        var w = new OrdersOverviewWindow(vm) { Owner = Application.Current.MainWindow };
        w.Show();
    }

    private async Task ReloadAsync()
    {
        try
        {
            if (!AppSession.IsOnline) return;
            var rows = await PromoApi.Instance.OrdersSinceAsync(DateTimeOffset.Now.AddDays(-31), 2000);
            _page.Load(rows, _vm.CanSeeSheets);
        }
        catch (CloudException ex) { MessageBox.Show(this, ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await ReloadAsync();
    private void OnFilter(object sender, RoutedEventArgs e) { if (sender is RadioButton { Tag: string t } && _page != null) _page.Filter = t; }
    private void OnView(object sender, RoutedEventArgs e) { if (sender is FrameworkElement { Tag: OverviewItem i }) _ = _vm.ViewOrderAsync(i.Row); }
    private void OnDouble(object sender, System.Windows.Input.MouseButtonEventArgs e) { if (List.SelectedItem is OverviewItem i) _ = _vm.ViewOrderAsync(i.Row); }

    private async void OnAdditional(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: OverviewItem i }) return;
        var r = MessageBox.Show(this, $"Make an additional quantity order from #{i.Row.OrderNumber} ({i.Name})?\n\nA new sheet opens with the same details and pictures, " +
                                      "but every size quantity is empty. It is processed as a new order with a new order number.",
            "Additional quantity", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (r != MessageBoxResult.OK) return;
        await _vm.AdditionalQuantityAsync(i.Row.Id);
        Close();
    }
}
