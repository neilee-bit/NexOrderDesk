using System.Text.Json.Serialization;
namespace NexOrderDesk.Cloud;

/// <summary>v0.6 task / message to a section (table tasks).</summary>
public sealed class TaskRow
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("body")] public string Body { get; set; } = "";
    [JsonPropertyName("to_department")] public string? ToDepartment { get; set; }
    [JsonPropertyName("order_id")] public string? OrderId { get; set; }
    [JsonPropertyName("order_number")] public string OrderNumber { get; set; } = "";
    [JsonPropertyName("important")] public bool Important { get; set; }
    [JsonPropertyName("due_date")] public string? DueDateText { get; set; }
    [JsonPropertyName("done")] public bool Done { get; set; }
    [JsonPropertyName("done_by_name")] public string DoneByName { get; set; } = "";
    [JsonPropertyName("done_at")] public DateTimeOffset? DoneAt { get; set; }
    [JsonPropertyName("created_by")] public string? CreatedBy { get; set; }
    [JsonPropertyName("created_by_name")] public string CreatedByName { get; set; } = "";
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }

    [JsonIgnore] public DateTime? DueDate =>
        DateTime.TryParseExact(DueDateText, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : null;
    [JsonIgnore] public string ToText => ToDepartment is { Length: > 0 } d ? "To " + DepartmentNames.Of(d) : "To everyone";

    // v0.6.12 the board
    /// <summary>todo, in_progress, checking, done.</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "todo";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    /// <summary>low, medium, high, urgent.</summary>
    [JsonPropertyName("priority")] public string Priority { get; set; } = "medium";
    [JsonPropertyName("assigned_to")] public string? AssignedTo { get; set; }
    [JsonPropertyName("assigned_name")] public string AssignedName { get; set; } = "";
    [JsonPropertyName("needs_approval")] public bool NeedsApproval { get; set; }
    [JsonPropertyName("approved_by_name")] public string ApprovedByName { get; set; } = "";
    [JsonPropertyName("approved_at")] public DateTimeOffset? ApprovedAt { get; set; }
    [JsonPropertyName("position")] public double Position { get; set; }
    [JsonPropertyName("updated_at")] public DateTimeOffset? UpdatedAt { get; set; }
    [JsonPropertyName("comment_count")] public int CommentCount { get; set; }

    public TaskRow Copy() => (TaskRow)MemberwiseClone();
}

/// <summary>v0.6.12 a line of a task's history: created, moved, edited, assigned, comment, approved, sent back.</summary>
public sealed class TaskActivityRow
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("task_id")] public string TaskId { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("from_status")] public string? FromStatus { get; set; }
    [JsonPropertyName("to_status")] public string? ToStatus { get; set; }
    [JsonPropertyName("actor_name")] public string ActorName { get; set; } = "";
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>v0.6.12 someone a task can be assigned to.</summary>
public sealed class TaskPerson
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = "";
    [JsonPropertyName("department")] public string Department { get; set; } = "";
    public override string ToString() => DisplayName;
}

/// <summary>v0.6 note of a section on an order (why it is late, what it waits for).</summary>
public sealed class OrderNoteRow
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("order_id")] public string OrderId { get; set; } = "";
    [JsonPropertyName("stage_key")] public string StageKey { get; set; } = "";
    [JsonPropertyName("department")] public string Department { get; set; } = "";
    [JsonPropertyName("note")] public string Note { get; set; } = "";
    [JsonPropertyName("created_by")] public string? CreatedBy { get; set; }
    [JsonPropertyName("created_by_name")] public string CreatedByName { get; set; } = "";
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }
    [JsonIgnore] public string StageName => StageKey.Length > 0 ? Workflow.NameOf(StageKey) : DepartmentNames.Of(Department);
    [JsonIgnore] public string WhenText => CreatedAt.ToLocalTime().ToString("dd MMM HH:mm");
}

