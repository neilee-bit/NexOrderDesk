using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace NexOrderDesk.Cloud;

/// <summary>Quotation line (v0.6: a title, specification bullets, and one unit price or several price lines, e.g. per size range).</summary>
public sealed class QuoteItemDto
{
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("specs")] public List<string> Specs { get; set; } = new();
    [JsonPropertyName("prices")] public List<QuotePriceDto> Prices { get; set; } = new();
    [JsonPropertyName("qty")] public decimal Qty { get; set; }
    [JsonPropertyName("unit_price")] public decimal UnitPrice { get; set; }
    [JsonIgnore] public bool HasPriceLines => Prices.Count > 0;
}

/// <summary>v0.6: one price line of a quotation item ("KS to 2XS" → 1000).</summary>
public sealed class QuotePriceDto
{
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("price")] public decimal Price { get; set; }
}

/// <summary>One message of the quotation assistant chat (kept with the quotation, last 40).</summary>
public sealed class ChatMsg
{
    [JsonPropertyName("role")] public string Role { get; set; } = "user";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    [JsonPropertyName("at")] public DateTimeOffset At { get; set; } = DateTimeOffset.Now;
}

/// <summary>v0.5 quotation (table quotations).</summary>
public sealed class QuotationRow
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("quote_no")] public string QuoteNo { get; set; } = "";
    [JsonPropertyName("letterhead")] public string Letterhead { get; set; } = "pro";
    [JsonPropertyName("quote_date")] public string? QuoteDateText { get; set; }
    [JsonPropertyName("valid_days")] public int ValidDays { get; set; } = 14;
    [JsonPropertyName("customer")] public string Customer { get; set; } = "";
    [JsonPropertyName("customer_phone")] public string CustomerPhone { get; set; } = "";
    [JsonPropertyName("customer_address")] public string CustomerAddress { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("items")] public List<QuoteItemDto> Items { get; set; } = new();
    [JsonPropertyName("discount")] public decimal Discount { get; set; }
    [JsonPropertyName("notes")] public string Notes { get; set; } = "";
    [JsonPropertyName("show_payment")] public bool ShowPayment { get; set; } = true;
    [JsonPropertyName("total")] public decimal Total { get; set; }
    [JsonPropertyName("chat")] public List<ChatMsg> Chat { get; set; } = new();
    // v0.6 letter layout
    [JsonPropertyName("salutation")] public string Salutation { get; set; } = "Dear Sir,";
    [JsonPropertyName("intro")] public string Intro { get; set; } = "";
    [JsonPropertyName("closing")] public string Closing { get; set; } = "";
    [JsonPropertyName("sign_name")] public string SignName { get; set; } = "";
    [JsonPropertyName("sign_title")] public string SignTitle { get; set; } = "";
    [JsonPropertyName("sign_phone")] public string SignPhone { get; set; } = "";
    [JsonPropertyName("show_total")] public bool ShowTotal { get; set; }
    /// <summary>The quotation number this one was made from (an old quotation opened to change makes a new number).</summary>
    [JsonPropertyName("copied_from")] public string CopiedFrom { get; set; } = "";
    [JsonPropertyName("created_by")] public string? CreatedBy { get; set; }
    [JsonPropertyName("created_by_name")] public string CreatedByName { get; set; } = "";
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }
    [JsonPropertyName("updated_at")] public DateTimeOffset UpdatedAt { get; set; }

    public const string DefaultIntro = "Thank you for showing us interest to calling quotations from us for your requirement.";
    public const string DefaultClosing = "Waiting for a favorable reply from you.\nRegards,";
    public const string DefaultTerms = "Order confirmation by paying 50% advance.\nThis quotation is valid for one month from the above date.\nDelivery lead time is three weeks from the date confirmation.";

    [JsonIgnore] public string ShortDate => QuoteDate.ToString("dd MMM");
    [JsonIgnore] public DateTime QuoteDate =>
        DateTime.TryParseExact(QuoteDateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : CreatedAt.LocalDateTime.Date;
}

