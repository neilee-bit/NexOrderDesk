using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.4 registered customers (name + phone), shared online. Loaded once after sign-in and refreshed every few minutes;
/// the customer boxes suggest from it (together with the names used on this PC before).
/// </summary>
public static class CustomerStore
{
    private static List<CustomerRow> _all = new();
    private static DateTime _loaded = DateTime.MinValue;
    public static event Action? Changed;

    public static IReadOnlyList<CustomerRow> All => _all;

    public static async Task LoadAsync(bool force = false)
    {
        if (!AppSession.IsOnline || (!force && DateTime.UtcNow - _loaded < TimeSpan.FromMinutes(10))) return;
        try
        {
            _all = await PromoApi.Instance.CustomersAsync();
            _loaded = DateTime.UtcNow;
            Changed?.Invoke();
        }
        catch (CloudException) { }
    }

    private static string Key(string? s) => string.Join(' ', (s ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    public static CustomerRow? Find(string? name)
    {
        var k = Key(name);
        return k.Length == 0 ? null : _all.FirstOrDefault(c => Key(c.Name) == k);
    }

    /// <summary>Registers a customer (an existing name is returned as it is - only the Admin corrects customers).</summary>
    public static async Task<CustomerRow> RegisterAsync(string name, string phone)
    {
        var c = await PromoApi.Instance.RegisterCustomerAsync(name.Trim(), phone.Trim());
        var list = _all.Where(x => x.Id != c.Id).Append(c).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        _all = list;
        Changed?.Invoke();
        return c;
    }

    /// <summary>After an order is sent: a new customer name is registered with the phone that was used.</summary>
    public static async Task RegisterQuietlyAsync(string name, string phone)
    {
        if (!AppSession.IsOnline || name.Trim().Length == 0 || Find(name) is { } known && (known.Phone.Length > 0 || phone.Trim().Length == 0)) return;
        try { await RegisterAsync(name, phone); } catch (CloudException) { }
    }

    public static void Replace(IEnumerable<CustomerRow> rows) { _all = rows.ToList(); Changed?.Invoke(); }
}