/// <summary>A row of report_income.</summary>
public sealed class IncomeRow
{
    [JsonPropertyName("period")] public string PeriodText { get; set; } = "";
    [JsonPropertyName("received")] public decimal Received { get; set; }
    [JsonPropertyName("waiting")] public decimal Waiting { get; set; }
    [JsonPropertyName("payments")] public int Payments { get; set; }
    [JsonPropertyName("orders")] public int Orders { get; set; }
    [JsonPropertyName("order_value")] public decimal OrderValue { get; set; }
    [JsonIgnore] public DateTime Period =>
        DateTime.TryParseExact(PeriodText, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : DateTime.MinValue;
}

/// <summary>A row of customer_orders (Owners / Finance / Admin).</summary>
public sealed class CustomerOrderRow
{
    [JsonPropertyName("order_id")] public string OrderId { get; set; } = "";
    [JsonPropertyName("order_number")] public string OrderNumber { get; set; } = "";
    [JsonPropertyName("order_name")] public string OrderName { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("production_status")] public string ProductionStatus { get; set; } = "";
    [JsonPropertyName("delivery_date")] public string? DeliveryDateText { get; set; }
    [JsonPropertyName("approved_at")] public DateTimeOffset? ApprovedAt { get; set; }
    [JsonPropertyName("total")] public decimal Total { get; set; }
    [JsonPropertyName("paid")] public decimal Paid { get; set; }
    [JsonPropertyName("pending")] public decimal Pending { get; set; }
    [JsonPropertyName("pay_status")] public string PayStatus { get; set; } = "";
    [JsonPropertyName("waiting")] public decimal Waiting { get; set; }
}

/// <summary>A row of outstanding_customers.</summary>
public sealed class OutstandingRow
{
    [JsonPropertyName("customer")] public string Customer { get; set; } = "";
    [JsonPropertyName("orders")] public int Orders { get; set; }
    [JsonPropertyName("total")] public decimal Total { get; set; }
    [JsonPropertyName("paid")] public decimal Paid { get; set; }
    [JsonPropertyName("pending")] public decimal Pending { get; set; }
    [JsonPropertyName("oldest")] public string? OldestText { get; set; }
}

/// <summary>Something the quotation assistant was taught (a price, a fact, a term).</summary>
public sealed class AgentMemoryRow
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "fact";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("created_by")] public string? CreatedBy { get; set; }
    [JsonPropertyName("created_by_name")] public string CreatedByName { get; set; } = "";
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Department keys → names (filled from the departments table, with the built-in names as fallback).</summary>
public static class DepartmentNames
{
    private static readonly Dictionary<string, string> Names = new()
    {
        ["owner"] = "Owners", ["admin"] = "Admin", ["order_clerk"] = "Order Clerk", ["marketing"] = "Marketing", ["design"] = "Design",
        ["printing"] = "Printing", ["pressing"] = "Sublimation Pressing", ["production_manager"] = "Production Manager", ["finance"] = "Finance",
    };
    public static string Of(string? key) => key != null && Names.TryGetValue(key, out var n) ? n : key ?? "";
    public static void Set(IEnumerable<Department> depts) { foreach (var d in depts) Names[d.Key] = d.Name; }
    public static IReadOnlyDictionary<string, string> All => Names;
}

/// <summary>An invoice from the billing system (Customer History Report), imported into the cloud; Admin / Owners / Finance.</summary>
public sealed class CustomerInvoiceRow
{
    [JsonPropertyName("invoice_no")] public string InvoiceNo { get; set; } = "";
    [JsonPropertyName("customer_id")] public string? CustomerId { get; set; }
    [JsonPropertyName("customer")] public string Customer { get; set; } = "";
    [JsonPropertyName("phone")] public string Phone { get; set; } = "";
    [JsonPropertyName("product_line")] public string ProductLine { get; set; } = "";
    [JsonPropertyName("invoice_date")] public string? InvoiceDate { get; set; }
    [JsonPropertyName("due_date")] public string? DueDate { get; set; }
    [JsonPropertyName("amount")] public decimal Amount { get; set; }
    [JsonPropertyName("paid")] public decimal Paid { get; set; }
    [JsonPropertyName("adjustments")] public decimal Adjustments { get; set; }
    [JsonPropertyName("final_amount")] public decimal FinalAmount { get; set; }
    [JsonPropertyName("outstanding")] public decimal Outstanding { get; set; }

