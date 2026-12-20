using System.IO;
using System.Text.Json;
using NexOrderDesk.Core;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.6.15 the notifications a person has already been shown, kept on this PC per user (%LocalAppData%\PromoSys\notices_*.json):
/// a message pops up only once - also after PromoSys is closed and opened again - and the bell keeps its list with what
/// was read. (Before, every unread message popped up again at each start, and checked messages came back under the bell.)
/// </summary>
public static class NoticeStore
{
    public sealed class Saved
    {
        public string Title { get; set; } = "";
        public string Text { get; set; } = "";
        public string Accent { get; set; } = "#22C55E";
        public DateTime At { get; set; }
        public string? OrderId { get; set; }
        public string? Section { get; set; }
        public bool Read { get; set; }
        /// <summary>v0.7.4 "Remind me later": it comes back unread at this time.</summary>
        public DateTime? RemindAt { get; set; }
    }

    private sealed class Data
    {
        public List<long> Shown { get; set; } = new();
        public List<Saved> Items { get; set; } = new();
        /// <summary>v0.7.4 the bell was last opened (the red count shows only what came after).</summary>
        public DateTime LastOpened { get; set; }
    }

    private static Data _d = new();
    private static HashSet<long> _shown = new();
    private static string? _user;
    /// <summary>Self-test: a folder of its own, so the kept list is tested without touching the real one.</summary>
    internal static string? TestDir { get; set; }
    private static string Dir => TestDir ?? AppInfo.DataDir;
    private static bool Off => SelfTest.IsRunning && TestDir == null;
    private static string FilePath(string user) => Path.Combine(Dir, $"notices_{new string(user.Where(char.IsLetterOrDigit).ToArray())}.json");

    /// <summary>Loads the user's list (at sign-in).</summary>
    public static void Load(string userId)
    {
        _user = userId;
        _d = new();
        try { if (!Off && File.Exists(FilePath(userId))) _d = JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath(userId))) ?? new(); }
        catch { _d = new(); }
        _shown = _d.Shown.ToHashSet();
    }

    public static IReadOnlyList<Saved> Items => _d.Items;

    /// <summary>True the first time a message is seen (it may pop up); false when it was shown before.</summary>
    public static bool FirstTime(long eventId)
    {
        if (!_shown.Add(eventId)) return false;
        _d.Shown.Add(eventId);
        if (_d.Shown.Count > 4000) { _d.Shown.RemoveRange(0, _d.Shown.Count - 3000); _shown = _d.Shown.ToHashSet(); }
        Save();
        return true;
    }

    /// <summary>v0.7.4 when the bell was last opened.</summary>
    public static DateTime LastOpened { get => _d.LastOpened; set { _d.LastOpened = value; Save(); } }

    public static void Put(IEnumerable<Saved> items) { _d.Items = items.Take(60).ToList(); Save(); }

    private static void Save()
    {
        if (_user == null || Off) return;
        try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath(_user), JsonSerializer.Serialize(_d)); }
        catch { /* the next change tries again */ }
    }
}
