using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using NexOrderDesk.Cloud;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>1.0.5: the format bar over selected note text, and the multi-look Liquid glass (looks, settings, presets, preview).</summary>
    private static void PromoV105(SettingsService s)
    {
        void Part(string name, Action a)
        {
            try { a(); }
            catch (Exception ex) { Fail($"1.0.5 {name}: {ex.GetType().Name}: {ex.Message} {ex.StackTrace?.Split('\n').FirstOrDefault()}"); }
        }
        var savedCfg = ShellTheme.GlassCfg.Copy();
        try
        {
            Part("note format bar", () => V105NoteBar(s));
            Part("glass defaults", V105GlassDefaults);
            Part("glass looks differ", V105GlassLooks);
            Part("glass settings draw", V105GlassSettings);
            Part("glass appearance", V105GlassAppearance);
            Part("glass window", V105GlassWindow);
        }
        finally
        {
            if (ShellTheme.Glass) ShellTheme.SetGlass(false);
            UiPrefs.Instance.LiquidGlass = false;
            ShellTheme.SetGlassConfig(new GlassConfig { Custom = savedCfg.Custom });
            ShellTheme.Apply(false); AppSession.SignOut();
        }
    }

    // ------------------------------------------------------------------ the Special note format bar
    private static void V105NoteBar(SettingsService s)
    {
        var o = NewOrder(s, SheetLayout.Flags);
        o.OrderNumber = "7401"; o.OrderName = "flags"; o.SpecialNote = "Gold border\nNo fringe";
        var panel = new Views.Sections.DtfSidePanel { DataContext = o, NoteOnly = true, Width = 300, Height = 150 };
        var w = TestWindow(new Border { Child = panel, Background = Brushes.White, Padding = new Thickness(10) }, 360, 260);
        try
        {
            Pump(); Pump();
            var bar = panel.FormatBar;
            var box = (RichTextBox)panel.FindName("NoteBox");
            box.Focus();
            panel.SelectNote(0, 4); bar.Open(); Pump();
            bool opens = bar.IsOpen;
            UiShot(w.Content as FrameworkElement ?? panel, "v105_note_bar_open");
            if (bar.Popup.Child is FrameworkElement barRoot) UiShot(barRoot, "v105_note_bar");
            bar.Italic(); bar.Underline(); Pump();
            panel.SelectNote(5, 6); bar.Strike(); bar.SetColour("g"); Pump();
            panel.SelectNote(11, 2); bar.ShowMarkColours(); bool palette = bar.MarkPaletteOpen; bar.SetMark("p"); Pump();
            var pieces = RichNote.Parse(o.SpecialNoteFmt);
            bool styled = o.SpecialNote == "Gold border\nNo fringe"
                          && pieces.Any(p => p.Italic && p.Underline && p.Text.Contains("Gold"))
                          && pieces.Any(p => p.Strike && p.Colour == "g" && p.Text.Contains("border"))
                          && pieces.Any(p => p.Marked && p.MarkColour == "p" && p.Text.StartsWith("No"));
            // kept with the sheet
            var dto = o.CaptureSheet(_ => "img");
            var back = NewOrder(s, SheetLayout.Flags);
            back.ApplySheet(SheetDto.FromJson(dto.ToJson())!, new Dictionary<string, ImageSource>());
            var again = RichNote.Parse(back.SpecialNoteFmt);
            bool kept = again.Count == pieces.Count && again.Zip(pieces).All(z => z.First.SameStyle(z.Second) && z.First.Text == z.Second.Text);
            // shown again: the runs carry the styles
            var doc = new FlowDocument();
            RichNote.Fill(doc, back.SpecialNoteFmt, back.SpecialNote);
            var runs = doc.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>()).ToList();
            bool drawn = runs.Any(r => r.FontStyle == FontStyles.Italic && r.TextDecorations?.Any(d => d.Location == TextDecorationLocation.Underline) == true)
                         && runs.Any(r => r.TextDecorations?.Any(d => d.Location == TextDecorationLocation.Strikethrough) == true
                                          && r.Foreground is SolidColorBrush { Color: var g } && g == RichNote.Green)
                         && runs.Any(r => r.Background is SolidColorBrush { Color: var m } && m == RichNote.MarkPink);
            bar.Close();
            // submitted: no bar
            back.SetEditable(false);
            panel.DataContext = back; Pump(); Pump();
            panel.SelectNote(0, 4); bar.Open(); Pump();
            bool hidden = !bar.IsOpen;
            Check("1.0.5 Special note: select text → a bar pops up (bold, italic, underline, strike, highlight colours, text colours); kept with the sheet; no bar after submit",
                  opens && palette && styled && kept && drawn && hidden, $"open {opens} palette {palette} styled {styled} kept {kept} drawn {drawn} hidden {hidden} fmt {o.SpecialNoteFmt}");
            Check("1.0.5 Special note: the tools beside the note are gone (the bar replaces them)", panel.FindName("NoteTools") == null, "");
        }
        finally { w.Close(); o.Detach(); }
    }

    // ------------------------------------------------------------------ Liquid glass
    private static void V105GlassDefaults()
    {
        var c = new GlassConfig();
        var m = c.For(GlassMode.MidnightCrystal);
        Check("1.0.5 Liquid glass: off by default; Midnight Crystal, dark, with the asked-for starting values",
              !new UiPrefs().LiquidGlass && c.Mode == GlassMode.MidnightCrystal && c.Appearance == GlassAppearance.Dark
              && m is { Opacity: 28, Tint: 52, Refraction: 78, Depth: 44, Dispersion: 18, Frost: 24, Blur: 32, LightDirection: -45, LightIntensity: 58, EdgeHighlight: 72, Specular: 66, Shadow: 38 }, "");
        Check("1.0.5 Liquid glass: six looks and six presets (Arctic Blue, Obsidian, Clear Crystal, Soft Frost, Deep Blur, Pure Transparent)",
              GlassStyle.Modes.Length == 6 && GlassStyle.Presets.Select(p => p.Name).SequenceEqual(new[] { "Arctic Blue", "Obsidian", "Clear Crystal", "Soft Frost", "Deep Blur", "Pure Transparent" }), "");
        // each look keeps its own settings, and they come back after a restart (saved as JSON in ui.json)
        c.For(GlassMode.Frosted).Frost = 95;
        c.For(GlassMode.ClearLiquid).Refraction = 99;
        c.Custom.Add(new GlassPreset { Name = "Mine", Mode = GlassMode.Blur, Params = GlassStyle.Defaults(GlassMode.Blur) });
        var json = System.Text.Json.JsonSerializer.Serialize(new UiPrefs { GlassSettings = c });
        var back = System.Text.Json.JsonSerializer.Deserialize<UiPrefs>(json)!.GlassSettings;
        Check("1.0.5 Liquid glass: each look's settings are its own and are kept after a restart",
              back.For(GlassMode.Frosted).Frost == 95 && back.For(GlassMode.ClearLiquid).Refraction == 99 && back.For(GlassMode.MidnightCrystal).Frost == 24
              && back.Custom.Count == 1 && back.Custom[0].Mode == GlassMode.Blur, "");
        var wild = new GlassParams { Opacity = 500, LightDirection = -999, Border = 0 }.Clamp();
        Check("1.0.5 Liquid glass: values stay in range", wild.Opacity == 100 && wild.LightDirection == -180 && wild.Border == 5, "");
    }

    /// <summary>A small scene (field, a glass pane with a card) drawn with a set of glass brushes, as pixels.</summary>
    private static byte[] GlassScene(ResourceDictionary d, int w = 180, int h = 110)
    {
        var host = new Grid { Width = w, Height = h, Background = d["ShellBg"] as Brush };
        var pane = new Border
        {
            Margin = new Thickness(22, 14, 22, 14), CornerRadius = new CornerRadius(10), Background = d["ShellPanel"] as Brush, BorderBrush = d["ShellLine"] as Brush,
            BorderThickness = d["GlassRim"] is Thickness t ? t : new Thickness(1), Effect = d["GlassShadow"] as Effect
        };
        pane.Child = new Border { Margin = new Thickness(14, 30, 14, 8), CornerRadius = new CornerRadius(6), Background = d["ShellCard"] as Brush };
        host.Children.Add(pane);
        host.Measure(new Size(w, h)); host.Arrange(new Rect(0, 0, w, h)); host.UpdateLayout();
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(host);
        var px = new byte[w * h * 4];
        rtb.CopyPixels(px, w * 4, 0);
        return px;
    }

    private static double PixelDiff(byte[] a, byte[] b)
    {
        double sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / a.Length;
    }

    private static void V105GlassLooks()
    {
        var brand = Color.FromRgb(0x24, 0x68, 0xD8);
        foreach (var quality in new[] { true, false })
        {
            var shots = GlassStyle.Modes.ToDictionary(m => m.Mode, m => GlassScene(GlassRenderer.Build(m.Mode, GlassStyle.Defaults(m.Mode), true, brand, quality, false, new Size(180, 110))));
            double least = double.MaxValue; string pair = "";
            foreach (var a in shots) foreach (var b in shots)
            {
                if (a.Key >= b.Key) continue;
                var dd = PixelDiff(a.Value, b.Value);
                if (dd < least) { least = dd; pair = $"{a.Key}/{b.Key}"; }
            }
            Check($"1.0.5 Liquid glass ({(quality ? "Quality" : "Performance")}): every look draws differently (not just another background colour)",
                  least > 2.0, $"closest {pair} {least:0.00}");
        }
        // the Quality field is drawn once and kept
        int before = GlassRenderer.CachedFields;
        GlassRenderer.Build(GlassMode.MidnightCrystal, GlassStyle.Defaults(GlassMode.MidnightCrystal), true, brand, true, false, new Size(180, 110));
        Check("1.0.5 Liquid glass: the blurred field is kept and reused (not drawn again)", GlassRenderer.CachedFields == before && before <= 10, $"{before} → {GlassRenderer.CachedFields}");
        var q = GlassRenderer.Build(GlassMode.MidnightCrystal, GlassStyle.Defaults(GlassMode.MidnightCrystal), true, brand, true, false, new Size(200, 120));
        var pf = GlassRenderer.Build(GlassMode.MidnightCrystal, GlassStyle.Defaults(GlassMode.MidnightCrystal), true, brand, false, false);
        Check("1.0.5 Liquid glass: Quality uses a blurred picture behind the glass, Performance a light drawing",
              q["ShellBg"] is ImageBrush && pf["ShellBg"] is DrawingBrush && q["ShellPanel"] is DrawingBrush && pf["ShellPanel"] is LinearGradientBrush, "");
    }

    /// <summary>Every slider changes the picture (in both rendering profiles) - none is just a number.</summary>
    private static void V105GlassSettings()
    {
        var brand = Color.FromRgb(0x24, 0x68, 0xD8);
        foreach (var quality in new[] { true, false })
        {
            var flat = new List<string>();
            foreach (var c in GlassStyle.Controls)
            {
                var lo = GlassStyle.Defaults(GlassMode.MidnightCrystal); var hi = lo.Copy();
                c.Set(lo, c.Min); c.Set(hi, c.Max);
                if (c.Key == "lightdir") { c.Set(lo, -90); c.Set(hi, 90); }
                var dl = GlassScene(GlassRenderer.Build(GlassMode.MidnightCrystal, lo, true, brand, quality, false, new Size(180, 110)));
                var dh = GlassScene(GlassRenderer.Build(GlassMode.MidnightCrystal, hi, true, brand, quality, false, new Size(180, 110)));
                var diff = PixelDiff(dl, dh);
                if (diff < 0.05) flat.Add($"{c.Key} {diff:0.000}");
            }
            Check($"1.0.5 Liquid glass ({(quality ? "Quality" : "Performance")}): every setting changes what is drawn", flat.Count == 0, string.Join(", ", flat));
        }
        var solid = GlassRenderer.Build(GlassMode.ClearLiquid, GlassStyle.Defaults(GlassMode.ClearLiquid), true, brand, false, reduceTransparency: true);
        bool nearlySolid = solid["ShellPanel"] is GradientBrush gb && gb.GradientStops.All(st => st.Color.A >= 235);
        Check("1.0.5 Liquid glass: Reduce transparency makes the panes nearly solid", nearlySolid, "");
        var lit = GlassRenderer.Build(GlassMode.MidnightCrystal, GlassStyle.Defaults(GlassMode.MidnightCrystal), true, brand, false, false);
        Check("1.0.5 Liquid glass: the shadow falls away from the light (light from the top left → shadow to the bottom right)",
              lit["GlassShadow"] is DropShadowEffect { Direction: > 300 and < 330 }, $"{(lit["GlassShadow"] as DropShadowEffect)?.Direction}");
    }

    private static void V105GlassAppearance()
    {
        AppSession.SignedIn(new Profile { Id = "v105-g", DisplayName = "Neilee (Admin)", Department = "admin", IsAdmin = true, Active = true });
        ShellTheme.Apply(false);                                                    // the app is in day mode
        ShellTheme.SetGlassConfig(new GlassConfig { Appearance = GlassAppearance.Dark }, save: false);
        ShellTheme.SetGlass(true); Pump();
        bool darkGlass = ShellTheme.IsDark && Application.Current.Resources["ShellBg"] is TileBrush;
        ShellTheme.Toggle(); Pump();                                                // the sun button
        bool toggled = !ShellTheme.IsDark && ShellTheme.GlassCfg.Appearance == GlassAppearance.Light;
        var follow = ShellTheme.GlassCfg.Copy(); follow.Appearance = GlassAppearance.Follow;
        ShellTheme.SetGlassConfig(follow, save: false);
        ShellTheme.Apply(true); bool followNight = ShellTheme.IsDark;
        ShellTheme.Apply(false); bool followDay = !ShellTheme.IsDark;
        Check("1.0.5 Liquid glass: Dark / Light / Follow app theme; the sun button still switches", darkGlass && toggled && followNight && followDay,
              $"dark {darkGlass} toggled {toggled} follow {followNight}/{followDay}");

        // controls take the glass: a frosted sheen and a restrained blue when on
        var res = Application.Current.Resources;
        bool controls = res["CtlSheen"] is LinearGradientBrush && res["CtlOnFill"] is LinearGradientBrush lg && lg.GradientStops.All(st => st.Color.B > st.Color.R);
        LiteMode.ApplyEffects();
        var soft = res["SoftShadow"];
        bool shadow = ShellTheme.GlassShadow is DropShadowEffect && (LiteMode.On || ReferenceEquals(soft, ShellTheme.GlassShadow));   // Lite mode keeps its own rule
        var shadowInfo = $"glass {ShellTheme.GlassShadow?.GetType().Name} lite {LiteMode.On} soft {soft?.GetType().Name} {(soft as DropShadowEffect)?.Direction}";
        ShellTheme.SetGlass(false); Pump();
        bool plain = res["CtlSheen"] is SolidColorBrush { Color.A: 0 } && res["CtlOnFill"] == res["Brand"] && res["ShellBg"] is SolidColorBrush && ShellTheme.GlassShadow == null;
        Check("1.0.5 Liquid glass: check boxes, switches, lists and sliders become frosted glass with a blue mark; plain again when off; the glass shadow (hidden in Lite mode)",
              controls && shadow && plain, $"controls {controls} shadow {shadow} ({shadowInfo}) plain {plain}");
    }

    private static void V105GlassWindow()
    {
        AppSession.SignedIn(new Profile { Id = "v105-w", DisplayName = "Neilee (Admin)", Department = "admin", IsAdmin = true, Active = true });
        ShellTheme.Apply(true);
        ShellTheme.SetGlassConfig(new GlassConfig(), save: false);
        if (ShellTheme.Glass) ShellTheme.SetGlass(false);
        var w = new Views.GlassSettingsWindow { AskOnClose = false, AskName = (_, _) => "Night shift" };
        try
        {
            w.Show(); Pump(); Pump();
            UiShot((FrameworkElement)w.Content, "v105_glass_window_midnight");
            var bad = ContrastIssues((FrameworkElement)w.Content);

            // a look: the whole app at once (and Liquid glass comes on)
            w.ChooseMode(GlassMode.Frosted); Pump();
            bool switched = ShellTheme.Glass && ShellTheme.GlassCfg.Mode == GlassMode.Frosted && w.Picker.CheckShown(GlassMode.Frosted);
            bool relevant = w.ShownSettings.Contains("frost") && w.ShownSettings.Contains("blur") && !w.ShownSettings.Contains("refraction");
            UiShot((FrameworkElement)w.Content, "v105_glass_window_frosted");

            // a slider: the preview redraws at once, the app only on Apply changes
            var before = w.PreviewRoot.Resources["ShellBg"];
            w.SetValue("frost", 95); w.SetValue("blur", 20);
            var until = DateTime.Now.AddSeconds(2);
            while (ReferenceEquals(w.PreviewRoot.Resources["ShellBg"], before) && DateTime.Now < until) Pump();
            bool preview = !ReferenceEquals(w.PreviewRoot.Resources["ShellBg"], before) && w.Dirty && ShellTheme.GlassCfg.For(GlassMode.Frosted).Frost != 95;
            w.ApplyChanges(); Pump();
            bool applied = ShellTheme.GlassCfg.For(GlassMode.Frosted).Frost == 95 && !w.Dirty && ShellTheme.GlassCfg.For(GlassMode.MidnightCrystal).Frost == 24;

            w.ResetMode(); bool reset = w.Working.For(GlassMode.Frosted).Frost == GlassStyle.Defaults(GlassMode.Frosted).Frost && w.Dirty;
            w.SavePreset(); bool saved = ShellTheme.GlassCfg.Custom.Any(p => p.Name == "Night shift" && p.Mode == GlassMode.Frosted);
            w.UsePreset(GlassStyle.Presets.First(p => p.Name == "Obsidian")); Pump();
            bool preset = ShellTheme.GlassCfg.Mode == GlassMode.DarkCrystal && ShellTheme.GlassCfg.For(GlassMode.DarkCrystal).Opacity == 84;
            UiShot((FrameworkElement)w.Content, "v105_glass_window_obsidian");
            w.RestoreDefaults(); bool restored = w.Working.Mode == GlassMode.MidnightCrystal && w.Working.Custom.Any(p => p.Name == "Night shift");
            w.ApplyChanges(); Pump();

            // every look in the preview (screenshots), light appearance readable too
            foreach (var m in GlassStyle.Modes) { w.ChooseMode(m.Mode); Pump(); UiShot(w.PreviewRoot, "v105_glass_preview_" + m.Mode.ToString().ToLowerInvariant()); }
            var light = ShellTheme.GlassCfg.Copy(); light.Appearance = GlassAppearance.Light; light.Mode = GlassMode.MidnightCrystal;
            ShellTheme.SetGlassConfig(light, save: false); Pump();
            var w2 = new Views.GlassSettingsWindow { AskOnClose = false };
            try { w2.Show(); Pump(); Pump(); UiShot((FrameworkElement)w2.Content, "v105_glass_window_light"); bad.AddRange(ContrastIssues((FrameworkElement)w2.Content)); }
            finally { w2.Close(); }

            Check("1.0.5 Liquid glass window: a look switches the app at once, only its own settings show, sliders redraw the preview, Apply / Reset / Restore / presets work",
                  switched && relevant && preview && applied && reset && saved && preset && restored,
                  $"switched {switched} relevant {relevant} preview {preview} applied {applied} reset {reset} saved {saved} preset {preset} restored {restored}");
            Check("1.0.5 Liquid glass window readable (dark and light)", bad.Count == 0, string.Join(" | ", bad.Take(5)));
        }
        finally { w.Close(); }
    }
}