    /// <summary>v0.6.15 the PromoSys order behind the line (the reports are built from the orders, not a PDF any more).</summary>
    [JsonIgnore] public string? OrderId { get; set; }
    [JsonIgnore] public string OrderTitle { get; set; } = "";
    [JsonIgnore] public string NumberText => InvoiceNo.StartsWith('#') ? "Order " + InvoiceNo : "INV " + InvoiceNo.TrimStart('0');
    [JsonIgnore] public string DetailText => string.Join("  ·  ", new[]
    {
        OrderTitle, ProductLine, DateTime.TryParse(InvoiceDate, out var d) ? d.ToString("dd MMM yyyy") : "",
        DateTime.TryParse(DueDate, out var due) ? "due " + due.ToString("dd MMM yyyy") : "",
        Adjustments != 0 ? "deductions / additions " + Money.Rs(Adjustments) : "",
    }.Where(x => x.Length > 0));
    [JsonIgnore] public string AmountText => Money.Rs(FinalAmount);
    [JsonIgnore] public string PaidText => Money.Rs(Paid);
    [JsonIgnore] public string OutstandingText => Outstanding > 0 ? Money.Rs(Outstanding) : Outstanding < 0 ? Money.Rs(Outstanding) + " (over)" : "Paid";
    [JsonIgnore] public bool HasOutstanding => Outstanding > 0;
}

/// <summary>What an update from a report PDF changed.</summary>
public sealed class BillingImportResult
{
    [JsonPropertyName("rows")] public int Rows { get; set; }
    [JsonPropertyName("added")] public int Added { get; set; }
    [JsonPropertyName("updated")] public int Updated { get; set; }
    [JsonPropertyName("unchanged")] public int Unchanged { get; set; }
    [JsonPropertyName("new_customers")] public int NewCustomers { get; set; }
    [JsonPropertyName("phones_added")] public int PhonesAdded { get; set; }
}

/// <summary>A past update from a report PDF (billing_imports).</summary>
public sealed class BillingImportRow
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("file_name")] public string FileName { get; set; } = "";
    [JsonPropertyName("generated_on")] public string GeneratedOn { get; set; } = "";
    [JsonPropertyName("rows")] public int Rows { get; set; }
    [JsonPropertyName("added")] public int Added { get; set; }
    [JsonPropertyName("updated")] public int Updated { get; set; }
    [JsonPropertyName("new_customers")] public int NewCustomers { get; set; }
    [JsonPropertyName("imported_by_name")] public string ImportedBy { get; set; } = "";
    [JsonPropertyName("imported_at")] public DateTimeOffset ImportedAt { get; set; }
    [JsonIgnore] public string KindName => Kind == "outstanding" ? "Total Outstanding Report" : "Customer History Report";
}

/// <summary>v0.6.9 a payment received for, or a correction of, a billing-system invoice (invoice_changes).</summary>
public sealed class InvoiceChangeRow
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("invoice_no")] public string InvoiceNo { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("amount")] public decimal Amount { get; set; }
    [JsonPropertyName("paid_on")] public string? PaidOn { get; set; }
    [JsonPropertyName("note")] public string Note { get; set; } = "";
    [JsonPropertyName("by_name")] public string ByName { get; set; } = "";
    [JsonPropertyName("at")] public DateTimeOffset At { get; set; }
    [JsonIgnore] public bool IsPayment => Kind == "payment";
    [JsonIgnore] public string WhatText => IsPayment ? $"Received Rs {Money.Text(Amount)}" + (DateTime.TryParse(PaidOn, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? " on " + Money.ShortDate(d) : "")
                                                     : "Corrected" + (Amount != 0 ? $" (outstanding {(Amount > 0 ? "+" : "")}{Money.Text(Amount)})" : "");
    [JsonIgnore] public string ByText => $"{ByName} · {At.ToLocalTime():dd-MMM-yy HH:mm}" + (Note.Length > 0 ? " · " + Note : "");
}


/// <summary>v0.6.13 the Build Brain settings row.</summary>
public sealed class BbConfigRow
{
    [System.Text.Json.Serialization.JsonPropertyName("config")] public System.Text.Json.JsonElement? Config { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("version")] public int Version { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("updated_at")] public DateTimeOffset UpdatedAt { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("updated_by_name")] public string UpdatedByName { get; set; } = "";
}
