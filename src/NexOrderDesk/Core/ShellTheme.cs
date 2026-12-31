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

    /// <summary>Puts the colours of the mode into the app resources (call once at start, then on every switch).
    /// 1.0.5 with Liquid glass on and a fixed glass appearance (Dark / Light), switching day / night also switches the glass
    /// appearance, so the sun button keeps working.</summary>
    public static void Apply(bool dark)
    {
        if (_started && Glass && GlassCfg.Appearance != GlassAppearance.Follow && dark != (GlassCfg.Appearance == GlassAppearance.Dark))
        {
            GlassCfg.Appearance = dark ? GlassAppearance.Dark : GlassAppearance.Light;
            SaveGlass();
        }
        _appDark = dark; _started = true;
        Render();
    }

    private static bool _appDark = true, _started;
    /// <summary>The app's own day / night switch (what the glass "Follow" appearance uses).</summary>
    public static bool AppDark => _appDark;

    /// <summary>Day or night as shown: the app's switch, or the glass appearance while Liquid glass is on.</summary>
    public static bool EffectiveDark(bool appDark, bool glass, GlassConfig cfg) =>
        glass && cfg.Appearance != GlassAppearance.Follow ? cfg.Appearance == GlassAppearance.Dark : appDark;

    private static void Render()
    {
        var dark = EffectiveDark(_appDark, Glass, GlassCfg);
        IsDark = dark;
        var res = Application.Current?.Resources;
        if (res == null) return;
        var built = BuildResources(dark, Glass, GlassCfg, null);
        foreach (var key in built.Keys) res[key] = built[key];
        GlassShadow = Glass ? built["GlassShadow"] as System.Windows.Media.Effects.Effect : null;
        LiteMode.ApplyEffects();
        WindowFrame.RefreshAll();
        Changed?.Invoke();
    }

    /// <summary>
    /// 1.0.5 every colour of the app for day or night, with or without Liquid glass (also used for the live preview, with a
    /// smaller picture behind the glass).
    /// </summary>
    public static ResourceDictionary BuildResources(bool dark, bool glass, GlassConfig cfg, Size? backdrop)
    {
        var d = new ResourceDictionary();
        foreach (var (key, dk, l) in Palette)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? dk : l));
            b.Freeze();
            d[key] = b;
        }
        ApplyAccent(d, dark);
        // the frosted-control keys: plain (no glass) values
        d["CtlSheen"] = Brushes.Transparent; d["CtlRim"] = Brushes.Transparent;
        d["CtlOnFill"] = d["Brand"]; d["CtlOnInk"] = d["OnBrand"]; d["CtlBox"] = d["ShellInput"];
        d["GlassRim"] = new Thickness(1);
        d["GlassShadow"] = null;
        if (glass)
        {
            var brand = d["Brand"] is SolidColorBrush sb ? sb.Color : Colors.Gold;
            var g = GlassRenderer.Build(cfg.Mode, cfg.For(cfg.Mode), dark, brand, GlassRenderer.UseQuality(cfg.Quality), cfg.ReduceTransparency,
                                        backdrop ?? new Size(800, 500));
            foreach (var key in g.Keys) d[key] = g[key];
        }
        return d;
    }

    // ---------------------------------------------------------------- 1.0.4 Liquid glass (My profile → Appearance, off by default)
    /// <summary>
    /// The "liquid glass" look of current Windows / Android / iOS designs. 1.0.5: six looks (Midnight Crystal - the default -,
    /// Clear Liquid, Frosted, Blur, Dark Crystal, Minimal), each with its own settings, drawn by GlassRenderer; presets and
    /// a live preview in the Liquid glass window. The order sheets stay on white paper.
    /// </summary>
    public static bool Glass { get; private set; }
    public static GlassConfig GlassCfg { get; private set; } = new();
    /// <summary>The shadow of the current glass look (null without glass); Lite mode still hides shadows.</summary>
    public static System.Windows.Media.Effects.Effect? GlassShadow { get; private set; }
    public static event Action? GlassChanged;

    public static void SetGlass(bool on)
    {
        if (Glass == on) return;
        Glass = on;
        Render();
        GlassChanged?.Invoke();
    }

    /// <summary>A new glass look or new settings, shown everywhere at once (and kept on this PC).</summary>
    public static void SetGlassConfig(GlassConfig cfg, bool save = true)
    {
        GlassCfg = cfg.Copy();
        if (save) SaveGlass();
        Render();
        GlassChanged?.Invoke();
    }

    private static void SaveGlass()
    {
        try { Services.UiPrefs.Instance.GlassSettings = GlassCfg.Copy(); Services.UiPrefs.Instance.Save(); } catch { }
    }

    /// <summary>At start: the choice saved on this PC (before the first Apply).</summary>
    public static void LoadGlass(bool on, GlassConfig? cfg = null) { Glass = on; if (cfg != null) GlassCfg = cfg.Copy(); }

    /// <summary>1.0 the accent colour from My profile → Appearance, with its day / night versions.</summary>
    public static string AccentKey { get; private set; } = Accent.DefaultKey;
    public static string AccentHex { get; private set; } = "";
    public static event Action? AccentChanged;

    /// <summary>Sets the accent (kept on this PC) and re-colours everything at once.</summary>
    public static void SetAccent(string key, string hex)
    {
        AccentKey = key; AccentHex = hex;
        if (Glass) Render();                           // the glass colour field uses the accent
        else
        {
            var res = Application.Current?.Resources;
            if (res != null) { ApplyAccent(res, IsDark); res["CtlOnFill"] = res["Brand"]; res["CtlOnInk"] = res["OnBrand"]; }
            WindowFrame.RefreshAll();
            Changed?.Invoke();
        }
        AccentChanged?.Invoke();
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
