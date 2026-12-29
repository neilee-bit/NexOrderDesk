using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace NexOrderDesk.Cloud;

// v0.4 PAYS: prices per size group, payments with Finance verification, customers.

/// <summary>Unit price of one size group (quantities always come from the sheet; "manual" lines keep their own quantity).</summary>
public sealed class PriceLineDto
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("unit")] public decimal Unit { get; set; }
    [JsonPropertyName("qty")] public int Qty { get; set; }
}

public sealed class PricingDto
{
    [JsonPropertyName("lines")] public List<PriceLineDto> Lines { get; set; } = new();
    [JsonPropertyName("discount")] public decimal Discount { get; set; }
    [JsonPropertyName("extra")] public decimal Extra { get; set; }
    public JsonElement ToJson() => JsonSerializer.SerializeToElement(this, CloudClient.Json);
    public static PricingDto FromJson(JsonElement? e)
    {
        if (e == null || e.Value.ValueKind != JsonValueKind.Object) return new PricingDto();
        try { return e.Value.Deserialize<PricingDto>(CloudClient.Json) ?? new PricingDto(); } catch (JsonException) { return new PricingDto(); }
    }
}

/// <summary>One payment of an order (advance or full), checked by Finance.</summary>
public sealed class PaymentRow
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("payment_no")] public long PaymentNo { get; set; }
    [JsonPropertyName("order_id")] public string OrderId { get; set; } = "";
    /// <summary>advance, full.</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "advance";
    [JsonPropertyName("amount")] public decimal Amount { get; set; }
    [JsonPropertyName("paid_on")] public string PaidOnText { get; set; } = "";
    [JsonPropertyName("reference")] public string Reference { get; set; } = "";
    [JsonPropertyName("note")] public string Note { get; set; } = "";
    [JsonPropertyName("files")] public List<AttachmentInfo> Files { get; set; } = new();
    /// <summary>pending, approved, rejected.</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "pending";
    [JsonPropertyName("created_by")] public string? CreatedBy { get; set; }
    [JsonPropertyName("created_by_name")] public string CreatedByName { get; set; } = "";
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }
    [JsonPropertyName("reviewed_by_name")] public string ReviewedByName { get; set; } = "";
    [JsonPropertyName("reviewed_at")] public DateTimeOffset? ReviewedAt { get; set; }
    [JsonPropertyName("review_note")] public string ReviewNote { get; set; } = "";
    // with the order (lists)
    [JsonPropertyName("order_number")] public string OrderNumber { get; set; } = "";
    [JsonPropertyName("order_name")] public string OrderName { get; set; } = "";
    [JsonPropertyName("customer")] public string Customer { get; set; } = "";
    [JsonPropertyName("coordinator")] public string Coordinator { get; set; } = "";
    [JsonPropertyName("total")] public decimal Total { get; set; }
    [JsonPropertyName("paid")] public decimal Paid { get; set; }
    [JsonPropertyName("pending")] public decimal Pending { get; set; }

    [JsonIgnore] public DateTime? PaidOn => DateTime.TryParseExact(PaidOnText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    [JsonIgnore] public bool IsFull => Kind == "full";
    /// <summary>v0.6.9 a sample (free or a token payment).</summary>
    [JsonIgnore] public bool IsSample => Kind == "sample";
    [JsonIgnore] public bool IsPending => Status == "pending";
    [JsonIgnore] public bool IsApproved => Status == "approved";
    [JsonIgnore] public bool IsRejected => Status == "rejected";
}

