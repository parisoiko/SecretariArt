using System.Globalization;
using SecretariArt.Client.Resources;
using SecretariArt.Client.Text;

namespace SecretariArt.Client.Rules;

// "In short" on the Rules page, worked out from what the form holds. Plain C#, no web types: the same code runs on the
// server for the first paint (prerendering) and in the browser as the form changes, so the two can't say things
// differently (QA, B8, when the browser's version was JavaScript).
// Worded in the page's language (Greek step 4): Resources/RulesText, read in the culture given, else the current one
// (the request's on the server, the one site.js started .NET with in the browser).
public static class RulesSummary
{
    // The week as the form lists it, Monday first: the values the form posts (Input.Days), never shown as they are.
    public static readonly string[] Week = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    // British English as the server always wrote it on this page ("Sep", where .NET's en-GB now says "Sept").
    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    // One line: plain text, a part in bold, then more plain text.
    public record Line(string Icon, string Before, string Strong, string After);

    public static IReadOnlyList<Line> Lines(RulesState rules, CultureInfo? culture = null)
    {
        CultureInfo c = culture ?? CultureInfo.CurrentUICulture;
        return
        [
            new("bi-calendar3", Words.Format<RulesText>("Summary.Classes", c) + " ", Days(rules.Days, c), Words.Format<RulesText>("Summary.Classes.Hours", c, Time(rules.DayStarts), Time(rules.DayEnds))),
            new("bi-clock", Words.Format<RulesText>("Summary.Length", c) + " ", Words.Format<RulesText>("Summary.Range", c, Minutes(rules.MinSessionMinutes ?? 0, c), Minutes(rules.MaxSessionMinutes ?? 0, c)),
                " " + Words.Format<RulesText>("Summary.Length.Starts", c, Slot(rules.SlotMinutes ?? 15, c))),
            new("bi-journal", Words.Format<RulesText>("Summary.Meets", c) + " ", Words.Format<RulesText>("Summary.Meets.Times", c, rules.MinSessionsPerWeek, rules.MaxSessionsPerWeek), " " + Words.Format<RulesText>("Summary.Meets.Week", c)),
            new("bi-door-open", "", Minutes(rules.BreakBetweenSessionsMinutes ?? 0, c, hours: false), " " + Words.Format<RulesText>("Summary.Break", c)),
            rules.MaxTeachingHoursPerDay is int hours
                ? new("bi-person", Words.Format<RulesText>("Summary.Teaching", c) + " ", Words.Format<RulesText>("Duration.Hours", c, hours), " " + Words.Format<RulesText>("Summary.Teaching.Day", c))
                : new("bi-person", Words.Format<RulesText>("Summary.Teaching.NoLimit", c), "", ""),
            Date(rules.TermStarts, c) is string starts && Date(rules.TermEnds, c) is string ends
                ? new("bi-arrow-right", Words.Format<RulesText>("Summary.Term", c) + " ", Words.Format<RulesText>("Summary.Range", c, starts, ends), "")
                : new("bi-arrow-right", Words.Format<RulesText>("Summary.Term.None", c), "", ""),
        ];
    }

    // "Mon–Sat" for three or more days in a row, "Mon, Wed, Fri" otherwise ("Δευ–Σάβ").
    public static string Days(IReadOnlyCollection<string> chosen, CultureInfo? culture = null)
    {
        CultureInfo c = culture ?? CultureInfo.CurrentUICulture;
        var indexes = Week.Select((day, i) => (day, i)).Where(d => chosen.Contains(d.day)).Select(d => d.i).ToList();
        if (indexes.Count == 0)
        {
            return Words.Get<RulesText>("Summary.NoDays", c);
        }
        bool consecutive = indexes.Count > 2 && indexes[^1] - indexes[0] == indexes.Count - 1;
        return consecutive ? $"{Short(indexes[0])}–{Short(indexes[^1])}" : string.Join(", ", indexes.Select(Short));

        string Short(int index) => ShortDay(Week[index], c);
    }

    // "Mon", "Δευ": a day as the form posts it ("Monday"), named the culture's short way.
    public static string ShortDay(string day, CultureInfo? culture = null) =>
        Enum.TryParse(day, out DayOfWeek parsed)
            ? (culture ?? CultureInfo.CurrentUICulture).DateTimeFormat.GetAbbreviatedDayName(parsed)
            : day;

    // 90 → "1 h 30 min" ("1 ώ. 30 λεπ."). hours: false keeps it in minutes ("90 min", the break between classes).
    public static string Minutes(int minutes, CultureInfo? culture = null, bool hours = true)
    {
        CultureInfo c = culture ?? CultureInfo.CurrentUICulture;
        string H(int h) => Words.Format<RulesText>("Duration.Hours", c, h);
        string M(int m) => Words.Format<RulesText>("Duration.Minutes", c, m);
        if (!hours)
        {
            return M(minutes);
        }
        return (minutes / 60, minutes % 60) switch
        {
            (0, var m) => M(m),
            (var h, 0) => H(h),
            (var h, var m) => $"{H(h)} {M(m)}",
        };
    }

    // "the quarter hour", "every 5 minutes" ("στο τέταρτο της ώρας", "κάθε 5 λεπτά").
    public static string Slot(int minutes, CultureInfo? culture = null) => minutes switch
    {
        15 or 30 or 60 => Words.Get<RulesText>($"Slot.{minutes}", culture ?? CultureInfo.CurrentUICulture),
        _ => Words.Format<RulesText>("Slot.Every", culture ?? CultureInfo.CurrentUICulture, minutes),
    };

    // "10:00", however the field gives it: browsers may add seconds ("20:30:00").
    public static string Time(string text) =>
        TimeOnly.TryParse(text, CultureInfo.InvariantCulture, out TimeOnly time) ? time.ToString("HH:mm", CultureInfo.InvariantCulture) : text;

    // "2026-09-14" (as a date field writes it) → "14 Sep 2026" ("14 Σεπ 2026"); null when empty or not a date.
    public static string? Date(string text, CultureInfo? culture = null)
    {
        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
        {
            return null;
        }
        CultureInfo c = culture ?? CultureInfo.CurrentUICulture;
        return c.TwoLetterISOLanguageName == "en"
            ? $"{date.Day} {Months[date.Month - 1]} {date.Year}"
            : date.ToString("d MMM yyyy", c);
    }

    // The teaching day on a 24-hour bar, as a style: 1440 minutes, so minutes / 14.4 is a percentage.
    public static string DayBarStyle(RulesState rules)
    {
        int from = MinuteOfDay(rules.DayStarts), to = MinuteOfDay(rules.DayEnds);
        return FormattableString.Invariant($"left: {from / 14.4:0.##}%; width: {Math.Max(0, to - from) / 14.4:0.##}%");

        static int MinuteOfDay(string time) =>
            TimeOnly.TryParse(time, CultureInfo.InvariantCulture, out TimeOnly t) ? t.Hour * 60 + t.Minute : 0;
    }
}
