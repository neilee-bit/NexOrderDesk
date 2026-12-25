using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>
/// 1.0 feature switches (Admin → Activity → Feature switches): turn a part of PromoSys off for everyone except the Admin, for
/// example while it is being fixed. Kept in the company setting "features"; every PC follows within a minute.
/// </summary>
public static class Features
{
    public static readonly (string Key, string Name, string Glyph, string Hint)[] All =
    {
        ("quotations", "Quotations", "\uE8A5", "The Quotations section and New quotation"),
        ("assistant", "Quotation assistant (AI)", "\uE99A", "The AI assistant in Quotations"),
        ("tasks", "Tasks", "\uE73A", "The Tasks section"),
        ("reports", "Reports", "\uE9F9", "Financial and performance reports"),
        ("products", "Products", "\uE7B8", "The Products section"),
        ("customers", "Customers", "\uE716", "The Customers section and list"),
        ("schedule", "Daily schedule", "\uE787", "The daily production schedule in Order progress"),
        ("calendar", "Calendar", "\uE8BF", "The calendar on Home"),
        ("buildbrain", "Build Brain", "\uE9D9", "Production planning (Admin only anyway)"),
    };

    private static Dictionary<string, bool> _flags = new();
    public static event Action? Changed;

    /// <summary>On for the Admin always; for everyone else unless the Admin switched it off.</summary>
    public static bool On(string key) => AppSession.User is { IsAdmin: true } || !_flags.TryGetValue(key, out var v) || v;
    /// <summary>The Admin's switch itself (true = on).</summary>
    public static bool Switch(string key) => !_flags.TryGetValue(key, out var v) || v;

    public static async Task LoadAsync()
    {
        try
        {
            var f = await PromoApi.Instance.SettingAsync<Dictionary<string, bool>>("features") ?? new();
            if (!f.OrderBy(k => k.Key).SequenceEqual(_flags.OrderBy(k => k.Key))) { _flags = f; Changed?.Invoke(); }
        }
        catch { /* offline: keep the last switches */ }
    }

    public static async Task SetAsync(string key, bool on)
    {
        var next = new Dictionary<string, bool>(_flags) { [key] = on };
        await PromoApi.Instance.SaveSettingAsync("features", next);
        _flags = next;
        Changed?.Invoke();
    }

    internal static void SetForTest(Dictionary<string, bool> flags) { _flags = flags; Changed?.Invoke(); }
}
