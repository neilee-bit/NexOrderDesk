using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.StaticFiles;
using PromoSys.Server;

// ============================================================================================================
// PromoSys Server - the company storage server. Runs on an old office PC (Windows 10/11), started at boot by
// the task "PromoSys Server" (install-server.ps1). Every PromoSys app on the office network connects to
//   http://SERVER-IP:8765   with the key from server.json  (Admin → Company server in PromoSys).
// Usage:  PromoSysServer.exe [--config path\server.json] [--show-key]
// ============================================================================================================

var configPath = ServerConfig.DefaultPath;
for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--config") configPath = Path.GetFullPath(args[i + 1]);
var cfg = ServerConfig.Load(configPath);
if (args.Contains("--show-key")) { Console.WriteLine(cfg.ApiKey); return; }
if (!string.IsNullOrWhiteSpace(cfg.BackupPath) &&
    Path.GetFullPath(cfg.BackupPath).StartsWith(Path.GetFullPath(cfg.DataPath), StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("BackupPath must not be inside DataPath (use another disk). Change server.json.");
    Environment.Exit(2);
}

var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.3.0";
var log = new Log(cfg);
var store = new Storage(cfg, log);
try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.AboveNormal; } catch { }
log.Write($"PromoSys Server {version} starting - data {cfg.DataPath}, port {cfg.Port}, config {configPath}");
var sw = System.Diagnostics.Stopwatch.StartNew();
var (movedFiles, newFolders) = store.Prepare();
log.Write($"archive: {store.ArchiveCount} orders indexed, {store.Folders.Count} order folders in {store.Folders.Root}" +
          (movedFiles + newFolders > 0 ? $" ({movedFiles} files moved into order folders, {newFolders} folders made)" : "") + $" - {sw.ElapsedMilliseconds} ms");

var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k =>
{
    k.Listen(IPAddress.Any, cfg.Port);
    k.Limits.MaxRequestBodySize = (long)cfg.MaxFileMb * 1024 * 1024;
    k.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddSingleton(cfg);
builder.Services.AddSingleton(store);
builder.Services.AddSingleton(log);
builder.Services.AddSingleton<Backup>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Backup>());
var app = builder.Build();
var backup = app.Services.GetRequiredService<Backup>();
var types = new FileExtensionContentTypeProvider();
var started = DateTimeOffset.Now;
var keyBytes = Encoding.UTF8.GetBytes(cfg.ApiKey);
var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

// ---- every /api call needs the key (X-PromoSys-Key); the status page "/" shows no order data
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api"))
    {
        var given = Encoding.UTF8.GetBytes(ctx.Request.Headers["X-PromoSys-Key"].ToString());
        if (given.Length != keyBytes.Length || !CryptographicOperations.FixedTimeEquals(given, keyBytes))
        {
            ctx.Response.StatusCode = 401;
            await ctx.Response.WriteAsync("Wrong or missing server key.");
            return;
        }
    }
    try { await next(); }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        log.Write($"error {ctx.Request.Method} {ctx.Request.Path}: {ex.Message}");
        if (!ctx.Response.HasStarted) { ctx.Response.StatusCode = ex is InvalidDataException ? 413 : 500; await ctx.Response.WriteAsync(ex.Message); }
    }
});

object Status()
{
    var (free, total) = store.Disk();
    var (files, bytes) = store.FileStats();
    return new
    {
        ok = true, name = cfg.Name, version, machine = Environment.MachineName, dataPath = cfg.DataPath, ordersPath = store.Folders.Root,
        orderFolders = store.Folders.Count, macs = Macs(),
        freeBytes = free, totalBytes = total, files, fileBytes = bytes, archived = store.ArchiveCount,
        backupConfigured = backup.Configured, lastBackup = backup.LastRun, lastBackupResult = backup.LastResult,
        startedAt = started, time = DateTimeOffset.Now,
    };
}

app.MapGet("/api/ping", () => Results.Json(Status(), json));

