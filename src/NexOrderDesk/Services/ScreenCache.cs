using System.IO;
using System.Text.Json;
namespace NexOrderDesk.Services;

/// <summary>
/// 1.0 the last version of the main screens (the approved orders behind Home, Order progress and the calendar) is kept on this
/// PC for each person: PromoSys shows it at once when it starts, then refreshes from the server in the background.
/// </summary>
public static class ScreenCache
{
    internal static string? TestDir { get; set; }
    private static string Dir(string user) => Path.Combine(TestDir ?? Path.Combine(Core.AppInfo.DataDir, "cache"), San(user));
    private static string San(string s) => new(s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
    private static readonly Dictionary<string, DateTime> LastSaved = new();

    /// <summary>Saves at most every <paramref name="minSeconds"/> seconds (the lists refresh often).</summary>
    public static void Save<T>(string user, string key, T value, int minSeconds = 90)
    {
        try
        {
            var k = user + "/" + key;
            if (LastSaved.TryGetValue(k, out var t) && (DateTime.UtcNow - t).TotalSeconds < minSeconds) return;
            LastSaved[k] = DateTime.UtcNow;
            var dir = Dir(user);
            Directory.CreateDirectory(dir);
            var tmp = Path.Combine(dir, key + ".tmp");
            File.WriteAllText(tmp, JsonSerializer.Serialize(value));
            File.Move(tmp, Path.Combine(dir, key + ".json"), true);
        }
        catch { }
    }

    public static T? Load<T>(string user, string key, TimeSpan maxAge)
    {
        try
        {
            var f = Path.Combine(Dir(user), key + ".json");
            if (!File.Exists(f) || DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > maxAge) return default;
            return JsonSerializer.Deserialize<T>(File.ReadAllText(f));
        }
        catch { return default; }
    }

    internal static void ForgetThrottle() => LastSaved.Clear();
}
