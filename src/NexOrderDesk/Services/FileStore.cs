using System.IO;
using System.Text.Json;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>Where order files are kept: the company server (a shared network folder) or online (Supabase storage).</summary>
public sealed class StorageConfig
{
    /// <summary>"network" = company server folder, "cloud" = online.</summary>
    public string Mode { get; set; } = "cloud";
    /// <summary>Shared folder, e.g. \\192.168.1.20\PromoSys or \\SERVER\PromoSys.</summary>
    public string Path { get; set; } = "";
    public bool IsNetwork => Mode == "network" && Path.Trim().Length > 2;
}

/// <summary>
/// Order files - PDFs, pictures on sheets, advance-sheet attachments - on the company server when Admin chose a shared
/// folder (Admin → Storage), otherwise online. Files on the server are referenced as "lan:…" (relative to the folder),
/// online files by their plain path, so orders made before the switch keep working.
///
/// Company server layout:  &lt;folder&gt;\files\{documents|attachments|sheet-assets}\…,  \archive\…,  \backups\…
/// Every PC of the company uses the same folder (same server IP), so all of them see the same files. File names are
/// unique (content hash or time + id), so two PCs never overwrite each other's files.
/// </summary>
public static class FileStore
{
    public const string LanPrefix = "lan:";
    public static StorageConfig Config { get; private set; } = new();
    public static bool UseNetwork => Config.IsNetwork;
    public static string Root => Config.Path.Trim().TrimEnd('\\', '/');

    /// <summary>Raised when a file had to go online because the company server was not reachable.</summary>
    public static event Action<string>? Fallback;

    public static void Apply(StorageConfig c) => Config = c;

    public static StorageConfig Parse(JsonElement e)
    {
        try { return e.Deserialize<StorageConfig>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new(); }
        catch { return new(); }
    }

    public static bool IsLan(string? reference) => reference != null && reference.StartsWith(LanPrefix, StringComparison.OrdinalIgnoreCase);

    public static string LocalPath(string bucket, string relPath) =>
        System.IO.Path.Combine(Root, "files", bucket, relPath.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>True when the company server folder can be read and written.</summary>
    public static async Task<(bool Ok, string Message)> TestAsync(string path)
    {
        try
        {
            return await Task.Run(() =>
            {
                var root = path.Trim().TrimEnd('\\', '/');
                if (!Directory.Exists(root)) return (false, $"The folder {root} was not found or the server is not reachable.");
                Directory.CreateDirectory(System.IO.Path.Combine(root, "files"));
                var test = System.IO.Path.Combine(root, "files", $".write-test-{Environment.MachineName}-{Guid.NewGuid():N}.tmp");
                File.WriteAllText(test, "PromoSys");
                var back = File.ReadAllText(test);
                File.Delete(test);
                return back == "PromoSys" ? (true, "The company server folder works (read and write).") : (false, "The folder could not be read back.");
            }).ConfigureAwait(false);
        }
        catch (Exception ex) { return (false, "No access to the folder: " + ex.Message); }
    }

    /// <summary>Saves a file; returns the reference to store with the order ("lan:…" on the company server).</summary>
    public static async Task<string> SaveAsync(string bucket, string relPath, byte[] data, string contentType)
    {
        if (UseNetwork)
        {
            try
            {
                await Task.Run(() => WriteAtomic(LocalPath(bucket, relPath), data)).ConfigureAwait(false);
                return LanPrefix + bucket + "/" + relPath;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Fallback?.Invoke($"The company server ({Root}) was not reachable - the file was saved online instead.");
            }
        }
        await CloudClient.Instance.UploadAsync(bucket, relPath, data, contentType, upsert: false).ConfigureAwait(false);
        return relPath;
    }

    /// <summary>Reads a file by its reference (company server or online).</summary>
    public static async Task<byte[]> LoadAsync(string bucket, string reference)
    {
        if (IsLan(reference))
        {
            var rel = reference[LanPrefix.Length..];
            int slash = rel.IndexOf('/');
            var b = slash > 0 ? rel[..slash] : bucket;
            var path = LocalPath(b, slash > 0 ? rel[(slash + 1)..] : rel);
            if (!UseNetwork) throw new CloudException("This file is on the company server, which is not set up on this PC (Admin → Storage).");
            try { return await File.ReadAllBytesAsync(path).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { throw new CloudException($"The company server is not reachable ({Root}). Connect to the company network and try again."); }
        }
        return await CloudClient.Instance.DownloadAsync(bucket, reference).ConfigureAwait(false);
    }

    /// <summary>Writes to a temporary name first and then renames, so other PCs never read a half-written file.</summary>
    public static void WriteAtomic(string path, byte[] data)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        if (File.Exists(path) && new FileInfo(path).Length == data.Length) return;      // same content already there
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, overwrite: true);
    }

    public static void WriteAtomicText(string path, string text) =>
        WriteAtomicAlways(path, System.Text.Encoding.UTF8.GetBytes(text));

    /// <summary>Like WriteAtomic but always replaces (records that change).</summary>
    public static void WriteAtomicAlways(string path, byte[] data)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, overwrite: true);
    }
}