// ---- files:  PUT / GET / HEAD / DELETE  /api/files/{bucket}/{path...}
//      order files (attachments/<id>/…, documents/orders/<id>/…) are kept in the readable order folders (OrderFolders)
app.MapPut("/api/files/{bucket}/{**path}", async (string bucket, string path, HttpRequest req, CancellationToken ct) =>
{
    var full = store.FilePath(bucket, path);
    if (full == null) return Results.BadRequest("Bad file name.");
    var clean = Storage.Clean(path)!;
    long max = (long)cfg.MaxFileMb * 1024 * 1024;
    if (OrderFolders.IsOrderPath(bucket, clean, out var orderId))
    {
        var (_, size) = await store.Folders.PutAsync(orderId, bucket, clean, req.Body, max, ct);
        if (File.Exists(full)) try { File.Delete(full); } catch { }            // an older copy in the v0.3.0 place
        return Results.Json(new { path = $"{bucket}/{clean}", size }, json);
    }
    await Storage.WriteAtomicAsync(full, req.Body, max, ct);
    return Results.Json(new { path = $"{bucket}/{clean}", size = new FileInfo(full).Length }, json);
});
app.MapMethods("/api/files/{bucket}/{**path}", new[] { "GET", "HEAD" }, (string bucket, string path) =>
{
    var full = store.FilePath(bucket, path);
    if (full == null) return Results.BadRequest("Bad file name.");
    full = store.Folders.Resolve(bucket, Storage.Clean(path)!) ?? full;
    if (!File.Exists(full)) return Results.NotFound();
    if (!types.TryGetContentType(full, out var type)) type = "application/octet-stream";
    return Results.File(full, type, enableRangeProcessing: true);
});
app.MapDelete("/api/files/{bucket}/{**path}", (string bucket, string path) =>
{
    var full = store.FilePath(bucket, path);
    if (full == null) return Results.BadRequest("Bad file name.");
    bool done = store.Folders.Delete(bucket, Storage.Clean(path)!);
    if (File.Exists(full)) { File.Delete(full); done = true; }
    if (done) log.Write($"deleted file {bucket}/{path}");
    return Results.Ok();
});

// ---- a deleted order: its PDFs, attachments and archive record
app.MapDelete("/api/orders/{id}", (string id) =>
{
    int n = store.DeleteOrder(id);
    log.Write($"deleted order {id}: {n} files");
    return Results.Json(new { removed = n }, json);
});

// ---- order details for the readable folder names, and the files of an order
app.MapPut("/api/orders/{id}/info", async (string id, HttpRequest req, CancellationToken ct) =>
{
    if (!Guid.TryParse(id, out _)) return Results.BadRequest("Bad order id.");
    var info = await JsonSerializer.DeserializeAsync<OrderInfo>(req.Body, ServerConfig.Json, ct);
    if (info == null) return Results.BadRequest("No details.");
    store.Folders.SetInfo(id, info);
    return Results.Json(new { folder = store.Folders.FolderOf(Guid.Parse(id).ToString()) }, json);
});
app.MapPost("/api/orders/info", async (HttpRequest req, CancellationToken ct) =>
{
    var list = await JsonSerializer.DeserializeAsync<Dictionary<string, OrderInfo>>(req.Body, ServerConfig.Json, ct) ?? new();
    int n = 0;
    foreach (var (id, info) in list) if (Guid.TryParse(id, out _) && info != null) { store.Folders.SetInfo(id, info); n++; }
    log.Write($"order details for {n} orders");
    return Results.Json(new { updated = n, folders = store.Folders.Count }, json);
});
app.MapGet("/api/orders/{id}/files", (string id) =>
    Results.Json(new { folder = Guid.TryParse(id, out var g) ? store.Folders.FolderOf(g.ToString()) : null, files = store.Folders.List(id) }, json));

// ---- archive (searchable order history)
app.MapPut("/api/archive/{id}", async (string id, HttpRequest req, CancellationToken ct) =>
{
    using var ms = new MemoryStream();
    await req.Body.CopyToAsync(ms, ct);
    return await store.SaveArchiveAsync(id, ms.ToArray(), ct) ? Results.Ok() : Results.BadRequest("Not an order record.");
});
app.MapGet("/api/archive/{id}", (string id) => store.ArchiveFile(id) is { } f ? Results.File(f, "application/json") : Results.NotFound());
app.MapDelete("/api/archive/{id}", (string id) => { store.DeleteArchive(id); return Results.Ok(); });
app.MapGet("/api/archive", (string? q, int? max) => Results.Json(store.Search(q ?? "", max ?? 300)));

