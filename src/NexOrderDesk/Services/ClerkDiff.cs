using System.Reflection;
using System.Text.Json.Serialization;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.7.3 what the Order Clerk changed on a Marketing order before approving it: the sheet as Marketing sent it is compared
/// with the sheet the Order Clerk approves, field by field (header, specifications, materials, sizes, flags, notes and pictures).
/// The order number is not a change (the Order Clerk always adds it).
/// </summary>
public static class ClerkDiff
{
    public const int Max = 60;
    private static readonly HashSet<string> Skip = new(StringComparer.Ordinal) { "v", "orderNumber", "typeId", "accent", "backPaper", "sheetTitle", "typeIcon" };
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["deliveryDate"] = "Delivery date", ["orderName"] = "Order name", ["customer"] = "Customer", ["customerNumber"] = "Customer No.",
        ["coordinator"] = "Coordinator", ["notes"] = "Notes", ["typeName"] = "Order type", ["layout"] = "Layout", ["neck"] = "Neck type",
        ["collarColor"] = "Collar colour", ["sleeve"] = "Sleeve type", ["sleeveLength"] = "Sleeve length", ["printMethods"] = "Printing methods",
        ["col1"] = "Adults (S/S) column", ["col2"] = "Adults (L/S) column", ["bottomCol"] = "Bottoms column", ["flagUnit"] = "Flag size unit",
        ["includeKids"] = "Kids sizes", ["includeKidsLong"] = "Kids (L/S) sizes", ["includeExtra"] = "Extra sizes", ["includeOther"] = "Other sizes",
        ["frontImages"] = "Front pictures and text", ["backImages"] = "Back pictures and text", ["back"] = "Back side", ["workspace"] = "Workspace",
    };

    public static List<ClerkChange> Compute(SheetDto before, SheetDto after)
    {
        var list = new List<ClerkChange>();
        void Add(string field, string b, string a)
        {
            b = b.Trim(); a = a.Trim();
            if (b == a || list.Count >= Max) return;
            list.Add(new ClerkChange { Field = field, Before = b.Length > 0 ? Cut(b) : "(empty)", After = a.Length > 0 ? Cut(a) : "(empty)" });
        }
        foreach (var p in typeof(SheetDto).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var key = p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name;
            if (Skip.Contains(key)) continue;
            var t = p.PropertyType;
            if (t == typeof(string) || t == typeof(bool) || t == typeof(int?) || t == typeof(int))
                Add(Name(key), Text(p.GetValue(before)), Text(p.GetValue(after)));
            else if (t == typeof(List<string>))
                Add(Name(key), string.Join(", ", (List<string>?)p.GetValue(before) ?? new()), string.Join(", ", (List<string>?)p.GetValue(after) ?? new()));
        }
        // materials and colours
        int mats = Math.Max(before.Materials.Count, after.Materials.Count);
        for (int i = 0; i < mats; i++)
            Add(mats == 1 ? "Material and colour" : $"Material {i + 1}", Material(before.Materials.ElementAtOrDefault(i)), Material(after.Materials.ElementAtOrDefault(i)));
        // sizes: one line per size whose quantity changed
        var b1 = Sizes(before); var a1 = Sizes(after);
        foreach (var k in b1.Keys.Union(a1.Keys).OrderBy(k => k, StringComparer.Ordinal))
            Add("Size " + k, b1.TryGetValue(k, out var x) ? x : "", a1.TryGetValue(k, out var y) ? y : "");
        // flags
        Add("Flag sizes", string.Join("; ", before.FlagSizes.Select(Flag)), string.Join("; ", after.FlagSizes.Select(Flag)));
        // free workspaces: the texts and the number of pictures
        foreach (var (key, b, a) in new[] { ("frontImages", before.FrontImages, after.FrontImages), ("backImages", before.BackImages, after.BackImages),
                                            ("back", before.Back, after.Back), ("workspace", before.Workspace, after.Workspace) })
        {
            string cb = Canvas(b), ca = Canvas(a);
            if (cb != ca) Add(Name(key), cb, ca);
            else if (Pictures(b) != Pictures(a)) Add(Name(key), "the earlier pictures", "other pictures (replaced)");
        }
        return list;
    }

    private static string Cut(string s) => s.Length > 140 ? s[..137] + "…" : s;
    private static string Text(object? v) => v switch { null => "", bool b => b ? "Yes" : "No", _ => v.ToString() ?? "" };
    private static string Material(MaterialDto? m) => m == null ? "" : string.Join(", ", new[] { m.Material, m.Note, m.ColorName }.Where(x => !string.IsNullOrWhiteSpace(x)));
    private static string Flag(FlagDto f) => $"{f.Width} × {f.Height}{(f.Quantity is { } q ? $" - {q}" : "")}{(f.DoubleSided ? " (double sided)" : "")}";

    private static Dictionary<string, string> Sizes(SheetDto d)
    {
        var r = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (group, rows) in d.Sizes)
            foreach (var s in rows.Where(s => s.Active && s.Quantity is > 0))
                r[$"{Group(group)} {s.Label}".Trim()] = s.Quantity!.Value.ToString();
        return r;
    }

    private static string Group(string g) => g switch
    {
        "adultShort" => "Adults S/S", "adultLong" => "Adults L/S", "kids" => "Kids", "kidsLong" => "Kids L/S", "bottom" => "Bottoms",
        "optional" => "Other", _ => g,
    };

    private static string Canvas(List<CanvasItemDto> items)
    {
        var texts = items.Where(i => i.Image == null && !string.IsNullOrWhiteSpace(i.Text)).Select(i => i.Text!.Trim());
        int pics = items.Count(i => i.Image != null);
        var parts = texts.ToList();
        if (pics > 0) parts.Add(pics == 1 ? "1 picture" : $"{pics} pictures");
        return string.Join(" · ", parts);
    }

    private static string Pictures(List<CanvasItemDto> items) => string.Join(",", items.Where(i => i.Image != null).Select(i => i.Image));

    private static string Name(string key)
    {
        if (Names.TryGetValue(key, out var n)) return n;
        var s = System.Text.RegularExpressions.Regex.Replace(key, "([a-z])([A-Z])", "$1 $2");
        return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant() : key;
    }
}
