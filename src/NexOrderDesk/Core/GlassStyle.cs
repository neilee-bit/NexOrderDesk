namespace NexOrderDesk.Core;

/// <summary>1.0.5 the six Liquid glass looks. Each has its own rendering recipe (GlassRenderer) and its own saved settings.</summary>
public enum GlassMode { MidnightCrystal, ClearLiquid, Frosted, Blur, DarkCrystal, Minimal }

/// <summary>Which colours the glass uses: always dark, always light, or the app's day / night switch.</summary>
public enum GlassAppearance { Dark, Light, Follow }

/// <summary>Auto picks Quality on a PC with a full graphics card and Performance otherwise.</summary>
public enum GlassQuality { Auto, Quality, Performance }

/// <summary>
/// 1.0.5 the settings of one glass look. Every value changes the picture (see GlassRenderer): percentages 0-100, the light
/// direction in degrees (-180 to 180, 0 = light from the top, -45 = from the top left), the rim in tenths of a pixel.
/// </summary>
public sealed class GlassParams
{
    public int Opacity { get; set; }          // Background opacity: how solid the panes are
    public int Tint { get; set; }             // Glass tint: how much of the look's colour is in the glass
    public int Strength { get; set; }         // Glass strength: how strong the whole effect is
    public int Refraction { get; set; }       // the lens light bent along the pane edges
    public int Dispersion { get; set; }       // coloured fringes on the rims (prism)
    public int Distortion { get; set; }       // how much the colour field behind is warped
    public int Frost { get; set; }            // grain and milkiness
    public int Blur { get; set; }             // how soft the colour field behind is
    public int LightDirection { get; set; }   // -180 .. 180
    public int LightIntensity { get; set; }
    public int EdgeHighlight { get; set; }
    public int Specular { get; set; }         // the sheen streak across a pane
    public int Shadow { get; set; }
    public int Depth { get; set; }
    public int Border { get; set; }           // rim thickness in tenths of a pixel (5 = 0.5 px .. 30 = 3 px)
    public int InnerHighlight { get; set; }
    public int Contrast { get; set; }         // surface contrast: text surfaces against the field

    public GlassParams Copy() => (GlassParams)MemberwiseClone();

    public bool SameAs(GlassParams o) => GlassStyle.Controls.All(c => c.Get(this) == c.Get(o));

    /// <summary>Keeps every value in its range (old or edited files).</summary>
    public GlassParams Clamp()
    {
        foreach (var c in GlassStyle.Controls) c.Set(this, Math.Clamp(c.Get(this), c.Min, c.Max));
        return this;
    }
}

/// <summary>A saved combination: a look and its settings.</summary>
public sealed class GlassPreset
{
    public string Name { get; set; } = "";
    public GlassMode Mode { get; set; }
    public GlassParams Params { get; set; } = new();
    public bool BuiltIn { get; set; }
}

/// <summary>Everything about Liquid glass on this PC (kept in ui.json).</summary>
public sealed class GlassConfig
{
    public GlassMode Mode { get; set; } = GlassMode.MidnightCrystal;
    public GlassAppearance Appearance { get; set; } = GlassAppearance.Dark;
    public GlassQuality Quality { get; set; } = GlassQuality.Auto;
    public bool ReduceTransparency { get; set; }
    public bool ReduceMotion { get; set; }
    /// <summary>Each look's own settings (by mode name).</summary>
    public Dictionary<string, GlassParams> PerMode { get; set; } = new();
    public List<GlassPreset> Custom { get; set; } = new();

    public GlassParams For(GlassMode m)
    {
        if (!PerMode.TryGetValue(m.ToString(), out var p) || p == null) PerMode[m.ToString()] = p = GlassStyle.Defaults(m);
        return p.Clamp();
    }

    public void Set(GlassMode m, GlassParams p) => PerMode[m.ToString()] = p.Copy().Clamp();

    public GlassConfig Copy()
    {
        var c = (GlassConfig)MemberwiseClone();
        c.PerMode = PerMode.ToDictionary(kv => kv.Key, kv => kv.Value.Copy());
        c.Custom = Custom.Select(p => new GlassPreset { Name = p.Name, Mode = p.Mode, Params = p.Params.Copy() }).ToList();
        return c;
    }
}

