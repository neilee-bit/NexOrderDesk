using System.Text.Json.Serialization;
namespace NexOrderDesk.Cloud;

/// <summary>v0.6.14 a payment inside a Financial Reports row (fin_report).</summary>
public sealed class FinPayment
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("payment_no")] public long PaymentNo { get; set; }
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("amount")] public decimal Amount { get; set; }
    [JsonPropertyName("paid_on")] public DateTime? PaidOn { get; set; }
    [JsonPropertyName("reference")] public string? ReferenceRaw { get; set; }
    [JsonPropertyName("note")] public string? NoteRaw { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("files")] public int Files { get; set; }
    [JsonPropertyName("created_by_name")] public string? CreatedByName { get; set; }
    [JsonIgnore] public string Reference => ReferenceRaw ?? "";
    [JsonIgnore] public string Note => NoteRaw ?? "";
    [JsonIgnore] public bool IsApproved => Status == "approved";
    [JsonIgnore] public bool IsPending => Status == "pending";
    [JsonIgnore] public bool IsRejected => Status == "rejected";
    [JsonIgnore] public bool HasReceipt => Files > 0;
    [JsonIgnore] public string KindText => Kind switch { "advance" => "ADV", "full" => "FULL", "sample" => "SAMPLE", _ => Kind.ToUpperInvariant() };
    [JsonIgnore] public string StatusText => Status switch { "approved" => "Verified", "rejected" => "Rejected", _ => "Waiting for Finance" };
}

/// <summary>v0.6.14 one order's money for Financial Reports and Matching (fin_report).</summary>
public sealed class FinRow
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("order_number")] public string? OrderNumberRaw { get; set; }
    [JsonPropertyName("order_name")] public string? OrderNameRaw { get; set; }
    [JsonPropertyName("customer")] public string? CustomerRaw { get; set; }
    [JsonPropertyName("customer_number")] public string? CustomerNumberRaw { get; set; }
    [JsonPropertyName("coordinator")] public string? CoordinatorRaw { get; set; }
    [JsonPropertyName("seller")] public string? SellerRaw { get; set; }
    [JsonPropertyName("product_line")] public string? ProductLineRaw { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("finance_status")] public string? FinanceStatus { get; set; }
    [JsonPropertyName("production_status")] public string? ProductionStatus { get; set; }
    [JsonPropertyName("order_date")] public DateTime? OrderDate { get; set; }
    [JsonPropertyName("delivery_date")] public DateTime? DeliveryDate { get; set; }
    [JsonPropertyName("completed_on")] public DateTime? CompletedOn { get; set; }
    [JsonPropertyName("subtotal")] public decimal Subtotal { get; set; }
    [JsonPropertyName("discount")] public decimal Discount { get; set; }
    [JsonPropertyName("extra")] public decimal Extra { get; set; }
    [JsonPropertyName("total")] public decimal Total { get; set; }
    [JsonPropertyName("paid")] public decimal Paid { get; set; }
    [JsonPropertyName("pending")] public decimal Pending { get; set; }
    [JsonPropertyName("pay_status")] public string? PayStatus { get; set; }
    [JsonPropertyName("terms")] public string? Terms { get; set; }
    [JsonPropertyName("invoice_id")] public string? InvoiceId { get; set; }
    [JsonPropertyName("invoice_no")] public string? IssuedInvoiceNo { get; set; }
    [JsonPropertyName("invoice_date")] public DateTime? InvoiceDate { get; set; }
    [JsonPropertyName("invoice_total")] public decimal? InvoiceTotal { get; set; }
    [JsonPropertyName("payments")] public List<FinPayment> Payments { get; set; } = new();

    [JsonIgnore] public string OrderNumber => OrderNumberRaw ?? "";
    [JsonIgnore] public string OrderName => OrderNameRaw ?? "";
    [JsonIgnore] public string Customer => CustomerRaw ?? "";
    [JsonIgnore] public string CustomerNumber => CustomerNumberRaw ?? "";
    [JsonIgnore] public string Seller => (CoordinatorRaw ?? "").Trim().Length > 0 ? CoordinatorRaw!.Trim() : SellerRaw ?? "";
    [JsonIgnore] public string ProductLine => ProductLineRaw ?? "";
    [JsonIgnore] public bool IsCompleted => ProductionStatus == "completed";
    [JsonIgnore] public bool IsSample => Terms == "sample" || PayStatus == "sample";
    /// <summary>The order's invoice: the issued invoice, or else the invoice number of its first payment.</summary>
    [JsonIgnore] public string InvoiceNo => (IssuedInvoiceNo ?? "").Length > 0 ? IssuedInvoiceNo!
        : Payments.Where(p => !p.IsRejected && p.Reference.Length > 0).Select(p => p.Reference).FirstOrDefault() ?? "";
    [JsonIgnore] public bool HasIssuedInvoice => (IssuedInvoiceNo ?? "").Length > 0;
    [JsonIgnore] public DateTime? InvoiceDay => InvoiceDate ?? Payments.Where(p => !p.IsRejected && p.Reference.Length > 0).Select(p => p.PaidOn).FirstOrDefault() ?? OrderDate;
    [JsonIgnore] public decimal Advance => Payments.Where(p => p.IsApproved && p.Kind == "advance").Sum(p => p.Amount);
    [JsonIgnore] public decimal Balance => IsSample ? 0 : Math.Max(0, Total - Paid);
    [JsonIgnore] public string ApprovalText => FinanceStatus switch { "approved" => "Approved", "pending" => "Not approved", "rejected" => "Rejected", _ => "Not required" };
    [JsonIgnore] public string PaymentStatusText => IsSample ? "Sample" : Total <= 0 ? "No price" : Paid >= Total ? "Fully paid" : Paid > 0 ? "Part paid" : Pending > 0 ? "Waiting for Finance" : "Unpaid";
}

