using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using NexOrderDesk.Services;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.6.4 Lite mode - the default on every PC, made for older office computers (4 GB, Core i3 / i5 4th generation):
///  * no soft shadows under cards, fields, buttons and pop-ups (each shadow makes the graphics card draw that part twice,
///    which slowed typing and scrolling on the order sheet, where there are dozens of them);
///  * animations in the simple style, short, at 30 frames a second (from the next start of PromoSys);
///  * everything else (layout, colours, functions) stays the same.
/// My profile → Lite mode switches it off on PCs that are fast enough.
/// </summary>
public static class LiteMode
{
    private static Effect? _shadow;
    private static bool _frameRateSet;

    public static bool On => UiPrefs.Instance.LiteMode;
    public static event Action? Changed;

    /// <summary>Call first thing at start, before any window or animation exists.</summary>
    public static void ApplyAtStart()
    {
        if (On && !_frameRateSet)
        {
            try { Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline), new FrameworkPropertyMetadata { DefaultValue = 30 }); _frameRateSet = true; }
            catch (Exception) { /* already set */ }
        }
    }

    /// <summary>Shadows on or off (live: every shadow uses the "SoftShadow" resource).</summary>
    public static void ApplyEffects()
    {
        var app = Application.Current;
        if (app == null) return;
        _shadow ??= FindShadow(app.Resources);
        app.Resources["SoftShadow"] = On ? null : ShellTheme.GlassShadow ?? _shadow;      // 1.0.5 the glass look's own shadow
    }

    private static Effect? FindShadow(ResourceDictionary d)
    {
        foreach (var m in d.MergedDictionaries)
        {
            if (m.Contains("SoftShadow") && m["SoftShadow"] is Effect e) return e;
            if (FindShadow(m) is { } inner) return inner;
        }
        return null;
    }

    public static void Set(bool on)
    {
        if (UiPrefs.Instance.LiteMode == on) return;
        UiPrefs.Instance.LiteMode = on; UiPrefs.Instance.Save();
        ApplyEffects();
        Changed?.Invoke();
    }
}
