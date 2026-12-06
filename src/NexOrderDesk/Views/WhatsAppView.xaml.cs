using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using NexOrderDesk.Cloud;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>
/// v0.6.1 WhatsApp Web inside PromoSys. Every PromoSys user gets their own browser profile on this PC
/// (%LocalAppData%\PromoSys\WhatsApp\&lt;user&gt;), so the WhatsApp link is kept like in a browser and two people on one PC never see each other's chats.
/// </summary>
public partial class WhatsAppView : UserControl
{
    public const string Address = "https://web.whatsapp.com/";

    /// <summary>v0.6.3 a light, single browser for WhatsApp: one page process (no spare or extra site processes), no back/forward
    /// page cache, no extensions, sync, translation, shopping or background updates, a small disk cache.</summary>
    public const string LightArguments =
        "--disable-background-networking --disable-component-update --disable-sync --disable-extensions --no-first-run " +
        "--disable-default-apps --disable-site-isolation-trials --renderer-process-limit=1 --disk-cache-size=67108864 " +
        "--disable-features=msSmartScreenProtection,AutofillServerCommunication,msEdgeShopping,msWebOOUI,msPdfOOUI,Translate," +
        "SpareRendererForSitePerProcess,BackForwardCache,MediaRouter,OptimizationHints,InterestFeedContentSuggestions";
    private Microsoft.Web.WebView2.Wpf.WebView2? _web;
    private string? _forUser;
    private bool _starting;
    private int _browserPid;

