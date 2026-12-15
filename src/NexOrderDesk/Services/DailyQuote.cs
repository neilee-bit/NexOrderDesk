using System.Text.Json;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.6.1 line on Home: written by the AI assistant for each part of the day (morning, afternoon, evening, night).
/// Without the assistant a built-in quote is picked at random.
/// </summary>
public static class DailyQuote
{
    private static readonly (string Text, string Author)[] Builtin =
    {
        ("Efficiency is doing things right; effectiveness is doing the right things.", "Peter Drucker"),
        ("Quality means doing it right when no one is looking.", "Henry Ford"),
        ("The secret of getting ahead is getting started.", "Mark Twain"),
        ("Well done is better than well said.", "Benjamin Franklin"),
        ("Small daily improvements are the key to staggering long-term results.", "Robin Sharma"),
        ("Do what you can, with what you have, where you are.", "Theodore Roosevelt"),
        ("It always seems impossible until it's done.", "Nelson Mandela"),
        ("Coming together is a beginning, staying together is progress, working together is success.", "Henry Ford"),
        ("Customers don't expect you to be perfect. They do expect you to fix things when they go wrong.", "Donald Porter"),
        ("The best way to predict the future is to create it.", "Peter Drucker"),
        ("Details create the big picture.", "Sanford I. Weill"),
        ("Plans are nothing; planning is everything.", "Dwight D. Eisenhower"),
        ("Talent wins games, but teamwork wins championships.", "Michael Jordan"),
        ("Make each day your masterpiece.", "John Wooden"),
        ("What gets measured gets managed.", "Peter Drucker"),
        ("Done is better than perfect.", "Sheryl Sandberg"),
        ("Your most unhappy customers are your greatest source of learning.", "Bill Gates"),
        ("Start where you are. Use what you have. Do what you can.", "Arthur Ashe"),
        ("Simplicity is the ultimate sophistication.", "Leonardo da Vinci"),
        ("The way to get started is to quit talking and begin doing.", "Walt Disney"),
        ("Success is the sum of small efforts, repeated day in and day out.", "Robert Collier"),
        ("Hard work beats talent when talent doesn't work hard.", "Tim Notke"),
        ("Focus on being productive instead of busy.", "Tim Ferriss"),
        ("A satisfied customer is the best business strategy of all.", "Michael LeBoeuf"),
        ("Great things in business are never done by one person. They're done by a team of people.", "Steve Jobs"),
        ("Quality is not an act, it is a habit.", "Aristotle"),
        ("Opportunities don't happen. You create them.", "Chris Grosser"),
        ("If you can't explain it simply, you don't understand it well enough.", "Albert Einstein"),
        ("Action is the foundational key to all success.", "Pablo Picasso"),
        ("Do one thing every day that scares you.", "Eleanor Roosevelt"),
        ("The harder I work, the luckier I get.", "Samuel Goldwyn"),
    };

    /// <summary>v0.6.1: morning, afternoon, evening or night.</summary>
    public static string Slot(DateTime t) => t.Hour switch { >= 5 and < 12 => "morning", >= 12 and < 17 => "afternoon", >= 17 and < 21 => "evening", _ => "night" };
    public static string SlotKey(DateTime t) => (t.Hour < 5 ? t.Date.AddDays(-1) : t.Date).ToString("yyyy-MM-dd") + "/" + Slot(t);

    /// <summary>v0.7 short, warm and brave - with the person's first name (shown in colour on Home).</summary>
    private static readonly string[] Brave =
    {
        "{name}, bold work starts now.",
        "Own today, {name}.",
        "{name}, make every stitch count.",
        "Big orders fear you, {name}.",
        "{name}, finish strong today.",
        "Go get it, {name}.",
        "{name}, small details, big wins.",
        "Be brave today, {name}.",
        "{name}, you make it happen.",
        "Quality is your signature, {name}.",
        "{name}, on time is your superpower.",
        "Lead the line today, {name}.",
        "{name}, today is yours to win.",
        "Keep it sharp, {name}.",
        "{name}, great work speaks loud.",
        "Fearless and focused, {name}.",
    };

    /// <summary>
    /// v0.6.1: a fresh line for this part of the day, written by the AI assistant (morning, afternoon, evening and night -
    /// a new one each time). v0.7: short (a few words), brave, with the person's first name. Without the assistant a
    /// built-in line is picked at random.
    /// </summary>
    public static async Task<(string Text, string Author)> NowAsync(string firstName)
    {
        var p = UiPrefs.Instance;
        var key = "v7/" + SlotKey(DateTime.Now);
        if (p.QuoteSlot == key && p.QuoteText.Length > 0) return (p.QuoteText, p.QuoteAuthor);
        var q = Short(firstName);
        if (Cloud.AppSession.IsOnline)
        {
            try
            {
                var r = await Cloud.PromoApi.Instance.QuoteAgentAsync(new { action = "quote", slot = Slot(DateTime.Now), name = firstName, day = DateTime.Now.DayOfWeek.ToString() });
                var text = r.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()!.Trim().Trim('"') : "";
                // only short lines (a long one falls back to a built-in line), always with the person's name
                if (text.Length is > 6 and <= 64 && text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 10)
                {
                    var name = firstName.Trim();
                    if (name.Length > 0 && !text.Contains(name, StringComparison.OrdinalIgnoreCase))
                        text = name + ", " + (text.Length > 1 && !char.IsUpper(text, 1) ? char.ToLowerInvariant(text[0]) + text[1..] : text);
                    q = (text, "");
                }
            }
            catch { /* the assistant is not set up or busy: a built-in line */ }
        }
        p.QuoteSlot = key; p.QuoteDay = key; p.QuoteText = q.Text; p.QuoteAuthor = q.Author; p.Save();
        return q;
    }

    /// <summary>A built-in short line with the first name.</summary>
    public static (string Text, string Author) Short(string firstName)
    {
        var line = Brave[Rng.Next(Brave.Length)];
        var name = firstName.Trim();
        return (name.Length > 0 ? line.Replace("{name}", name) : line.Replace("{name}, ", "").Replace(", {name}", "").Replace("{name}", "you"), "");
    }

    /// <summary>v0.7 the line split around the first name, so Home can show the name in colour.</summary>
    public static (string Before, string Name, string After) SplitName(string text, string firstName)
    {
        var name = firstName.Trim();
        int i = name.Length == 0 ? -1 : text.IndexOf(name, StringComparison.OrdinalIgnoreCase);
        return i < 0 ? (text, "", "") : (text[..i], text.Substring(i, name.Length), text[(i + name.Length)..]);
    }

    private static readonly Random Rng = new();
    public static (string Text, string Author) Random() => Builtin[Rng.Next(Builtin.Length)];

    public static (string Text, string Author) Fallback() => ("Make today count.", "");
}
