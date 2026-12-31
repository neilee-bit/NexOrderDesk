using System.IO;
using System.Text.Json;
using NexOrderDesk.Core;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.6 personal settings of this PC user: day / night mode, side bar, the daily quote, the sign-in time (12-hour rule)
/// and the quotation signature. Kept in %LocalAppData%\PromoSys\ui.json (not in the shared option lists).
/// </summary>
public sealed class UiPrefs
{
    public bool NightMode { get; set; } = true;
    public bool SideCollapsed { get; set; }
    public string QuoteDay { get; set; } = "";
    public string QuoteText { get; set; } = "";
    public string QuoteAuthor { get; set; } = "";
    /// <summary>When the current person signed in (UTC) - everyone except the Admin and the Owners is signed out after 12 hours.</summary>
    public DateTimeOffset? SignedInAt { get; set; }
    public string SignedInUser { get; set; } = "";
    public Dictionary<string, Signature> Signatures { get; set; } = new();
    /// <summary>v0.7 everyone who signed a quotation on this PC (name, position, phone), newest first - suggested while typing.</summary>
    public List<Signature> Signers { get; set; } = new();
    public string AgentModel { get; set; } = "";
    /// <summary>v0.6.1: declined orders whose message was marked as noticed ("orderId@declined time").</summary>
    public HashSet<string> NoticedDeclines { get; set; } = new();
    /// <summary>v0.6.1: animations - "off", "subtle" or "full".</summary>
    public string Animations { get; set; } = "on";
    /// <summary>v0.6.2: the company animation style the Admin picked (simple / flow / showcase), remembered for the next start.</summary>
    public string AnimStyle { get; set; } = "simple";
    /// <summary>v0.6.4 Lite mode (default on): simple animations, no shadows, 30 fps - for older PCs.</summary>
    public bool LiteMode { get; set; } = true;
    /// <summary>1.0.3 when each person's Marketing guide week started (their first Submit on this PC).</summary>
    public Dictionary<string, DateTime> GuideStart { get; set; } = new();
    /// <summary>1.0.3 each person's display size (My profile), 1 = normal.</summary>
    public Dictionary<string, double> DisplaySize { get; set; } = new();
    /// <summary>1.0.4 the "Liquid glass" look (My profile → Appearance), off by default.</summary>
    public bool LiquidGlass { get; set; }
    /// <summary>1.0.5 the glass look (Midnight Crystal by default), each look's own settings, saved presets, appearance, quality.</summary>
    public GlassConfig GlassSettings { get; set; } = new();
    /// <summary>v0.6.5 the main window's last place and size (left, top, width, height) - used only when it still fits the screen.</summary>
    public double[]? MainBounds { get; set; }
    public bool MainMaximized { get; set; }
    /// <summary>v0.6.5 desktop notifications (My profile).</summary>
    public bool NotifyEnabled { get; set; } = true;
    public string NotifyCorner { get; set; } = "br";
    public int NotifyMax { get; set; } = 3;
    public int NotifySeconds { get; set; } = 10;
    /// <summary>v0.7.3 every PC moved once to 10 seconds (the new default for all notifications).</summary>
    public bool NotifySeconds10 { get; set; }
    /// <summary>v0.7.3 the shared order types already merged on this PC.</summary>
    public int SharedTypesVersion { get; set; }
    /// <summary>1.0 the accent colour (My profile → Appearance): "ocean", "gold" or a palette key with its colour.</summary>
    public string AccentKey { get; set; } = Core.Accent.DefaultKey;
    public string AccentHex { get; set; } = "";
    /// <summary>1.0 the last accent colours picked (newest first).</summary>
    public List<string> AccentRecent { get; set; } = new();
    /// <summary>1.0 the update prompt: "Later" until this time.</summary>
    public DateTime? UpdateLaterUntil { get; set; }
    public string UpdateLaterVersion { get; set; } = "";
    /// <summary>1.0 the New Year greeting: the year it was last shown, per account (a shared PC greets everyone).</summary>
    public Dictionary<string, int> NewYearShownBy { get; set; } = new();
    /// <summary>v0.7.4 pop-ups paused (do not disturb) until this time; the bell still collects everything.</summary>
    public DateTime? NotifyPausedUntil { get; set; }
    /// <summary>v0.7.4 kinds of message that never pop up (they still go under the bell): orders, approvals, payments, tasks, other.</summary>
    public List<string> NotifyMuted { get; set; } = new();
    /// <summary>v0.6.11 play the notification sound.</summary>
    public bool NotifySound { get; set; } = true;
    /// <summary>v0.6.5 "PromoSys is still running in the tray" was shown once.</summary>
    /// <summary>v0.7 "Start with Windows" was set once (on by default); after that it is the person's choice.</summary>
    public bool StartupDecided { get; set; }
    public bool TrayHintShown { get; set; }
    /// <summary>v0.6.1: the greeting / quote of this part of the day (morning, afternoon, evening, night).</summary>
    public string QuoteSlot { get; set; } = "";
    /// <summary>v0.7.1 the Home lines shown in this round (each once before any comes back).</summary>
    public List<int> QuotesSeen { get; set; } = new();
    /// <summary>v0.7.1 the marketing team as last loaded (offline).</summary>
    public List<string> MarketingTeam { get; set; } = new();
    /// <summary>v0.7.1 forgotten-order questions answered "Ongoing" (or not answered): ask again after this time.</summary>
    public Dictionary<string, DateTime> ForgottenSnooze { get; set; } = new();
    /// <summary>v0.6.2: day + user of the last "Welcome" (after that it says "Welcome back").</summary>
    public string LastWelcome { get; set; } = "";
    /// <summary>v0.6.9 Order Progress as picture cards (true) or as lines (false).</summary>
    public bool ProgressGrid { get; set; }
    /// <summary>v0.6.11 Finance Checking: the list order ("sent", "sent_old", "modified", "number", "delivery") and compact rows.</summary>
    public string FinanceSort { get; set; } = "sent";
    public bool FinanceCompact { get; set; }
    /// <summary>v0.6.11 Order Progress / Payment Management view and sort ("large", "medium", "small", "list", "details", "compact").</summary>
    public string ProgressView { get; set; } = "";
    public string ProgressSort { get; set; } = "delivery";
    public string PaymentsView { get; set; } = "";
    public string PaymentsSort { get; set; } = "delivery";
    public bool PaymentsCompact { get; set; }
    public bool ProgressCompact { get; set; }
    /// <summary>v0.6.12 Tasks: "board" or "list", the list sort, ask before moving a card.</summary>
    public string TasksView { get; set; } = "board";
    public string TasksSort { get; set; } = "priority";
    public bool TasksConfirmMoves { get; set; } = true;

    public sealed class Signature
    {
        public string Name { get; set; } = "";
        public string Title { get; set; } = "";
        public string Phone { get; set; } = "";
    }

    private static readonly string FilePath = Path.Combine(AppInfo.DataDir, "ui.json");
    private static UiPrefs? _instance;
    public static UiPrefs Instance => _instance ??= Load();

    private static UiPrefs Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<UiPrefs>(File.ReadAllText(FilePath)) ?? new(); }
        catch { }
        return new UiPrefs();
    }

    public void Save()
    {
        try { Directory.CreateDirectory(AppInfo.DataDir); File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); }
        catch { }
    }
}
