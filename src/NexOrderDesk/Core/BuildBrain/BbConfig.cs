using System.Text.Json;
using System.Text.Json.Serialization;
namespace NexOrderDesk.Core.BuildBrain;

/// <summary>
/// Build Brain settings: the factory as the Admin describes it. Every number here is editable in Build Brain → Settings.
/// The starting values are the departments the factory told us about (2 designers, 2 printers with 2 operators, 3 pressing,
/// 8 sewing) and production standards marked <c>initial</c>: they are starting points to be confirmed with real
/// factory timings (Settings shows which standards are still initial and what the finished orders say).
/// </summary>
public sealed class BbConfig
{
    [JsonPropertyName("workday")] public BbWorkday Workday { get; set; } = new();
    [JsonPropertyName("holidays")] public List<BbHoliday> Holidays { get; set; } = new();
    [JsonPropertyName("departments")] public List<BbDepartment> Departments { get; set; } = new();
    /// <summary>Unavailable people or machines (leave, maintenance, breakdowns) for some days.</summary>
    [JsonPropertyName("downtime")] public List<BbDowntime> Downtime { get; set; } = new();
    /// <summary>category → department → standard.</summary>
    [JsonPropertyName("standards")] public Dictionary<string, Dictionary<string, BbStandard>> Standards { get; set; } = new();
    /// <summary>Sublimation paper per piece (sq ft) by category - printing time = paper ÷ machine speed.</summary>
    [JsonPropertyName("paperSqFt")] public Dictionary<string, double> PaperSqFt { get; set; } = new();
    [JsonPropertyName("thresholds")] public BbThresholds Thresholds { get; set; } = new();
    [JsonPropertyName("design")] public BbDesignRules Design { get; set; } = new();
    [JsonPropertyName("rush")] public BbRushRules Rush { get; set; } = new();
    [JsonPropertyName("embroidery")] public BbEmbroidery Embroidery { get; set; } = new();
    /// <summary>v0.6.14 pressing is planned in garment-equivalent units per day for the whole department (not per operator).</summary>
    [JsonPropertyName("pressing")] public BbPressing Pressing { get; set; } = new();
    /// <summary>Extra minutes per jacket / bottom feature (pocket, zip, hood, cuff, rib, piping...) as a share: 0.08 = +8 % each.</summary>
    [JsonPropertyName("featureFactor")] public double FeatureFactor { get; set; } = 0.08;
    /// <summary>Working days the finished order should be ready before the delivery date.</summary>
    [JsonPropertyName("deliveryBufferDays")] public int DeliveryBufferDays { get; set; } = 1;
    /// <summary>Count each department's overtime minutes in its capacity.</summary>
    [JsonPropertyName("useOvertime")] public bool UseOvertime { get; set; }

    public BbDepartment? Dept(string key) => Departments.FirstOrDefault(d => d.Key == key);

    public BbStandard Std(string category, string dept)
    {
        if (Standards.TryGetValue(category, out var c) && c.TryGetValue(dept, out var s)) return s;
        if (Standards.TryGetValue("tshirt_ss", out var t) && t.TryGetValue(dept, out var ts)) return ts;
        return new BbStandard();
    }

    public string ToJson() => JsonSerializer.Serialize(this, Opts);
    public static BbConfig FromJson(JsonElement? e)
    {
        var d = Defaults();
        if (e is not { ValueKind: JsonValueKind.Object } j || !j.EnumerateObject().Any()) return d;
        try
        {
            var c = j.Deserialize<BbConfig>(Opts) ?? d;
            // departments / standards that are new in this version get their starting values
            foreach (var dd in d.Departments.Where(x => c.Dept(x.Key) == null)) c.Departments.Add(dd);
            foreach (var (cat, map) in d.Standards)
            {
                if (!c.Standards.TryGetValue(cat, out var cm)) { c.Standards[cat] = map; continue; }
                foreach (var (dep, s) in map) cm.TryAdd(dep, s);
            }
            foreach (var (cat, v) in d.PaperSqFt) c.PaperSqFt.TryAdd(cat, v);
            c.Pressing ??= new();
            foreach (var (cat, v) in d.Pressing.Factors) c.Pressing.Factors.TryAdd(cat, v);
            return c;
        }
        catch (JsonException) { return d; }
    }
    public BbConfig Clone() => JsonSerializer.Deserialize<BbConfig>(ToJson(), Opts)!;
    internal static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The departments Build Brain plans (key, name, the production stage that is their work).</summary>
    public static readonly (string Key, string Name, string Stage)[] DeptOrder =
    {
        ("design", "Design", "design"), ("printing", "Sublimation printing", "printing"), ("pressing", "Pressing", "sublimation_pressing"),
        ("cutting", "Fabric preparation & cutting", "fabric_cutting"), ("sewing", "Sewing", "sewing_bundling"),
        ("embroidery", "Embroidery", "in_embroidery"), ("qc", "QC & packing", "qc_packing"),
    };
    public static string? DeptOfStage(string stage) => DeptOrder.FirstOrDefault(d => d.Stage == stage).Key;
    public static string DeptName(string key) => DeptOrder.FirstOrDefault(d => d.Key == key).Name ?? key;

