using System.Collections.Concurrent;
using System.Text.Json;
namespace PromoSys.Server;

/// <summary>
/// Files and the order archive on this PC. Layout:
///   DataPath\Orders\yyyy-MM\&lt;number - customer - order name - coordinator&gt;\   one folder per order: PDFs, attachments,
///                                              "Order details.txt" (see OrderFolders)
///   DataPath\files\&lt;bucket&gt;\&lt;path&gt;          pictures on the sheets, profile pictures, imported old PDFs
///   DataPath\archive\yyyy-MM\&lt;order id&gt;.json   every approved order with its full sheet (searchable)
///   DataPath\backups\                          daily backups of the online order data
/// Every write goes to a temporary file first and is then renamed, so a power cut never leaves a half-written file.
/// </summary>
public sealed class Storage
{
    public static readonly string[] Buckets = { "sheet-assets", "documents", "attachments", "avatars" };
    private readonly ServerConfig _cfg;
    private readonly ConcurrentDictionary<string, Entry> _index = new(StringComparer.OrdinalIgnoreCase);   // order id -> entry
    private readonly SemaphoreSlim _archiveWrite = new(1, 1);
    public DateTimeOffset? IndexedAt { get; private set; }

    public Storage(ServerConfig cfg, Log? log = null)
    {
        _cfg = cfg; Directory.CreateDirectory(FilesDir); Directory.CreateDirectory(ArchiveDir); Directory.CreateDirectory(BackupsDir);
        Folders = new OrderFolders(cfg.DataPath, log);
    }

    /// <summary>The readable order folders (DataPath\Orders).</summary>
    public OrderFolders Folders { get; }

    /// <summary>Start: order folders, archive index, then v0.3.0 files moved into the order folders and a folder for every archived order.</summary>
    public (int moved, int created) Prepare()
    {
        Folders.Load();
        BuildIndex();
        int before = Folders.Count;
        int moved = Folders.MigrateLegacy(FilesDir, id => _index.TryGetValue(id, out var e) ? InfoOf(e.Data) : null);
        // a folder for every archived order that has none yet (existing folders keep their newer details)
        foreach (var e in _index.Values.Where(e => Guid.TryParse(e.Id, out _) && !Folders.Has(e.Id))) Folders.SetInfo(e.Id, InfoOf(e.Data));
        return (moved, Folders.Count - before);
    }

    /// <summary>Order details from an archive record's Entry.</summary>
    public static OrderInfo InfoOf(JsonElement e) => new()
    {
        OrderNumber = Str(e, "OrderNumber"), OrderName = Str(e, "OrderName"), Customer = Str(e, "Customer"), CustomerNo = Str(e, "Phone"),
        Coordinator = Str(e, "Coordinator"), TypeName = Str(e, "TypeName"), DeliveryDate = Str(e, "DeliveryDate"),
        OrderDate = Str(e, "OrderDate"), Status = Str(e, "Status"),
    };

    public string Root => _cfg.DataPath;
    public string FilesDir => Path.Combine(Root, "files");
    public string ArchiveDir => Path.Combine(Root, "archive");
    public string BackupsDir => Path.Combine(Root, "backups");
    public int ArchiveCount => _index.Count;

