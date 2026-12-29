using System.Text.Json.Serialization;
namespace NexOrderDesk.Cloud;

// Rows of the online database (Supabase / Postgres). Column names are snake_case, as in
// cloud/supabase/migrations/0001_promosys_init.sql. These classes contain no UI code.

/// <summary>A signed-in user with department and permissions (table "profiles").</summary>
public sealed class Profile
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = "";
    [JsonPropertyName("department")] public string Department { get; set; } = "";
    [JsonPropertyName("is_admin")] public bool IsAdmin { get; set; }
    [JsonPropertyName("can_view_sheets")] public bool CanViewSheets { get; set; }
    [JsonPropertyName("can_view_progress")] public bool CanViewProgress { get; set; }
    /// <summary>"none", "clerk" or "marketing" - the Order Sheets layout this user works in.</summary>
    [JsonPropertyName("sheet_role")] public string SheetRole { get; set; } = "none";
    [JsonPropertyName("can_switch_layout")] public bool CanSwitchLayout { get; set; }
    [JsonPropertyName("stage_permissions")] public List<string> StagePermissions { get; set; } = new();
    [JsonPropertyName("active")] public bool Active { get; set; } = true;
    [JsonPropertyName("can_view_approved")] public bool CanViewApproved { get; set; }
    [JsonPropertyName("can_view_declined")] public bool CanViewDeclined { get; set; }
    [JsonPropertyName("can_view_history")] public bool CanViewHistory { get; set; }
    /// <summary>Section leader: manages the people (sections, active) of the own department.</summary>
    [JsonPropertyName("is_section_leader")] public bool IsSectionLeader { get; set; }
    /// <summary>v0.3 Finance Checking: checks price, advance and payment documents of Marketing orders (read-only).</summary>
    [JsonPropertyName("can_finance_check")] public bool CanFinanceCheck { get; set; }
    /// <summary>Profile picture: small JPEG as base64 ("" = initials).</summary>
    [JsonPropertyName("avatar")] public string Avatar { get; set; } = "";
    [JsonPropertyName("code_hint")] public string CodeHint { get; set; } = "";
    /// <summary>1.0.3 the name to sign in with: first name + serial code, e.g. "kamal-7K2Q" (the Admin can change it).</summary>
    [JsonPropertyName("login_name")] public string? LoginName { get; set; }
    /// <summary>1.0.3 an Admin who signs in with a password (instead of the access code).</summary>
    [JsonPropertyName("has_password")] public bool HasPassword { get; set; }
    [JsonIgnore] public string LoginText => string.IsNullOrWhiteSpace(LoginName) ? "" : LoginName!;
    /// <summary>1.0.3 when the person made their own password (null: still the access code).</summary>
    [JsonPropertyName("password_set_at")] public DateTimeOffset? PasswordSetAt { get; set; }
    /// <summary>1.0.3 may select and copy text and pictures on order sheets.</summary>
    [JsonPropertyName("can_copy_sheets")] public bool CanCopySheets { get; set; }
    /// <summary>1.0.3 Vice-Admin: adds users and deletes orders (no other Admin settings).</summary>
    [JsonPropertyName("is_vice_admin")] public bool IsViceAdmin { get; set; }
    /// <summary>1.0.3 approves new orders when order approval is on.</summary>
    [JsonPropertyName("can_approve_orders")] public bool CanApproveOrders { get; set; }
    [JsonIgnore] public bool CanDeleteOrders => IsAdmin || IsViceAdmin;
    [JsonIgnore] public string PasswordShort => string.IsNullOrWhiteSpace(LoginName) ? "" : HasPassword ? "  · password" : "  · code";
    [JsonIgnore] public bool CanAddUsers => IsAdmin || IsViceAdmin;
    [JsonIgnore] public string PasswordText => HasPassword ? "Own password" + (PasswordSetAt is { } at ? $" (made {at.ToLocalTime():d MMM yyyy})" : "") : "Access code (makes a password at the next sign-in)";
    [JsonPropertyName("created_at")] public DateTimeOffset? CreatedAt { get; set; }

    // ---- what the interface may show (the database enforces the same rules)
    [JsonIgnore] public bool SeesSheets => Active && (IsAdmin || CanViewSheets);
    [JsonIgnore] public bool SeesProgress => Active && (IsAdmin || CanViewProgress);
    /// <summary>Order Clerk layout available: clerk role, or Admin-authorised to switch layouts.</summary>
    [JsonIgnore] public bool CanUseClerk => SeesSheets && CanViewSheets && (SheetRole == "clerk" || CanSwitchLayout);
    [JsonIgnore] public bool CanUseMarketing => SeesSheets && CanViewSheets && (SheetRole == "marketing" || CanSwitchLayout);
    [JsonIgnore] public bool CanSwitch => CanUseClerk && CanUseMarketing;
    [JsonIgnore] public bool IsProductionManager => Department == Workflow.ProductionManagerDept;
    [JsonIgnore] public bool SeesApproved => Active && (IsAdmin || CanViewApproved);
    [JsonIgnore] public bool SeesDeclined => Active && (IsAdmin || CanViewDeclined);
    [JsonIgnore] public bool SeesHistory => Active && (IsAdmin || CanViewHistory);
    [JsonIgnore] public bool CanManageUsers => Active && (IsAdmin || IsSectionLeader || IsViceAdmin);
    [JsonIgnore] public bool SeesFinance => Active && (IsAdmin || CanFinanceCheck);
    /// <summary>1.0.1 the Admin, the Production Manager or whoever gives the Final approval: completes an order from the daily schedule.</summary>
    [JsonIgnore] public bool CanCompleteOrders => Active && (IsAdmin || Department == "production_manager" || StagePermissions.Contains("final_approval"));
    /// <summary>1.0.1 who sees the daily schedule: those who can complete orders, and the Order Clerk.</summary>
    [JsonIgnore] public bool SeesSchedule => CanCompleteOrders || (Active && CanUseClerk);
    public bool HasStage(string key) => Active && StagePermissions.Contains(key);
    /// <summary>v0.6.14 an ordinary production employee (a department's own work only - no office, finance or admin role).</summary>
    [JsonIgnore] public bool IsDeptWorker => Active && !IsAdmin && !CanUseClerk && !CanUseMarketing && !CanFinanceCheck && Department != Workflow.OwnerDept
                                            && !IsProductionManager && StagePermissions.Count > 0;
    /// <summary>v0.6.14 an order a department worker needs: it goes through one of their sections and has not passed it yet.</summary>
    public bool IsRelevant(OrderRow r) =>
        !IsDeptWorker || r.Stages.Any(s => StagePermissions.Contains(s) && (r.IsCompleted || string.IsNullOrEmpty(r.CurrentStage) || Workflow.SeqOf(s) >= Workflow.SeqOf(r.CurrentStage)));
    [JsonIgnore] public string CodeHintText => CodeHint.Length > 0 ? "…" + CodeHint : "";
    /// <summary>Department name for lists (filled by the Admin window).</summary>
    [JsonIgnore] public string DepartmentLabel { get; set; } = "";

    public Profile Clone()
    {
        var p = (Profile)MemberwiseClone();
        p.StagePermissions = new List<string>(StagePermissions);
        return p;
    }
}

