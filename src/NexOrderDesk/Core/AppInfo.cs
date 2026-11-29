using System.IO;
using System.Reflection;
namespace NexOrderDesk.Core;

/// <summary>Version and release information compiled into the app (from Directory.Build.props / the release build).</summary>
public static class AppInfo
{
    private static readonly Assembly Asm = Assembly.GetEntryAssembly() ?? typeof(AppInfo).Assembly;

    /// <summary>Installed version, e.g. "2.7.0" (MAJOR.MINOR.PATCH).</summary>
    public static string Version { get; } = ReadVersion();

    /// <summary>"owner/repo" of the GitHub repository that hosts releases, or "" when online updates are not configured.</summary>
    public static string UpdateRepository { get; } = ReadRepo();

    /// <summary>"light" (needs .NET 8 Desktop Runtime) or "full" (self-contained) - the updater installs the same kind.</summary>
    public static string Distribution { get; } = Meta("Distribution") is { Length: > 0 } d ? d.ToLowerInvariant() : "light";

    public static bool UpdatesConfigured => UpdateRepository.Length > 0;

    /// <summary>Tag prefix of this app's releases ("promosys-v"), or "" = the repository's "latest" release.</summary>
    public static string UpdateTagPrefix { get; } = Meta("UpdateTagPrefix") is { Length: > 0 } p && p.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.') ? p : "";

    /// <summary>Product name shown everywhere (window title, messages, installer).</summary>
    public const string ProductName = "PromoSys Trial";

    /// <summary>"v0.1" for 0.1.0, "v0.1.2" for 0.1.2.</summary>
    public static string DisplayVersion
    {
        get
        {
            var v = Parse(Version);
            if (v == null) return "v" + Version;
            return v.Build > 0 ? $"v{v.Major}.{v.Minor}.{v.Build}" : $"v{v.Major}.{v.Minor}";
        }
    }

    /// <summary>"PromoSys Trial v0.1".</summary>
    public static string Title => $"{ProductName} {DisplayVersion}";

    /// <summary>Settings, cache and logs: %LocalAppData%\PromoSys (kept by updates and uninstall).</summary>
    public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromoSys");

    /// <summary>NexOrderDesk 2.x data folder - option lists, customers and order types are copied from it on first start.</summary>
    public static string LegacyDataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexOrderDesk");

    private static string? Meta(string key) =>
        Asm.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value;

    private static string ReadVersion()
    {
        var info = Asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info)) return info.Split('+')[0].Trim();
        var v = Asm.GetName().Version;
        return v == null ? "0.0.0" : $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
    }

    private static string ReadRepo()
    {
        var r = (Meta("UpdateRepository") ?? "").Trim().Trim('/');
        // must look like owner/repo and not be the placeholder
        if (r.Equals("OWNER/REPO", StringComparison.OrdinalIgnoreCase)) return "";
        var parts = r.Split('/');
        return parts.Length == 2 && parts.All(p => p.Length > 0 && p.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.')) ? r : "";
    }

    /// <summary>Parses "2.7.1" / "v2.7.1" into a comparable version (null if invalid).</summary>
    public static System.Version? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim().TrimStart('v', 'V').Split('+', '-')[0];
        var p = s.Split('.');
        if (p.Length < 2 || p.Length > 4) return null;
        var n = new int[3];
        for (int i = 0; i < 3; i++)
            if (i < p.Length) { if (!int.TryParse(p[i], out n[i]) || n[i] < 0) return null; }
        return new System.Version(n[0], n[1], n[2]);
    }
}
