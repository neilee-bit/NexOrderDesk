namespace NexOrderDesk.Cloud;

/// <summary>
/// 1.0.4 order approval - ONE company switch (Admin → Company &amp; backups → Order flow), OFF by default, with the approver
/// chosen there. On: every new order the Order Clerk approves (hers and Marketing's) waits in the approver's Approvals
/// section; Print / PDF and production start after it is approved, and a declined order goes back. Off: orders go straight on.
/// Replaces the old "Approval before printing" option and the per-person tick of 1.0.3.
/// </summary>
public static class OrderApproval
{
    public static bool On { get; private set; }
    public static string ApproverId { get; private set; } = "";
    public static string ApproverName { get; private set; } = "";
    public static event Action? Changed;

    public static void Use(OrderApprovalSetting? s)
    {
        bool on = s?.Enabled ?? false; string id = s?.Approver ?? "", name = s?.ApproverName ?? "";
        if (on == On && id == ApproverId && name == ApproverName) return;
        On = on; ApproverId = id; ApproverName = name;
        Changed?.Invoke();
    }

    public static async Task LoadAsync()
    {
        try { Use(await PromoApi.Instance.SettingAsync<OrderApprovalSetting>("order_approval")); } catch (CloudException) { }
    }

    /// <summary>This person approves new orders: the chosen approver (nobody chosen: the Admin); the Admin always can.</summary>
    public static bool CanApprove(Profile? me) => On && me is { Active: true } u && (u.IsAdmin || (ApproverId.Length > 0 && u.Id == ApproverId));

    /// <summary>For the self-test.</summary>
    internal static void SetForTest(bool on, string approverId = "", string approverName = "") =>
        Use(new OrderApprovalSetting { Enabled = on, Approver = approverId, ApproverName = approverName });
}

public sealed class OrderApprovalSetting
{
    [System.Text.Json.Serialization.JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("approver")] public string Approver { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("approver_name")] public string ApproverName { get; set; } = "";
}
