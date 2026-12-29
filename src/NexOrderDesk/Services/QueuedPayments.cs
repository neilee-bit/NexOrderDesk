using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
using NexOrderDesk.Views;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.6.16 a payment added on PAYS before the order is submitted: it is kept with the sheet (and counted in the paid /
/// waiting amounts and the balance straight away) and goes to Finance, with its slips, as soon as the order is online.
/// </summary>
public sealed class QueuedPayment
{
    /// <summary>The same payment is never added twice (also when sending is tried again).</summary>
    public Guid ClientKey { get; init; } = Guid.NewGuid();
    /// <summary>What the list shows (status "queued").</summary>
    public PaymentRow Row { get; init; } = new();
    public List<SlipItem> Slips { get; init; } = new();
    /// <summary>advance, full, sample - or null: the server decides (Auto).</summary>
    public string? KindArg { get; init; }
    /// <summary>Finance: verified when it is sent.</summary>
    public bool VerifyNow { get; init; }
}

public static class QueuedPaymentSender
{
    /// <summary>Uploads the slips of a payment and puts them on it.</summary>
    public static async Task<PaymentRow> UploadSlipsAsync(string orderId, PaymentRow p, IReadOnlyCollection<SlipItem> slips)
    {
        if (slips.Count == 0) return p;
        var files = new List<AttachmentInfo>();
        foreach (var s in slips)
        {
            var rel = $"{orderId}/payments/P{p.PaymentNo}/{Guid.NewGuid():N}_{CloudActions.StorageSafe(s.Name)}";
            var stored = await FileStore.SaveAsync("attachments", rel, s.Data, s.ContentType);
            files.Add(new AttachmentInfo { Name = s.Name, Path = stored, Size = s.Data.LongLength, ContentType = s.ContentType, AddedAt = DateTimeOffset.UtcNow });
        }
        return await PromoApi.Instance.SetPaymentFilesAsync(p.Id, files);
    }

    /// <summary>
    /// Sends the payments waiting on the sheet once the order is online. Returns how many went and, when one could not
    /// be sent, why (the rest stay on the sheet and are sent the next time).
    /// </summary>
    public static async Task<(int Sent, string? Problem)> SendAsync(OrderViewModel o)
    {
        if (o.CloudId is not { } id || !o.HasQueuedPayments) return (0, null);
        if (!AppSession.IsOnline) return (0, "PromoSys is offline");
        int sent = 0; string? problem = null;
        foreach (var q in o.QueuedPayments.ToList())
        {
            try
            {
                var date = q.Row.PaidOn ?? DateTime.Today;
                PaymentRow p;
                try { p = await PromoApi.Instance.AddPaymentAsync(id, q.ClientKey, q.Row.Amount, date, q.Row.Reference, q.Row.Note, q.KindArg); }
                catch (CloudException ex) when (q.Row.Reference.Length > 0 && ex.Message.Contains("Invoice", StringComparison.OrdinalIgnoreCase))
                {
                    // the invoice number was taken in the meantime: the next free number is given instead
                    p = await PromoApi.Instance.AddPaymentAsync(id, q.ClientKey, q.Row.Amount, date, "", q.Row.Note, q.KindArg);
                }
                p = await UploadSlipsAsync(id, p, q.Slips);
                if (q.VerifyNow && p.IsPending)
                {
                    try { await PromoApi.Instance.ReviewPaymentAsync(p.Id, true, ""); }
                    catch (CloudException ex) { AppLog.Write($"Payment #{p.PaymentNo} sent but not verified: {ex.Message}"); }
                }
                o.UnqueuePayment(q);
                sent++;
            }
            catch (CloudException ex) when (ex.Message.StartsWith("Order not found", StringComparison.OrdinalIgnoreCase))
            {
                // 1.0.3 the order is not online any more (a draft that was deleted): the payments stay on the sheet and go with
                // the order when it is submitted again (as a new order) - no more retries against the missing order
                o.CloudId = null;
                problem = "This order is no longer online (it was deleted). Press Submit to send it again - the payments go with it.";
                AppLog.Write($"Payments of order {o.OrderName} kept: the online order was deleted");
                break;
            }
            catch (Exception ex) { problem = ex.Message; AppLog.Write($"A payment of order #{o.OrderNumber} could not be sent", ex); break; }
        }
        if (sent > 0)
        {
            try
            {
                var rowsT = PromoApi.Instance.PaymentsAsync(id);
                var finT = PromoApi.Instance.FinanceAsync(id);
                await Task.WhenAll(rowsT, finT);
                o.SetPayments(rowsT.Result);
                if (finT.Result is { } fin) { o.Paid = fin.Paid; o.PendingPaid = fin.Pending; o.PayStatus = fin.PayStatus; }
            }
            catch (CloudException) { /* the next refresh shows them */ }
            PaymentsWindow.RaiseChanged(id);
            _ = ServerHistory.SendPaymentsAsync(id);
        }
        return (sent, problem);
    }
}
