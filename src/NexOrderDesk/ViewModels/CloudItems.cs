using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>Relative times for lists ("5 min ago", "yesterday 14:20", "28 Nov 10:05").</summary>
public static class TimeText
{
    public static string Ago(DateTimeOffset? t)
    {
        if (t == null) return "";
        var local = t.Value.ToLocalTime();
        var d = DateTimeOffset.Now - local;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} min ago";
        if (local.Date == DateTime.Today) return "today " + local.ToString("HH:mm");
        if (local.Date == DateTime.Today.AddDays(-1)) return "yesterday " + local.ToString("HH:mm");
        return local.ToString("dd MMM HH:mm");
    }
    public static string Full(DateTimeOffset? t) => t == null ? "" : t.Value.ToLocalTime().ToString("dd MMM yyyy  HH:mm");
    public static string Date(DateTime? d) => d?.ToString("dd MMM yyyy") ?? "not set";
}

/// <summary>One order in the Order Clerk / Marketing side lists and the Approved Orders list.</summary>
public sealed class CloudOrderItem : ObservableObject
{
    private bool _unread;
    public CloudOrderItem(OrderRow row) { Row = row; }
    public OrderRow Row { get; }

    /// <summary>An order only in the company server archive (old imported PDF, or no longer online): it opens as PDF.</summary>
    public bool IsArchiveOnly { get; private init; }
    public bool CanOpenSheet => !IsArchiveOnly;
    public string? PdfName { get; private init; }
    public string SourceText { get; private init; } = "";
    public bool HasSource => SourceText.Length > 0;
    public string FinanceTip => Row.FinanceOk ? $"Price and advance checked by {Row.FinanceByName} {TimeText.Full(Row.FinanceAt)}" +
        (Row.FinanceNote.Length > 0 ? " - " + Row.FinanceNote : "") : "";
    public string FinanceResult => Row.FinanceStatus switch { "approved" => "FIN. OK", "rejected" => "REJECTED", _ => "" };
    public Brush FinanceBrush => Row.FinanceStatus == "approved" ? StatusBrushes.Green : StatusBrushes.Red;
    public string FinanceWhen => $"{TimeText.Full(Row.FinanceAt)} · {Row.FinanceByName}" + (Row.FinanceStatus == "rejected" && Row.FinanceNote.Length > 0 ? " · " + Row.FinanceNote : "");
    public DateTimeOffset SortDate => Row.ApprovedAt ?? Row.DeclinedAt ?? Row.SubmittedAt ?? Row.CreatedAt;

    public static CloudOrderItem FromArchive(ArchiveEntry a) => new(new OrderRow
    {
        Id = a.Id, OrderNumber = a.OrderNumber, OrderName = a.OrderName, Customer = a.Customer, CustomerNumber = a.Phone,
        Coordinator = a.Coordinator, OrderTypeName = a.TypeName, Status = a.Status, PdfPath = a.PdfRef, DeliveryDateText = a.DeliveryDate,
        ApprovedAt = a.OrderDate, CreatedAt = a.OrderDate ?? DateTimeOffset.MinValue,
    })
    { IsArchiveOnly = true, PdfName = a.PdfName, SourceText = a.Source == "imported" ? "OLD PDF" : "ARCHIVE", IsImported = a.Source == "imported" };
    /// <summary>An old PDF imported into the archive (NEX ORDER DESK / auto-saved PDFs).</summary>
    public bool IsImported { get; private init; }

    /// <summary>
    /// v0.5: one entry per order in the history lists. The same order could show twice: online + its archive copy, or the
    /// order's auto-saved PDF imported again as an "old PDF" (same number and name). Online orders win, then archive
    /// records, then imported PDFs (newest first). Different orders that only share an old number stay separate.
    /// </summary>
    public static List<CloudOrderItem> Distinct(IEnumerable<CloudOrderItem> items)
    {
        static int Rank(CloudOrderItem i) => !i.IsArchiveOnly ? 0 : i.IsImported ? 2 : 1;
        var kept = new List<CloudOrderItem>();
        var ids = new HashSet<string>();
        foreach (var i in items.OrderBy(Rank).ThenByDescending(i => i.SortDate))
        {
            if (!ids.Add(i.Id)) continue;
            if (kept.Any(k => SameOrder(k, i))) continue;
            kept.Add(i);
        }
        return kept;
    }