    public static readonly (string Key, string Name)[] Categories =
    {
        ("tshirt_ss", "Short sleeve T-shirt"), ("tshirt_ls", "Long sleeve T-shirt"), ("jacket", "Jacket"), ("bottoms", "Bottoms & shorts"),
        ("flag", "Flag (per sq ft)"), ("dtf", "DTF / other"), ("sample", "Sample (extra set-up)"),
    };
    public static string CategoryName(string key) => Categories.FirstOrDefault(c => c.Key == key).Name ?? key;

    /// <summary>The starting configuration (factory facts given by Promotees + initial standards to be confirmed).</summary>
    public static BbConfig Defaults()
    {
        var c = new BbConfig
        {
            Departments = new()
            {
                new() { Key = "design", Name = "Design", Workers = 2, Efficiency = 0.75, MaxPerOrder = 1, Note = "2 designers" },
                new() { Key = "printing", Name = "Sublimation printing", Workers = 2, Machines = 2, MachineWidthFt = 6, SqFtPerHour = 150, Efficiency = 0.85,
                        Note = "2 printers about 6 ft wide, 2 operators - machine speed to be confirmed" },
                new() { Key = "pressing", Name = "Pressing", Workers = 3, Efficiency = 0.8, Note = "3 operators" },
                new() { Key = "cutting", Name = "Fabric preparation & cutting", Workers = 2, Efficiency = 0.8, Note = "Production manager's team - confirm the number of people" },
                new() { Key = "sewing", Name = "Sewing", Workers = 8, Efficiency = 0.7, Note = "8 workers" },
                new() { Key = "embroidery", Name = "Embroidery", Workers = 0, Machines = 0, Efficiency = 0.8, Note = "Enter the machines, heads, speed and operators" },
                new() { Key = "qc", Name = "QC & packing", Workers = 2, Efficiency = 0.85, Note = "Confirm the number of people" },
            },
            PaperSqFt = new() { ["tshirt_ss"] = 6, ["tshirt_ls"] = 8, ["jacket"] = 12, ["bottoms"] = 5, ["dtf"] = 0, ["sample"] = 6 },
        };
        BbStandard S(double setup, double unit) => new() { Setup = setup, PerUnit = unit, Source = "initial" };
        c.Standards = new()
        {
            ["tshirt_ss"] = new() { ["design"] = S(60, 0.5), ["printing"] = S(15, 0), ["pressing"] = S(15, 2.0), ["cutting"] = S(20, 1.5), ["sewing"] = S(20, 9), ["qc"] = S(10, 1.0) },
            ["tshirt_ls"] = new() { ["design"] = S(70, 0.5), ["printing"] = S(15, 0), ["pressing"] = S(15, 2.6), ["cutting"] = S(20, 2.0), ["sewing"] = S(20, 12), ["qc"] = S(10, 1.2) },
            ["jacket"] = new() { ["design"] = S(120, 1.0), ["printing"] = S(20, 0), ["pressing"] = S(20, 4.0), ["cutting"] = S(30, 4.0), ["sewing"] = S(30, 30), ["qc"] = S(15, 2.5) },
            ["bottoms"] = new() { ["design"] = S(45, 0.3), ["printing"] = S(15, 0), ["pressing"] = S(15, 1.6), ["cutting"] = S(20, 1.5), ["sewing"] = S(20, 10), ["qc"] = S(10, 1.0) },
            // flags: per sq ft (printing from the machine speed)
            ["flag"] = new() { ["design"] = S(45, 0), ["printing"] = S(15, 0), ["pressing"] = S(15, 0.25), ["cutting"] = S(10, 0.1), ["sewing"] = S(10, 0.3), ["qc"] = S(10, 0.1) },
            ["dtf"] = new() { ["design"] = S(45, 0.3), ["cutting"] = S(15, 1.0), ["sewing"] = S(20, 9), ["qc"] = S(10, 1.0) },
            // samples: extra set-up whatever the quantity (added on top of the garment's own standard)
            ["sample"] = new() { ["design"] = S(90, 0), ["printing"] = S(20, 0), ["pressing"] = S(20, 0), ["cutting"] = S(20, 0), ["sewing"] = S(30, 0), ["qc"] = S(15, 0) },
        };
        return c;
    }
}

