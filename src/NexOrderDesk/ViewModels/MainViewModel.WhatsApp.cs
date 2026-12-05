using System.Text.Json.Serialization;
using NexOrderDesk.Cloud;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>v0.6.1 company setting "whatsapp_web": the Admin switches WhatsApp Web inside PromoSys on or off (still testing).</summary>
public sealed class WhatsAppSetting
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
}

/// <summary>v0.6.1: WhatsApp Web inside the app - each person links their own WhatsApp once, then it connects by itself.</summary>
public partial class MainViewModel
{
    private bool _waEnabled;
    private int _waUnread;

    /// <summary>The Admin switched it on (Admin → Company server → Testing features).</summary>
    public bool CanSeeWhatsApp => _waEnabled && AppSession.User is { Active: true };
    public bool IsWhatsAppSection { get => _section == AppSection.WhatsApp; set { if (value) Section = AppSection.WhatsApp; else OnPropertyChanged(); } }

    /// <summary>Unread chats (from the WhatsApp page title, e.g. "(3) WhatsApp").</summary>
    public int WhatsAppUnread { get => _waUnread; set { if (Set(ref _waUnread, value)) OnPropertyChanged(nameof(HasWhatsAppUnread)); } }
    public bool HasWhatsAppUnread => _waUnread > 0 && CanSeeWhatsApp;

    /// <summary>Raised when WhatsApp should connect in the background (the person linked it on this PC before).</summary>
    public event Action? WhatsAppPrewarm;

    /// <summary>"(3) WhatsApp" → 3.</summary>
    public static int UnreadFromTitle(string? title)
    {
        var m = System.Text.RegularExpressions.Regex.Match(title ?? "", @"^\((\d+)\)");
        return m.Success && int.TryParse(m.Groups[1].Value, out var n) ? n : 0;
    }

    /// <summary>Called by the WhatsApp page once it is open: remember that this person uses it on this PC.</summary>
    public void WhatsAppOpened()
    {
        var id = AppSession.User?.Id ?? "";
        if (id.Length > 0 && UiPrefs.Instance.WhatsAppUsers.Add(id)) UiPrefs.Instance.Save();
    }

    internal async Task LoadWhatsAppFlagAsync()
    {
        bool on;
        try { on = (await PromoApi.Instance.SettingAsync<WhatsAppSetting>("whatsapp_web"))?.Enabled == true; }
        catch { return; }      // offline: keep what we have
        if (on == _waEnabled) return;
        _waEnabled = on;
        OnPropertyChanged(nameof(CanSeeWhatsApp)); OnPropertyChanged(nameof(HasWhatsAppUnread));
        if (!on && _section == AppSection.WhatsApp) Section = AppSection.Home;
        if (on && UiPrefs.Instance.WhatsAppUsers.Contains(AppSession.User?.Id ?? "")) WhatsAppPrewarm?.Invoke();
    }
}
