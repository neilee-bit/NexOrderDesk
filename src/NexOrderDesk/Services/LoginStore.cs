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

    /// <summary>v0.6: "Keep me signed in" is for the Admin and the Owners (the owner key); others are signed out after 12 hours.</summary>
    public static bool MayStaySignedIn(Profile p) => p.IsAdmin || p.Department == "owner";
    public static readonly TimeSpan WorkSession = TimeSpan.FromHours(12);

    /// <summary>A sign-in with the access code: starts the 12-hour session.</summary>
    public static void StartSession(Profile p)
    {
        var u = UiPrefs.Instance;
        u.SignedInAt = DateTimeOffset.UtcNow; u.SignedInUser = p.Id; u.Save();
    }

    /// <summary>True when the 12 hours of this person's session are over (never for the Admin / Owners).</summary>
    public static bool SessionExpired(Profile p)
    {
        if (MayStaySignedIn(p)) return false;
        var u = UiPrefs.Instance;
        if (u.SignedInUser != p.Id || u.SignedInAt == null) { StartSession(p); return false; }
        return DateTimeOffset.UtcNow - u.SignedInAt.Value > WorkSession;
    }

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
            // v0.6: only the Admin and the Owners stay signed in; everyone else signs in with the code every 12 hours
            if (me != null && !MayStaySignedIn(me)) { Forget(); return null; }
            return me;
        }
        catch (CloudException ex) when (!ex.IsOffline) { Forget(); return null; }
        catch (CloudException) { _remember = true; return null; }     // offline: keep it for the next start
    }
}
