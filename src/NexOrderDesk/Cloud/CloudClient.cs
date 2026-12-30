using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace NexOrderDesk.Cloud;

/// <summary>A problem talking to the PromoSys server, with a message that can be shown to the user.</summary>
public sealed class CloudException : Exception
{
    public CloudException(string message, bool offline = false, HttpStatusCode? status = null) : base(message)
    { IsOffline = offline; Status = status; }
    /// <summary>No connection (internet down / server not reachable).</summary>
    public bool IsOffline { get; }
    public HttpStatusCode? Status { get; }
}

/// <summary>Server address and public key, compiled into the app from Directory.Build.props (CloudUrl / CloudKey).</summary>
public static class CloudConfig
{
    private static readonly Assembly Asm = Assembly.GetEntryAssembly() ?? typeof(CloudConfig).Assembly;
    private static string Meta(string key) =>
        Asm.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value?.Trim() ?? "";

    /// <summary>e.g. https://xxxx.supabase.co (no trailing slash).</summary>
    public static string Url { get; } = Meta("CloudUrl").TrimEnd('/');
    /// <summary>Publishable (public) key. Safe to ship: every table is protected by row level security.</summary>
    public static string Key { get; } = Meta("CloudKey");
    public static bool IsConfigured => Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Key.Length > 10;
}

/// <summary>Access codes: one code per user, e.g. "K7QM-4XRT-9PWD" (Admin creates them).</summary>
public static class AccessCode
{
    /// <summary>Upper case, letters and digits only (dashes / spaces typed by the user are ignored).</summary>
    public static string Normalize(string? code) =>
        new string((code ?? "").ToUpperInvariant().Where(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9').ToArray());

    /// <summary>The sign-in e-mail that belongs to a code (same rule as the admin-users server function).</summary>
    public static string EmailFor(string code)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(code)));
        return "u" + Convert.ToHexString(hash).ToLowerInvariant()[..24] + "@codes.promosys.app";
    }

    /// <summary>"K7QM4XRT9PWD" -> "K7QM-4XRT-9PWD".</summary>
    public static string Format(string? code)
    {
        var n = Normalize(code);
        return string.Join("-", Enumerable.Range(0, (n.Length + 3) / 4).Select(i => n.Substring(i * 4, Math.Min(4, n.Length - i * 4))));
    }

    public static bool LooksValid(string? code) => Normalize(code).Length >= 8;
}

public sealed class CloudSession
{
    public string AccessToken { get; init; } = "";
    public string RefreshToken { get; init; } = "";
    public DateTimeOffset ExpiresAt { get; init; }
    public string UserId { get; init; } = "";
}

/// <summary>
/// Talks to the PromoSys server (Supabase): sign-in with an access code, database reads (REST), workflow functions
/// (RPC), file storage and the admin function. Plain HTTPS + JSON, no extra packages.
/// </summary>
public sealed class CloudClient
{
    public static CloudClient Instance { get; } = new(CloudConfig.Url, CloudConfig.Key);

    private readonly HttpClient _http;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public CloudClient(string url, string key, HttpMessageHandler? handler = null)
    {
        Url = url.TrimEnd('/'); Key = key;
        _http = handler == null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(60);
        _http.MaxResponseContentBufferSize = 96L * 1024 * 1024;     // v0.7.3 no single answer larger than 96 MB
    }

    public string Url { get; }
    public string Key { get; }
    public bool IsConfigured => Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Key.Length > 10;
    public CloudSession? Session { get; private set; }
    public bool IsSignedIn => Session != null;

