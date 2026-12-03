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

    /// <summary>v0.5: register or edit a customer with phone and address (see save_customer).</summary>
    public static async Task<CustomerRow> SaveAsync(string? id, string name, string phone, string address)
    {
        var c = await PromoApi.Instance.SaveCustomerAsync(id, name.Trim(), phone.Trim(), NormAddress(address));
        _all = _all.Where(x => x.Id != c.Id).Append(c).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        Changed?.Invoke();
        return c;
    }

    /// <summary>Address lines: trimmed, empty lines dropped, at most 4 lines.</summary>
    public static string NormAddress(string? address) =>
        string.Join("\n", (address ?? "").Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(4));

    /// <summary>True when the signed-in user may change this customer (the Admin, or the person who registered it).</summary>
    public static bool CanEdit(CustomerRow c) => AppSession.IsAdmin || (c.CreatedBy != null && c.CreatedBy == AppSession.User?.Id);

    /// <summary>
    /// v0.5: every order that is sent (Marketing submit, Order Clerk approve / submit) registers its customer with the phone
    /// (Customer No.) automatically. A known customer only gets a missing phone filled in - nothing is overwritten.
    /// </summary>
    public static async Task RegisterQuietlyAsync(string name, string phone)
    {
        name = name.Trim(); phone = phone.Trim();
        if (!AppSession.IsOnline || name.Length < 2) return;
        if (Find(name) is { } known && (known.Phone.Length > 0 || phone.Length == 0)) return;
        if (phone.Length > 40) phone = "";
        try { await SaveAsync(null, name, phone, ""); }
        catch (CloudException)
        {
            try { await RegisterAsync(name, phone); } catch (CloudException) { }   // before the v0.5 database update
        }
    }

    public static void Replace(IEnumerable<CustomerRow> rows) { _all = rows.ToList(); Changed?.Invoke(); }
}