public sealed class Department
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("sort")] public int Sort { get; set; } = 100;
    public override string ToString() => Name;
}

/// <summary>One order (table "orders"). The sheet itself (JSON) is only loaded when the order is opened.</summary>
public sealed class OrderRow
{
    /// <summary>Columns loaded for lists / dashboards (everything except the big sheet JSON).</summary>
    public const string ListColumns =
        "id,order_number,order_name,customer,customer_number,coordinator,delivery_date,order_type_id,order_type_name,layout," +
        "status,origin,submit_count,created_by,created_by_name,submitted_at,approved_at,approved_by_name,declined_at,decline_reason," +
        "current_stage,production_status,completed_at,pdf_path,activity_at,created_at,updated_at,workflow_key,workflow_stages," +
        "finance_status,finance_by_name,finance_at,finance_note,preview,print_methods,designer,finance_hold," +
        "print_approved_at,print_approved_by_name,clerk_changes,approval_state,approval_by_name,approval_note,opened_by,opened_by_name,opened_at";

    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("order_number")] public string OrderNumber { get; set; } = "";
    [JsonPropertyName("order_name")] public string OrderName { get; set; } = "";
    [JsonPropertyName("customer")] public string Customer { get; set; } = "";
    [JsonPropertyName("customer_number")] public string CustomerNumber { get; set; } = "";
    [JsonPropertyName("coordinator")] public string Coordinator { get; set; } = "";
    /// <summary>"yyyy-MM-dd" or null.</summary>
    [JsonPropertyName("delivery_date")] public string? DeliveryDateText { get; set; }
    [JsonPropertyName("order_type_id")] public string OrderTypeId { get; set; } = "";
    [JsonPropertyName("order_type_name")] public string OrderTypeName { get; set; } = "";
    [JsonPropertyName("layout")] public string Layout { get; set; } = "";
    /// <summary>draft, submitted, approved, declined.</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "draft";
    [JsonPropertyName("origin")] public string Origin { get; set; } = "marketing";
    [JsonPropertyName("submit_count")] public int SubmitCount { get; set; }
    [JsonPropertyName("created_by")] public string? CreatedBy { get; set; }
    [JsonPropertyName("created_by_name")] public string CreatedByName { get; set; } = "";
    [JsonPropertyName("submitted_at")] public DateTimeOffset? SubmittedAt { get; set; }
    [JsonPropertyName("approved_at")] public DateTimeOffset? ApprovedAt { get; set; }
    [JsonPropertyName("approved_by_name")] public string ApprovedByName { get; set; } = "";
    [JsonPropertyName("declined_at")] public DateTimeOffset? DeclinedAt { get; set; }
    [JsonPropertyName("decline_reason")] public string DeclineReason { get; set; } = "";
    [JsonPropertyName("current_stage")] public string? CurrentStage { get; set; }
    /// <summary>none, in_production, awaiting_final, completed.</summary>
    [JsonPropertyName("production_status")] public string ProductionStatus { get; set; } = "none";
    [JsonPropertyName("completed_at")] public DateTimeOffset? CompletedAt { get; set; }
    [JsonPropertyName("pdf_path")] public string? PdfPath { get; set; }
    [JsonPropertyName("activity_at")] public DateTimeOffset ActivityAt { get; set; }
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }
    [JsonPropertyName("updated_at")] public DateTimeOffset UpdatedAt { get; set; }
    [JsonPropertyName("workflow_key")] public string? WorkflowKey { get; set; }
    /// <summary>The production stages of this order (its workflow), in order. Null = all stages.</summary>
    [JsonPropertyName("workflow_stages")] public List<string>? WorkflowStages { get; set; }
    /// <summary>v0.3: not_required, pending (waiting for Finance Checking), approved (FIN. OK), rejected.</summary>
    [JsonPropertyName("finance_status")] public string FinanceStatus { get; set; } = "not_required";
    /// <summary>v0.6.1: the printing methods of the sheet, lower case ("sublimation (full) | embroidery").</summary>
    [JsonPropertyName("print_methods")] public string PrintMethods { get; set; } = "";
    /// <summary>v0.6.1: any printing method with "sublimation" in its name.</summary>
    [JsonIgnore] public bool IsSublimation => PrintMethods.Contains("sublimation", StringComparison.OrdinalIgnoreCase);
    [JsonPropertyName("finance_by_name")] public string FinanceByName { get; set; } = "";
    [JsonPropertyName("finance_at")] public DateTimeOffset? FinanceAt { get; set; }
    [JsonPropertyName("finance_note")] public string FinanceNote { get; set; } = "";
    /// <summary>v0.6.10 "Finance first": approved by the Order Clerk, waiting for FIN. OK - not printed, not in production yet.</summary>
    [JsonPropertyName("finance_hold")] public bool FinanceHold { get; set; }
    /// <summary>1.0.3 order approval: "" (not used), "pending" (waits for the approver), "approved", "declined".</summary>
    [JsonPropertyName("approval_state")] public string ApprovalState { get; set; } = "";
    [JsonPropertyName("approval_by_name")] public string ApprovalByName { get; set; } = "";
    [JsonPropertyName("approval_note")] public string ApprovalNote { get; set; } = "";
    [JsonIgnore] public bool WaitsForApproval => ApprovalState == "pending";
    /// <summary>1.0.3 the Order Clerk who has this submitted order open (and since when; older than 3 minutes = closed).</summary>
    [JsonPropertyName("opened_by")] public string? OpenedBy { get; set; }
    [JsonPropertyName("opened_by_name")] public string OpenedByName { get; set; } = "";
    [JsonPropertyName("opened_at")] public DateTimeOffset? OpenedAt { get; set; }
    [JsonIgnore] public bool IsOpenElsewhere => OpenedBy != null && OpenedAt is { } at && at > DateTimeOffset.UtcNow.AddMinutes(-3);
    /// <summary>v0.7.3 approved for printing by the approver (approval before printing).</summary>
    [JsonPropertyName("print_approved_at")] public DateTimeOffset? PrintApprovedAt { get; set; }
    [JsonPropertyName("print_approved_by_name")] public string PrintApprovedByName { get; set; } = "";
    /// <summary>v0.7.3 what the Order Clerk changed on a Marketing order before approving it.</summary>
    [JsonPropertyName("clerk_changes")] public List<ClerkChange> ClerkChanges { get; set; } = new();
    /// <summary>v0.4: hash of the first picture on the sheet (payment cards).</summary>
    [JsonPropertyName("preview")] public string Preview { get; set; } = "";
    /// <summary>v0.6.9 the designer of the order (Isuru, Nadeeja, "From the customer", ...; "" = not chosen).</summary>
    [JsonPropertyName("designer")] public string Designer { get; set; } = "";
    /// <summary>Only filled when the full order is loaded (select=*).</summary>
    [JsonPropertyName("sheet")] public System.Text.Json.JsonElement? Sheet { get; set; }

    [JsonIgnore] public DateTime? DeliveryDate =>
        DateTime.TryParseExact(DeliveryDateText, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var d) ? d : null;
    [JsonIgnore] public bool IsCompleted => ProductionStatus == "completed";
    [JsonIgnore] public bool IsResubmitted => Status == "submitted" && SubmitCount > 1;
    [JsonIgnore] public bool FinanceOk => FinanceStatus == "approved";
    [JsonIgnore] public bool WaitsForFinance => Status == "submitted" && FinanceStatus == "pending";
    /// <summary>The full sheet was moved to the company server archive (old completed order).</summary>
    [JsonIgnore] public bool SheetArchived => Sheet is { ValueKind: System.Text.Json.JsonValueKind.Object } sh && sh.TryGetProperty("archived", out _);
    [JsonIgnore] public IReadOnlyList<string> Stages => WorkflowStages is { Count: > 0 } w ? w : Workflow.AllKeys;      // v0.6.3: In Embroidery only when the order has it
}

