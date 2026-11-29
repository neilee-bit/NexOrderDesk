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

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct, bool allow404 = false)
    {
        HttpResponseMessage res;
        try { res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false); }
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
