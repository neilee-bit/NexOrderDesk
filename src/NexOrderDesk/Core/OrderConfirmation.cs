using System.Globalization;
using System.Windows;
namespace NexOrderDesk.Core;

/// <summary>The order confirmation the Order Clerk shares with the customer after submitting / approving an order.</summary>
public static class OrderConfirmation
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

    public static string Date(DateTime d) => d.ToString("dd-MMM-yyyy", En);

    /// <summary>
    /// The customer message, WhatsApp formatting kept exactly: *bold*, ```monospace```, the emojis and the wide-space indent
    /// (U+3000) of the detail lines.
    /// </summary>
    public static string Text(string orderNumber, string orderName, DateTime deliveryDate) =>
        Text(new ConfirmationInfo { OrderNumber = orderNumber, OrderName = orderName, DeliveryDate = deliveryDate });

    /// <summary>
    /// v0.5 customer message with more details: a greeting with the customer's name, order type and quantity, the payment
    /// summary (total, paid, balance - only when a price is set) and the coordinator to contact. Lines without data are left out,
    /// so an order with only number / name / delivery gives the original v0.3 message.
    /// </summary>
    public static string Text(ConfirmationInfo i)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("\u2705 *ORDER CONFIRMED!*\n");
        sb.Append("\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\n");
        if (i.Customer.Trim().Length > 0) sb.Append($"Dear *{i.Customer.Trim()}*,\n");
        sb.Append("```Your order has been placed successfully confirmed and is now in production.```\n");
        sb.Append("\U0001F4CB *ORDER DETAILS*\n");
        sb.Append($"\u3000 *Order Number:* #{i.OrderNumber.Trim().TrimStart('#')}\n");
        sb.Append($"\u3000 *Order Name:* {(i.OrderName.Trim().Length > 0 ? i.OrderName.Trim() : "-")}\n");
        if (i.OrderType.Trim().Length > 0) sb.Append($"\u3000 *Order Type:* {i.OrderType.Trim()}\n");
        if (i.Quantity > 0) sb.Append($"\u3000 *Quantity:* {i.Quantity:#,##0} pcs\n");
        sb.Append($"\u3000 *Delivery Date:* {Date(i.DeliveryDate)}\n");
        decimal balance = Math.Max(0, i.Total - i.Paid);
        if (i.Total > 0)
        {
            sb.Append("\U0001F4B3 *PAYMENT*\n");
            sb.Append($"\u3000 *Total:* {Rs(i.Total)}\n");
            if (i.Paid > 0) sb.Append($"\u3000 *Paid:* {Rs(i.Paid)}\n");
            sb.Append(balance <= 0 ? "\u3000 *Balance:* Fully paid \u2714\n" : $"\u3000 *Balance:* {Rs(balance)}\n");
        }
        if (i.Coordinator.Trim().Length > 0)
            sb.Append($"\U0001F464 *Coordinator:* {i.Coordinator.Trim()}{(i.CoordinatorPhone.Trim().Length > 0 ? " (" + i.CoordinatorPhone.Trim() + ")" : "")}\n");
        sb.Append("\U0001F514 We'll notify you once your order is ready.\n");
        sb.Append("\u26A0\uFE0F *PLEASE NOTE:*\n");
        sb.Append("\u2022 Changes to the order may delay production or affect the delivery date.\n");
        if (i.Total > 0 && balance > 0) sb.Append("\u2022 Please settle the balance before the delivery date.\n");
        sb.Append("\u2022 For any questions, contact us.\n");
        sb.Append("```Thank you.```");
        return sb.ToString();
    }

    private static string Rs(decimal v) => "Rs " + v.ToString("#,##0.00", CultureInfo.InvariantCulture);

    /// <summary>Puts the text on the clipboard (retries briefly when another program holds the clipboard).</summary>
    public static bool CopyText(string text)
    {
        for (int i = 0; i < 5; i++)
        {
            try { Clipboard.SetText(text.Replace("\n", Environment.NewLine)); return true; }
            catch (System.Runtime.InteropServices.COMException) { Thread.Sleep(60); }
        }
        return false;
    }
}

/// <summary>What the customer message shows (v0.5). Empty values are simply left out.</summary>
public sealed class ConfirmationInfo
{
    public string OrderNumber { get; init; } = "";
    public string OrderName { get; init; } = "";
    public string Customer { get; init; } = "";
    public string OrderType { get; init; } = "";
    public int Quantity { get; init; }
    public DateTime DeliveryDate { get; init; } = DateTime.Today;
    public decimal Total { get; init; }
    public decimal Paid { get; init; }
    public string Coordinator { get; init; } = "";
    public string CoordinatorPhone { get; init; } = "";
}