// ---- backups: online data from the apps (daily), and the file backup to the second disk
app.MapPut("/api/backups/{name}", async (string name, HttpRequest req, CancellationToken ct) =>
{
    var clean = Storage.Clean(name);
    if (clean == null || clean.Contains('/') || !clean.EndsWith(".json")) return Results.BadRequest("Bad name.");
    var path = Path.Combine(store.BackupsDir, clean);
    await Storage.WriteAtomicAsync(path, req.Body, 512L * 1024 * 1024, ct);
    foreach (var old in Directory.GetFiles(store.BackupsDir, "promosys-*.json").OrderByDescending(x => x).Skip(90)) try { File.Delete(old); } catch { }
    return Results.Ok();
});
app.MapGet("/api/backups", () => Results.Json(new DirectoryInfo(store.BackupsDir).GetFiles("*.json")
    .OrderByDescending(f => f.Name).Select(f => new { name = f.Name, size = f.Length, time = f.LastWriteTime }), json));
app.MapPost("/api/backup/run", async (CancellationToken ct) => Results.Json(new { result = await backup.RunAsync(ct) }, json));

// ---- status page for the person looking after the server (no order data, no key)
app.MapGet("/", () =>
{
    var (free, total) = store.Disk();
    string Gb(long b) => (b / 1073741824.0).ToString("0.0") + " GB";
    var html = $$"""
        <!doctype html><html><head><meta charset="utf-8"><meta http-equiv="refresh" content="60"><title>PromoSys Server</title>
        <style>body{font-family:Segoe UI,Arial;background:#111;color:#eee;margin:40px}h1{color:#5bc236;margin:0 0 4px}
        .card{background:#1d1d1d;border-radius:10px;padding:16px 20px;margin:14px 0;max-width:640px}td{padding:4px 14px 4px 0}
        .muted{color:#999}</style></head><body>
        <h1>PromoSys Server</h1><div class="muted">{{cfg.Name}} · version {{version}} · running since {{started:dd MMM yyyy HH:mm}}</div>
        <div class="card"><table>
        <tr><td>Connect PromoSys to</td><td><b>http://{{string.Join(" or http://", LocalIps())}}:{{cfg.Port}}</b></td></tr>
        <tr><td>Data folder</td><td>{{WebUtility.HtmlEncode(cfg.DataPath)}}</td></tr>
        <tr><td>Order folders</td><td>{{store.Folders.Count}} in {{WebUtility.HtmlEncode(store.Folders.Root)}}</td></tr>
        <tr><td>Free disk space</td><td>{{Gb(free)}} of {{Gb(total)}}</td></tr>
        <tr><td>Orders in the archive</td><td>{{store.ArchiveCount}}</td></tr>
        <tr><td>Backup copy</td><td>{{(backup.Configured ? WebUtility.HtmlEncode(cfg.BackupPath) : "<span style='color:#f6c343'>not set - add BackupPath in server.json</span>")}}</td></tr>
        <tr><td>Last backup</td><td>{{WebUtility.HtmlEncode(backup.LastResult)}}</td></tr>
        </table></div><div class="muted">The page refreshes every minute.</div></body></html>
        """;
    return Results.Content(html, "text/html; charset=utf-8");
});

log.Write($"listening on http://{string.Join(", http://", LocalIps())}:{cfg.Port}");
app.Run();

// MAC addresses of the wired / wireless adapters: the apps keep them to wake this PC (Wake-on-LAN) when it is off
static List<string> Macs()
{
    try
    {
        return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is System.Net.NetworkInformation.NetworkInterfaceType.Ethernet
                        or System.Net.NetworkInformation.NetworkInterfaceType.GigabitEthernet or System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211
                     && n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
            .Select(n => string.Join("-", n.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))))
            .Where(m => m.Length == 17 && m != "00-00-00-00-00-00").Distinct().ToList();
    }
    catch { return new(); }
}

static IEnumerable<string> LocalIps()
{
    try
    {
        return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up &&
                        n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            .Select(a => a.Address.ToString()).Distinct().DefaultIfEmpty("localhost").ToList();
    }
    catch { return new[] { "localhost" }; }
}
