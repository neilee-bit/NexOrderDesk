using System.Text.Json;
namespace NexOrderDesk.Cloud;

/// <summary>
/// Everything PromoSys asks the server, in one place (typed calls over <see cref="CloudClient"/>).
/// The server checks every permission again, so a call the user may not make simply fails with a clear message.
/// </summary>
public sealed class PromoApi
{
    public static PromoApi Instance { get; } = new(CloudClient.Instance);
    public PromoApi(CloudClient client) { Client = client; }
    public CloudClient Client { get; }

    private static string Q(string s) => Uri.EscapeDataString(s);

    // ------------------------------------------------------------------ session
    public async Task<Profile> SignInAsync(string code, CancellationToken ct = default)
    {
        var s = await Client.SignInWithCodeAsync(code, ct).ConfigureAwait(false);
        var me = await MyProfileAsync(s.UserId, ct).ConfigureAwait(false);
        if (me == null) { Client.SignOut(); throw new CloudException("This access code has no PromoSys account. Ask the Admin."); }
        if (!me.Active) { Client.SignOut(); throw new CloudException("This account is switched off. Ask the Admin."); }
        return me;
    }

    public async Task<Profile?> MyProfileAsync(string userId, CancellationToken ct = default) =>
        (await Client.GetAsync<List<Profile>>($"profiles?select=*&id=eq.{Q(userId)}", ct).ConfigureAwait(false)).FirstOrDefault();

    // ------------------------------------------------------------------ lists
    private const string Cols = OrderRow.ListColumns;

    /// <summary>Order Clerk: submitted orders, oldest activity first (new and edited ones at the bottom).</summary>
    public Task<List<OrderRow>> IncomingAsync(CancellationToken ct = default) =>
        Client.GetAsync<List<OrderRow>>($"orders?select={Cols}&status=eq.submitted&order=activity_at.asc", ct);

