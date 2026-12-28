using System.Text.Json.Serialization;
namespace NexOrderDesk.Cloud;

/// <summary>1.0 one unfinished order for the daily production schedule (from daily_schedule()).</summary>
public sealed class ScheduleRow
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("order_number")] public string OrderNumber { get; set; } = "";
    [JsonPropertyName("order_name")] public string OrderName { get; set; } = "";
    [JsonPropertyName("customer")] public string Customer { get; set; } = "";
    [JsonPropertyName("material")] public string Material { get; set; } = "";
    [JsonPropertyName("item")] public string Item { get; set; } = "";
    [JsonPropertyName("order_type")] public string OrderType { get; set; } = "";
    [JsonPropertyName("qty")] public int Qty { get; set; }
    [JsonPropertyName("ocd")] public DateTime? Ocd { get; set; }
    [JsonPropertyName("delivery")] public DateTime? Delivery { get; set; }
    [JsonPropertyName("stage")] public string Stage { get; set; } = "";
    [JsonPropertyName("production_status")] public string ProductionStatus { get; set; } = "";
    [JsonPropertyName("order_type_name")] public string OrderTypeName { get; set; } = "";
    [JsonPropertyName("print_methods")] public string PrintMethods { get; set; } = "";
    [JsonPropertyName("layout")] public string Layout { get; set; } = "";

    /// <summary>EMB, SUBP, DTF, SCREEN - every method on the order ("DTF + SUBP"), like the paper schedule.</summary>
    public string Methods
    {
        get
        {
            var p = PrintMethods.ToLowerInvariant();
            var list = new List<string>();
            if (p.Contains("embroid")) list.Add("EMB");
            if (p.Contains("sublim")) list.Add("SUBP");
            if (p.Contains("dtf") || Layout == "Dtf") list.Add("DTF");
            if (p.Contains("screen")) list.Add("SCREEN");
            return list.Count > 0 ? string.Join(" + ", list) : OrderType;
        }
    }

    /// <summary>The order name, with "(cut & print)", "(print & press)" ... from the order type, as written on the paper schedule.</summary>
    public string Description
    {
        get
        {
            var t = OrderTypeName.ToLowerInvariant();
            string tag = t.Contains("cut") && t.Contains("print") ? "cut & print" : t.Contains("print") && t.Contains("press") ? "print & press"
                       : t.Contains("cut only") ? "cut only" : "";
            return tag.Length > 0 && !OrderName.Contains(tag, StringComparison.OrdinalIgnoreCase) ? $"{OrderName} ({tag})" : OrderName;
        }
    }
}

/// <summary>1.0 a user in the Admin's list: added on, last signed in, last used PromoSys.</summary>
public sealed class AdminUserRow
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = "";
    [JsonPropertyName("department")] public string Department { get; set; } = "";
    [JsonPropertyName("is_admin")] public bool IsAdmin { get; set; }
    [JsonPropertyName("active")] public bool Active { get; set; }
    [JsonPropertyName("created_at")] public DateTimeOffset? CreatedAt { get; set; }
    [JsonPropertyName("last_sign_in_at")] public DateTimeOffset? LastSignInAt { get; set; }
    [JsonPropertyName("last_seen_at")] public DateTimeOffset? LastSeenAt { get; set; }
    [JsonPropertyName("app_version")] public string AppVersion { get; set; } = "";
    [JsonPropertyName("avatar")] public string Avatar { get; set; } = "";
}

/// <summary>1.0 an error someone hit in PromoSys.</summary>
public sealed class ClientErrorRow
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("at")] public DateTimeOffset At { get; set; }
    [JsonPropertyName("user_name")] public string UserName { get; set; } = "";
    [JsonPropertyName("app_version")] public string AppVersion { get; set; } = "";
    [JsonPropertyName("place")] public string Place { get; set; } = "";
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";
}

/// <summary>1.0 one change in the Admin's change log.</summary>
public sealed class AuditRow
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("at")] public DateTimeOffset At { get; set; }
    [JsonPropertyName("actor_name")] public string ActorName { get; set; } = "";
    [JsonPropertyName("tbl")] public string Table { get; set; } = "";
    [JsonPropertyName("op")] public string Op { get; set; } = "";
    [JsonPropertyName("target")] public string Target { get; set; } = "";
    [JsonPropertyName("changes")] public System.Text.Json.JsonElement Changes { get; set; }
}

/// <summary>1.0.2 one personalized daily line (admin_daily_lines / my_daily_line).</summary>
public sealed class DailyLineDto
{
    [System.Text.Json.Serialization.JsonPropertyName("line_id")] public string? Id { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("line_body")] public string Body { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("line_position")] public int Position { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("line_by")] public string By { get; set; } = "";
}

/// <summary>1.0.3 someone asked the Admin for help signing in ("Forgot password?").</summary>
public sealed class LoginHelpRow
{
    [System.Text.Json.Serialization.JsonPropertyName("request_id")] public string RequestId { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("user_id")] public string UserId { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("user_name")] public string UserName { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("user_login")] public string UserLogin { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("asked_at")] public DateTimeOffset AskedAt { get; set; }
    public string AskedText => $"asked {AskedAt.ToLocalTime():d MMM, h:mm tt}";
}
