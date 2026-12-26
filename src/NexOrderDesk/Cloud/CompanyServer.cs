using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
namespace NexOrderDesk.Cloud;

/// <summary>Status of the PromoSys Server (GET /api/ping).</summary>
public sealed class ServerStatus
{
    public bool Ok { get; set; }
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Machine { get; set; } = "";
    public string DataPath { get; set; } = "";
    public long FreeBytes { get; set; }
    public long TotalBytes { get; set; }
    public long Files { get; set; }
    public long FileBytes { get; set; }
    public int Archived { get; set; }
    public bool BackupConfigured { get; set; }
    public DateTimeOffset? LastBackup { get; set; }
    public string LastBackupResult { get; set; } = "";
    /// <summary>v0.3.1: where the readable order folders are, how many, and the network adapters (to wake the PC).</summary>
    public string OrdersPath { get; set; } = "";
    public int OrderFolders { get; set; }
    public List<string> Macs { get; set; } = new();
}

/// <summary>Details the server uses to name an order's folder ("4455 - Customer - Order name - Coordinator").</summary>
public sealed class ServerOrderInfo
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
    /// <summary>v0.4: payments and approvals (lines), kept in "Order details.txt" on the server.</summary>
    public string History { get; set; } = "";
}

/// <summary>A file in an order's folder on the server.</summary>
public sealed class ServerFile
{
    public string Name { get; set; } = "";
    public string Bucket { get; set; } = "";
    public string Path { get; set; } = "";
    public long Size { get; set; }
    public DateTime Modified { get; set; }
    public string FileName => System.IO.Path.GetFileName(Name.Replace('\\', '/').Replace('/', System.IO.Path.DirectorySeparatorChar));
    public string SizeText => Size >= 1048576 ? $"{Size / 1048576.0:0.0} MB" : $"{Math.Max(1, Size / 1024)} KB";
    public string Kind => Bucket == "documents" ? "Order PDF" : "Attachment";
}

public sealed class ServerFolder
{
    public string? Folder { get; set; }
    public List<ServerFile> Files { get; set; } = new();
}