    /// <summary>Approved orders (Order Progress, Approved Orders), newest approval first.</summary>
    /// <param name="changedSince">Only orders changed after this time (incremental refresh), or null for all.</param>
    public Task<List<OrderRow>> ApprovedAsync(int limit = 1000, DateTimeOffset? changedSince = null, CancellationToken ct = default) =>
        Client.GetAsync<List<OrderRow>>($"orders?select={Cols}&status=eq.approved&order=approved_at.desc&limit={limit}" +
            (changedSince is { } t ? "&updated_at=gt." + Q(t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", System.Globalization.CultureInfo.InvariantCulture)) : ""), ct);

    /// <summary>Marketing: the user's own orders, latest activity first.</summary>
    public Task<List<OrderRow>> MineAsync(string userId, CancellationToken ct = default) =>
        Client.GetAsync<List<OrderRow>>($"orders?select={Cols}&created_by=eq.{Q(userId)}&origin=eq.marketing&order=activity_at.desc", ct);

    public async Task<OrderRow?> OrderAsync(string id, CancellationToken ct = default) =>
        (await Client.GetAsync<List<OrderRow>>($"orders?select=*&id=eq.{Q(id)}", ct).ConfigureAwait(false)).FirstOrDefault();

    public async Task<OrderRow?> FindApprovedByNumberAsync(string number, CancellationToken ct = default) =>
        (await Client.GetAsync<List<OrderRow>>($"orders?select={Cols}&status=eq.approved&order_number=ilike.{Q(number.Trim())}&limit=1", ct)
            .ConfigureAwait(false)).FirstOrDefault();

    public async Task<OrderFinance?> FinanceAsync(string orderId, CancellationToken ct = default) =>
        (await Client.GetAsync<List<OrderFinance>>($"order_finance?select=*&order_id=eq.{Q(orderId)}", ct).ConfigureAwait(false)).FirstOrDefault();

    public Task<List<StageEvent>> StageEventsAsync(string orderId, CancellationToken ct = default) =>
        Client.GetAsync<List<StageEvent>>($"stage_events?select=*&order_id=eq.{Q(orderId)}&order=done_at.asc", ct);

    public Task<List<OrderEvent>> OrderEventsAsync(string orderId, CancellationToken ct = default) =>
        Client.GetAsync<List<OrderEvent>>($"order_events?select=*&order_id=eq.{Q(orderId)}&order=created_at.asc", ct);

    /// <summary>Notifications for the user that are not read yet (approvals / rejections for Marketing ...).</summary>
    public Task<List<OrderEvent>> UnreadAsync(string userId, CancellationToken ct = default) =>
        Client.GetAsync<List<OrderEvent>>($"order_events?select=*&for_user=eq.{Q(userId)}&read_at=is.null&order=created_at.asc", ct);

    public Task MarkReadAsync(IEnumerable<long> ids, CancellationToken ct = default) =>
        Client.RpcAsync("mark_events_read", new Dictionary<string, object?> { ["p_ids"] = ids.ToArray() }, ct);

    public Task<List<DocumentRow>> DocumentsAsync(string? orderId = null, CancellationToken ct = default) =>
        Client.GetAsync<List<DocumentRow>>("documents?select=*&order=created_at.desc" + (orderId != null ? $"&order_id=eq.{Q(orderId)}" : "&limit=1000"), ct);

    // ------------------------------------------------------------------ workflow
    public Task<OrderRow> SaveMarketingAsync(string? id, string typeId, string typeName, string layout,
        JsonElement sheet, string price, JsonElement advance, bool submit, CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("save_marketing_order", new Dictionary<string, object?>
        {
            ["p_id"] = id,
            ["p_order"] = new Dictionary<string, object?> { ["order_type_id"] = typeId, ["order_type_name"] = typeName, ["layout"] = layout },
            ["p_sheet"] = sheet,
            ["p_finance"] = new Dictionary<string, object?> { ["price"] = price, ["advance"] = advance },
            ["p_submit"] = submit,
        }, ct);

    public Task<OrderRow> ApproveAsync(string? id, OrderHeader header, JsonElement sheet, string? pdfPath, string? fileName,
        CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("approve_order", new Dictionary<string, object?>
        {
            ["p_id"] = id, ["p_order"] = header.ToJson(), ["p_sheet"] = sheet, ["p_pdf_path"] = pdfPath, ["p_file_name"] = fileName,
        }, ct);

    public Task<OrderRow> UpdateApprovedAsync(string id, OrderHeader header, JsonElement sheet, string? pdfPath, string? fileName,
        CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("update_approved_order", new Dictionary<string, object?>
        {
            ["p_id"] = id, ["p_order"] = header.ToJson(), ["p_sheet"] = sheet, ["p_pdf_path"] = pdfPath, ["p_file_name"] = fileName,
        }, ct);

    public Task<OrderRow> DeclineAsync(string id, string reason, CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("decline_order", new Dictionary<string, object?> { ["p_id"] = id, ["p_reason"] = reason }, ct);

    public Task<int> SuggestNumberAsync(CancellationToken ct = default) =>
        Client.RpcAsync<int>("suggest_order_number", new Dictionary<string, object?>(), ct);

    public Task<OrderRow> CompleteStageAsync(string orderId, string stage, CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("complete_stage", new Dictionary<string, object?> { ["p_order"] = orderId, ["p_stage"] = stage }, ct);

    public Task<OrderRow> UndoLastStageAsync(string orderId, CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("undo_last_stage", new Dictionary<string, object?> { ["p_order"] = orderId }, ct);

    public Task DeleteMyOrderAsync(string id, CancellationToken ct = default) =>
        Client.RpcAsync("delete_my_order", new Dictionary<string, object?> { ["p_id"] = id }, ct);

    // ------------------------------------------------------------------ admin
    public Task<List<Profile>> ProfilesAsync(CancellationToken ct = default) =>
        Client.GetAsync<List<Profile>>("profiles?select=*&order=department.asc,display_name.asc", ct);

    public Task<List<Department>> DepartmentsAsync(CancellationToken ct = default) =>
        Client.GetAsync<List<Department>>("departments?select=*&order=sort.asc,name.asc", ct);

    public Task<Department?> AddDepartmentAsync(string key, string name, int sort, CancellationToken ct = default) =>
        Client.InsertAsync<Department>("departments", new { key, name, sort }, ct);

    public async Task<Profile?> UpdateProfileAsync(Profile p, CancellationToken ct = default) =>
        (await Client.PatchAsync<Profile>("profiles", $"id=eq.{Q(p.Id)}", PermissionBody(p), ct).ConfigureAwait(false)).FirstOrDefault();

    private static Dictionary<string, object?> PermissionBody(Profile p) => new()
    {
        ["display_name"] = p.DisplayName.Trim(),
        ["department"] = p.Department,
        ["is_admin"] = p.IsAdmin,
        ["can_view_sheets"] = p.CanViewSheets,
        ["can_view_progress"] = p.CanViewProgress,
        ["sheet_role"] = p.SheetRole,
        ["can_switch_layout"] = p.CanSwitchLayout,
        ["stage_permissions"] = Workflow.CleanPermissions(p.Department, p.StagePermissions),
        ["active"] = p.Active,
    };

    /// <summary>Creates a user and returns (user id, access code). The code is only shown this once.</summary>
    public async Task<(string UserId, string Code)> CreateUserAsync(Profile p, CancellationToken ct = default)
    {
        var body = PermissionBody(p); body["action"] = "create";
        var r = await Client.FunctionAsync("admin-users", body, ct).ConfigureAwait(false);
        return (Str(r, "user_id"), Str(r, "code"));
    }

    public async Task<string> ResetCodeAsync(string userId, CancellationToken ct = default) =>
        Str(await Client.FunctionAsync("admin-users", new { action = "reset_code", user_id = userId }, ct).ConfigureAwait(false), "code");

    public async Task DeleteUserAsync(string userId, CancellationToken ct = default) =>
        await Client.FunctionAsync("admin-users", new { action = "delete", user_id = userId }, ct).ConfigureAwait(false);

    private static string Str(JsonElement e, string key)
    {
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString() ?? "";
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("error", out var err)) throw new CloudException(err.GetString() ?? "Server error");
        throw new CloudException("The server sent an unexpected answer.");
    }
}

/// <summary>The order header fields the Order Clerk fills in (sent with the approval).</summary>
public sealed class OrderHeader
{
    public string OrderNumber { get; set; } = "";
    public string OrderName { get; set; } = "";
    public string Customer { get; set; } = "";
    public string CustomerNumber { get; set; } = "";
    public string Coordinator { get; set; } = "";
    public DateTime? DeliveryDate { get; set; }
    public string OrderTypeId { get; set; } = "";
    public string OrderTypeName { get; set; } = "";
    public string Layout { get; set; } = "";

    public Dictionary<string, object?> ToJson() => new()
    {
        ["order_number"] = OrderNumber, ["order_name"] = OrderName, ["customer"] = Customer, ["customer_number"] = CustomerNumber,
        ["coordinator"] = Coordinator, ["delivery_date"] = DeliveryDate?.ToString("yyyy-MM-dd"),
        ["order_type_id"] = OrderTypeId, ["order_type_name"] = OrderTypeName, ["layout"] = Layout,
    };
}
