using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>A product (order type) with how often it was ordered.</summary>
public sealed class ProductStat
{
    public string Name { get; init; } = "";
    public Brush Accent { get; init; } = Brushes.Gray;
    public int ThisMonth { get; init; }
    public int LastMonth { get; init; }
    public int ThisYear { get; init; }
    public int InProduction { get; init; }
    public string TopCustomer { get; init; } = "";
    public double Share { get; init; }
    public string TrendText => ThisMonth == LastMonth ? "same as last month" : ThisMonth > LastMonth ? $"▲ {ThisMonth - LastMonth} more than last month" : $"▼ {LastMonth - ThisMonth} fewer than last month";
    public Brush TrendBrush => ThisMonth >= LastMonth ? StatusBrushes.Green : StatusBrushes.Red;
    public bool HasTopCustomer => TopCustomer.Length > 0;
}

/// <summary>
/// v0.6 Products: every product (order type) with its orders this month / last month / this year and what is in production,
/// plus the team's price book - prices and product notes the quotation assistant remembers and uses.
/// </summary>
public sealed class ProductsViewModel : ObservableObject
{
    private string _newText = "", _newKind = "price", _status = "";
    private bool _busy;

    public ProductsViewModel()
    {
        AddCommand = new RelayCommand(async _ => await AddAsync(), _ => !_busy && _newText.Trim().Length > 2 && AppSession.IsOnline);
        DeleteCommand = new RelayCommand(async p => { if (p is AgentMemoryRow m) await DeleteAsync(m); });
    }

    public ObservableCollection<ProductStat> Stats { get; } = new();
    public ObservableCollection<AgentMemoryRow> PriceBook { get; } = new();
    public string NewText { get => _newText; set { Set(ref _newText, value ?? ""); CommandManager.InvalidateRequerySuggested(); } }
    public string NewKind { get => _newKind; set => Set(ref _newKind, value ?? "price"); }
    public string Status { get => _status; set => Set(ref _status, value ?? ""); }
    public int OrdersThisMonth => Stats.Sum(s => s.ThisMonth);
    public int ProductCount => Stats.Count;
    public bool HasPriceBook => PriceBook.Count > 0;
    public ICommand AddCommand { get; }
    public ICommand DeleteCommand { get; }
    public static IReadOnlyList<KeyValuePair<string, string>> Kinds { get; } = new[] { new KeyValuePair<string, string>("price", "Price"), new("fact", "Product note"), new("term", "Term") };

    public async Task LoadAsync()
    {
        if (!AppSession.IsOnline) return;
        try
        {
            var today = DateTime.Today;
            var month = new DateTime(today.Year, today.Month, 1);
            var since = new DateTimeOffset(month.AddMonths(-1) < new DateTime(today.Year, 1, 1) ? month.AddMonths(-1) : new DateTime(today.Year, 1, 1));
            var rows = await PromoApi.Instance.OrdersSinceAsync(since, 3000);
            var types = SettingsService.Instance.OrderTypes.ToList();
            int max = 1;
            var list = new List<ProductStat>();
            foreach (var g in rows.GroupBy(r => r.OrderTypeName.Length > 0 ? r.OrderTypeName : "Other"))
            {
                var t = types.FirstOrDefault(x => x.Name.Equals(g.Key, StringComparison.OrdinalIgnoreCase));
                DateTime When(OrderRow r) => (r.SubmittedAt ?? r.CreatedAt).LocalDateTime;
                var top = g.Where(r => r.Customer.Trim().Length > 0).GroupBy(r => r.Customer.Trim(), StringComparer.OrdinalIgnoreCase).OrderByDescending(c => c.Count()).FirstOrDefault();
                list.Add(new ProductStat
                {
                    Name = g.Key, Accent = ColorMath.Brush(ColorMath.Parse(t?.AccentHex ?? "#FFC914")),
                    ThisMonth = g.Count(r => When(r) >= month), LastMonth = g.Count(r => When(r) >= month.AddMonths(-1) && When(r) < month),
                    ThisYear = g.Count(r => When(r).Year == today.Year), InProduction = g.Count(r => r.Status == "approved" && !r.IsCompleted),
                    TopCustomer = top == null ? "" : $"{top.Key} ({top.Count()})",
                });
            }
            max = Math.Max(1, list.Count == 0 ? 1 : list.Max(s => s.ThisYear));
            Stats.Clear();
            foreach (var s in list.OrderByDescending(s => s.ThisMonth).ThenByDescending(s => s.ThisYear))
                Stats.Add(new ProductStat { Name = s.Name, Accent = s.Accent, ThisMonth = s.ThisMonth, LastMonth = s.LastMonth, ThisYear = s.ThisYear,
                                            InProduction = s.InProduction, TopCustomer = s.TopCustomer, Share = s.ThisYear / (double)max });
            PriceBook.Clear();
            foreach (var m in await PromoApi.Instance.AgentMemoryAsync()) PriceBook.Add(m);
            foreach (var n in new[] { nameof(OrdersThisMonth), nameof(ProductCount), nameof(HasPriceBook) }) OnPropertyChanged(n);
        }
        catch (CloudException ex) { Status = ex.Message; }
    }

    private async Task AddAsync()
    {
        _busy = true;
        try
        {
            var m = await PromoApi.Instance.AddAgentMemoryAsync(_newKind, _newText.Trim());
            PriceBook.Insert(0, m); NewText = "";
            Status = "✔  Saved - the quotation assistant uses it from now on.";
            OnPropertyChanged(nameof(HasPriceBook));
        }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; }
        finally { _busy = false; CommandManager.InvalidateRequerySuggested(); }
    }

    private async Task DeleteAsync(AgentMemoryRow m)
    {
        try { await PromoApi.Instance.DeleteAgentMemoryAsync(m.Id); PriceBook.Remove(m); OnPropertyChanged(nameof(HasPriceBook)); }
        catch (CloudException ex) { Status = "⚠  " + ex.Message; }
    }
}