    private static string Norm(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static bool SameOrder(CloudOrderItem a, CloudOrderItem b)
    {
        if (!a.IsArchiveOnly && !b.IsArchiveOnly) return false;                      // two online orders are never merged
        var na = a.Row.OrderNumber.Trim().TrimStart('#'); var nb = b.Row.OrderNumber.Trim().TrimStart('#');
        if (na.Length == 0 || !string.Equals(na, nb, StringComparison.OrdinalIgnoreCase)) return false;
        string ta = Norm(a.Row.OrderName), tb = Norm(b.Row.OrderName);
        if (ta.Length == 0 || tb.Length == 0 || ta == tb || ta.Contains(tb) || tb.Contains(ta)) return true;
        // imported file names often hold "number_customer_order": compare with the customer too
        string ca = Norm(a.Row.Customer + a.Row.OrderName), cb = Norm(b.Row.Customer + b.Row.OrderName);
        return ca.Contains(tb) || cb.Contains(ta);
    }
    public string Id => Row.Id;

    private Models.OrderTypeDef? LocalType =>
        SettingsService.Instance.OrderTypes.FirstOrDefault(t => t.Id == Row.OrderTypeId);
    /// <summary>T-shirt, Jacket, Bottoms, Flags ... (the order type).</summary>
    public string TypeName => (LocalType?.Name ?? (Row.OrderTypeName.Length > 0 ? Row.OrderTypeName : "Order"))
        .Replace(" Order", "", StringComparison.OrdinalIgnoreCase);
    public Brush TypeBrush => LocalType != null ? Models.ColorMath.Brush(LocalType.AccentHex) : StatusBrushes.Grey;
    public string Coordinator => Row.Coordinator.Length > 0 ? Row.Coordinator : Row.CreatedByName;
    public string DeliveryText => Row.DeliveryDate is { } d ? "Delivery " + d.ToString("dd MMM") : "Delivery not set";
    public bool HasDelivery => Row.DeliveryDate.HasValue;
    public string OrderNumberText => Row.OrderNumber.Length > 0 ? "#" + Row.OrderNumber : "";
    public bool HasOrderNumber => Row.OrderNumber.Length > 0;
    public string Title => Row.OrderName.Length > 0 ? Row.OrderName : TypeName + " order";
    public string WhenText => TimeText.Ago(Row.Status switch
    {
        "approved" => Row.ApprovedAt,
        "declined" => Row.DeclinedAt,
        _ => Row.ActivityAt
    });
    public bool IsResubmitted => Row.IsResubmitted;
    public string StatusText => Row.Status switch
    {
        "submitted" when Row.FinanceStatus == "pending" => "At Finance",
        "submitted" when Row.FinanceOk => "FIN. OK",
        "submitted" => Row.IsResubmitted ? "Re-submitted" : "Submitted",
        "approved" when Row.FinanceHold => "Waiting for Finance",
        "approved" => "Approved",
        "declined" => "Declined",
        _ => "Draft"
    };
    /// <summary>v0.6.10 the Order Clerk's "Waiting for Finance" list: Finance's answer (at Finance / correct it).</summary>
    public string HoldText => Row.FinanceStatus == "rejected"
        ? "Finance: " + (Row.FinanceNote.Length > 0 ? Row.FinanceNote : "correct the price / advance") + " - open the order, correct it and save"
        : "At Finance - printing and production start after FIN. OK";
    public bool HoldRejected => Row.FinanceStatus == "rejected";
    public Brush StatusBrush => Row.Status switch
    {
        "approved" => StatusBrushes.Green,
        "declined" => StatusBrushes.Red,
        "submitted" => StatusBrushes.Amber,
        _ => StatusBrushes.Grey
    };
    public bool IsDeclined => Row.Status == "declined";
    /// <summary>v0.6: approved orders can be copied as "Additional quantity".</summary>
    public bool IsApproved => Row.Status == "approved";
    public string DeclineReason => Row.DeclineReason;
    public string ApprovedText => IsArchiveOnly ? (Row.ApprovedAt != null ? "Order date " + TimeText.Full(Row.ApprovedAt) : "") :
        Row.Status switch
        {
            "declined" => $"Declined {TimeText.Full(Row.DeclinedAt)}",
            "submitted" when Row.DeclinedAt != null => $"Declined {TimeText.Full(Row.DeclinedAt)} · corrected and sent again",
            _ when Row.ApprovedAt != null => $"Approved {TimeText.Full(Row.ApprovedAt)} by {Row.ApprovedByName}",
            _ => TimeText.Full(Row.SubmittedAt ?? Row.CreatedAt)
        };
    public string StageText => IsArchiveOnly ? "Archived" :
        Row.Status switch
        {
            "declined" => "Declined: " + (Row.DeclineReason.Length > 0 ? Row.DeclineReason : "-"),
            "submitted" => Row.IsResubmitted ? "Re-submitted" : "Waiting for the Order Clerk",
            "draft" => "Draft",
            _ when Row.FinanceHold => Row.FinanceStatus == "rejected" ? "Finance: correct the price / advance" : "Waiting for Finance",
            _ => Row.IsCompleted ? "Completed" : Workflow.NameOf(Row.CurrentStage)
        };
    public bool HasPdf => !string.IsNullOrEmpty(Row.PdfPath);
    /// <summary>A new message from the Order Clerk (approved / declined) not opened yet.</summary>
    public bool HasUnread { get => _unread; set => Set(ref _unread, value); }

    // ---- v0.4 Marketing history: the three checks of a submitted order
    public string CustomerText => Row.Customer.Length > 0 ? Row.Customer : "-";
    public string FinanceState => Row.FinanceStatus switch
    {
        "approved" => "FIN. OK", "rejected" => "FIN. REJECTED", "pending" when Row.Status == "submitted" => "AT FINANCE", _ => ""
    };
    public Brush FinanceStateBrush => Row.FinanceStatus switch { "approved" => StatusBrushes.Green, "rejected" => StatusBrushes.Red, _ => StatusBrushes.Amber };
    public bool HasFinanceState => FinanceState.Length > 0;
    public string ClerkState => Row.Status switch
    {
        "approved" => "APPROVED", "declined" when !Row.DeclineReason.StartsWith("Finance:") => "DECLINED",
        "submitted" when Row.FinanceStatus != "pending" => "AT ORDER CLERK", _ => ""
    };
    public Brush ClerkStateBrush => Row.Status switch { "approved" => StatusBrushes.Green, "declined" => StatusBrushes.Red, _ => StatusBrushes.Amber };
    public bool HasClerkState => ClerkState.Length > 0;
    private OrderFinance? _pay;
    /// <summary>Payment summary (loaded separately for Marketing's lists).</summary>
    public OrderFinance? Pay { get => _pay; set { if (Set(ref _pay, value)) { OnPropertyChanged(nameof(PayState)); OnPropertyChanged(nameof(HasPayState)); OnPropertyChanged(nameof(PayStateBrush)); } } }
    public string PayState => _pay == null || _pay.Total <= 0 ? "" : _pay.PayStatus == "full" ? "FULL PAID"
        : "PAY. PENDING " + Money.Text(Math.Max(0, _pay.Total - _pay.Paid));
    public Brush PayStateBrush => _pay?.PayStatus == "full" ? StatusBrushes.Green : StatusBrushes.Amber;
    public bool HasPayState => PayState.Length > 0;

    /// <summary>v0.5 Marketing: after Finance and the Order Clerk approved, the message for the customer can be copied.</summary>
    public bool CanCopyMessage => Row.Status == "approved" && Row.OrderNumber.Trim().Length > 0;
    public ConfirmationInfo MessageInfo => new()
    {
        OrderNumber = Row.OrderNumber, OrderName = Row.OrderName, Customer = Row.Customer, OrderType = TypeName,
        DeliveryDate = Row.DeliveryDate ?? DateTime.Today, Total = _pay?.Total ?? 0, Paid = _pay?.Paid ?? 0, Coordinator = Coordinator,
    };
    public bool IsDraft => Row.Status == "draft";
    public string ResubmitText => Row.SubmitCount > 1 ? $"sent {Row.SubmitCount}x" : "";
}

/// <summary>One of the 8 small progress segments on a dashboard row.</summary>
public sealed record StageSegment(string Name, bool Done, bool Current);

/// <summary>One order on the Order Progress dashboard.</summary>
public sealed class ProgressItem : ObservableObject
{
    public ProgressItem(OrderRow row, Profile? me, DateTime today)
    {
        Row = row;
        Health = Workflow.Health(row, today);
        // v0.2: each order follows its own workflow (Cut and Print / Print and Press have fewer stages - the others are hidden)
        var stages = row.Stages;
        var done = Workflow.DoneFromCurrent(row.CurrentStage, row.ProductionStatus, stages);
        Segments = stages.Select(k => new StageSegment(Workflow.ShortNameOf(k), done.Contains(k), k == row.CurrentStage && !row.IsCompleted)).ToList();
        _count = stages.Count;
        _pos = row.IsCompleted ? stages.Count : Math.Max(1, stages.ToList().IndexOf(row.CurrentStage ?? "") + 1);
        _done = row.IsCompleted ? stages.Count : stages.Count(done.Contains);
        HasDesignStage = stages.Contains("design");
        WorkflowName = Workflow.FindWorkflow(row.WorkflowKey)?.Name ?? "";
        if (me != null)
        {
            var act = Workflow.Actionable(me, done, row.ProductionStatus, stages);
            ActionStage = act.FirstOrDefault();
        }
    }
    private readonly int _count, _pos, _done;
    private ImageSource? _preview;

