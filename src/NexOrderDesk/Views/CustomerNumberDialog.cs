using System.Windows;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Views;

/// <summary>v0.6.10 Finance adds or corrects the customer's phone number of an order (PAYS side, Payments window).</summary>
public static class CustomerNumberDialog
{
    /// <summary>Asks for the number and saves it online; returns the saved number, or null when cancelled.</summary>
    public static string? Ask(Window? owner, string orderId, string orderNumber, string customer, string current)
    {
        string? saved = null;
        FormDialog.Show(owner ?? Application.Current.MainWindow, current.Trim().Length == 0 ? "Add customer number" : "Change customer number",
            $"Order {(orderNumber.Length > 0 ? "#" + orderNumber : "(no number yet)")}{(customer.Length > 0 ? " · " + customer : "")}. Saved with the order for everyone; the Order Clerk / Marketing see it.",
            new[] { new FormField("number", "Customer's phone number", Value: current, Hint: "e.g. 0771234567 - leave empty to remove it") },
            "Save number",
            async v =>
            {
                var n = (v.TryGetValue("number", out var x) ? x : "").Trim();
                if (n.Length > 40) return "The number is too long (40 characters at most).";
                if (n.Length > 0 && n.Count(char.IsDigit) < 7) return "That does not look like a phone number (at least 7 digits).";
                try { var row = await PromoApi.Instance.FinanceSetCustomerNumberAsync(orderId, n); saved = row.CustomerNumber; return null; }
                catch (CloudException ex) { return ex.Message; }
            });
        return saved;
    }
}
