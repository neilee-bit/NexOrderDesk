using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using NexOrderDesk.Cloud;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Services;

/// <summary>v0.6.14 a short log on this PC (what went wrong when an order could not be sent), for support.</summary>
public static class AppLog
{
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromoSys", "logs");
    public static string FilePath => Path.Combine(Dir, "promosys.log");
    private static readonly object Gate = new();

    public static void Write(string what, Exception? ex = null)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Dir);
                var f = new FileInfo(FilePath);
                if (f.Exists && f.Length > 1_000_000) { File.Copy(FilePath, FilePath + ".old", true); File.Delete(FilePath); }
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{AppSession.UserName}] {what}" + (ex == null ? "" : $" | {ex.GetType().Name}: {ex.Message}") + Environment.NewLine);
            }
        }
        catch { /* logging must never break anything */ }
        // 1.0 to the Admin. 1.0.3 not "not reachable" (offline / company server switched off): that is handled (files wait and are
        // sent later) and only filled the error list
        if (ex != null && ex is not System.Net.Http.HttpRequestException && ex is not TaskCanceledException && ex is not NexOrderDesk.Cloud.CloudException { IsOffline: true })
            ErrorReporter.Report(what, ex);
    }
}

/// <summary>
/// v0.6.14 orders the Order Clerk submitted that are NOT in production yet (the send failed). Each is kept on this PC as a
/// file until it is sent, so closing the tab or PromoSys cannot lose it: PromoSys opens it again at the next start with
/// "Send into production".
/// </summary>
public static class UnsentStore
{
    public sealed class Entry
    {
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        [JsonPropertyName("orderTypeId")] public string OrderTypeId { get; set; } = "";
        [JsonPropertyName("orderNumber")] public string OrderNumber { get; set; } = "";
        [JsonPropertyName("orderName")] public string OrderName { get; set; } = "";
        [JsonPropertyName("customer")] public string Customer { get; set; } = "";
        [JsonPropertyName("customerNumber")] public string CustomerNumber { get; set; } = "";
        [JsonPropertyName("coordinator")] public string Coordinator { get; set; } = "";
        [JsonPropertyName("sheet")] public JsonElement Sheet { get; set; }
        [JsonPropertyName("error")] public string Error { get; set; } = "";
        [JsonPropertyName("savedAt")] public DateTimeOffset SavedAt { get; set; }
        [JsonPropertyName("pdf")] public string? Pdf { get; set; }
    }

    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromoSys", "unsent");
    private static string PathOf(string key) => Path.Combine(Dir, key + ".json");

    /// <summary>Keeps the sheet (its pictures are in the picture cache by their hash).</summary>
    public static void Save(OrderViewModel o, string error)
    {
        try
        {
            o.UnsentKey ??= Guid.NewGuid().ToString("N");
            var sheet = o.CaptureSheet(AssetStore.Register);
            var e = new Entry
            {
                Key = o.UnsentKey, OrderTypeId = o.Type.Id, OrderNumber = o.OrderNumber, OrderName = o.OrderName, Customer = o.Customer,
                CustomerNumber = o.CustomerNumber, Coordinator = o.Coordinator, Sheet = sheet.ToJson(), Error = error, SavedAt = DateTimeOffset.Now, Pdf = o.LastPdfPath,
            };
            Directory.CreateDirectory(Dir);
            File.WriteAllText(PathOf(o.UnsentKey), JsonSerializer.Serialize(e));
        }
        catch (Exception ex) { AppLog.Write($"Unsent order #{o.OrderNumber} could not be kept on this PC", ex); }
    }

    public static void Remove(OrderViewModel o)
    {
        if (o.UnsentKey == null) return;
        try { File.Delete(PathOf(o.UnsentKey)); } catch { }
    }

    public static List<Entry> All()
    {
        var list = new List<Entry>();
        try
        {
            if (!Directory.Exists(Dir)) return list;
            foreach (var f in Directory.GetFiles(Dir, "*.json"))
                try { if (JsonSerializer.Deserialize<Entry>(File.ReadAllText(f)) is { } e) list.Add(e); } catch { }
        }
        catch { }
        return list.OrderBy(e => e.SavedAt).ToList();
    }
}