/// <summary>
/// v0.6.14 sublimation pressing capacity: the whole department presses about 300-500 garment-equivalent units in a
/// working day (8 AM - 5 PM, breaks already included) - it is NOT multiplied by the three operators. Each garment counts
/// as its complexity factor (a standard short sleeve T-shirt = 1 unit; long sleeves, jackets, bottoms count more because
/// they need more transfers); flags count by their area. A shorter day or a holiday gets its share of the day.
/// </summary>
public sealed class BbPressing
{
    [JsonPropertyName("conservativeUnits")] public double ConservativeUnits { get; set; } = 300;
    /// <summary>The daily units the plan uses (between the conservative and the upper value).</summary>
    [JsonPropertyName("planUnits")] public double PlanUnits { get; set; } = 400;
    [JsonPropertyName("upperUnits")] public double UpperUnits { get; set; } = 500;
    /// <summary>Units per garment by category (pressing operations / transfers it needs).</summary>
    [JsonPropertyName("factors")] public Dictionary<string, double> Factors { get; set; } = new()
    {
        ["tshirt_ss"] = 1.0, ["tshirt_ls"] = 1.3, ["jacket"] = 2.5, ["bottoms"] = 1.5, ["dtf"] = 0.5,
    };
    /// <summary>Flags: units per square foot of printed area.</summary>
    [JsonPropertyName("unitsPerSqFt")] public double UnitsPerSqFt { get; set; } = 0.5;
    /// <summary>Set-up units once per order (heat-press setting, lay-out) and extra for a sample.</summary>
    [JsonPropertyName("setupUnits")] public double SetupUnits { get; set; } = 5;
    [JsonPropertyName("sampleSetupUnits")] public double SampleSetupUnits { get; set; } = 5;

    /// <summary>The planning units kept between the conservative and the upper capacity.</summary>
    public double Effective => Math.Clamp(PlanUnits, Math.Min(ConservativeUnits, UpperUnits), Math.Max(ConservativeUnits, UpperUnits));
    public double Factor(string cat) => Factors.TryGetValue(cat, out var f) ? f : 1.0;
}

public sealed class BbWorkday
{
    [JsonPropertyName("start")] public string Start { get; set; } = "08:00";
    [JsonPropertyName("end")] public string End { get; set; } = "17:00";
    [JsonPropertyName("breakMinutes")] public int BreakMinutes { get; set; } = 60;
    /// <summary>Working days (0 = Sunday … 6 = Saturday).</summary>
    [JsonPropertyName("days")] public List<int> Days { get; set; } = new() { 1, 2, 3, 4, 5, 6 };
    /// <summary>Saturday is a short day (minutes; 0 = a full day).</summary>
    [JsonPropertyName("saturdayMinutes")] public int SaturdayMinutes { get; set; } = 300;

    public int Minutes(DayOfWeek d)
    {
        if (!Days.Contains((int)d)) return 0;
        if (d == DayOfWeek.Saturday && SaturdayMinutes > 0) return SaturdayMinutes;
        return Math.Max(0, (int)(Parse(End) - Parse(Start)).TotalMinutes - BreakMinutes);
    }
    private static TimeSpan Parse(string s) => TimeSpan.TryParse(s, out var t) ? t : TimeSpan.Zero;
}

public sealed class BbHoliday
{
    [JsonPropertyName("date")] public DateTime Date { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
}

public sealed class BbDepartment
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>People (operators for machine departments).</summary>
    [JsonPropertyName("workers")] public int Workers { get; set; }
    [JsonPropertyName("machines")] public int Machines { get; set; }
    [JsonPropertyName("machineWidthFt")] public double MachineWidthFt { get; set; }
    /// <summary>Printing: printed paper per machine per hour (sq ft).</summary>
    [JsonPropertyName("sqFtPerHour")] public double SqFtPerHour { get; set; }
    /// <summary>Share of the working time that is real production (0.7 = 70 %).</summary>
    [JsonPropertyName("efficiency")] public double Efficiency { get; set; } = 0.8;
    /// <summary>Most people (or machines) that can work on one order at a time (0 = all).</summary>
    [JsonPropertyName("maxPerOrder")] public int MaxPerOrder { get; set; }
    [JsonPropertyName("overtimeMinutes")] public int OvertimeMinutes { get; set; }
    [JsonPropertyName("note")] public string Note { get; set; } = "";
    /// <summary>Names of the people (Design: the designers the daily schedule shares the work between).</summary>
    [JsonPropertyName("people")] public List<string> People { get; set; } = new();

    public bool IsMachineDept => Key is "printing" or "embroidery";
    /// <summary>Units that work at the same time: people, or machines limited by their operators.</summary>
    public int Units => IsMachineDept ? Math.Min(Machines, Workers) : Workers;
    public bool Configured => Units > 0 && Efficiency > 0 && (Key != "printing" || SqFtPerHour > 0);
}

