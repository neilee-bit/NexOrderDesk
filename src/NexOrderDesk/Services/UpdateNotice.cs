namespace NexOrderDesk.Services;

/// <summary>
/// 1.0 one place that knows about a waiting update: the profile menu ("Check for updates" highlighted), the profile window
/// (a dot on "About &amp; updates") and the start-up prompt read it. "Later" hides the prompt for <see cref="LaterHours"/> hours.
/// </summary>
public static class UpdateNotice
{
    public const double LaterHours = 5.5;

    public static UpdateCheckResult? Latest { get; private set; }
    public static bool Available => Latest is { State: UpdateState.Available, Manifest: not null };
    public static string Version => Latest?.Manifest?.Version ?? "";
    public static event Action? Changed;

    public static void Set(UpdateCheckResult? r) { Latest = r; Changed?.Invoke(); }

    /// <summary>True when the prompt may show now (not snoozed for this version, not skipped).</summary>
    public static bool ShouldPrompt(DateTime now)
    {
        if (!Available) return false;
        if (string.Equals(SettingsService.Instance.SkippedVersion, Version, StringComparison.OrdinalIgnoreCase)) return false;
        var p = UiPrefs.Instance;
        return !(p.UpdateLaterUntil is DateTime until && until > now && string.Equals(p.UpdateLaterVersion, Version, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>"Later": ask again after five and a half hours.</summary>
    public static void Later(DateTime now)
    {
        UiPrefs.Instance.UpdateLaterUntil = now.AddHours(LaterHours);
        UiPrefs.Instance.UpdateLaterVersion = Version;
        UiPrefs.Instance.Save();
    }

    /// <summary>For the self-test.</summary>
    internal static void SetForTest(string? version) =>
        Set(version == null ? null : new UpdateCheckResult(UpdateState.Available, new UpdateManifest { Version = version, ReleaseNotes = "Test" }, ""));
}
