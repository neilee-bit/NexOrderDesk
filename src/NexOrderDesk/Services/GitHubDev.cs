using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NexOrderDesk.Core;
namespace NexOrderDesk.Services;

/// <summary>A GitHub Actions run (build / release) of the AI developer's work.</summary>
public sealed record DevRun(long Id, string Name, string Branch, string Status, string Conclusion, string Url, DateTimeOffset Created)
{
    public bool IsDone => Status == "completed";
    public bool IsOk => Conclusion == "success";
    public string Text => IsDone ? (IsOk ? "✔ passed" : "✖ " + Conclusion) : "… " + Status.Replace('_', ' ');
}

/// <summary>A published PromoSys version.</summary>
public sealed record DevRelease(string Tag, string Name, bool Draft, bool PreRelease, DateTimeOffset Published, string Url, string TargetCommitish)
{
    public string Version => Tag.StartsWith(AppInfo.UpdateTagPrefix) ? Tag[AppInfo.UpdateTagPrefix.Length..] : Tag;
}

/// <summary>
/// The GitHub side of the AI developer: reads the source code (a snapshot of the branch is downloaded once and searched on
/// this PC), commits approved changes on a new branch, starts the cloud build (with its self-test), merges / deletes branches
/// and starts releases. Uses the Admin's own GitHub token.
/// </summary>
public sealed class GitHubDev
{
    private readonly HttpClient _http;
    public string Owner { get; }
    public string Repo { get; }

