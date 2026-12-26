using System.Windows.Media;
using NexOrderDesk.Models;
namespace NexOrderDesk.Core;

/// <summary>
/// 1.0 the accent colour (My profile → Appearance): the colour of buttons, links, selections and highlights. Two hand-tuned
/// accents (Ocean blue, the default like the new design, and PromoSys gold) and any colour from the palette - each gets a
/// day and a night version, its text colour readable (4.5:1) on every surface, and white or dark ink on top of it.
/// </summary>
public static class Accent
{
    public sealed record Preset(string Key, string Name, string Hex);

    public const string DefaultKey = "ocean";

    /// <summary>The colour swatches (like Windows): the two tuned accents first, then the palette.</summary>
    public static readonly IReadOnlyList<Preset> Palette = new[]
    {
        new Preset("ocean", "Ocean blue", "#2468D8"), new Preset("gold", "PromoSys gold", "#F5BE36"),
        new Preset("c1", "Yellow gold", "#FFB900"), new Preset("c2", "Gold", "#FF8C00"), new Preset("c3", "Orange bright", "#F7630C"), new Preset("c4", "Orange dark", "#CA5010"),
        new Preset("c5", "Rust", "#DA3B01"), new Preset("c6", "Pale rust", "#EF6950"), new Preset("c7", "Brick red", "#D13438"), new Preset("c8", "Mod red", "#FF4343"),
        new Preset("c9", "Pale red", "#E74856"), new Preset("c10", "Red", "#E81123"), new Preset("c11", "Rose bright", "#EA005E"), new Preset("c12", "Rose", "#C30052"),
        new Preset("c13", "Plum light", "#E3008C"), new Preset("c14", "Plum", "#BF0077"), new Preset("c15", "Orchid light", "#C239B3"), new Preset("c16", "Orchid", "#9A0089"),
        new Preset("c17", "Default blue", "#0078D4"), new Preset("c18", "Navy blue", "#0063B1"), new Preset("c19", "Purple shadow", "#8E8CD8"), new Preset("c20", "Purple shadow dark", "#6B69D6"),
        new Preset("c21", "Iris pastel", "#8764B8"), new Preset("c22", "Iris spring", "#744DA9"), new Preset("c23", "Violet red light", "#B146C2"), new Preset("c24", "Violet red", "#881798"),
        new Preset("c25", "Cool blue bright", "#0099BC"), new Preset("c26", "Cool blue", "#2D7D9A"), new Preset("c27", "Seafoam", "#00B7C3"), new Preset("c28", "Seafoam teal", "#038387"),
        new Preset("c29", "Mint light", "#00B294"), new Preset("c30", "Mint dark", "#018574"), new Preset("c31", "Turf green", "#00CC6A"), new Preset("c32", "Sport green", "#10893E"),
        new Preset("c33", "Gray", "#7A7574"), new Preset("c34", "Gray brown", "#5D5A58"), new Preset("c35", "Steel blue", "#68768A"), new Preset("c36", "Metal blue", "#515C6B"),
        new Preset("c37", "Pale moss", "#567C73"), new Preset("c38", "Moss", "#486860"), new Preset("c39", "Meadow green", "#498205"), new Preset("c40", "Green", "#107C10"),
        new Preset("c41", "Overcast", "#767676"), new Preset("c42", "Storm", "#4C4A48"), new Preset("c43", "Blue gray", "#69797E"), new Preset("c44", "Gray dark", "#4A5459"),
        new Preset("c45", "Liddy green", "#647C64"), new Preset("c46", "Sage", "#525E54"), new Preset("c47", "Camouflage desert", "#847545"), new Preset("c48", "Camouflage", "#7E735F"),
    };

