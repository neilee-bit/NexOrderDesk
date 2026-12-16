using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.7.1 the Marketing Team: coordinators who bring in customer orders and sales (company setting "marketing_team",
/// the same on every PC). The Order Clerk is never part of it, even when entering orders for a marketing member - the
/// Marketing Sales report credits the order's coordinator, not the person who typed it in.
/// The Admin, the Owners and the Order Clerk mark coordinators (Add / edit list of Coordinators).
/// </summary>
public static class MarketingTeam
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase);
    public static event Action? Changed;

    public static IReadOnlyCollection<string> Members => Names;
    public static bool IsMember(string? name) => name != null && Names.Contains(name.Trim());

    /// <summary>The Admin, the Owners and the Order Clerk can mark coordinators.</summary>
    public static bool CanManage => AppSession.User is { Active: true } u && (u.IsAdmin || u.Department is "admin" or "owner" or "order_clerk" || u.CanUseClerk);

    /// <summary>For the self-test (and offline): the list as given.</summary>
    internal static void SetForTest(IEnumerable<string> names) { Names.Clear(); foreach (var n in names) Names.Add(n.Trim()); Changed?.Invoke(); }

    public static async Task LoadAsync()
    {
        if (!AppSession.IsOnline) { Cached(); return; }
        try
        {
            var list = await PromoApi.Instance.SettingAsync<List<string>>("marketing_team") ?? new();
            Fill(list);
            UiPrefs.Instance.MarketingTeam = list; UiPrefs.Instance.Save();
        }
        catch (CloudException) { Cached(); }
    }

    private static void Cached() { if (Names.Count == 0) Fill(UiPrefs.Instance.MarketingTeam); }

    private static void Fill(IEnumerable<string> list)
    {
        Names.Clear();
        foreach (var n in list.Where(n => n.Trim().Length > 0)) Names.Add(n.Trim());
        Changed?.Invoke();
    }

    /// <summary>Marks (or unmarks) a coordinator as a Marketing Team Member for everyone.</summary>
    public static async Task SetAsync(string name, bool member)
    {
        var list = await PromoApi.Instance.SetMarketingMemberAsync(name.Trim(), member);
        Fill(list);
        UiPrefs.Instance.MarketingTeam = list; UiPrefs.Instance.Save();
    }
}
