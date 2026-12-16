namespace NexOrderDesk.Services;

/// <summary>
/// v0.7.1 the line under the welcome on Home: a short, honest thought about discipline, solitude, reality, struggle,
/// ambition, human nature and growth (in the spirit of the quieter, more thoughtful anime stories) - written for
/// PromoSys, no slogans, no fake positivity, no AI wording. A new one for each part of the day; every line is shown once
/// before any comes back. The person's name is not in it (it has its own colour in the welcome above).
/// </summary>
public static class DailyQuote
{
    public static readonly string[] Lines =
    {
        "Nobody sees the nights you kept going. The work remembers.",
        "Being alone with your goal is not the same as being lost.",
        "Talent opens the door. Habit decides how far you walk.",
        "The world will not wait for you to feel ready.",
        "Pain teaches what comfort never will.",
        "Quiet work today. Loud results later.",
        "Some days you win. The rest, you learn to stand.",
        "The weight you carry alone builds a strength no one sees.",
        "Effort is the only honest proof of what you want.",
        "People forget what you said. They remember what you finished.",
        "A promise kept in silence is still a promise kept.",
        "Strong is not loud. Strong is showing up again.",
        "Regret weighs more than the work you avoided.",
        "The road is lonely because few are willing to walk it.",
        "Reality does not care about excuses. Neither does time.",
        "Every master was once ignored.",
        "Fear is the price of doing something that matters.",
        "You become what you repeat when no one is watching.",
        "Hope is not a plan. Work is.",
        "Even the moon has a dark side. It still gives light.",
        "Count the lessons, not the falls.",
        "A small step taken is bigger than a great step planned.",
        "Nobody is coming to save you. That is the good news.",
        "Ambition without patience burns out. Patience without ambition fades.",
        "The quiet ones are often the ones still working.",
        "Pride breaks easily. Skill does not.",
        "What you tolerate today becomes your limit tomorrow.",
        "Loneliness is the room where you finally meet yourself.",
        "Talk less. Finish more.",
        "Every failure leaves a map, if you dare to read it.",
        "Grow quietly. Let the results introduce you.",
        "Rest if you must. Do not quit.",
        "The hardest battles are fought where no one can see.",
        "Comfort is a cage that looks like a home.",
        "Truth hurts once. Lies hurt every day after.",
        "The person you will be is watching what you do today.",
        "Being underestimated is a quiet advantage.",
        "Scars only mean you lived through it.",
        "Walk alone if you must. Just keep walking.",
        "Life gives less of what you deserve, more of what you endure.",
        "A calm mind finishes what a busy mind only starts.",
        "Mistakes are proof you tried something real.",
        "No one owes you a chance. Use the one you have.",
        "What breaks you once can build you twice.",
        "Your worth is not decided by people who do not know your story.",
        "Silence after effort is not failure. It is growth not yet visible.",
        "You cannot skip the chapter where you struggle.",
        "Strength is staying gentle in a world that is not.",
        "The mountain does not care how tired you are. Climb anyway.",
        "Most people stop one step before it gets easier.",
    };

    /// <summary>v0.6.1: morning, afternoon, evening or night.</summary>
    public static string Slot(DateTime t) => t.Hour switch { >= 5 and < 12 => "morning", >= 12 and < 17 => "afternoon", >= 17 and < 21 => "evening", _ => "night" };
    public static string SlotKey(DateTime t) => (t.Hour < 5 ? t.Date.AddDays(-1) : t.Date).ToString("yyyy-MM-dd") + "/" + Slot(t);

    private static readonly Random Rng = new();

    /// <summary>The line for this part of the day (kept for the whole slot; the next slot brings a line not shown yet).</summary>
    public static Task<(string Text, string Author)> NowAsync(string firstName = "")
    {
        var p = UiPrefs.Instance;
        var key = "v71/" + SlotKey(DateTime.Now);
        if (p.QuoteSlot == key && p.QuoteText.Length > 0 && Lines.Contains(p.QuoteText)) return Task.FromResult((p.QuoteText, ""));
        var text = Next(p.QuotesSeen);
        p.QuoteSlot = key; p.QuoteDay = key; p.QuoteText = text; p.QuoteAuthor = ""; p.Save();
        return Task.FromResult((text, ""));
    }

    /// <summary>A line not shown yet (all shown: start a new round, never the last one twice in a row).</summary>
    public static string Next(List<int> seen)
    {
        var left = Enumerable.Range(0, Lines.Length).Where(i => !seen.Contains(i)).ToList();
        if (left.Count == 0)
        {
            int last = seen.Count > 0 ? seen[^1] : -1;
            seen.Clear();
            left = Enumerable.Range(0, Lines.Length).Where(i => i != last).ToList();
        }
        int pick = left[Rng.Next(left.Count)];
        seen.Add(pick);
        return Lines[pick];
    }

    public static (string Text, string Author) Fallback() => (Lines[DateTime.Today.DayOfYear % Lines.Length], "");
}