    public GitHubDev(string token, string repository)
    {
        var parts = repository.Split('/', 2);
        if (parts.Length != 2) throw new ArgumentException("Repository must look like owner/name.");
        Owner = parts[0]; Repo = parts[1];
        _http = new HttpClient { BaseAddress = new Uri("https://api.github.com/"), Timeout = TimeSpan.FromMinutes(3) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("PromoSys-AI-Developer");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        _http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private string R(string path) => $"repos/{Owner}/{Repo}/{path}";

    private async Task<JsonNode?> SendAsync(HttpMethod method, string url, object? body = null, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(method, url);
        if (body != null) req.Content = new StringContent(body is JsonNode n ? n.ToJsonString() : JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        var text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
        {
            string msg = text;
            try { msg = JsonNode.Parse(text)?["message"]?.GetValue<string>() ?? text; } catch { }
            throw new InvalidOperationException($"GitHub: {(int)res.StatusCode} {msg}");
        }
        return text.Length == 0 ? null : JsonNode.Parse(text);
    }

    public async Task<string> BranchShaAsync(string branch, CancellationToken ct = default) =>
        (await SendAsync(HttpMethod.Get, R($"git/ref/heads/{branch}"), null, ct))!["object"]!["sha"]!.GetValue<string>();

    // ------------------------------------------------------------------ source snapshot (download once, search locally)
    /// <summary>Downloads the branch as a zip into %LocalAppData%\PromoSys\agent\src\&lt;commit&gt; (once per commit).
    /// Returns the folder with the source.</summary>
    public async Task<string> SnapshotAsync(string branch, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var sha = await BranchShaAsync(branch, ct).ConfigureAwait(false);
        var root = Path.Combine(AppInfo.DataDir, "agent", "src");
        var dir = Path.Combine(root, sha[..12]);
        if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any()) return SourceRoot(dir);
        progress?.Report("Downloading the source code…");
        using var res = await _http.GetAsync(R($"zipball/{sha}"), ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
        var zip = Path.Combine(root, sha[..12] + ".zip");
        Directory.CreateDirectory(root);
        await using (var fs = File.Create(zip)) await res.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
        ZipFile.ExtractToDirectory(zip, dir, overwriteFiles: true);
        File.Delete(zip);
        foreach (var old in Directory.GetDirectories(root).Where(d => !d.EndsWith(sha[..12])).OrderByDescending(Directory.GetCreationTime).Skip(2))
            try { Directory.Delete(old, true); } catch { }
        return SourceRoot(dir);
    }

    private static string SourceRoot(string dir) => Directory.GetDirectories(dir).FirstOrDefault() ?? dir;   // zip has one top folder

    // ------------------------------------------------------------------ commit approved changes on a new branch
    /// <summary>Creates <paramref name="newBranch"/> from <paramref name="baseBranch"/> with the changed / deleted files.
    /// Returns the commit sha.</summary>
    public async Task<string> CommitAsync(string baseBranch, string newBranch, IReadOnlyDictionary<string, string?> files, string message, CancellationToken ct = default)
    {
        var baseSha = await BranchShaAsync(baseBranch, ct).ConfigureAwait(false);
        var baseCommit = await SendAsync(HttpMethod.Get, R($"git/commits/{baseSha}"), null, ct).ConfigureAwait(false);
        var baseTree = baseCommit!["tree"]!["sha"]!.GetValue<string>();
        var tree = new JsonArray();
        foreach (var (path, content) in files)
        {
            if (content == null) { tree.Add(new JsonObject { ["path"] = path, ["mode"] = "100644", ["type"] = "blob", ["sha"] = null }); continue; }
            var blob = await SendAsync(HttpMethod.Post, R("git/blobs"), new { content, encoding = "utf-8" }, ct).ConfigureAwait(false);
            tree.Add(new JsonObject { ["path"] = path, ["mode"] = "100644", ["type"] = "blob", ["sha"] = blob!["sha"]!.GetValue<string>() });
        }
        var newTree = await SendAsync(HttpMethod.Post, R("git/trees"), new JsonObject { ["base_tree"] = baseTree, ["tree"] = tree }, ct).ConfigureAwait(false);
        var commit = await SendAsync(HttpMethod.Post, R("git/commits"), new JsonObject
        {
            ["message"] = message, ["tree"] = newTree!["sha"]!.GetValue<string>(), ["parents"] = new JsonArray(baseSha),
        }, ct).ConfigureAwait(false);
        var sha = commit!["sha"]!.GetValue<string>();
        await SendAsync(HttpMethod.Post, R("git/refs"), new { @ref = "refs/heads/" + newBranch, sha }, ct).ConfigureAwait(false);
        return sha;
    }

    /// <summary>Keep: merges the branch into the main PromoSys branch.</summary>
    public Task MergeAsync(string baseBranch, string branch, string message, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, R("merges"), new { @base = baseBranch, head = branch, commit_message = message }, ct);

    /// <summary>Reject: deletes the branch (nothing was published).</summary>
    public Task DeleteBranchAsync(string branch, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, R($"git/refs/heads/{branch}"), null, ct);

    public async Task<List<string>> BranchesAsync(string prefix, CancellationToken ct = default)
    {
        var a = await SendAsync(HttpMethod.Get, R($"git/matching-refs/heads/{prefix}"), null, ct).ConfigureAwait(false);
        return a!.AsArray().Select(n => n!["ref"]!.GetValue<string>()["refs/heads/".Length..]).ToList();
    }

    // ------------------------------------------------------------------ builds and releases (GitHub Actions)
    public Task DispatchAsync(string workflowFile, string gitRef, Dictionary<string, string>? inputs = null, CancellationToken ct = default)
    {
        var body = new JsonObject { ["ref"] = gitRef };
        if (inputs != null) { var o = new JsonObject(); foreach (var (k, v) in inputs) o[k] = v; body["inputs"] = o; }
        return SendAsync(HttpMethod.Post, R($"actions/workflows/{workflowFile}/dispatches"), body, ct);
    }

    public async Task<List<DevRun>> RunsAsync(string? branch = null, int count = 10, CancellationToken ct = default)
    {
        var n = await SendAsync(HttpMethod.Get, R($"actions/runs?per_page={count}" + (branch != null ? "&branch=" + Uri.EscapeDataString(branch) : "")), null, ct).ConfigureAwait(false);
        return n!["workflow_runs"]!.AsArray().Select(r => new DevRun(
            r!["id"]!.GetValue<long>(), r["name"]?.GetValue<string>() ?? "", r["head_branch"]?.GetValue<string>() ?? "",
            r["status"]?.GetValue<string>() ?? "", r["conclusion"]?.GetValue<string>() ?? "", r["html_url"]?.GetValue<string>() ?? "",
            DateTimeOffset.Parse(r["created_at"]!.GetValue<string>()))).ToList();
    }

    public async Task<List<DevRelease>> ReleasesAsync(CancellationToken ct = default)
    {
        var n = await SendAsync(HttpMethod.Get, R("releases?per_page=50"), null, ct).ConfigureAwait(false);
        return n!.AsArray().Select(r => new DevRelease(
                r!["tag_name"]!.GetValue<string>(), r["name"]?.GetValue<string>() ?? "", r["draft"]!.GetValue<bool>(), r["prerelease"]!.GetValue<bool>(),
                r["published_at"] is { } p && p.GetValueKind() == JsonValueKind.String ? DateTimeOffset.Parse(p.GetValue<string>()) : DateTimeOffset.MinValue,
                r["html_url"]?.GetValue<string>() ?? "", r["target_commitish"]?.GetValue<string>() ?? ""))
            .Where(r => r.Tag.StartsWith(AppInfo.UpdateTagPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>The next free version after every published one (0.2.0 → 0.2.1).</summary>
    public static string NextVersion(IEnumerable<DevRelease> releases, string current)
    {
        var all = releases.Select(r => Version.TryParse(r.Version, out var v) ? v : null).Where(v => v != null).Cast<Version>()
                          .Append(Version.TryParse(current, out var c) ? c : new Version(0, 0, 0)).Max()!;
        return $"{all.Major}.{all.Minor}.{Math.Max(0, all.Build) + 1}";
    }
}
