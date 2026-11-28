namespace NexOrderDesk.Cloud;

public sealed record StageInfo(string Key, string Name, string ShortName, int Seq, bool Skippable);

public enum OrderHealth { OnTrack, DueSoon, Delayed, AwaitingFinal, Completed }

/// <summary>
/// The production workflow (same rules as the database function complete_stage):
///  1 Order Received - 2 Design - 3 Printing - 4 Fabric Preparation &amp; Cutting - 5 Sublimation Pressing -
///  6 Sewing &amp; Bundling - 7 QC &amp; Packing - 8 Final Approval by the Production Manager.
/// Stages are done in order. Fabric Preparation &amp; Cutting may be skipped: Sublimation Pressing only needs stages 1-3
/// and completes Fabric Preparation &amp; Cutting automatically. The app uses these rules to show the right buttons;
/// the database enforces them again.
/// </summary>
public static class Workflow
{
    public const string ProductionManagerDept = "production_manager";
    public const string OrderReceived = "order_received", Design = "design", Printing = "printing", FabricCutting = "fabric_cutting",
        Pressing = "sublimation_pressing", Sewing = "sewing_bundling", QcPacking = "qc_packing", FinalApproval = "final_approval";

    public static IReadOnlyList<StageInfo> Stages { get; } = new[]
    {
        new StageInfo(OrderReceived, "Order Received", "Received", 1, false),
        new StageInfo(Design, "Design", "Design", 2, false),
        new StageInfo(Printing, "Printing (Sublimation Paper Printing)", "Printing", 3, false),
        new StageInfo(FabricCutting, "Fabric Preparation & Cutting", "Fabric & Cutting", 4, true),
        new StageInfo(Pressing, "Sublimation Pressing", "Pressing", 5, false),
        new StageInfo(Sewing, "Sewing & Bundling", "Sewing", 6, false),
        new StageInfo(QcPacking, "QC & Packing", "QC & Packing", 7, false),
        new StageInfo(FinalApproval, "Final Approval by Production Manager", "Final OK", 8, false),
    };

    /// <summary>The only sections a Production Manager account can complete (and only it can give the final approval).</summary>
    public static IReadOnlyList<string> ProductionManagerStages { get; } = new[] { FabricCutting, Sewing, QcPacking, FinalApproval };

    public static StageInfo? Find(string? key) => Stages.FirstOrDefault(s => s.Key == key);
    public static int SeqOf(string? key) => Find(key)?.Seq ?? (Stages.Count + 1);
    public static string NameOf(string? key) => Find(key)?.Name ?? (string.IsNullOrEmpty(key) ? "Completed" : key);

    /// <summary>Stages done for an order in production. Because stages are completed in order, everything before the
    /// current stage is done (a skipped Fabric Preparation &amp; Cutting is completed automatically with Pressing).</summary>
    public static HashSet<string> DoneFromCurrent(string? currentStage, string productionStatus)
    {
        if (productionStatus == "completed") return Stages.Select(s => s.Key).ToHashSet();
        if (productionStatus == "none") return new HashSet<string>();
        int cur = SeqOf(currentStage);
        return Stages.Where(s => s.Seq < cur).Select(s => s.Key).ToHashSet();
    }

    /// <summary>Permissions a user may hold, after the department rule (Production Manager: only its four sections;
    /// final approval only for the Production Manager).</summary>
    public static List<string> CleanPermissions(string department, IEnumerable<string> keys)
    {
        var valid = keys.Where(k => Find(k) != null).Distinct().OrderBy(SeqOf).ToList();
        return department == ProductionManagerDept
            ? valid.Where(k => ProductionManagerStages.Contains(k)).ToList()
            : valid.Where(k => k != FinalApproval).ToList();
    }