/// <summary>Where the payment details go on the quotation.</summary>
public static class PaymentPlacement
{
    public const string Bottom = "bottom", AfterTotals = "after_totals", BottomLeft = "bottom_left", BottomRight = "bottom_right";
    public static readonly (string Key, string Name)[] All =
    {
        (Bottom, "Bottom of the work area (full width)"), (AfterTotals, "Right after the totals"),
        (BottomLeft, "Bottom left box"), (BottomRight, "Bottom right box"),
    };
}

/// <summary>One letterhead (Pro / Iro): the page picture and the area the quotation is written in (0..1 of the page).</summary>
public sealed class LetterheadDef
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>Picture of the full A4 page (asset hash; a PDF letterhead is stored as its page 1 picture).</summary>
    [JsonPropertyName("image")] public string Image { get; set; } = "";
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("x")] public double X { get; set; } = 0.07;
    [JsonPropertyName("y")] public double Y { get; set; } = 0.17;
    [JsonPropertyName("w")] public double W { get; set; } = 0.86;
    [JsonPropertyName("h")] public double H { get; set; } = 0.68;
    [JsonPropertyName("accent")] public string Accent { get; set; } = "#C62828";
    [JsonPropertyName("payment")] public string Payment { get; set; } = "";
    [JsonPropertyName("payment_place")] public string PaymentPlace { get; set; } = PaymentPlacement.Bottom;
    [JsonPropertyName("payment_default")] public bool PaymentDefault { get; set; } = true;
    [JsonPropertyName("footer")] public string Footer { get; set; } = "";

    public LetterheadDef Clone() => JsonSerializer.Deserialize<LetterheadDef>(JsonSerializer.Serialize(this))!;
    [JsonIgnore] public bool HasImage => Image.Length >= 8;
    public void ClampArea()
    {
        X = Math.Clamp(X, 0, 0.9); Y = Math.Clamp(Y, 0, 0.9);
        W = Math.Clamp(W, 0.1, 1 - X); H = Math.Clamp(H, 0.1, 1 - Y);
    }
}

/// <summary>app_settings "letterheads".</summary>
public sealed class LetterheadSettings
{
    [JsonPropertyName("default")] public string Default { get; set; } = "pro";
    [JsonPropertyName("pro")] public LetterheadDef Pro { get; set; } = new() { Name = "Pro" };
    [JsonPropertyName("iro")] public LetterheadDef Iro { get; set; } = new() { Name = "Iro" };
    public LetterheadDef Get(string key) => key == "iro" ? Iro : Pro;
}

/// <summary>app_settings "quote_agent" (the API key is NOT here - it stays on the server, see admin_set_agent_key).</summary>
public sealed class AgentSettings
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("base_url")] public string BaseUrl { get; set; } = "https://api.experientiallabs.ai/v1";
    [JsonPropertyName("model")] public string Model { get; set; } = "gpt-6-luna";
    [JsonPropertyName("temperature")] public double Temperature { get; set; } = 0.2;
    /// <summary>Prices, products and terms the assistant uses ("training" text).</summary>
    [JsonPropertyName("knowledge")] public string Knowledge { get; set; } = "";
    /// <summary>v0.6: openrouter, groq or custom (base_url). The key of each provider is kept on the server.</summary>
    [JsonPropertyName("provider")] public string Provider { get; set; } = "custom";
    /// <summary>v0.6: the models everyone can pick in the assistant ("provider:model" or just "model" for the main provider).</summary>
    [JsonPropertyName("models")] public List<string> Models { get; set; } = new();

    public static readonly (string Key, string Name, string Url)[] Providers =
    {
        ("openrouter", "OpenRouter", "https://openrouter.ai/api/v1"),
        ("groq", "Groq", "https://api.groq.com/openai/v1"),
        ("custom", "Other (OpenAI-compatible URL)", ""),
    };
    public static string UrlOf(string provider, string fallback) => Providers.FirstOrDefault(p => p.Key == provider).Url is { Length: > 0 } u ? u : fallback;
}

/// <summary>app_settings "links": quick links on the Home dashboard.</summary>
public sealed class QuickLink
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
}
