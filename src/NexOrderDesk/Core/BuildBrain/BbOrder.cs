using System.Text.Json;
using System.Text.Json.Serialization;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Core.BuildBrain;

/// <summary>An order as Build Brain reads it (bb_orders): the order record, the workload parts of its sheet and the times its stages were done.</summary>
public sealed class BbOrder
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("order_number")] public string OrderNumber { get; set; } = "";
    [JsonPropertyName("order_name")] public string OrderName { get; set; } = "";
    [JsonPropertyName("customer")] public string Customer { get; set; } = "";
    [JsonPropertyName("delivery_date")] public DateTime? DeliveryDate { get; set; }
    [JsonPropertyName("layout")] public string Layout { get; set; } = "";
    [JsonPropertyName("order_type_name")] public string OrderTypeName { get; set; } = "";
    [JsonPropertyName("production_status")] public string ProductionStatus { get; set; } = "";
    [JsonPropertyName("current_stage")] public string? CurrentStage { get; set; }
    [JsonPropertyName("workflow_stages")] public List<string>? WorkflowStages { get; set; }
    [JsonPropertyName("print_methods")] public string PrintMethods { get; set; } = "";
    [JsonPropertyName("finance_hold")] public bool FinanceHold { get; set; }
    [JsonPropertyName("approved_at")] public DateTimeOffset? ApprovedAt { get; set; }
    [JsonPropertyName("completed_at")] public DateTimeOffset? CompletedAt { get; set; }
    [JsonPropertyName("preview")] public string Preview { get; set; } = "";
    [JsonPropertyName("designer")] public string Designer { get; set; } = "";
    [JsonPropertyName("terms")] public string Terms { get; set; } = "";
    [JsonPropertyName("sheet")] public JsonElement? Sheet { get; set; }
    [JsonPropertyName("stage_done")] public Dictionary<string, DateTimeOffset>? StageDone { get; set; }
    [JsonPropertyName("updated_at")] public DateTimeOffset? UpdatedAt { get; set; }

    public bool IsCompleted => ProductionStatus == "completed";
    public bool IsSample => Terms == "sample";
    public IReadOnlyList<string> Stages => WorkflowStages is { Count: > 0 } w ? w : Workflow.AllKeys;
    public string NumberText => OrderNumber.Length > 0 ? "#" + OrderNumber : "(no number)";
    public string Title => OrderName.Length > 0 ? OrderName : OrderTypeName;

    /// <summary>Stages already done: the stage events, plus everything before the current stage (skipped / automatic stages).</summary>
    public HashSet<string> DoneStages()
    {
        var done = Workflow.DoneFromCurrent(CurrentStage, ProductionStatus, Stages);
        if (StageDone != null) foreach (var k in StageDone.Keys) done.Add(k);
        return done;
    }

    // ------------------------------------------------------------------ what is made (from the sheet)
    private BbWork? _work;
    public BbWork Work => _work ??= BbWork.From(this);
    internal void ResetWork() => _work = null;
}

/// <summary>The parts of an order that decide its workload: pieces per category, flag area, features.</summary>
public sealed class BbWork
{
    /// <summary>category → pieces (T-shirt short / long sleeve split, jackets, bottoms, DTF).</summary>
    public Dictionary<string, int> Pieces { get; } = new();
    public int TotalPieces => Pieces.Values.Sum() + Flags;
    /// <summary>Sizes with a quantity (layout work for each).</summary>
    public int SizeCount { get; set; }
    public int Flags { get; set; }
    /// <summary>Printed flag area (sq ft, both sides counted for double sided).</summary>
    public double FlagSqFt { get; set; }
    /// <summary>Jacket / bottom features: pockets, zip, hood, cuffs, ribs, piping, drawstrings, elastic...</summary>
    public int Features { get; set; }
    public bool HasEmbroidery { get; set; }
    public bool HasQuantities => TotalPieces > 0;
    public string MainCategory => Flags > 0 ? "flag" : Pieces.Count == 0 ? "tshirt_ss" : Pieces.OrderByDescending(p => p.Value).First().Key;

    /// <summary>v0.6.14 the garment in one or two words (T-Shirt, Jacket, Flags…).</summary>
    public string GarmentText => MainCategory switch
    {
        "tshirt_ss" or "tshirt_ls" => "T-Shirt", "jacket" => "Jacket", "bottoms" => "Bottoms", "flag" => "Flags", "dtf" => "DTF", _ => "Order",
    };
    public string PiecesText => TotalPieces > 0 ? $"{TotalPieces} pcs" : "no quantities yet";

