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
    // v0.6.11 day mode "Amber": warm ivory surfaces, ink text and an amber accent (white text on amber buttons).
    // Every text colour keeps at least 4.5:1 on the card colour (checked by the self-test).
    private static readonly (string Key, string Dark, string Light)[] Palette =
    {
        ("ShellBg",        "#0E0F11", "#EDE7DF"),
        ("ShellSide",      "#0E0F11", "#F2EDE6"),
        ("ShellBar",       "#111215", "#F6F2EC"),
        ("ShellPanel",     "#16181B", "#F4EFE8"),
        ("ShellCard",      "#1C1E22", "#FCFAF7"),
        ("ShellCardHover", "#24272C", "#F5EFE8"),
        ("ShellRaised",    "#2A2D33", "#EAE2D7"),
        ("ShellLine",      "#2A2D33", "#E2D8CB"),
        ("ShellInput",     "#141619", "#FFFDFA"),
        ("ShellInputLine", "#33363D", "#CDBFAE"),
        ("ShellText",      "#F2F3F5", "#221C17"),
        ("ShellMuted",     "#A0A6AE", "#5A5048"),
        ("ShellFaint",     "#6E747D", "#685C51"),
        ("SegPending",     "#33363D", "#E3D8CB"),
        ("Brand",          "#FFC914", "#BF4E14"),
        ("BrandSoft",      "#33FFC914", "#2EBF4E14"),
        ("BrandText",      "#FFC914", "#A3420E"),
        ("BrandTint",      "#26FFC914", "#1FBF4E14"),
        ("BrandHover",     "#FFD84D", "#AD4511"),
        ("BrandPressed",   "#F2B800", "#963B0C"),
        ("OnBrand",        "#161616", "#FFFFFF"),
        ("ShellHover",     "#22FFFFFF", "#0F3B2A1A"),
        ("ShellPressed",   "#33FFFFFF", "#1A3B2A1A"),
        ("ShellSelect",    "#1FFFC914", "#24BF4E14"),
        ("ShellShade",     "#66000000", "#2B2A1A10"),
        ("ShellRed", "#FF7B72", "#B42318"),
        ("ShellGreen", "#3FB950", "#2F6B45"),
        ("ShellAmber", "#F5B841", "#93560E"),
        ("ShellBlue", "#58A6FF", "#2F5FA8"),
        ("ShellRedTint", "#2EF85149", "#F7E4DF"),
        ("ShellGreenTint", "#2638B26A", "#E3EDE3"),
        ("ShellAmberTint", "#2EF5B841", "#F7EAD8"),
        ("LogoFill", "#FFFFFF", "#0B4D36"),   // v0.6.1 the fox logo
        ("ShellTeal", "#2DD4BF", "#1F6B63"),  // v0.6.2 "View" links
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
