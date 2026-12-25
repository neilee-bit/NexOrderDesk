using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>
/// 1.0 errors people hit go to the Admin (Admin → Errors): who, where, when, what. The same error is sent once in 10 minutes,
/// nothing is sent offline, and reporting can never cause another error.
/// </summary>
public static class ErrorReporter
{
    private static readonly Dictionary<string, DateTime> Recent = new();
    private static readonly object Gate = new();
    internal static int Sent;

    public static void Report(string place, Exception ex) => Report(place, ex.GetType().Name + ": " + ex.Message, ex.ToString());

    public static void Report(string place, string message, string detail = "")
    {
        try
        {
            if (!AppSession.IsOnline || AppSession.User == null) return;
            var key = place + "|" + message;
            lock (Gate)
            {
                if (Recent.TryGetValue(key, out var t) && DateTime.UtcNow - t < TimeSpan.FromMinutes(10)) return;
                Recent[key] = DateTime.UtcNow;
                if (Recent.Count > 200) Recent.Clear();
            }
            Sent++;
            _ = Task.Run(async () => { try { await PromoApi.Instance.ReportErrorAsync(place, message, detail); } catch { } });
        }
        catch { }
    }
}
