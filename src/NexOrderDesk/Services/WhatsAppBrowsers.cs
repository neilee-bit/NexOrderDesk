using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.6.4 where WhatsApp Web opens:
///  * "auto" (recommended): inside PromoSys, with the Edge engine that Windows already has (WebView2) - the only engine
///    that can be built into a program window;
///  * "edge" / "chrome" / "brave": the browser installed on this PC, as its own small app window (no tabs or address bar)
///    with a separate PromoSys profile per person - Chrome and Brave cannot be put inside the PromoSys window.
/// Only browsers that are installed are offered; nothing is ever downloaded. One WhatsApp at a time: opening it again brings
/// the same window to the front.
/// </summary>
public static class WhatsAppBrowsers
{
    public sealed record Browser(string Key, string Name, string Path);

    public const string Auto = "auto";
    private static List<Browser>? _found;

    /// <summary>Installed browsers (Edge, Chrome, Brave), from the Windows program list and the usual folders.</summary>
    public static IReadOnlyList<Browser> Installed => _found ??= Detect();

    public static void Refresh() => _found = null;

    private static List<Browser> Detect()
    {
        var list = new List<Browser>();
        void Add(string key, string name, string exe, params string[] guesses)
        {
            var path = FromAppPaths(exe) ?? guesses.FirstOrDefault(File.Exists);
            if (path != null && File.Exists(path)) list.Add(new Browser(key, name, path));
        }
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Add("edge", "Microsoft Edge", "msedge.exe",
            Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe"), Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe"));
        Add("chrome", "Google Chrome", "chrome.exe",
            Path.Combine(pf, @"Google\Chrome\Application\chrome.exe"), Path.Combine(pf86, @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(local, @"Google\Chrome\Application\chrome.exe"));
        Add("brave", "Brave", "brave.exe",
            Path.Combine(pf, @"BraveSoftware\Brave-Browser\Application\brave.exe"), Path.Combine(pf86, @"BraveSoftware\Brave-Browser\Application\brave.exe"),
            Path.Combine(local, @"BraveSoftware\Brave-Browser\Application\brave.exe"));
        return list;
    }

    private static string? FromAppPaths(string exe)
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var k = root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exe}");
                if (k?.GetValue(null) is string p && (p = p.Trim('"')).Length > 0 && File.Exists(p)) return p;
            }
            catch { /* no access */ }
        }
        return null;
    }

    /// <summary>The browser picked in My profile, or null for "inside PromoSys" (also when it was uninstalled).</summary>
    public static Browser? Chosen
    {
        get
        {
            var key = UiPrefs.Instance.WhatsAppBrowser;
            return key == Auto ? null : Installed.FirstOrDefault(b => b.Key == key);
        }
    }

    // ------------------------------------------------------------------ the external app window
    private static Process? _proc;
    private static string _procKey = "";

    public static bool IsOpen => _proc is { HasExited: false };

    /// <summary>Opens WhatsApp Web in the browser as an app window, or brings it to the front when it is already open.</summary>
    public static string Open(Browser b, string userId)
    {
        try
        {
            if (_proc is { HasExited: false } p && _procKey == b.Key)
            {
                p.Refresh();
                var h = p.MainWindowHandle;
                if (h != IntPtr.Zero) { ShowWindow(h, 9); SetForegroundWindow(h); }
                return $"WhatsApp is open in {b.Name}.";
            }
            Stop();          // another browser was used before: only one WhatsApp
            var safe = string.Concat((userId ?? "").Where(c => char.IsLetterOrDigit(c) || c == '-'));
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromoSys", "WhatsApp",
                                   safe.Length > 0 ? safe : "default", b.Key);
            Directory.CreateDirectory(dir);
            var args = $"--app={Views.WhatsAppView.Address} --user-data-dir=\"{dir}\" --no-first-run --no-default-browser-check " +
                       "--disable-extensions --disable-sync --disable-background-networking --disable-component-update --disable-default-apps " +
                       "--renderer-process-limit=1 --disable-features=Translate,MediaRouter,OptimizationHints,BackForwardCache,SpareRendererForSitePerProcess " +
                       "--window-size=1100,780";
            _proc = Process.Start(new ProcessStartInfo(b.Path, args) { UseShellExecute = false });
            _procKey = b.Key;
            return $"WhatsApp opened in {b.Name} (its own window).";
        }
        catch (Exception ex) { return $"{b.Name} could not open WhatsApp: {ex.Message}"; }
    }

    /// <summary>Closes the external WhatsApp window and its browser processes (the Admin switched WhatsApp off, sign-out).</summary>
    public static void Stop()
    {
        var p = _proc;
        _proc = null; _procKey = "";
        if (p == null) return;
        try { if (!p.HasExited) p.CloseMainWindow(); } catch { /* already closed */ }
        // give the browser a moment to close by itself (keeps its WhatsApp login intact), then end what is left - off the screen's thread
        _ = Task.Run(() =>
        {
            try { if (!p.HasExited && !p.WaitForExit(3000)) p.Kill(entireProcessTree: true); }
            catch { /* already closed */ }
            finally { p.Dispose(); }
        });
    }

    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
}
