using System.IO;
using System.Windows;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.ViewModels;
using NexOrderDesk.Views;
namespace NexOrderDesk.Services;

/// <summary>
/// The online steps behind the order sheet buttons: Marketing Submit, Order Clerk Approve / Decline, an Order Clerk's own
/// order going into production, attachments. Errors are shown on the sheet and in a message; nothing is lost when the
/// internet is down (the sheet stays open and can be sent again).
/// </summary>
public sealed class CloudActions : ICloudActions
{
    private readonly Func<Task> _refresh;
    private readonly Action<OrderViewModel> _closeTab;
    private readonly Func<OrderViewModel, Task>? _suggestNumber;
    private static PromoApi Api => PromoApi.Instance;

    private readonly Action<OrderViewModel>? _duplicate;

    public CloudActions(Func<Task> refresh, Action<OrderViewModel> closeTab, Func<OrderViewModel, Task>? suggestNumber = null, Action<OrderViewModel>? duplicate = null)
    { _refresh = refresh; _closeTab = closeTab; _suggestNumber = suggestNumber; _duplicate = duplicate; }

    /// <summary>v0.6.1: Duplicate (same details, empty sizes) - done by the main window.</summary>
    public void Duplicate(OrderViewModel o) => _duplicate?.Invoke(o);

