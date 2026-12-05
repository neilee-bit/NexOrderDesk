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
    private Microsoft.Web.WebView2.Wpf.WebView2? _web;
    private string? _forUser;
    private bool _starting;

    public WhatsAppView()
    {
        InitializeComponent();
        IsVisibleChanged += async (_, e) =>
        {
            bool shown = (bool)e.NewValue;
            // v0.6.2: while another section is open WhatsApp keeps its connection with as little memory as possible
            try { if (_web?.CoreWebView2 != null) _web.CoreWebView2.MemoryUsageTargetLevel = shown ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low; }
            catch { /* older runtime */ }
            if (shown) await StartAsync();
        };
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.F5) { OnReload(this, new RoutedEventArgs()); e.Handled = true; } };
    }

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
            // v0.6.2 lighter browser: no extensions, sync, background downloads or extra renderer processes
            var options = new CoreWebView2EnvironmentOptions(
                "--disable-background-networking --disable-component-update --disable-sync --disable-extensions --no-first-run " +
                "--renderer-process-limit=2 --disable-features=msSmartScreenProtection,AutofillServerCommunication,msEdgeShopping,msWebOOUI,msPdfOOUI,Translate");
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

    private async void OnReload(object sender, RoutedEventArgs e)
    {
        if (_web?.CoreWebView2 != null) _web.CoreWebView2.Navigate(Address);
        else await StartAsync();
    }
}
