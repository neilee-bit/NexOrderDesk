using Microsoft.Win32;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.7 PromoSys starts with Windows (this Windows user, no admin rights needed): it opens minimised and keeps the orders,
/// payments and notifications up to date. Switched on once by the v0.7 update; My profile → Start with Windows turns it off.
/// </summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "PromoSys";
    public const string Arg = "--startup";

    private static string Command => $"\"{Environment.ProcessPath}\" {Arg}";

    public static bool Enabled
    {
        get
        {
            try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(Name) is string; }
            catch { return false; }
        }
        set
        {
            if (Core.SelfTest.IsRunning) return;
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(RunKey, true);
                if (value) k.SetValue(Name, Command); else k.DeleteValue(Name, false);
            }
            catch (Exception ex) { AppLog.Write("Start with Windows could not be changed", ex); }
        }
    }

    /// <summary>At every start: the first time (the v0.7 update) it is switched on; later the path is kept right after an update.</summary>
    public static void Apply()
    {
        if (Core.SelfTest.IsRunning || Environment.ProcessPath is not { Length: > 0 }) return;
        var prefs = UiPrefs.Instance;
        if (!prefs.StartupDecided) { prefs.StartupDecided = true; prefs.Save(); Enabled = true; return; }
        if (Enabled) Enabled = true;            // refresh the path (the install folder can change)
    }
}
