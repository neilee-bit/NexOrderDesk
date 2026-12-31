using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
namespace NexOrderDesk.Core;

/// <summary>
/// 1.0.4 the Special note with formatting: bold, a highlighter and three colours (red - the usual note colour -, blue and
/// black). Kept as a small list of pieces next to the plain text ("specialNoteFmt" in the sheet), never as XAML, so a note
/// can only ever hold text and these few styles. Older notes (plain text) show in the usual red.
/// 1.0.5 also italic, underline, strikethrough, more text colours (green, orange) and highlighter colours (yellow, green,
/// blue, pink, orange), set from the bar that pops up over selected text (Views/NoteFormatBar).
/// </summary>
public static class RichNote
{
    public static readonly Color Red = Color.FromRgb(0x8B, 0x00, 0x00), Blue = Color.FromRgb(0x1D, 0x4E, 0xD8), Black = Color.FromRgb(0x1E, 0x1E, 0x1E);
    public static readonly Color Green = Color.FromRgb(0x15, 0x80, 0x3D), Orange = Color.FromRgb(0xC2, 0x41, 0x0C);
    public static readonly Color Marker = Color.FromRgb(0xFF, 0xE8, 0x6B);
    public static readonly Color MarkGreen = Color.FromRgb(0xA7, 0xF3, 0xB0), MarkBlue = Color.FromRgb(0xA5, 0xDB, 0xFF),
                                 MarkPink = Color.FromRgb(0xFF, 0xC2, 0xE2), MarkOrange = Color.FromRgb(0xFF, 0xCF, 0x96);

    /// <summary>The text colours the bar offers (code, name, colour).</summary>
    public static readonly (string Code, string Name, Color Colour)[] TextColours =
        { ("r", "Red", Red), ("u", "Blue", Blue), ("k", "Black", Black), ("g", "Green", Green), ("o", "Orange", Orange) };
    /// <summary>The highlighter colours the bar offers ("" = yellow, the 1.0.4 marker).</summary>
    public static readonly (string Code, string Name, Color Colour)[] MarkColours =
        { ("", "Yellow", Marker), ("g", "Green", MarkGreen), ("b", "Blue", MarkBlue), ("p", "Pink", MarkPink), ("o", "Orange", MarkOrange) };

    public sealed class Piece
    {
        [JsonPropertyName("t")] public string Text { get; set; } = "";
        [JsonPropertyName("b")] public bool Bold { get; set; }
        [JsonPropertyName("c")] public string Colour { get; set; } = "r";      // r / u (blue) / k (black) / g (green) / o (orange)
        [JsonPropertyName("h")] public bool Marked { get; set; }
        [JsonPropertyName("hc")] public string MarkColour { get; set; } = "";   // "" yellow / g / b / p / o
        [JsonPropertyName("i")] public bool Italic { get; set; }
        [JsonPropertyName("ul")] public bool Underline { get; set; }
        [JsonPropertyName("st")] public bool Strike { get; set; }

        internal bool SameStyle(Piece o) => Bold == o.Bold && Colour == o.Colour && Marked == o.Marked && MarkColour == o.MarkColour
                                            && Italic == o.Italic && Underline == o.Underline && Strike == o.Strike;
    }

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    public static Color ColourOf(string c) => TextColours.FirstOrDefault(t => t.Code == c) is { Name: not null } t ? t.Colour : Red;
    public static Color MarkOf(string c) => MarkColours.FirstOrDefault(t => t.Code == (c ?? "")) is { Name: not null } t ? t.Colour : Marker;

    private static int D(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);

    /// <summary>The nearest offered text colour (anything else - e.g. typed with the default - counts as red).</summary>
    internal static string CodeOf(Brush? b)
    {
        if (b is not SolidColorBrush s) return "r";
        var best = TextColours.OrderBy(t => D(s.Color, t.Colour)).First();
        return D(s.Color, Red) <= D(s.Color, best.Colour) ? "r" : best.Code;
    }

    internal static string MarkCodeOf(Brush? b) =>
        b is SolidColorBrush s ? MarkColours.OrderBy(t => D(s.Color, t.Colour)).First().Code : "";

    /// <summary>The pieces of a note (null or broken: none).</summary>
    public static List<Piece> Parse(string? fmt)
    {
        if (string.IsNullOrWhiteSpace(fmt)) return new();
        try { return (JsonSerializer.Deserialize<List<Piece>>(fmt) ?? new()).Where(p => p.Text.Length > 0).Take(2000).ToList(); }
        catch (JsonException) { return new(); }
    }

    public static string PlainOf(IEnumerable<Piece> pieces) => string.Concat(pieces.Select(p => p.Text));