/// <summary>v0.6.14 an issued invoice (order_invoices).</summary>
public sealed class OrderInvoiceRow
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("order_id")] public string OrderId { get; set; } = "";
    [JsonPropertyName("invoice_no")] public string InvoiceNo { get; set; } = "";
    [JsonPropertyName("letterhead")] public string Letterhead { get; set; } = "pro";
    [JsonPropertyName("issue_date")] public DateTime IssueDate { get; set; } = DateTime.Today;
    [JsonPropertyName("customer")] public string Customer { get; set; } = "";
    [JsonPropertyName("customer_phone")] public string CustomerPhone { get; set; } = "";
    [JsonPropertyName("customer_address")] public string CustomerAddress { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("items")] public List<InvoiceItem> Items { get; set; } = new();
    [JsonPropertyName("discount")] public decimal Discount { get; set; }
    [JsonPropertyName("extra")] public decimal Extra { get; set; }
    [JsonPropertyName("total")] public decimal Total { get; set; }
    [JsonPropertyName("notes")] public string Notes { get; set; } = "";
    [JsonPropertyName("created_by_name")] public string CreatedByName { get; set; } = "";
}

/// <summary>v0.6.14 a line of an invoice.</summary>
public sealed class InvoiceItem
{
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("qty")] public decimal Qty { get; set; }
    [JsonPropertyName("unit")] public decimal Unit { get; set; }
    [JsonIgnore] public decimal Amount => Math.Round(Qty * Unit, 2);
}

/// <summary>
/// v0.6.15 Customer History / Total Outstanding from PromoSys's own orders: every order (sent or in production) is a line
/// with its invoice number (the issued invoice, or its first payment's invoice number, or the order number), the PAYS
/// total, the verified payments and what is still owed. New orders and payments show up straight away.
/// </summary>
public static class OrderBilling
{
    public static string ProductLineOf(string orderType)
    {
        var t = orderType.ToLowerInvariant();
        if (t.Contains("emb")) return "EMB";
        if (t.Contains("print") || t.Contains("press") || t.Contains("subli") || t.Contains("flag") || t.Contains("dtf")) return "Subli";
        return "GMT";
    }

    public static CustomerInvoiceRow From(FinRow r, IReadOnlyList<CustomerRow> customers)
    {
        var phone = r.CustomerNumber.Trim();
        var cust = customers.FirstOrDefault(c => phone.Length > 0 && c.Phone == phone)
                   ?? customers.FirstOrDefault(c => c.Name.Trim().Equals(r.Customer.Trim(), StringComparison.OrdinalIgnoreCase));
        return new CustomerInvoiceRow
        {
            InvoiceNo = r.InvoiceNo.Length > 0 ? r.InvoiceNo : "#" + r.OrderNumber,
            CustomerId = cust?.Id, Customer = cust?.Name ?? r.Customer, Phone = phone.Length > 0 ? phone : cust?.Phone ?? "",
            ProductLine = ProductLineOf(r.ProductLine),
            InvoiceDate = r.InvoiceDay?.ToString("yyyy-MM-dd"),
            DueDate = (r.DeliveryDate ?? r.CompletedOn)?.ToString("yyyy-MM-dd"),
            Amount = r.Subtotal > 0 ? r.Subtotal : r.Total, Paid = r.Paid, Adjustments = r.Extra - r.Discount,
            FinalAmount = r.Total, Outstanding = r.IsSample ? 0 : Math.Max(0, r.Total - r.Paid),
            OrderId = r.Id, OrderTitle = (r.OrderNumber.Length > 0 ? "#" + r.OrderNumber + " " : "") + r.OrderName,
        };
    }
}

/// <summary>v0.6.15 what merge_customers did.</summary>
public sealed class MergeResult
{
    [JsonPropertyName("orders")] public int Orders { get; set; }
    [JsonPropertyName("quotations")] public int Quotations { get; set; }
    [JsonPropertyName("kept")] public string Kept { get; set; } = "";
    [JsonPropertyName("removed")] public string Removed { get; set; } = "";
}

/// <summary>v0.7.1 one order for the Designer, Marketing and Order advantage reports (perf_report).</summary>
public sealed class PerfRow
{
    [System.Text.Json.Serialization.JsonPropertyName("id")] public string Id { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("order_number")] public string OrderNumber { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("order_name")] public string OrderName { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("customer")] public string Customer { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("coordinator")] public string Coordinator { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("designer")] public string Designer { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("entered_by")] public string EnteredBy { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("origin")] public string Origin { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("order_type")] public string OrderType { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("layout")] public string Layout { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("print_methods")] public string PrintMethods { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("status")] public string Status { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("production_status")] public string ProductionStatus { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("current_stage")] public string? CurrentStage { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("order_date")] public DateTime? OrderDate { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("delivery_date")] public DateTime? DeliveryDate { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("completed_on")] public DateTime? CompletedOn { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("design_done_on")] public DateTime? DesignDoneOn { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("qty")] public decimal Qty { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("big_qty")] public decimal BigQty { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("total")] public decimal Total { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("paid")] public decimal Paid { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("pending")] public decimal Pending { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("preview")] public string Preview { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public decimal Outstanding => Math.Max(0, Total - Paid - Pending);
    [System.Text.Json.Serialization.JsonIgnore] public bool IsCompleted => ProductionStatus == "completed";
}
