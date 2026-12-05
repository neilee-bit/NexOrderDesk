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
        IsVisibleChanged += async (_, e) => { if ((bool)e.NewValue) await StartAsync(); };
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
            var env = await CoreWebView2Environment.CreateAsync(null, dir);
            var web = new Microsoft.Web.WebView2.Wpf.WebView2();
            Host.Child = web;
            await web.EnsureCoreWebView2Async(env);
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = true;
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

    private async void OnUnlink(object sender, RoutedEventArgs e)
    {
        var uid = AppSession.User?.Id ?? "";
        if (uid.Length == 0) return;
        if (MessageBox.Show(Window.GetWindow(this)!, "Remove your WhatsApp login from this PC?\n\nTo stop it everywhere, also remove PromoSys under Linked devices in WhatsApp on your phone.",
                            "WhatsApp", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Close();
        if (DataContext is MainViewModel vm) vm.WhatsAppUnread = 0;
        var dir = ProfileDir(uid);
        for (int i = 0; i < 10 && Directory.Exists(dir); i++)
        {
            await Task.Delay(500);      // the browser needs a moment to let go of its files
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        await StartAsync();             // shows the QR code again
    }
}
