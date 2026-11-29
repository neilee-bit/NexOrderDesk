using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>
/// "Keep me signed in": the session's refresh token (never the access code) is kept encrypted for this Windows user
/// (DPAPI). The next start signs in by itself. Signing out, an Admin switching the account off or 30 days without use
/// forget it. Every session renewal stores the newest token.
/// </summary>
public static class LoginStore
{
    private const string Name = "signin";
    private static readonly TimeSpan MaxIdle = TimeSpan.FromDays(30);
    private static bool _remember;

    /// <summary>Called once at start: from then on every new session token is kept (when the user chose so).</summary>
    public static void Attach()
    {
        CloudClient.Instance.SessionChanged += s =>
        {
            if (s == null) { Forget(); return; }
            if (_remember && s.RefreshToken.Length > 0) Save(s.RefreshToken, s.UserId);
        };
    }

    public static bool HasSaved => Load() != null;

    public static void Remember(bool on)
    {
        _remember = on;
        if (!on) { Forget(); return; }
        var s = CloudClient.Instance.Session;
        if (s != null && s.RefreshToken.Length > 0) Save(s.RefreshToken, s.UserId);
    }

    public static (string Token, string UserId, string Name)? Load()
    {
        var d = SecretStore.Load(Name);
        if (!d.TryGetValue("token", out var t) || t.Length == 0) return null;
        if (d.TryGetValue("saved", out var saved) && DateTimeOffset.TryParse(saved, out var at) && DateTimeOffset.UtcNow - at > MaxIdle) { Forget(); return null; }
        return (t, d.GetValueOrDefault("user") ?? "", d.GetValueOrDefault("name") ?? "");
    }

    private static void Save(string token, string userId)
    {
        try
        {
            SecretStore.Save(Name, new()
            {
                ["token"] = token, ["user"] = userId, ["name"] = AppSession.User?.DisplayName ?? "",
                ["saved"] = DateTimeOffset.UtcNow.ToString("O"),
            });
        }
        catch { /* encryption not available: the user signs in with the code next time */ }
    }

    public static void Forget() { _remember = false; SecretStore.Delete(Name); }

    /// <summary>Tries the remembered sign-in. Null when there is none or it no longer works (then it is forgotten).</summary>
    public static async Task<Profile?> TryResumeAsync()
    {
        var saved = Load();
        if (saved == null) return null;
        try
        {
            _remember = true;
            var me = await PromoApi.Instance.ResumeAsync(saved.Value.Token);
            return me;
        }
        catch (CloudException ex) when (!ex.IsOffline) { Forget(); return null; }
        catch (CloudException) { _remember = true; return null; }     // offline: keep it for the next start
    }
}
