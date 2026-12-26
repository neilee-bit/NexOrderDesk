using System.Diagnostics;
using System.IO;
using System.Text;
namespace NexOrderDesk.Core;

/// <summary>
/// 1.0.1 start-up report: when each start-up stage finished (from the moment Windows started PromoSys) and how long each first
/// call to the server or the company server took. Saved as %LocalAppData%\PromoSys\startup-report.txt and shown in
/// My profile → About &amp; updates, so a slow start on a PC can be seen and its cause named.
/// </summary>
public static class StartupTrace
{
    public sealed record Stage(string Name, double AtMs, double TookMs, bool UiThread);
    private static readonly List<Stage> _stages = new();
    private static readonly object _lock = new();
    private static readonly DateTime _start = SafeStart();
    private static bool _done;

    private static DateTime SafeStart() { try { return Process.GetCurrentProcess().StartTime; } catch { return DateTime.Now; } }
    private static double Now => (DateTime.Now - _start).TotalMilliseconds;

    public static IReadOnlyList<Stage> Stages { get { lock (_lock) return _stages.ToList(); } }
    public static bool IsDone => _done;
    /// <summary>Time from start until PromoSys was ready to work (the first refresh finished).</summary>
    public static double? ReadyMs { get; private set; }
    public static double? WindowMs { get; private set; }

    /// <summary>A start-up stage just finished.</summary>
    public static void Mark(string name)
    {
        if (_done) return;
        double at = Now;
        lock (_lock) _stages.Add(new Stage(name, at, 0, System.Windows.Application.Current?.Dispatcher.CheckAccess() ?? false));
        if (name == "main window shown") WindowMs = at;
    }

    /// <summary>Times a start-up call (network / disk) while start-up is running; afterwards it just runs.</summary>
    public static async Task<T> Time<T>(string name, Task<T> work)
    {
        if (_done) return await work;
        var sw = Stopwatch.StartNew();
        try { return await work; }
        finally { lock (_lock) _stages.Add(new Stage(name, Now, sw.Elapsed.TotalMilliseconds, false)); }
    }
    public static async Task Time(string name, Task work)
    {
        if (_done) { await work; return; }
        var sw = Stopwatch.StartNew();
        try { await work; }
        finally { lock (_lock) _stages.Add(new Stage(name, Now, sw.Elapsed.TotalMilliseconds, false)); }
    }

    /// <summary>PromoSys is ready: the report is written once.</summary>
    public static void Ready()
    {
        if (_done) return;
        Mark("ready to work");
        ReadyMs = Now;
        _done = true;
        try
        {
            Directory.CreateDirectory(AppInfo.DataDir);
            File.WriteAllText(Path.Combine(AppInfo.DataDir, "startup-report.txt"), Report());
        }
        catch { }
    }

    public static string Summary => ReadyMs is { } r
        ? $"Last start: window {(WindowMs ?? 0) / 1000:0.0} s · ready {r / 1000:0.0} s" + (Slowest is { } s && s.TookMs > 1500 ? $" · slowest: {s.Name} {s.TookMs / 1000:0.0} s" : "")
        : "Start-up is still loading…";

    public static Stage? Slowest => Stages.Where(s => s.TookMs > 0).OrderByDescending(s => s.TookMs).FirstOrDefault();

    public static string Report()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"PromoSys {AppInfo.DisplayVersion} start-up report - {_start:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"PC: {Environment.ProcessorCount} processors, {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1048576} MB memory, Lite mode {(LiteMode.On ? "on" : "off")}");
        sb.AppendLine();
        sb.AppendLine("   at (s)   took (s)   stage");
        foreach (var s in Stages.OrderBy(s => s.AtMs))
            sb.AppendLine($"{s.AtMs / 1000,9:0.00}  {(s.TookMs > 0 ? (s.TookMs / 1000).ToString("0.00") : ""),9}   {s.Name}{(s.UiThread ? "" : "")}");
        return sb.ToString();
    }
}