public sealed class BbDowntime
{
    [JsonPropertyName("dept")] public string Dept { get; set; } = "";
    [JsonPropertyName("from")] public DateTime From { get; set; }
    [JsonPropertyName("to")] public DateTime To { get; set; }
    /// <summary>People or machines not available.</summary>
    [JsonPropertyName("units")] public int Units { get; set; } = 1;
    [JsonPropertyName("note")] public string Note { get; set; } = "";
}

public sealed class BbStandard
{
    /// <summary>Minutes once per order (preparation, set-up, layout).</summary>
    [JsonPropertyName("setup")] public double Setup { get; set; }
    /// <summary>Minutes per piece (flags: per sq ft).</summary>
    [JsonPropertyName("perUnit")] public double PerUnit { get; set; }
    /// <summary>initial (starting value, to be confirmed) · admin (set by the Admin) · history (accepted from finished orders).</summary>
    [JsonPropertyName("source")] public string Source { get; set; } = "initial";
}

public sealed class BbThresholds
{
    [JsonPropertyName("low")] public double Low { get; set; } = 60;
    [JsonPropertyName("moderate")] public double Moderate { get; set; } = 80;
    [JsonPropertyName("high")] public double High { get; set; } = 95;
    [JsonPropertyName("full")] public double Full { get; set; } = 100;

    /// <summary>none · low · moderate · high · full · over.</summary>
    public string Level(double pct) => pct <= 0.05 ? "none" : pct <= Low ? "low" : pct <= Moderate ? "moderate" : pct <= High ? "high" : pct <= Full ? "full" : "over";
}

public sealed class BbDesignRules
{
    /// <summary>Working days between "print ready" and printing for T-shirt orders of this many pieces or more.</summary>
    [JsonPropertyName("bigOrderPieces")] public int BigOrderPieces { get; set; } = 50;
    [JsonPropertyName("bigOrderBufferDays")] public int BigOrderBufferDays { get; set; } = 2;
    [JsonPropertyName("smallOrderBufferDays")] public int SmallOrderBufferDays { get; set; } = 1;
    [JsonPropertyName("jacketBufferDays")] public int JacketBufferDays { get; set; } = 3;
    /// <summary>One more day for a jacket with this many features or more.</summary>
    [JsonPropertyName("jacketComplexFeatures")] public int JacketComplexFeatures { get; set; } = 4;
    [JsonPropertyName("otherBufferDays")] public int OtherBufferDays { get; set; } = 1;
    /// <summary>Minutes per size with quantities (layout for each size).</summary>
    [JsonPropertyName("perSizeMinutes")] public double PerSizeMinutes { get; set; } = 6;
}

public sealed class BbRushRules
{
    /// <summary>Busy: the order's departments are this full (%) or its time buffer is this small (working days).</summary>
    [JsonPropertyName("busyUtilization")] public double BusyUtilization { get; set; } = 80;
    [JsonPropertyName("busySlackDays")] public int BusySlackDays { get; set; } = 2;
    /// <summary>Rush: the time buffer is this small or less (working days).</summary>
    [JsonPropertyName("rushSlackDays")] public int RushSlackDays { get; set; } = 0;
    /// <summary>An order waiting longer than this in one section (working days) is pointed out.</summary>
    [JsonPropertyName("maxWaitDays")] public int MaxWaitDays { get; set; } = 3;
}

public sealed class BbEmbroidery
{
    /// <summary>Heads per machine (pieces sewn at the same time).</summary>
    [JsonPropertyName("heads")] public int Heads { get; set; }
    [JsonPropertyName("stitchesPerMinute")] public double StitchesPerMinute { get; set; }
    /// <summary>Stitches per placement when the order does not say (the Admin sets it).</summary>
    [JsonPropertyName("defaultStitches")] public int DefaultStitches { get; set; }
    [JsonPropertyName("placements")] public int Placements { get; set; } = 1;
    [JsonPropertyName("colorChangeMinutes")] public double ColorChangeMinutes { get; set; } = 0.5;
    [JsonPropertyName("colors")] public int Colors { get; set; } = 1;
    [JsonPropertyName("hoopMinutes")] public double HoopMinutes { get; set; } = 1.5;
    [JsonPropertyName("setupMinutes")] public double SetupMinutes { get; set; } = 30;
    [JsonPropertyName("digitizingMinutes")] public double DigitizingMinutes { get; set; } = 60;
    [JsonPropertyName("finishingMinutes")] public double FinishingMinutes { get; set; } = 1;
    public bool Configured => Heads > 0 && StitchesPerMinute > 0 && DefaultStitches > 0;
}
