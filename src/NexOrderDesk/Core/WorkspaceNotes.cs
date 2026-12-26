using System.Text.RegularExpressions;
namespace NexOrderDesk.Core;

/// <summary>
/// 1.0.2 reads the text boxes people typed on a DTF / Flags workspace and finds the Qty, the Material and the Special note,
/// so older sheets fill the new side column. Nothing is guessed when the text has no number or material in it.
/// "8k", "5k" (Sinhala count suffix) means 8 / 5 pieces.
/// </summary>
public static class WorkspaceNotes
{
    public sealed record Result(string Qty, string Material, string Note, IReadOnlyList<int> Used);

    private static readonly Regex Total = new(@"\btotal\s*(?:qty|quantity)?\s*[-=:]*\s*(\d+)\s*k?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex QtyWord = new(@"\b(?:qty|quantity|quntity|qnty)\s*[-=:]*\s*(\d+)\s*k?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ItemLine = new(@"^([a-z][a-z .]{0,30}?)\s*[-=:]?\s*(\d+)\s*k?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex WordMaterial = new(@"\b([a-z]{3,})\s+material\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly HashSet<string> NotMaterials = new(StringComparer.OrdinalIgnoreCase) { "apen", "ape", "eke", "own", "our", "same", "that", "this", "the", "any", "oni", "wena" };
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["trycote"] = "Tricot", ["tricote"] = "Tricot", ["trycot"] = "Tricot", ["tricot"] = "Tricot",
        ["wet look"] = "Wetlook", ["wetlook"] = "Wetlook", ["closehole"] = "Close Hole", ["close hole"] = "Close Hole",
    };

    /// <param name="texts">The workspace text boxes, top to bottom.</param>
    /// <param name="materials">The company's material list.</param>
    /// <param name="flags">Flags sheets have their own qty and material: every text box becomes the note.</param>
    public static Result Detect(IReadOnlyList<string> texts, IEnumerable<string> materials, bool flags)
    {
        var mats = materials.Where(m => !string.IsNullOrWhiteSpace(m) && m.Trim().Length >= 4).Select(m => m.Trim()).ToList();
        string qty = "", material = "";
        var used = new List<int>();
        var noteLines = new List<string>();
        var lines = texts.Select(t => (t ?? "").Replace("\r", "").Split('\n').Select(Clean).Where(l => l.Length > 0).ToList()).ToList();

        // the quantity: a "total" first, then "qty", then a single "cap 30" style line
        int qtyItem = -1, qtyLine = -1; bool fromItemLine = false;
        if (!flags)
        {
            for (int i = 0; i < lines.Count && qtyItem < 0; i++)
                for (int j = 0; j < lines[i].Count; j++) { var m = Total.Match(lines[i][j]); if (m.Success) { qty = m.Groups[1].Value; qtyItem = i; qtyLine = j; break; } }
            for (int i = 0; i < lines.Count && qtyItem < 0; i++)
                for (int j = 0; j < lines[i].Count; j++) { var m = QtyWord.Match(lines[i][j]); if (m.Success) { qty = m.Groups[1].Value; qtyItem = i; qtyLine = j; break; } }
            if (qtyItem < 0)
            {
                var hits = new List<(int i, int j, Match m)>();
                for (int i = 0; i < lines.Count; i++)
                    for (int j = 0; j < lines[i].Count; j++) { var m = ItemLine.Match(lines[i][j]); if (m.Success) hits.Add((i, j, m)); }
                if (hits.Count > 0)
                {
                    qty = hits[0].m.Groups[2].Value; qtyItem = hits[0].i; qtyLine = hits[0].j;
                    fromItemLine = hits.Count == 1;   // two or more "front logos 10 / back text 10" lines: keep them all as written
                }
            }
        }

        for (int i = 0; i < lines.Count; i++)
        {
            bool useThis = flags || i == qtyItem;
            var kept = new List<string>();
            for (int j = 0; j < lines[i].Count; j++)
            {
                var line = lines[i][j];
                if (i == qtyItem && j == qtyLine)
                {
                    if (fromItemLine) line = ItemLine.Match(line).Groups[1].Value.Trim();
                    else if (Total.IsMatch(line)) line = Total.Replace(line, "", 1);
                    else if (QtyWord.IsMatch(line)) line = QtyWord.Replace(line, "", 1);
                    line = Clean(line.Trim(' ', '-', '=', ':'));
                }
                if (!flags)
                {
                    var (found, rest) = FindMaterial(line, mats);
                    if (found.Length > 0)
                    {
                        if (material.Length == 0) material = found;
                        line = rest; useThis = true;
                    }
                }
                if (line.Length > 0) kept.Add(line);
            }
            if (!useThis) continue;
            used.Add(i);
            noteLines.AddRange(kept);
        }
        return new Result(qty, material, string.Join("\n", noteLines), used);
    }

    private static (string material, string rest) FindMaterial(string line, List<string> mats)
    {
        foreach (var kv in Aliases)
        {
            var m = Regex.Match(line, $@"\b{Regex.Escape(kv.Key)}\b(\s+material\b)?", RegexOptions.IgnoreCase);
            if (m.Success) return (Pick(kv.Value, mats), Rest(line, m));
        }
        foreach (var mat in mats.OrderByDescending(x => x.Length))
        {
            var m = Regex.Match(line, $@"\b{Regex.Escape(mat)}\b(\s+material\b)?", RegexOptions.IgnoreCase);
            if (m.Success) return (mat, Rest(line, m));
        }
        var w = WordMaterial.Match(line);
        if (w.Success && !NotMaterials.Contains(w.Groups[1].Value))
        {
            var name = w.Groups[1].Value;
            return (char.ToUpperInvariant(name[0]) + name[1..].ToLowerInvariant(), Rest(line, w));
        }
        return ("", line);
    }

    /// <summary>The company's own spelling when the list has it.</summary>
    private static string Pick(string name, List<string> mats) => mats.FirstOrDefault(m => m.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name;

    private static string Rest(string line, Match m)
    {
        var rest = (line[..m.Index] + " " + line[(m.Index + m.Length)..]).Trim();
        rest = Regex.Replace(rest, @"^(eke|ekata|eken)\b", "", RegexOptions.IgnoreCase).Trim(' ', '-', '=', ':', ',');
        rest = Clean(rest);
        return rest.Length > 0 ? char.ToUpperInvariant(rest[0]) + rest[1..] : "";
    }

    private static string Clean(string s) => Regex.Replace(s ?? "", @"\s+", " ").Trim();
}
