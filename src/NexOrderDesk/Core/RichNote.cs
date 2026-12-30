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
/// </summary>
public static class RichNote
{
    public static readonly Color Red = Color.FromRgb(0x8B, 0x00, 0x00), Blue = Color.FromRgb(0x1D, 0x4E, 0xD8), Black = Color.FromRgb(0x1E, 0x1E, 0x1E);
    public static readonly Color Marker = Color.FromRgb(0xFF, 0xE8, 0x6B);

    public sealed class Piece
    {
        [JsonPropertyName("t")] public string Text { get; set; } = "";
        [JsonPropertyName("b")] public bool Bold { get; set; }
        [JsonPropertyName("c")] public string Colour { get; set; } = "r";      // r / u (blue) / k (black)
        [JsonPropertyName("h")] public bool Marked { get; set; }
    }

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    public static Color ColourOf(string c) => c switch { "u" => Blue, "k" => Black, _ => Red };

    private static string CodeOf(Brush? b)
    {
        if (b is not SolidColorBrush s) return "r";
        var c = s.Color;
        static int D(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
        int dr = D(c, Red), du = D(c, Blue), dk = D(c, Black);
        return du < dr && du <= dk ? "u" : dk < dr && dk < du ? "k" : "r";
    }

    /// <summary>The pieces of a note (null or broken: none).</summary>
    public static List<Piece> Parse(string? fmt)
    {
        if (string.IsNullOrWhiteSpace(fmt)) return new();
        try { return (JsonSerializer.Deserialize<List<Piece>>(fmt) ?? new()).Where(p => p.Text.Length > 0).Take(2000).ToList(); }
        catch (JsonException) { return new(); }
    }

    public static string PlainOf(IEnumerable<Piece> pieces) => string.Concat(pieces.Select(p => p.Text));

    /// <summary>True when the note has any formatting worth keeping (not all plain red).</summary>
    public static bool HasStyle(IEnumerable<Piece> pieces) => pieces.Any(p => p.Bold || p.Marked || p.Colour != "r");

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
                list.Add(new Piece
                {
                    Text = text,
                    Bold = run.FontWeight.ToOpenTypeWeight() >= FontWeights.Bold.ToOpenTypeWeight(),
                    Colour = CodeOf(run.Foreground),
                    Marked = MarkedOf(run)
                });
            }
        }
        // join neighbours with the same style; drop the empty end
        var joined = new List<Piece>();
        foreach (var p in list)
        {
            if (joined.Count > 0 && joined[^1] is { } last && last.Bold == p.Bold && last.Colour == p.Colour && last.Marked == p.Marked && p.Text != "\n" && last.Text != "\n")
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

    private static bool MarkedOf(TextElement e)
    {
        for (DependencyObject? d = e; d is TextElement t and not Paragraph; d = t.Parent)
            if (t.Background is SolidColorBrush { Color.A: > 0 }) return true;
        return false;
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
                if (p.Marked) run.Background = new SolidColorBrush(Marker);
                para.Inlines.Add(run);
            }
        }
        doc.Blocks.Add(para);
    }
}
