using System.Globalization;
using System.Windows;
namespace NexOrderDesk.Core;

/// <summary>The order confirmation the Order Clerk shares with the customer after submitting / approving an order.</summary>
public static class OrderConfirmation
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

    public static string Date(DateTime d) => d.ToString("dd-MMM-yyyy", En);

    /// <summary>WhatsApp-ready text (*bold* shows bold in WhatsApp; other apps show the stars as typed).</summary>
    public static string Text(string orderNumber, string orderName, DateTime orderDate, DateTime deliveryDate) =>
        "*Order confirmed!*\n\n" +
        $"Order number: {orderNumber}\n\n" +
        $"Order name: {(orderName.Length > 0 ? orderName : "-")}\n\n" +
        $"Order date: {Date(orderDate)}\n\n" +
        $"Delivery date: {Date(deliveryDate)}\n\n" +
        "You will be notified once your order is ready.\n\n" +
        "Please note:\n" +
        "- Changes to the order may delay production or affect the delivery date.\n" +
        "- For any questions, please contact us.\n\n" +
        "Thank you,\n" +
        "*promotees*";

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