    /// <summary>True when the note has any formatting worth keeping (not all plain red).</summary>
    public static bool HasStyle(IEnumerable<Piece> pieces) => pieces.Any(p => p.Bold || p.Marked || p.Colour != "r" || p.Italic || p.Underline || p.Strike);

    /// <summary>The document's text with its styles (paragraphs joined with a new line).</summary>
    public static List<Piece> Read(FlowDocument doc)
    {
        var list = new List<Piece>();
        bool firstBlock = true;
        foreach (var para in doc.Blocks.OfType<Paragraph>())
        {
            if (!firstBlock) list.Add(new Piece { Text = "\n" });
            firstBlock = false;
            foreach (var run in Runs(para.Inlines))
            {
                var text = run is Run r ? r.Text : "\n";
                if (text.Length == 0) continue;
                var mark = MarkOfRun(run);
                var deco = DecorationsOf(run);
                list.Add(new Piece
                {
                    Text = text,
                    Bold = run.FontWeight.ToOpenTypeWeight() >= FontWeights.Bold.ToOpenTypeWeight(),
                    Colour = CodeOf(run.Foreground),
                    Marked = mark != null,
                    MarkColour = mark == null ? "" : MarkCodeOf(mark),
                    Italic = run.FontStyle == FontStyles.Italic || run.FontStyle == FontStyles.Oblique,
                    Underline = deco.Any(d => d.Location == TextDecorationLocation.Underline),
                    Strike = deco.Any(d => d.Location == TextDecorationLocation.Strikethrough)
                });
            }
        }
        // join neighbours with the same style; drop the empty end
        var joined = new List<Piece>();
        foreach (var p in list)
        {
            if (joined.Count > 0 && joined[^1] is { } last && last.SameStyle(p) && p.Text != "\n" && last.Text != "\n")
                last.Text += p.Text;
            else joined.Add(p);
        }
        while (joined.Count > 0 && string.IsNullOrWhiteSpace(joined[^1].Text)) joined.RemoveAt(joined.Count - 1);
        return joined;
    }

    private static IEnumerable<Inline> Runs(InlineCollection inlines)
    {
        foreach (var i in inlines)
        {
            if (i is Span s) foreach (var r in Runs(s.Inlines)) yield return r;
            else if (i is Run or LineBreak) yield return i;
        }
    }

    private static Brush? MarkOfRun(TextElement e)
    {
        for (DependencyObject? d = e; d is TextElement t and not Paragraph; d = t.Parent)
            if (t.Background is SolidColorBrush { Color.A: > 0 } b) return b;
        return null;
    }

    /// <summary>Underline / strikethrough on the run or a span around it (they are not inherited like colours).</summary>
    internal static List<TextDecoration> DecorationsOf(TextElement e)
    {
        var all = new List<TextDecoration>();
        for (DependencyObject? d = e; d is Inline i; d = i.Parent)
            if (i.TextDecorations != null) all.AddRange(i.TextDecorations);
        return all;
    }

    /// <summary>The decorations for a piece (null when none).</summary>
    internal static TextDecorationCollection? Decorations(bool underline, bool strike)
    {
        if (!underline && !strike) return null;
        var c = new TextDecorationCollection();
        if (underline) c.Add(TextDecorations.Underline[0]);
        if (strike) c.Add(TextDecorations.Strikethrough[0]);
        return c;
    }

    public static string Write(List<Piece> pieces) => JsonSerializer.Serialize(pieces, Json);

    /// <summary>Fills the document: the styled pieces when they still match the plain text, else the plain text in red.</summary>
    public static void Fill(FlowDocument doc, string? fmt, string plain)
    {
        var pieces = Parse(fmt);
        if (pieces.Count == 0 || PlainOf(pieces).Trim() != (plain ?? "").Trim()) pieces = new() { new Piece { Text = (plain ?? "").Replace("\r\n", "\n") } };
        doc.Blocks.Clear();
        var para = new Paragraph { Margin = new Thickness(0) };
        foreach (var p in pieces)
        {
            var parts = p.Text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) { doc.Blocks.Add(para); para = new Paragraph { Margin = new Thickness(0) }; }
                if (parts[i].Length == 0) continue;
                var run = new Run(parts[i]) { Foreground = new SolidColorBrush(ColourOf(p.Colour)), FontWeight = p.Bold ? FontWeights.Bold : FontWeights.SemiBold };
                if (p.Marked) run.Background = new SolidColorBrush(MarkOf(p.MarkColour));
                if (p.Italic) run.FontStyle = FontStyles.Italic;
                if (Decorations(p.Underline, p.Strike) is { } deco) run.TextDecorations = deco;
                para.Inlines.Add(run);
            }
        }
        doc.Blocks.Add(para);
    }
}
