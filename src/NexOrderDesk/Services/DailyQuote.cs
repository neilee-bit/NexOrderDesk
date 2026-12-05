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

    /// <summary>
    /// v0.6.1: a fresh line for this part of the day, written by the AI assistant (morning, afternoon, evening and night -
    /// a new one each time). Without the assistant a built-in quote is picked at random.
    /// </summary>
    public static async Task<(string Text, string Author)> NowAsync(string firstName)
    {
        var p = UiPrefs.Instance;
        var key = SlotKey(DateTime.Now);
        if (p.QuoteSlot == key && p.QuoteText.Length > 0) return (p.QuoteText, p.QuoteAuthor);
        var q = Random();
        if (Cloud.AppSession.IsOnline)
        {
            try
            {
                var r = await Cloud.PromoApi.Instance.QuoteAgentAsync(new { action = "quote", slot = Slot(DateTime.Now), name = firstName, day = DateTime.Now.DayOfWeek.ToString() });
                var text = r.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()!.Trim().Trim('"') : "";
                if (text.Length is > 8 and <= 160) q = (text, r.TryGetProperty("author", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString()!.Trim() : "");
            }
            catch { /* the assistant is not set up or busy: a built-in quote */ }
        }
        p.QuoteSlot = key; p.QuoteDay = key; p.QuoteText = q.Text; p.QuoteAuthor = q.Author; p.Save();
        return q;
    }

    private static readonly Random Rng = new();
    public static (string Text, string Author) Random() => Builtin[Rng.Next(Builtin.Length)];

    public static (string Text, string Author) Fallback() => Builtin[DateTime.Today.DayOfYear % Builtin.Length];
}