public static class GlassStyle
{
    /// <summary>One slider: its group, name, range and unit, and how to read / write it.</summary>
    public sealed record Control(string Key, string Group, string Name, int Min, int Max, string Unit, Func<GlassParams, int> Get, Action<GlassParams, int> Set, string Hint)
    {
        public string Show(int v) => Unit switch { "°" => $"{v:+0;-0;0}°", "px" => $"{v / 10.0:0.0} px", _ => $"{v}%" };
    }

    public static readonly Control[] Controls =
    {
        new("opacity", "Transparency", "Background opacity", 0, 100, "%", p => p.Opacity, (p, v) => p.Opacity = v, "How solid the panes are"),
        new("tint", "Transparency", "Glass tint", 0, 100, "%", p => p.Tint, (p, v) => p.Tint = v, "How much of the look's colour is in the glass"),
        new("strength", "Transparency", "Glass strength", 0, 100, "%", p => p.Strength, (p, v) => p.Strength = v, "How strong the whole effect is"),
        new("refraction", "Optical effects", "Refraction", 0, 100, "%", p => p.Refraction, (p, v) => p.Refraction = v, "Light bent along the edges of each pane"),
        new("dispersion", "Optical effects", "Dispersion", 0, 100, "%", p => p.Dispersion, (p, v) => p.Dispersion = v, "Prism colours on the glass edges"),
        new("distortion", "Optical effects", "Distortion", 0, 100, "%", p => p.Distortion, (p, v) => p.Distortion = v, "How much the colours behind the glass are warped"),
        new("frost", "Optical effects", "Frost", 0, 100, "%", p => p.Frost, (p, v) => p.Frost = v, "Grain and milkiness"),
        new("blur", "Optical effects", "Blur intensity", 0, 100, "%", p => p.Blur, (p, v) => p.Blur = v, "How soft the colours behind the glass are"),
        new("lightdir", "Lighting", "Light direction", -180, 180, "°", p => p.LightDirection, (p, v) => p.LightDirection = v, "Where the light comes from (0° top, -45° top left)"),
        new("light", "Lighting", "Light intensity", 0, 100, "%", p => p.LightIntensity, (p, v) => p.LightIntensity = v, "How bright the light is"),
        new("edge", "Lighting", "Edge highlight", 0, 100, "%", p => p.EdgeHighlight, (p, v) => p.EdgeHighlight = v, "The bright rim where light catches the edge"),
        new("specular", "Lighting", "Specular reflection", 0, 100, "%", p => p.Specular, (p, v) => p.Specular = v, "The sheen across each pane"),
        new("shadow", "Lighting", "Glass shadow", 0, 100, "%", p => p.Shadow, (p, v) => p.Shadow = v, "The shadow under raised glass"),
        new("depth", "Depth", "Glass depth", 0, 100, "%", p => p.Depth, (p, v) => p.Depth = v, "How thick the glass looks"),
        new("border", "Depth", "Border thickness", 5, 30, "px", p => p.Border, (p, v) => p.Border = v, "The width of the glass rim"),
        new("inner", "Depth", "Inner highlight", 0, 100, "%", p => p.InnerHighlight, (p, v) => p.InnerHighlight = v, "The soft light inside the top edge"),
        new("contrast", "Depth", "Surface contrast", 0, 100, "%", p => p.Contrast, (p, v) => p.Contrast = v, "How much text surfaces stand out"),
    };

    public static Control ControlOf(string key) => Controls.First(c => c.Key == key);

    /// <summary>Name, one-line description and the settings that matter for each look.</summary>
    public sealed record ModeInfo(GlassMode Mode, string Name, string Line, string[] Keys);

    private static readonly string[] All = Controls.Select(c => c.Key).ToArray();

    public static readonly ModeInfo[] Modes =
    {
        new(GlassMode.MidnightCrystal, "Midnight Crystal", "Dark graphite glass with icy-blue edges", All),
        new(GlassMode.ClearLiquid, "Clear Liquid", "Almost invisible glass, strong refraction",
            new[] { "opacity", "tint", "strength", "refraction", "dispersion", "distortion", "lightdir", "light", "edge", "specular", "shadow", "depth", "border", "inner" }),
        new(GlassMode.Frosted, "Frosted Glass", "Soft, diffused, milky surfaces",
            new[] { "opacity", "tint", "strength", "frost", "blur", "lightdir", "light", "edge", "shadow", "depth", "border", "inner", "contrast" }),
        new(GlassMode.Blur, "Blur Glass", "Smooth blur, clean and clear",
            new[] { "opacity", "tint", "blur", "distortion", "lightdir", "light", "edge", "shadow", "depth", "border", "contrast" }),
        new(GlassMode.DarkCrystal, "Dark Crystal", "Deep tinted glass, strongest contrast",
            new[] { "opacity", "tint", "strength", "refraction", "lightdir", "light", "edge", "specular", "shadow", "depth", "border", "inner", "contrast" }),
        new(GlassMode.Minimal, "Minimal Glass", "Very subtle, thin and quiet",
            new[] { "opacity", "tint", "blur", "edge", "shadow", "border", "inner" }),
    };