    // ================================================================== sign in
    public async Task<CloudSession> SignInWithCodeAsync(string code, CancellationToken ct = default)
    {
        if (!IsConfigured) throw new CloudException("This build has no server address (CloudUrl / CloudKey in Directory.Build.props).");
        var body = new { email = AccessCode.EmailFor(code), password = AccessCode.Normalize(code) };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Url}/auth/v1/token?grant_type=password") { Content = JsonBody(body) };
        req.Headers.Add("apikey", Key);
        var json = await SendRawAsync(req, ct, isAuth: true).ConfigureAwait(false);
        Session = ParseSession(json);
        SessionChanged?.Invoke(Session);
        return Session;
    }

    /// <summary>
    /// 1.0.3 sign-in with a login name and a secret (users: their access code, Admins: their password). The login name gives the
    /// account's sign-in address (login_lookup); a code is tried as typed in capitals first, then exactly as typed.
    /// While the server is not updated yet (no login_lookup), a code still signs in the old way.
    /// </summary>
    public async Task<CloudSession> SignInWithNameAsync(string loginName, string secret, CancellationToken ct = default)
    {
        if (!IsConfigured) throw new CloudException("This build has no server address (CloudUrl / CloudKey in Directory.Build.props).");
        string email;
        try { email = JsonSerializer.Deserialize<string>(await AnonRpcAsync("login_lookup", new Dictionary<string, object?> { ["p_name"] = loginName.Trim() }, ct).ConfigureAwait(false)) ?? ""; }
        catch (CloudException ex) when (ex.Status is HttpStatusCode.NotFound && Core.LoginRules.LooksLikeCode(secret))
        { return await SignInWithCodeAsync(secret, ct).ConfigureAwait(false); }
        // 1.0.3 an access code has 12 letters / digits. 1.0.4 a password the person made can be anything (4 to 50 characters):
        // the code is tried first when it looks like one, then the password
        var tries = new List<string>();
        if (Core.LoginRules.LooksLikeCode(secret) && AccessCode.Normalize(secret).Length >= 12) tries.Add(AccessCode.Normalize(secret));
        if (secret.Length is >= Core.LoginRules.MinPassword and <= Core.LoginRules.MaxPassword) tries.Add(AuthPassword(secret));
        if (tries.Count == 0) tries.Add(secret);
        CloudException? last = null;
        foreach (var password in tries)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{Url}/auth/v1/token?grant_type=password") { Content = JsonBody(new { email, password }) };
            req.Headers.Add("apikey", Key);
            try
            {
                var json = await SendRawAsync(req, ct, isAuth: true).ConfigureAwait(false);
                Session = ParseSession(json);
                SessionChanged?.Invoke(Session);
                return Session;
            }
            catch (CloudException ex) when (!ex.IsOffline && ex.Status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized) { last = ex; }
        }
        throw new CloudException("The login name or the password / code is not right. Check both, or use \"Forgot password?\".", status: last?.Status);
    }

    /// <summary>1.0.3 what Supabase Auth keeps for a password people make themselves (any password; Auth needs 6 or more characters).
    /// The server function admin-users does the same (authPassword).</summary>
    public static string AuthPassword(string password) => $"PS1:{password}:promosys";

    /// <summary>1.0.3 the signed-in person sets their own password (after signing in with the access code).</summary>
    public async Task SetOwnPasswordAsync(string password, CancellationToken ct = default)
    {
        if (Session == null) throw new CloudException("Not signed in.");
        using var req = new HttpRequestMessage(HttpMethod.Put, $"{Url}/auth/v1/user") { Content = JsonBody(new { password = AuthPassword(password) }) };
        req.Headers.Add("apikey", Key);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Session.AccessToken);
        await SendRawAsync(req, ct, isAuth: true).ConfigureAwait(false);
    }

    /// <summary>A database function anyone may call (before signing in): login_lookup, request_login_help.</summary>
    public async Task<string> AnonRpcAsync(string fn, Dictionary<string, object?> args, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Url}/rest/v1/rpc/{fn}") { Content = JsonBody(args) };
        req.Headers.Add("apikey", Key);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return await SendRawAsync(req, ct).ConfigureAwait(false);
    }

    /// <summary>A server function without signing in (the Admin's password recovery).</summary>
    public async Task<JsonElement> AnonFunctionAsync(string name, object body, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Url}/functions/v1/{name}") { Content = JsonBody(body) };
        req.Headers.Add("apikey", Key);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        var json = await SendRawAsync(req, ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    public void SignOut() { Session = null; SessionChanged?.Invoke(null); }

    /// <summary>Raised after sign-in and every session renewal (the app remembers the newest refresh token), and with null at sign-out.</summary>
    public event Action<CloudSession?>? SessionChanged;

    /// <summary>Signs in again with a remembered refresh token (automatic sign-in).</summary>
    public async Task<CloudSession> ResumeAsync(string refreshToken, CancellationToken ct = default)
    {
        if (!IsConfigured) throw new CloudException("This build has no server address.");
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Url}/auth/v1/token?grant_type=refresh_token")
        { Content = JsonBody(new { refresh_token = refreshToken }) };
        req.Headers.Add("apikey", Key);
        var json = await SendRawAsync(req, ct, isAuth: true).ConfigureAwait(false);
        Session = ParseSession(json);
        SessionChanged?.Invoke(Session);
        return Session;
    }

    private static CloudSession ParseSession(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        long expiresIn = r.TryGetProperty("expires_in", out var e) && e.TryGetInt64(out var v) ? v : 3600;
        return new CloudSession
        {
            AccessToken = r.GetProperty("access_token").GetString() ?? "",
            RefreshToken = r.TryGetProperty("refresh_token", out var rt) ? rt.GetString() ?? "" : "",
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn),
            UserId = r.TryGetProperty("user", out var u) && u.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
        };
    }

    /// <summary>Renews the session shortly before it expires (sessions last about an hour).</summary>
    private async Task EnsureFreshAsync(CancellationToken ct)
    {
        var s = Session ?? throw new CloudException("Not signed in.");
        if (s.ExpiresAt - DateTimeOffset.UtcNow > TimeSpan.FromMinutes(2)) return;
        await _refreshLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            s = Session ?? throw new CloudException("Not signed in.");
            if (s.ExpiresAt - DateTimeOffset.UtcNow > TimeSpan.FromMinutes(2)) return;
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{Url}/auth/v1/token?grant_type=refresh_token")
            { Content = JsonBody(new { refresh_token = s.RefreshToken }) };
            req.Headers.Add("apikey", Key);
            var json = await SendRawAsync(req, ct, isAuth: true).ConfigureAwait(false);
            var n = ParseSession(json);
            Session = new CloudSession { AccessToken = n.AccessToken, RefreshToken = n.RefreshToken, ExpiresAt = n.ExpiresAt, UserId = s.UserId };
            SessionChanged?.Invoke(Session);
        }
        finally { _refreshLock.Release(); }
    }

    // ================================================================== database
    /// <summary>GET /rest/v1/{pathAndQuery}, e.g. "orders?select=*&amp;status=eq.approved".</summary>
    public async Task<T> GetAsync<T>(string pathAndQuery, CancellationToken ct = default)
    {
        pathAndQuery = Capped(pathAndQuery);
        var json = await SendAsync(HttpMethod.Get, $"{Url}/rest/v1/{pathAndQuery}", null, ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(json, Json) ?? throw new CloudException("The server sent an empty answer.");
    }

    /// <summary>v0.7.3 the most rows one list request returns (a query that needs more asks with its own limit / offset).</summary>
    public const int MaxRows = 1000;

    /// <summary>v0.7.3 every list request is capped: "limit=1000" is added when the query has no limit of its own.</summary>
    public static string Capped(string pathAndQuery)
    {
        if (pathAndQuery.Contains("limit=", StringComparison.Ordinal)) return pathAndQuery;
        return pathAndQuery + (pathAndQuery.Contains('?') ? "&" : "?") + "limit=" + MaxRows;
    }

    /// <summary>Calls a database function (POST /rest/v1/rpc/{fn}) with named arguments.</summary>
    public async Task<T> RpcAsync<T>(string fn, IDictionary<string, object?> args, CancellationToken ct = default)
    {
        var json = await SendAsync(HttpMethod.Post, $"{Url}/rest/v1/rpc/{fn}", JsonBody(args), ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(json, Json) ?? throw new CloudException("The server sent an empty answer.");
    }

    public async Task RpcAsync(string fn, IDictionary<string, object?> args, CancellationToken ct = default) =>
        await SendAsync(HttpMethod.Post, $"{Url}/rest/v1/rpc/{fn}", JsonBody(args), ct).ConfigureAwait(false);

    /// <summary>PATCH rows matching <paramref name="filter"/> (e.g. "id=eq.123") and return them.</summary>
    public async Task<List<T>> PatchAsync<T>(string table, string filter, object body, CancellationToken ct = default)
    {
        var json = await SendAsync(HttpMethod.Patch, $"{Url}/rest/v1/{table}?{filter}", JsonBody(body), ct, preferReturn: true).ConfigureAwait(false);
        return JsonSerializer.Deserialize<List<T>>(json, Json) ?? new List<T>();
    }

    /// <summary>INSERT one row and return it.</summary>
    public async Task<T?> InsertAsync<T>(string table, object body, CancellationToken ct = default)
    {
        var json = await SendAsync(HttpMethod.Post, $"{Url}/rest/v1/{table}", JsonBody(body), ct, preferReturn: true).ConfigureAwait(false);
        return (JsonSerializer.Deserialize<List<T>>(json, Json) ?? new List<T>()).FirstOrDefault();
    }

    /// <summary>INSERT or UPDATE (by primary key) one row and return it.</summary>
    public async Task<T?> UpsertAsync<T>(string table, object body, CancellationToken ct = default)
    {
        using var req = await AuthorizedAsync(HttpMethod.Post, $"{Url}/rest/v1/{table}", JsonBody(body), ct).ConfigureAwait(false);
        req.Headers.Add("Prefer", "resolution=merge-duplicates,return=representation");
        var json = await SendRawAsync(req, ct).ConfigureAwait(false);
        return (JsonSerializer.Deserialize<List<T>>(json, Json) ?? new List<T>()).FirstOrDefault();
    }

    /// <summary>DELETE rows matching <paramref name="filter"/>.</summary>
    public async Task DeleteAsync(string table, string filter, CancellationToken ct = default) =>
        await SendAsync(HttpMethod.Delete, $"{Url}/rest/v1/{table}?{filter}", null, ct).ConfigureAwait(false);

    // ================================================================== storage
    /// <summary>Uploads a file. With <paramref name="upsert"/> false an existing file is kept (and counts as success).</summary>
    public async Task UploadAsync(string bucket, string path, byte[] data, string contentType, bool upsert, CancellationToken ct = default)
    {
        var content = new ByteArrayContent(data);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        using var req = await AuthorizedAsync(HttpMethod.Post, $"{Url}/storage/v1/object/{bucket}/{EscapePath(path)}", content, ct).ConfigureAwait(false);
        req.Headers.Add("x-upsert", upsert ? "true" : "false");
        req.Headers.Add("cache-control", "max-age=31536000");
        try { await SendRawAsync(req, ct).ConfigureAwait(false); }
        catch (CloudException ex) when (!upsert && (ex.Status == HttpStatusCode.Conflict || ex.Message.Contains("exists", StringComparison.OrdinalIgnoreCase)
                                                    || ex.Message.Contains("Duplicate", StringComparison.OrdinalIgnoreCase)))
        { /* already there: same content (file names are content hashes or unique) */ }
    }

    public async Task<byte[]> DownloadAsync(string bucket, string path, CancellationToken ct = default)
    {
        using var req = await AuthorizedAsync(HttpMethod.Get, $"{Url}/storage/v1/object/authenticated/{bucket}/{EscapePath(path)}", null, ct).ConfigureAwait(false);
        HttpResponseMessage resp;
        try { resp = await _http.SendAsync(req, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        { throw Offline(); }
        using (resp)
        {
            if (!resp.IsSuccessStatusCode)
                throw new CloudException(resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.BadRequest
                    ? "The file was not found on the server." : $"Download failed ({(int)resp.StatusCode}).", status: resp.StatusCode);
            return await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Files under a folder of a bucket (recursive), with their sizes.</summary>
    public async Task<List<(string Path, long Size)>> ListObjectsAsync(string bucket, string prefix = "", CancellationToken ct = default)
    {
        var result = new List<(string, long)>();
        var folders = new Queue<string>(); folders.Enqueue(prefix.Trim('/'));
        while (folders.Count > 0)
        {
            var folder = folders.Dequeue();
            for (int offset = 0; ; offset += 1000)
            {
                var json = await SendAsync(HttpMethod.Post, $"{Url}/storage/v1/object/list/{bucket}",
                    JsonBody(new { prefix = folder, limit = 1000, offset, sortBy = new { column = "name", order = "asc" } }), ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                int n = 0;
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    n++;
                    var name = e.GetProperty("name").GetString() ?? "";
                    var full = folder.Length > 0 ? folder + "/" + name : name;
                    bool isFolder = !e.TryGetProperty("id", out var id) || id.ValueKind == JsonValueKind.Null;
                    if (isFolder) { folders.Enqueue(full); continue; }
                    long size = e.TryGetProperty("metadata", out var m) && m.ValueKind == JsonValueKind.Object && m.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var v) ? v : 0;
                    result.Add((full, size));
                }
                if (n < 1000) break;
            }
        }
        return result;
    }

    /// <summary>Deletes files from a bucket (Admin).</summary>
    public async Task DeleteObjectsAsync(string bucket, IEnumerable<string> paths, CancellationToken ct = default)
    {
        foreach (var chunk in paths.Chunk(100))
            await SendAsync(HttpMethod.Delete, $"{Url}/storage/v1/object/{bucket}", JsonBody(new { prefixes = chunk }), ct).ConfigureAwait(false);
    }

    private static string EscapePath(string path) => string.Join("/", path.Split('/').Select(Uri.EscapeDataString));

    // ================================================================== server functions (Edge Functions)
    public async Task<JsonElement> FunctionAsync(string name, object body, CancellationToken ct = default)
    {
        var json = await SendAsync(HttpMethod.Post, $"{Url}/functions/v1/{name}", JsonBody(body), ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    // ================================================================== plumbing
    private static StringContent JsonBody(object body) =>
        new(JsonSerializer.Serialize(body, body.GetType(), Json), Encoding.UTF8, "application/json");

    private async Task<HttpRequestMessage> AuthorizedAsync(HttpMethod method, string url, HttpContent? content, CancellationToken ct)
    {
        await EnsureFreshAsync(ct).ConfigureAwait(false);
        var req = new HttpRequestMessage(method, url) { Content = content };
        req.Headers.Add("apikey", Key);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Session!.AccessToken);
        return req;
    }

    private async Task<string> SendAsync(HttpMethod method, string url, HttpContent? content, CancellationToken ct, bool preferReturn = false)
    {
        using var req = await AuthorizedAsync(method, url, content, ct).ConfigureAwait(false);
        if (preferReturn) req.Headers.Add("Prefer", "return=representation");
        return await SendRawAsync(req, ct).ConfigureAwait(false);
    }

    private async Task<string> SendRawAsync(HttpRequestMessage req, CancellationToken ct, bool isAuth = false)
    {
        HttpResponseMessage resp;
        try { resp = await _http.SendAsync(req, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        { throw Offline(); }
        using (resp)
        {
            var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode) return text.Length == 0 ? "null" : text;
            throw new CloudException(ErrorMessage(text, resp.StatusCode, isAuth), status: resp.StatusCode);
        }
    }

    private static CloudException Offline() =>
        new("No connection to the PromoSys server. Check the internet connection and try again.", offline: true);

    /// <summary>Turns server error JSON into a short message for the user.</summary>
    public static string ErrorMessage(string body, HttpStatusCode status, bool isAuth = false)
    {
        string msg = "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            var r = doc.RootElement;
            if (r.ValueKind == JsonValueKind.Object)
                foreach (var key in new[] { "message", "msg", "error_description", "error" })
                    if (r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s)
                    { msg = s; break; }
        }
        catch (JsonException) { msg = body.Length > 200 ? body[..200] : body; }

        if (isAuth && (status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized ||
                       msg.Contains("invalid", StringComparison.OrdinalIgnoreCase)))
            return "This access code is not valid. Check the code or ask the Admin for a new one.";
        if (status == (HttpStatusCode)429) return "Too many attempts. Wait a minute and try again.";
        if (status == HttpStatusCode.Unauthorized || msg.Contains("JWT expired", StringComparison.OrdinalIgnoreCase))
            return "Your session has ended. Please sign in again.";
        if (msg.Contains("row-level security", StringComparison.OrdinalIgnoreCase) || status == HttpStatusCode.Forbidden && msg.Length == 0)
            return "Your account does not have permission for this.";
        return msg.Length > 0 ? msg : $"The server answered {(int)status}.";
    }
}
