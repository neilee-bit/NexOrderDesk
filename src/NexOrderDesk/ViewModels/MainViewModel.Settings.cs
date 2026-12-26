using System.Text.Json.Serialization;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.ViewModels;

/// <summary>v0.6.2 company setting "animations": the style the Admin picked for everyone (simple / flow / showcase).</summary>
public sealed class AnimationSetting
{
    [JsonPropertyName("style")] public string Style { get; set; } = "simple";
}

public partial class MainViewModel
{
    /// <summary>1.0 a feature switch changed: the side bar and sections follow.</summary>
    private void OnFeatures()
    {
        foreach (var n in new[] { nameof(CanSeeQuotes), nameof(CanSeeTasks), nameof(CanSeeReports), nameof(CanSeeProducts), nameof(CanSeeCustomers),
                                  nameof(CanSeeBuildBrain), nameof(CanSeeCalendar), nameof(CanUseCustomers), nameof(ShowSchedule) })
            OnPropertyChanged(n);
    }
    /// <summary>1.0 the Daily schedule button in Order progress.</summary>
    /// <summary>1.0.1 only for those who complete orders (Admin, Production Manager, Final approval) and the Order Clerk.</summary>
    public bool ShowSchedule => Services.Features.On("schedule") && (Cloud.AppSession.User?.SeesSchedule ?? false);
    /// <summary>The company animation style (checked now and then with the other company settings).</summary>
    internal static async Task LoadCompanySettingsAsync()
    {
        try { if ((await PromoApi.Instance.SettingAsync<AnimationSetting>("animations"))?.Style is { } st) Core.Motion.Style = st; }
        catch { /* offline: keep the last one */ }
        await Services.Features.LoadAsync();                  // 1.0 feature switches
    }

    /// <summary>
    /// v0.7 WhatsApp Web inside PromoSys was removed for good: its browser profile (often a few hundred MB on disk) is
    /// deleted once from this PC.
    /// </summary>
    internal static void RemoveOldWhatsAppData()
    {
        if (Core.SelfTest.IsRunning) return;
        _ = Task.Run(() =>
        {
            try
            {
                var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromoSys", "WhatsApp");
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
            }
            catch { /* in use or already gone: tried again next start */ }
        });
    }
}
