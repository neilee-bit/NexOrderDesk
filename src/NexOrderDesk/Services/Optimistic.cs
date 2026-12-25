namespace NexOrderDesk.Services;

/// <summary>
/// 1.0 optimistic saves: the change shows at once; if the server refuses or cannot be reached, it is undone and a short message
/// says so. Used for everyday edits (a section done, a task moved, a note) - never for payments or deletes.
/// </summary>
public static class Optimistic
{
    /// <summary>A change was undone (the message for the person).</summary>
    public static event Action<string>? Undone;
    /// <summary>A change was kept on this PC to send later (no connection).</summary>
    public static event Action<string>? Queued;

    /// <param name="queue">1.0 offline queue: when there is no connection, this action is kept and sent later instead of undone.</param>
    public static async Task<bool> RunAsync(Action apply, Action undo, Func<Task> save, string what, (string Kind, Dictionary<string, string> Args)? queue = null)
    {
        apply();
        try { await save(); return true; }
        catch (Exception ex) when (queue is { } q && OfflineQueue.IsOffline(ex))
        {
            OfflineQueue.Add(q.Kind, q.Args, what);
            Queued?.Invoke($"{what}: saved on this PC - it is sent when PromoSys is back online.");
            return false;
        }
        catch (Exception ex)
        {
            try { undo(); } catch { }
            var why = ex is Cloud.CloudException ? ex.Message : "PromoSys could not reach the server.";
            Undone?.Invoke($"{what} was not saved, so it was undone. {why}".Trim());
            return false;
        }
    }
}