    public string Summary
    {
        get
        {
            var parts = Pieces.Where(p => p.Value > 0).Select(p => $"{p.Value} {BbConfig.CategoryName(p.Key).ToLowerInvariant()}").ToList();
            if (Flags > 0) parts.Add($"{Flags} flag(s), {FlagSqFt:0.#} sq ft");
            return parts.Count == 0 ? "No quantities on the sheet" : string.Join(" + ", parts);
        }
    }

    public static BbWork From(BbOrder o)
    {
        var w = new BbWork();
        var s = o.Sheet is { ValueKind: JsonValueKind.Object } j ? j : default;
        var layout = o.Layout;
        w.HasEmbroidery = o.Stages.Contains(Workflow.InEmbroidery) || o.PrintMethods.Contains("embroider", StringComparison.OrdinalIgnoreCase);
        if (s.ValueKind != JsonValueKind.Object) return w;

        if (layout == "Flags")
        {
            bool inches = Str(s, "flagUnit").StartsWith("in", StringComparison.OrdinalIgnoreCase);
            if (s.TryGetProperty("flagSizes", out var fl) && fl.ValueKind == JsonValueKind.Array)
                foreach (var f in fl.EnumerateArray())
                {
                    int q = Int(f, "q");
                    if (q <= 0) continue;
                    double wd = Num(f, "w"), ht = Num(f, "h");
                    double area = wd * ht / (inches ? 144.0 : 1.0);
                    bool both = f.TryGetProperty("d", out var d) && d.ValueKind == JsonValueKind.True;
                    w.Flags += q;
                    w.FlagSqFt += area * q * (both ? 2 : 1);
                }
            return w;
        }

        var groups = new Dictionary<string, int>();
        if (s.TryGetProperty("sizes", out var sizes) && sizes.ValueKind == JsonValueKind.Object)
            foreach (var g in sizes.EnumerateObject())
            {
                if (g.Value.ValueKind != JsonValueKind.Array) continue;
                int sum = 0;
                foreach (var e in g.Value.EnumerateArray()) { int q = Int(e, "q"); if (q > 0) { sum += q; w.SizeCount++; } }
                groups[g.Name] = sum;
            }
        int G(string k) => groups.TryGetValue(k, out var v) ? v : 0;

        switch (layout)
        {
            case "Jacket":
                w.Pieces["jacket"] = groups.Values.Sum();
                w.Features = Count(s, "jacketPockets") + Count(s, "jacketExtras")
                             + (Has(s, "jacketClosure", "zip") ? 1 : 0) + (Has(s, "jacketType", "hood") || Has(s, "jacketCollar", "hood") ? 1 : 0)
                             + (Has(s, "jacketSleeve", "cuff") || Has(s, "jacketSleeve", "rib") ? 1 : 0);
                break;
            case "Bottoms":
                w.Pieces["bottoms"] = groups.Values.Sum();
                w.Features = Count(s, "pockets") + Count(s, "extras") + (Has(s, "waist", "draw") ? 1 : 0) + (Has(s, "waist", "elastic") ? 1 : 0);
                break;
            case "Dtf":
                w.Pieces["dtf"] = groups.Values.Sum();
                break;
            default:   // Tops: short / long sleeve separately (bottoms on a tops sheet count as bottoms)
                int lng = G("adultLong") + G("kidsLong");
                int bottoms = G("bottom");
                int shrt = groups.Values.Sum() - lng - bottoms;
                if (Has(s, "sleeveLength", "long") && G("adultShort") > 0 && lng == 0) { lng = shrt; shrt = 0; }
                if (shrt > 0) w.Pieces["tshirt_ss"] = shrt;
                if (lng > 0) w.Pieces["tshirt_ls"] = lng;
                if (bottoms > 0) w.Pieces["bottoms"] = bottoms;
                w.Features = (s.TryGetProperty("hasPiping", out var p) && p.ValueKind == JsonValueKind.True ? 1 : 0)
                             + (s.TryGetProperty("hasPlacket", out var pl) && pl.ValueKind == JsonValueKind.True ? 1 : 0);
                break;
        }
        return w;
    }

    private static string Str(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static bool Has(JsonElement e, string k, string word) => Str(e, k).Contains(word, StringComparison.OrdinalIgnoreCase);
    private static int Count(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array ? v.GetArrayLength() : 0;
    private static int Int(JsonElement e, string k)
    {
        if (!e.TryGetProperty(k, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return Math.Max(0, i);
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var j)) return Math.Max(0, j);
        return 0;
    }
    private static double Num(JsonElement e, string k)
    {
        if (!e.TryGetProperty(k, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        var t = v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim().Replace(",", ".") : "";
        // "5ft", "3'", "36in" → the number
        var digits = new string(t.TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
        return double.TryParse(digits, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;
    }
}
