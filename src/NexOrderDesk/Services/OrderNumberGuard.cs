using System.Windows;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
using NexOrderDesk.Views;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.6.11 one order number = one order. Before the Order Clerk approves or submits an order, the number is checked
/// online; when another order (sent or in production) has it, the Order Clerk is told which order and asked for another
/// number (the next free one is filled in). The server checks again when the order is saved.
/// </summary>
public static class OrderNumberGuard
{
    /// <summary>For the self-test: answers the check instead of the server (null = the number is free).</summary>
    internal static Func<string, OrderNumberOwner?>? TestOwner;

    /// <summary>True when the order may go on with its (possibly new) number; false when the Order Clerk cancelled.</summary>
    public static async Task<bool> EnsureFreeAsync(OrderViewModel o, Func<Task<string>> nextFree)
    {
        var num = o.OrderNumber.Trim();
        if (num.Length == 0) return true;
        var owner = await OwnerAsync(num, o.CloudId);
        if (owner == null) return true;

        string suggestion = "";
        try { suggestion = await nextFree(); } catch (CloudException) { }
        string? chosen = null;
        bool ok = FormDialog.Show(Application.Current.MainWindow, "Order number used before",
            $"Order number {num} was used before for this order – {owner.Describe}. Every order needs its own number: type another one.",
            new[] { new FormField("number", "New order number", Value: suggestion, Hint: suggestion.Length > 0 ? "The next free number is filled in" : "") },
            "Use this number",
            async v =>
            {
                var n = (v.TryGetValue("number", out var x) ? x : "").Trim();
                if (n.Length == 0) return "Type the order number.";
                if (n.Equals(num, StringComparison.OrdinalIgnoreCase)) return $"Order number {num} was used before for {owner.Describe}. Type another one.";
                var other = await OwnerAsync(n, o.CloudId);
                if (other != null) return $"Order number {n} was used before too – {other.Describe}.";
                chosen = n;
                return null;
            });
        if (!ok || chosen == null)
        {
            o.ShowStatus($"⚠  Order number {num} was used before for this order – {owner.Describe}. Change the order number to continue.", 15);
            return false;
        }
        o.OrderNumber = chosen;
        o.ShowStatus($"Order number changed to {chosen}", 6);
        return true;
    }

    private static async Task<OrderNumberOwner?> OwnerAsync(string number, string? exceptId)
    {
        if (TestOwner != null) return TestOwner(number);
        try { return await PromoApi.Instance.OrderNumberOwnerAsync(number, exceptId); }
        catch (CloudException) { return null; }      // offline: the server checks again when the order is saved
    }
}
