using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace PromoSys.Server;

/// <summary>What the apps tell the server about an order (all optional; empty values never overwrite known ones).</summary>
public sealed class OrderInfo
{
    public string OrderNumber { get; set; } = "";
    public string OrderName { get; set; } = "";
    public string Customer { get; set; } = "";
    public string CustomerNo { get; set; } = "";
    public string Coordinator { get; set; } = "";
    public string TypeName { get; set; } = "";
    public string DeliveryDate { get; set; } = "";
    public string OrderDate { get; set; } = "";
    public string Status { get; set; } = "";
    /// <summary>v0.4: payments and approvals of the order (written into "Order details.txt").</summary>
    public string History { get; set; } = "";

    /// <summary>Copies the non-empty values of <paramref name="o"/>; true when something changed.</summary>
    public bool Merge(OrderInfo o)
    {
        bool changed = false;
        foreach (var p in typeof(OrderInfo).GetProperties())
        {
            var v = ((string?)p.GetValue(o) ?? "").Trim();
            if (v.Length > 0 && v != (string?)p.GetValue(this)) { p.SetValue(this, v); changed = true; }
        }
        return changed;
    }
}

/// <summary>
/// One folder per order, named so people can find it in Windows Explorer on the server PC:
///   DataPath\Orders\yyyy-MM\4455 - Hasini Travels - HASINI TOURS - Kasun\
///        4455 - Hasini Travels - HASINI TOURS - Kasun.pdf    the order PDF (a corrected order adds "(2)", "(3)" …)
///        Attachments\receipt.jpg                              advance / payment attachments from Marketing
///        Order details.txt                                    number, name, customer, coordinator, dates, files
///        .promosys\folder.json                                (hidden) order id + which app file is which file here
/// The apps still use their own file references (attachments/&lt;id&gt;/…, documents/orders/&lt;id&gt;/…); this class maps them.
/// When the order number / name / customer / coordinator changes (e.g. the Order Clerk approves), the folder and the PDFs
/// are renamed. A folder renamed or moved by hand inside "Orders" is found again at the next start (the id is inside).
/// </summary>
public sealed class OrderFolders
{
    private sealed class Folder
    {
        public string Id { get; set; } = "";
        public string Month { get; set; } = "";
        public OrderInfo Info { get; set; } = new();
        public Dictionary<string, string> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public string? Created { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public string Dir { get; set; } = "";
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private static readonly Regex HexPrefix = new("^[0-9a-fA-F]{32}_", RegexOptions.Compiled);
    private const string Meta = ".promosys";
    private const string DetailsName = "Order details.txt";
    private readonly object _gate = new();
    private readonly Dictionary<string, Folder> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Log? _log;

    public OrderFolders(string dataPath, Log? log = null)
    {
        Root = Path.Combine(dataPath, "Orders");
        _log = log;
        Directory.CreateDirectory(Root);
        try { if (Directory.Exists(Incoming)) Directory.Delete(Incoming, true); } catch { }
        Directory.CreateDirectory(Incoming);
        Hide(Incoming);
    }

    public string Root { get; }
    private string Incoming => Path.Combine(Root, ".incoming");
    public int Count { get { lock (_gate) return _byId.Count; } }
    public bool Has(string id) { lock (_gate) return Guid.TryParse(id, out var g) && _byId.ContainsKey(g.ToString()); }

    // ------------------------------------------------------------------ which app files belong to an order
    /// <summary>attachments/&lt;id&gt;/… and documents/orders/&lt;id&gt;/… are order files (cleaned path expected).</summary>
    public static bool IsOrderPath(string bucket, string cleanPath, out string id)
    {
        id = "";
        var parts = cleanPath.Split('/');
        if (bucket == "attachments" && parts.Length >= 2 && Guid.TryParse(parts[0], out _)) id = parts[0];
        else if (bucket == "documents" && parts.Length >= 3 && parts[0] == "orders" && Guid.TryParse(parts[1], out _)) id = parts[1];
        if (id.Length > 0) id = Guid.Parse(id).ToString();
        return id.Length > 0;
    }

    // ------------------------------------------------------------------ start
    /// <summary>Finds every order folder (by its hidden folder.json), wherever it is inside "Orders".</summary>
    public void Load()
    {
        lock (_gate)
        {
            _byId.Clear();
            foreach (var f in Directory.EnumerateFiles(Root, "folder.json", SearchOption.AllDirectories))
            {
                try
                {
                    var meta = Path.GetDirectoryName(f)!;
                    if (!Path.GetFileName(meta).Equals(Meta, StringComparison.OrdinalIgnoreCase)) continue;
                    var dir = Path.GetDirectoryName(meta)!;
                    if (dir.StartsWith(Incoming, StringComparison.OrdinalIgnoreCase)) continue;
                    var folder = JsonSerializer.Deserialize<Folder>(File.ReadAllText(f), Json);
                    if (folder == null || !Guid.TryParse(folder.Id, out _)) continue;
                    folder.Files = new Dictionary<string, string>(folder.Files ?? new(), StringComparer.OrdinalIgnoreCase);
                    folder.Info ??= new OrderInfo();
                    folder.Dir = dir;
                    if (_byId.TryGetValue(folder.Id, out var first)) { _log?.Write($"orders: {dir} is a copy of {first.Dir} (ignored)"); continue; }
                    _byId[folder.Id] = folder;
                }
                catch (Exception ex) { _log?.Write($"orders: could not read {f}: {ex.Message}"); }
            }
        }
    }

    /// <summary>Moves files saved by v0.3.0 (files\attachments\&lt;id&gt;, files\documents\orders\&lt;id&gt;) into the order folders.</summary>
    public int MigrateLegacy(string filesDir, Func<string, OrderInfo?> infoOf)
    {
        int moved = 0;
        var roots = new[] { ("attachments", Path.Combine(filesDir, "attachments")), ("documents", Path.Combine(filesDir, "documents", "orders")) };
        foreach (var (bucket, root) in roots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var orderDir in Directory.GetDirectories(root))
            {
                var id = Path.GetFileName(orderDir);
                if (!Guid.TryParse(id, out _)) continue;
                id = Guid.Parse(id).ToString();
                foreach (var file in Directory.GetFiles(orderDir, "*", SearchOption.AllDirectories))
                {
                    if (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    var rel = Path.GetRelativePath(bucket == "documents" ? Path.GetDirectoryName(root)! : root, file).Replace('\\', '/');
                    try
                    {
                        lock (_gate)
                        {
                            var folder = GetOrCreate(id, infoOf(id));
                            var key = bucket + "/" + rel;
                            if (folder.Files.TryGetValue(key, out var have) && File.Exists(Path.Combine(folder.Dir, have))) { File.Delete(file); continue; }
                            var name = NewName(folder, bucket, rel);
                            var target = Path.Combine(folder.Dir, name);
                            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                            File.Move(file, target, overwrite: true);
                            folder.Files[key] = name;
                            Save(folder);
                            moved++;
                        }
                    }
                    catch (Exception ex) { _log?.Write($"orders: could not move {file}: {ex.Message}"); }
                }
                try { if (!Directory.EnumerateFiles(orderDir, "*", SearchOption.AllDirectories).Any()) Directory.Delete(orderDir, true); } catch { }
            }
        }
        return moved;
    }

    // ------------------------------------------------------------------ files
    /// <summary>Full path of an order file, or null when it is not (yet) in an order folder.</summary>
    public string? Resolve(string bucket, string cleanPath)
    {
        if (!IsOrderPath(bucket, cleanPath, out var id)) return null;
        lock (_gate)
        {
            if (!_byId.TryGetValue(id, out var folder) || !folder.Files.TryGetValue(bucket + "/" + cleanPath, out var name)) return null;
            var full = Path.Combine(folder.Dir, name);
            return File.Exists(full) ? full : null;
        }
    }

    /// <summary>Saves an order file: received into a temporary file first, then moved into the order folder under its readable name.</summary>
    public async Task<(string Path, long Size)> PutAsync(string id, string bucket, string cleanPath, Stream body, long max, CancellationToken ct)
    {
        var tmp = Path.Combine(Incoming, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await Storage.WriteAtomicAsync(tmp, body, max, ct);
            long size = new FileInfo(tmp).Length;
            lock (_gate)
            {
                var folder = GetOrCreate(id, null);
                var key = bucket + "/" + cleanPath;
                if (!folder.Files.TryGetValue(key, out var name)) name = NewName(folder, bucket, cleanPath);
                var target = Path.Combine(folder.Dir, name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(tmp, target, overwrite: true);
                folder.Files[key] = name;
                Save(folder);
                WriteDetails(folder);
                return (target, size);
            }
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
    }

    public bool Delete(string bucket, string cleanPath)
    {
        if (!IsOrderPath(bucket, cleanPath, out var id)) return false;
        lock (_gate)
        {
            if (!_byId.TryGetValue(id, out var folder) || !folder.Files.Remove(bucket + "/" + cleanPath, out var name)) return false;
            try { File.Delete(Path.Combine(folder.Dir, name)); } catch { }
            Save(folder);
            WriteDetails(folder);
            return true;
        }
    }

    public sealed record FileItem(string Name, string Bucket, string Path, long Size, DateTime Modified);

    /// <summary>The files of an order, as stored in its folder (PDFs first).</summary>
    public List<FileItem> List(string id)
    {
        lock (_gate)
        {
            if (!Guid.TryParse(id, out var g) || !_byId.TryGetValue(g.ToString(), out var folder)) return new();
            var list = new List<FileItem>();
            foreach (var (key, name) in folder.Files)
            {
                var fi = new FileInfo(Path.Combine(folder.Dir, name));
                if (!fi.Exists) continue;
                var slash = key.IndexOf('/');
                list.Add(new FileItem(name, key[..slash], key[(slash + 1)..], fi.Length, fi.LastWriteTime));
            }
            return list.OrderBy(x => x.Bucket == "documents" ? 0 : 1).ThenBy(x => x.Modified).ToList();
        }
    }

    /// <summary>The folder of an order (relative to DataPath), or null.</summary>
    public string? FolderOf(string id)
    {
        lock (_gate) return _byId.TryGetValue(id, out var f) ? Path.GetRelativePath(Path.GetDirectoryName(Root)!, f.Dir) : null;
    }

    public int DeleteOrder(string id)
    {
        lock (_gate)
        {
            if (!_byId.Remove(id, out var folder)) return 0;
            int n = 0;
            try
            {
                if (Directory.Exists(folder.Dir))
                {
                    n = Directory.GetFiles(folder.Dir, "*", SearchOption.AllDirectories).Count(f => !f.Contains(Path.DirectorySeparatorChar + Meta + Path.DirectorySeparatorChar));
                    Directory.Delete(folder.Dir, true);
                }
                RemoveEmptyMonth(folder.Dir);
            }
            catch (Exception ex) { _log?.Write($"orders: could not delete {folder.Dir}: {ex.Message}"); }
            return n;
        }
    }

    // ------------------------------------------------------------------ names
    /// <summary>Updates what is known about an order; renames its folder and PDFs when the readable name changes.</summary>
    public void SetInfo(string id, OrderInfo info, bool create = true)
    {
        if (!Guid.TryParse(id, out var g)) return;
        id = g.ToString();
        lock (_gate)
        {
            if (!_byId.TryGetValue(id, out var folder))
            {
                if (!create) return;
                GetOrCreate(id, info);
                return;
            }
            bool changed = folder.Info.Merge(info);
            if (!changed) return;
            // the readable name changed (e.g. the Order Clerk gave the number): rename; a folder renamed by hand stays as it is otherwise
            var wanted = Path.Combine(Root, folder.Month, Label(folder.Info, id));
            if (!PathEquals(folder.Dir, wanted) && !Path.GetFileName(folder.Dir).StartsWith(Path.GetFileName(wanted) + " (", StringComparison.OrdinalIgnoreCase))
                Rename(folder, wanted);
            if (changed) { Save(folder); WriteDetails(folder); }
        }
    }

    private void Rename(Folder folder, string wanted)
    {
        var oldLabel = Path.GetFileName(folder.Dir);
        var newLabel = Path.GetFileName(wanted);
        var target = wanted;
        for (int i = 2; Directory.Exists(target) && !PathEquals(target, folder.Dir); i++) target = $"{wanted} ({i})";
        if (PathEquals(target, folder.Dir)) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (Directory.Exists(folder.Dir)) Directory.Move(folder.Dir, target);
            else Directory.CreateDirectory(target);
            var oldDir = folder.Dir;
            folder.Dir = target;
            RemoveEmptyMonth(oldDir);
        }
        catch (Exception ex)
        {
            _log?.Write($"orders: could not rename {folder.Dir} -> {target} ({ex.Message}); tried again next time");
            return;
        }
        // PDFs named after the order get the new name as well
        foreach (var key in folder.Files.Keys.ToList())
        {
            var name = folder.Files[key];
            if (name.Contains('\\') || name.Contains('/') || !name.StartsWith(oldLabel, StringComparison.OrdinalIgnoreCase)) continue;
            var renamed = newLabel + name[oldLabel.Length..];
            if (renamed.Equals(name, StringComparison.Ordinal)) continue;
            renamed = Unique(folder, renamed, except: name);
            try { File.Move(Path.Combine(folder.Dir, name), Path.Combine(folder.Dir, renamed)); folder.Files[key] = renamed; }
            catch (Exception ex) { _log?.Write($"orders: could not rename {name}: {ex.Message}"); }
        }
        Save(folder);
        WriteDetails(folder);
    }

    /// <summary>"4455 - Hasini Travels - HASINI TOURS - Kasun" (NEW until the Order Clerk gives the number).</summary>
    public static string Label(OrderInfo i, string id)
    {
        var parts = new List<string> { Part(i.OrderNumber, 20) is { Length: > 0 } n ? n : "NEW" };
        foreach (var (v, max) in new[] { (i.Customer, 50), (i.OrderName, 50), (i.Coordinator, 30) })
            if (Part(v, max) is { Length: > 0 } p) parts.Add(p);
        if (parts.Count == 1) parts.Add(id[..8]);
        return string.Join(" - ", parts);
    }

    /// <summary>Characters Windows does not allow in names are left out; spaces tidied; no dot / space at the end.</summary>
    public static string Part(string? s, int max)
    {
        var bad = Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' }).ToHashSet();
        var sb = new StringBuilder();
        foreach (var c in s ?? "") sb.Append(char.IsControl(c) || bad.Contains(c) ? ' ' : c);
        var t = Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        if (t.Length > max) t = t[..max];
        return t.TrimEnd('.', ' ').TrimStart(' ');
    }

    private Folder GetOrCreate(string id, OrderInfo? info)
    {
        if (_byId.TryGetValue(id, out var f)) { if (info != null && f.Info.Merge(info)) { Save(f); WriteDetails(f); } return f; }
        f = new Folder { Id = id, Info = new OrderInfo(), Created = DateTimeOffset.Now.ToString("o") };
        if (info != null) f.Info.Merge(info);
        f.Month = DateTimeOffset.TryParse(f.Info.OrderDate, out var d) ? d.ToLocalTime().ToString("yyyy-MM") : DateTime.Now.ToString("yyyy-MM");
        var dir = Path.Combine(Root, f.Month, Label(f.Info, id));
        var target = dir;
        for (int i = 2; Directory.Exists(target); i++) target = $"{dir} ({i})";
        Directory.CreateDirectory(target);
        f.Dir = target;
        _byId[id] = f;
        Save(f);
        WriteDetails(f);
        return f;
    }

    private static string NewName(Folder folder, string bucket, string cleanPath)
    {
        var parts = cleanPath.Split('/');
        var last = parts[^1];
        if (bucket == "attachments")
        {
            var name = HexPrefix.Replace(last, "");
            name = Part(name, 100);
            if (name.Length == 0) name = "attachment";
            // v0.4 payment slips: attachments/<id>/payments/P1001/<file> -> Payments\Payment 1001\<file>
            if (parts.Length >= 4 && parts[1] == "payments")
                return Unique(folder, Path.Combine("Payments", "Payment " + Part(parts[2].TrimStart('P', 'p'), 20), name));
            return Unique(folder, Path.Combine("Attachments", name));
        }
        var ext = Path.GetExtension(last);
        if (ext.Length == 0 || ext.Length > 8) ext = ".pdf";
        return Unique(folder, Path.GetFileName(folder.Dir) + ext.ToLowerInvariant());
    }

    /// <summary>"name.pdf", else "name (2).pdf", "name (3).pdf" …</summary>
    private static string Unique(Folder folder, string name, string? except = null)
    {
        var used = folder.Files.Values.Where(v => !v.Equals(except, StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dir = Path.GetDirectoryName(name) ?? "";
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        var candidate = name;
        for (int i = 2; used.Contains(candidate) || (File.Exists(Path.Combine(folder.Dir, candidate)) && !candidate.Equals(except, StringComparison.OrdinalIgnoreCase)); i++)
            candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
        return candidate;
    }

    // ------------------------------------------------------------------ folder.json and Order details.txt
    private void Save(Folder f)
    {
        var meta = Path.Combine(f.Dir, Meta);
        Directory.CreateDirectory(meta);
        Hide(meta);
        Storage.WriteAtomic(Path.Combine(meta, "folder.json"), JsonSerializer.SerializeToUtf8Bytes(f, Json));
    }

    private void WriteDetails(Folder f)
    {
        try
        {
            var i = f.Info;
            string Row(string k, string v) => v.Length > 0 ? $"{k,-16}{v}\r\n" : "";
            var sb = new StringBuilder("PromoSys order\r\n==============\r\n");
            sb.Append(Row("Order number:", i.OrderNumber.Length > 0 ? i.OrderNumber : "(not given yet)"));
            sb.Append(Row("Order name:", i.OrderName)).Append(Row("Customer:", i.Customer)).Append(Row("Customer no.:", i.CustomerNo));
            sb.Append(Row("Coordinator:", i.Coordinator)).Append(Row("Order type:", i.TypeName)).Append(Row("Delivery date:", DateText(i.DeliveryDate)));
            sb.Append(Row("Order date:", DateText(i.OrderDate))).Append(Row("Status:", i.Status)).Append(Row("Order id:", f.Id));
            if (i.History.Length > 0) sb.Append("\r\nPayments and approvals:\r\n").Append(i.History.Replace("\r\n", "\n").Replace("\n", "\r\n")).Append("\r\n");
            sb.Append("\r\nFiles in this folder:\r\n");
            foreach (var name in f.Files.Values.OrderBy(x => x.Contains('\\') || x.Contains('/') ? 1 : 0).ThenBy(x => x)) sb.Append("  ").Append(name).Append("\r\n");
            if (f.Files.Count == 0) sb.Append("  (none yet)\r\n");
            sb.Append($"\r\nUpdated {DateTime.Now:dd-MMM-yyyy HH:mm} by PromoSys Server.\r\n");
            Storage.WriteAtomic(Path.Combine(f.Dir, DetailsName), Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray());
        }
        catch (Exception ex) { _log?.Write($"orders: could not write details for {f.Id}: {ex.Message}"); }
    }

    private static string DateText(string s) => DateTimeOffset.TryParse(s, out var d) ? d.ToLocalTime().ToString("dd-MMM-yyyy") : s;

    private void RemoveEmptyMonth(string oldDir)
    {
        try
        {
            var month = Path.GetDirectoryName(oldDir)!;
            if (!PathEquals(month, Root) && Directory.Exists(month) && !Directory.EnumerateFileSystemEntries(month).Any()) Directory.Delete(month);
        }
        catch { }
    }

    private static bool PathEquals(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

    private static void Hide(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        try { File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden); } catch { }
    }
}
