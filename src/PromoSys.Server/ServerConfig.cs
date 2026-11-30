using System.Security.Cryptography;
using System.Text.Json;
namespace PromoSys.Server;

/// <summary>server.json (in %ProgramData%\PromoSysServer, or the path given with --config).</summary>
public sealed class ServerConfig
{
    /// <summary>TCP port the PromoSys apps connect to (http://SERVER-IP:PORT).</summary>
    public int Port { get; set; } = 8765;
    /// <summary>Where order files, the archive and backups of online data are kept.</summary>
    public string DataPath { get; set; } = DefaultDataPath();
    /// <summary>Second disk / USB drive for the nightly backup copy ("" = no backup copy).</summary>
    public string BackupPath { get; set; } = "";
    /// <summary>Hour of the nightly backup (0-23, local time).</summary>
    public int BackupHour { get; set; } = 21;
    /// <summary>Daily archive snapshots kept in the backup folder.</summary>
    public int KeepSnapshots { get; set; } = 30;
    /// <summary>Shared key the apps send (Admin enters it in PromoSys: Admin → Company server).</summary>
    public string ApiKey { get; set; } = "";
    /// <summary>Largest single file accepted (MB).</summary>
    public int MaxFileMb { get; set; } = 200;
    /// <summary>Name shown in the apps.</summary>
    public string Name { get; set; } = Environment.MachineName;

    /// <summary>D:\PromoSysData (the data disk); C:\PromoSysData only when the PC has no fixed D: drive.</summary>
    public static string DefaultDataPath()
    {
        if (!OperatingSystem.IsWindows()) return Path.Combine(AppContext.BaseDirectory, "PromoSysData");
        try { var d = new DriveInfo("D"); if (d.IsReady && d.DriveType == DriveType.Fixed) return @"D:\PromoSysData"; } catch { }
        return @"C:\PromoSysData";
    }

    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PromoSysServer", "server.json");

    public static ServerConfig Load(string path)
    {
        ServerConfig c;
        if (File.Exists(path)) c = JsonSerializer.Deserialize<ServerConfig>(File.ReadAllText(path), Json) ?? new ServerConfig();
        else c = new ServerConfig();
        bool changed = !File.Exists(path);
        if (string.IsNullOrWhiteSpace(c.ApiKey)) { c.ApiKey = NewKey(); changed = true; }
        if (changed)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(c, Json));
        }
        return c;
    }

    /// <summary>"PSK-XXXX-XXXX-XXXX-XXXX" (no easily confused letters).</summary>
    public static string NewKey()
    {
        const string abc = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var b = RandomNumberGenerator.GetBytes(16);
        var chars = b.Select(x => abc[x % abc.Length]).ToArray();
        return "PSK-" + string.Join("-", Enumerable.Range(0, 4).Select(i => new string(chars, i * 4, 4)));
    }
}