    // ------------------------------------------------------------------ files
    /// <summary>Full path of a stored file, or null when the bucket / path is not allowed (".." etc.).</summary>
    public string? FilePath(string bucket, string path)
    {
        if (!Buckets.Contains(bucket)) return null;
        var rel = Clean(path);
        if (rel == null) return null;
        return Path.Combine(FilesDir, bucket, rel.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>Relative path without "..", drive letters, empty parts or characters Windows does not allow.</summary>
    public static string? Clean(string path)
    {
        path = (path ?? "").Replace('\\', '/').Trim('/');
        if (path.Length == 0 || path.Length > 400) return null;
        var parts = path.Split('/');
        var bad = Path.GetInvalidFileNameChars().Concat(new[] { ':', '*', '?', '"', '<', '>', '|' }).ToHashSet();
        foreach (var p in parts)
        {
            if (p.Length == 0 || p == "." || p == ".." || p.EndsWith('.') || p.EndsWith(' ') || p.Any(bad.Contains)) return null;
        }
        return string.Join('/', parts);
    }

    public static async Task WriteAtomicAsync(string path, Stream data, long max, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            long total = 0;
            await using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                var buf = new byte[81920];
                int n;
                while ((n = await data.ReadAsync(buf, ct)) > 0)
                {
                    total += n;
                    if (total > max) throw new InvalidDataException("The file is too big.");
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                }
                await fs.FlushAsync(ct);
                fs.Flush(true);                                     // really on the disk
            }
            File.Move(tmp, path, overwrite: true);
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
    }

    public static void WriteAtomic(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { fs.Write(data); fs.Flush(true); }
            File.Move(tmp, path, overwrite: true);
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
    }

    /// <summary>Removes the files of a deleted order (its PDFs and attachments folder) and its archive record.</summary>
    public int DeleteOrder(string id)
    {
        if (!Guid.TryParse(id, out _) && !id.StartsWith("legacy-")) return 0;
        int n = 0;
        foreach (var dir in new[] { Path.Combine(FilesDir, "attachments", id), Path.Combine(FilesDir, "documents", "orders", id) })
            if (Directory.Exists(dir)) { n += Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length; Directory.Delete(dir, true); }
        if (Guid.TryParse(id, out var g)) n += Folders.DeleteOrder(g.ToString());
        if (DeleteArchive(id)) n++;
        return n;
    }

    // ------------------------------------------------------------------ archive (searchable order history)
    public sealed record Entry(string Id, string File, JsonElement Data, string Search, DateTimeOffset Date);

    /// <summary>Reads every archive record once at start (parallel); afterwards the index follows every change.</summary>
    public void BuildIndex()
    {
        var files = Directory.EnumerateFiles(ArchiveDir, "*.json", SearchOption.AllDirectories).ToList();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount) }, f =>
        {
            try { if (Read(f) is { } e) _index[e.Id] = e; } catch { /* broken record: skipped (logged by the caller) */ }
        });
        IndexedAt = DateTimeOffset.Now;
    }

    private static Entry? Read(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var doc = JsonDocument.Parse(fs);
        if (!doc.RootElement.TryGetProperty("Entry", out var en) || en.ValueKind != JsonValueKind.Object) return null;
        var id = Str(en, "Id");
        if (id.Length == 0) return null;
        return new Entry(id, file, en.Clone(), SearchText(en), DateOf(en) ?? new DateTimeOffset(File.GetLastWriteTimeUtc(file)));
    }

    private static string Str(JsonElement e, string name)
    {
        foreach (var p in e.EnumerateObject())
            if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String) return p.Value.GetString() ?? "";
        return "";
    }

    private static DateTimeOffset? DateOf(JsonElement e) => DateTimeOffset.TryParse(Str(e, "OrderDate"), out var d) ? d : null;

    private static string SearchText(JsonElement e) =>
        string.Join(' ', new[] { "OrderNumber", "OrderName", "Customer", "Phone", "Coordinator", "TypeName" }.Select(k => Str(e, k))).ToLowerInvariant();

    /// <summary>Saves (or replaces) the record of an order. The body is the JSON the app sends: { Entry: {...}, Sheet: {...}, ... }.</summary>
    public async Task<bool> SaveArchiveAsync(string id, byte[] body, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out _) && !(id.StartsWith("legacy-") && Clean(id) == id)) return false;
        using (var doc = JsonDocument.Parse(body))
            if (!doc.RootElement.TryGetProperty("Entry", out _)) return false;
        await _archiveWrite.WaitAsync(ct);
        try
        {
            string path;
            if (_index.TryGetValue(id, out var old) && File.Exists(old.File)) path = old.File;
            else
            {
                var existing = Directory.EnumerateFiles(ArchiveDir, id + ".json", SearchOption.AllDirectories).FirstOrDefault();
                path = existing ?? Path.Combine(ArchiveDir, id.StartsWith("legacy-") ? "imported" : DateTime.Now.ToString("yyyy-MM"), id + ".json");
            }
            WriteAtomic(path, body);
            if (Read(path) is { } e)
            {
                _index[id] = e;
                if (Guid.TryParse(id, out _)) Folders.SetInfo(id, InfoOf(e.Data));      // folder named after the order
            }
            return true;
        }
        finally { _archiveWrite.Release(); }
    }

    public string? ArchiveFile(string id) => _index.TryGetValue(id, out var e) && File.Exists(e.File) ? e.File : null;

    public bool DeleteArchive(string id)
    {
        if (!_index.TryRemove(id, out var e)) return false;
        try { File.Delete(e.File); } catch { }
        return true;
    }

    /// <summary>Every word must match (order number, name, customer, customer no, coordinator, type). Newest first.</summary>
    public List<JsonElement> Search(string q, int max)
    {
        var words = (q ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return _index.Values.Where(e => words.All(w => e.Search.Contains(w)))
                     .OrderByDescending(e => e.Date).Take(Math.Clamp(max, 1, 1000)).Select(e => e.Data).ToList();
    }

    // ------------------------------------------------------------------ status
    private (long, long) _stats; private DateTime _statsAt;
    /// <summary>Number and size of the stored files (counted at most every 5 minutes - the archive can be big).</summary>
    public (long files, long bytes) FileStats()
    {
        lock (_archiveWrite) { if (DateTime.UtcNow - _statsAt < TimeSpan.FromMinutes(5)) return _stats; }
        long n = 0, b = 0;
        foreach (var dir in new[] { FilesDir, Folders.Root })
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                if (f.Name is "folder.json" or "Order details.txt") continue;
                n++; b += f.Length;
            }
        lock (_archiveWrite) { _stats = (n, b); _statsAt = DateTime.UtcNow; }
        return (n, b);
    }

    public (long free, long total) Disk()
    {
        try { var d = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Root))!); return (d.AvailableFreeSpace, d.TotalSize); }
        catch { return (0, 0); }
    }
}