    public static ModeInfo Info(GlassMode m) => Modes.First(i => i.Mode == m);

    private static GlassParams P(int op, int tint, int str, int refr, int disp, int dist, int frost, int blur, int dir, int light, int edge, int spec,
                                 int shadow, int depth, int border, int inner, int contrast) =>
        new() { Opacity = op, Tint = tint, Strength = str, Refraction = refr, Dispersion = disp, Distortion = dist, Frost = frost, Blur = blur,
                LightDirection = dir, LightIntensity = light, EdgeHighlight = edge, Specular = spec, Shadow = shadow, Depth = depth, Border = border,
                InnerHighlight = inner, Contrast = contrast };

    /// <summary>Each look's starting settings. Midnight Crystal uses the values asked for as the default experience.</summary>
    public static GlassParams Defaults(GlassMode m) => m switch
    {
        //                               op tint str refr disp dist frost blur dir light edge spec shad depth bord inner contr
        GlassMode.MidnightCrystal => P(28, 52, 70, 78, 18, 30, 24, 32, -45, 58, 72, 66, 38, 44, 10, 50, 60),
        GlassMode.ClearLiquid     => P(12, 14, 75, 88, 30, 45, 0, 18, -45, 62, 80, 72, 30, 40, 10, 55, 45),
        GlassMode.Frosted         => P(46, 34, 60, 20, 0, 15, 78, 82, -30, 50, 48, 30, 34, 36, 10, 62, 55),
        GlassMode.Blur            => P(34, 26, 55, 10, 0, 20, 0, 90, -45, 45, 40, 20, 30, 30, 10, 35, 55),
        GlassMode.DarkCrystal     => P(72, 78, 65, 40, 6, 20, 10, 40, -45, 50, 60, 48, 52, 58, 12, 40, 85),
        GlassMode.Minimal         => P(40, 18, 30, 0, 0, 10, 0, 55, -45, 35, 30, 12, 16, 14, 5, 25, 50),
        _ => P(28, 52, 70, 78, 18, 30, 24, 32, -45, 58, 72, 66, 38, 44, 10, 50, 60),
    };

    /// <summary>The ready-made combinations (people can change them and save their own).</summary>
    public static readonly GlassPreset[] Presets =
    {
        new() { Name = "Arctic Blue", Mode = GlassMode.MidnightCrystal, BuiltIn = true, Params = P(22, 40, 80, 85, 26, 34, 18, 28, -60, 70, 86, 74, 34, 48, 10, 60, 58) },
        new() { Name = "Obsidian", Mode = GlassMode.DarkCrystal, BuiltIn = true, Params = P(84, 90, 60, 30, 0, 12, 6, 36, -45, 42, 50, 40, 60, 66, 12, 30, 92) },
        new() { Name = "Clear Crystal", Mode = GlassMode.ClearLiquid, BuiltIn = true, Params = P(16, 10, 80, 92, 36, 50, 0, 14, -40, 66, 84, 78, 28, 44, 10, 60, 50) },
        new() { Name = "Soft Frost", Mode = GlassMode.Frosted, BuiltIn = true, Params = P(52, 30, 55, 14, 0, 10, 90, 88, -20, 46, 40, 24, 30, 32, 10, 66, 58) },
        new() { Name = "Deep Blur", Mode = GlassMode.Blur, BuiltIn = true, Params = P(30, 30, 60, 8, 0, 26, 0, 100, -45, 40, 36, 16, 36, 34, 10, 30, 60) },
        new() { Name = "Pure Transparent", Mode = GlassMode.ClearLiquid, BuiltIn = true, Params = P(4, 4, 70, 70, 20, 40, 0, 10, -45, 55, 70, 60, 20, 30, 8, 45, 40) },
    };
}
