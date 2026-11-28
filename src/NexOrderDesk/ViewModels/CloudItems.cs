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
        "submitted" => Row.IsResubmitted ? "Re-submitted" : "Submitted",
        "approved" => "Approved",
        "declined" => "Declined",
        _ => "Draft"
    };
    public Brush StatusBrush => Row.Status switch
    {
        "approved" => StatusBrushes.Green,
        "declined" => StatusBrushes.Red,
        "submitted" => StatusBrushes.Amber,
        _ => StatusBrushes.Grey
    };
    public bool IsDeclined => Row.Status == "declined";
    public string DeclineReason => Row.DeclineReason;
    public string ApprovedText => Row.ApprovedAt != null ? $"Approved {TimeText.Full(Row.ApprovedAt)} by {Row.ApprovedByName}" : "";
    public string StageText => Row.IsCompleted ? "Completed" : Workflow.NameOf(Row.CurrentStage);
    public bool HasPdf => !string.IsNullOrEmpty(Row.PdfPath);
    /// <summary>A new message from the Order Clerk (approved / declined) not opened yet.</summary>
    public bool HasUnread { get => _unread; set => Set(ref _unread, value); }
}

/// <summary>One of the 8 small progress segments on a dashboard row.</summary>
public sealed record StageSegment(string Name, bool Done, bool Current);

/// <summary>One order on the Order Progress dashboard.</summary>
public sealed class ProgressItem
{
    public ProgressItem(OrderRow row, Profile? me, DateTime today)
    {
        Row = row;
        Health = Workflow.Health(row, today);
        var done = Workflow.DoneFromCurrent(row.CurrentStage, row.ProductionStatus);
        Segments = Workflow.Stages.Select(s => new StageSegment(s.ShortName, done.Contains(s.Key), s.Key == row.CurrentStage && !row.IsCompleted)).ToList();
        if (me != null)
        {
            var act = Workflow.Actionable(me, done, row.ProductionStatus);
            ActionStage = act.FirstOrDefault();
        }
    }
    public OrderRow Row { get; }
    public string Id => Row.Id;
    public string OrderNumber => Row.OrderNumber.Length > 0 ? Row.OrderNumber : "—";
    public string OrderName => Row.OrderName.Length > 0 ? Row.OrderName : Row.OrderTypeName;
    public string CustomerNumber => Row.CustomerNumber.Length > 0 ? Row.CustomerNumber : "—";
    public string Customer => Row.Customer;
    public string TypeName => Row.OrderTypeName.Replace(" Order", "", StringComparison.OrdinalIgnoreCase);
    public string CurrentStageName => Row.IsCompleted ? "Completed" : Workflow.Find(Row.CurrentStage)?.ShortName ?? "—";
    public string CurrentStageFull => Row.IsCompleted ? "Completed" : Workflow.NameOf(Row.CurrentStage);
    public int StageNumber => Row.IsCompleted ? 8 : Workflow.SeqOf(Row.CurrentStage);
    public string StepText => Row.IsCompleted ? "8 / 8" : $"{Workflow.SeqOf(Row.CurrentStage)} / 8";
    public IReadOnlyList<StageSegment> Segments { get; }
    public OrderHealth Health { get; }
    public string HealthText => Workflow.HealthText(Health);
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
}

/// <summary>A stage in the order detail timeline.</summary>
public sealed class StageRow
{
    public StageRow(StageInfo s, StageEvent? e, bool isCurrent, bool canAct, string waitReason)
    { Stage = s; Event = e; IsCurrent = isCurrent; CanAct = canAct; WaitReason = waitReason; }
    public StageInfo Stage { get; }
    public StageEvent? Event { get; }
    public string Number => Stage.Seq.ToString();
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
