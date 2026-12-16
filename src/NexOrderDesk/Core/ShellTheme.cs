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
    // v0.7.1 one design language, two moods. Day: warm ivory surfaces in clear steps (background → sidebar → cards → rows),
    // slate ink text, the amber accent. Night: soft graphite in clear steps (never pure black), off-white text, calmer accents.
    // Every text colour keeps at least 4.5:1 on the card and row colours (checked by the self-test).
    private static readonly (string Key, string Dark, string Light)[] Palette =
    {
        ("ShellBg",        "#151719", "#F3EFE8"),
        ("ShellSide",      "#101214", "#EEE8DF"),
        ("ShellBar",       "#131518", "#F6F2EC"),
        ("ShellPanel",     "#17191C", "#F7F3ED"),
        ("ShellCard",      "#191C20", "#FAF8F4"),
        ("ShellRow",       "#1E2125", "#FFFDFA"),     // v0.7.1 order rows, list rows
        ("ShellCardHover", "#22262A", "#F4EFE7"),
        ("ShellRaised",    "#24282D", "#EDE6DB"),
        ("ShellLine",      "#2D333A", "#E4DCCF"),
        ("ShellInput",     "#131518", "#FFFDFA"),
        ("ShellInputLine", "#3A414A", "#D3C7B6"),
        ("ShellText",      "#E8EAF0", "#252D38"),
        ("ShellMuted",     "#A0A8B3", "#5F666F"),
        ("ShellFaint",     "#848C97", "#686F78"),
        ("SegPending",     "#2D333A", "#E4DCCF"),
        ("Brand",          "#F5C33B", "#BF4E14"),
        ("BrandSoft",      "#33F5C33B", "#2EBF4E14"),
        ("BrandText",      "#F5C33B", "#A3420E"),
        ("BrandTint",      "#24F5C33B", "#1FBF4E14"),
        ("BrandHover",     "#F8D060", "#AD4511"),
        ("BrandPressed",   "#E0AE22", "#963B0C"),
        ("OnBrand",        "#17140A", "#FFFFFF"),
        ("ShellHover",     "#14FFFFFF", "#0F3B2A1A"),
        ("ShellPressed",   "#24FFFFFF", "#1A3B2A1A"),
        ("ShellSelect",    "#1FF5C33B", "#24BF4E14"),
        ("ShellShade",     "#66000000", "#2B2A1A10"),
        ("ShellRed",       "#F07A72", "#B42318"),
        ("ShellGreen",     "#4CB86A", "#2F6B45"),
        ("ShellAmber",     "#E8B04E", "#93560E"),
        ("ShellBlue",      "#6AA6F0", "#2F5FA8"),
        ("ShellPurple",    "#A99BF0", "#5B47B8"),   // v0.7.1 tasks
        ("ShellRedTint",   "#2EF07A72", "#F7E4DF"),
        ("ShellGreenTint", "#264CB86A", "#E3EDE3"),
        ("ShellAmberTint", "#2EE8B04E", "#F7EAD8"),
        ("LogoFill",       "#E8EAF0", "#0B4D36"),   // v0.6.1 the fox logo
        ("ShellTeal",      "#3FC2B0", "#1F6B63"),   // v0.6.2 "View" links
        // v0.7.1 shortcut cards: a calm tinted surface, a quiet accent line, a soft circle behind the icon
        ("TintTeal",       "#17221F", "#ECF4F1"),
        ("TintTealLine",   "#24403A", "#CFE2DC"),
        ("TintBlue",       "#172029", "#ECF1F8"),
        ("TintBlueLine",   "#263A52", "#D3DDEC"),
        ("TintRed",        "#241A1B", "#F8EDEA"),
        ("TintRedLine",    "#4A2C2D", "#EBD3CE"),
        ("TintPurple",     "#1E1B27", "#F1EEF8"),
        ("TintPurpleLine", "#352E4A", "#DCD5EE"),
        ("IconTeal",       "#263FC2B0", "#1F1F6B63"),
        ("IconBlue",       "#266AA6F0", "#1F2F5FA8"),
        ("IconRed",        "#26F07A72", "#1FB42318"),
        ("IconPurple",     "#26A99BF0", "#1F5B47B8"),
        // v0.7.1 production progress: finished · where the order is now · still to come · the whole order done
        ("StageDone",      "#A88524", "#B98A2B"),
        ("StageCurrent",   "#F5C542", "#F0B429"),
        ("StageCurrentInk","#1A1505", "#2A1F05"),
        ("StageComplete",  "#43B36A", "#3C9A5F"),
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
