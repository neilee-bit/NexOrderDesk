namespace NexOrderDesk.Cloud;

/// <summary>
/// v0.7.3 "Approval before printing" (company setting "finance_first", Admin → Order flow). On: every order the Order Clerk
/// approves - her own and the Marketing orders - waits until the approver approves it; only then can it be printed or saved
/// as PDF (and go into production). Off: Print / PDF right after the order is submitted.
/// The approver is one person the Admin picks (Finance or an Owner); the Admin can always approve. With nobody picked,
/// Finance and the Owners approve.
/// </summary>
public static class PrintApproval
{
    public static bool On { get; private set; }
    public static string ApproverId { get; private set; } = "";
    public static string ApproverName { get; private set; } = "";
    public static event Action? Changed;

    public static void Use(FinanceFirstSetting? s)
    {
        bool on = s?.Enabled ?? false; string id = s?.Approver ?? "", name = s?.ApproverName ?? "";
        if (on == On && id == ApproverId && name == ApproverName) return;
        On = on; ApproverId = id; ApproverName = name;
        Changed?.Invoke();
    }

    /// <summary>For the self-test.</summary>
    internal static void SetForTest(bool on, string approverId = "", string approverName = "") => Use(new FinanceFirstSetting { Enabled = on, Approver = approverId, ApproverName = approverName });

    public static async Task LoadAsync()
    {
        try { Use(await PromoApi.Instance.SettingAsync<FinanceFirstSetting>("finance_first")); } catch (CloudException) { }
    }

    /// <summary>This user approves orders for printing.</summary>
    public static bool CanApprove(Profile? me) => me is { Active: true } u &&
        (u.IsAdmin || (ApproverId.Length > 0 ? u.Id == ApproverId : u.CanFinanceCheck || u.Department == Workflow.OwnerDept));
    public static bool CanApproveNow => CanApprove(AppSession.User);

    /// <summary>v0.7.3 the order's PDF waits too (it could be printed from the PDF): true = say so and do not open it.</summary>
    public static bool PdfWaits(OrderRow r) => On && r.FinanceHold && !CanApproveNow;
    public const string PdfWaitsText = "This order waits for approval before printing. Its PDF opens after it is approved.";

    /// <summary>
    /// May this order be printed / saved as PDF now? Approval on: only once the order is online, approved by the Order Clerk
    /// and not waiting for approval (the approver can always print). Approval off: once it is submitted.
    /// </summary>
    public static bool PrintAllowed(bool online, string cloudStatus, bool hold, Profile? me)
    {
        if (CanApprove(me)) return true;
        if (!On) return !hold;
        return online && cloudStatus == "approved" && !hold;
    }
}
