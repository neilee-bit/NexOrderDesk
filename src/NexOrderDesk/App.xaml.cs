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
    }

    private static bool _selfTest;

    protected override void OnStartup(StartupEventArgs e)
    {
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
        NexOrderDesk.Core.LiteMode.ApplyEffects();                                                // v0.6.4 no shadows in Lite mode
        NexOrderDesk.Core.ShellTheme.Apply(NexOrderDesk.Services.UiPrefs.Instance.NightMode);   // v0.6 day / night
        ShutdownMode = ShutdownMode.OnExplicitShutdown;    // sign-in window first, the app ends when the main window closes
        NexOrderDesk.Services.CentralSync.LoadCache();     // v0.2: the company server folder is known even before signing in
        NexOrderDesk.Services.LoginStore.Attach();         // v0.3: "Keep me signed in"
        ShowSignIn(null);
    }

    /// <summary>Sign-in (access code), then the main window. Signing out comes back here.</summary>
    private void ShowSignIn(string? message)
    {
        var login = new Views.LoginWindow(message) { SkipAutoSignIn = message != null };
        login.ShowDialog();
        if (!login.Accepted) { Shutdown(); return; }
        var main = new Views.MainWindow();
        MainWindow = main;
        main.SignedOut = msg => Dispatcher.BeginInvoke(new Action(() => ShowSignIn(msg)));
        main.Closed += (_, _) => { if (!main.IsSigningOut) Shutdown(); };
        main.Show();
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
        if (_selfTest) { e.Handled = true; return; }
        MessageBox.Show("Something went wrong, but your open orders are safe.\n\n" + e.Exception.Message +
                        "\n\n(Details saved to %LocalAppData%\\PromoSys\\error_log.txt)", NexOrderDesk.Core.AppInfo.ProductName,
                        MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
