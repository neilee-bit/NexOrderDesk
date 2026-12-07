using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.6.5 the PromoSys icon in the Windows notification area (system tray), with the Windows API itself (no extra library).
/// Click: open PromoSys. Right-click: Open PromoSys · Disable / Enable Notifications · Quit PromoSys.
/// One icon only: it is removed when PromoSys quits or signs out.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int WM_APP_TRAY = 0x8000 + 41;
    private const int WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203, WM_RBUTTONUP = 0x0205, WM_CONTEXTMENU = 0x007B;
    private static readonly int WM_TASKBARCREATED = RegisterWindowMessage("TaskbarCreated");

    private readonly HwndSource _window;
    private readonly IntPtr _icon;
    private readonly Action _open, _quit;
    private bool _added, _disposed;
    private ContextMenu? _menu;

    public static TrayIcon? Current { get; private set; }

    private TrayIcon(Action open, Action quit)
    {
        _open = open; _quit = quit;
        // an invisible window (never shown) that receives the icon's mouse messages and "the taskbar restarted"
        _window = new HwndSource(new HwndSourceParameters("PromoSysTray") { Width = 0, Height = 0, WindowStyle = 0 });
        _window.AddHook(Hook);
        _icon = LoadIcon();
        Add();
    }

    /// <summary>Shows the icon (once - a second call replaces the actions).</summary>
    public static TrayIcon Show(Action open, Action quit)
    {
        Current?.Dispose();
        Current = new TrayIcon(open, quit);
        return Current;
    }

    public static void Hide() { Current?.Dispose(); Current = null; }

    private static IntPtr LoadIcon()
    {
        try
        {
            var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "";
            var small = new IntPtr[1];
            if (exe.Length > 0 && ExtractIconEx(exe, 0, null, small, 1) > 0 && small[0] != IntPtr.Zero) return small[0];
        }
        catch { /* the Windows application icon */ }
        return LoadIconW(IntPtr.Zero, new IntPtr(32512));
    }

    private void Add()
    {
        var d = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        _added = Shell_NotifyIcon(NIM_ADD, ref d);
        if (_added) { d.uVersion = 4; Shell_NotifyIcon(NIM_SETVERSION, ref d); }
    }

    private NOTIFYICONDATA Data(int flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _window.Handle, uID = 1, uFlags = flags,
        uCallbackMessage = WM_APP_TRAY, hIcon = _icon, szTip = Core.AppInfo.ProductName,
    };

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_TASKBARCREATED) { Add(); return IntPtr.Zero; }        // Explorer restarted: show the icon again
        if (msg != WM_APP_TRAY) return IntPtr.Zero;
        int ev = (int)(lParam.ToInt64() & 0xFFFF);
        switch (ev)
        {
            case WM_LBUTTONUP:
            case WM_LBUTTONDBLCLK:
                _open(); handled = true; break;
            case WM_RBUTTONUP:
            case WM_CONTEXTMENU:
                ShowMenu(); handled = true; break;
        }
        return IntPtr.Zero;
    }

    private void ShowMenu()
    {
        _menu ??= BuildMenu();
        if (_menu.Items[1] is MenuItem n) n.Header = Notifier.Enabled ? "Disable Notifications" : "Enable Notifications";
        SetForegroundWindow(_window.Handle);         // so the menu closes when you click somewhere else
        _menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        _menu.IsOpen = true;
    }

    private ContextMenu BuildMenu()
    {
        var m = new ContextMenu();
        var open = new MenuItem { Header = "Open PromoSys", FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => _open();
        var notes = new MenuItem { Header = "Disable Notifications" };
        notes.Click += (_, _) => Notifier.Enabled = !Notifier.Enabled;
        var quit = new MenuItem { Header = "Quit PromoSys" };
        quit.Click += (_, _) => _quit();
        m.Items.Add(open); m.Items.Add(notes); m.Items.Add(new Separator()); m.Items.Add(quit);
        return m;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_added) { var d = Data(0); Shell_NotifyIcon(NIM_DELETE, ref d); _added = false; }
        _window.RemoveHook(Hook);
        _window.Dispose();
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
        if (Current == this) Current = null;
    }

    // ------------------------------------------------------------------ Windows API
    private const int NIM_ADD = 0, NIM_DELETE = 2, NIM_SETVERSION = 4, NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize; public IntPtr hWnd; public int uID; public int uFlags; public int uCallbackMessage; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(int message, ref NOTIFYICONDATA data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, int count);
    [DllImport("user32.dll", EntryPoint = "LoadIconW")] private static extern IntPtr LoadIconW(IntPtr instance, IntPtr name);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
}
