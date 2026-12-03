using System.Text;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.4: the payments and approvals of an order written into its folder on the PromoSys Server ("Order details.txt"),
/// so the server folders hold the complete record even without PromoSys.
/// </summary>
public static class ServerHistory
{
    public static async Task SendPaymentsAsync(string orderId)
    {
        if (!FileStore.UseServer) return;
        try
        {
            var payments = await PromoApi.Instance.PaymentsAsync(orderId);
            var events = await PromoApi.Instance.OrderEventsAsync(orderId);
            var fin = await PromoApi.Instance.FinanceAsync(orderId);
            var sb = new StringBuilder();
            if (fin != null && fin.Total > 0)
                sb.AppendLine($"  Total Rs {Money.Text(fin.Total)}   Paid (verified) Rs {Money.Text(fin.Paid)}   Balance Rs {Money.Text(Math.Max(0, fin.Total - fin.Paid))}" +
                              (fin.PayStatus == "full" ? "   FULL PAYMENT COMPLETED" : ""));
            foreach (var p in payments)
                sb.AppendLine($"  Payment {p.PaymentNo}  {(p.IsFull ? "FULL" : "ADV ")}  {Money.ShortDate(p.PaidOn)}  Rs {Money.Text(p.Amount)}  " +
                              $"{p.Status.ToUpperInvariant()}{(p.ReviewedByName.Length > 0 ? " by " + p.ReviewedByName : "")}" +
                              $"{(p.ReviewNote.Length > 0 ? " - " + p.ReviewNote : "")}{(p.Reference.Length > 0 ? "  invoice " + p.Reference : "")}");
            foreach (var e in events.Where(e => e.Kind is "submitted" or "resubmitted" or "approved" or "declined" or "finance_ok" or "full_paid"))
                sb.AppendLine($"  {e.CreatedAt.ToLocalTime():dd-MMM-yy HH:mm}  {e.Message}{(e.ActorName.Length > 0 ? " (" + e.ActorName + ")" : "")}");
            if (sb.Length > 0) await FileStore.SendOrderInfoAsync(orderId, new ServerOrderInfo { History = sb.ToString().TrimEnd() });
        }
        catch (CloudException) { }
    }
}