/// <summary>An order with its payment summary (Payment Management lists).</summary>
public sealed class PayOrderRow
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("order_number")] public string OrderNumber { get; set; } = "";
    [JsonPropertyName("order_name")] public string OrderName { get; set; } = "";
    [JsonPropertyName("customer")] public string Customer { get; set; } = "";
    [JsonPropertyName("customer_number")] public string CustomerNumber { get; set; } = "";
    [JsonPropertyName("coordinator")] public string Coordinator { get; set; } = "";
    [JsonPropertyName("delivery_date")] public string? DeliveryDateText { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("production_status")] public string ProductionStatus { get; set; } = "none";
    [JsonPropertyName("current_stage")] public string? CurrentStage { get; set; }
    [JsonPropertyName("completed_at")] public DateTimeOffset? CompletedAt { get; set; }
    [JsonPropertyName("preview")] public string Preview { get; set; } = "";
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }
    [JsonPropertyName("order_type_name")] public string OrderTypeName { get; set; } = "";
    [JsonPropertyName("total")] public decimal Total { get; set; }
    [JsonPropertyName("paid")] public decimal Paid { get; set; }
    [JsonPropertyName("pending")] public decimal Pending { get; set; }
    /// <summary>unpaid, partial, full.</summary>
    [JsonPropertyName("pay_status")] public string PayStatus { get; set; } = "unpaid";
    /// <summary>1.0.3 the payment section of the order (a search shows every section): pending, credit, samples, completed.</summary>
    [JsonPropertyName("section")] public string Section { get; set; } = "";
    [JsonIgnore] public string SectionText => Section switch { "completed" => "FULLY PAID", "credit" => "PAY AFTER JOB", "samples" => "SAMPLE", "pending" => "PENDING", _ => "" };
    [JsonPropertyName("full_paid_at")] public DateTimeOffset? FullPaidAt { get; set; }
    [JsonPropertyName("full_paid_by_name")] public string FullPaidByName { get; set; } = "";
    /// <summary>"approved" (verified), "pending" (waiting for Finance) or "" (none) - for the ADV / FULL indicators.</summary>
    [JsonPropertyName("adv_state")] public string AdvState { get; set; } = "";
    [JsonPropertyName("full_state")] public string FullState { get; set; } = "";
    [JsonIgnore] public bool HasAdv => AdvState.Length > 0;
    [JsonIgnore] public bool HasFull => FullState.Length > 0;
    [JsonPropertyName("waiting")] public int Waiting { get; set; }
    /// <summary>v0.6.9 payment terms in force: advance, credit (pay after the job), sample; set for this order or from the customer.</summary>
    [JsonPropertyName("terms")] public string Terms { get; set; } = "advance";
    [JsonPropertyName("terms_set")] public bool TermsSet { get; set; }
    [JsonPropertyName("credit_days")] public int CreditDays { get; set; } = 30;
    [JsonPropertyName("credit_limit")] public decimal CreditLimit { get; set; }
    /// <summary>Pay after the job: when the balance is due (job done or delivery + credit days).</summary>
    [JsonPropertyName("due_date")] public string? DueDateText { get; set; }
    [JsonIgnore] public DateTime? DueDate => DateTime.TryParse(DueDateText, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d.Date : null;
    [JsonIgnore] public bool IsCredit => Terms == "credit";
    [JsonIgnore] public bool IsSampleOrder => Terms == "sample";
    /// <summary>Rs 1.00 or less: really a sample (suggested, not changed by itself).</summary>
    [JsonIgnore] public bool LooksLikeSample => !IsSampleOrder && ((Total > 0 && Total <= 1) || (Paid + Pending > 0 && Paid + Pending <= 1));
    [JsonIgnore] public bool IsOverdue => IsCredit && Balance > 0 && DueDate is { } d && d < DateTime.Today;

    [JsonIgnore] public decimal Balance => Math.Max(0, Total - Paid);
    [JsonIgnore] public DateTime? DeliveryDate =>
        DateTime.TryParseExact(DeliveryDateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}

public sealed class CustomerRow
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("phone")] public string Phone { get; set; } = "";
    /// <summary>v0.5: address lines (one per line).</summary>
    [JsonPropertyName("address")] public string Address { get; set; } = "";
    [JsonPropertyName("created_by")] public string? CreatedBy { get; set; }
    [JsonPropertyName("created_by_name")] public string CreatedByName { get; set; } = "";
    /// <summary>v0.6.9 payment terms: advance (default) or credit = pays after the job (dealers); days to pay; credit limit (0 = none).</summary>
    [JsonPropertyName("pay_terms")] public string PayTerms { get; set; } = "advance";
    [JsonPropertyName("credit_days")] public int CreditDays { get; set; } = 30;
    [JsonPropertyName("credit_limit")] public decimal CreditLimit { get; set; }
    [JsonIgnore] public bool IsCredit => PayTerms == "credit";
    [JsonIgnore] public string TermsText => IsCredit ? $"Pays after the job · {CreditDays} days" + (CreditLimit > 0 ? $" · limit Rs {Money.Text(CreditLimit)}" : "") : "Advance";
    [JsonIgnore] public string AddressOneLine => string.Join(", ", Address.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    [JsonIgnore] public bool HasAddress => Address.Trim().Length > 0;
    public override string ToString() => Name;
}

/// <summary>Money and dates the same way everywhere in PAYS.</summary>
public static class Money
{
    public static string Text(decimal v) => v.ToString("#,##0.00", CultureInfo.InvariantCulture);
    public static string Rs(decimal v) => "Rs " + Text(v);
    /// <summary>"1,350" "1350.5" "Rs 1,350.00" → 1350.5; anything else → null.</summary>
    public static decimal? Parse(string? s)
    {
        var t = new string((s ?? "").Where(c => char.IsDigit(c) || c == '.').ToArray());
        if (t.Length == 0) return null;
        return decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? Math.Round(v, 2) : null;
    }
    /// <summary>"02-Dec-26".</summary>
    public static string ShortDate(DateTime? d) => d?.ToString("dd-MMM-yy", CultureInfo.InvariantCulture) ?? "-";
    public static string ShortDate(DateTimeOffset? d) => d == null ? "-" : ShortDate(d.Value.ToLocalTime().DateTime);
}
