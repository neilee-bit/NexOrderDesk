using System.Globalization;
using System.Windows;
namespace NexOrderDesk.Core;

/// <summary>The order confirmation the Order Clerk shares with the customer after submitting / approving an order.</summary>
public static class OrderConfirmation
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

    public static string Date(DateTime d) => d.ToString("dd-MMM-yyyy", En);

    /// <summary>The customer message (see <see cref="Text(ConfirmationInfo)"/>).</summary>
    public static string Text(string orderNumber, string orderName, DateTime deliveryDate) =>
        Text(new ConfirmationInfo { OrderNumber = orderNumber, OrderName = orderName, DeliveryDate = deliveryDate });

    /// <summary>
    /// v0.6 customer message - exactly the company format (ORDER_CONFIRMED.txt): WhatsApp *bold*, ```monospace``` and
    /// `code`, "> " quote lines and "- " bullets. Only the Ref No and the Order Name change. The same text is used by the
    /// Order Clerk and Marketing.
    /// </summary>
    public static string Text(ConfirmationInfo i)
    {
        var number = i.OrderNumber.Trim().TrimStart('#');
        var name = i.OrderName.Trim().Length > 0 ? i.OrderName.Trim() : "-";
        return "\u2705 *ORDER CONFIRMED!*\n" +
               "\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\n" +
               "```Dear customer Your order has been placed successfully confirmed and is now in production.``` \n" +
               "\n" +
               "\U0001F4CB *ORDER DETAILS*\n" +
               $"> *Ref No:* #{number}\n" +
               $"> *Order Name:* {name}\n" +
               " \n" +
               "We'll notify you once your order is ready.\n" +
               "\n" +
               "\u26A0\uFE0F *PLEASE NOTE:*\n" +
               "- Any changes made during order processing will incur an additional Rs. 500 charge.\n" +
               "- Changes to the order may delay production or affect the delivery date.\n" +
               "- For any questions, contact us.\n" +
               "\n" +
               "`Thank you.`";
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
