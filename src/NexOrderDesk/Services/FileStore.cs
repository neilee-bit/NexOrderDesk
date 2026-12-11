using System.Net.Http;
using System.IO;
using System.Text.Json;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
namespace NexOrderDesk.Services;

/// <summary>Where order files are kept (set by the Admin for every PC).</summary>
public sealed class StorageConfig
{
    /// <summary>"server" = PromoSys Server on the storage PC (v0.3), "network" = shared folder (v0.2), "cloud" = online.</summary>
    public string Mode { get; set; } = "cloud";
    /// <summary>Shared folder for "network", e.g. \\192.168.1.20\PromoSys.</summary>
    public string Path { get; set; } = "";
    /// <summary>PromoSys Server address for "server", e.g. http://192.168.1.20:8765.</summary>
    public string Url { get; set; } = "";
    /// <summary>PromoSys Server key (PSK-…).</summary>
    public string Key { get; set; } = "";
    public bool IsNetwork => Mode == "network" && Path.Trim().Length > 2;
    public bool IsServer => Mode == "server" && Url.Trim().Length > 3 && Key.Trim().Length > 8;
}

/// <summary>
/// Order files - PDFs, pictures on sheets, advance / payment attachments - on the company storage (PromoSys Server or a
/// shared folder) when the Admin set it up, otherwise online. Files on the company storage are referenced as
/// "lan:&lt;bucket&gt;/&lt;path&gt;", online files by their plain path, so orders from before the switch keep working.
///
/// When the company storage cannot be reached, small files (up to 1 MB) go online so other PCs still see them; bigger files
/// wait in this PC's outbox (%LocalAppData%\PromoSys\outbox) and are sent automatically when the storage is back.
/// File names are unique (content hash or time + id), so two PCs never overwrite each other's files.
/// </summary>
public static class FileStore
{
    public const string LanPrefix = "lan:";
    private const int OnlineFallbackMax = 1024 * 1024;
    public static StorageConfig Config { get; private set; } = new();
    private static CompanyServer? _server;
    private static readonly SemaphoreSlim FlushGate = new(1, 1);

    /// <summary>Company storage set up (server or shared folder).</summary>
    public static bool UseCompany => Config.IsServer || Config.IsNetwork;
    public static bool UseServer => Config.IsServer;
    /// <summary>v0.2 name, kept for older call sites: the company storage is in use.</summary>
    public static bool UseNetwork => UseCompany;
    public static CompanyServer? Server => UseServer ? _server : null;
    public static string Root => Config.Path.Trim().TrimEnd('\\', '/');
    public static string Description => UseServer ? $"PromoSys Server {Config.Url}" : Config.IsNetwork ? Root : "online";

    /// <summary>Raised with a short message when a file could not reach the company storage.</summary>
    public static event Action<string>? Fallback;

    public static void Apply(StorageConfig c)
    {
        Config = c;
        _server?.Dispose();
        _server = c.IsServer ? new CompanyServer(c.Url, c.Key) : null;
    }

    public static StorageConfig Parse(JsonElement e)
    {
        try { return e.Deserialize<StorageConfig>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new(); }
        catch { return new(); }
    }

