using System.Text.Json;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Core.BuildBrain;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.6.13 Build Brain on this PC: loads the settings and the orders (bb_config, bb_orders), runs the engine and tells the
/// screens (Home calendar, Build Brain section, day breakdown). It runs again whenever Order Progress changes (an order
/// added, changed, cancelled, a stage done), when the settings change, and at least every few minutes.
/// </summary>
public sealed class BuildBrainService : ObservableObject
{
    public static BuildBrainService Instance { get; } = new();

    private BbConfig _config = BbConfig.Defaults();
    private List<BbOrder> _orders = new();
    private BbPlan? _plan;
    private int _version;
    private bool _loading, _again, _loaded;
    private string _status = "", _savedBy = "";
    private DateTimeOffset? _savedAt;
    private DateTime _loadedAt;
    private DateTime? _testToday;

    public BbConfig Config => _config;
    public BbPlan? Plan => _plan;
    public bool IsLoaded => _loaded;
    public int ConfigVersion => _version;
    public string SavedText => _savedAt is { } t ? $"Saved by {(_savedBy.Length > 0 ? _savedBy : "the Admin")} · {t.ToLocalTime():dd MMM yyyy HH:mm}" : "Starting values (not saved yet)";
    public string Status { get => _status; private set => Set(ref _status, value); }
    /// <summary>The plan changed (the screens show it again).</summary>
    public event Action? Changed;

    public DateTime Today => _testToday ?? DateTime.Today;

    /// <summary>Loads again (several calls while loading = one more load afterwards).</summary>
    public async Task RefreshAsync()
    {
        if (_testToday != null) { Recalculate(); return; }
        if (!AppSession.IsOnline) return;
        if (_loading) { _again = true; return; }
        _loading = true;
        try
        {
            do
            {
                _again = false;
                var cfgTask = PromoApi.Instance.BbConfigAsync();
                var ordersTask = PromoApi.Instance.BbOrdersAsync();
                var row = await cfgTask;
                _orders = await ordersTask;
                if (row != null)
                {
                    _config = BbConfig.FromJson(row.Config);
                    _version = row.Version; _savedBy = row.UpdatedByName; _savedAt = row.Version > 0 ? row.UpdatedAt : null;
                }
                _loaded = true; _loadedAt = DateTime.UtcNow;
                Recalculate();
                Status = "";
            } while (_again);
        }
        catch (CloudException ex) { Status = ex.Message; }
        catch (JsonException ex) { Status = "Build Brain could not read the orders: " + ex.Message; }
        finally { _loading = false; }
    }

    /// <summary>Loads when nothing is loaded yet or the data is older than <paramref name="seconds"/>.</summary>
    public Task EnsureAsync(int seconds = 120) =>
        !_loaded || (DateTime.UtcNow - _loadedAt).TotalSeconds > seconds ? RefreshAsync() : Task.CompletedTask;

    private readonly System.Windows.Threading.DispatcherTimer _debounce = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _debounceWired;
    /// <summary>Order Progress changed: load again shortly (many changes in a row = one load).</summary>
    public void RequestRefresh()
    {
        if (!_debounceWired) { _debounce.Tick += async (_, _) => { _debounce.Stop(); await RefreshAsync(); }; _debounceWired = true; }
        _debounce.Stop(); _debounce.Start();
    }

    /// <summary>Runs the engine again with what is loaded (also after the settings change on this PC).</summary>
    public void Recalculate()
    {
        foreach (var o in _orders) o.ResetWork();
        _plan = BbEngine.Build(_config, _orders, Today);
        OnPropertyChanged(nameof(Plan)); OnPropertyChanged(nameof(Config)); OnPropertyChanged(nameof(SavedText));
        Changed?.Invoke();
    }

    /// <summary>Admin: saves the settings for every PC (null = saved, else the message).</summary>
    public async Task<string?> SaveConfigAsync(BbConfig c)
    {
        try
        {
            var json = JsonDocument.Parse(c.ToJson()).RootElement.Clone();
            if (_testToday == null)
            {
                var row = await PromoApi.Instance.BbSaveConfigAsync(json, _version);
                _version = row.Version; _savedBy = row.UpdatedByName; _savedAt = row.UpdatedAt;
            }
            _config = c.Clone();
            Recalculate();
            return null;
        }
        catch (CloudException ex) { return ex.Message; }
    }

    /// <summary>For the self-test: these settings and orders, this day, no server.</summary>
    internal void SetForTest(BbConfig cfg, IEnumerable<BbOrder> orders, DateTime today)
    {
        _testToday = today.Date; _config = cfg; _orders = orders.ToList(); _loaded = true;
        Recalculate();
    }
    internal void EndTest() { _testToday = null; _orders = new(); _plan = null; _loaded = false; _config = BbConfig.Defaults(); Changed?.Invoke(); }
    internal List<BbOrder> TestOrders => _orders;
}
