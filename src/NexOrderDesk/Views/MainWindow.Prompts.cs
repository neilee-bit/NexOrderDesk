using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.Views;

/// <summary>
/// 1.0 messages in the middle of the window over a blurred picture of the app: the New Year greeting (once a year, the first
/// start in the first week of January) and the update prompt (Update / Later; "Later" asks again after five and a half hours,
/// checked every half hour while PromoSys is open).
/// </summary>
public partial class MainWindow
{
    private DispatcherTimer? _promptTimer;
    private DateTime _lastUpdateCheck = DateTime.MinValue;
    private bool _updatePromptOpen;

    private void StartPrompts()
    {
        if (SelfTest.IsRunning) return;                          // the self-test opens these itself
        _ = NewYearAsync(DateTime.Now);
        _promptTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
        _promptTimer.Tick += async (_, _) =>
        {
            try
            {
                if (!AppInfo.UpdatesConfigured || !SettingsService.Instance.AutoCheckUpdates) return;
                if (DateTime.Now - _lastUpdateCheck > TimeSpan.FromHours(6)) await CheckUpdatesQuietlyAsync();
                else await PromptUpdateAsync();
            }
            catch { }
        };
        _promptTimer.Start();
        Closed += (_, _) => _promptTimer?.Stop();
    }

    /// <summary>Checks GitHub without any window; a new version → the profile menu highlight and the prompt.</summary>
    private async Task CheckUpdatesQuietlyAsync()
    {
        _lastUpdateCheck = DateTime.Now;
        var r = await UpdateService.CheckAsync();
        UpdateNotice.Set(r.State == UpdateState.Available && r.Manifest != null ? r : null);
        await PromptUpdateAsync();
    }

    /// <summary>The update prompt, unless "Later" was chosen less than five and a half hours ago.</summary>
    internal async Task PromptUpdateAsync()
    {
        if (_updatePromptOpen || !UpdateNotice.ShouldPrompt(DateTime.Now) || !IsVisible || WindowState == WindowState.Minimized) return;
        _updatePromptOpen = true;
        try
        {
            var m = UpdateNotice.Latest!.Manifest!;
            var notes = string.Join("\n", (m.ReleaseNotes ?? "").Split('\n').Select(l => l.Trim().TrimStart('-', '*', '#', ' ').Trim())
                                                                .Where(l => l.Length > 3).Take(4).Select(l => "•  " + (l.Length > 90 ? l[..88] + "…" : l)));
            UIElement? extra = null;
            if (notes.Length > 0)
            {
                var box = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9) };
                box.SetResourceReference(Border.BackgroundProperty, "ShellCard");
                var tb = new TextBlock { Text = notes, FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
                tb.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
                box.Child = tb;
                extra = box;
            }
            var key = await CenterPrompt.ShowAsync(this, "\uE896", $"PromoSys {m.Version} is ready",
                "A new version is waiting. Updating takes about a minute; your work is saved first.", extra,
                new CenterPrompt.Choice("Later", "later"), new CenterPrompt.Choice("Update now", "update", Main: true));
            if (key == "update") UpdateWindow.Open(UpdateNotice.Latest);
            else UpdateNotice.Later(DateTime.Now);
        }
        finally { _updatePromptOpen = false; }
    }

    /// <summary>True in the first week of January when this person has not seen this year's greeting yet.</summary>
    internal static bool NewYearDue(DateTime now, int shownYear) => now.Month == 1 && now.Day <= 7 && now.Year >= 2027 && shownYear < now.Year;

    internal async Task NewYearAsync(DateTime now)
    {
        var p = UiPrefs.Instance;
        int shown = p.NewYearShownBy.TryGetValue(AppSession.User?.Id ?? "", out var y) ? y : 0;
        if (!NewYearDue(now, shown)) return;
        p.NewYearShownBy[AppSession.User?.Id ?? ""] = now.Year; p.Save();
        var first = (AppSession.User?.DisplayName ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        var line = new TextBlock { Text = "\u201C" + DailyQuote.NewYearLine(AppSession.User?.Id ?? "", now.Year) + "\u201D", FontSize = 14, FontStyle = FontStyles.Italic,
                                   TextWrapping = TextWrapping.Wrap };
        line.SetResourceReference(TextBlock.ForegroundProperty, "BrandText");
        await CenterPrompt.ShowAsync(this, "\uE734", $"Happy New Year {now.Year}{(first.Length > 0 ? ", " + first : "")}!",
            "Thank you for every order you helped finish last year. Wishing you and your family a healthy, happy year ahead.", line,
            new CenterPrompt.Choice("Thank you", "ok", Main: true));
    }
}
