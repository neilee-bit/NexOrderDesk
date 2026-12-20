using System.IO;
using System.Text.Json;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Data;
namespace NexOrderDesk.Services;

/// <summary>
/// The Admin's company-wide settings, kept online in the small app_settings table and read by every PC:
///   "storage"  - where order files are kept (company server folder or online)
///   "options"  - the default option lists and order types for all sections (versioned; a PC applies a newer version once)
/// The last values are also cached on this PC so the company server folder is known before signing in.
/// </summary>
public static class CentralSync
{
    private static string CachePath => Path.Combine(AppInfo.DataDir, "central.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static int StorageVersion { get; private set; }
    public static int OptionsVersion { get; private set; }
    public static string OptionsBy { get; private set; } = "";
    public static DateTimeOffset? OptionsAt { get; private set; }

    /// <summary>Loads the cached storage setting (start-up, before sign-in).</summary>
    public static void LoadCache()
    {
        try
        {
            if (!File.Exists(CachePath)) return;
            var c = JsonSerializer.Deserialize<StorageConfig>(File.ReadAllText(CachePath), Json);
            if (c != null) FileStore.Apply(c);
        }
        catch { /* no cache: online storage until the first sync */ }
    }

    /// <summary>Reads the central settings. Returns a short message when new Admin options were applied (else null).
    /// Must run on the UI thread (option lists are bound to the sheets).</summary>
    public static async Task<string?> PullAsync()
    {
        var all = await PromoApi.Instance.SettingsAsync();
        string? message = null;
        foreach (var s in all)
        {
            if (s.Key == "storage")
            {
                StorageVersion = s.Version;
                var c = FileStore.Parse(s.Value);
                if (c.Mode != FileStore.Config.Mode || c.Path != FileStore.Config.Path || c.Url != FileStore.Config.Url || c.Key != FileStore.Config.Key)
                {
                    FileStore.Apply(c);
                    try { Directory.CreateDirectory(AppInfo.DataDir); File.WriteAllText(CachePath, JsonSerializer.Serialize(c, Json)); } catch { }
                }
            }
            else if (s.Key == "order_types_shared")
            {
                // v0.7.3 order types added or renamed by the Order Clerk / Admin: new ones join this PC's list, shared ones follow her names
                if (s.Version > UiPrefs.Instance.SharedTypesVersion && s.Value.ValueKind == JsonValueKind.Array)
                {
                    var types = s.Value.Deserialize<List<Data.OrderTypeDto>>(Json) ?? new();
                    if (MergeSharedTypes(types) > 0) message ??= "New order types were added by the Order Clerk.";
                    UiPrefs.Instance.SharedTypesVersion = s.Version; UiPrefs.Instance.Save();
                }
            }
            else if (s.Key == "options")
            {
                OptionsVersion = s.Version; OptionsBy = s.UpdatedByName; OptionsAt = s.UpdatedAt;
                var settings = SettingsService.Instance;
                if (s.Version > settings.CentralOptionsVersion && s.Value.ValueKind == JsonValueKind.Object)
                {
                    var dto = s.Value.Deserialize<SettingsDto>(Json);
                    if (dto != null)
                    {
                        settings.ApplyCentral(dto, s.Version);
                        message = $"The Admin updated the default option lists (version {s.Version}).";
                    }
                }
            }
        }
        return message;
    }

    /// <summary>v0.7.3 adds the shared order types this PC does not have and updates the ones it has; returns how many were added.</summary>
    public static int MergeSharedTypes(IEnumerable<Data.OrderTypeDto> types)
    {
        var settings = SettingsService.Instance;
        int added = 0;
        foreach (var t in types.Where(t => t.Id.Length > 0 && t.Name.Length > 0))
        {
            var layout = Enum.TryParse<Models.SheetLayout>(t.Layout, true, out var l) ? l : Models.SheetLayout.Tops;
            var have = settings.OrderTypes.FirstOrDefault(x => x.Id == t.Id);
            if (have == null) { settings.OrderTypes.Add(new Models.OrderTypeDef(t.Id, t.Name, t.SheetTitle.Length > 0 ? t.SheetTitle : t.Name.ToUpperInvariant() + " SPECIFICATION SHEET", t.AccentHex, layout, t.Icon)); added++; }
            else
            {
                have.Name = t.Name; if (t.SheetTitle.Length > 0) have.SheetTitle = t.SheetTitle; have.Layout = layout;
            }
        }
        settings.Save();
        return added;
    }

    /// <summary>v0.7.3 the Order Clerk / Admin shares this PC's order types (names, sheet titles, colours, layouts, icons).</summary>
    public static async Task ShareOrderTypesAsync()
    {
        if (!AppSession.IsOnline || !(AppSession.CanUseClerk || AppSession.IsAdmin)) return;
        try
        {
            var dtos = SettingsService.Instance.OrderTypes.Select(t => new Data.OrderTypeDto
            { Id = t.Id, Name = t.Name, SheetTitle = t.SheetTitle, AccentHex = t.AccentHex, Layout = t.Layout.ToString(), Icon = t.IconKey }).ToList();
            await PromoApi.Instance.ShareOrderTypesAsync(dtos);
        }
        catch (CloudException) { /* shared next time */ }
    }

    /// <summary>Admin: publishes this PC's option lists and order types as the company default for every section.</summary>
    public static async Task<int> PublishOptionsAsync()
    {
        var current = (await PromoApi.Instance.SettingsAsync()).FirstOrDefault(s => s.Key == "options");
        int version = (current?.Version ?? 0) + 1;
        var dto = SettingsService.Instance.OptionsDto();
        var value = JsonSerializer.SerializeToElement(dto);
        await PromoApi.Instance.SaveSettingAsync("options", value, version, AppSession.UserName);
        SettingsService.Instance.CentralOptionsVersion = version;
        SettingsService.Instance.Save();
        OptionsVersion = version; OptionsBy = AppSession.UserName; OptionsAt = DateTimeOffset.Now;
        return version;
    }

    /// <summary>Admin: sets where order files are kept for every PC.</summary>
    public static async Task SaveStorageAsync(StorageConfig c)
    {
        var value = JsonSerializer.SerializeToElement(c);
        await PromoApi.Instance.SaveSettingAsync("storage", value, StorageVersion + 1, AppSession.UserName);
        StorageVersion++;
        FileStore.Apply(c);
        try { Directory.CreateDirectory(AppInfo.DataDir); File.WriteAllText(CachePath, JsonSerializer.Serialize(c, Json)); } catch { }
    }
}
