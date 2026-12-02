using System.Globalization;

namespace SecretariArt.Client.Rules;

// "In short" on the Rules page, worked out from what the form holds. Plain C#, no web types: the same code runs on the
// server for the first paint (prerendering) and in the browser as the form changes, so the two can't say things
// differently (QA, B8, when the browser's version was JavaScript).
public static class RulesSummary
{
    // The week as the form lists it, Monday first.
    public static readonly string[] Week = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    // One line: plain text, a part in bold, then more plain text.
    public record Line(string Icon, string Before, string Strong, string After);

    public static IReadOnlyList<Line> Lines(RulesState rules) =>
    [
        new("bi-calendar3", "Classes ", Days(rules.Days), $", {Time(rules.DayStarts)} to {Time(rules.DayEnds)}"),
        new("bi-clock", "Each class lasts ", $"{Minutes(rules.MinSessionMinutes ?? 0)} to {Minutes(rules.MaxSessionMinutes ?? 0)}",
            $" and starts on {Slot(rules.SlotMinutes ?? 15)}"),
        new("bi-journal", "A course meets ", $"{rules.MinSessionsPerWeek} to {rules.MaxSessionsPerWeek} times", " a week"),
        new("bi-door-open", "", $"{rules.BreakBetweenSessionsMinutes ?? 0} min", " free in a room between classes"),
        rules.MaxTeachingHoursPerDay is int hours
            ? new("bi-person", "No teacher teaches more than ", $"{hours} h", " a day")
            : new("bi-person", "No daily limit on teaching hours", "", ""),
        Date(rules.TermStarts) is string starts && Date(rules.TermEnds) is string ends
            ? new("bi-arrow-right", "Term runs ", $"{starts} to {ends}", "")
            : new("bi-arrow-right", "No term dates: all year round", "", ""),
    ];

    // "Mon–Sat" for three or more days in a row, "Mon, Wed, Fri" otherwise.
    public static string Days(IReadOnlyCollection<string> chosen)
    {
        var indexes = Week.Select((day, i) => (day, i)).Where(d => chosen.Contains(d.day)).Select(d => d.i).ToList();
        if (indexes.Count == 0)
        {
            return "on no days yet";
        }
        bool consecutive = indexes.Count > 2 && indexes[^1] - indexes[0] == indexes.Count - 1;
        return consecutive ? $"{Short(indexes[0])}–{Short(indexes[^1])}" : string.Join(", ", indexes.Select(Short));

        static string Short(int index) => Week[index][..3];
    }

    // 90 → "1 h 30 min".
    public static string Minutes(int minutes) => (minutes / 60, minutes % 60) switch
    {
        (0, var m) => $"{m} min",
        (var h, 0) => $"{h} h",
        (var h, var m) => $"{h} h {m} min",
    };

    public static string Slot(int minutes) => minutes switch
    {
        15 => "the quarter hour", 30 => "the half hour", 60 => "the hour", _ => $"every {minutes} minutes",
    };

    // "10:00", however the field gives it: browsers may add seconds ("20:30:00").
    public static string Time(string text) =>
        TimeOnly.TryParse(text, CultureInfo.InvariantCulture, out TimeOnly time) ? time.ToString("HH:mm", CultureInfo.InvariantCulture) : text;

    // "2026-09-14" (as a date field writes it) → "14 Sep 2026"; null when empty or not a date.
    public static string? Date(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
            ? $"{date.Day} {Months[date.Month - 1]} {date.Year}"
            : null;

    // The teaching day on a 24-hour bar, as a style: 1440 minutes, so minutes / 14.4 is a percentage.
    public static string DayBarStyle(RulesState rules)
    {
        int from = MinuteOfDay(rules.DayStarts), to = MinuteOfDay(rules.DayEnds);
        return FormattableString.Invariant($"left: {from / 14.4:0.##}%; width: {Math.Max(0, to - from) / 14.4:0.##}%");

        static int MinuteOfDay(string time) =>
            TimeOnly.TryParse(time, CultureInfo.InvariantCulture, out TimeOnly t) ? t.Hour * 60 + t.Minute : 0;
    }
}
