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
    // v0.7.2 premium graphite / silver system. Both modes share the same token names (semantic), only the values differ.
    // Night: layered charcoal → graphite → gunmetal surfaces (never pure black), silver secondary text, golden-yellow accent,
    // teal for success-like positives, a clear blue for information and focus. Day: bright cool-neutral surfaces with white cards,
    // slate ink and the same accents (deepened where they are used as text, so every text keeps 4.5:1).
    private static readonly (string Key, string Dark, string Light)[] Palette =
    {
        // surfaces: background → sidebar → top bar → content panel → cards → rows → raised / elevated
        ("ShellBg",        "#101216", "#F3F4F6"),
        ("ShellSide",      "#0C0F13", "#EAECEF"),
        ("ShellBar",       "#0F1217", "#F7F8FA"),
        ("ShellPanel",     "#13171D", "#F7F8FA"),
        ("ShellCard",      "#1A2028", "#FFFFFF"),
        ("ShellRow",       "#1E252E", "#FFFFFF"),
        ("ShellCardHover", "#232B36", "#F0F2F5"),
        ("ShellRaised",    "#202731", "#F5F6F8"),
        // borders
        ("ShellLine",      "#303946", "#D8DEE6"),
        ("ShellLineSoft",  "#252D38", "#E6E9EE"),
        // inputs
        ("ShellInput",     "#171D25", "#FFFFFF"),
        ("ShellInputLine", "#3A4554", "#C9D1DC"),
        // text: primary · secondary · muted · disabled
        ("ShellText",      "#F4F6FA", "#202936"),
        ("ShellMuted",     "#B0BAC8", "#586576"),
        ("ShellFaint",     "#8491A2", "#5E6979"),
        ("ShellDisabled",  "#5A6574", "#A3ACB8"),
        ("ShellDisabledBg","#171C23", "#EEF0F3"),
        ("SegPending",     "#303946", "#D8DEE6"),
        // primary accent: golden yellow
        ("Brand",          "#F5BE36", "#C89420"),
        ("BrandSoft",      "#33F5BE36", "#33C89420"),
        ("BrandText",      "#F5BE36", "#7E5A0C"),
        ("BrandTint",      "#1FF5BE36", "#1FC89420"),
        ("BrandHover",     "#F8CC5C", "#D6A433"),
        ("BrandPressed",   "#DDA824", "#B3831A"),
        ("OnBrand",        "#17140A", "#1E1606"),
        // interaction states
        ("ShellHover",     "#12FFFFFF", "#0A1E2A3A"),
        ("ShellPressed",   "#20FFFFFF", "#141E2A3A"),
        ("ShellActive",    "#20FFFFFF", "#141E2A3A"),
        ("ShellSelect",    "#1FF5BE36", "#24C89420"),
        ("ShellFocus",     "#559BFA", "#2877D5"),
        ("ShellShade",     "#80000000", "#33101828"),
        // semantic status: error (coral) · success (emerald) · pending / busy (gold) · information (blue) · warning (orange)
        ("ShellRed",       "#F4736B", "#C2342C"),
        ("ShellGreen",     "#34C77B", "#177543"),
        ("ShellAmber",     "#F5BE36", "#8A5E00"),
        ("ShellBlue",      "#559BFA", "#1F66BE"),
        ("ShellOrange",    "#F59A4A", "#A64A0B"),
        ("ShellPurple",    "#A99BF0", "#5B47B8"),   // tasks
        ("ShellSuccess",   "#34C77B", "#177543"),
        ("ShellWarning",   "#F59A4A", "#A64A0B"),
        ("ShellError",     "#F4736B", "#C2342C"),
        ("ShellInfo",      "#559BFA", "#1F66BE"),
        ("ShellRedTint",   "#2EF4736B", "#FBEAE8"),
        ("ShellGreenTint", "#2634C77B", "#E3F3EA"),
        ("ShellAmberTint", "#2EF5BE36", "#FBF1DC"),
        ("ShellBlueTint",  "#26559BFA", "#E8F1FC"),
        ("LogoFill",       "#F4F6FA", "#0B4D36"),   // v0.6.1 the fox logo
        ("ShellTeal",      "#36C8B2", "#0F6F65"),   // secondary accent (also "View" links)
        // shortcut cards: a calm tinted surface, a quiet accent line, a soft circle behind the icon
        ("TintTeal",       "#18292B", "#EDF7F5"),
        ("TintTealLine",   "#22474A", "#C7E5DF"),
        ("TintBlue",       "#1A2536", "#EDF3FC"),
        ("TintBlueLine",   "#2A4366", "#CADBF3"),
        ("TintRed",        "#2A1F25", "#FCF0EF"),
        ("TintRedLine",    "#523339", "#F0CFCB"),
        ("TintPurple",     "#211F33", "#F3F1FB"),
        ("TintPurpleLine", "#3E3863", "#D9D2F1"),
        // 1.0 the Home shortcut cards like the new design: Orders blue · Products green · Reports purple · Tasks amber
        ("TintGreen",      "#162A24", "#EAF7F0"),
        ("TintGreenLine",  "#24493C", "#C3E6D2"),
        ("TintAmber",      "#2A2416", "#FDF4E3"),
        ("TintAmberLine",  "#4D4026", "#F2DDB0"),
        ("IconGreen",      "#2634C77B", "#1F177543"),
        ("IconAmber",      "#26F5BE36", "#1F8A5E00"),
        // 1.0 the Home clock
        ("ClockInk",       "#D6F0FF", "#0E2554"),
        ("ClockTrack",     "#22FFFFFF", "#1A0E2554"),
        ("IconTeal",       "#2636C8B2", "#1F13796E"),
        ("IconBlue",       "#26559BFA", "#1F1F66BE"),
        ("IconRed",        "#26F4736B", "#1FC2342C"),
        ("IconPurple",     "#26A99BF0", "#1F5B47B8"),
        // production progress: finished · where the order is now · still to come · the whole order done
        ("StageDone",      "#A88524", "#C9A54A"),
        ("StageCurrent",   "#F5BE36", "#E0A82A"),
        ("StageCurrentInk","#1A1505", "#2A1F05"),
        ("StageComplete",  "#34C77B", "#1E9A58"),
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
        ApplyAccent(res, dark);
        WindowFrame.RefreshAll();
        Changed?.Invoke();
    }

    /// <summary>1.0 the accent colour from My profile → Appearance, with its day / night versions.</summary>
    public static string AccentKey { get; private set; } = Accent.DefaultKey;
    public static string AccentHex { get; private set; } = "";
    public static event Action? AccentChanged;

    /// <summary>Sets the accent (kept on this PC) and re-colours everything at once.</summary>
    public static void SetAccent(string key, string hex)
    {
        AccentKey = key; AccentHex = hex;
        var res = Application.Current?.Resources;
        if (res != null) ApplyAccent(res, IsDark);
        WindowFrame.RefreshAll();
        AccentChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>At start: the accent saved on this PC.</summary>
    public static void LoadAccent(string key, string hex) { AccentKey = string.IsNullOrEmpty(key) ? Accent.DefaultKey : key; AccentHex = hex ?? ""; }

    private static void ApplyAccent(ResourceDictionary res, bool dark)
    {
        var hex = AccentHex.Length > 0 ? AccentHex : Accent.Palette.FirstOrDefault(p => p.Key == AccentKey)?.Hex ?? "#2468D8";
        var t = Accent.Tokens(AccentKey, hex, dark);
        void Put(string k, Color c) { var b = new SolidColorBrush(c); b.Freeze(); res[k] = b; }
        foreach (var (k, c) in t) Put(k, c);
        var brand = t["Brand"];
        Put("ShellSelect", Color.FromArgb(dark ? (byte)0x24 : (byte)0x26, brand.R, brand.G, brand.B));
        Put("StageCurrent", brand);
        Put("StageCurrentInk", t["OnBrand"]);
        var card = (Color)ColorConverter.ConvertFromString(dark ? "#1A2028" : "#FFFFFF");
        Put("StageDone", Mix(brand, card, dark ? 0.62 : 0.72));
    }

    private static Color Mix(Color a, Color b, double wa) =>
        Color.FromRgb((byte)(a.R * wa + b.R * (1 - wa)), (byte)(a.G * wa + b.G * (1 - wa)), (byte)(a.B * wa + b.B * (1 - wa)));

    public static void Toggle() => Apply(!IsDark);
}
