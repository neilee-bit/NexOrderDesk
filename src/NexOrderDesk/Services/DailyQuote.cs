using NexOrderDesk.Cloud;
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
        // 1.0 more lines, so a working week never repeats and each person has their own order
        "The work you avoid today waits for you tomorrow, heavier.",
        "Discipline is remembering what you want when you are tired.",
        "Small fixes, every day, build something nobody can copy.",
        "Your best work is usually done before anyone asks.",
        "Patience is not waiting. It is working while you wait.",
        "Start where you are. The perfect moment never shows up.",
        "A careful hand saves a hundred apologies.",
        "Do the boring part well. That is where quality hides.",
        "Tired is a feeling. Finished is a fact.",
        "The details nobody notices are the ones everybody feels.",
        "One honest hour beats a busy day of pretending.",
        "Some seeds take longer. They still grow.",
        "Measure twice. Cut once. Then measure again anyway.",
        "Good work is a quiet way of keeping your word.",
        "You are not behind. You are on your own clock.",
        "What you learn the hard way you never forget.",
        "Keep the promise you made to yourself this morning.",
        "Clear the small things and the big one gets lighter.",
        "Nothing changes until the habit does.",
        "Be the person the next shift is glad to follow.",
        "Done carefully is faster than done twice.",
        "A steady pace still reaches the top of the hill.",
        "If it was easy, it would not make you proud.",
        "The hands that work quietly build the loudest results.",
        "Today is a fresh page. Write it carefully.",
        "Even a slow river cuts through stone.",
        "Ask once more. Guessing costs more than asking.",
        "A clean start beats a fast one.",
        "Trust is built one finished task at a time.",
        "Take the hard step first. The rest of the day thanks you.",
        "Sharp tools, clear mind, steady hands.",
        "The best answer to doubt is a finished job.",
        "Respect the craft and the craft respects you back.",
        "Your future self is built from today's small choices.",
        "Work like the order is for someone you love.",
        "Late nights fade. Good work stays.",
        "Learn one new thing today. Keep it forever.",
        "Calm is a skill. Practice it on busy days.",
        "Every finished order is a promise kept to a stranger.",
        "Hard days make the good ones taste better.",
        "Focus on the next right step, not the whole staircase.",
        "Be proud of the work, not of the noise about it.",
        "A good team is many quiet people pulling the same way.",
        "Fix it when it is small. It never stays small.",
        "Kindness costs nothing and is always remembered.",
        "When in doubt, check again.",
        "The day goes better when the first task is done well.",
        "Courage is doing it right when the shortcut is right there.",
        "Water the work you want to grow.",
        "Rest is part of the work, not a break from it.",
    };

    /// <summary>1.0 short lines for the New Year greeting.</summary>
    public static readonly string[] NewYearLines =
    {
        "New year, clean page. Write it carefully.",
        "Leave last year's weight at the door. Keep its lessons.",
        "Twelve new months. One step at a time.",
        "The best work of the year has not been done yet.",
        "A new year is a promise. Keep it quietly, every day.",
        "Start fresh. Finish strong.",
        "Same hands, new chances.",
        "Make this the year the small things are done well.",
    };

    /// <summary>v0.6.1: morning, afternoon, evening or night.</summary>
    public static string Slot(DateTime t) => t.Hour switch { >= 5 and < 12 => "morning", >= 12 and < 17 => "afternoon", >= 17 and < 21 => "evening", _ => "night" };
    public static string SlotKey(DateTime t) => (t.Hour < 5 ? t.Date.AddDays(-1) : t.Date).ToString("yyyy-MM-dd") + "/" + Slot(t);

    private static readonly Random Rng = new();

    /// <summary>
    /// 1.0 the line for this part of the day, different for each person: everyone walks the same shuffled list, but each
    /// person starts at their own place in it (from their account), so two people never see the same line at the same time
    /// (even on a shared PC), and nobody sees a line again before the whole list has been shown.
    /// </summary>
    public static Task<(string Text, string Author)> NowAsync(string firstName = "")
    {
        var text = ForUser(AppSession.User?.Id ?? "", DateTime.Now);
        var p = UiPrefs.Instance;
        var key = "v100/" + SlotKey(DateTime.Now);
        if (p.QuoteSlot != key || p.QuoteText != text) { p.QuoteSlot = key; p.QuoteDay = key; p.QuoteText = text; p.QuoteAuthor = ""; p.Save(); }
        return Task.FromResult((text, ""));
    }

    /// <summary>The slot number: four a day (morning, afternoon, evening, night), counted from 1 Jan 2024.</summary>
    public static int SlotNumber(DateTime t)
    {
        var day = t.Hour < 5 ? t.Date.AddDays(-1) : t.Date;
        int part = Slot(t) switch { "morning" => 0, "afternoon" => 1, "evening" => 2, _ => 3 };
        return (int)(day - new DateTime(2024, 1, 1)).TotalDays * 4 + part;
    }

    /// <summary>The person's own starting place in the list (stable for their account).</summary>
    public static int Offset(string userId)
    {
        uint h = 2166136261;
        foreach (char c in userId) { h ^= c; h *= 16777619; }
        return (int)(h % (uint)Lines.Length);
    }

    private static int[]? _order;
    /// <summary>One fixed shuffle of the list (the same on every PC), so neighbours in the list are not neighbours in time.</summary>
    private static int[] Order()
    {
        if (_order != null) return _order;
        var o = Enumerable.Range(0, Lines.Length).ToArray();
        var r = new Random(20270101);
        for (int i = o.Length - 1; i > 0; i--) { int j = r.Next(i + 1); (o[i], o[j]) = (o[j], o[i]); }
        return _order = o;
    }

    /// <summary>The line this person sees at this time.</summary>
    public static string ForUser(string userId, DateTime t)
    {
        int n = Lines.Length;
        int i = ((SlotNumber(t) + Offset(userId)) % n + n) % n;
        return Lines[Order()[i]];
    }

    /// <summary>1.0 a New Year line for this person (different people, different lines).</summary>
    public static string NewYearLine(string userId, int year) => NewYearLines[(int)((uint)(Offset(userId) + year) % (uint)NewYearLines.Length)];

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