    /// <summary>The accent tokens (night, day) for this colour.</summary>
    public static Dictionary<string, Color> Tokens(string key, string hex, bool dark)
    {
        if (key == "gold")
            return Map(dark, "#F5BE36", "#C89420", "#F5BE36", "#7E5A0C", "#F8CC5C", "#D6A433", "#DDA824", "#B3831A", "#17140A", "#1E1606");
        if (key == "ocean")
            return Map(dark, "#4FB8F5", "#2468D8", "#6CC6F7", "#1F5FC4", "#74C8F8", "#3A7BE3", "#3AA3E3", "#1C57BD", "#04182A", "#FFFFFF");
        return Derive(Parse(hex), dark);
    }

    private static Dictionary<string, Color> Map(bool dark, string bD, string bL, string tD, string tL, string hD, string hL, string pD, string pL, string oD, string oL)
    {
        var brand = Parse(dark ? bD : bL);
        return Build(brand, Parse(dark ? tD : tL), Parse(dark ? hD : hL), Parse(dark ? pD : pL), Parse(dark ? oD : oL));
    }

    private static Dictionary<string, Color> Build(Color brand, Color text, Color hover, Color pressed, Color on) => new()
    {
        ["Brand"] = brand, ["BrandText"] = text, ["BrandHover"] = hover, ["BrandPressed"] = pressed, ["OnBrand"] = on,
        ["BrandSoft"] = Color.FromArgb(0x33, brand.R, brand.G, brand.B), ["BrandTint"] = Color.FromArgb(0x1F, brand.R, brand.G, brand.B),
    };

    // night surfaces / day surfaces the accent text must stay readable on
    private static readonly Color[] NightSurfaces = { Parse("#11151B"), Parse("#161B23"), Parse("#08090C"), Parse("#0C0F13"), Parse("#1A212B") };
    private static readonly Color[] DaySurfaces = { Parse("#FFFFFF"), Parse("#F3F4F6"), Parse("#F5F6F8"), Parse("#EAECEF") };

    /// <summary>Any colour: lighter at night, deeper by day; the text version is moved until it reads 4.5:1 everywhere.</summary>
    public static Dictionary<string, Color> Derive(Color c, bool dark)
    {
        var (h, s, l) = ToHsl(c);
        Color brand = dark ? FromHsl(h, s, Math.Clamp(Math.Max(l, 0.58), 0, 0.78)) : FromHsl(h, s, Math.Clamp(Math.Min(l, 0.50), 0.30, 1));
        var surfaces = dark ? NightSurfaces : DaySurfaces;
        double tl = ToHsl(brand).L;
        Color text = brand;
        for (int i = 0; i < 40 && surfaces.Any(sf => ColorMath.Contrast(text, sf) < 4.5); i++)
        {
            tl = dark ? Math.Min(0.97, tl + 0.02) : Math.Max(0.05, tl - 0.02);
            text = FromHsl(h, s, tl);
        }
        var hover = FromHsl(h, s, Math.Clamp(ToHsl(brand).L + (dark ? 0.06 : 0.06), 0, 0.95));
        var pressed = FromHsl(h, s, Math.Clamp(ToHsl(brand).L - 0.07, 0.05, 1));
        Color white = Colors.White, ink = Parse("#111418");
        var on = ColorMath.Contrast(white, brand) >= ColorMath.Contrast(ink, brand) ? white : ink;
        return Build(brand, text, hover, pressed, on);
    }

    public static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static (double H, double S, double L) ToHsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, h = 0, s = 0;
        if (max != min)
        {
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h /= 6;
        }
        return (h, s, l);
    }

    public static Color FromHsl(double h, double s, double l)
    {
        double r, g, b;
        if (s == 0) r = g = b = l;
        else
        {
            static double Hue(double p, double q, double t)
            {
                if (t < 0) t += 1; if (t > 1) t -= 1;
                if (t < 1 / 6.0) return p + (q - p) * 6 * t;
                if (t < 0.5) return q;
                if (t < 2 / 3.0) return p + (q - p) * (2 / 3.0 - t) * 6;
                return p;
            }
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            r = Hue(p, q, h + 1 / 3.0); g = Hue(p, q, h); b = Hue(p, q, h - 1 / 3.0);
        }
        return Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
    }
}
