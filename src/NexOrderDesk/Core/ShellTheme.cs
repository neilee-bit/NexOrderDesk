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
        ("ShellBg",        "#0E0F11", "#E1E5EB"),
        ("ShellSide",      "#0E0F11", "#E9ECF1"),
        ("ShellBar",       "#111215", "#F4F6F9"),
        ("ShellPanel",     "#16181B", "#EEF1F5"),
        ("ShellCard",      "#1C1E22", "#FFFFFF"),
        ("ShellCardHover", "#24272C", "#F2F4F7"),
        ("ShellRaised",    "#2A2D33", "#DEE2E9"),
        ("ShellLine",      "#2A2D33", "#C6CDD7"),
        ("ShellInput",     "#141619", "#FFFFFF"),
        ("ShellInputLine", "#33363D", "#AEB6C2"),
        ("ShellText",      "#F2F3F5", "#0E1013"),
        ("ShellMuted",     "#A0A6AE", "#444B55"),
        ("ShellFaint",     "#6E747D", "#666E7A"),
        ("SegPending",     "#33363D", "#C3CAD4"),
        ("BrandText",      "#FFC914", "#A87C00"),
        ("ShellHover",     "#22FFFFFF", "#16000000"),
        ("ShellPressed",   "#33FFFFFF", "#26000000"),
        ("ShellSelect",    "#1FFFC914", "#40F2B200"),
        ("ShellShade",     "#66000000", "#33000000"),
        ("ShellRed", "#FF7B72", "#B42318"),
        ("ShellGreen", "#3FB950", "#15803D"),
        ("ShellAmber", "#F5B841", "#B45309"),
        ("ShellBlue", "#58A6FF", "#1D4ED8"),
        ("ShellRedTint", "#2EF85149", "#FDECEC"),
        ("ShellGreenTint", "#2638B26A", "#E8F6EE"),
        ("ShellAmberTint", "#2EF5B841", "#FFF4E5"),
        ("LogoFill", "#FFFFFF", "#0B4D36"),
        ("ShellTeal", "#2DD4BF", "#0F766E"),  // v0.6.2 "View" links   // v0.6.1 the fox logo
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
