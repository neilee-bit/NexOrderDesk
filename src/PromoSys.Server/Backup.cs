using System.IO.Compression;
using System.Text.Json;
namespace PromoSys.Server;

/// <summary>
/// Nightly backup to a second disk (BackupPath):
///   BackupPath\current\...                    copy of DataPath (Orders, files, archive, backups)
///   BackupPath\removed\yyyy-MM-dd\...         files that were renamed / deleted on the server that day (kept KeepSnapshots days),
///                                              so a renamed order folder is not kept twice, and nothing is lost at once
///   BackupPath\snapshots\archive-yyyy-MM-dd.zip   the order archive of that day (the last KeepSnapshots days are kept)
/// Restore: tools\restore-server.ps1 copies "current" back (see SERVER_SETUP.md).
/// </summary>
public sealed class Backup : BackgroundService
{
    private readonly ServerConfig _cfg;
    private readonly Storage _store;
    private readonly Log _log;
    private readonly SemaphoreSlim _running = new(1, 1);
    public DateTimeOffset? LastRun { get; private set; }
    public string LastResult { get; private set; } = "No backup yet.";
    public bool Configured => !string.IsNullOrWhiteSpace(_cfg.BackupPath);
    private string StatePath => Path.Combine(_store.Root, "backup-state.json");

    public Backup(ServerConfig cfg, Storage store, Log log)
    {
        _cfg = cfg; _store = store; _log = log;
        try
        {
            if (File.Exists(StatePath))
            {
                var s = JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath));
                if (s != null) { LastRun = s.LastRun; LastResult = s.LastResult; }
            }
        }
        catch { }
    }

    private sealed record State(DateTimeOffset? LastRun, string LastResult);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(5), ct); } catch (OperationCanceledException) { return; }
            var now = DateTime.Now;
            bool due = Configured && now.Hour >= _cfg.BackupHour && (LastRun == null || LastRun.Value.LocalDateTime.Date < now.Date);
            if (due) await RunAsync(ct);
        }
    }

    public async Task<string> RunAsync(CancellationToken ct)
    {
        if (!Configured) return LastResult = "No backup folder set (BackupPath in server.json).";
        if (!await _running.WaitAsync(0, ct)) return "A backup is running already.";
        try
        {
            var started = DateTimeOffset.Now;
            var result = await Task.Run(() => Mirror(ct), ct);
            LastRun = started;
            LastResult = $"{started:yyyy-MM-dd HH:mm}: {result}";
            _log.Write("backup: " + LastResult);
        }
        catch (Exception ex)
        {
            LastResult = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm}: FAILED - {ex.Message}";
            _log.Write("backup failed: " + ex);
        }
        finally
        {
            try { File.WriteAllText(StatePath, JsonSerializer.Serialize(new State(LastRun, LastResult))); } catch { }
            _running.Release();
        }
        return LastResult;
    }

    private string Mirror(CancellationToken ct)
    {
        var dest = Path.Combine(_cfg.BackupPath, "current");
        Directory.CreateDirectory(dest);
        long copied = 0, bytes = 0, checkedFiles = 0;
        long removed = 0;
        var removedDir = Path.Combine(_cfg.BackupPath, "removed", DateTime.Now.ToString("yyyy-MM-dd"));
        foreach (var dirName in new[] { "Orders", "files", "archive", "backups" })
        {
            var src = Path.Combine(_store.Root, dirName);
            if (!Directory.Exists(src)) continue;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in new DirectoryInfo(src).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                if (f.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                seen.Add(Path.GetRelativePath(_store.Root, f.FullName));
                checkedFiles++;
                var target = new FileInfo(Path.Combine(dest, Path.GetRelativePath(_store.Root, f.FullName)));
                if (target.Exists && target.Length == f.Length && target.LastWriteTimeUtc >= f.LastWriteTimeUtc) continue;
                Directory.CreateDirectory(target.DirectoryName!);
                var tmp = target.FullName + ".tmp";
                f.CopyTo(tmp, overwrite: true);
                File.Move(tmp, target.FullName, overwrite: true);
                File.SetLastWriteTimeUtc(target.FullName, f.LastWriteTimeUtc);
                copied++; bytes += f.Length;
            }
            // files no longer on the server (renamed order folders, deleted orders): out of "current", into "removed"
            var destDir = Path.Combine(dest, dirName);
            if (!Directory.Exists(destDir)) continue;
            foreach (var t in new DirectoryInfo(destDir).EnumerateFiles("*", SearchOption.AllDirectories).ToList())
            {
                var rel = Path.GetRelativePath(dest, t.FullName);
                if (seen.Contains(rel) || t.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var to = Path.Combine(removedDir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Move(t.FullName, to, overwrite: true);
                    removed++;
                }
                catch { }
            }
            foreach (var d in Directory.GetDirectories(destDir, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
                try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
        }
        var removedRoot = Path.Combine(_cfg.BackupPath, "removed");
        if (Directory.Exists(removedRoot))
            foreach (var old in Directory.GetDirectories(removedRoot).OrderByDescending(x => x).Skip(Math.Max(1, _cfg.KeepSnapshots)))
                try { Directory.Delete(old, true); } catch { }
        // daily snapshot of the archive (small JSON files) - lets you go back to an earlier day
        var snaps = Path.Combine(_cfg.BackupPath, "snapshots");
        Directory.CreateDirectory(snaps);
        var zip = Path.Combine(snaps, $"archive-{DateTime.Now:yyyy-MM-dd}.zip");
        if (File.Exists(zip)) File.Delete(zip);
        ZipFile.CreateFromDirectory(_store.ArchiveDir, zip, CompressionLevel.Optimal, includeBaseDirectory: false);
        foreach (var old in Directory.GetFiles(snaps, "archive-*.zip").OrderByDescending(x => x).Skip(Math.Max(1, _cfg.KeepSnapshots)))
            try { File.Delete(old); } catch { }
        return $"{checkedFiles} files checked, {copied} copied ({bytes / 1048576.0:0.0} MB)" + (removed > 0 ? $", {removed} renamed / removed kept aside" : "") + $" to {_cfg.BackupPath}";
    }
}

/// <summary>Daily log files in DataPath\logs (the last 30 are kept).</summary>
public sealed class Log
{
    private readonly string _dir;
    private readonly object _gate = new();
    public Log(ServerConfig cfg)
    {
        _dir = Path.Combine(cfg.DataPath, "logs");
        Directory.CreateDirectory(_dir);
        foreach (var old in Directory.GetFiles(_dir, "server-*.log").OrderByDescending(x => x).Skip(30)) try { File.Delete(old); } catch { }
    }
    public void Write(string line)
    {
        var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}";
        Console.Write(text);
        lock (_gate) { try { File.AppendAllText(Path.Combine(_dir, $"server-{DateTime.Now:yyyyMMdd}.log"), text); } catch { } }
    }
}
