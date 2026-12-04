using System.Net.Http;
using System.Text.Json;
namespace NexOrderDesk.Services;

/// <summary>
/// v0.6 quote of the day on Home: fetched once a day from the web (ZenQuotes "today"), kept short, and the same for
/// everyone that day. Without internet a quote from the built-in list is used (it changes every day too).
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

    /// <summary>Today's quote (cached for the day).</summary>
    public static async Task<(string Text, string Author)> TodayAsync()
    {
        var p = UiPrefs.Instance;
        var day = DateTime.Today.ToString("yyyy-MM-dd");
        if (p.QuoteDay == day && p.QuoteText.Length > 0) return (p.QuoteText, p.QuoteAuthor);
        var q = Fallback();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            using var doc = JsonDocument.Parse(await http.GetStringAsync("https://zenquotes.io/api/today"));
            var first = doc.RootElement.EnumerateArray().FirstOrDefault();
            var text = first.TryGetProperty("q", out var t) ? t.GetString()?.Trim() ?? "" : "";
            var author = first.TryGetProperty("a", out var a) ? a.GetString()?.Trim() ?? "" : "";
            // keep it short for the welcome line
            if (text.Length is > 8 and <= 140 && !text.Contains("Too many requests", StringComparison.OrdinalIgnoreCase)) q = (text, author);
        }
        catch { /* offline or the site is busy: the built-in quote of the day */ }
        p.QuoteDay = day; p.QuoteText = q.Text; p.QuoteAuthor = q.Author; p.Save();
        return q;
    }

    public static (string Text, string Author) Fallback() => Builtin[DateTime.Today.DayOfYear % Builtin.Length];
}
