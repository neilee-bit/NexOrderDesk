namespace NexOrderDesk.Cloud;

public sealed record StageInfo(string Key, string Name, string ShortName, int Seq, bool Skippable);

public enum OrderHealth { OnTrack, DueSoon, Delayed, AwaitingFinal, Completed }

/// <summary>
/// The production workflow rules (the same rules as the database function complete_stage):
///  * every order follows its own workflow (list of stages, chosen at approval by order type, e.g. GMT (garment),
///    Cut and Print, Print and Press - Admin can change them and add stages)
///  * stages are done in the workflow's order; a skippable stage (Fabric Preparation &amp; Cutting) is completed
///    automatically when a later stage is done
///  * Final approval: anyone with the final approval permission, after all other stages; in workflows with
///    "complete with stage" (Cut and Print, Print and Press) the pressing section's Done is also the final approval
/// The app uses these rules for its buttons; the database enforces them again.
/// </summary>
public static class Workflow
{
    public const string ProductionManagerDept = "production_manager";
    public const string OrderReceived = "order_received", Design = "design", Printing = "printing", FabricCutting = "fabric_cutting",
        Pressing = "sublimation_pressing", InEmbroidery = "in_embroidery", Sewing = "sewing_bundling", QcPacking = "qc_packing", FinalApproval = "final_approval";

    private static readonly StageInfo[] BuiltIn =
    {
        new(OrderReceived, "Order Received", "Received", 1, false),
        new(Design, "Design", "Design", 2, false),
        new(Printing, "Paper Printing", "Printing", 3, false),
        new(FabricCutting, "Fabric Preparation & Cutting", "Fabric & Cutting", 4, true),
        new(Pressing, "Sublimation Pressing", "Pressing", 5, false),
        new(InEmbroidery, "In Embroidery", "In Embroidery", 6, false),      // v0.6.3 embroidery done outside (embroidery orders only)
        new(Sewing, "Sewing & Bundling", "Sewing Line", 7, false),
        new(QcPacking, "QC & Packing", "QC & Packing", 8, false),
        new(FinalApproval, "Final Approval", "Final OK", 9, false),
    };

    /// <summary>All stages (from the server after sign-in; built-in list offline).</summary>
    public static IReadOnlyList<StageInfo> Stages { get; private set; } = BuiltIn;

    /// <summary>Workflows from the server (empty offline).</summary>
    public static IReadOnlyList<WorkflowDef> Workflows { get; private set; } = Array.Empty<WorkflowDef>();

    /// <summary>Sections the Production Manager usually does (department preset only - Admin can change everything).</summary>
    public static IReadOnlyList<string> ProductionManagerStages { get; } = new[] { FabricCutting, InEmbroidery, Sewing, QcPacking, FinalApproval };

    /// <summary>Loads the server's stages and workflows (called after sign-in).</summary>
    public static void LoadCatalog(IEnumerable<StageDef> stages, IEnumerable<WorkflowDef> workflows)
    {
        var list = stages.OrderBy(s => s.Seq).Select(s =>
        {
            var builtIn = BuiltIn.FirstOrDefault(b => b.Key == s.Key);
            return new StageInfo(s.Key, s.Name, builtIn?.ShortName ?? Short(s.Name), s.Seq, s.Skippable);
        }).ToList();
        if (list.Count > 0) Stages = list;
        Workflows = workflows.Where(w => w.Stages.Count > 0).OrderBy(w => w.Sort).ThenBy(w => w.Name).ToList();
    }

    private static string Short(string name) => name.Length <= 16 ? name : name[..15] + "…";

    public static StageInfo? Find(string? key) => Stages.FirstOrDefault(s => s.Key == key);
    public static int SeqOf(string? key) => Find(key)?.Seq ?? (Stages.Count + 1);
    public static string NameOf(string? key) => Find(key)?.Name ?? (string.IsNullOrEmpty(key) ? "Completed" : key);
    public static string ShortNameOf(string? key) => Find(key)?.ShortName ?? NameOf(key);
    public static bool IsSkippable(string key) => Find(key)?.Skippable ?? false;

    public static WorkflowDef? FindWorkflow(string? key) => Workflows.FirstOrDefault(w => w.Key == key);

    /// <summary>The workflow an order type uses automatically (GMT when none matches).</summary>
    public static WorkflowDef? ForOrderType(string? orderTypeId) =>
        Workflows.Where(w => w.Active).FirstOrDefault(w => orderTypeId != null && w.OrderTypes.Contains(orderTypeId))
        ?? Workflows.FirstOrDefault(w => w.Key == "full") ?? Workflows.FirstOrDefault();

