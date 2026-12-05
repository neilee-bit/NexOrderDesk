using System.Windows;
using System.Windows.Media;
namespace NexOrderDesk.Core;

/// <summary>
/// v0.6 day / night mode for the whole app (except the order sheets, which always stay on white paper).
/// Every app colour is a resource used with DynamicResource, so switching replaces the brushes and everything updates live.
/// </summary>
public static class ShellTheme
{
    public static bool IsDark { get; private set; } = true;
    public static event Action? Changed;

    // key → (night, day)
    private static readonly (string Key, string Dark, string Light)[] Palette =
    {
        ("ShellBg",        "#0E0F11", "#ECEEF2"),
        ("ShellSide",      "#0E0F11", "#F6F7F9"),
        ("ShellBar",       "#111215", "#FFFFFF"),
        ("ShellPanel",     "#16181B", "#FFFFFF"),
        ("ShellCard",      "#1C1E22", "#F4F5F7"),
        ("ShellCardHover", "#24272C", "#EAECF0"),
        ("ShellRaised",    "#2A2D33", "#E4E7EC"),
        ("ShellLine",      "#2A2D33", "#E1E4E9"),
        ("ShellInput",     "#141619", "#FFFFFF"),
        ("ShellInputLine", "#33363D", "#CFD4DB"),
        ("ShellText",      "#F2F3F5", "#15171B"),
        ("ShellMuted",     "#A0A6AE", "#5A616B"),
        ("ShellFaint",     "#6E747D", "#8C939D"),
        ("SegPending",     "#33363D", "#DADEE4"),
        ("BrandText",      "#FFC914", "#A87C00"),
        ("ShellHover",     "#22FFFFFF", "#14000000"),
        ("ShellPressed",   "#33FFFFFF", "#22000000"),
        ("ShellSelect",    "#1FFFC914", "#2EFFC914"),
        ("ShellShade",     "#66000000", "#33000000"),
        ("ShellRed", "#FF7B72", "#B42318"),
        ("ShellGreen", "#3FB950", "#15803D"),
        ("ShellAmber", "#F5B841", "#B45309"),
        ("ShellBlue", "#58A6FF", "#1D4ED8"),
        ("ShellRedTint", "#2EF85149", "#FDECEC"),
        ("ShellGreenTint", "#2638B26A", "#E8F6EE"),
        ("ShellAmberTint", "#2EF5B841", "#FFF4E5"),
        ("LogoFill", "#FFFFFF", "#0B4D36"),   // v0.6.1 the fox logo
    };

    /// <summary>Puts the colours of the mode into the app resources (call once at start, then on every switch).</summary>
    public static void Apply(bool dark)
    {
        IsDark = dark;
        var res = Application.Current?.Resources;
        if (res == null) return;
        foreach (var (key, d, l) in Palette)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? d : l));
            b.Freeze();
            res[key] = b;
        }
        WindowFrame.RefreshAll();
        Changed?.Invoke();
    }

    public static void Toggle() => Apply(!IsDark);
}
