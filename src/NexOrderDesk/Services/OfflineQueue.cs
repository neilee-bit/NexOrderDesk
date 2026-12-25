using System.IO;
using System.Text.Json;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>
/// 1.0 the offline queue: an everyday action done while PromoSys cannot reach the server (a section done, a task moved) is kept
/// on this PC and sent by itself when the connection is back - in the order it was done. An action the server refuses then is
/// dropped with a message (the lists refresh to the true state). Payments, deletes and order sheets are never queued.
/// </summary>
public static class OfflineQueue
{
    public sealed class Entry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Kind { get; set; } = "";
        public Dictionary<string, string> Args { get; set; } = new();
        public string What { get; set; } = "";
        public DateTime At { get; set; } = DateTime.Now;
        public string User { get; set; } = "";
    }

    internal static string? TestFile { get; set; }
    private static string File => TestFile ?? Path.Combine(Core.AppInfo.DataDir, "offline-queue.json");
    private static readonly object Gate = new();
    private static bool _flushing;

    /// <summary>The queue changed (count for the status line).</summary>
    public static event Action? Changed;
    /// <summary>Something happened the person should know (sent, refused).</summary>
    public static event Action<string>? Note;

    /// <summary>What each kind of action does on the server.</summary>
    internal static readonly Dictionary<string, Func<Dictionary<string, string>, Task>> Senders = new()
    {
        ["complete_stage"] = a => PromoApi.Instance.CompleteStageAsync(a["order"], a["stage"]),
    };

    public static List<Entry> All()
    {
        lock (Gate)
        {
            try { return System.IO.File.Exists(File) ? JsonSerializer.Deserialize<List<Entry>>(System.IO.File.ReadAllText(File)) ?? new() : new(); }
            catch { return new(); }
        }
    }

    private static void Write(List<Entry> list)
    {
        lock (Gate)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(File)!); System.IO.File.WriteAllText(File, JsonSerializer.Serialize(list)); } catch { }
        }
        Changed?.Invoke();
    }

    public static int Count => All().Count(e => e.User == (AppSession.User?.Id ?? ""));

    public static void Add(string kind, Dictionary<string, string> args, string what)
    {
        var list = All();
        list.Add(new Entry { Kind = kind, Args = args, What = what, User = AppSession.User?.Id ?? "" });
        Write(list);
    }

    /// <summary>Sends what is waiting (oldest first). Stops at the first connection problem; a refused action is dropped with a note.</summary>
    public static async Task<int> FlushAsync()
    {
        if (_flushing || !AppSession.IsOnline) return 0;
        _flushing = true;
        int sent = 0;
        try
        {
            foreach (var e in All().Where(e => e.User == (AppSession.User?.Id ?? "")).OrderBy(e => e.At).ToList())
            {
                if (!Senders.TryGetValue(e.Kind, out var send)) { Remove(e.Id); continue; }
                try { await send(e.Args); sent++; Remove(e.Id); }
                catch (CloudException ex) when (ex.IsOffline) { break; }
                catch (Exception ex) { Remove(e.Id); Note?.Invoke($"{e.What} (done while offline) was not accepted: {ex.Message}"); }
            }
            if (sent > 0) Note?.Invoke(sent == 1 ? "1 change made while offline was sent." : $"{sent} changes made while offline were sent.");
        }
        finally { _flushing = false; }
        return sent;
    }

    private static void Remove(string id) { var list = All(); list.RemoveAll(e => e.Id == id); Write(list); }

    /// <summary>True when the error means "no connection" (the action is queued instead of undone).</summary>
    public static bool IsOffline(Exception ex) => ex is CloudException { IsOffline: true } || ex is System.Net.Http.HttpRequestException;
}