    /// <summary>All stage keys in the default order (orders approved before workflows existed).</summary>
    public static IReadOnlyList<string> AllKeys => Stages.Select(s => s.Key).Where(k => k != InEmbroidery).ToList();   // In Embroidery: embroidery orders only

    /// <summary>Stages done for an order in production: everything before its current stage in its own workflow.</summary>
    public static HashSet<string> DoneFromCurrent(string? currentStage, string productionStatus, IReadOnlyList<string>? stages = null)
    {
        stages ??= AllKeys;
        if (productionStatus == "completed") return stages.ToHashSet();
        if (productionStatus == "none") return new HashSet<string>();
        int idx = currentStage == null ? stages.Count : IndexOf(stages, currentStage);
        if (idx < 0) idx = stages.Count;
        return stages.Take(idx).ToHashSet();
    }

    private static int IndexOf(IReadOnlyList<string> list, string key)
    {
        for (int i = 0; i < list.Count; i++) if (list[i] == key) return i;
        return -1;
    }

    /// <summary>Only real stage keys, in stage order. Permissions are fully customisable (no department restrictions).</summary>
    public static List<string> CleanPermissions(string department, IEnumerable<string> keys) =>
        keys.Where(k => Find(k) != null).Distinct().OrderBy(SeqOf).ToList();

    /// <summary>Can <paramref name="me"/> mark <paramref name="stage"/> as done now? <paramref name="reason"/> says why not.</summary>
    public static bool CanComplete(Profile me, string stage, ISet<string> done, string productionStatus, out string reason,
        IReadOnlyList<string>? stages = null)
    {
        reason = "";
        stages ??= AllKeys;
        int pos = IndexOf(stages, stage);
        if (pos < 0) { reason = "Not in this order's workflow"; return false; }
        if (productionStatus == "completed") { reason = "Order completed"; return false; }
        if (productionStatus == "none") { reason = "Order is not in production"; return false; }
        if (done.Contains(stage)) { reason = "Already done"; return false; }
        if (stage == OrderReceived) { reason = "Done by the Order Clerk's approval"; return false; }
        if (!me.HasStage(stage)) { reason = "Not your section"; return false; }
        var missing = stages.Take(pos).Where(k => !IsSkippable(k) && !done.Contains(k)).Select(ShortNameOf).ToList();
        if (missing.Count > 0) { reason = "Waiting for " + string.Join(", ", missing); return false; }
        return true;
    }

    /// <summary>Sections the user can mark as done right now on this order (usually one; Pressing can also be done while
    /// Fabric Preparation &amp; Cutting is still open).</summary>
    public static List<string> Actionable(Profile me, ISet<string> done, string productionStatus, IReadOnlyList<string>? stages = null)
    {
        stages ??= AllKeys;
        return stages.Where(k => CanComplete(me, k, done, productionStatus, out _, stages)).ToList();
    }

