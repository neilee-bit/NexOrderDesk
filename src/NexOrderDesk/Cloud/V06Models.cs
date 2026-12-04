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
