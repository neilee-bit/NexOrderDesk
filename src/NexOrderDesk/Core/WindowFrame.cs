using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.6 window frame: PromoSys draws its own thin title bar (no Windows system frame). On Windows 11 the window keeps the
/// rounded corners, the snap layouts on the maximise button, Aero snap and the system animations; a thin border in the
/// theme colour goes around it. Maximised windows stay inside the work area (the taskbar stays visible).
/// <para>Dialogs: <see cref="Attach(Window)"/> after InitializeComponent wraps the content under a title bar.
/// The main window draws its own caption and uses <see cref="AttachCustom"/>.</para>
/// </summary>
public static class WindowFrame
{
    public const double CaptionHeight = 34;
    private static readonly List<WeakReference<Window>> Windows = new();

    /// <summary>Wraps the window's content under a thin title bar (title, minimise / maximise / close as the window allows).</summary>
    private static bool IsShellBrush(Brush? b) =>
        b != null && new[] { "ShellBg", "ShellPanel", "ShellCard", "ShellSide", "ShellBar" }
            .Any(k => ReferenceEquals(Application.Current?.TryFindResource(k), b));

    public static void Attach(Window w)
    {
        if (w.Content is not UIElement content || w.WindowStyle == WindowStyle.None) return;
        // v0.6.1: shell windows (theme background) get the theme text colour, so no text is left black in night mode
        if (w.ReadLocalValue(Control.ForegroundProperty) == DependencyProperty.UnsetValue && IsShellBrush(w.Background))
            w.SetResourceReference(Control.ForegroundProperty, "ShellText");
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CaptionHeight) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var bar = new Border();
        bar.SetResourceReference(Border.BackgroundProperty, "ShellBar");
        bar.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        bar.BorderThickness = new Thickness(0, 0, 0, 1);
        var dock = new DockPanel { LastChildFill = true };
        var buttons = CaptionButtons(w, out var maxButton);
        DockPanel.SetDock(buttons, Dock.Right);
        dock.Children.Add(buttons);
        var title = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 8, 0),
                                    TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(Window.Title)) { Source = w });
        dock.Children.Add(title);
        bar.Child = dock;
        root.Children.Add(bar);

        w.Content = null;
        Grid.SetRow(content, 1);
        root.Children.Add(content);
        w.Content = root;
        Setup(w, maxButton);
        // a soft fade + rise when the window opens
        if (content is FrameworkElement fe) Appear(fe);
    }

    /// <summary>The window draws its own caption: <paramref name="maxButton"/> gets the Windows 11 snap layouts.</summary>
    public static void AttachCustom(Window w, ButtonBase? maxButton) => Setup(w, maxButton);

    private static void Setup(Window w, ButtonBase? maxButton)
    {
        WindowChrome.SetWindowChrome(w, new WindowChrome
        {
            CaptionHeight = CaptionHeight, ResizeBorderThickness = new Thickness(w.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip ? 6 : 0),
            GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false,
        });
        Windows.Add(new WeakReference<Window>(w));
        w.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            ApplyDwm(hwnd);
            HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) => Hook(w, maxButton, h, msg, wp, lp, ref handled));
        };
    }

    /// <summary>Theme changed: the border colour of every open window follows.</summary>
    public static void RefreshAll()
    {
        foreach (var r in Windows.ToList())
        {
            if (!r.TryGetTarget(out var w)) { Windows.Remove(r); continue; }
            var h = new WindowInteropHelper(w).Handle;
            if (h != IntPtr.Zero) ApplyDwm(h);
        }
    }

    private static void ApplyDwm(IntPtr hwnd)
    {
        try
        {
            int dark = ShellTheme.IsDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref dark, 4);                    // dark system menu / tooltips
            int round = 2;                                                    // DWMWCP_ROUND (Windows 11)
            DwmSetWindowAttribute(hwnd, 33, ref round, 4);
            var c = ShellTheme.IsDark ? Color.FromRgb(0x2A, 0x2D, 0x33) : Color.FromRgb(0xD5, 0xD9, 0xDF);
            int colorRef = c.R | (c.G << 8) | (c.B << 16);
            DwmSetWindowAttribute(hwnd, 34, ref colorRef, 4);                 // thin border colour
        }
        catch { /* older Windows: square corners, system border */ }
    }

    // ------------------------------------------------------------------ caption buttons
    private static StackPanel CaptionButtons(Window w, out ButtonBase? maxButton)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        maxButton = null;
        bool canMin = w.ResizeMode != ResizeMode.NoResize, canMax = w.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        if (canMin) sp.Children.Add(CaptionButton("", "Minimise", () => w.WindowState = WindowState.Minimized, false));
        if (canMax)
        {
            var b = CaptionButton("", "Maximise", () => w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, false);
            w.StateChanged += (_, _) => ((TextBlock)b.Content).Text = w.WindowState == WindowState.Maximized ? "" : "";
            sp.Children.Add(b); maxButton = b;
        }
        sp.Children.Add(CaptionButton("", "Close", w.Close, true));
        return sp;
    }

    /// <summary>A caption button (also used by the main window).</summary>
    public static Button CaptionButton(string glyph, string tip, Action click, bool isClose)
    {
        var b = new Button
        {
            Width = 46, Height = CaptionHeight, ToolTip = tip, Focusable = false,
            Style = (Style)Application.Current.FindResource(isClose ? "CaptionCloseButton" : "CaptionButton"),
            Content = new TextBlock { Text = glyph, FontFamily = Ui.IconFont, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Fade + rise of a view or window content (sections and dialogs).</summary>
    public static void Appear(FrameworkElement fe)
    {
        if (SystemParameters.ClientAreaAnimation == false) return;
        fe.Opacity = 0;
        var t = new TranslateTransform(0, 8);
        fe.RenderTransform = t;
        void Run(object? s, EventArgs e)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            fe.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        }
        if (fe.IsLoaded) Run(null, EventArgs.Empty); else fe.Loaded += (s, e) => Run(s, e);
    }

    // ------------------------------------------------------------------ Win32: work area when maximised, snap layouts
    private const int WM_GETMINMAXINFO = 0x0024, WM_NCHITTEST = 0x0084, WM_NCLBUTTONDOWN = 0x00A1, WM_NCLBUTTONUP = 0x00A2,
                      WM_NCMOUSEMOVE = 0x00A0, WM_NCMOUSELEAVE = 0x02A2, HTMAXBUTTON = 9;

    private static IntPtr Hook(Window w, ButtonBase? max, IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_GETMINMAXINFO:
                FitWorkArea(hwnd, lParam);
                break;
            case WM_NCHITTEST when max != null && max.IsVisible:
                if (IsOver(max, lParam)) { handled = true; SetHot(max, true); return new IntPtr(HTMAXBUTTON); }
                SetHot(max, false);
                break;
            case WM_NCLBUTTONDOWN when max != null && wParam.ToInt32() == HTMAXBUTTON:
                handled = true; SetPressed(max, true);
                break;
            case WM_NCLBUTTONUP when max != null && wParam.ToInt32() == HTMAXBUTTON:
                handled = true; SetPressed(max, false);
                w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                break;
            case WM_NCMOUSELEAVE when max != null:
            case WM_NCMOUSEMOVE when max != null && wParam.ToInt32() != HTMAXBUTTON:
                SetHot(max, false); SetPressed(max, false);
                break;
        }
        return IntPtr.Zero;
    }

    private static bool IsOver(FrameworkElement el, IntPtr lParam)
    {
        try
        {
            int x = unchecked((short)(lParam.ToInt64() & 0xFFFF)), y = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));
            var p = el.PointFromScreen(new Point(x, y));
            return p.X >= 0 && p.Y >= 0 && p.X < el.ActualWidth && p.Y < el.ActualHeight;
        }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>Hover look for the maximise button while Windows owns the mouse (snap layouts).</summary>
    public static readonly DependencyProperty IsHotProperty = DependencyProperty.RegisterAttached("IsHot", typeof(bool), typeof(WindowFrame), new PropertyMetadata(false));
    public static bool GetIsHot(DependencyObject d) => (bool)d.GetValue(IsHotProperty);
    public static void SetIsHot(DependencyObject d, bool v) => d.SetValue(IsHotProperty, v);
    public static readonly DependencyProperty IsDownProperty = DependencyProperty.RegisterAttached("IsDown", typeof(bool), typeof(WindowFrame), new PropertyMetadata(false));
    public static bool GetIsDown(DependencyObject d) => (bool)d.GetValue(IsDownProperty);
    public static void SetIsDown(DependencyObject d, bool v) => d.SetValue(IsDownProperty, v);
    private static void SetHot(DependencyObject b, bool on) { if (GetIsHot(b) != on) SetIsHot(b, on); }
    private static void SetPressed(DependencyObject b, bool on) { if (GetIsDown(b) != on) SetIsDown(b, on); }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MINMAXINFO { public POINT Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }

    private static void FitWorkArea(IntPtr hwnd, IntPtr lParam)
    {
        var monitor = MonitorFromWindow(hwnd, 2);
        if (monitor == IntPtr.Zero) return;
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return;
        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        mmi.MaxPosition.X = info.Work.Left - info.Monitor.Left;
        mmi.MaxPosition.Y = info.Work.Top - info.Monitor.Top;
        mmi.MaxSize.X = info.Work.Right - info.Work.Left;
        mmi.MaxSize.Y = info.Work.Bottom - info.Work.Top;
        Marshal.StructureToPtr(mmi, lParam, true);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
}
