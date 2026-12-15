using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows.Threading;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.7 PromoSys gives memory back to Windows (office PCs also run Photoshop and Illustrator):
/// - after big jobs (PDFs, pictures, printing, closing an order) the large picture buffers are freed straight away
///   instead of waiting for .NET to get round to it;
/// - while PromoSys is minimised or in the tray, and every few minutes when it has grown, the unused part is handed back.
/// </summary>
public static class MemoryTrim
{
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    private static DispatcherTimer? _timer;
    private static DispatcherTimer? _soon;
    private static bool _hidden;
    private static DateTime _last = DateTime.MinValue;

    /// <summary>Above this much private memory a check every few minutes tidies up.</summary>
    public const long TidyAboveBytes = 450L * 1024 * 1024;

    public static void Start()
    {
        if (_timer != null || Core.SelfTest.IsRunning) return;
        _timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMinutes(3) };
        _timer.Tick += (_, _) =>
        {
            try
            {
                using var p = Process.GetCurrentProcess();
                if (_hidden || p.PrivateMemorySize64 > TidyAboveBytes) Now(giveBack: _hidden);
            }
            catch { }
        };
        _timer.Start();
    }

    /// <summary>Minimised or hidden in the tray: tidy up a little later (not while it is being used).</summary>
    public static void WindowState(bool hiddenOrMinimised)
    {
        _hidden = hiddenOrMinimised;
        if (hiddenOrMinimised) Soon(TimeSpan.FromSeconds(20), giveBack: true);
    }

    /// <summary>After a big job (PDF, pictures, printing, an order closed): tidy up once things are quiet.</summary>
    public static void AfterBigWork() => Soon(TimeSpan.FromSeconds(2), giveBack: false);

    private static void Soon(TimeSpan after, bool giveBack)
    {
        if (Core.SelfTest.IsRunning || System.Windows.Application.Current?.Dispatcher is not { } d) return;
        _soon?.Stop();
        _soon = new DispatcherTimer(DispatcherPriority.ApplicationIdle, d) { Interval = after };
        _soon.Tick += (_, _) => { _soon?.Stop(); _soon = null; Now(giveBack || _hidden); };
        _soon.Start();
    }

    /// <summary>Frees what is no longer used (compacting the large-object heap, where pictures live) and, when PromoSys is
    /// not on screen, lets Windows take back the pages it is not using.</summary>
    public static void Now(bool giveBack)
    {
        if ((DateTime.UtcNow - _last).TotalSeconds < 10) return;
        _last = DateTime.UtcNow;
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();       // picture buffers (RenderTargetBitmap, decoded images) are freed by finalizers
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            if (giveBack) SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1));
        }
        catch { /* never in the way */ }
    }
}