    private static void Fail(OrderViewModel o, string what, Exception ex)
    {
        var msg = ex is CloudException ? ex.Message : ex.Message + " (" + ex.GetType().Name + ")";
        o.ShowStatus($"⚠  {what}: {msg}", 12);
        MessageBox.Show(Application.Current.MainWindow, $"{what}.\n\n{msg}", AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static async Task RefreshQuietly(Func<Task> f) { try { await f(); } catch { /* next sync picks it up */ } }

    // ------------------------------------------------------------------ Marketing
    public async Task SubmitMarketingAsync(OrderViewModel o)
    {
        if (o.IsCloudBusy) return;
        if (!AppSession.IsOnline) { o.ShowStatus("Sign in to send the order", 8); return; }
        o.IsCloudBusy = true;
        try
        {
            o.ShowStatus("Sending the order to Finance…", 60);
            o.CloudId ??= Guid.NewGuid().ToString();
            await UploadAttachmentsAsync(o);
            var sheet = o.CaptureSheet(AssetStore.Register);
            var adv = o.CaptureAdvance(AssetStore.Register);
            await AssetStore.UploadAsync(sheet.ImageHashes().Concat(adv.Items.Where(i => i.Image != null).Select(i => i.Image!)));
            if (o.OrderTotal > 0) o.Price = Money.Rs(o.OrderTotal);
            var row = await Api.SaveMarketingAsync(o.CloudId, o.Header(), sheet.ToJson(), o.Price.Trim(), adv.ToJson(), submit: true);
            o.CloudId = row.Id; o.CloudStatus = row.Status; o.DeclineReason = row.DeclineReason; o.CloudUpdatedAt = row.UpdatedAt;
            o.OrderCreatedAt = row.CreatedAt;
            o.CloudCreatedBy ??= row.CreatedBy ?? AppSession.User?.Id;      // 1.0.3 the Edit button stays (a new order had no owner set)
            await SavePricingAsync(o);
            await SendQueuedAsync(o);
            if (o.Customer.Trim().Length > 0) _ = CustomerStore.RegisterQuietlyAsync(o.Customer, o.CustomerNumber);
            if (row.Coordinator.Length > 0) o.Coordinator = row.Coordinator;
            o.SetEditable(false);
            // v0.5: every Marketing order goes to Finance first, then to the Order Clerk
            o.ShowStatus(row.SubmitCount > 1 ? "✔  Corrected order sent - Finance checks it, then the Order Clerk" : "✔  Order sent - Finance checks it first, then the Order Clerk", 9);
            await RefreshQuietly(_refresh);
        }
        catch (Exception ex) { Fail(o, "The order could not be sent", ex); }
        finally { o.IsCloudBusy = false; }
    }

    /// <summary>v0.6.5 Finance / the Order Clerk: Save prices on PAYS.</summary>
    public async Task SavePricesAsync(OrderViewModel o)
    {
        if (o.IsCloudBusy || o.CloudId == null) return;
        o.IsCloudBusy = true;
        try
        {
            await SavePricingAsync(o);
            o.ShowStatus($"✔  Prices saved - total {Money.Rs(o.OrderTotal)}", 6);
            await RefreshQuietly(_refresh);
        }
        catch (Exception ex) { Fail(o, "The prices could not be saved", ex); }
        finally { o.IsCloudBusy = false; }
    }

    /// <summary>v0.4: the PAYS unit prices (the server takes the quantities from the sheet and computes the totals).</summary>
    private static async Task SavePricingAsync(OrderViewModel o)
    {
        if (o.CloudId == null) return;
        var f = await Api.SavePricingAsync(o.CloudId, o.CapturePricing());
        o.Paid = f.Paid; o.PendingPaid = f.Pending; o.PayStatus = f.PayStatus;
    }

    /// <summary>v0.4 Marketing: keep the order online without sending it (Draft Orders); also before the first payment.</summary>
    public async Task SaveDraftAsync(OrderViewModel o, bool quiet)
    {
        if (o.IsCloudBusy) return;
        if (!AppSession.IsOnline) { o.ShowStatus("Sign in to save the order online", 8); return; }
        o.IsCloudBusy = true;
        try
        {
            if (!quiet) o.ShowStatus("Saving the draft…", 30);
            o.CloudId ??= Guid.NewGuid().ToString();
            await UploadAttachmentsAsync(o);
            var sheet = o.CaptureSheet(AssetStore.Register);
            var adv = o.CaptureAdvance(AssetStore.Register);
            await AssetStore.UploadAsync(sheet.ImageHashes().Concat(adv.Items.Where(i => i.Image != null).Select(i => i.Image!)));
            if (o.OrderTotal > 0) o.Price = Money.Rs(o.OrderTotal);
            var row = await Api.SaveMarketingAsync(o.CloudId, o.Header(), sheet.ToJson(), o.Price.Trim(), adv.ToJson(), submit: false);
            o.CloudId = row.Id; o.CloudStatus = row.Status; o.CloudUpdatedAt = row.UpdatedAt; o.OrderCreatedAt = row.CreatedAt;
            o.CloudCreatedBy ??= row.CreatedBy ?? AppSession.User?.Id;      // 1.0.3 the Edit button stays
            await SavePricingAsync(o);
            await SendQueuedAsync(o);
            if (!quiet) o.ShowStatus(row.Status == "draft" ? "✔  Draft saved - it is in Draft Orders (not sent yet)" : "✔  Saved", 6);
            await RefreshQuietly(_refresh);
        }
        catch (Exception ex) { if (quiet) throw; Fail(o, "The draft could not be saved", ex); }
        finally { o.IsCloudBusy = false; }
    }

    /// <summary>v0.4 PAYS Payments window. A Marketing order that is not online yet is saved as a draft first.</summary>
    /// <summary>v0.6.15 PAYS → Payment: a Marketing sheet is saved as a draft first so the payment has its order online. False = not possible.</summary>
    /// <summary>
    /// v0.6.16 the payments added on PAYS before Submit go to Finance now that the order is online. A problem never stops
    /// the order: the payments stay on the sheet and the Payment section sends them the next time it is opened.
    /// </summary>
    private static async Task SendQueuedAsync(OrderViewModel o)
    {
        if (!o.HasQueuedPayments) return;
        var (sent, problem) = await QueuedPaymentSender.SendAsync(o);
        if (problem != null && !SelfTest.IsRunning)
            MessageBox.Show(Application.Current.MainWindow, $"The order is online, but {o.QueuedPayments.Count} payment(s) could not be sent to Finance yet:\n\n{problem}\n\n" +
                "They stay in the Payment section on PAYS and are sent when you open it again.", AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
        else if (sent > 0) o.ShowStatus($"✔  The order is online and {sent} payment(s) went to Finance with it", 9);
    }

    public async Task<bool> EnsureOnlineForPaymentAsync(OrderViewModel o)
    {
        if (!AppSession.IsOnline) { o.ShowStatus("Sign in to add payments", 8); return false; }
        try
        {
            if (o.CloudId == null || (o.IsMarketingSheet && o.IsEditable))
            {
                if (!o.IsMarketingSheet) { o.ShowStatus("Submit the order first - payments belong to an order online", 8); return false; }
                await SaveDraftAsync(o, quiet: true);
            }
            return o.CloudId != null;
        }
        catch (Exception ex) { Fail(o, "The order could not be saved for the payment", ex); return false; }
    }

    public async Task OpenPaymentsAsync(OrderViewModel o)
    {
        if (!AppSession.IsOnline) { o.ShowStatus("Sign in to add payments", 8); return; }
        try
        {
            if (o.CloudId == null || (o.IsMarketingSheet && o.IsEditable))
            {
                if (!o.IsMarketingSheet) { o.ShowStatus("Submit the order first - payments belong to an order online", 8); return; }
                await SaveDraftAsync(o, quiet: true);
            }
            if (o.CloudId == null) return;
            PaymentsWindow.Show(Application.Current.MainWindow, o);
        }
        catch (Exception ex) { Fail(o, "The order could not be saved for the payment", ex); }
    }

    /// <summary>Order details for the company server's readable order folder ("4455 - Customer - Order name - Coordinator").</summary>
    internal static ServerOrderInfo ServerInfo(OrderHeader h, string status) => new()
    {
        OrderNumber = h.OrderNumber.Trim(), OrderName = h.OrderName.Trim(), Customer = h.Customer.Trim(), CustomerNo = h.CustomerNumber.Trim(),
        Coordinator = h.Coordinator.Trim(), TypeName = h.OrderTypeName.Replace(" Order", "", StringComparison.OrdinalIgnoreCase),
        DeliveryDate = h.DeliveryDate?.ToString("yyyy-MM-dd") ?? "", Status = status,
    };

    private static async Task UploadAttachmentsAsync(OrderViewModel o)
    {
        if (FileStore.UseServer && o.CloudId != null) await FileStore.SendOrderInfoAsync(o.CloudId, ServerInfo(o.Header(), "submitted"));
        foreach (var a in o.Attachments.Where(a => a.StoragePath == null && a.LocalPath != null).ToList())
        {
            var bytes = await File.ReadAllBytesAsync(a.LocalPath!);
            var path = $"{o.CloudId}/{Guid.NewGuid():N}_{StorageSafe(a.Name)}";
            // company server when it is set up (no cloud space used), otherwise online
            a.StoragePath = await FileStore.SaveAsync("attachments", path, bytes, a.ContentType);
        }
    }

    public async Task AttachFilesAsync(OrderViewModel o, IEnumerable<string> files)
    {
        o.AddAttachments(files);
        await Task.CompletedTask;
    }

    public async Task OpenAttachmentAsync(AttachmentItem a)
    {
        // v0.5: shown inside PromoSys - also a file that is not uploaded yet
        if (a.StoragePath == null)
        {
            if (a.LocalPath != null && File.Exists(a.LocalPath)) Views.FileViewerWindow.Open(a.LocalPath, a.Name);
            return;
        }
        try { await OpenStoredFileAsync("attachments", a.StoragePath, a.Name); }
        catch (Exception ex) { MessageBox.Show(ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    /// <summary>v0.5: shows a stored file (company server or online) inside PromoSys (PDF / pictures; other types offer their program).</summary>
    public static Task OpenStoredFileAsync(string bucket, string path, string fileName)
    {
        Views.FileViewerWindow.OpenMany(new[] { StoredFile(bucket, path, fileName) });
        return Task.CompletedTask;
    }

    /// <summary>A stored file for the viewer: it is fetched (local cache, company server or online) only when shown.</summary>
    public static Views.ViewerFile StoredFile(string bucket, string path, string fileName) => new(fileName, () => DownloadStoredFileAsync(bucket, path, fileName));

    /// <summary>Copies a stored file to %TEMP%\PromoSys\&lt;bucket&gt; and returns its path.</summary>
    public static async Task<string> DownloadStoredFileAsync(string bucket, string path, string fileName)
    {
        var bytes = await FileStore.LoadAsync(bucket, path);
        var dir = Path.Combine(Path.GetTempPath(), "PromoSys", bucket);
        Directory.CreateDirectory(dir);
        var safe = string.Concat(fileName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (Path.GetExtension(safe).Length == 0) safe += Path.GetExtension(path);
        var target = Path.Combine(dir, safe.Length > 0 ? safe : Path.GetFileName(path));
        try { await File.WriteAllBytesAsync(target, bytes); }
        catch (IOException) { target = Path.Combine(dir, Guid.NewGuid().ToString("N")[..6] + "_" + safe); await File.WriteAllBytesAsync(target, bytes); }
        return target;
    }

    // ------------------------------------------------------------------ Order Clerk
    public async Task ApproveAsync(OrderViewModel o)
    {
        if (o.IsCloudBusy || o.CloudId == null) return;
        if (o.OrderNumber.Trim().Length == 0)
        {
            o.ShowStatus("Enter the order number before approving", 8);
            MessageBox.Show(Application.Current.MainWindow, "Enter the order number before approving.", AppInfo.ProductName,
                            MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        // v0.6.11 one order number = one order: say which order has it and ask for another number
        if (!await OrderNumberGuard.EnsureFreeAsync(o, () => Api.NextOrderNumberAsync())) return;
        var choice = ApproveWindow.Ask(Application.Current.MainWindow, o);
        if (choice == null) return;
        var (workflow, stages) = choice.Value;
        o.IsCloudBusy = true;
        try
        {
            o.ShowStatus("Approving…", 60);
            var (pdfPath, fileName) = await UploadPdfAsync(o);
            var sheet = o.CaptureSheet(AssetStore.Register);
            await AssetStore.UploadAsync(sheet.ImageHashes());
            var header = o.Header(); header.WorkflowKey = workflow.Length > 0 ? workflow : null; header.WorkflowStages = stages;
            var json = sheet.ToJson();
            var row = await Api.ApproveAsync(o.CloudId, header, json, pdfPath, fileName);
            // v0.7.3 a Marketing order: record what the Order Clerk changed (Marketing and the approver see it, one by one)
            if (o.ReviewBaseline != null)
            {
                var changes = o.ComputeClerkChanges(sheet);
                o.ReviewBaseline = null;
                if (changes.Count > 0)
                {
                    try { await Api.SetClerkChangesAsync(row.Id, changes); o.ClerkChanges = changes; }
                    catch (CloudException) { /* the order is approved; the list of changes is optional */ }
                }
            }
            o.CloudStatus = row.Status; o.CloudUpdatedAt = row.UpdatedAt; o.OrderDate = row.ApprovedAt ?? DateTimeOffset.Now;
            o.FinanceStatus = row.FinanceStatus; o.FinanceHold = row.FinanceHold;
            o.ApprovalState = row.ApprovalState;                         // 1.0.3 approval mode: Print / PDF waits for the approver
            o.SetEditable(false);
            Remember(o);
            if (o.Customer.Trim().Length > 0) _ = CustomerStore.RegisterQuietlyAsync(o.Customer, o.CustomerNumber);
            _ = OrderArchive.SaveAsync(header, row.Id, json, pdfPath, fileName, o.OrderDate.Value);
            o.ShowStatus(row.ApprovalState == "pending"
                ? $"✔  Order #{row.OrderNumber} sent for approval. Print / PDF and production start when it is approved; you get a notification."
                : row.FinanceHold
                ? $"✔  Order #{row.OrderNumber} approved - it waits for Finance (price / advance). Printing and production start after FIN. OK; you get a notification."
                : $"✔  Order #{row.OrderNumber} approved - in production, Marketing notified. Share the confirmation with the customer below.", 12);
            await RefreshQuietly(_refresh);
        }
        catch (CloudException ex) when (IsNumberTaken(ex) && _suggestNumber != null)
        {
            var taken = o.OrderNumber;
            o.OrderNumber = "";
            await _suggestNumber(o);
            o.ShowStatus($"⚠  Order number {taken} was just given to another order - {o.OrderNumber} is suggested now. Check it and press Approve again.", 15);
            MessageBox.Show(Application.Current.MainWindow, $"Order number {taken} was just given to another order (another Order Clerk was faster).\n\n" +
                $"The next free number {o.OrderNumber} is filled in. Check it and press Approve again.", AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { Fail(o, "The order could not be approved", ex); }
        finally { o.IsCloudBusy = false; }
    }

    /// <summary>
    /// v0.6.9 Finance saves the corrected details of an order: the sheet and the header (customer, phone, delivery …), a new
    /// PDF version for orders in production, and the PAYS prices. The order number stays.
    /// </summary>
    public async Task FinanceSaveOrderAsync(OrderViewModel o)
    {
        if (o.IsCloudBusy || o.CloudId == null) return;
        o.IsCloudBusy = true;
        try
        {
            o.ShowStatus("Saving the corrected order…", 60);
            string? pdfPath = null, fileName = null;
            if (o.CloudStatus == "approved")
            {
                var (p, f) = await UploadPdfAsync(o);
                pdfPath = p; fileName = f;
            }
            var sheet = o.CaptureSheet(AssetStore.Register);
            await AssetStore.UploadAsync(sheet.ImageHashes());
            var header = o.Header();
            var json = sheet.ToJson();
            var row = await Api.FinanceUpdateOrderAsync(o.CloudId, header, json, pdfPath, fileName);
            o.CloudUpdatedAt = row.UpdatedAt;
            try { await SavePricingAsync(o); } catch (CloudException) { /* prices can be saved with Save prices */ }
            o.EndFinanceEdit();
            if (o.Customer.Trim().Length > 0) _ = CustomerStore.RegisterQuietlyAsync(o.Customer, o.CustomerNumber);
            if (pdfPath != null) _ = OrderArchive.SaveAsync(header, row.Id, json, pdfPath, fileName ?? "", o.OrderDate ?? DateTimeOffset.Now);
            o.ShowStatus("✔  Order details saved by Finance" + (pdfPath != null ? " (new PDF version)" : "") + " - the person who added the order is told", 10);
            await RefreshQuietly(_refresh);
        }
        catch (Exception ex) { Fail(o, "The corrected order could not be saved", ex); }
        finally { o.IsCloudBusy = false; }
    }

    private static bool IsNumberTaken(CloudException ex) =>
        ex.Message.Contains("already used", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("orders_number_unique", StringComparison.OrdinalIgnoreCase);

    public async Task DeclineAsync(OrderViewModel o)
    {
        if (o.IsCloudBusy || o.CloudId == null) return;
        var reason = PromptWindow.Ask(Application.Current.MainWindow, "Decline order",
            "Why is the order declined? Marketing sees this message and corrects the order.", "", multiline: true, okText: "Decline and send");
        if (string.IsNullOrWhiteSpace(reason)) return;
        o.IsCloudBusy = true;
        try
        {
            await Api.DeclineAsync(o.CloudId, reason.Trim());
            o.CloudStatus = "declined"; o.DeclineReason = reason.Trim();
            o.IsCloudBusy = false;
            _closeTab(o);
            await RefreshQuietly(_refresh);
        }
        catch (Exception ex) { Fail(o, "The order could not be declined", ex); }
        finally { o.IsCloudBusy = false; }
    }

    /// <summary>Finance Checking: FIN. OK sends the order to the Order Clerk; Reject sends it back to Marketing with the reason.</summary>
    public async Task FinanceReviewAsync(OrderViewModel o, bool ok)
    {
        if (o.IsCloudBusy || o.CloudId == null) return;
        string note = "";
        bool inProduction = o.CloudStatus == "approved";          // v0.6.5: an order the Order Clerk added
        if (ok)
        {
            if (MessageBox.Show(Application.Current.MainWindow,
                    $"Price, advance amount and payment documents of \"{(o.OrderName.Trim().Length > 0 ? o.OrderName.Trim() : o.Type.Name)}\" are correct?\n\n" +
                    (inProduction ? "The order is marked FIN. OK (it stays in production)." : "The order goes to the Order Clerk, marked FIN. OK."),
                    "Finance check", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        }
        else
        {
            var reason = PromptWindow.Ask(Application.Current.MainWindow, inProduction ? "Payment not OK" : "Reject payment",
                inProduction ? "What is wrong with the price / payment? The Order Clerk sees this message (the order is not stopped)."
                             : "What is wrong with the price / advance / payment? Marketing sees this message and corrects the order.",
                "", multiline: true, okText: inProduction ? "Send the note" : "Reject and send back");
            if (string.IsNullOrWhiteSpace(reason)) return;
            note = reason.Trim();
        }
        o.IsCloudBusy = true;
        try
        {
            if (o.FinanceEditable) await SavePricingAsync(o);       // v0.6.5 the unit prices Finance typed
            var row = await Api.FinanceReviewAsync(o.CloudId, ok, note, inProduction ? null : o.CloudUpdatedAt);
            o.CloudStatus = row.Status; o.FinanceStatus = row.FinanceStatus; o.FinanceOk = row.FinanceOk; o.DeclineReason = row.DeclineReason; o.FinanceHold = row.FinanceHold;
            o.CloudUpdatedAt = row.UpdatedAt;
            o.ShowStatus(ok ? (inProduction ? "✔  FIN. OK" : "✔  FIN. OK - the order is now with the Order Clerk")
                            : (inProduction ? "Note sent to the Order Clerk" : "Rejected - Marketing has been told the reason"), 8);
            o.IsCloudBusy = false;
            _closeTab(o);
            await RefreshQuietly(_refresh);
        }
        catch (Exception ex) { Fail(o, ok ? "The payment check could not be saved" : "The order could not be rejected", ex); }
        finally { o.IsCloudBusy = false; }
    }

    /// <summary>The Order Clerk pressed Submit on an own sheet (or after Edit on an approved one): put it online.</summary>
    public async Task AfterLocalSubmitAsync(OrderViewModel o)
    {
        if (!AppSession.CanUseClerk || o.IsMarketingSheet) return;
        if (o.IsCloudBusy) { o.ShowStatus("Still sending the last change - press Send into production again in a moment", 10); return; }
        if (o.OrderNumber.Trim().Length == 0) { o.ShowStatus("Saved on this PC - enter an order number to send it into production", 10); return; }
        if (!AppSession.IsOnline) { NotSent(o, "PromoSys is offline (no internet)."); return; }
        // v0.6.11 a number another order already has is not sent: change it first (the sheet opens again when cancelled)
        bool free;
        try { free = await OrderNumberGuard.EnsureFreeAsync(o, () => Api.NextOrderNumberAsync()); }
        catch (Exception ex) { NotSent(o, ex.Message, ex); return; }
        if (!free) { o.SetEditable(true); return; }
        o.IsCloudBusy = true;
        AppLog.Write($"Sending order #{o.OrderNumber} into production");
        try
        {
            o.CloudId ??= Guid.NewGuid().ToString();          // the PDF is filed under the order id (company server folder)
            // v0.6.14 the PDF and pictures never stop the order: a problem storing them is reported, the order still goes into production
            string? pdfPath = null, fileName = null, filesProblem = null;
            var sheet = o.CaptureSheet(AssetStore.Register);
            try { (pdfPath, fileName) = await UploadPdfAsync(o, o.LastPdfPath); }
            catch (Exception ex) { filesProblem = "the PDF could not be stored (" + ex.Message + ")"; AppLog.Write($"#{o.OrderNumber} PDF not stored", ex); }
            try { await AssetStore.UploadAsync(sheet.ImageHashes()); }
            catch (Exception ex)
            {
                filesProblem = (filesProblem == null ? "" : filesProblem + "; ") + "some pictures could not be stored yet (" + ex.Message + ")";
                AppLog.Write($"#{o.OrderNumber} pictures not stored", ex);
                RetryPictures(sheet.ImageHashes().ToList());
            }
            var header = o.Header();
            var json = sheet.ToJson();
            OrderRow row;
            if (o.CloudId != null && o.CloudStatus == "approved")
            {
                row = await Api.UpdateApprovedAsync(o.CloudId, header, json, pdfPath, fileName);
                o.ShowStatus($"✔  Order #{o.OrderNumber} updated online (new PDF version)", 8);
            }
            else
            {
                o.CloudId ??= Guid.NewGuid().ToString();
                // v0.3: the printing method decides the production sections
                var methods = o.PrintMethods.Where(m => m.IsSelected).Select(m => m.Name).ToList();
                header.WorkflowStages = Workflow.StagesFor(Workflow.ForOrderType(o.Type.Id), methods);
                row = await Api.ApproveAsync(o.CloudId, header, json, pdfPath, fileName);
                o.CloudStatus = row.Status;
                o.ShowStatus($"✔  Order #{row.OrderNumber} submitted - in production. Share the confirmation with the customer below.", 10);
            }
            o.CloudUpdatedAt = row.UpdatedAt;
            o.OrderDate ??= row.ApprovedAt ?? DateTimeOffset.Now;
            // v0.6.14 sent: nothing waits on this PC any more
            AppLog.Write($"Order #{row.OrderNumber} is online ({row.Status})");
            o.SendFailed = false;
            UnsentStore.Remove(o);
            if (filesProblem != null && !SelfTest.IsRunning)
                MessageBox.Show(Application.Current.MainWindow, $"Order #{row.OrderNumber} is in production and everyone can see it, but {filesProblem}.\n\nPromoSys keeps trying to store the pictures. If the PDF is missing, open the order and press Edit → Submit once more later.",
                    AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Information);
            // v0.6.5: the order is in Payments and goes to Finance; unit prices the Order Clerk typed are saved with it
            try { await SavePricingAsync(o); } catch (CloudException) { /* prices can be saved later with Save prices */ }
            await SendQueuedAsync(o);
            if (o.Customer.Trim().Length > 0) _ = CustomerStore.RegisterQuietlyAsync(o.Customer, o.CustomerNumber);
            _ = OrderArchive.SaveAsync(header, row.Id, json, pdfPath, fileName, o.OrderDate.Value);
            await RefreshQuietly(_refresh);
        }
        catch (Exception ex)
        {
            if (o.CloudStatus != "approved") o.CloudId = null;   // not online: Submit again later sends it
            NotSent(o, ex is CloudException ? ex.Message : ex.Message + " (" + ex.GetType().Name + ")", ex);
        }
        finally { o.IsCloudBusy = false; }
    }

    /// <summary>
    /// v0.6.14 the order is NOT in production: a red banner with "Send into production" on the sheet, a clear warning, the
    /// sheet kept on this PC (it opens again at the next start) and an automatic new try every 2 minutes.
    /// </summary>
    private void NotSent(OrderViewModel o, string reason, Exception? ex = null)
    {
        AppLog.Write($"Order #{o.OrderNumber} NOT sent into production: {reason}", ex);
        bool first = !o.SendFailed;
        o.SendFailedText = $"Order #{o.OrderNumber} is saved on this PC but NOT in production - other sections cannot see it yet. {reason}";
        o.SendFailed = true;
        UnsentStore.Save(o, reason);
        o.ShowStatus("⚠  Not sent into production - press Send into production", 15);
        if (first && !SelfTest.IsRunning)
            MessageBox.Show(Application.Current.MainWindow,
                $"Order #{o.OrderNumber} was saved on this PC, but it is NOT in production yet - other sections cannot see it.\n\n{reason}\n\n" +
                "PromoSys tries again every 2 minutes. You can also press \"Send into production\" on the sheet. The order stays safe on this PC until it is sent.",
                AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
        Retry.Add(o);
        if (!_retryTimer.IsEnabled) _retryTimer.Start();
    }

    private readonly HashSet<OrderViewModel> Retry = new();
    private System.Windows.Threading.DispatcherTimer? _retryTimerField;
    private System.Windows.Threading.DispatcherTimer _retryTimer
    {
        get
        {
            if (_retryTimerField != null) return _retryTimerField;
            _retryTimerField = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
            _retryTimerField.Tick += async (_, _) =>
            {
                foreach (var o in Retry.ToList())
                {
                    if (!o.SendFailed || o.IsEditable || o.CloudStatus == "approved") { Retry.Remove(o); continue; }
                    if (o.IsCloudBusy || !AppSession.IsOnline) continue;
                    await AfterLocalSubmitAsync(o);
                    if (!o.SendFailed) Retry.Remove(o);
                }
                if (Retry.Count == 0) _retryTimerField!.Stop();
            };
            return _retryTimerField;
        }
    }

    /// <summary>Pictures that could not be stored: tried again in the background until they are.</summary>
    private static void RetryPictures(List<string> hashes)
    {
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 30; i++)
            {
                await Task.Delay(TimeSpan.FromMinutes(2)).ConfigureAwait(false);
                try { await AssetStore.UploadAsync(hashes).ConfigureAwait(false); AppLog.Write($"{hashes.Count} waiting picture(s) stored"); return; }
                catch (Exception ex) { AppLog.Write("Waiting pictures still not stored", ex); }
            }
        });
    }

    /// <summary>Makes the order PDF (or uses the one Submit just saved) and stores it in Documents (company server or online).</summary>
    private static async Task<(string Path, string FileName)> UploadPdfAsync(OrderViewModel o, string? existing = null)
    {
        var local = existing != null && File.Exists(existing) ? existing : SheetOutput.AutoSavePdf(o);
        if (local == null) throw new CloudException("The PDF could not be made" + (SheetOutput.LastPdfError is { Length: > 0 } why ? ": " + why : "."));
        var bytes = await File.ReadAllBytesAsync(local);
        var fileName = Path.GetFileName(local);
        if (FileStore.UseServer && o.CloudId != null) await FileStore.SendOrderInfoAsync(o.CloudId, ServerInfo(o.Header(), "approved"));
        var remote = $"orders/{o.CloudId}/{DateTime.Now:yyyyMMdd-HHmmss}_{StorageSafe(fileName)}";
        var stored = await FileStore.SaveAsync("documents", remote, bytes, "application/pdf");
        return (stored, fileName);
    }

    /// <summary>Storage file names: letters, digits, dot, dash and underscore only (the real name is kept in the record).</summary>
    public static string StorageSafe(string name)
    {
        var s = string.Concat(name.Select(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '-' or '_' ? c : '_'));
        return s.Length > 80 ? s[^80..] : s.Length == 0 ? "file" : s;
    }

    private static void Remember(OrderViewModel o)
    {
        var s = SettingsService.Instance;
        if (int.TryParse(o.OrderNumber.Trim(), out var n) && n > s.LastOrderNumber) s.LastOrderNumber = n;
        s.RememberCustomer(o.Customer.Trim());
        s.Save();
    }
}
