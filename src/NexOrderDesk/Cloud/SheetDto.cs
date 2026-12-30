using System.Text.Json;
using System.Text.Json.Serialization;
namespace NexOrderDesk.Cloud;

/// <summary>
/// Everything on one order sheet, as JSON (stored in orders.sheet). Pictures are not inside the JSON: each picture is
/// stored once in the "sheet-assets" bucket under its content hash and referenced here by that hash.
/// Version 1 = PromoSys Demo 0.1. Newer apps must keep reading older versions (add fields, never rename).
/// </summary>
public sealed class SheetDto
{
    public const int CurrentVersion = 1;
    [JsonPropertyName("v")] public int Version { get; set; } = CurrentVersion;

    // header
    [JsonPropertyName("orderNumber")] public string OrderNumber { get; set; } = "";
    [JsonPropertyName("deliveryDate")] public string? DeliveryDate { get; set; }
    [JsonPropertyName("orderName")] public string OrderName { get; set; } = "";
    [JsonPropertyName("customer")] public string Customer { get; set; } = "";
    [JsonPropertyName("customerNumber")] public string CustomerNumber { get; set; } = "";
    [JsonPropertyName("coordinator")] public string Coordinator { get; set; } = "";
    [JsonPropertyName("notes")] public string Notes { get; set; } = "";
    /// <summary>1.0.1 DTF workspace side: material (empty = none), quantity and a special note.</summary>
    [JsonPropertyName("dtfMaterial")] public string? DtfMaterial { get; set; }
    [JsonPropertyName("dtfQty")] public string? DtfQty { get; set; }
    [JsonPropertyName("specialNote")] public string? SpecialNote { get; set; }
    /// <summary>1.0.4 the Special note's formatting (bold / highlight / colours), see Core.RichNote; the plain text stays in specialNote.</summary>
    [JsonPropertyName("specialNoteFmt")] public string? SpecialNoteFmt { get; set; }
    [JsonPropertyName("typeId")] public string TypeId { get; set; } = "";
    [JsonPropertyName("typeName")] public string TypeName { get; set; } = "";
    [JsonPropertyName("layout")] public string Layout { get; set; } = "";
    [JsonPropertyName("accent")] public string? CustomAccent { get; set; }
    /// <summary>v0.7.3 the order type as the sender had it (its sheet title, colour and icon), so every PC shows the same type even
    /// when the type was added or renamed on one PC only.</summary>
    [JsonPropertyName("sheetTitle")] public string? SheetTitle { get; set; }
    [JsonPropertyName("typeAccent")] public string? TypeAccent { get; set; }
    [JsonPropertyName("typeIcon")] public string? TypeIcon { get; set; }

    // tops
    [JsonPropertyName("neck")] public string? NeckType { get; set; }
    [JsonPropertyName("collarColor")] public string? CollarColor { get; set; }
    [JsonPropertyName("sleeve")] public string? SleeveType { get; set; }
    [JsonPropertyName("sleeveLength")] public string? SleeveLength { get; set; }
    [JsonPropertyName("placketText")] public string? PlacketText { get; set; }
    [JsonPropertyName("buttonText")] public string? ButtonText { get; set; }
    [JsonPropertyName("placketType")] public string? PlacketType { get; set; }
    [JsonPropertyName("buttonCount")] public string? ButtonCount { get; set; }
    [JsonPropertyName("hasPiping")] public bool HasPiping { get; set; }
    [JsonPropertyName("pipingText")] public string? PipingText { get; set; }
    [JsonPropertyName("pipingType")] public string? PipingType { get; set; }
    [JsonPropertyName("pipingColor")] public string? PipingColor { get; set; }
    [JsonPropertyName("hasCollarPatch")] public bool HasCollarPatch { get; set; }
    [JsonPropertyName("collarPatchColor")] public string? CollarPatchColor { get; set; }
    [JsonPropertyName("hasPlacket")] public bool HasPlacket { get; set; }
    [JsonPropertyName("placketColor")] public string? PlacketColor { get; set; }
    [JsonPropertyName("collarSizeLabel")] public string? CollarSizeLabel { get; set; }

    // bottoms
    [JsonPropertyName("bottomType")] public string? BottomType { get; set; }
    [JsonPropertyName("waist")] public string? WaistType { get; set; }
    [JsonPropertyName("leg")] public string? LegOpening { get; set; }
    [JsonPropertyName("pockets")] public List<string> Pockets { get; set; } = new();
    [JsonPropertyName("extras")] public List<string> Extras { get; set; } = new();

    // jackets
    [JsonPropertyName("jacketType")] public string? JacketType { get; set; }
    [JsonPropertyName("jacketCollar")] public string? JacketCollar { get; set; }
    [JsonPropertyName("jacketSleeve")] public string? JacketSleeve { get; set; }
    [JsonPropertyName("jacketClosure")] public string? JacketClosure { get; set; }
    [JsonPropertyName("jacketPockets")] public List<string> JacketPockets { get; set; } = new();
    [JsonPropertyName("jacketExtras")] public List<string> JacketExtras { get; set; } = new();

    // material + colour, print methods
    [JsonPropertyName("materials")] public List<MaterialDto> Materials { get; set; } = new();
    [JsonPropertyName("printMethods")] public List<string> PrintMethods { get; set; } = new();