/// <summary>
/// Client for the PromoSys Server on the storage PC (http://SERVER-IP:8765, key "PSK-…"). Files, the order archive and backups.
/// Every call fails fast (a few seconds) when the server cannot be reached, so the app can keep the file in its outbox.
/// </summary>
public sealed class CompanyServer : IDisposable
{
    private readonly HttpClient _http;
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public CompanyServer(string url, string key, HttpMessageHandler? handler = null)
    {
        Url = NormalizeUrl(url);
        _http = handler != null ? new HttpClient(handler) : new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(4) });
        _http.BaseAddress = new Uri(Url + "/");
        _http.Timeout = TimeSpan.FromMinutes(5);
        _http.DefaultRequestHeaders.Add("X-PromoSys-Key", key.Trim());
    }

    public string Url { get; }

    /// <summary>"192.168.1.20" → "http://192.168.1.20:8765".</summary>
    public static string NormalizeUrl(string url)
    {
        url = (url ?? "").Trim().TrimEnd('/');
        if (url.Length == 0) return "";
        if (!url.Contains("://")) url = "http://" + url;
        var u = new UriBuilder(url);
        if (u.Port is 80 or -1 && !url.Contains(":" + u.Port)) u.Port = 8765;
        return u.Uri.GetLeftPart(UriPartial.Authority);
    }

    private static string Esc(string path) => string.Join("/", path.Split('/').Select(Uri.EscapeDataString));

    private static CloudException Unreachable(string url) =>
        new($"The company server ({url}) is not reachable. Check that the storage PC is on and connected to the office network.", offline: true);

    /// <summary>
    /// 1.0.1 how long one call may take: a ping 5 s, reading a file 45 s, everything else (uploads, backups) 5 minutes. A server
    /// that accepts the connection but does not answer used to hold a call for 5 minutes.
    /// </summary>
    internal static TimeSpan LimitFor(HttpRequestMessage req) =>
        req.RequestUri?.OriginalString.StartsWith("api/ping") == true ? TimeSpan.FromSeconds(5)
        : req.Method == HttpMethod.Get ? TimeSpan.FromSeconds(45) : TimeSpan.FromMinutes(5);

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct, bool allow404 = false)
    {
        HttpResponseMessage res;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(LimitFor(req));
        try { res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { throw Unreachable(Url); }
        if (res.IsSuccessStatusCode || (allow404 && res.StatusCode == HttpStatusCode.NotFound)) return res;
        var text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        res.Dispose();
        throw res.StatusCode == HttpStatusCode.Unauthorized
            ? new CloudException("The company server refused the key. Enter the key shown on the server PC (Admin → Company server).", status: res.StatusCode)
            : new CloudException($"Company server: {(int)res.StatusCode} {text}".Trim(), status: res.StatusCode);
    }

    public async Task<ServerStatus> PingAsync(CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Get, "api/ping"), ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<ServerStatus>(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false), Json) ?? new ServerStatus();
    }

    // ------------------------------------------------------------------ files
    public async Task PutFileAsync(string bucket, string path, byte[] data, string contentType, CancellationToken ct = default)
    {
        var content = new ByteArrayContent(data);
        content.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrEmpty(contentType) ? "application/octet-stream" : contentType);
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Put, $"api/files/{bucket}/{Esc(path)}") { Content = content }, ct).ConfigureAwait(false);
    }

    /// <summary>The file, or null when the server does not have it.</summary>
    public async Task<byte[]?> GetFileAsync(string bucket, string path, CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"api/files/{bucket}/{Esc(path)}"), ct, allow404: true).ConfigureAwait(false);
        if (res.StatusCode == HttpStatusCode.NotFound) return null;
        return await res.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteFileAsync(string bucket, string path, CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"api/files/{bucket}/{Esc(path)}"), ct).ConfigureAwait(false);
    }

    /// <summary>Removes the PDFs, attachments and archive record of a deleted order.</summary>
    public async Task DeleteOrderAsync(string orderId, CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"api/orders/{Uri.EscapeDataString(orderId)}"), ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ order folders (v0.3.1)
    /// <summary>Order details for the readable folder name on the server (an older server answers 404: ignored).</summary>
    public async Task PutOrderInfoAsync(string orderId, ServerOrderInfo info, CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Put, $"api/orders/{Uri.EscapeDataString(orderId)}/info")
        { Content = new StringContent(JsonSerializer.Serialize(info), Encoding.UTF8, "application/json") }, ct, allow404: true).ConfigureAwait(false);
    }

    /// <summary>Details of many orders at once (Admin: name every order folder); returns how many the server took.</summary>
    public async Task<int> PutOrderInfosAsync(Dictionary<string, ServerOrderInfo> infos, CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Post, "api/orders/info")
        { Content = new StringContent(JsonSerializer.Serialize(infos), Encoding.UTF8, "application/json") }, ct, allow404: true).ConfigureAwait(false);
        if (res.StatusCode == HttpStatusCode.NotFound) throw new CloudException("The company server is an older version - install PromoSys Server 0.3.1 or newer on the server PC.");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return doc.RootElement.TryGetProperty("updated", out var u) ? u.GetInt32() : 0;
    }

    /// <summary>The files in an order's folder on the server (empty for an older server).</summary>
    public async Task<ServerFolder> OrderFilesAsync(string orderId, CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"api/orders/{Uri.EscapeDataString(orderId)}/files"), ct, allow404: true).ConfigureAwait(false);
        if (res.StatusCode == HttpStatusCode.NotFound) return new ServerFolder();
        return JsonSerializer.Deserialize<ServerFolder>(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false), Json) ?? new ServerFolder();
    }

    // ------------------------------------------------------------------ Wake-on-LAN
    /// <summary>The "magic packet" that switches on a PC with this network adapter (6 x FF, then the MAC 16 times).</summary>
    public static byte[]? MagicPacket(string mac)
    {
        var hex = new string((mac ?? "").Where(Uri.IsHexDigit).ToArray());
        if (hex.Length != 12) return null;
        var m = Enumerable.Range(0, 6).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
        var packet = new byte[102];
        for (int i = 0; i < 6; i++) packet[i] = 0xFF;
        for (int r = 0; r < 16; r++) Array.Copy(m, 0, packet, 6 + r * 6, 6);
        return packet;
    }

    /// <summary>Sends the magic packet to the whole office network (and the server's subnet) on ports 7 and 9.</summary>
    public static int Wake(IEnumerable<string> macs, string serverUrl)
    {
        int sent = 0;
        var targets = new List<IPAddress> { IPAddress.Broadcast };
        try
        {
            var host = new Uri(NormalizeUrl(serverUrl)).Host;
            if (IPAddress.TryParse(host, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            {
                var b = ip.GetAddressBytes(); b[3] = 255;
                targets.Add(new IPAddress(b));
            }
        }
        catch { }
        using var udp = new System.Net.Sockets.UdpClient { EnableBroadcast = true };
        foreach (var mac in macs)
        {
            if (MagicPacket(mac) is not { } p) continue;
            foreach (var t in targets)
                foreach (var port in new[] { 9, 7 })
                    try { udp.Send(p, p.Length, new IPEndPoint(t, port)); sent++; } catch { }
        }
        return sent;
    }

    // ------------------------------------------------------------------ archive
    public async Task PutArchiveAsync(string id, string recordJson, CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Put, $"api/archive/{Uri.EscapeDataString(id)}")
        { Content = new StringContent(recordJson, Encoding.UTF8, "application/json") }, ct).ConfigureAwait(false);
    }

    /// <summary>The full record (Entry + Sheet), or null.</summary>
    public async Task<string?> GetArchiveAsync(string id, CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"api/archive/{Uri.EscapeDataString(id)}"), ct, allow404: true).ConfigureAwait(false);
        return res.StatusCode == HttpStatusCode.NotFound ? null : await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Order entries (number, name, customer, …) matching every word; newest first.</summary>
    public async Task<List<JsonElement>> SearchArchiveAsync(string q, int max = 300, CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"api/archive?q={Uri.EscapeDataString(q)}&max={max}"), ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<List<JsonElement>>(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) ?? new();
    }

    public async Task DeleteArchiveAsync(string id, CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"api/archive/{Uri.EscapeDataString(id)}"), ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ backups
    public async Task PutBackupAsync(string name, string json, CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Put, $"api/backups/{Uri.EscapeDataString(name)}")
        { Content = new StringContent(json, Encoding.UTF8, "application/json") }, ct).ConfigureAwait(false);
    }

    public async Task<List<JsonElement>> BackupsAsync(CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Get, "api/backups"), ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<List<JsonElement>>(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) ?? new();
    }

    /// <summary>Runs the file backup to the server's backup disk now; returns its result line.</summary>
    public async Task<string> RunBackupAsync(CancellationToken ct = default)
    {
        using var res = await SendAsync(new HttpRequestMessage(HttpMethod.Post, "api/backup/run"), ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return doc.RootElement.TryGetProperty("result", out var r) ? r.GetString() ?? "" : "";
    }

    public void Dispose() => _http.Dispose();
}
