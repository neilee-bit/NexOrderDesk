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
    // v0.6.3 day mode is softer for the eyes: no pure white, muted grey-blue surfaces, calmer accents, still clear contrast
    private static readonly (string Key, string Dark, string Light)[] Palette =
    {
        ("ShellBg",        "#0E0F11", "#D5DAE0"),
        ("ShellSide",      "#0E0F11", "#DEE2E7"),
        ("ShellBar",       "#111215", "#E8EBEE"),
        ("ShellPanel",     "#16181B", "#E4E7EB"),
        ("ShellCard",      "#1C1E22", "#F1F2F4"),
        ("ShellCardHover", "#24272C", "#EAECEF"),
        ("ShellRaised",    "#2A2D33", "#D6DBE1"),
        ("ShellLine",      "#2A2D33", "#C5CBD3"),
        ("ShellInput",     "#141619", "#F5F6F8"),
        ("ShellInputLine", "#33363D", "#AFB7C2"),
        ("ShellText",      "#F2F3F5", "#1E2228"),
        ("ShellMuted",     "#A0A6AE", "#4A535E"),
        ("ShellFaint",     "#6E747D", "#67707B"),
        ("SegPending",     "#33363D", "#C4CAD2"),
        ("Brand",          "#FFC914", "#DDB23F"),
        ("BrandSoft",      "#33FFC914", "#38D2A53C"),
        ("BrandText",      "#FFC914", "#8C6A12"),
        ("ShellHover",     "#22FFFFFF", "#12000000"),
        ("ShellPressed",   "#33FFFFFF", "#1F000000"),
        ("ShellSelect",    "#1FFFC914", "#38D2A53C"),
        ("ShellShade",     "#66000000", "#2B000000"),
        ("ShellRed", "#FF7B72", "#A8443C"),
        ("ShellGreen", "#3FB950", "#2E7148"),
        ("ShellAmber", "#F5B841", "#9A5E16"),
        ("ShellBlue", "#58A6FF", "#335EA8"),
        ("ShellRedTint", "#2EF85149", "#F0E1DF"),
        ("ShellGreenTint", "#2638B26A", "#DFECE4"),
        ("ShellAmberTint", "#2EF5B841", "#F1E8D7"),
        ("LogoFill", "#FFFFFF", "#0B4D36"),   // v0.6.1 the fox logo
        ("ShellTeal", "#2DD4BF", "#226E66"),  // v0.6.2 "View" links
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