    // sizes
    [JsonPropertyName("sizes")] public Dictionary<string, List<SizeDto>> Sizes { get; set; } = new();
    [JsonPropertyName("includeExtra")] public bool IncludeExtraSizes { get; set; }
    /// <summary>v0.6.16 tops and jackets: the "Other sizes" column (typed sizes such as 3B to 18B, rows in Sizes["optional"]).</summary>
    [JsonPropertyName("includeOther")] public bool IncludeOtherSizes { get; set; }
    [JsonPropertyName("includeKids")] public bool IncludeKids { get; set; }
    /// <summary>v0.6.11 the KIDS (L/S) sizes (rows in Sizes["kidsLong"]).</summary>
    [JsonPropertyName("includeKidsLong")] public bool IncludeKidsLong { get; set; }
    [JsonPropertyName("includeBottomPs")] public bool IncludeBottomPs { get; set; }
    [JsonPropertyName("col1")] public string? AdultShortCategory { get; set; }
    [JsonPropertyName("col1Sleeve")] public string? AdultShortSleeve { get; set; }
    [JsonPropertyName("col2")] public string? AdultLongCategory { get; set; }
    [JsonPropertyName("col2Sleeve")] public string? AdultLongSleeve { get; set; }
    [JsonPropertyName("bottomCol")] public string? BottomCategory { get; set; }

    // flags
    [JsonPropertyName("flagUnit")] public string? FlagUnit { get; set; }
    [JsonPropertyName("flagSizes")] public List<FlagDto> FlagSizes { get; set; } = new();

    // free workspaces
    [JsonPropertyName("frontImages")] public List<CanvasItemDto> FrontImages { get; set; } = new();
    [JsonPropertyName("backImages")] public List<CanvasItemDto> BackImages { get; set; } = new();
    [JsonPropertyName("back")] public List<CanvasItemDto> Back { get; set; } = new();
    [JsonPropertyName("workspace")] public List<CanvasItemDto> Workspace { get; set; } = new();
    [JsonPropertyName("backPaper")] public string? BackPaper { get; set; }

    public JsonElement ToJson() => JsonSerializer.SerializeToElement(this, CloudClient.Json);
    public static SheetDto? FromJson(JsonElement? e)
    {
        if (e == null || e.Value.ValueKind != JsonValueKind.Object) return null;
        try { return e.Value.Deserialize<SheetDto>(CloudClient.Json); } catch (JsonException) { return null; }
    }

    /// <summary>Hashes of every picture used on the sheet.</summary>
    public IEnumerable<string> ImageHashes() =>
        FrontImages.Concat(BackImages).Concat(Back).Concat(Workspace).Where(i => i.Image != null).Select(i => i.Image!).Distinct();
}

public sealed class MaterialDto
{
    [JsonPropertyName("material")] public string Material { get; set; } = "";
    [JsonPropertyName("note")] public string Note { get; set; } = "";
    [JsonPropertyName("color")] public string ColorName { get; set; } = "";
    [JsonPropertyName("hex")] public string? PickedHex { get; set; }
}

public sealed class SizeDto
{
    [JsonPropertyName("l")] public string Label { get; set; } = "";
    [JsonPropertyName("q")] public int? Quantity { get; set; }
    [JsonPropertyName("a")] public bool Active { get; set; }
}

public sealed class FlagDto
{
    [JsonPropertyName("w")] public string Width { get; set; } = "";
    [JsonPropertyName("h")] public string Height { get; set; } = "";
    [JsonPropertyName("q")] public int? Quantity { get; set; }
    [JsonPropertyName("d")] public bool DoubleSided { get; set; }
}

/// <summary>A text box or picture on a free workspace (positions in sheet units).</summary>
public sealed class CanvasItemDto
{
    [JsonPropertyName("k")] public string Kind { get; set; } = "text";
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("y")] public double Y { get; set; }
    [JsonPropertyName("w")] public double W { get; set; }
    [JsonPropertyName("h")] public double H { get; set; }
    [JsonPropertyName("r")] public double Rotation { get; set; }
    [JsonPropertyName("t")] public string? Text { get; set; }
    [JsonPropertyName("fs")] public double FontSize { get; set; } = 13;
    [JsonPropertyName("b")] public bool Bold { get; set; }
    [JsonPropertyName("c")] public string? Color { get; set; }
    /// <summary>Content hash of the picture (file in "sheet-assets").</summary>
    [JsonPropertyName("img")] public string? Image { get; set; }
    /// <summary>Crop as x, y, width, height fractions.</summary>
    [JsonPropertyName("crop")] public double[]? Crop { get; set; }
}

/// <summary>The advance payment sheet (Marketing): free workspace + attached files. Stored in order_finance.advance.</summary>
public sealed class AdvanceDto
{
    [JsonPropertyName("items")] public List<CanvasItemDto> Items { get; set; } = new();
    [JsonPropertyName("files")] public List<AttachmentInfo> Files { get; set; } = new();
    public JsonElement ToJson() => JsonSerializer.SerializeToElement(this, CloudClient.Json);
    public static AdvanceDto FromJson(JsonElement? e)
    {
        if (e == null || e.Value.ValueKind != JsonValueKind.Object) return new AdvanceDto();
        try { return e.Value.Deserialize<AdvanceDto>(CloudClient.Json) ?? new AdvanceDto(); } catch (JsonException) { return new AdvanceDto(); }
    }
}
