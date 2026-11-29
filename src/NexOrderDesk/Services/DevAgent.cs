using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NexOrderDesk.Core;
namespace NexOrderDesk.Services;

/// <summary>A line in the AI developer chat.</summary>
public sealed record AgentLine(string Who, string Text)
{
    public bool IsUser => Who == "you";
    public bool IsTool => Who == "tool";
    public bool IsAgent => Who == "ai";
}

/// <summary>
/// The Admin's AI developer: a Claude model (Anthropic Messages API, the Admin's own API key) with tools to read and search
/// PromoSys' source code and to PREPARE changes. Prepared changes stay on this PC until the Admin approves them; only then are
/// they committed on a new branch and built + tested in the cloud. Publishing to users, keeping, rejecting and going back to an
/// earlier version are separate Admin buttons (see AgentWindow) - the AI cannot do them by itself.
/// </summary>
public sealed class DevAgent
{
    private readonly HttpClient _http = new() { BaseAddress = new Uri("https://api.anthropic.com/"), Timeout = TimeSpan.FromMinutes(5) };
    private readonly JsonArray _messages = new();
    private readonly string _apiKey;
    private string? _src;

    public DevAgent(string apiKey, string model, GitHubDev gh, string baseBranch)
    {
        _apiKey = apiKey; Model = model; GitHub = gh; BaseBranch = baseBranch;
    }

    public string Model { get; set; }
    public GitHubDev GitHub { get; }
    public string BaseBranch { get; }
    /// <summary>Files the AI prepared (path → new content, null = delete). Committed only after the Admin approves.</summary>
    public Dictionary<string, string?> Pending { get; } = new(StringComparer.Ordinal);
    public string PendingTitle { get; private set; } = "";
    public string PendingSummary { get; private set; } = "";
    public event Action? PendingChanged;

    private const int MaxRead = 60_000;

    private string SystemPrompt => $"""
        You are the in-house software developer for PromoSys (formerly NexOrderDesk), a Windows desktop app (WPF, .NET 8, C#, MVVM)
        used by Promotees, a custom garment manufacturer in Sri Lanka, for order sheets, order approval and production progress.
        Online data is in Supabase (Postgres + RLS; SQL migrations in cloud/supabase/migrations). Order files can be on a company
        network folder. Source: src/NexOrderDesk (namespaces NexOrderDesk.*), installer/, tools/, .github/workflows/.
        The installed version is {AppInfo.Version}. You talk to the company's Admin (not necessarily a programmer): answer in plain words.

        How you work:
        - Before changing anything, read the relevant files (find_files, search_code, read_file). Keep the existing style.
        - Make the smallest complete change. Never remove features or break old orders / database compatibility.
          Database changes must be additive (new SQL migration file) and you must say clearly that the Admin has to apply it.
        - Prepare changes with write_file (whole new file content) / delete_file, then call submit_changes with a short title and
          a summary of what changes for the users and how to test it. Nothing is committed until the Admin approves.
        - XAML: bindings to read-only properties need Mode=OneWay; Run.Text bindings must be OneWay.
        - If something is unclear or risky, ask the Admin first. Never put keys or passwords in code.
        """;

    private static readonly JsonArray Tools = JsonNode.Parse("""
    [
      {"name":"find_files","description":"List source files whose path contains the given text (case-insensitive). Empty text lists the folders.",
       "input_schema":{"type":"object","properties":{"text":{"type":"string"}},"required":["text"]}},
      {"name":"search_code","description":"Search all source files for a text or .NET regular expression. Returns path:line: text (max 80 hits).",
       "input_schema":{"type":"object","properties":{"pattern":{"type":"string"},"path_contains":{"type":"string"}},"required":["pattern"]}},
      {"name":"read_file","description":"Read a source file (with line numbers). Use start/end lines for big files. Prepared (not yet committed) changes are included.",
       "input_schema":{"type":"object","properties":{"path":{"type":"string"},"start":{"type":"integer"},"end":{"type":"integer"}},"required":["path"]}},
      {"name":"write_file","description":"Prepare a new or changed file with its COMPLETE new content. Not committed until the Admin approves.",
       "input_schema":{"type":"object","properties":{"path":{"type":"string"},"content":{"type":"string"}},"required":["path","content"]}},
      {"name":"replace_in_file","description":"Prepare a change by replacing one exact, unique piece of text in a file.",
       "input_schema":{"type":"object","properties":{"path":{"type":"string"},"old_text":{"type":"string"},"new_text":{"type":"string"}},"required":["path","old_text","new_text"]}},
      {"name":"delete_file","description":"Prepare deleting a file.",
       "input_schema":{"type":"object","properties":{"path":{"type":"string"}},"required":["path"]}},
      {"name":"submit_changes","description":"Hand the prepared changes to the Admin for review (approve → build and test a new version).",
       "input_schema":{"type":"object","properties":{"title":{"type":"string"},"summary":{"type":"string"}},"required":["title","summary"]}}
    ]
    """)!.AsArray();