public sealed class OrderFinance
{
    [JsonPropertyName("order_id")] public string OrderId { get; set; } = "";
    [JsonPropertyName("price")] public string Price { get; set; } = "";
    [JsonPropertyName("advance")] public System.Text.Json.JsonElement? Advance { get; set; }
    // v0.4 PAYS
    [JsonPropertyName("pricing")] public System.Text.Json.JsonElement? Pricing { get; set; }
    [JsonPropertyName("total")] public decimal Total { get; set; }
    [JsonPropertyName("paid")] public decimal Paid { get; set; }
    [JsonPropertyName("pending")] public decimal Pending { get; set; }
    [JsonPropertyName("pay_status")] public string PayStatus { get; set; } = "unpaid";
    [JsonPropertyName("full_paid_at")] public DateTimeOffset? FullPaidAt { get; set; }
    /// <summary>v0.6.9 payment terms set for this order ("" = as the customer): advance, credit, sample.</summary>
    [JsonPropertyName("terms")] public string Terms { get; set; } = "";
    [JsonPropertyName("terms_by_name")] public string TermsByName { get; set; } = "";
}

public sealed class StageEvent
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("order_id")] public string OrderId { get; set; } = "";
    [JsonPropertyName("stage_key")] public string StageKey { get; set; } = "";
    [JsonPropertyName("done_at")] public DateTimeOffset DoneAt { get; set; }
    [JsonPropertyName("done_by_name")] public string DoneByName { get; set; } = "";
    [JsonPropertyName("auto")] public bool Auto { get; set; }
    [JsonPropertyName("note")] public string Note { get; set; } = "";
}

