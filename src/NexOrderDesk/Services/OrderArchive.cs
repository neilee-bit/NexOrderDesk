using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.Services;

/// <summary>One order in the order history (company server archive, old imported PDFs, or online).</summary>
public sealed class ArchiveEntry
{
    public string Id { get; set; } = "";
    public string OrderNumber { get; set; } = "";
    public string OrderName { get; set; } = "";
    public string Customer { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Coordinator { get; set; } = "";
    public string TypeName { get; set; } = "";
    public string Status { get; set; } = "approved";
    public string? DeliveryDate { get; set; }
    public DateTimeOffset? OrderDate { get; set; }
    /// <summary>The order PDF ("lan:…" on the company server, or an online path).</summary>
    public string? PdfRef { get; set; }
    public string? PdfName { get; set; }
    /// <summary>server = archived by PromoSys, imported = old NexOrderDesk PDF, online = found online only.</summary>
    public string Source { get; set; } = "server";
    /// <summary>Lower-case text searched (number, name, customer, phone, coordinator, type).</summary>
    [JsonIgnore] public string SearchText => _search ??= $"{OrderNumber} {OrderName} {Customer} {Phone} {Coordinator} {TypeName}".ToLowerInvariant();
    private string? _search;
    [JsonIgnore] public bool IsOnline => Source is "server" or "online" && Guid.TryParse(Id, out _);
}

/// <summary>
/// Searchable order history on the company server: every approved / corrected order is written as a small record
/// (&lt;folder&gt;\archive\yyyy-MM\&lt;order id&gt;.json, with its full sheet) next to its PDF. Each PC keeps an index of these
/// records, re-reading only files that changed, so searching thousands of orders by customer, order number, order name or
/// phone takes milliseconds and works even when the internet is down. Old NexOrderDesk PDFs can be imported (Admin).
/// </summary>
public static class OrderArchive
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, PropertyNameCaseInsensitive = true };
    private sealed class IndexFile { public Dictionary<string, IndexItem> Items { get; set; } = new(); }
    private sealed class IndexItem { public long Ticks { get; set; } public ArchiveEntry Entry { get; set; } = new(); }

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static Dictionary<string, IndexItem> _index = new(StringComparer.OrdinalIgnoreCase);
    private static DateTime _lastScan;
    private static string IndexPath => Path.Combine(AppInfo.DataDir, "archive-index.json");
    private static string ArchiveDir => Path.Combine(FileStore.Root, "archive");

    public static bool Available => FileStore.UseNetwork;
    public static int Count => _index.Count;

    /// <summary>The full record written on the server (entry + sheet).</summary>
    private sealed class Record
    {
        public ArchiveEntry Entry { get; set; } = new();
        public JsonElement? Sheet { get; set; }
        public DateTimeOffset SavedAt { get; set; }
        public string SavedBy { get; set; } = "";
    }

    /// <summary>Writes / replaces the archive record of an approved order (after Approve or a corrected version).</summary>
    public static async Task SaveAsync(OrderHeader h, string id, JsonElement sheet, string? pdfRef, string? pdfName, DateTimeOffset orderDate)
    {
        if (!Available) return;
        var e = new ArchiveEntry
        {
            Id = id, OrderNumber = h.OrderNumber, OrderName = h.OrderName, Customer = h.Customer, Phone = h.CustomerNumber,
            Coordinator = h.Coordinator, TypeName = h.OrderTypeName.Replace(" Order", "", StringComparison.OrdinalIgnoreCase),
            DeliveryDate = h.DeliveryDate?.ToString("yyyy-MM-dd"), OrderDate = orderDate, PdfRef = pdfRef, PdfName = pdfName, Source = "server",
        };
        var rec = new Record { Entry = e, Sheet = sheet, SavedAt = DateTimeOffset.Now, SavedBy = AppSession.UserName };
        try
        {
            await Task.Run(() =>
            {
                // one file per order (by id): the folder is the month the order was first archived
                var existing = Directory.Exists(ArchiveDir) ? Directory.EnumerateFiles(ArchiveDir, id + ".json", SearchOption.AllDirectories).FirstOrDefault() : null;
                var path = existing ?? Path.Combine(ArchiveDir, orderDate.ToLocalTime().ToString("yyyy-MM"), id + ".json");
                FileStore.WriteAtomicText(path, JsonSerializer.Serialize(rec, Json));
                lock (_index) _index[path] = new IndexItem { Ticks = File.GetLastWriteTimeUtc(path).Ticks, Entry = e };
            }).ConfigureAwait(false);
        }
        catch { /* the server is not reachable: the order is still online; the next archive sync adds it */ }
    }

    /// <summary>Brings the index up to date (reads only new or changed records). Fast after the first run.</summary>
    public static async Task RefreshAsync(bool force = false)
    {
        if (!Available) return;
        if (!force && DateTime.UtcNow - _lastScan < TimeSpan.FromSeconds(30) && _index.Count > 0) return;
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                if (_index.Count == 0) LoadIndexFile();
                if (!Directory.Exists(ArchiveDir)) return;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var changed = new ConcurrentBag<(string, IndexItem)>();
                var files = Directory.EnumerateFiles(ArchiveDir, "*.json", SearchOption.AllDirectories).ToList();
                Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 8 }, f =>
                {
                    lock (seen) seen.Add(f);
                    long ticks;
                    try { ticks = File.GetLastWriteTimeUtc(f).Ticks; } catch { return; }
                    IndexItem? have;
                    lock (_index) _index.TryGetValue(f, out have);
                    if (have != null && have.Ticks == ticks) return;
                    try
                    {
                        using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var doc = JsonDocument.Parse(fs);
                        var entry = doc.RootElement.TryGetProperty("Entry", out var en) ? en.Deserialize<ArchiveEntry>(Json) : null;
                        if (entry != null) changed.Add((f, new IndexItem { Ticks = ticks, Entry = entry }));
                    }
                    catch { /* being written by another PC: next refresh */ }
                });
                lock (_index)
                {
                    foreach (var (f, item) in changed) _index[f] = item;
                    foreach (var gone in _index.Keys.Where(k => !seen.Contains(k)).ToList()) _index.Remove(gone);
                }
                if (changed.Count > 0 || _index.Count != seen.Count) SaveIndexFile();
            }).ConfigureAwait(false);
            _lastScan = DateTime.UtcNow;
        }
        catch { /* server not reachable: search the index this PC already has */ }
        finally { Gate.Release(); }
    }

    private static void LoadIndexFile()
    {
        try
        {
            if (!File.Exists(IndexPath)) return;
            var f = JsonSerializer.Deserialize<IndexFile>(File.ReadAllText(IndexPath), Json);
            if (f?.Items != null) lock (_index) _index = new Dictionary<string, IndexItem>(f.Items, StringComparer.OrdinalIgnoreCase);
        }
        catch { }
    }

    private static void SaveIndexFile()
    {
        try
        {
            Dictionary<string, IndexItem> copy;
            lock (_index) copy = new(_index);
            Directory.CreateDirectory(AppInfo.DataDir);
            FileStore.WriteAtomicText(IndexPath, JsonSerializer.Serialize(new IndexFile { Items = copy }, Json));
        }
        catch { }
    }

    /// <summary>Every word must match (number, order name, customer, phone, coordinator or type). Newest first.</summary>
    public static List<ArchiveEntry> Search(string text, int max = 300)
    {
        var words = text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        List<ArchiveEntry> all;
        lock (_index) all = _index.Values.Select(i => i.Entry).ToList();
        return all.Where(e => words.All(w => e.SearchText.Contains(w)))
                  .OrderByDescending(e => e.OrderDate ?? DateTimeOffset.MinValue).Take(max).ToList();
    }

    /// <summary>The full sheet saved with an archived order (for opening it when it is not online any more).</summary>
    public static async Task<JsonElement?> LoadSheetAsync(string id)
    {
        if (!Available) return null;
        string? path;
        lock (_index) path = _index.FirstOrDefault(kv => kv.Value.Entry.Id == id).Key;
        if (path == null) return null;
        try
        {
            var text = await File.ReadAllTextAsync(path).ConfigureAwait(false);
            return JsonSerializer.Deserialize<Record>(text, Json)?.Sheet;
        }
        catch { return null; }
    }

    /// <summary>
    /// Admin: imports old order PDFs (NexOrderDesk "Order_1234_Name.pdf" files) from a folder into the history. The PDFs are
    /// copied to the company server; the order number and name are read from the file name. Files already imported are skipped.
    /// </summary>
    public static async Task<int> ImportOldPdfsAsync(string folder, IProgress<string>? progress = null)
    {
        if (!Available) throw new CloudException("Set up the company server folder first (Admin → Storage).");
        return await Task.Run(() =>
        {
            int n = 0;
            var files = Directory.EnumerateFiles(folder, "*.pdf", SearchOption.AllDirectories).ToList();
            foreach (var f in files)
            {
                try
                {
                    var info = new FileInfo(f);
                    var name = Path.GetFileNameWithoutExtension(f);
                    var id = "legacy-" + Hash(name + "|" + info.Length);
                    var rec = Path.Combine(ArchiveDir, "imported", id + ".json");
                    if (File.Exists(rec)) continue;
                    var (number, title) = ParseName(name);
                    var rel = $"legacy/{info.LastWriteTime:yyyy-MM}/{CloudActions.StorageSafe(info.Name)}";
                    FileStore.WriteAtomic(FileStore.LocalPath("documents", rel), File.ReadAllBytes(f));
                    var e = new ArchiveEntry
                    {
                        Id = id, OrderNumber = number, OrderName = title, Status = "approved", Source = "imported",
                        OrderDate = new DateTimeOffset(info.LastWriteTime), PdfRef = FileStore.LanPrefix + "documents/" + rel, PdfName = info.Name,
                    };
                    FileStore.WriteAtomicText(rec, JsonSerializer.Serialize(new Record { Entry = e, SavedAt = DateTimeOffset.Now, SavedBy = AppSession.UserName }, Json));
                    n++;
                    if (n % 25 == 0) progress?.Report($"{n} of {files.Count} imported…");
                }
                catch { /* unreadable file: skip */ }
            }
            return n;
        }).ConfigureAwait(false);
    }

    /// <summary>"Order_1234_Hasini_Tours" → ("1234", "Hasini Tours").</summary>
    public static (string Number, string Title) ParseName(string fileName)
    {
        var s = fileName;
        if (s.StartsWith("Order_", StringComparison.OrdinalIgnoreCase)) s = s[6..];
        var parts = s.Split('_', 2);
        if (parts[0].Length > 0 && parts[0].All(char.IsDigit))
            return (parts[0], parts.Length > 1 ? parts[1].Replace('_', ' ').Trim() : "");
        return ("", s.Replace('_', ' ').Trim());
    }

    private static string Hash(string s) =>
        Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(s)))[..16].ToLowerInvariant();

    // ------------------------------------------------------------------ daily backup
    /// <summary>
    /// Once a day (first Order Clerk / Admin PC that is signed in): writes all online order data (light data only) to
    /// &lt;folder&gt;\backups\promosys-yyyy-MM-dd.json and keeps the last 60 backups.
    /// </summary>
    public static async Task<string?> DailyBackupAsync()
    {
        if (!Available || !(AppSession.IsAdmin || AppSession.CanUseClerk) || !AppSession.IsOnline) return null;
        var dir = Path.Combine(FileStore.Root, "backups");
        var path = Path.Combine(dir, $"promosys-{DateTime.Now:yyyy-MM-dd}.json");
        try
        {
            if (File.Exists(path)) return null;
            var data = await PromoApi.Instance.BackupAsync().ConfigureAwait(false);
            await Task.Run(() =>
            {
                if (File.Exists(path)) return;                                  // another PC was faster
                FileStore.WriteAtomicText(path, JsonSerializer.Serialize(new { made_at = DateTimeOffset.Now, made_by = AppSession.UserName, data }));
                foreach (var old in Directory.GetFiles(dir, "promosys-*.json").OrderByDescending(f => f).Skip(60))
                    try { File.Delete(old); } catch { }
            }).ConfigureAwait(false);
            return path;
        }
        catch { return null; }
    }
}
