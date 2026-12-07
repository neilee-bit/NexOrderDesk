using System.Threading;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.6.5 PromoSys runs once per Windows user: starting it again (desktop icon, Start menu) brings the running PromoSys to
/// the front - also when it is in the tray - instead of opening a second copy with a second tray icon.
/// </summary>
public static class SingleInstance
{
    private const string Name = @"Local\PromoSys_one_instance_v1";
    private static Mutex? _mutex;
    private static EventWaitHandle? _show;

    /// <summary>True: this is the only PromoSys (keep going). False: the running one was asked to show itself (close this one).</summary>
    public static bool Claim()
    {
        _mutex = new Mutex(false, Name);
        bool mine;
        try { mine = _mutex.WaitOne(TimeSpan.FromMilliseconds(1500)); }    // a PromoSys that is just closing (update) lets go
        catch (AbandonedMutexException) { mine = true; }
        if (!mine)
        {
            try { using var e = EventWaitHandle.OpenExisting(Name + "_show"); e.Set(); } catch { /* it is closing */ }
            return false;
        }
        return true;
    }

    /// <summary>The running PromoSys listens: <paramref name="show"/> runs on the screen's thread when started again.</summary>
    public static void Listen(Action show)
    {
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, Name + "_show");
        var t = new Thread(() =>
        {
            while (true)
            {
                try { if (!_show.WaitOne()) continue; } catch { return; }
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(show);
            }
        }) { IsBackground = true, Name = "PromoSys show" };
        t.Start();
    }
}