public sealed class OrderEvent
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("order_id")] public string OrderId { get; set; } = "";
    /// <summary>submitted, resubmitted, approved, declined, stage_done, stage_undone, completed.</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("actor_name")] public string ActorName { get; set; } = "";
    [JsonPropertyName("for_user")] public string? ForUser { get; set; }
    [JsonPropertyName("read_at")] public DateTimeOffset? ReadAt { get; set; }
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }

    [JsonIgnore] public string KindText => Kind switch
    {
        "submitted" => "Submitted",
        "resubmitted" => "Re-submitted",
        "approved" => "Approved",
        "declined" => "Declined",
        "stage_done" => "Section done",
        "stage_undone" => "Section undone",
        "completed" => "Completed",
        "new_sublimation" => "New sublimation order",
        "finance_released" => "FIN. OK - ready to print",
        "finance_ok" => "FIN. OK",
        "finance_note" => "Finance note",
        _ => Kind
    };
    [JsonIgnore] public string WhenText => CreatedAt.ToLocalTime().ToString("dd MMM yyyy  HH:mm");
}

public sealed class DocumentRow
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("order_id")] public string OrderId { get; set; } = "";
    [JsonPropertyName("file_name")] public string FileName { get; set; } = "";
    [JsonPropertyName("storage_path")] public string StoragePath { get; set; } = "";
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("created_by_name")] public string CreatedByName { get; set; } = "";
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }
    [JsonIgnore] public string WhenText => CreatedAt.ToLocalTime().ToString("dd MMM yyyy  HH:mm");
}