    public WhatsAppView()
    {
        InitializeComponent();
        IsVisibleChanged += async (_, e) =>
        {
            bool shown = (bool)e.NewValue;
            // v0.6.2: while another section is open WhatsApp keeps its connection with as little memory as possible
            try { if (_web?.CoreWebView2 != null) _web.CoreWebView2.MemoryUsageTargetLevel = shown ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low; }
            catch { /* older runtime */ }
            if (shown) await OpenAsync();
        };
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.F5) { OnReload(this, new RoutedEventArgs()); e.Handled = true; } };
    }

    /// <summary>v0.6.4 opens WhatsApp where this person wants it: inside PromoSys (Automatic) or in their browser's own window.</summary>
    public async Task OpenAsync()
    {
        if (Services.WhatsAppBrowsers.Chosen is { } b)
        {
            if (_web != null) Shutdown();                 // only one WhatsApp: the built-in one closes
            Host.Visibility = Visibility.Collapsed;
            Placeholder.Visibility = Visibility.Visible;
            ShowExternal.Visibility = Visibility.Visible;
            PlaceholderText.Text = Services.WhatsAppBrowsers.Open(b, AppSession.User?.Id ?? "");
            return;
        }
        Services.WhatsAppBrowsers.Stop();
        ShowExternal.Visibility = Visibility.Collapsed;
        Host.Visibility = Visibility.Visible;
        await StartAsync();
    }

    private async void OnShowExternal(object sender, RoutedEventArgs e) => await OpenAsync();

    /// <summary>This person's WhatsApp profile folder on this PC.</summary>
    public static string ProfileDir(string userId)
    {
        var safe = string.Concat((userId ?? "").Where(c => char.IsLetterOrDigit(c) || c == '-'));
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromoSys", "WhatsApp", safe.Length > 0 ? safe : "default");
    }

    /// <summary>Opens WhatsApp Web (also called in the background after the sign-in when the person linked it before).</summary>
    public async Task StartAsync()
    {
        var uid = AppSession.User?.Id ?? "";
        if (uid.Length == 0 || _starting || (_web != null && _forUser == uid)) return;
        _starting = true;
        try
        {
            Close();
            PlaceholderText.Text = "Opening WhatsApp Web…";
            Placeholder.Visibility = Visibility.Visible;
            var dir = ProfileDir(uid);
            Directory.CreateDirectory(dir);
            // v0.6.3 a light, single browser for WhatsApp: one page process (no spare or extra site processes), no back/forward
            // page cache, no extensions, sync, translation, shopping or background updates, a small disk cache
            var options = new CoreWebView2EnvironmentOptions(LightArguments);
            var env = await CoreWebView2Environment.CreateAsync(null, dir, options);
            var web = new Microsoft.Web.WebView2.Wpf.WebView2();
            Host.Child = web;
            await web.EnsureCoreWebView2Async(env);
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            // links in chats open in the normal browser, WhatsApp itself stays here
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                try { if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http")) Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); }
                catch { /* no browser */ }
            };
            core.DocumentTitleChanged += (_, _) => { if (DataContext is MainViewModel vm) vm.WhatsAppUnread = MainViewModel.UnreadFromTitle(core.DocumentTitle); };
            // the page process ended (out of memory, update...): load it once more instead of a dead panel
            core.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) { Dispatcher.BeginInvoke(new Action(() => { Close(); if (IsVisible) _ = StartAsync(); })); return; }
                if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                    Dispatcher.BeginInvoke(new Action(() => { try { _web?.CoreWebView2?.Reload(); } catch { } }));
            };
            _browserPid = (int)core.BrowserProcessId;
            if (!IsVisible) core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
            core.NavigationCompleted += (_, e) =>
            {
                Placeholder.Visibility = e.IsSuccess ? Visibility.Collapsed : Visibility.Visible;
                if (!e.IsSuccess) PlaceholderText.Text = "WhatsApp Web could not be reached. Check the internet connection and press Reload.";
            };
            core.Navigate(Address);
            _web = web; _forUser = uid;
            if (DataContext is MainViewModel m) m.WhatsAppOpened();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            PlaceholderText.Text = "The Microsoft Edge WebView2 Runtime is missing on this PC. Install it from microsoft.com/edge/webview2 (the full PromoSys setup includes it).";
        }
        catch (Exception ex)
        {
            Close();
            PlaceholderText.Text = "WhatsApp Web could not open: " + ex.Message;
        }
        finally { _starting = false; }
    }

    private void Close()
    {
        if (_web == null) return;
        Host.Child = null;
        try { _web.Dispose(); } catch { /* already gone */ }
        _web = null; _forUser = null;
    }

    /// <summary>
    /// v0.6.3 the Admin switched WhatsApp off, or PromoSys signs out / closes: the browser is closed and its processes end,
    /// so nothing of WhatsApp keeps running or holds memory. (Normally they end by themselves within a moment; if one is still
    /// there after a few seconds it is ended.) It opens again only when someone opens WhatsApp.
    /// </summary>
    public void Shutdown()
    {
        Services.WhatsAppBrowsers.Stop();            // v0.6.4 the browser window too, when that is where it opened
        int pid = _browserPid;
        _browserPid = 0;
        Close();
        Placeholder.Visibility = Visibility.Visible;
        PlaceholderText.Text = "Opening WhatsApp Web…";
        if (DataContext is MainViewModel vm) vm.WhatsAppUnread = 0;
        if (pid <= 0) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(4000);
            try
            {
                using var p = Process.GetProcessById(pid);
                if (!p.HasExited && p.ProcessName.Contains("msedgewebview2", StringComparison.OrdinalIgnoreCase)) p.Kill(entireProcessTree: true);
            }
            catch { /* already ended */ }
        });
    }

    /// <summary>The PromoSys window is minimised: WhatsApp keeps its connection with as little memory as possible.</summary>
    public void Minimised(bool minimised)
    {
        try { if (_web?.CoreWebView2 != null) _web.CoreWebView2.MemoryUsageTargetLevel = minimised || !IsVisible ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal; }
        catch { /* older runtime */ }
    }

    private async void OnReload(object sender, RoutedEventArgs e)
    {
        if (_web?.CoreWebView2 != null) _web.CoreWebView2.Navigate(Address);
        else await StartAsync();
    }
}