    /// <summary>Stages that are marked done by completing <paramref name="stage"/>: skipped stages before it, and the final
    /// approval when the workflow completes with this stage.</summary>
    public static List<string> Completes(string stage, ISet<string> done, IReadOnlyList<string>? stages = null, string? workflowKey = null)
    {
        stages ??= AllKeys;
        int pos = IndexOf(stages, stage);
        var list = new List<string> { stage };
        if (pos > 0) list.AddRange(stages.Take(pos).Where(k => !done.Contains(k) && IsSkippable(k)));
        var wf = FindWorkflow(workflowKey);
        if (wf?.CompleteWithStage == stage && stages.Contains(FinalApproval) && !done.Contains(FinalApproval)
            && stages.Where(k => k != FinalApproval).All(k => done.Contains(k) || list.Contains(k)))
            list.Add(FinalApproval);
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

    /// <summary>0..1 - share of the order's stages done.</summary>
    public static double Progress(string? currentStage, string productionStatus, IReadOnlyList<string>? stages = null)
    {
        stages ??= AllKeys;
        if (productionStatus == "completed") return 1.0;
        if (productionStatus == "none" || stages.Count == 0) return 0;
        return DoneFromCurrent(currentStage, productionStatus, stages).Count / (double)stages.Count;
    }

    /// <summary>Default permissions for a department (Admin can change everything afterwards).</summary>
    /// <summary>v0.6: the Owners department.</summary>
    public const string OwnerDept = "owner";

    public static Profile Preset(string department, string name)
    {
        var p = new Profile { DisplayName = name, Department = department, CanViewProgress = true, Active = true };
        switch (department)
        {
            case "admin":
                p.IsAdmin = true; p.CanViewSheets = true; p.SheetRole = "clerk"; p.CanSwitchLayout = true;
                p.CanViewApproved = p.CanViewDeclined = p.CanViewHistory = true; break;
            case "order_clerk":
                p.CanViewSheets = true; p.SheetRole = "clerk"; p.CanViewApproved = p.CanViewDeclined = p.CanViewHistory = true; break;
            case "marketing": p.CanViewSheets = true; p.SheetRole = "marketing"; break;
            case "design": p.StagePermissions = new() { Design }; break;
            case "printing": p.StagePermissions = new() { Printing }; break;
            case "pressing": p.StagePermissions = new() { Pressing }; break;
            case ProductionManagerDept: p.StagePermissions = ProductionManagerStages.ToList(); break;
            case "finance": p.CanFinanceCheck = true; p.CanViewProgress = false; break;
            case OwnerDept:     // v0.6 Owners: everything except the Admin / developer parts
                p.CanViewSheets = true; p.SheetRole = "clerk"; p.CanSwitchLayout = true; p.CanFinanceCheck = true;
                p.CanViewApproved = p.CanViewDeclined = p.CanViewHistory = true; break;
        }
        return p;
    }

    // ------------------------------------------------------------------ v0.3: stages from the printing method
    /// <summary>What the printing method means for production.</summary>
    public enum PrintKind { Unknown, Sublimation, Dtf, Other }

    /// <summary>Sublimation wins when an order has several methods (it needs paper printing and pressing); no method = unknown.</summary>
    public static PrintKind KindOf(IEnumerable<string>? printMethods)
    {
        var list = (printMethods ?? Enumerable.Empty<string>()).Select(m => (m ?? "").Trim()).Where(m => m.Length > 0).ToList();
        if (list.Count == 0) return PrintKind.Unknown;
        if (list.Any(m => m.Contains("sublimation", StringComparison.OrdinalIgnoreCase) || m.Contains("sublimat", StringComparison.OrdinalIgnoreCase)))
            return PrintKind.Sublimation;
        if (list.Any(m => System.Text.RegularExpressions.Regex.IsMatch(m, @"(?<![a-z])dtf(?![a-z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
            return PrintKind.Dtf;
        return PrintKind.Other;
    }

    /// <summary>
    /// The production stages of an order: the workflow of its type, then by printing method
    ///   Sublimation → all of them (Design, Paper Printing, Fabric &amp; Cutting, Sublimation Pressing, …)
    ///   DTF         → without Paper Printing and Sublimation Pressing (Design stays)
    ///   other       → without Design, Paper Printing and Sublimation Pressing (embroidery, screen print …)
    ///   none chosen → the workflow as it is (nothing is guessed)
    /// Order Received is always first and the Final Approval always last.
    /// </summary>
    public static List<string> StagesFor(WorkflowDef? workflow, IEnumerable<string>? printMethods)
    {
        var stages = (workflow?.Stages ?? AllKeys).ToList();
        var drop = KindOf(printMethods) switch
        {
            PrintKind.Dtf => new[] { Printing, Pressing },
            PrintKind.Other => new[] { Design, Printing, Pressing },
            _ => Array.Empty<string>()
        };
        stages = stages.Where(s => !drop.Contains(s)).ToList();
        stages = WithEmbroidery(stages, printMethods);
        if (!stages.Contains(OrderReceived)) stages.Insert(0, OrderReceived);
        if (stages[0] != OrderReceived) { stages.Remove(OrderReceived); stages.Insert(0, OrderReceived); }
        if (!stages.Contains(FinalApproval)) stages.Add(FinalApproval);
        if (stages[^1] != FinalApproval) { stages.Remove(FinalApproval); stages.Add(FinalApproval); }
        return stages;
    }

    /// <summary>v0.6.3: embroidery is done outside - an order with an embroidery method gets "In Embroidery" right before
    /// Sewing &amp; Bundling (after Fabric &amp; Cutting). Same rule as the database (_with_embroidery).</summary>
    public static List<string> WithEmbroidery(IEnumerable<string> stages, IEnumerable<string>? printMethods)
    {
        var list = stages.ToList();
        bool emb = printMethods?.Any(m => m.Contains("embroid", StringComparison.OrdinalIgnoreCase)) == true;
        int sew = list.IndexOf(Sewing);
        if (emb && sew >= 0 && !list.Contains(InEmbroidery)) list.Insert(sew, InEmbroidery);
        return list;
    }

    /// <summary>What the printing method means for the production sections.</summary>
    public static string KindText(PrintKind k) => k switch
    {
        PrintKind.Sublimation => "Sublimation: all sections",
        PrintKind.Dtf => "DTF: no Paper Printing or Sublimation Pressing",
        PrintKind.Other => "Not sublimation: no Design, Paper Printing or Sublimation Pressing",
        _ => "No printing method chosen: all sections of the workflow"
    };
}