    public static bool IsLan(string? reference) => reference != null && reference.StartsWith(LanPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>"lan:documents/orders/x.pdf" → ("documents", "orders/x.pdf").</summary>
    public static (string Bucket, string Path) SplitLan(string reference, string defaultBucket)
    {
        var rel = reference[LanPrefix.Length..];
        int slash = rel.IndexOf('/');
        return slash > 0 ? (rel[..slash], rel[(slash + 1)..]) : (defaultBucket, rel);
    }

    /// <summary>File in the shared folder (v0.2 mode).</summary>
    public static string LocalPath(string bucket, string relPath) =>
        System.IO.Path.Combine(Root, "files", bucket, relPath.Replace('/', System.IO.Path.DirectorySeparatorChar));

    // ------------------------------------------------------------------ outbox (files waiting for the company storage)
    private static string OutboxDir => System.IO.Path.Combine(AppInfo.DataDir, "outbox");
    private static string OutboxPath(string bucket, string rel) =>
        System.IO.Path.Combine(OutboxDir, bucket, rel.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public static int OutboxCount
    {
        get { try { return Directory.Exists(OutboxDir) ? Directory.EnumerateFiles(OutboxDir, "*", SearchOption.AllDirectories).Count(f => !f.EndsWith(".tmp")) : 0; } catch { return 0; } }
    }

    /// <summary>Sends the files waiting in the outbox. Returns how many are still waiting.</summary>
    public static async Task<int> FlushOutboxAsync()
    {
        if (!UseCompany || !Directory.Exists(OutboxDir)) return OutboxCount;
        if (!await FlushGate.WaitAsync(0).ConfigureAwait(false)) return OutboxCount;
        try
        {
            foreach (var f in Directory.EnumerateFiles(OutboxDir, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".tmp")).ToList())
            {
                var rel = System.IO.Path.GetRelativePath(OutboxDir, f).Replace('\\', '/');
                int slash = rel.IndexOf('/');
                if (slash <= 0) continue;
                var bucket = rel[..slash]; var path = rel[(slash + 1)..];
                try
                {
                    var data = await File.ReadAllBytesAsync(f).ConfigureAwait(false);
                    if (bucket == "_info")
                    {
                        var id = System.IO.Path.GetFileNameWithoutExtension(path);
                        if (UseServer && System.Text.Json.JsonSerializer.Deserialize<ServerOrderInfo>(data) is { } info)
                            await _server!.PutOrderInfoAsync(id, info).ConfigureAwait(false);
                    }
                    else if (bucket == "_archive")
                    {
                        var id = System.IO.Path.GetFileNameWithoutExtension(path);
                        if (UseServer) await _server!.PutArchiveAsync(id, System.Text.Encoding.UTF8.GetString(data)).ConfigureAwait(false);
                        else OrderArchive.WriteSharedRecord(id, data);
                    }
                    else await WriteCompanyAsync(bucket, path, data, "application/octet-stream").ConfigureAwait(false);
                    File.Delete(f);
                }
                catch (CloudException ex) when (ex.IsOffline) { TryWakeServer(); break; }          // still unreachable: try again later
                catch (IOException) { break; }
                catch (UnauthorizedAccessException) { break; }
            }
        }
        finally { FlushGate.Release(); }
        return OutboxCount;
    }

    // ------------------------------------------------------------------ server state, order folders, Wake-on-LAN (v0.3.1)
    /// <summary>null = not checked yet / no server; true = answered at the last check.</summary>
    public static bool? ServerOnline { get; private set; }
    public static ServerStatus? LastStatus { get; private set; }
    private static DateTime _lastWake = DateTime.MinValue;
    private static string WakeFile => System.IO.Path.Combine(AppInfo.DataDir, "server-wake.txt");

    /// <summary>Pings the PromoSys Server (every minute from the main window); remembers its network adapters; wakes it when it does not answer.</summary>
    public static async Task<bool?> CheckServerAsync()
    {
        if (!UseServer || _server == null) { ServerOnline = null; return null; }
        try
        {
            var st = await _server.PingAsync().ConfigureAwait(false);
            LastStatus = st; ServerOnline = true;
            if (st.Macs.Count > 0) try { WriteAtomicText(WakeFile, Config.Url + "\n" + string.Join("\n", st.Macs)); } catch { }
        }
        catch (CloudException ex) when (ex.IsOffline) { ServerOnline = false; TryWakeServer(); }
        catch (CloudException) { ServerOnline = false; }
        return ServerOnline;
    }

    /// <summary>Sends Wake-on-LAN to the server PC (at most every 3 minutes) - it switches on when it was shut down or sleeps.</summary>
    public static void TryWakeServer()
    {
        if (!UseServer || DateTime.UtcNow - _lastWake < TimeSpan.FromMinutes(3)) return;
        _lastWake = DateTime.UtcNow;
        try
        {
            if (!File.Exists(WakeFile)) return;
            var lines = File.ReadAllLines(WakeFile);
            if (lines.Length < 2) return;
            CompanyServer.Wake(lines.Skip(1), Config.Url);
        }
        catch { }
    }

    /// <summary>Tells the server the order details, so its folder is named "4455 - Customer - Order name - Coordinator".
    /// Waits in the outbox when the server is off.</summary>
    public static async Task SendOrderInfoAsync(string orderId, ServerOrderInfo info)
    {
        if (!UseServer || _server == null || !Guid.TryParse(orderId, out _)) return;
        try { await _server.PutOrderInfoAsync(orderId, info).ConfigureAwait(false); }
        catch (CloudException ex) when (ex.IsOffline)
        {
            TryWakeServer();
            try { ToOutbox("_info", orderId + ".json", System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(info)); } catch { }
        }
        catch (CloudException) { }
    }

    /// <summary>Keeps a file / archive record on this PC until the company storage can be reached.</summary>
    internal static void ToOutbox(string bucket, string rel, byte[] data) => WriteAtomicAlways(OutboxPath(bucket, rel), data);

    // ------------------------------------------------------------------ test, save, load, delete
    /// <summary>Checks the company storage: the PromoSys Server (address + key) or the shared folder (read and write).</summary>
    public static async Task<(bool Ok, string Message)> TestAsync(StorageConfig c)
    {
        if (c.Mode == "server")
        {
            try
            {
                using var s = new CompanyServer(c.Url, c.Key);
                var st = await s.PingAsync().ConfigureAwait(false);
                if (st.Macs.Count > 0) try { WriteAtomicText(WakeFile, CompanyServer.NormalizeUrl(c.Url) + "\n" + string.Join("\n", st.Macs)); } catch { }
                return (true, $"Connected to PromoSys Server \"{st.Name}\" (version {st.Version}): {st.FreeBytes / 1073741824.0:0.0} GB free, " +
                              $"{st.Archived} orders in the archive" + (st.OrdersPath.Length > 0 ? $", {st.OrderFolders} order folders in {st.OrdersPath}. " : ". ") +
                              (st.BackupConfigured ? "Backup: " + st.LastBackupResult : "No backup disk set on the server yet."));
            }
            catch (CloudException ex) { return (false, ex.Message); }
            catch (Exception ex) { return (false, "The address is not valid: " + ex.Message); }
        }
        return await TestAsync(c.Path).ConfigureAwait(false);
    }

    /// <summary>True when the shared folder can be read and written.</summary>
    public static async Task<(bool Ok, string Message)> TestAsync(string path)
    {
        try
        {
            return await Task.Run(() =>
            {
                var root = path.Trim().TrimEnd('\\', '/');
                if (!Directory.Exists(root)) return (false, $"The folder {root} was not found or the server is not reachable.");
                Directory.CreateDirectory(System.IO.Path.Combine(root, "files"));
                var test = System.IO.Path.Combine(root, "files", $".write-test-{Environment.MachineName}-{Guid.NewGuid():N}.tmp");
                File.WriteAllText(test, "PromoSys");
                var back = File.ReadAllText(test);
                File.Delete(test);
                return back == "PromoSys" ? (true, "The company server folder works (read and write).") : (false, "The folder could not be read back.");
            }).ConfigureAwait(false);
        }
        catch (Exception ex) { return (false, "No access to the folder: " + ex.Message); }
    }

    private static async Task WriteCompanyAsync(string bucket, string rel, byte[] data, string contentType)
    {
        if (UseServer) await _server!.PutFileAsync(bucket, rel, data, contentType).ConfigureAwait(false);
        else
        {
            try { await Task.Run(() => WriteAtomic(LocalPath(bucket, rel), data)).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { throw new CloudException($"The company server folder ({Root}) is not reachable.", offline: true); }
        }
    }

    /// <summary>Saves a file; returns the reference to store with the order ("lan:…" on the company storage).</summary>
    public static async Task<string> SaveAsync(string bucket, string relPath, byte[] data, string contentType)
    {
        if (UseCompany)
        {
            try
            {
                await WriteCompanyAsync(bucket, relPath, data, contentType).ConfigureAwait(false);
                _ = CloudMirror.UploadAsync(bucket, relPath, data);          // v0.6.10 small copy for online-only PCs (90 days)
                return LanPrefix + bucket + "/" + relPath;
            }
            catch (Exception ex) when (ex is CloudException or IOException or HttpRequestException or TaskCanceledException or UnauthorizedAccessException)
            {
                // v0.6.14 any company-server problem (not reachable, slow, full, refused) falls back - it never stops an order
                AppLog.Write($"Company server could not store {bucket}/{relPath} ({data.Length / 1024} KB)", ex);
                TryWakeServer();
                if (data.Length <= OnlineFallbackMax && AppSession.IsOnline)
                {
                    Fallback?.Invoke("The company server was not reachable - a small file was saved online instead (Admin can move it later).");
                }
                else
                {
                    ToOutbox(bucket, relPath, data);
                    _ = CloudMirror.UploadAsync(bucket, relPath, data);      // others see the small copy meanwhile
                    Fallback?.Invoke($"The company server was not reachable - the file waits on this PC and is sent automatically ({OutboxCount} waiting).");
                    return LanPrefix + bucket + "/" + relPath;
                }
            }
        }
        await CloudClient.Instance.UploadAsync(bucket, relPath, data, contentType, upsert: false).ConfigureAwait(false);
        return relPath;
    }

    /// <summary>A file on the company storage, or null (not there / not reachable). Files still in this PC's outbox count too.</summary>
    public static async Task<byte[]?> TryLoadCompanyAsync(string bucket, string rel)
    {
        var ob = OutboxPath(bucket, rel);
        try { if (File.Exists(ob)) return await File.ReadAllBytesAsync(ob).ConfigureAwait(false); } catch { }
        if (!UseCompany) return null;
        try
        {
            if (UseServer) return await _server!.GetFileAsync(bucket, rel).ConfigureAwait(false);
            var p = LocalPath(bucket, rel);
            return File.Exists(p) ? await File.ReadAllBytesAsync(p).ConfigureAwait(false) : null;
        }
        catch (Exception ex) when (ex is CloudException or IOException or UnauthorizedAccessException) { return null; }
    }

    // ------------------------------------------------------------------ v0.4 local read cache
    // Stored files never change under the same reference (every upload gets a new name), so a copy on this PC can be
    // reused: old PDFs, payment slips and attachments open at once the second time. Kept below ~400 MB (oldest out first).
    private static string CacheDir => System.IO.Path.Combine(AppInfo.DataDir, "cache");
    private const long CacheMax = 400L * 1024 * 1024;
    private static int _cacheWrites;

    private static string CachePath(string bucket, string reference)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(bucket + "|" + reference)));
        return System.IO.Path.Combine(CacheDir, hash[..2], hash + System.IO.Path.GetExtension(reference.Split('?')[0]));
    }

    private static void ToCache(string file, byte[] data)
    {
        try
        {
            if (data.Length > 50 * 1024 * 1024) return;
            WriteAtomic(file, data);
            if (++_cacheWrites % 25 != 1) return;
            var files = new DirectoryInfo(CacheDir).EnumerateFiles("*", SearchOption.AllDirectories).OrderByDescending(f => f.LastAccessTimeUtc).ToList();
            long total = 0;
            foreach (var f in files) { total += f.Length; if (total > CacheMax) try { f.Delete(); } catch { } }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Reads a file by its reference (company storage or online) - from this PC's cache when it was opened before.</summary>
    public static async Task<byte[]> LoadAsync(string bucket, string reference)
    {
        var cached = CachePath(bucket, reference);
        try
        {
            if (File.Exists(cached))
            {
                File.SetLastAccessTimeUtc(cached, DateTime.UtcNow);
                return await File.ReadAllBytesAsync(cached).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        // v0.6.10 a company file on a PC that cannot reach the company server: the small cloud copy (kept 90 days)
        if (IsLan(reference) && (!UseCompany || UseServer && ServerOnline == false) && await MirrorAsync(bucket, reference).ConfigureAwait(false) is { } early)
            return early;
        byte[] data;
        try { data = await LoadUncachedAsync(bucket, reference).ConfigureAwait(false); }
        catch (CloudException) when (IsLan(reference))
        {
            if (await MirrorAsync(bucket, reference).ConfigureAwait(false) is { } copy) return copy;
            throw;
        }
        ToCache(cached, data);
        return data;
    }

    /// <summary>The small cloud copy of a company file (cached apart from the full file, so the full one is still read when the
    /// company server is reachable again).</summary>
    private static async Task<byte[]?> MirrorAsync(string bucket, string reference)
    {
        var (b, rel) = SplitLan(reference, bucket);
        var cached = CachePath(b, CloudMirror.Prefix + rel);
        try { if (File.Exists(cached)) return await File.ReadAllBytesAsync(cached).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var data = await CloudMirror.TryDownloadAsync(b, rel).ConfigureAwait(false);
        if (data != null) ToCache(cached, data);
        return data;
    }

    private static async Task<byte[]> LoadUncachedAsync(string bucket, string reference)
    {
        if (IsLan(reference))
        {
            var (b, rel) = SplitLan(reference, bucket);
            var ob = OutboxPath(b, rel);
            if (File.Exists(ob)) return await File.ReadAllBytesAsync(ob).ConfigureAwait(false);
            if (!UseCompany) throw new CloudException("This file is on the company server, which is not set up on this PC (Admin → Company server).");
            if (UseServer)
            {
                var data = await _server!.GetFileAsync(b, rel).ConfigureAwait(false);
                return data ?? throw new CloudException("The file was not found on the company server (it may still be waiting on the PC that saved it).");
            }
            try { return await File.ReadAllBytesAsync(LocalPath(b, rel)).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { throw new CloudException($"The company server is not reachable ({Root}). Connect to the company network and try again.", offline: true); }
        }
        return await CloudClient.Instance.DownloadAsync(bucket, reference).ConfigureAwait(false);
    }

    /// <summary>Removes a stored file (Admin deleting an order). Missing files are fine.</summary>
    public static async Task DeleteAsync(string bucket, string reference)
    {
        try { File.Delete(CachePath(bucket, reference)); } catch { }
        if (IsLan(reference))
        {
            var (b, rel) = SplitLan(reference, bucket);
            try { File.Delete(OutboxPath(b, rel)); } catch { }
            if (UseServer) await _server!.DeleteFileAsync(b, rel).ConfigureAwait(false);
            else if (UseCompany) { try { File.Delete(LocalPath(b, rel)); } catch (IOException) { } }
            return;
        }
        await CloudClient.Instance.DeleteObjectsAsync(bucket, new[] { reference }).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ helpers
    /// <summary>Writes to a temporary name first and then renames, so other PCs never read a half-written file.</summary>
    public static void WriteAtomic(string path, byte[] data)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        try { if (File.Exists(path) && new FileInfo(path).Length == data.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(data)) return; }      // same content already there
        catch (IOException) { }
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, overwrite: true);
    }

    public static void WriteAtomicText(string path, string text) =>
        WriteAtomicAlways(path, System.Text.Encoding.UTF8.GetBytes(text));

    /// <summary>Like WriteAtomic but always replaces (records that change).</summary>
    public static void WriteAtomicAlways(string path, byte[] data)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, overwrite: true);
    }
}
