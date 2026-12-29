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
    /// <summary>1.0.3 sign-in with the login name and the password (Admins) or the access code (everyone else).</summary>
    public async Task<Profile> SignInAsync(string loginName, string secret, CancellationToken ct = default)
    {
        var s = await Client.SignInWithNameAsync(loginName, secret, ct).ConfigureAwait(false);
        var me = await MyProfileAsync(s.UserId, ct).ConfigureAwait(false);
        if (me == null) { Client.SignOut(); throw new CloudException("This login has no PromoSys account. Ask the Admin."); }
        if (!me.Active) { Client.SignOut(); throw new CloudException("This account is switched off. Ask the Admin."); }
        return me;
    }

    public async Task<Profile> SignInAsync(string code, CancellationToken ct = default)
    {
        var s = await Client.SignInWithCodeAsync(code, ct).ConfigureAwait(false);
        var me = await MyProfileAsync(s.UserId, ct).ConfigureAwait(false);
        if (me == null) { Client.SignOut(); throw new CloudException("This access code has no PromoSys account. Ask the Admin."); }
        if (!me.Active) { Client.SignOut(); throw new CloudException("This account is switched off. Ask the Admin."); }
        return me;
    }

    /// <summary>Automatic sign-in with the session remembered on this PC (no access code needed).</summary>
    public async Task<Profile> ResumeAsync(string refreshToken, CancellationToken ct = default)
    {
        var s = await Client.ResumeAsync(refreshToken, ct).ConfigureAwait(false);
        var me = await MyProfileAsync(s.UserId, ct).ConfigureAwait(false);
        if (me == null || !me.Active) { Client.SignOut(); throw new CloudException("This account is not active any more. Sign in again."); }
        return me;
    }

    /// <summary>The signed-in user's profile picture (tiny JPEG as base64, "" removes it).</summary>
    public Task SetAvatarAsync(string base64, CancellationToken ct = default) =>
        Client.RpcAsync("set_my_avatar", new Dictionary<string, object?> { ["p_avatar"] = base64 }, ct);

    public async Task<Profile?> MyProfileAsync(string userId, CancellationToken ct = default) =>
        (await Client.GetAsync<List<Profile>>($"profiles?select=*&id=eq.{Q(userId)}", ct).ConfigureAwait(false)).FirstOrDefault();

    // ------------------------------------------------------------------ lists
    private const string Cols = OrderRow.ListColumns;

    /// <summary>Order Clerk: submitted orders, oldest activity first (new and edited ones at the bottom). Orders still waiting
    /// for Finance Checking are not shown - they come in as soon as Finance gives FIN. OK.</summary>
    public Task<List<OrderRow>> IncomingAsync(CancellationToken ct = default) =>
        Client.GetAsync<List<OrderRow>>($"orders?select={Cols}&status=eq.submitted&finance_status=neq.pending&order=activity_at.asc", ct);

    /// <summary>v0.5: Marketing orders the Order Clerk sees as "Pending (Finance)" - not checked by Finance yet.</summary>
    public Task<List<OrderRow>> AtFinanceAsync(CancellationToken ct = default) =>
        Client.GetAsync<List<OrderRow>>($"orders?select={Cols}&status=eq.submitted&finance_status=eq.pending&order=activity_at.asc", ct);

    // ------------------------------------------------------------------ v0.3 Finance Checking
    /// <summary>Marketing orders waiting for the payment check, oldest first.</summary>
    /// <summary>Finance Checking: Marketing orders waiting for the check, and (v0.6.5) the orders the Order Clerk added (in production).</summary>
    public Task<List<OrderRow>> FinanceQueueAsync(CancellationToken ct = default) =>
        Client.GetAsync<List<OrderRow>>($"orders?select={Cols}&status=in.(submitted,approved)&finance_status=eq.pending&order=activity_at.asc", ct);

    /// <summary>Orders Finance checked recently (approved or rejected), newest first.</summary>
    public Task<List<OrderRow>> FinanceCheckedAsync(int limit = 60, CancellationToken ct = default) =>
        Client.GetAsync<List<OrderRow>>($"orders?select={Cols}&finance_at=not.is.null&order=finance_at.desc&limit={limit}", ct);

    /// <summary>Finance: FIN. OK (to the Order Clerk) or reject with the reason (back to Marketing).</summary>
    public Task<OrderRow> FinanceReviewAsync(string id, bool ok, string note, DateTimeOffset? expected, CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("finance_review", new Dictionary<string, object?>
        {
            ["p_id"] = id, ["p_ok"] = ok, ["p_note"] = note,
            ["p_expected"] = expected?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", System.Globalization.CultureInfo.InvariantCulture),
        }, ct);

    // ------------------------------------------------------------------ v0.3 Admin: delete orders, keep the free plan small
    /// <summary>Deletes a complete order online (rows of progress, history, documents go with it). Returns its files.</summary>
    public async Task<(string Number, List<(string Bucket, string Path)> Files)> AdminDeleteOrderAsync(string id, CancellationToken ct = default)
    {
        var r = await Client.RpcAsync<JsonElement>("admin_delete_order", new Dictionary<string, object?> { ["p_id"] = id }, ct).ConfigureAwait(false);
        var files = new List<(string, string)>();
        if (r.TryGetProperty("files", out var f) && f.ValueKind == JsonValueKind.Array)
            foreach (var x in f.EnumerateArray())
                if (x.TryGetProperty("path", out var p) && p.GetString() is { Length: > 0 } path)
                    files.Add((x.TryGetProperty("bucket", out var b) ? b.GetString() ?? "documents" : "documents", path));
        return (r.TryGetProperty("order_number", out var n) ? n.GetString() ?? "" : "", files.Distinct().ToList());
    }

    public Task<JsonElement> UsageAsync(CancellationToken ct = default) =>
        Client.RpcAsync<JsonElement>("admin_usage", new Dictionary<string, object?>(), ct);

    public Task ArchiveSheetAsync(string id, string reference, CancellationToken ct = default) =>
        Client.RpcAsync("admin_archive_sheet", new Dictionary<string, object?> { ["p_id"] = id, ["p_ref"] = reference }, ct);

    public Task<int> RelocateFileAsync(string bucket, string oldPath, string newPath, CancellationToken ct = default) =>
        Client.RpcAsync<int>("admin_relocate_file", new Dictionary<string, object?> { ["p_bucket"] = bucket, ["p_old"] = oldPath, ["p_new"] = newPath }, ct);

    /// <summary>Completed orders approved before the date whose full sheet is still online (oldest first).</summary>
    public Task<List<OrderRow>> ArchivableAsync(DateTimeOffset before, int limit = 200, CancellationToken ct = default) =>
        Client.GetAsync<List<OrderRow>>($"orders?select=*&status=eq.approved&production_status=eq.completed&sheet->archived=is.null" +
            $"&approved_at=lt.{Q(before.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture))}&order=approved_at.asc&limit={limit}", ct);

    /// <summary>Every sent order (not drafts), oldest first, a page at a time (Admin: name the order folders on the server).</summary>
    public Task<List<OrderRow>> AllOrdersPageAsync(int offset, int limit = 500, CancellationToken ct = default) =>
        Client.GetAsync<List<OrderRow>>($"orders?select=id,order_number,order_name,customer,customer_number,coordinator,delivery_date,order_type_name,status," +
            $"production_status,created_at,approved_at&status=neq.draft&order=created_at.asc&offset={offset}&limit={limit}", ct);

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

    /// <summary>v0.6.11 the order that already has this number (sent or in production), or null.</summary>
    public Task<OrderNumberOwner?> OrderNumberOwnerAsync(string number, string? exceptId, CancellationToken ct = default) =>
        Client.RpcAsync<OrderNumberOwner?>("order_number_owner", new Dictionary<string, object?> { ["p_number"] = number.Trim(), ["p_except"] = exceptId }, ct);

    /// <summary>v0.6.10 an order without its sheet (quick: lists, the PAYS side of the Payments window).</summary>
    public async Task<OrderRow?> OrderHeaderAsync(string id, CancellationToken ct = default) =>
        (await Client.GetAsync<List<OrderRow>>($"orders?select={Cols}&id=eq.{Q(id)}", ct).ConfigureAwait(false)).FirstOrDefault();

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

    /// <summary>Orders that were declined at least once (newest first) - current status shows what happened next.</summary>
    public Task<List<OrderRow>> DeclinedAsync(int limit = 500, CancellationToken ct = default) =>
        Client.GetAsync<List<OrderRow>>($"orders?select={Cols}&declined_at=not.is.null&order=declined_at.desc&limit={limit}", ct);

    /// <summary>Search all orders (number, name, customer, phone) - newest first.</summary>
    public Task<List<OrderRow>> SearchOrdersAsync(string text, int limit = 200, CancellationToken ct = default)
    {
        var t = new string(text.Trim().Where(c => !"(),*\\\"".Contains(c)).ToArray());
        var p = Q("*" + t + "*");
        return Client.GetAsync<List<OrderRow>>($"orders?select={Cols}&status=neq.draft&or=(order_number.ilike.{p},order_name.ilike.{p},customer.ilike.{p},customer_number.ilike.{p})&order=created_at.desc&limit={limit}", ct);
    }

    /// <summary>Everything for the daily backup (lightweight data only - files are on the company server).</summary>
    public async Task<Dictionary<string, JsonElement>> BackupAsync(CancellationToken ct = default)
    {
        var r = new Dictionary<string, JsonElement>();
        // customers (and, for the Admin / Owners / Finance, their billing-system invoices) are kept on the company server too
        foreach (var t in new[] { "orders", "order_finance", "stage_events", "order_events", "documents", "profiles", "departments", "stages", "workflows", "app_settings",
                                  "customers", "customer_invoices", "billing_imports" })
        {
            try { r[t] = await AllRowsAsync(t, ct).ConfigureAwait(false); }
            catch (CloudException) when (t is "customer_invoices" or "billing_imports") { /* not for this user / not there yet */ }
        }
        return r;
    }

    // the key of each table, for reading it a page at a time in a fixed order
    private static readonly Dictionary<string, string> TableKeys = new()
    {
        ["app_settings"] = "key", ["departments"] = "key", ["stages"] = "key", ["workflows"] = "key", ["order_finance"] = "order_id",
        ["customer_invoices"] = "invoice_no",
    };
    /// <summary>
    /// Every row of a table: the cloud gives at most 1,000 rows per request, so bigger tables are read 1,000 at a time
    /// (in key order, so no row is missed or read twice).
    /// </summary>
    public async Task<JsonElement> AllRowsAsync(string table, CancellationToken ct = default)
    {
        const int page = 1000;
        var key = TableKeys.GetValueOrDefault(table, "id");
        var all = new List<JsonElement>();
        for (int offset = 0; ; offset += page)
        {
            var part = await Client.GetAsync<JsonElement>($"{table}?select=*&order={key}.asc&offset={offset}&limit={page}", ct).ConfigureAwait(false);
            if (part.ValueKind != JsonValueKind.Array) break;
            int n = 0;
            foreach (var e in part.EnumerateArray()) { all.Add(e.Clone()); n++; }
            if (n < page || offset > 2_000_000) break;
        }
        return JsonSerializer.SerializeToElement(all);
    }

    // ------------------------------------------------------------------ catalog (stages, workflows) and central settings
    public Task<List<StageDef>> StagesAsync(CancellationToken ct = default) =>
        Client.GetAsync<List<StageDef>>("stages?select=*&order=seq.asc", ct);
    public Task<List<WorkflowDef>> WorkflowsAsync(CancellationToken ct = default) =>
        Client.GetAsync<List<WorkflowDef>>("workflows?select=*&order=sort.asc,name.asc", ct);
    public Task<WorkflowDef?> SaveWorkflowAsync(WorkflowDef w, CancellationToken ct = default) =>
        Client.UpsertAsync<WorkflowDef>("workflows", new Dictionary<string, object?>
        {
            ["key"] = w.Key, ["name"] = w.Name.Trim(), ["stages"] = w.Stages, ["order_types"] = w.OrderTypes,
            ["complete_with_stage"] = string.IsNullOrEmpty(w.CompleteWithStage) ? null : w.CompleteWithStage,
            ["sort"] = w.Sort, ["active"] = w.Active, ["updated_at"] = DateTimeOffset.UtcNow,
        }, ct);
    public Task DeleteWorkflowAsync(string key, CancellationToken ct = default) => Client.DeleteAsync("workflows", $"key=eq.{Q(key)}", ct);
    public Task<StageDef?> AddStageAsync(string key, string name, int seq, bool skippable, CancellationToken ct = default) =>
        Client.InsertAsync<StageDef>("stages", new { key, name, seq, skippable }, ct);

    public Task<List<AppSetting>> SettingsAsync(CancellationToken ct = default) =>
        Client.GetAsync<List<AppSetting>>("app_settings?select=*", ct);
    public Task<AppSetting?> SaveSettingAsync(string key, JsonElement value, int version, string byName, CancellationToken ct = default) =>
        Client.UpsertAsync<AppSetting>("app_settings", new Dictionary<string, object?>
        {
            ["key"] = key, ["value"] = value, ["version"] = version, ["updated_at"] = DateTimeOffset.UtcNow, ["updated_by_name"] = byName,
        }, ct);

    // ------------------------------------------------------------------ v0.6 tasks, section notes, reports, customers, agent memory
    private static Dictionary<string, object?> A(params (string K, object? V)[] kv) => kv.ToDictionary(x => x.K, x => x.V);

    public Task<List<TaskRow>> TasksAsync(bool includeDone, int limit = 300, CancellationToken ct = default) =>
        Client.GetAsync<List<TaskRow>>("tasks?select=*" + (includeDone ? "" : "&done=eq.false") + $"&order=done.asc,position.asc,created_at.desc&limit={limit}", ct);
    /// <summary>v0.6.12 a card dropped in a column (expected = the column this PC saw it in; someone else moved it → error).</summary>
    public Task<TaskRow> MoveTaskAsync(string id, string status, double? position, string? expected, CancellationToken ct = default) =>
        Client.RpcAsync<TaskRow>("move_task", A(("p_id", id), ("p_status", status), ("p_position", position), ("p_expected", expected)), ct);
    public Task<List<TaskActivityRow>> TaskActivityAsync(string id, CancellationToken ct = default) =>
        Client.GetAsync<List<TaskActivityRow>>($"task_activity?select=*&task_id=eq.{Q(id)}&order=created_at.asc,id.asc&limit=300", ct);
    public Task<TaskActivityRow> AddTaskCommentAsync(string id, string text, CancellationToken ct = default) =>
        Client.RpcAsync<TaskActivityRow>("add_task_comment", A(("p_id", id), ("p_text", text)), ct);
    public Task<List<TaskPerson>> TaskPeopleAsync(CancellationToken ct = default) => Client.RpcAsync<List<TaskPerson>>("task_people", A(), ct);
    public Task<TaskRow> SaveTaskAsync(object task, CancellationToken ct = default) => Client.RpcAsync<TaskRow>("save_task", A(("p", task)), ct);
    public Task<TaskRow> SetTaskDoneAsync(string id, bool done, CancellationToken ct = default) =>
        Client.RpcAsync<TaskRow>("set_task_done", A(("p_id", id), ("p_done", done)), ct);
    public Task DeleteTaskAsync(string id, CancellationToken ct = default) => Client.RpcAsync("delete_task", A(("p_id", id)), ct);

    public Task<List<OrderNoteRow>> OrderNotesAsync(string orderId, CancellationToken ct = default) =>
        Client.GetAsync<List<OrderNoteRow>>($"order_notes?select=*&order_id=eq.{Q(orderId)}&order=created_at.desc", ct);
    public Task<List<OrderNoteRow>> RecentOrderNotesAsync(int limit = 300, CancellationToken ct = default) =>
        Client.GetAsync<List<OrderNoteRow>>($"order_notes?select=*&order=created_at.desc&limit={limit}", ct);
    public Task<OrderNoteRow> AddOrderNoteAsync(string orderId, string stage, string note, CancellationToken ct = default) =>
        Client.RpcAsync<OrderNoteRow>("add_order_note", A(("p_order", orderId), ("p_stage", stage), ("p_note", note)), ct);
    public Task DeleteOrderNoteAsync(string id, CancellationToken ct = default) => Client.RpcAsync("delete_order_note", A(("p_id", id)), ct);

    public Task<List<IncomeRow>> IncomeAsync(DateTime from, DateTime to, string group, CancellationToken ct = default) =>
        Client.RpcAsync<List<IncomeRow>>("report_income", A(("p_from", from.ToString("yyyy-MM-dd")), ("p_to", to.ToString("yyyy-MM-dd")), ("p_group", group)), ct);
    public Task<JsonElement> ReportSummaryAsync(CancellationToken ct = default) => Client.RpcAsync<JsonElement>("report_summary", A(), ct);
    public Task<List<CustomerOrderRow>> CustomerOrdersAsync(string customer, CancellationToken ct = default) =>
        Client.RpcAsync<List<CustomerOrderRow>>("customer_orders", A(("p_customer", customer)), ct);
    /// <summary>Invoices of a customer from the billing system (Admin / Owners / Finance; others get none).</summary>
    public Task<List<CustomerInvoiceRow>> CustomerInvoicesAsync(string customerId, CancellationToken ct = default) =>
        Client.GetAsync<List<CustomerInvoiceRow>>($"customer_invoices?select=*&customer_id=eq.{Uri.EscapeDataString(customerId)}&order=invoice_no.desc&limit=2000", ct);
    /// <summary>Customers and all billing-system invoices, for the copy on the company server.</summary>
    public async Task<Dictionary<string, JsonElement>> CustomersBackupAsync(CancellationToken ct = default)
    {
        var r = new Dictionary<string, JsonElement>
        {
            ["customers"] = await AllRowsAsync("customers", ct).ConfigureAwait(false),
            ["customer_invoices"] = await AllRowsAsync("customer_invoices", ct).ConfigureAwait(false),
        };
        try { r["billing_imports"] = await AllRowsAsync("billing_imports", ct).ConfigureAwait(false); } catch (CloudException) { }
        return r;
    }

    private const string InvoiceCols = "invoice_no,customer_id,customer,phone,product_line,invoice_date,due_date,amount,paid,adjustments,final_amount,outstanding";
    /// <summary>Every billing-system invoice (Customer History / Total Outstanding reports), 1,000 at a time - Admin / Owners / Finance.</summary>
    public async Task<List<CustomerInvoiceRow>> AllInvoicesAsync(CancellationToken ct = default)
    {
        const int page = 1000;
        var all = new List<CustomerInvoiceRow>();
        for (int offset = 0; ; offset += page)
        {
            var part = await Client.GetAsync<List<CustomerInvoiceRow>>($"customer_invoices?select={InvoiceCols}&order=invoice_no.asc&offset={offset}&limit={page}", ct).ConfigureAwait(false);
            all.AddRange(part);
            if (part.Count < page || offset > 2_000_000) break;
        }
        return all;
    }

    /// <summary>Updates the customers and invoices from a report PDF read in the app (one transaction).</summary>
    public Task<BillingImportResult> ImportBillingReportAsync(string kind, IEnumerable<object> rows, string file, string generatedOn, CancellationToken ct = default) =>
        Client.RpcAsync<BillingImportResult>("import_billing_report",
            A(("p_kind", kind), ("p_rows", rows.ToList()), ("p_file", file), ("p_generated", generatedOn)), ct);

    /// <summary>The last report updates (newest first).</summary>
    public Task<List<BillingImportRow>> BillingImportsAsync(int limit = 10, CancellationToken ct = default) =>
        Client.GetAsync<List<BillingImportRow>>($"billing_imports?select=*&order=imported_at.desc,id.desc&limit={limit}", ct);
    public Task<List<OutstandingRow>> OutstandingAsync(CancellationToken ct = default) =>
        Client.RpcAsync<List<OutstandingRow>>("outstanding_customers", A(), ct);
    /// <summary>Orders of a customer without money (everyone who may see the orders).</summary>
    public Task<List<OrderRow>> OrdersOfCustomerAsync(string customer, CancellationToken ct = default) =>
        Client.GetAsync<List<OrderRow>>($"orders?select={Cols}&status=not.in.(draft,declined)&customer=ilike.{Q(customer.Trim().Replace("*", ""))}&order=created_at.desc&limit=300", ct);
    /// <summary>Approved / submitted orders in a period (orders shortcut, products, calendar).</summary>
    public Task<List<OrderRow>> OrdersSinceAsync(DateTimeOffset since, int limit = 2000, CancellationToken ct = default) =>
        Client.GetAsync<List<OrderRow>>($"orders?select={Cols}&status=neq.draft&created_at=gte.{Q(since.UtcDateTime.ToString("O"))}&order=created_at.desc&limit={limit}", ct);
    /// <summary>All recent payments (Reports, Owners / Finance / Admin).</summary>
    public Task<List<PaymentRow>> PaymentsSinceAsync(DateTime from, int limit = 3000, CancellationToken ct = default) =>
        Client.GetAsync<List<PaymentRow>>($"payments?select=*&paid_on=gte.{from:yyyy-MM-dd}&order=paid_on.desc,created_at.desc&limit={limit}", ct);

    public Task<List<AgentMemoryRow>> AgentMemoryAsync(CancellationToken ct = default) =>
        Client.GetAsync<List<AgentMemoryRow>>("agent_memory?select=*&order=created_at.desc&limit=400", ct);
    public Task<AgentMemoryRow> AddAgentMemoryAsync(string kind, string text, CancellationToken ct = default) =>
        Client.RpcAsync<AgentMemoryRow>("add_agent_memory", A(("p_kind", kind), ("p_text", text)), ct);
    public Task DeleteAgentMemoryAsync(string id, CancellationToken ct = default) => Client.RpcAsync("delete_agent_memory", A(("p_id", id)), ct);
    public Task<bool> SetProviderKeyAsync(string provider, string key, CancellationToken ct = default) =>
        Client.RpcAsync<bool>("admin_set_provider_key", A(("p_provider", provider), ("p_key", key)), ct);
    public async Task<List<string>> ProviderKeysSetAsync(CancellationToken ct = default)
    {
        try { return await Client.RpcAsync<List<string>>("agent_keys_set", A(), ct).ConfigureAwait(false) ?? new(); }
        catch (CloudException) { return new(); }
    }

    // ------------------------------------------------------------------ v0.5 quotations, letterheads, AI agent, quick links
    /// <summary>A company setting as T (null when not set yet).</summary>
    public async Task<T?> SettingAsync<T>(string key, CancellationToken ct = default) where T : class
    {
        var rows = await Client.GetAsync<List<AppSetting>>($"app_settings?select=*&key=eq.{Q(key)}", ct).ConfigureAwait(false);
        var v = rows.FirstOrDefault()?.Value;
        if (v is not { ValueKind: JsonValueKind.Object or JsonValueKind.Array }) return null;
        try { return v.Value.Deserialize<T>(CloudClient.Json); } catch { return null; }
    }

    /// <summary>Admin: saves a company setting (version + 1).</summary>
    public async Task SaveSettingAsync<T>(string key, T value, CancellationToken ct = default)
    {
        var rows = await Client.GetAsync<List<AppSetting>>($"app_settings?select=key,version&key=eq.{Q(key)}", ct).ConfigureAwait(false);
        var json = JsonSerializer.SerializeToElement(value);
        await SaveSettingAsync(key, json, (rows.FirstOrDefault()?.Version ?? 0) + 1, AppSession.UserName, ct).ConfigureAwait(false);
    }

    public Task<List<QuotationRow>> QuotationsAsync(string search = "", int limit = 300, CancellationToken ct = default)
    {
        var q = "quotations?select=id,quote_no,letterhead,quote_date,valid_days,customer,customer_phone,title,total,created_by,created_by_name,created_at,updated_at"
                + $"&order=updated_at.desc&limit={limit}";
        var t = search.Trim().Replace(",", " ").Replace("(", " ").Replace(")", " ").Replace("*", " ");
        if (t.Length > 0) q += $"&or=(quote_no.ilike.*{Uri.EscapeDataString(t)}*,customer.ilike.*{Uri.EscapeDataString(t)}*,title.ilike.*{Uri.EscapeDataString(t)}*)";
        return Client.GetAsync<List<QuotationRow>>(q, ct);
    }

    public async Task<QuotationRow?> QuotationAsync(string id, CancellationToken ct = default) =>
        (await Client.GetAsync<List<QuotationRow>>($"quotations?select=*&id=eq.{Q(id)}", ct).ConfigureAwait(false)).FirstOrDefault();

    public Task<QuotationRow> SaveQuotationAsync(string? id, QuotationRow q, CancellationToken ct = default) =>
        Client.RpcAsync<QuotationRow>("save_quotation", new Dictionary<string, object?>
        {
            ["p_id"] = id,
            ["p"] = new Dictionary<string, object?>
            {
                ["quote_no"] = q.QuoteNo, ["letterhead"] = q.Letterhead, ["quote_date"] = q.QuoteDate.ToString("yyyy-MM-dd"), ["valid_days"] = q.ValidDays,
                ["customer"] = q.Customer, ["customer_phone"] = q.CustomerPhone, ["customer_address"] = q.CustomerAddress, ["title"] = q.Title,
                ["items"] = q.Items, ["discount"] = q.Discount, ["notes"] = q.Notes, ["show_payment"] = q.ShowPayment, ["chat"] = q.Chat,
                // v0.7 the letter parts were not sent, so they disappeared after Save (and from the PDF / picture)
                ["salutation"] = q.Salutation, ["intro"] = q.Intro, ["closing"] = q.Closing,
                ["sign_name"] = q.SignName, ["sign_title"] = q.SignTitle, ["sign_phone"] = q.SignPhone,
                ["show_total"] = q.ShowTotal, ["copied_from"] = q.CopiedFrom,
            },
        }, ct);

    public Task DeleteQuotationAsync(string id, CancellationToken ct = default) =>
        Client.RpcAsync("delete_quotation", new Dictionary<string, object?> { ["p_id"] = id }, ct);

    public async Task<string> NextQuoteNoAsync(CancellationToken ct = default) =>
        (await Client.RpcAsync<string?>("next_quote_no", new Dictionary<string, object?>(), ct).ConfigureAwait(false)) ?? "";

    /// <summary>Admin: stores the AI provider's API key on the server (never on the PCs). Empty removes it.</summary>
    public Task<bool> SetAgentKeyAsync(string key, CancellationToken ct = default) =>
        Client.RpcAsync<bool>("admin_set_agent_key", new Dictionary<string, object?> { ["p_key"] = key }, ct);

    public async Task<bool> AgentKeySetAsync(CancellationToken ct = default)
    {
        try { return await Client.RpcAsync<bool>("agent_key_set", new Dictionary<string, object?>(), ct).ConfigureAwait(false); }
        catch (CloudException) { return false; }
    }

    /// <summary>The quotation assistant (edge function "quote-agent").</summary>
    public Task<JsonElement> QuoteAgentAsync(object body, CancellationToken ct = default) => Client.FunctionAsync("quote-agent", body, ct);

    /// <summary>Section leader: change a member's sections (only those the leader holds) and Active.</summary>
    public Task<Profile> LeaderUpdateAsync(string userId, IEnumerable<string> stages, bool active, CancellationToken ct = default) =>
        Client.RpcAsync<Profile>("leader_update_member", new Dictionary<string, object?>
        { ["p_user"] = userId, ["p_stages"] = stages.ToArray(), ["p_active"] = active }, ct);

    public async Task<List<DocumentRow>> DocumentsAsync(string? orderId = null, CancellationToken ct = default) =>
        DistinctDocuments(await Client.GetAsync<List<DocumentRow>>("documents?select=*&order=created_at.desc" + (orderId != null ? $"&order_id=eq.{Q(orderId)}" : "&limit=1000"), ct));

    /// <summary>v0.5: the same PDF is listed once - same file, or the same PDF stored twice within two minutes (double save).</summary>
    public static List<DocumentRow> DistinctDocuments(IEnumerable<DocumentRow> docs)
    {
        var kept = new List<DocumentRow>();
        foreach (var d in docs.OrderByDescending(d => d.CreatedAt))
        {
            if (kept.Any(k => k.OrderId == d.OrderId && (k.StoragePath == d.StoragePath ||
                    (string.Equals(k.FileName, d.FileName, StringComparison.OrdinalIgnoreCase) && (k.CreatedAt - d.CreatedAt).Duration() < TimeSpan.FromMinutes(2)))))
                continue;
            kept.Add(d);
        }
        return kept;
    }

    // ------------------------------------------------------------------ workflow
    /// <summary>Marketing: saves / submits the order with its header (the server ignores any order number from Marketing).</summary>
    public Task<OrderRow> SaveMarketingAsync(string? id, OrderHeader header, JsonElement sheet, string price, JsonElement advance, bool submit,
        CancellationToken ct = default)
    {
        var h = header.ToJson();
        h.Remove("order_number");
        return Client.RpcAsync<OrderRow>("save_marketing_order", new Dictionary<string, object?>
        {
            ["p_id"] = id, ["p_order"] = h, ["p_sheet"] = sheet,
            ["p_finance"] = new Dictionary<string, object?> { ["price"] = price, ["advance"] = advance },
            ["p_submit"] = submit,
        }, ct);
    }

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

    // ------------------------------------------------------------------ v0.4 PAYS, payments, customers, order numbers
    /// <summary>The next order number in the format of the last one (never one that is used already); "" when not allowed.</summary>
    public async Task<string> NextOrderNumberAsync(CancellationToken ct = default) =>
        (await Client.RpcAsync<string?>("next_order_number", new Dictionary<string, object?>(), ct).ConfigureAwait(false)) ?? "";

    /// <summary>v0.6.1: Finance / Owners / Admin change the invoice number of a payment.</summary>
    public Task<PaymentRow> SetPaymentInvoiceAsync(string paymentId, string reference, CancellationToken ct = default) =>
        Client.RpcAsync<PaymentRow>("set_payment_invoice", new Dictionary<string, object?> { ["p_id"] = paymentId, ["p_reference"] = reference }, ct);

    /// <summary>v0.5: the next invoice number after the last one used on a payment ("" when none was used yet).</summary>
    public async Task<string> NextInvoiceNoAsync(CancellationToken ct = default)
    {
        try { return (await Client.RpcAsync<string?>("next_invoice_no", new Dictionary<string, object?>(), ct).ConfigureAwait(false)) ?? ""; }
        catch (CloudException) { return ""; }   // before the v0.5 database update
    }

    public Task<OrderFinance> SavePricingAsync(string orderId, PricingDto pricing, CancellationToken ct = default) =>
        Client.RpcAsync<OrderFinance>("save_pricing", new Dictionary<string, object?> { ["p_order"] = orderId, ["p_pricing"] = pricing.ToJson() }, ct);

    /// <summary>v0.6.15 merges a duplicate customer into the kept one (Finance / Admin; checked by the database).</summary>
    public Task<MergeResult> MergeCustomersAsync(string keepId, string mergeId, CancellationToken ct = default) =>
        Client.RpcAsync<MergeResult>("merge_customers", new Dictionary<string, object?> { ["p_keep"] = keepId, ["p_merge"] = mergeId }, ct);

    /// <summary>v0.6.15 every order as a customer invoice line (Customer History / Total Outstanding).</summary>
    public async Task<List<CustomerInvoiceRow>> OrderBillingAsync(CancellationToken ct = default)
    {
        var rows = await FinReportAsync(new DateTime(2000, 1, 1), DateTime.Today.AddYears(2), ct).ConfigureAwait(false);
        var customers = NexOrderDesk.Services.CustomerStore.All;
        return rows.Select(r => OrderBilling.From(r, customers)).ToList();
    }

    // ------------------------------------------------------------------ v0.6.14 Financial Reports, invoices
    /// <summary>Every order's money in a period (Finance, Owners, Admin).</summary>
    public Task<List<FinRow>> FinReportAsync(DateTime from, DateTime to, CancellationToken ct = default) =>
        Client.RpcAsync<List<FinRow>>("fin_report", new Dictionary<string, object?> { ["p_from"] = from.ToString("yyyy-MM-dd"), ["p_to"] = to.ToString("yyyy-MM-dd") }, ct);

    public async Task<OrderInvoiceRow?> OrderInvoiceAsync(string orderId, CancellationToken ct = default) =>
        (await Client.GetAsync<List<OrderInvoiceRow>>($"order_invoices?select=*&order_id=eq.{Q(orderId)}", ct).ConfigureAwait(false)).FirstOrDefault();

    /// <summary>Issues (or corrects) the order's invoice - no payment is added and the order is not marked as paid.</summary>
    public Task<OrderInvoiceRow> SaveOrderInvoiceAsync(string orderId, OrderInvoiceRow inv, CancellationToken ct = default) =>
        Client.RpcAsync<OrderInvoiceRow>("save_order_invoice", new Dictionary<string, object?>
        {
            ["p_order_id"] = orderId,
            ["p_invoice"] = new Dictionary<string, object?>
            {
                ["invoice_no"] = inv.InvoiceNo.Trim(), ["letterhead"] = inv.Letterhead, ["issue_date"] = inv.IssueDate.ToString("yyyy-MM-dd"),
                ["customer"] = inv.Customer, ["customer_phone"] = inv.CustomerPhone, ["customer_address"] = inv.CustomerAddress, ["title"] = inv.Title,
                ["items"] = inv.Items.Select(i => new Dictionary<string, object?> { ["description"] = i.Description, ["qty"] = i.Qty, ["unit"] = i.Unit }).ToList(),
                ["discount"] = inv.Discount, ["extra"] = inv.Extra, ["total"] = inv.Total, ["notes"] = inv.Notes,
            },
        }, ct);

    public Task<List<PaymentRow>> PaymentsAsync(string orderId, CancellationToken ct = default) =>
        Client.GetAsync<List<PaymentRow>>($"payments?select=*&order_id=eq.{Q(orderId)}&order=created_at.asc", ct);

    /// <summary>The same <paramref name="clientKey"/> twice returns the first payment (a retry never adds it twice).</summary>
    public Task<PaymentRow> AddPaymentAsync(string orderId, Guid clientKey, decimal amount, DateTime paidOn, string reference, string note,
        string? kind = null, CancellationToken ct = default) =>
        Client.RpcAsync<PaymentRow>("add_payment", new Dictionary<string, object?>
        {
            ["p_order"] = orderId, ["p_client_key"] = clientKey, ["p_amount"] = amount, ["p_paid_on"] = paidOn.ToString("yyyy-MM-dd"),
            ["p_reference"] = reference, ["p_note"] = note, ["p_kind"] = kind,
        }, ct);

    public Task<PaymentRow> SetPaymentFilesAsync(string paymentId, List<AttachmentInfo> files, CancellationToken ct = default) =>
        Client.RpcAsync<PaymentRow>("set_payment_files", new Dictionary<string, object?>
        { ["p_id"] = paymentId, ["p_files"] = JsonSerializer.SerializeToElement(files, CloudClient.Json) }, ct);

    public Task<PaymentRow> ReviewPaymentAsync(string paymentId, bool ok, string note, CancellationToken ct = default) =>
        Client.RpcAsync<PaymentRow>("review_payment", new Dictionary<string, object?> { ["p_id"] = paymentId, ["p_ok"] = ok, ["p_note"] = note }, ct);

    /// <summary>Deletes a payment; returns its files (to remove them from the storage).</summary>
    public async Task<List<AttachmentInfo>> DeletePaymentAsync(string paymentId, CancellationToken ct = default)
    {
        var r = await Client.RpcAsync<JsonElement>("delete_payment", new Dictionary<string, object?> { ["p_id"] = paymentId }, ct).ConfigureAwait(false);
        return r.TryGetProperty("files", out var f) && f.ValueKind == JsonValueKind.Array
            ? f.Deserialize<List<AttachmentInfo>>(CloudClient.Json) ?? new() : new();
    }

    // ---------------------------------------------------------------- v0.6.9 Finance: edit payments, payment terms, billing invoices, order corrections
    public Task<PaymentRow> UpdatePaymentAsync(string paymentId, decimal amount, DateTime paidOn, string kind, string reference, string note, CancellationToken ct = default) =>
        Client.RpcAsync<PaymentRow>("update_payment", new Dictionary<string, object?>
        {
            ["p_id"] = paymentId, ["p_amount"] = amount, ["p_paid_on"] = paidOn.ToString("yyyy-MM-dd"), ["p_kind"] = kind, ["p_reference"] = reference, ["p_note"] = note,
        }, ct);

    /// <summary>Payment terms of one order: "" (as the customer), advance, credit (pay after the job), sample.</summary>
    /// <summary>v0.6.10 the Admin switches "Finance first" on / off; returns how many waiting orders were released (off).</summary>
    // ---- v0.7.3 approval before printing, the Order Clerk's changes, problem reports
    public Task<OrderRow> ApproveForPrintAsync(string orderId, CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("approve_for_print", A(("p_order", orderId)), ct);
    public Task SetPrintApproverAsync(string? userId, CancellationToken ct = default) =>
        Client.RpcAsync("set_print_approver", new Dictionary<string, object?> { ["p_user"] = string.IsNullOrEmpty(userId) ? null : userId }, ct);
    public Task SetClerkChangesAsync(string orderId, List<ClerkChange> changes, CancellationToken ct = default) =>
        Client.RpcAsync("set_clerk_changes", new Dictionary<string, object?> { ["p_order"] = orderId, ["p_changes"] = changes }, ct);
    public Task<int> ShareOrderTypesAsync(IEnumerable<Data.OrderTypeDto> types, CancellationToken ct = default) =>
        Client.RpcAsync<int>("share_order_types", new Dictionary<string, object?> { ["p_types"] = types.ToList() }, ct);
    public Task<List<FeedbackReport>> FeedbackAsync(int limit = 200, CancellationToken ct = default) =>
        Client.GetAsync<List<FeedbackReport>>($"feedback_reports?select=*&order=created_at.desc&limit={limit}", ct);
    public Task<FeedbackReport?> AddFeedbackAsync(string kind, string title, string details, string section, string picture, CancellationToken ct = default) =>
        Client.InsertAsync<FeedbackReport>("feedback_reports", new Dictionary<string, object?>
        {
            ["kind"] = kind, ["title"] = title, ["details"] = details, ["section"] = section, ["app_version"] = Core.AppInfo.Version, ["picture"] = picture,
        }, ct);
    public async Task UpdateFeedbackAsync(string id, string status, string note, CancellationToken ct = default) =>
        await Client.PatchAsync<FeedbackReport>("feedback_reports", $"id=eq.{Q(id)}", new Dictionary<string, object?> { ["status"] = status, ["admin_note"] = note }, ct);
    public Task DeleteFeedbackAsync(string id, CancellationToken ct = default) => Client.DeleteAsync("feedback_reports", $"id=eq.{Q(id)}", ct);

    public Task<int> SetFinanceFirstAsync(bool on, CancellationToken ct = default) =>
        Client.RpcAsync<int>("set_finance_first", new Dictionary<string, object?> { ["p_on"] = on }, ct);

    /// <summary>v0.6.10 once a day: the cloud copies (mirror/...) older than 90 days, for this PC to delete (empty when done today).</summary>
    public Task<List<MirrorObject>> MirrorExpiredAsync(CancellationToken ct = default) =>
        Client.RpcAsync<List<MirrorObject>>("mirror_expired", new Dictionary<string, object?> { ["p_limit"] = 1000 }, ct);

    /// <summary>v0.6.9 the designer of an order ("" clears it).</summary>
    public Task<JsonElement> SetOrderDesignerAsync(string orderId, string designer, CancellationToken ct = default) =>
        Client.RpcAsync<JsonElement>("set_order_designer", new Dictionary<string, object?> { ["p_order"] = orderId, ["p_designer"] = designer }, ct);

    /// <summary>v0.6.9 adds a designer to the company list; returns the whole list.</summary>
    public Task<List<string>> AddDesignerAsync(string name, CancellationToken ct = default) =>
        Client.RpcAsync<List<string>>("add_designer", new Dictionary<string, object?> { ["p_name"] = name }, ct);

    public Task<JsonElement> SetOrderTermsAsync(string orderId, string terms, CancellationToken ct = default) =>
        Client.RpcAsync<JsonElement>("set_order_terms", new Dictionary<string, object?> { ["p_order"] = orderId, ["p_terms"] = terms }, ct);

    public Task<CustomerRow> SetCustomerTermsAsync(string customerId, string terms, int days, decimal limit, CancellationToken ct = default) =>
        Client.RpcAsync<CustomerRow>("set_customer_terms", new Dictionary<string, object?>
        {
            ["p_customer"] = customerId, ["p_terms"] = terms, ["p_days"] = days, ["p_limit"] = limit,
        }, ct);

    public Task<CustomerInvoiceRow> ReceiveInvoicePaymentAsync(string invoiceNo, decimal amount, DateTime paidOn, string note, CancellationToken ct = default) =>
        Client.RpcAsync<CustomerInvoiceRow>("receive_invoice_payment", new Dictionary<string, object?>
        {
            ["p_invoice"] = invoiceNo, ["p_amount"] = amount, ["p_paid_on"] = paidOn.ToString("yyyy-MM-dd"), ["p_note"] = note,
        }, ct);

    public Task<CustomerInvoiceRow> EditInvoiceAsync(string invoiceNo, decimal amount, decimal paid, decimal adjustments, decimal outstanding,
        string productLine, DateTime? invoiceDate, DateTime? dueDate, string note, CancellationToken ct = default) =>
        Client.RpcAsync<CustomerInvoiceRow>("edit_invoice", new Dictionary<string, object?>
        {
            ["p_invoice"] = invoiceNo, ["p_amount"] = amount, ["p_paid"] = paid, ["p_adjustments"] = adjustments, ["p_outstanding"] = outstanding,
            ["p_product_line"] = productLine, ["p_invoice_date"] = invoiceDate?.ToString("yyyy-MM-dd"), ["p_due_date"] = dueDate?.ToString("yyyy-MM-dd"), ["p_note"] = note,
        }, ct);

    /// <summary>Payments received and corrections of billing-system invoices (newest first).</summary>
    public Task<List<InvoiceChangeRow>> InvoiceChangesAsync(string? invoiceNo = null, int limit = 200, CancellationToken ct = default) =>
        Client.GetAsync<List<InvoiceChangeRow>>($"invoice_changes?select=*{(invoiceNo != null ? "&invoice_no=eq." + Q(invoiceNo) : "")}&order=at.desc&limit={limit}", ct);

    /// <summary>The changes of some invoices (a customer's), newest first.</summary>
    public Task<List<InvoiceChangeRow>> InvoiceChangesForAsync(IEnumerable<string> invoiceNos, int limit = 60, CancellationToken ct = default)
    {
        var list = string.Join(",", invoiceNos.Take(300).Select(n => "\"" + n.Replace("\"", "") + "\""));
        return Client.GetAsync<List<InvoiceChangeRow>>($"invoice_changes?select=*&invoice_no=in.({Uri.EscapeDataString(list)})&order=at.desc&limit={limit}", ct);
    }

    /// <summary>v0.6.10 Finance adds / corrects the customer's phone number of an order (PAYS).</summary>
    public Task<OrderRow> FinanceSetCustomerNumberAsync(string orderId, string number, CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("finance_set_customer_number", new Dictionary<string, object?> { ["p_order"] = orderId, ["p_number"] = number }, ct);

    public Task<OrderRow> FinanceUpdateOrderAsync(string id, OrderHeader header, JsonElement sheet, string? pdfPath, string? fileName, CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("finance_update_order", new Dictionary<string, object?>
        {
            ["p_id"] = id, ["p_order"] = header.ToJson(), ["p_sheet"] = sheet, ["p_pdf_path"] = pdfPath, ["p_file_name"] = fileName,
        }, ct);

    /// <summary>"pending" (advance terms, balance left), "credit" (pay after the job), "samples" or "completed" (FULL PAYMENT COMPLETED).</summary>
    public Task<List<PayOrderRow>> PaymentOrdersAsync(string view, string search = "", int limit = 300, CancellationToken ct = default) =>
        Client.RpcAsync<List<PayOrderRow>>("payment_orders", new Dictionary<string, object?> { ["p_view"] = view, ["p_search"] = search, ["p_limit"] = limit }, ct);

    public Task<List<PaymentRow>> PaymentHistoryAsync(string search = "", int limit = 300, CancellationToken ct = default) =>
        Client.RpcAsync<List<PaymentRow>>("payment_history", new Dictionary<string, object?> { ["p_search"] = search, ["p_limit"] = limit }, ct);

    public Task<List<PaymentRow>> PaymentsToVerifyAsync(CancellationToken ct = default) =>
        Client.RpcAsync<List<PaymentRow>>("payments_to_verify", new Dictionary<string, object?>(), ct);

    /// <summary>Payment summary of my orders (Marketing lists).</summary>
    public Task<List<OrderFinance>> PaySummariesAsync(IEnumerable<string> orderIds, CancellationToken ct = default) =>
        Client.GetAsync<List<OrderFinance>>($"order_finance?select=order_id,total,paid,pending,pay_status,full_paid_at&order_id=in.({string.Join(",", orderIds.Select(Q))})", ct);

    /// <summary>Every registered customer (1,000 at a time - the cloud gives at most 1,000 rows per request), with the payment terms.</summary>
    public async Task<List<CustomerRow>> CustomersAsync(CancellationToken ct = default)
    {
        const int page = 1000;
        var all = new List<CustomerRow>();
        for (int offset = 0; ; offset += page)
        {
            var part = await Client.GetAsync<List<CustomerRow>>(
                $"customers?select=id,name,phone,address,created_by,created_by_name,pay_terms,credit_days,credit_limit&order=name.asc,id.asc&offset={offset}&limit={page}", ct).ConfigureAwait(false);
            all.AddRange(part);
            if (part.Count < page || offset > 200_000) break;
        }
        return all;
    }

    /// <summary>v0.5: register (id null; an existing name only gets its empty phone / address filled) or edit (Admin or who added it).</summary>
    public Task<CustomerRow> SaveCustomerAsync(string? id, string name, string phone, string address, CancellationToken ct = default) =>
        Client.RpcAsync<CustomerRow>("save_customer", new Dictionary<string, object?> { ["p_id"] = id, ["p_name"] = name, ["p_phone"] = phone, ["p_address"] = address }, ct);

    public Task<CustomerRow> RegisterCustomerAsync(string name, string phone, CancellationToken ct = default) =>
        Client.RpcAsync<CustomerRow>("register_customer", new Dictionary<string, object?> { ["p_name"] = name, ["p_phone"] = phone }, ct);

    public Task<CustomerRow> AdminSaveCustomerAsync(string? id, string name, string phone, CancellationToken ct = default) =>
        Client.RpcAsync<CustomerRow>("admin_save_customer", new Dictionary<string, object?> { ["p_id"] = id, ["p_name"] = name, ["p_phone"] = phone }, ct);

    public Task AdminDeleteCustomerAsync(string id, CancellationToken ct = default) =>
        Client.RpcAsync("admin_delete_customer", new Dictionary<string, object?> { ["p_id"] = id }, ct);

    public Task<int> SuggestNumberAsync(CancellationToken ct = default) =>
        Client.RpcAsync<int>("suggest_order_number", new Dictionary<string, object?>(), ct);

    // ---- v0.6.13 Build Brain
    public async Task<BbConfigRow?> BbConfigAsync(CancellationToken ct = default) =>
        (await Client.GetAsync<List<BbConfigRow>>("bb_config?select=*&id=eq.1", ct).ConfigureAwait(false)).FirstOrDefault();
    public Task<BbConfigRow> BbSaveConfigAsync(System.Text.Json.JsonElement config, int version, CancellationToken ct = default) =>
        Client.RpcAsync<BbConfigRow>("bb_save_config", A(("p_config", config), ("p_version", version)), ct);
    public Task<List<NexOrderDesk.Core.BuildBrain.BbOrder>> BbOrdersAsync(int historyDays = 120, CancellationToken ct = default) =>
        Client.RpcAsync<List<NexOrderDesk.Core.BuildBrain.BbOrder>>("bb_orders", A(("p_history_days", historyDays)), ct);

    // ---- v0.7.1 reports: designers, marketing, order advantage; the marketing team
    public Task<List<PerfRow>> PerfReportAsync(DateTime from, DateTime to, CancellationToken ct = default) =>
        Client.RpcAsync<List<PerfRow>>("perf_report", A(("p_from", from.ToString("yyyy-MM-dd")), ("p_to", to.ToString("yyyy-MM-dd"))), ct);
    public Task<List<string>> SetMarketingMemberAsync(string name, bool on, CancellationToken ct = default) =>
        Client.RpcAsync<List<string>>("set_marketing_member", A(("p_name", name), ("p_on", on)), ct);

    /// <summary>v0.7.1 a forgotten order: every open section done and the order completed (Order Clerk, Finance, Owners, Admin).</summary>
    public Task<OrderRow> CloseForgottenOrderAsync(string orderId, CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("close_forgotten_order", A(("p_order", orderId)), ct);

    public Task<OrderRow> CompleteStageAsync(string orderId, string stage, CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("complete_stage", new Dictionary<string, object?> { ["p_order"] = orderId, ["p_stage"] = stage }, ct);

    /// <summary>1.0.1 daily schedule → Complete: the whole order to Completed (Admin, Production Manager, Final approval).</summary>
    // ---- 1.0.2 personalized daily lines (Admin → Users & Permissions → right-click → Add Daily Lines)
    public Task<List<DailyLineDto>> AdminDailyLinesAsync(string userId, CancellationToken ct = default) =>
        Client.RpcAsync<List<DailyLineDto>>("admin_daily_lines", new Dictionary<string, object?> { ["p_user"] = userId }, ct);

    /// <summary>Saves the person's whole list in this order (kept lines keep their place in the rotation).</summary>
    public Task<int> AdminSetDailyLinesAsync(string userId, IEnumerable<DailyLineDto> lines, CancellationToken ct = default) =>
        Client.RpcAsync<int>("admin_set_daily_lines", new Dictionary<string, object?>
        {
            ["p_user"] = userId,
            ["p_lines"] = lines.Select(l => new Dictionary<string, object?> { ["id"] = l.Id, ["body"] = l.Body }).ToList(),
        }, ct);

    /// <summary>Today's line for the signed-in person (null when the Admin assigned none).</summary>
    public async Task<DailyLineDto?> MyDailyLineAsync(CancellationToken ct = default) =>
        (await Client.RpcAsync<List<DailyLineDto>>("my_daily_line", new Dictionary<string, object?>(), ct).ConfigureAwait(false)).FirstOrDefault();

    public Task<OrderRow> CompleteOrderAsync(string orderId, CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("complete_order", new Dictionary<string, object?> { ["p_order"] = orderId }, ct);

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
        ["can_view_approved"] = p.CanViewApproved,
        ["can_view_declined"] = p.CanViewDeclined,
        ["can_view_history"] = p.CanViewHistory,
        ["is_section_leader"] = p.IsSectionLeader,
        ["can_finance_check"] = p.CanFinanceCheck,
        ["stage_permissions"] = Workflow.CleanPermissions(p.Department, p.StagePermissions),
        ["active"] = p.Active,
        ["is_vice_admin"] = p.IsViceAdmin && !p.IsAdmin,       // 1.0.3
        ["can_copy_sheets"] = p.CanCopySheets,
        ["can_approve_orders"] = p.CanApproveOrders,
    };

    // ---------------------------------------------------------------- 1.0 daily schedule, presence, errors, admin tools
    public Task<List<ScheduleRow>> DailyScheduleAsync(CancellationToken ct = default) =>
        Client.RpcAsync<List<ScheduleRow>>("daily_schedule", new Dictionary<string, object?>(), ct);
    public Task TouchPresenceAsync(CancellationToken ct = default) =>
        Client.RpcAsync("touch_presence", new Dictionary<string, object?> { ["p_version"] = Core.AppInfo.Version }, ct);
    public Task ReportErrorAsync(string place, string message, string detail, CancellationToken ct = default) =>
        Client.RpcAsync("report_error", new Dictionary<string, object?>
            { ["p_place"] = place, ["p_message"] = message, ["p_detail"] = detail, ["p_version"] = Core.AppInfo.Version }, ct);
    public Task<List<AdminUserRow>> AdminUsersAsync(CancellationToken ct = default) =>
        Client.RpcAsync<List<AdminUserRow>>("admin_users", new Dictionary<string, object?>(), ct);
    public Task<List<ClientErrorRow>> ClientErrorsAsync(CancellationToken ct = default) =>
        Client.GetAsync<List<ClientErrorRow>>("client_errors?select=*&order=at.desc&limit=300", ct);
    public Task ClearClientErrorsAsync(CancellationToken ct = default) =>
        Client.DeleteAsync("client_errors", "id=gt.0", ct);
    public Task<List<AuditRow>> AuditAsync(CancellationToken ct = default) =>
        Client.GetAsync<List<AuditRow>>("admin_audit?select=*&order=at.desc&limit=400", ct);

    /// <summary>Creates a user and returns (user id, access code). The code is only shown this once.</summary>
    public async Task<(string UserId, string Code)> CreateUserAsync(Profile p, CancellationToken ct = default)
    {
        var body = PermissionBody(p); body["action"] = "create";
        var r = await Client.FunctionAsync("admin-users", body, ct).ConfigureAwait(false);
        var (id, code) = (Str(r, "user_id"), Str(r, "code"));
        LastCreatedLoginName = r.ValueKind == JsonValueKind.Object && r.TryGetProperty("login_name", out var ln) && ln.ValueKind == JsonValueKind.String ? ln.GetString() ?? "" : "";
        // newer permission switches (finance checking ...) are saved on the profile right away
        try { p.Id = id; await UpdateProfileAsync(p, ct).ConfigureAwait(false); } catch (CloudException) { }
        return (id, code);
    }

    // ---- 1.0.3 login names, Admin passwords, "Forgot password?"
    /// <summary>The login name of a new user (made by the database from the name and a serial code).</summary>
    public string LastCreatedLoginName { get; private set; } = "";

    public async Task<string> SetLoginNameAsync(string userId, string loginName, CancellationToken ct = default) =>
        await Client.RpcAsync<string>("admin_set_login_name", new Dictionary<string, object?> { ["p_user"] = userId, ["p_name"] = loginName.Trim() }, ct).ConfigureAwait(false) ?? loginName;

    /// <summary>1.0.3 the signed-in person makes their own password. An Admin gets a recovery key back (shown once), others "".
    /// Returns null when the server is not updated for passwords yet (the person keeps the access code).</summary>
    public async Task<string?> CreateOwnPasswordAsync(string password, bool isAdmin, CancellationToken ct = default)
    {
        try { await Client.RpcAsync("password_created", new Dictionary<string, object?>(), ct).ConfigureAwait(false); }
        catch (CloudException ex) when (ex.Status == System.Net.HttpStatusCode.NotFound) { return null; }
        await Client.SetOwnPasswordAsync(password, ct).ConfigureAwait(false);
        if (!isAdmin) return "";
        try { return Str(await Client.FunctionAsync("admin-users", new { action = "new_recovery_key" }, ct).ConfigureAwait(false), "recovery_key"); }
        catch (CloudException) { return ""; }
    }

    // ---- 1.0.3 order approval, "Ask for edit"
    public Task<List<OrderRow>> ApprovalsWaitingAsync(CancellationToken ct = default) =>
        Client.RpcAsync<List<OrderRow>>("approvals_waiting", new Dictionary<string, object?>(), ct);
    public Task<OrderRow> DecideApprovalAsync(string orderId, bool ok, string note, CancellationToken ct = default) =>
        Client.RpcAsync<OrderRow>("decide_approval", new Dictionary<string, object?> { ["p_id"] = orderId, ["p_ok"] = ok, ["p_note"] = note }, ct);
    public Task SetOrderOpenAsync(string orderId, bool open, CancellationToken ct = default) =>
        Client.RpcAsync("set_order_open", new Dictionary<string, object?> { ["p_id"] = orderId, ["p_open"] = open }, ct);
    /// <summary>"free" (nobody has it open: edit now) or "asked" (the Order Clerk gets the question).</summary>
    public async Task<string> RequestOrderEditAsync(string orderId, CancellationToken ct = default) =>
        await Client.RpcAsync<string>("request_order_edit", new Dictionary<string, object?> { ["p_id"] = orderId }, ct).ConfigureAwait(false) ?? "free";
    public Task AnswerEditRequestAsync(long eventId, bool ok, CancellationToken ct = default) =>
        Client.RpcAsync("answer_edit_request", new Dictionary<string, object?> { ["p_event"] = eventId, ["p_ok"] = ok }, ct);

    /// <summary>Forgot password (Admin): login name + recovery key + a new password; returns the next recovery key.</summary>
    public async Task<string> RecoverAdminAsync(string loginName, string recoveryKey, string newPassword, CancellationToken ct = default) =>
        Str(await Client.AnonFunctionAsync("admin-users", new { action = "recover", login_name = loginName.Trim(), recovery_key = recoveryKey, password = newPassword }, ct).ConfigureAwait(false), "recovery_key");

    /// <summary>Forgot password (users): a note to the Admin. The answer is the same for every name.</summary>
    public Task RequestLoginHelpAsync(string loginName, CancellationToken ct = default) =>
        Client.AnonRpcAsync("request_login_help", new Dictionary<string, object?> { ["p_name"] = loginName.Trim() }, ct);

    public Task<List<LoginHelpRow>> LoginRequestsAsync(CancellationToken ct = default) =>
        Client.RpcAsync<List<LoginHelpRow>>("admin_login_requests", new Dictionary<string, object?>(), ct);

    public Task CloseLoginRequestAsync(string userId, CancellationToken ct = default) =>
        Client.RpcAsync("admin_close_login_request", new Dictionary<string, object?> { ["p_user"] = userId }, ct);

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
    /// <summary>Workflow chosen by the Order Clerk at approval (null = by order type).</summary>
    public string? WorkflowKey { get; set; }
    /// <summary>v0.3: the stages of this order from its printing method (checked by the server).</summary>
    public List<string>? WorkflowStages { get; set; }
    /// <summary>The order's updated_at when it was opened: the server refuses to overwrite newer changes.</summary>
    public DateTimeOffset? ExpectedUpdatedAt { get; set; }
    public string OrderTypeId { get; set; } = "";
    public string OrderTypeName { get; set; } = "";
    public string Layout { get; set; } = "";

    public Dictionary<string, object?> ToJson() => new()
    {
        ["order_number"] = OrderNumber, ["order_name"] = OrderName, ["customer"] = Customer, ["customer_number"] = CustomerNumber,
        ["coordinator"] = Coordinator, ["delivery_date"] = DeliveryDate?.ToString("yyyy-MM-dd"),
        ["order_type_id"] = OrderTypeId, ["order_type_name"] = OrderTypeName, ["layout"] = Layout,
        ["workflow_key"] = WorkflowKey,
        ["workflow_stages"] = WorkflowStages,
        ["expected_updated_at"] = ExpectedUpdatedAt?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", System.Globalization.CultureInfo.InvariantCulture),
    };
}