    /// <summary>Can <paramref name="me"/> mark <paramref name="stage"/> as done now? <paramref name="reason"/> says why not.</summary>
    public static bool CanComplete(Profile me, string stage, ISet<string> done, string productionStatus, out string reason)
    {
        reason = "";
        var s = Find(stage);
        if (s == null) { reason = "Unknown section"; return false; }
        if (productionStatus == "completed") { reason = "Order completed"; return false; }
        if (productionStatus == "none") { reason = "Order is not in production"; return false; }
        if (done.Contains(stage)) { reason = "Already done"; return false; }
        if (!me.HasStage(stage)) { reason = "Not your section"; return false; }
        if (stage == FinalApproval && !me.IsProductionManager) { reason = "Production Manager only"; return false; }
        if (stage == OrderReceived) { reason = "Done by the Order Clerk's approval"; return false; }
        var missing = Stages.Where(x => x.Seq < s.Seq && !(stage == Pressing && x.Key == FabricCutting) && !done.Contains(x.Key))
                            .Select(x => x.ShortName).ToList();
        if (missing.Count > 0) { reason = "Waiting for " + string.Join(", ", missing); return false; }
        return true;
    }

    /// <summary>Sections the user can mark as done right now on this order (usually one; Pressing can also be done while
    /// Fabric Preparation &amp; Cutting is still open).</summary>
    public static List<string> Actionable(Profile me, ISet<string> done, string productionStatus) =>
        Stages.Where(s => CanComplete(me, s.Key, done, productionStatus, out _)).Select(s => s.Key).ToList();

    /// <summary>Stages that will be marked done by completing <paramref name="stage"/> (Pressing also closes Fabric &amp; Cutting).</summary>
    public static List<string> Completes(string stage, ISet<string> done)
    {
        var list = new List<string> { stage };
        if (stage == Pressing && !done.Contains(FabricCutting)) list.Add(FabricCutting);
        return list;
    }

    /// <summary>On track / due soon (2 days) / delayed (delivery date passed) / waiting for the final OK / completed.</summary>
    public static OrderHealth Health(OrderRow o, DateTime today)
    {
        if (o.IsCompleted) return OrderHealth.Completed;
        var d = o.DeliveryDate;
        if (d.HasValue && d.Value.Date < today.Date) return OrderHealth.Delayed;
        if (o.ProductionStatus == "awaiting_final") return OrderHealth.AwaitingFinal;
        if (d.HasValue && (d.Value.Date - today.Date).TotalDays <= 2) return OrderHealth.DueSoon;
        return OrderHealth.OnTrack;
    }

    public static string HealthText(OrderHealth h) => h switch
    {
        OrderHealth.Delayed => "Delayed",
        OrderHealth.DueSoon => "Due soon",
        OrderHealth.AwaitingFinal => "Awaiting final OK",
        OrderHealth.Completed => "Completed",
        _ => "On track"
    };

    /// <summary>0..1 - share of the 8 stages done.</summary>
    public static double Progress(string? currentStage, string productionStatus) =>
        productionStatus == "completed" ? 1.0 : productionStatus == "none" ? 0 : (SeqOf(currentStage) - 1) / (double)Stages.Count;

    /// <summary>Default permissions for a department (Admin can change them afterwards).</summary>
    public static Profile Preset(string department, string name)
    {
        var p = new Profile { DisplayName = name, Department = department, CanViewProgress = true, Active = true };
        switch (department)
        {
            case "admin": p.IsAdmin = true; p.CanViewSheets = true; p.SheetRole = "clerk"; p.CanSwitchLayout = true; break;
            case "order_clerk": p.CanViewSheets = true; p.SheetRole = "clerk"; break;
            case "marketing": p.CanViewSheets = true; p.SheetRole = "marketing"; break;
            case "design": p.StagePermissions = new() { Design }; break;
            case "printing": p.StagePermissions = new() { Printing }; break;
            case "pressing": p.StagePermissions = new() { Pressing }; break;
            case ProductionManagerDept: p.StagePermissions = ProductionManagerStages.ToList(); break;
        }
        return p;
    }
}
