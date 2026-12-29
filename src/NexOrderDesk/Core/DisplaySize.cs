using System.Windows;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Services;
namespace NexOrderDesk.Core;

/// <summary>
/// 1.0.3 display size (My profile): everything in PromoSys - text, buttons, sheets on screen - smaller for a small laptop
/// screen or bigger for a large one. Kept per person (each person who signs in on this PC has their own), and applied to every
/// window as it opens. Printing and PDFs are not affected.
/// </summary>
public static class DisplaySize
{
    public static readonly double[] Sizes = { 0.8, 0.9, 1.0, 1.1, 1.25 };
    public static string Label(double z) => z switch { 0.8 => "Small (80%)", 0.9 => "Compact (90%)", 1.1 => "Large (110%)", 1.25 => "Larger (125%)", _ => "Normal (100%)" };

    private static bool _hooked;

    /// <summary>The size for the person signed in (1 = normal).</summary>
    public static double Current
    {
        get
        {
            var id = AppSession.User?.Id;
            return id != null && UiPrefs.Instance.DisplaySize.TryGetValue(id, out var z) ? Clamp(z) : 1.0;
        }
    }

    public static double Clamp(double z) => Sizes.OrderBy(s => Math.Abs(s - z)).First();

    /// <summary>Saves the size for the person signed in and applies it to every open window at once.</summary>
    public static void Set(double z)
    {
        var id = AppSession.User?.Id;
        if (id == null) return;
        z = Clamp(z);
        if (Math.Abs(z - 1.0) < 0.001) UiPrefs.Instance.DisplaySize.Remove(id); else UiPrefs.Instance.DisplaySize[id] = z;
        UiPrefs.Instance.Save();
        foreach (Window w in Application.Current.Windows) Apply(w, resize: false);
    }

    /// <summary>Called once at start: every window that opens gets the size.</summary>
    public static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => { if (s is Window w) Apply(w, resize: true); }));
    }

    /// <summary>Scales the window's content (and a fixed-size dialog with it, so nothing is cut off).</summary>
    public static void Apply(Window w, bool resize)
    {
        if (w.Content is not FrameworkElement root) return;
        double z = Current;
        double before = root.LayoutTransform is ScaleTransform st && !st.IsFrozen && root.Tag as string == "zoom" ? st.ScaleX : 1.0;
        if (root.LayoutTransform != Transform.Identity && root.LayoutTransform is not null && root.Tag as string != "zoom") return;   // has its own transform
        if (Math.Abs(z - before) < 0.001) return;
        root.Tag = "zoom";
        root.LayoutTransform = Math.Abs(z - 1.0) < 0.001 ? Transform.Identity : new ScaleTransform(z, z);
        // a dialog of a fixed size grows / shrinks with its content (the main window keeps its size)
        if (w is not Views.MainWindow && w.SizeToContent == SizeToContent.Manual && w.WindowState == WindowState.Normal
            && !double.IsNaN(w.Width) && !double.IsNaN(w.Height))
        {
            double k = z / before;
            var area = SystemParameters.WorkArea;
            w.Width = Math.Min(area.Width, w.Width * k);
            w.Height = Math.Min(area.Height, w.Height * k);
        }
    }
}
