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
        ("ShellBg",        "#08090C", "#F3F4F6"),
        ("ShellSide",      "#06080A", "#EAECEF"),
        ("ShellBar",       "#090B0E", "#F7F8FA"),
        ("ShellPanel",     "#0C0F13", "#F7F8FA"),
        ("ShellCard",      "#11151B", "#FFFFFF"),
        ("ShellRow",       "#13181F", "#FFFFFF"),
        ("ShellCardHover", "#1A212B", "#F0F2F5"),
        ("ShellRaised",    "#161B23", "#F5F6F8"),
        // borders
        ("ShellLine",      "#232B36", "#D8DEE6"),
        ("ShellLineSoft",  "#1A2029", "#E6E9EE"),
        // inputs
        ("ShellInput",     "#0E1217", "#FFFFFF"),
        ("ShellInputLine", "#2C3542", "#C9D1DC"),
        // text: primary · secondary · muted · disabled
        ("ShellText",      "#F4F6FA", "#202936"),
        ("ShellMuted",     "#A6B1C0", "#586576"),
        ("ShellFaint",     "#808B9C", "#5E6979"),
        ("ShellDisabled",  "#5A6574", "#A3ACB8"),
        ("ShellDisabledBg","#12161C", "#EEF0F3"),
        ("SegPending",     "#232B36", "#D8DEE6"),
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
        ("ShellHoliday",   "#FFD43B", "#A87A00"),   // 1.0.2 holiday day numbers (yellow; readable on white by day)
        ("ShellHolidayTint", "#26FFD43B", "#FFF6D6"),
        ("ShellGlass",     "#EB1A2029", "#E6FFFFFF"),
        ("ShellTipBg",     "#E9EDF2", "#1B222C"),   // 1.0.2 tooltips in strong contrast (light on the dark look, dark on the light look)
        ("ShellTipText",   "#0B0F14", "#FFFFFF"),   // 1.0.2 the floating page bar (frosted, the list shows through a little)
        ("ShellGlassLine", "#47FFFFFF", "#290F172A"),
        ("ShellGlassShine","#14FFFFFF", "#99FFFFFF"),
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
        ("TintBlue",       "#0D1724", "#EDF3FC"),
        ("TintBlueLine",   "#1D3450", "#CADBF3"),
        ("TintRed",        "#2A1F25", "#FCF0EF"),
        ("TintRedLine",    "#523339", "#F0CFCB"),
        ("TintPurple",     "#14112A", "#F3F1FB"),
        ("TintPurpleLine", "#2D2752", "#D9D2F1"),
        // 1.0 the Home shortcut cards like the new design: Orders blue · Products green · Reports purple · Tasks amber
        ("TintGreen",      "#0C1A15", "#EAF7F0"),
        ("TintGreenLine",  "#1C3A2F", "#C3E6D2"),
        ("TintAmber",      "#19150B", "#FDF4E3"),
        ("TintAmberLine",  "#3B3017", "#F2DDB0"),
        ("IconGreen",      "#2634C77B", "#1F177543"),
        ("IconAmber",      "#26F5BE36", "#1F8A5E00"),
        // 1.0 the Home clock
        ("ClockInk",       "#D6F0FF", "#0E2554"),
        ("ClockTrack",     "#1CFFFFFF", "#1A0E2554"),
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
        if (Glass) ApplyGlass(res, dark);
        WindowFrame.RefreshAll();
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- 1.0.4 Liquid glass (My profile → Appearance, off by default)
    /// <summary>
    /// The "liquid glass" look of current Windows / Android / iOS designs: the app's surfaces become frosted, see-through panes
    /// over a soft, slowly-blended colour field made from the accent colour; every pane gets a bright glass rim along its top
    /// edge. Text stays on calm, readable surfaces (lists, menus and inputs stay nearly solid); the order sheets stay on white
    /// paper. It costs nothing while running (no live blur, no animation).
    /// </summary>
    public static bool Glass { get; private set; }

    public static void SetGlass(bool on)
    {
        if (Glass == on) return;
        Glass = on;
        Apply(IsDark);
    }

    /// <summary>At start: the choice saved on this PC (before the first Apply).</summary>
    public static void LoadGlass(bool on) => Glass = on;

    private static void ApplyGlass(ResourceDictionary res, bool dark)
    {
        Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        void Put(string k, string hex) { var b = new SolidColorBrush(C(hex)); b.Freeze(); res[k] = b; }
        var brand = res["Brand"] is SolidColorBrush sb ? sb.Color : C("#F5BE36");

        // the colour field behind everything: a deep (night) / pale (day) base with three soft light pools
        var field = new DrawingGroup();
        var all = new RectangleGeometry(new Rect(0, 0, 1, 1));
        field.Children.Add(new GeometryDrawing(new SolidColorBrush(C(dark ? "#070A12" : "#EEF2F8")), null, all));
        void Pool(Color c, byte alpha, double x, double y, double r)
        {
            var g = new RadialGradientBrush { Center = new Point(x, y), GradientOrigin = new Point(x, y), RadiusX = r, RadiusY = r * 1.25 };
            g.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, c.R, c.G, c.B), 0));
            g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(alpha / 3), c.R, c.G, c.B), 0.55));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
            field.Children.Add(new GeometryDrawing(g, null, all));
        }
        Pool(brand, (byte)(dark ? 0x40 : 0x38), 0.12, 0.08, 0.55);
        Pool(C(dark ? "#3A7BFF" : "#7FB2FF"), (byte)(dark ? 0x36 : 0x40), 0.92, 0.30, 0.50);
        Pool(C(dark ? "#2BD4B4" : "#8EE6D2"), (byte)(dark ? 0x2A : 0x3A), 0.45, 1.02, 0.60);
        var bg = new DrawingBrush(field) { Stretch = Stretch.Fill };
        bg.Freeze();
        res["ShellBg"] = bg;

        // frosted panes: see-through where they are big (side bar, top bar, panels), nearly solid where text is dense
        if (dark)
        {
            Put("ShellSide", "#99080C14"); Put("ShellBar", "#8A0A0F18"); Put("ShellPanel", "#990E141E");
            Put("ShellCard", "#D9121926"); Put("ShellRow", "#E6141B28"); Put("ShellCardHover", "#E61C2534");
            Put("ShellRaised", "#B81A2230"); Put("ShellInput", "#E60B0F17"); Put("ShellGlass", "#C7141B26");
        }
        else
        {
            Put("ShellSide", "#A6F4F7FC"); Put("ShellBar", "#99FFFFFF"); Put("ShellPanel", "#94FFFFFF");
            Put("ShellCard", "#E6FFFFFF"); Put("ShellRow", "#F0FFFFFF"); Put("ShellCardHover", "#F5FFFFFF");
            Put("ShellRaised", "#C2FFFFFF"); Put("ShellInput", "#F2FFFFFF"); Put("ShellGlass", "#D9FFFFFF");
        }

        // the glass rim: bright along the top edge, fading down (light catching the edge of the pane)
        LinearGradientBrush Rim(string top, string bottom)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            g.GradientStops.Add(new GradientStop(C(top), 0));
            g.GradientStops.Add(new GradientStop(C(bottom), 0.35));
            g.GradientStops.Add(new GradientStop(C(bottom), 1));
            g.Freeze();
            return g;
        }
        res["ShellLine"] = dark ? Rim("#73FFFFFF", "#1FFFFFFF") : Rim("#FFFFFFFF", "#33475569");
        res["ShellLineSoft"] = dark ? Rim("#40FFFFFF", "#12FFFFFF") : Rim("#E6FFFFFF", "#1F475569");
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
        // 1.0.1 the stage the order is at: an outlined, tinted pill at night (like the new design), a solid one by day
        Put("StageCurrentBg", dark ? Color.FromArgb(0x26, brand.R, brand.G, brand.B) : brand);
        Put("StageCurrentLine", dark ? brand : Colors.Transparent);
        Put("StageCurrentInk", dark ? t["BrandText"] : t["OnBrand"]);
        var amber = (Color)ColorConverter.ConvertFromString(dark ? "#F5BE36" : "#B7791F");
        Put("StageFinalBg", dark ? Color.FromArgb(0x24, amber.R, amber.G, amber.B) : amber);
        Put("StageFinalLine", dark ? amber : Colors.Transparent);
        Put("StageFinalInk", dark ? amber : Colors.White);
        var card = (Color)ColorConverter.ConvertFromString(dark ? "#11151B" : "#FFFFFF");
        Put("StageDone", Mix(brand, card, dark ? 0.62 : 0.72));
    }

    private static Color Mix(Color a, Color b, double wa) =>
        Color.FromRgb((byte)(a.R * wa + b.R * (1 - wa)), (byte)(a.G * wa + b.G * (1 - wa)), (byte)(a.B * wa + b.B * (1 - wa)));

    public static void Toggle() => Apply(!IsDark);
}
