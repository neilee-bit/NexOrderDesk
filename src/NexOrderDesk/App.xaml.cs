using System.IO;
using System.Windows;
using System.Windows.Threading;
namespace NexOrderDesk;

public partial class App : Application
{
    public App()
    {
        // Safety net: an unexpected error shows a message (and is logged) instead of closing the app and losing the order.
        DispatcherUnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += (_, e) => { NexOrderDesk.Services.ErrorReporter.Report("Background task", e.Exception.GetBaseException()); e.SetObserved(); };
        NexOrderDesk.Core.PressFeedback.Enable();             // 1.0 every button gives a small press (under 150 ms)
        NexOrderDesk.Core.TipRules.Install();                 // 1.0.2 tooltips: 500 ms, arrow, 7 px, flip, 240 px, 13 px
    }

    private static bool _selfTest;

    protected override void OnStartup(StartupEventArgs e)
    {
        NexOrderDesk.Core.StartupTrace.Mark("app starting");         // 1.0.1 start-up report
        NexOrderDesk.Core.LiteMode.ApplyAtStart();           // v0.6.4 Lite mode (default): before any animation exists
        // PromoSys.exe --selftest <result file>   (used by the GitHub test build; no window opens)
        int i = Array.FindIndex(e.Args, a => a.Equals("--selftest", StringComparison.OrdinalIgnoreCase));
        if (i >= 0)
        {
            _selfTest = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            base.OnStartup(e);
            var file = i + 1 < e.Args.Length ? e.Args[i + 1] : Path.Combine(Path.GetTempPath(), "PromoSys_selftest.txt");
            try { File.WriteAllText(file, "started\n"); } catch { }
            NexOrderDesk.Core.LiteMode.ApplyEffects();
            Dispatcher.BeginInvoke(new Action(() => Shutdown(NexOrderDesk.Core.SelfTest.Run(file))), DispatcherPriority.Loaded);
            return;
        }
        base.OnStartup(e);
        // v0.6.5 one PromoSys per Windows user: starting it again brings the running one to the front (also from the tray)
        if (!NexOrderDesk.Services.SingleInstance.Claim()) { Shutdown(); return; }
        NexOrderDesk.Services.SingleInstance.Listen(BringToFront);
        NexOrderDesk.Core.LiteMode.ApplyEffects();                                                // v0.6.4 no shadows in Lite mode
        NexOrderDesk.Core.ShellTheme.LoadAccent(NexOrderDesk.Services.UiPrefs.Instance.AccentKey, NexOrderDesk.Services.UiPrefs.Instance.AccentHex);   // 1.0 accent colour
        NexOrderDesk.Core.ShellTheme.LoadGlass(NexOrderDesk.Services.UiPrefs.Instance.LiquidGlass, NexOrderDesk.Services.UiPrefs.Instance.GlassSettings);   // 1.0.4 Liquid glass (off by default)
        NexOrderDesk.Core.ShellTheme.Apply(NexOrderDesk.Services.UiPrefs.Instance.NightMode);   // v0.6 day / night
        ShutdownMode = ShutdownMode.OnExplicitShutdown;    // sign-in window first, the app ends when the main window closes
        NexOrderDesk.Services.CentralSync.LoadCache();     // v0.2: the company server folder is known even before signing in
        NexOrderDesk.Services.LoginStore.Attach();         // v0.3: "Keep me signed in"
        NexOrderDesk.Services.StartupService.Apply();      // v0.7 start with Windows
        NexOrderDesk.ViewModels.MainViewModel.RemoveOldWhatsAppData();
        NexOrderDesk.Services.MemoryTrim.Start();
        NexOrderDesk.Core.DisplaySize.Hook();               // 1.0.3 each person's display size (My profile)
        _fromStartup = e.Args.Any(a => a.Equals(NexOrderDesk.Services.StartupService.Arg, StringComparison.OrdinalIgnoreCase));
        NexOrderDesk.Core.StartupTrace.Mark("settings and theme loaded");
        ShowSignIn(null);
    }

    /// <summary>Sign-in (access code), then the main window. Signing out comes back here.</summary>
    private void ShowSignIn(string? message)
    {
        var login = new Views.LoginWindow(message) { SkipAutoSignIn = message != null };
        login.ShowDialog();
        if (!login.Accepted) { Shutdown(); return; }
        NexOrderDesk.Core.StartupTrace.Mark("signed in");
        var main = new Views.MainWindow();
        NexOrderDesk.Core.StartupTrace.Mark("main window built");
        MainWindow = main;
        main.SignedOut = msg => Dispatcher.BeginInvoke(new Action(() => ShowSignIn(msg)));
        main.Closed += (_, _) => { if (!main.IsSigningOut) Shutdown(); };
        // v0.7 started with Windows: it opens minimised (on the taskbar), ready when it is needed
        if (_fromStartup) { _fromStartup = false; main.WindowState = WindowState.Minimized; }
        main.Show();
        NexOrderDesk.Core.StartupTrace.Mark("main window shown");
    }
    private bool _fromStartup;

    /// <summary>PromoSys was started again: show the running one.</summary>
    private void BringToFront()
    {
        if (MainWindow is NexOrderDesk.Views.MainWindow mw && !mw.IsSigningOut) { mw.ShowFromTray(); return; }
        foreach (Window w in Windows) if (w.IsVisible) { w.Activate(); break; }
    }

    /// <summary>v0.6.5 PromoSys is ending (update, Windows signing off): Close must not hide to the tray then.</summary>
    public static bool Exiting { get; set; }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        Exiting = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Exiting = true;
        NexOrderDesk.Services.TrayIcon.Hide();          // no icon left behind next to the clock
        base.OnExit(e);
    }

    /// <summary>v0.6.5 Quit PromoSys (tray menu): everything ends - sync, notifications, the tray icon.</summary>
    public static void Quit()
    {
        var app = (App)Current;
        NexOrderDesk.Services.Notifier.CloseAll();
        if (app.MainWindow is NexOrderDesk.Views.MainWindow mw && !mw.IsSigningOut)
        {
            if (!mw.CloseForQuit()) return;          // the main window's Closed ends the app
        }
        else app.Shutdown();
        NexOrderDesk.Services.TrayIcon.Hide();
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var dir = NexOrderDesk.Core.AppInfo.DataDir;
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "error_log.txt"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.Exception}\n\n");
        }
        catch { }
        NexOrderDesk.Services.ErrorReporter.Report("Unexpected error", e.Exception);       // 1.0 the Admin sees it (Admin → Errors)
        if (_selfTest) { e.Handled = true; return; }
        MessageBox.Show("Something went wrong, but your open orders are safe.\n\n" + e.Exception.Message +
                        "\n\n(Details saved to %LocalAppData%\\PromoSys\\error_log.txt)", NexOrderDesk.Core.AppInfo.ProductName,
                        MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
