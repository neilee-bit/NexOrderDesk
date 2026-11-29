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
        "\u2705 *ORDER CONFIRMED!*\n" +
        "\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\u2501\n" +
        "```Your order has been placed successfully confirmed and is now in production.```\n" +
        "\U0001F4CB *ORDER DETAILS*\n" +
        $"\u3000 *Order Number:* #{orderNumber.TrimStart('#')}\n" +
        $"\u3000 *Order Name:* {(orderName.Length > 0 ? orderName : "-")}\n" +
        $"\u3000 *Delivery Date:* {Date(deliveryDate)}\n" +
        "\U0001F514 We'll notify you once your order is ready.\n" +
        "\u26A0\uFE0F *PLEASE NOTE:*\n" +
        "\u2022 Changes to the order may delay production or affect the delivery date.\n" +
        "\u2022 For any questions, contact us.\n" +
        "```Thank you.```";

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