    /// <summary>Sends the Admin's message and runs the tool loop. Each step is reported through <paramref name="report"/>.</summary>
    public async Task AskAsync(string text, Action<AgentLine> report, CancellationToken ct)
    {
        _src ??= await GitHub.SnapshotAsync(BaseBranch, new Progress<string>(s => report(new AgentLine("tool", s))), ct);
        _messages.Add(new JsonObject { ["role"] = "user", ["content"] = text });
        for (int step = 0; step < 40; step++)
        {
            ct.ThrowIfCancellationRequested();
            var res = await CallAsync(ct);
            var content = res["content"]!.AsArray();
            _messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = content.DeepClone() });
            var results = new JsonArray();
            foreach (var block in content)
            {
                var type = block!["type"]!.GetValue<string>();
                if (type == "text")
                {
                    var t = block["text"]!.GetValue<string>().Trim();
                    if (t.Length > 0) report(new AgentLine("ai", t));
                }
                else if (type == "tool_use")
                {
                    var name = block["name"]!.GetValue<string>();
                    var input = block["input"]!.AsObject();
                    string output;
                    bool error = false;
                    try { output = RunTool(name, input, report); }
                    catch (Exception ex) { output = "Error: " + ex.Message; error = true; }
                    results.Add(new JsonObject
                    {
                        ["type"] = "tool_result", ["tool_use_id"] = block["id"]!.GetValue<string>(), ["content"] = output, ["is_error"] = error,
                    });
                }
            }
            if (results.Count == 0 || res["stop_reason"]?.GetValue<string>() != "tool_use") return;
            _messages.Add(new JsonObject { ["role"] = "user", ["content"] = results });
        }
        report(new AgentLine("tool", "Stopped after many steps - tell the AI how to continue."));
    }

    private async Task<JsonNode> CallAsync(CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = Model, ["max_tokens"] = 16000, ["system"] = SystemPrompt, ["tools"] = Tools.DeepClone(), ["messages"] = _messages.DeepClone(),
        };
        for (int attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "v1/messages") { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            req.Headers.Add("x-api-key", _apiKey);
            req.Headers.Add("anthropic-version", "2023-06-01");
            using var res = await _http.SendAsync(req, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            if (res.IsSuccessStatusCode) return JsonNode.Parse(text)!;
            // busy / rate limit: wait and try again (3 times)
            if (((int)res.StatusCode is 429 or 529 or 503) && attempt < 3) { await Task.Delay(TimeSpan.FromSeconds(5 * (attempt + 1)), ct); continue; }
            string msg = text;
            try { msg = JsonNode.Parse(text)?["error"]?["message"]?.GetValue<string>() ?? text; } catch { }
            throw new InvalidOperationException($"AI service: {(int)res.StatusCode} {msg}");
        }
    }

    // ------------------------------------------------------------------ tools (run on this PC)
    private string RunTool(string name, JsonObject a, Action<AgentLine> report)
    {
        string S(string k) => a[k]?.GetValue<string>() ?? "";
        switch (name)
        {
            case "find_files":
            {
                var t = S("text");
                var all = AllFiles();
                if (t.Length == 0) return string.Join("\n", all.Select(p => Path.GetDirectoryName(p)!.Replace('\\', '/')).Distinct().OrderBy(x => x));
                var hits = all.Where(p => p.Contains(t, StringComparison.OrdinalIgnoreCase)).Take(200).ToList();
                report(new AgentLine("tool", $"🔎 files with \"{t}\": {hits.Count}"));
                return hits.Count == 0 ? "No files." : string.Join("\n", hits);
            }
            case "search_code":
            {
                var rx = new Regex(S("pattern"), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
                var filter = S("path_contains");
                var hits = new List<string>();
                foreach (var p in AllFiles().Where(p => filter.Length == 0 || p.Contains(filter, StringComparison.OrdinalIgnoreCase)))
                {
                    var lines = ReadLines(p);
                    for (int i = 0; i < lines.Length && hits.Count < 80; i++)
                        if (rx.IsMatch(lines[i])) hits.Add($"{p}:{i + 1}: {lines[i].Trim()[..Math.Min(lines[i].Trim().Length, 200)]}");
                    if (hits.Count >= 80) break;
                }
                report(new AgentLine("tool", $"🔎 search \"{S("pattern")}\": {hits.Count} hits"));
                return hits.Count == 0 ? "No matches." : string.Join("\n", hits);
            }
            case "read_file":
            {
                var p = Norm(S("path"));
                var lines = ReadLines(p);
                int start = Math.Max(1, a["start"]?.GetValue<int>() ?? 1), end = Math.Min(lines.Length, a["end"]?.GetValue<int>() ?? lines.Length);
                var sb = new StringBuilder();
                for (int i = start; i <= end && sb.Length < MaxRead; i++) sb.Append(i).Append(": ").AppendLine(lines[i - 1]);
                if (sb.Length >= MaxRead) sb.AppendLine($"… (stopped at {MaxRead} characters - read the rest with start/end; {lines.Length} lines in total)");
                report(new AgentLine("tool", $"📄 read {p}"));
                return sb.ToString();
            }
            case "write_file":
            {
                var p = Norm(S("path"));
                Pending[p] = S("content");
                report(new AgentLine("tool", $"✎ prepared {p}"));
                PendingChanged?.Invoke();
                return "Prepared (not committed).";
            }
            case "replace_in_file":
            {
                var p = Norm(S("path"));
                var text = Pending.TryGetValue(p, out var pend) && pend != null ? pend : File.ReadAllText(Full(p));
                var old = S("old_text");
                int idx = text.IndexOf(old, StringComparison.Ordinal);
                if (idx < 0) throw new InvalidOperationException("old_text was not found (read the file again).");
                if (text.IndexOf(old, idx + 1, StringComparison.Ordinal) >= 0) throw new InvalidOperationException("old_text is not unique - include more lines.");
                Pending[p] = text[..idx] + S("new_text") + text[(idx + old.Length)..];
                report(new AgentLine("tool", $"✎ prepared {p}"));
                PendingChanged?.Invoke();
                return "Prepared (not committed).";
            }
            case "delete_file":
            {
                var p = Norm(S("path"));
                Pending[p] = null;
                report(new AgentLine("tool", $"🗑 prepared deleting {p}"));
                PendingChanged?.Invoke();
                return "Prepared (not committed).";
            }
            case "submit_changes":
                PendingTitle = S("title"); PendingSummary = S("summary");
                report(new AgentLine("tool", $"📦 ready for your review: {PendingTitle} ({Pending.Count} files)"));
                PendingChanged?.Invoke();
                return "The Admin sees the changes now. Wait for the Admin.";
            default: throw new InvalidOperationException("Unknown tool " + name);
        }
    }

    private List<string> AllFiles() =>
        Directory.EnumerateFiles(_src!, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(_src!, f).Replace('\\', '/'))
            .Where(f => !f.StartsWith(".git/") && !f.Contains("/bin/") && !f.Contains("/obj/") && !IsBinary(f))
            .Concat(Pending.Where(p => p.Value != null).Select(p => p.Key)).Distinct().OrderBy(f => f).ToList();

    private static bool IsBinary(string f) => Path.GetExtension(f).ToLowerInvariant() is ".ico" or ".png" or ".jpg" or ".webp" or ".zip" or ".exe" or ".dll" or ".pdf" or ".msi";

    private string[] ReadLines(string p)
    {
        if (Pending.TryGetValue(p, out var pend)) return pend == null ? throw new FileNotFoundException("Deleted in the prepared changes: " + p) : pend.Split('\n');
        var full = Full(p);
        if (!File.Exists(full)) throw new FileNotFoundException("No such file: " + p);
        return File.ReadAllLines(full);
    }

    private string Full(string p) => Path.Combine(_src!, p.Replace('/', Path.DirectorySeparatorChar));

    private static string Norm(string p)
    {
        p = p.Replace('\\', '/').TrimStart('/');
        if (p.Contains("..")) throw new InvalidOperationException("Paths must stay inside the repository.");
        return p;
    }

    /// <summary>The prepared change as a readable list (+ / - line counts) for the Admin.</summary>
    public string PendingText()
    {
        var sb = new StringBuilder();
        foreach (var (p, content) in Pending.OrderBy(k => k.Key))
        {
            if (content == null) { sb.AppendLine($"🗑  {p}  (deleted)"); continue; }
            var full = Full(p);
            if (!File.Exists(full)) { sb.AppendLine($"＋ {p}  (new, {content.Split('\n').Length} lines)"); continue; }
            var oldLines = File.ReadAllLines(full);
            var newLines = content.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
            var removed = oldLines.Except(newLines).Count();
            var added = newLines.Except(oldLines).Count();
            sb.AppendLine($"✎  {p}  (+{added} / -{removed} lines)");
        }
        return sb.ToString();
    }

    /// <summary>After commit / discard: the next request starts from the new source.</summary>
    public void ClearPending(bool newSource)
    {
        Pending.Clear(); PendingTitle = ""; PendingSummary = "";
        if (newSource) _src = null;
        PendingChanged?.Invoke();
    }

    public void Reset() { _messages.Clear(); ClearPending(newSource: true); }
}