    // ---- v0.6.9 picture cards (like an online order tracker) and the designer
    /// <summary>The order's first picture (cached on this PC by AssetStore).</summary>
    public ImageSource? Preview { get => _preview; set { if (Set(ref _preview, value)) OnPropertyChanged(nameof(HasPreview)); } }
    public bool HasPreview => _preview != null;
    /// <summary>0-100: the share of the sections that are done.</summary>
    public double Percent => _count == 0 ? 0 : Math.Round(100.0 * _done / _count);
    public string PercentText => $"{Percent:0}%";
    /// <summary>The progress bar: green when completed, red when delayed, amber when due soon, otherwise gold.</summary>
    public Brush BarBrush => Health switch
    {
        OrderHealth.Completed => StatusBrushes.Green,
        OrderHealth.Delayed => StatusBrushes.Red,
        OrderHealth.DueSoon => StatusBrushes.Amber,
        _ => StatusBrushes.Yellow
    };
    public string TrackerText => Row.IsCompleted ? "Completed - every section is done"
        : Row.ProductionStatus == "awaiting_final" ? "Waiting for the final OK"
        : $"Now at {CurrentStageFull}  ·  {_done} of {_count} done";
    /// <summary>v0.6.10 the card: where the order is now (once, above the one bar) and how far.</summary>
    public string StageNow => Row.IsCompleted ? "Completed" : Row.ProductionStatus == "awaiting_final" ? "Waiting for the final OK" : CurrentStageFull;
    public string StepTip => Row.IsCompleted ? "Every section is done" : $"Section {_pos} of {_count} - {_done} done";
    public bool HasDesignStage { get; }
    public bool HasWorkflowName => WorkflowName.Length > 0;
    public string Designer => Row.Designer;
    public bool HasDesigner => Row.Designer.Length > 0;
    public bool CanSetDesigner => DesignerMenu.CanSet;
    /// <summary>The designer chip shows when a designer is set, or when this user may choose one for an order with a design section.</summary>
    public bool ShowDesigner => HasDesigner || (CanSetDesigner && HasDesignStage);
    public string DesignerText => HasDesigner ? Row.Designer : "Choose designer";
    public string DesignerTip => CanSetDesigner ? "Designer of this order - click to choose or add a designer" : "Designer of this order";
    public void DesignerChanged()
    {
        foreach (var n in new[] { nameof(Designer), nameof(HasDesigner), nameof(ShowDesigner), nameof(DesignerText) }) OnPropertyChanged(n);
    }
    /// <summary>Cut and Print, Print and Press, GMT ... ("" for orders from before workflows).</summary>
    public string WorkflowName { get; }
    public OrderRow Row { get; }
    public string Id => Row.Id;
    public string OrderNumber => Row.OrderNumber.Length > 0 ? Row.OrderNumber : "—";
    public string OrderName => Row.OrderName.Length > 0 ? Row.OrderName : Row.OrderTypeName;
    public string CustomerNumber => Row.CustomerNumber.Length > 0 ? Row.CustomerNumber : "—";
    public string Customer => Row.Customer;
    public string TypeName => Row.OrderTypeName.Replace(" Order", "", StringComparison.OrdinalIgnoreCase);
    public string CurrentStageName => Row.IsCompleted ? "Completed" : Workflow.Find(Row.CurrentStage)?.ShortName ?? "—";
    public string CurrentStageFull => Row.IsCompleted ? "Completed" : Workflow.NameOf(Row.CurrentStage);
    public int StageNumber => _pos;
    public string StepText => $"{_pos} / {_count}";
    public IReadOnlyList<StageSegment> Segments { get; }
    public OrderHealth Health { get; }
    public string HealthText => Workflow.HealthText(Health);
    /// <summary>v0.6.10 the card's last line for people whose section it is not: since when it is in production / when it was done.</summary>
    public string HealthNote => Row.IsCompleted ? "Completed " + TimeText.Ago(Row.CompletedAt) : "Approved " + TimeText.Ago(Row.ApprovedAt);
    public Brush HealthBrush => Health switch
    {
        OrderHealth.Delayed => StatusBrushes.Red,
        OrderHealth.DueSoon => StatusBrushes.Amber,
        OrderHealth.AwaitingFinal => StatusBrushes.Yellow,
        OrderHealth.Completed => StatusBrushes.Green,
        _ => StatusBrushes.Grey
    };
    public bool IsDelayed => Health == OrderHealth.Delayed;
    public string DeliveryText => Row.DeliveryDate?.ToString("dd MMM") ?? "—";
    public string DeliveryDay => Row.DeliveryDate?.ToString("ddd") ?? "";
    public string CompletedText => Row.CompletedAt != null ? TimeText.Full(Row.CompletedAt) : "";
    /// <summary>The section this user can mark as done right now (null = nothing to do).</summary>
    public string? ActionStage { get; }
    public bool CanAct => ActionStage != null;
    public string ActionText => ActionStage == Workflow.FinalApproval ? "✔  Order OK" : "✔  " + (Workflow.Find(ActionStage)?.ShortName ?? "") + " done";
    /// <summary>1.0 the card button: the section name only (it shrinks to fit, never cut); the tooltip says the whole thing.</summary>
    public string ActionShort => ActionStage == Workflow.FinalApproval ? "Order OK" : (Workflow.Find(ActionStage)?.ShortName ?? "Done");
    public string ActionTip => ActionStage == Workflow.FinalApproval ? "Mark the order OK (final approval)"
        : $"Mark {Workflow.Find(ActionStage)?.ShortName ?? "your section"} done - the order moves to the next section";
    /// <summary>Stages that this Done completes too (skipped stages, the final OK in Cut and Print / Print and Press).</summary>
    public List<string> AlsoCompletes => ActionStage == null ? new() :
        Workflow.Completes(ActionStage, Workflow.DoneFromCurrent(Row.CurrentStage, Row.ProductionStatus, Row.Stages), Row.Stages, Row.WorkflowKey).Skip(1).ToList();
}

/// <summary>A stage in the order detail timeline.</summary>
public sealed class StageRow
{
    public StageRow(StageInfo s, StageEvent? e, bool isCurrent, bool canAct, string waitReason, int number = 0)
    { Stage = s; Event = e; IsCurrent = isCurrent; CanAct = canAct; WaitReason = waitReason; _number = number > 0 ? number : s.Seq; }
    private readonly int _number;
    public StageInfo Stage { get; }
    public StageEvent? Event { get; }
    public string Number => _number.ToString();
    public string Name => Stage.Name;
    public bool IsDone => Event != null;
    public bool IsCurrent { get; }
    public bool IsPending => !IsDone && !IsCurrent;
    public bool CanAct { get; }
    public string WaitReason { get; }
    public string DoneText => Event == null ? (IsCurrent ? "In progress" : "") :
        $"{TimeText.Full(Event.DoneAt)}  ·  {Event.DoneByName}" + (Event.Auto ? "  (automatic)" : "");
    public string Note => Event?.Note ?? "";
    public bool HasNote => Note.Length > 0;
    public string ActionText => Stage.Key == Workflow.FinalApproval ? "✔  Mark order OK" : "✔  Mark as Done";
}
