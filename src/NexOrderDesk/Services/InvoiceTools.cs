using System.Globalization;
using System.IO;
using System.Windows;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Views;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.6.9 Finance tools for the billing-system invoices (Customers): receive a payment for an invoice, correct an invoice
/// (amounts, outstanding, product line, dates), a customer's payment terms, and the customer statement as Excel.
/// Every change is kept in invoice_changes (who, when, what). Note: the next "Update from PDF" puts the billing system's
/// numbers back - the billing system stays the master.
/// </summary>
public static class InvoiceTools
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const string PdfNote = "The billing system stays the master: the next Update from PDF puts its numbers back for this invoice. The change is kept in the invoice's history.";

    /// <summary>Receive a payment for an invoice (it lowers the outstanding). True when saved.</summary>
    public static bool ReceivePayment(Window? owner, CustomerInvoiceRow inv)
    {
        if (inv.Outstanding <= 0)
        {
            MessageBox.Show(owner!, $"Invoice {inv.InvoiceNo} has nothing outstanding.", AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        return FormDialog.Show(owner, $"Receive payment - invoice {inv.InvoiceNo.TrimStart('0')}",
            $"{inv.Customer}  ·  invoiced Rs {Money.Text(inv.FinalAmount)}  ·  paid Rs {Money.Text(inv.Paid)}  ·  outstanding Rs {Money.Text(inv.Outstanding)}",
            new[]
            {
                new FormField("amount", "Amount received (LKR)", FormKind.Money, inv.Outstanding.ToString("0.00", Inv), Half: true,
                              Hint: "The full outstanding is filled in"),
                new FormField("date", "Date", FormKind.Date, DateTime.Today.ToString("yyyy-MM-dd"), Half: true),
                new FormField("note", "Note (cash / bank / cheque no.)", FormKind.Note),
            }, "Receive payment", async v =>
            {
                var a = Money.Parse(v["amount"]) ?? 0;
                if (a <= 0) return "Enter the amount received.";
                if (a > inv.Outstanding) return $"That is more than the outstanding Rs {Money.Text(inv.Outstanding)}.";
                var date = DateTime.TryParse(v["date"], Inv, DateTimeStyles.None, out var d) ? d : DateTime.Today;
                await PromoApi.Instance.ReceiveInvoicePaymentAsync(inv.InvoiceNo, a, date, v["note"]);
                return null;
            }, PdfNote);
    }

    /// <summary>Correct an invoice (amounts, outstanding, product line, dates). True when saved.</summary>
    public static bool Edit(Window? owner, CustomerInvoiceRow inv)
    {
        string M(decimal d) => d.ToString("0.00", Inv);
        return FormDialog.Show(owner, $"Edit invoice {inv.InvoiceNo.TrimStart('0')}", inv.Customer + (inv.Phone.Length > 0 ? "  ·  " + inv.Phone : ""),
            new[]
            {
                new FormField("amount", "Invoice amount", FormKind.Money, M(inv.Amount), Half: true),
                new FormField("adjust", "Deductions / additions", FormKind.Money, M(inv.Adjustments), Half: true, Hint: "minus = deduction"),
                new FormField("paid", "Paid", FormKind.Money, M(inv.Paid), Half: true),
                new FormField("outstanding", "Outstanding", FormKind.Money, M(inv.Outstanding), Half: true, Hint: "0 = settled / written off"),
                new FormField("line", "Product line", FormKind.Choice, inv.ProductLine, new KeyValuePair<string, string>[]
                    { new("", "-"), new("GMT", "GMT"), new("Subli", "Subli"), new("EMB", "EMB"), new("DTF", "DTF") }, Half: true),
                new FormField("date", "Invoice date", FormKind.Date, inv.InvoiceDate ?? "", Half: true),
                new FormField("due", "Due date", FormKind.Date, inv.DueDate ?? "", Half: true),
                new FormField("note", "Why (shown in the history)", FormKind.Note),
            }, "Save", async v =>
            {
                if (v["note"].Length == 0) return "Write why it is changed (for the history).";
                decimal Num(string k) => Money.Parse(v[k]) ?? 0;
                DateTime? Day(string k) => DateTime.TryParse(v[k], Inv, DateTimeStyles.None, out var d) ? d : null;
                await PromoApi.Instance.EditInvoiceAsync(inv.InvoiceNo, Num("amount"), Num("paid"), Num("adjust"), Num("outstanding"),
                                                         v["line"], Day("date"), Day("due"), v["note"]);
                return null;
            }, PdfNote);
    }

    /// <summary>A customer's payment terms: advance, or pays after the job (days, credit limit). True when saved.</summary>
    public static bool Terms(Window? owner, CustomerRow c)
    {
        return FormDialog.Show(owner, "Payment terms - " + c.Name,
            "Orders of this customer follow these terms (Finance can still set other terms for one order: right-click it in Payment Management).",
            new[]
            {
                new FormField("terms", "Terms", FormKind.Choice, c.PayTerms, new KeyValuePair<string, string>[]
                    { new("advance", "Advance before production"), new("credit", "Pays after the job (dealer)") }),
                new FormField("days", "Days to pay after the job", FormKind.Number, c.CreditDays.ToString(Inv), Half: true),
                new FormField("limit", "Credit limit (LKR)", FormKind.Money, c.CreditLimit > 0 ? c.CreditLimit.ToString("0.00", Inv) : "", Half: true, Hint: "empty = no limit"),
            }, "Save", async v =>
            {
                var days = int.TryParse(v["days"], out var dd) ? dd : 30;
                if (days < 0 || days > 365) return "Days: 0 - 365.";
                await PromoApi.Instance.SetCustomerTermsAsync(c.Id, v["terms"], days, Money.Parse(v["limit"]) ?? 0);
                await CustomerStore.LoadAsync(force: true);
                return null;
            });
    }

    /// <summary>The customer statement as an Excel workbook: every invoice, paid, outstanding, totals.</summary>
    public static void Statement(Window? owner, string customer, string phone, string terms, IReadOnlyList<CustomerInvoiceRow> invoices)
    {
        var d = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Customer statement (Excel)", Filter = "Excel workbook (*.xlsx)|*.xlsx",
            FileName = $"Statement {Safe(customer)} {DateTime.Today:yyyy-MM-dd}.xlsx",
        };
        if (d.ShowDialog(owner) != true) return;
        WriteStatement(d.FileName, customer, phone, terms, invoices);
        if (MessageBox.Show(owner!, $"Saved:\n{d.FileName}\n\nOpen it now?", "Customer statement", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(d.FileName) { UseShellExecute = true });
    }

    public static void WriteStatement(string path, string customer, string phone, string terms, IReadOnlyList<CustomerInvoiceRow> invoices)
    {
        var cols = new List<XlsxColumn>
        {
            new("Invoice No", 13), new("Invoice Date", 13, XlsxKind.Date), new("Product Line", 11), new("Invoice Amount", 15, XlsxKind.Money),
            new("Deductions / Additions", 14, XlsxKind.Money), new("Final Amount", 15, XlsxKind.Money), new("Paid", 15, XlsxKind.Money),
            new("Outstanding", 15, XlsxKind.Money), new("Due Date", 13, XlsxKind.Date), new("Age (days)", 10, XlsxKind.Number),
        };
        DateTime? Day(string? s) => DateTime.TryParse(s, Inv, DateTimeStyles.None, out var d) ? d.Date : null;
        var rows = invoices.OrderBy(i => long.TryParse(i.InvoiceNo, out var n) ? n : long.MaxValue).Select(i => new object?[]
        {
            i.InvoiceNo, Day(i.InvoiceDate), i.ProductLine, i.Amount, i.Adjustments, i.FinalAmount, i.Paid, i.Outstanding, Day(i.DueDate),
            Day(i.InvoiceDate) is { } id && i.Outstanding > 0 ? (int)(DateTime.Today - id).TotalDays : null,
        });
        var totals = new object?[] { $"Total ({invoices.Count} invoices)", null, null, invoices.Sum(i => i.Amount), invoices.Sum(i => i.Adjustments),
                                     invoices.Sum(i => i.FinalAmount), invoices.Sum(i => i.Paid), invoices.Sum(i => i.Outstanding), null, null };
        var sub = $"{(phone.Length > 0 ? phone + "   ·   " : "")}{terms}   ·   Outstanding Rs {Money.Text(invoices.Sum(i => i.Outstanding))}   ·   "
                  + "Generated on: " + DateTime.Now.ToString("dd MMM yyyy, hh:mm tt", Inv);
        XlsxWriter.Write(path, "Statement", "Customer statement - " + customer, sub, cols, rows, totals);
    }

    private static string Safe(string s) => string.Concat(s.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
}