/// <summary>A file attached to the advance payment sheet (stored in the "attachments" bucket).</summary>
public sealed class AttachmentInfo
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("type")] public string ContentType { get; set; } = "application/octet-stream";
    [JsonPropertyName("added_at")] public DateTimeOffset AddedAt { get; set; }
}

/// <summary>A production stage (table "stages"). Admin can add new ones.</summary>
public sealed class StageDef
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("seq")] public int Seq { get; set; }
    [JsonPropertyName("skippable")] public bool Skippable { get; set; }
}

/// <summary>A production workflow (table "workflows"): which stages, for which order types.</summary>
public sealed class WorkflowDef
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("stages")] public List<string> Stages { get; set; } = new();
    [JsonPropertyName("order_types")] public List<string> OrderTypes { get; set; } = new();
    /// <summary>That section's Done also gives the final approval (Cut and Print, Print and Press).</summary>
    [JsonPropertyName("complete_with_stage")] public string? CompleteWithStage { get; set; }
    [JsonPropertyName("sort")] public int Sort { get; set; } = 100;
    [JsonPropertyName("active")] public bool Active { get; set; } = true;
    public override string ToString() => Name;
    public WorkflowDef Clone() => new() { Key = Key, Name = Name, Stages = new(Stages), OrderTypes = new(OrderTypes), CompleteWithStage = CompleteWithStage, Sort = Sort, Active = Active };
}

/// <summary>A central setting (table "app_settings"): default options for every PC, company server storage.</summary>
public sealed class AppSetting
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("value")] public System.Text.Json.JsonElement Value { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("updated_at")] public DateTimeOffset UpdatedAt { get; set; }
    [JsonPropertyName("updated_by_name")] public string UpdatedByName { get; set; } = "";
}

/// <summary>v0.6.10 company setting "finance_first" (Admin): Order Clerk orders wait for FIN. OK before printing / production.</summary>
public sealed class FinanceFirstSetting
{
    [JsonPropertyName("Enabled")] public bool Enabled { get; set; } = true;
    /// <summary>v0.7.3 the one person (Finance / an Owner) who approves orders for printing ("" = any Finance / Owner).</summary>
    [JsonPropertyName("Approver")] public string Approver { get; set; } = "";
    [JsonPropertyName("ApproverName")] public string ApproverName { get; set; } = "";
}

/// <summary>v0.7.3 one change the Order Clerk made to a Marketing order (field, before, after).</summary>
public sealed class ClerkChange
{
    [JsonPropertyName("field")] public string Field { get; set; } = "";
    [JsonPropertyName("before")] public string Before { get; set; } = "";
    [JsonPropertyName("after")] public string After { get; set; } = "";
}

/// <summary>v0.7.3 a problem report or feature request (sidebar bug icon).</summary>
public sealed class FeedbackReport
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "bug";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("details")] public string Details { get; set; } = "";
    [JsonPropertyName("section")] public string Section { get; set; } = "";
    [JsonPropertyName("app_version")] public string AppVersion { get; set; } = "";
    [JsonPropertyName("picture")] public string Picture { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "open";
    [JsonPropertyName("admin_note")] public string AdminNote { get; set; } = "";
    [JsonPropertyName("created_by")] public string CreatedBy { get; set; } = "";
    [JsonPropertyName("created_by_name")] public string CreatedByName { get; set; } = "";
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }
    [JsonPropertyName("updated_at")] public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>v0.6.10 a cloud copy older than 90 days.</summary>
public sealed class MirrorObject
{
    [JsonPropertyName("bucket")] public string Bucket { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
}

/// <summary>v0.6.11 the order that already uses an order number.</summary>
public sealed class OrderNumberOwner
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("order_number")] public string OrderNumber { get; set; } = "";
    [JsonPropertyName("order_name")] public string OrderName { get; set; } = "";
    [JsonPropertyName("customer")] public string Customer { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("at")] public DateTimeOffset? At { get; set; }
    /// <summary>"Cricket club jerseys (Customer A, approved 05 Dec 2026)".</summary>
    public string Describe => (OrderName.Length > 0 ? OrderName : "(no name)")
        + " (" + string.Join(", ", new[] { Customer, (Status == "approved" ? "approved " : "sent ") + (At?.ToLocalTime().ToString("dd MMM yyyy") ?? "") }
                                        .Where(x => x.Trim().Length > 0)) + ")";
}
