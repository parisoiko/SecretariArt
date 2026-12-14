using System.Globalization;

namespace SecretariArt.Models;

// Human-readable names for enums shown on pages.
// Dates, days and money are written in the culture given: a page passes its request's (CultureInfo.CurrentCulture),
// and code that words something for someone else passes that person's (Languages.Culture). Without one they are
// British English, never the thread's culture, so a notice or a charge worded for Giorgos doesn't come out in whatever
// language the admin who caused it reads (Greek milestone, default 4).
public static class DisplayNames
{
    private static CultureInfo Or(CultureInfo? culture) => culture ?? Languages.EnglishCulture;

    // "Drama school" / "Σχολή δραματικής τέχνης" (SharedText, OrganizationType.{name}.Label); English without a culture.
    public static string Display(this OrganizationType type, CultureInfo? culture = null) =>
        Resources.ResourceText.Get<Resources.SharedText>($"OrganizationType.{(Enum.IsDefined(type) ? type : OrganizationType.Other)}.Label", Or(culture));

    // "Student" / "Σπουδαστής": a role as a label (owner Q6 A: the general form, never in a sentence about the person).
    public static string Label(this MembershipRole role, CultureInfo? culture = null) =>
        Resources.ResourceText.Get<Resources.SharedText>($"Role.{role}", Or(culture));

    // "Sprung dance floor" / "Ελαστικό δάπεδο χορού" (SharedText, Floor.{name}); English without a culture.
    public static string Display(this FloorType floor, CultureInfo? culture = null) =>
        Resources.ResourceText.Get<Resources.SharedText>($"Floor.{(Enum.IsDefined(floor) ? floor : FloorType.Standard)}", Or(culture));

    // "Sound system" / "Ηχοσύστημα" (SharedText, Feature.{name}): one feature at a time (Split a combination first).
    public static string Display(this RoomFeatures feature, CultureInfo? culture = null) =>
        AllFeatures.Contains(feature)
            ? Resources.ResourceText.Get<Resources.SharedText>($"Feature.{feature}", Or(culture))
            : feature.ToString();

    // Every single feature (no None, no combinations), in declaration order: for checkbox lists and badges.
    public static readonly RoomFeatures[] AllFeatures =
        Enum.GetValues<RoomFeatures>().Where(f => f != RoomFeatures.None).ToArray();

    public static IEnumerable<RoomFeatures> Split(this RoomFeatures features) =>
        AllFeatures.Where(f => features.HasFlag(f));

    public static readonly TeachingDays[] AllDays =
        Enum.GetValues<TeachingDays>().Where(d => d != TeachingDays.None).ToArray();

    // "Mon–Sat", "Mon, Wed, Fri" ("Δευ–Σάβ"): short enough for a summary line.
    public static string Display(this TeachingDays days, CultureInfo? culture = null)
    {
        var chosen = AllDays.Where(d => days.HasFlag(d)).Select(d => Array.IndexOf(AllDays, d)).ToList();
        if (chosen.Count == 0)
        {
            return Resources.ResourceText.Get<Resources.SharedText>("Days.None", Or(culture));
        }

        string Short(int index) => Week[index].Short(culture);
        bool consecutive = chosen.Count > 2 && chosen[^1] - chosen[0] == chosen.Count - 1;
        return consecutive ? $"{Short(chosen[0])}–{Short(chosen[^1])}" : string.Join(", ", chosen.Select(Short));
    }

    // The week as people read a timetable: Monday first.
    public static readonly DayOfWeek[] Week =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    public static TeachingDays ToTeachingDay(this DayOfWeek day) => (TeachingDays)(1 << (((int)day + 6) % 7));

    public static IEnumerable<DayOfWeek> Days(this TeachingDays days) => Week.Where(d => days.HasFlag(d.ToTeachingDay()));

    // "Tue", "Τρί".
    public static string Short(this DayOfWeek day, CultureInfo? culture = null) =>
        Or(culture).DateTimeFormat.GetAbbreviatedDayName(day);

    // "Tuesday", "Τρίτη".
    public static string Name(this DayOfWeek day, CultureInfo? culture = null) => Or(culture).DateTimeFormat.GetDayName(day);

    // Monday 0 … Sunday 6: a day's place in the timetable week (DayOfWeek counts from Sunday).
    public static int WeekIndex(this DayOfWeek day) => ((int)day + 6) % 7;

    // "Acting (group A)" / "Acting (τμήμα A)": how a group is named in messages and notifications; English without a
    // culture (code wording for someone else passes their culture, as bell notices do since Greek step 6).
    public static string Title(this CourseGroup group, CultureInfo? culture = null) =>
        Resources.ResourceText.Format<Resources.SharedText>("Group.Title", Or(culture), group.Course?.Name, group.Name);

    // "Tuesday 18:00–19:30", "Τρίτη 18:00–19:30". Times are 24-hour in both languages.
    public static string TimeRange(DayOfWeek day, TimeOnly from, TimeOnly to, CultureInfo? culture = null) =>
        $"{day.Name(culture)} {Time(from)}–{Time(to)}";

    private static string Time(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string When(this ClassSession session, CultureInfo? culture = null) =>
        TimeRange(session.Day, session.Starts, session.Ends, culture);

    // Cut to fit a column of this many characters, with "…" when it was cut. Never between the two halves of a
    // character outside the basic plane (an emoji in a typed name): half of one is not a character, and would show as "�".
    public static string Truncate(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }
        int keep = maxLength - 1;
        if (keep > 0 && char.IsHighSurrogate(text[keep - 1]))
        {
            keep--;
        }
        return text[..keep] + "…";
    }

    // Like Truncate, but the cut falls between words when there's one in the second half (QA L10: a quoted reason cut
    // mid-word on the bell): "Thank you for your interest…", not "Thank you for your inte…".
    private static readonly char[] WordBreaks = [' ', '\n', '\r', '\t', '\u00A0'];

    public static string CutAtWord(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }
        // No room for a character and the "…".
        if (maxLength < 2)
        {
            return maxLength < 1 ? "" : "…";
        }
        int keep = maxLength - 1;
        // Any space between words: a typed reason may break lines or use a no-break space.
        int space = text.LastIndexOfAny(WordBreaks, keep);
        if (space > keep / 2)
        {
            keep = space;
        }
        else if (keep > 0 && char.IsHighSurrogate(text[keep - 1]))
        {
            keep--;
        }
        return text[..keep].TrimEnd() + "…";
    }

    // Colours for organisations (and draft states) in the week views: site.css defines tone-0 to tone-5.
    public const int ToneCount = 6;

    public static string ToneClass(int tone) => $"tone-{tone % ToneCount}";

    // "teacher": for sentences ("join as a teacher") and CSS classes (role-teacher).
    public static string LowerName(this MembershipRole role) => role.ToString().ToLowerInvariant();

    // "A", "A and B", "A, B and C": a list in a sentence.
    public static string AndList(IReadOnlyList<string> items) =>
        items.Count <= 1 ? string.Concat(items) : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

    // "a teacher", "an admin", "an admin and teacher": a noun with its article, for sentences built from role names.
    public static string WithArticle(string noun) =>
        (noun.Length > 0 && "aeiou".Contains(char.ToLowerInvariant(noun[0])) ? "an " : "a ") + noun;

    // Roles in a sentence, worded for the person reading it (Greek step 4): English as lower-case nouns ("teacher and
    // student", with article "a teacher and student"), Greek as quoted labels («Εκπαιδευτικός» και «Σπουδαστής»), as
    // the owner chose for sentences about a person (Q6 A); Greek needs no article. In the enum's order.
    public static string RolesInSentence(IEnumerable<MembershipRole> roles, bool article = false, CultureInfo? culture = null)
    {
        CultureInfo c = Or(culture);
        var words = roles.Distinct().Order().Select(r => Resources.ResourceText.Get<Resources.AdminText>($"Role.InSentence.{r}", c)).ToList();
        string list = Resources.ResourceText.AndList(words, c);
        return article && Languages.Of(c) == Languages.English ? WithArticle(list) : list;
    }

    // "1 course", "3 courses".
    public static string Plural(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

    public static string Plural(int count, string noun, string plural) => $"{count} {(count == 1 ? noun : plural)}";

    // Euros: "€1,234.50" the British way, "1.234,50 €" the Greek way (a no-break space before the sign, so it never
    // ends up alone on the next line). One currency for now, like the time zone (SchoolTime).
    public static string Money(decimal amount, CultureInfo? culture = null)
    {
        CultureInfo c = Or(culture);
        string sign = amount < 0 ? "−" : "";
        string number = Math.Abs(amount).ToString("N2", c);
        return Languages.Of(c) == Languages.Greek ? $"{sign}{number} €" : $"{sign}€{number}";
    }

    // "Thu 27 Nov", "Thursday 27 November", "Thursday, 27 November", "November 2026"; in Greek "Πέμ 27 Νοε",
    // "Πέμπτη 27 Νοεμβρίου" (.NET takes the month's genitive after a day), "Νοέμβριος 2026".
    public static string ShortDate(DateOnly date, CultureInfo? culture = null) => date.ToString("ddd d MMM", Or(culture));
    public static string LongDate(DateOnly date, CultureInfo? culture = null) => date.ToString("dddd d MMMM", Or(culture));
    public static string DayAndDate(DateOnly date, CultureInfo? culture = null) => date.ToString("dddd, d MMMM", Or(culture));
    // "8 Dec", as the Members page shows when someone asked or was decided on.
    public static string DayMonth(DateTime date, CultureInfo? culture = null) => date.ToString("d MMM", Or(culture));
    // "8 Dec 2026", and with the time, "8 Dec 2026, 14:05" (Members: when someone was removed or turned down).
    public static string DayMonthYear(DateTime date, CultureInfo? culture = null) => date.ToString("d MMM yyyy", Or(culture));
    public static string DayMonthYearTime(DateTime date, CultureInfo? culture = null) =>
        $"{DayMonthYear(date, culture)}, {date.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    public static string DayMonthYear(DateOnly date, CultureInfo? culture = null) => date.ToString("d MMM yyyy", Or(culture));
    // "8 Dec, 14:05": a notification, a draft.
    public static string DayMonthTime(DateTime date, CultureInfo? culture = null) =>
        $"{DayMonth(date, culture)}, {date.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    // Times stored in UTC are shown in the school's time zone (SchoolTime), never the server's: a server in a
    // container runs on UTC, two or three hours behind Athens. Pass them through ToSchoolTime() first.
    public static string MonthName(DateOnly month, CultureInfo? culture = null) => month.ToString("MMMM yyyy", Or(culture));

    // "1 h 30 min", "45 min", "2 h"; in Greek "1 ώ. 30 λεπ." (SharedText, Duration.*). English without a culture.
    public static string Minutes(int minutes, CultureInfo? culture = null)
    {
        string Hours(int h) => Resources.ResourceText.Format<Resources.SharedText>("Duration.Hours", Or(culture), h);
        string Mins(int m) => Resources.ResourceText.Format<Resources.SharedText>("Duration.Minutes", Or(culture), m);
        return (minutes / 60, minutes % 60) switch
        {
            (0, var m) => Mins(m),
            (var h, 0) => Hours(h),
            (var h, var m) => $"{Hours(h)} {Mins(m)}",
        };
    }

    // On an English page (lang="en-GB"), CSS upper-casing would keep Greek accents ("ΘΕΣΣΑΛΟΝΊΚΗ"). Marking Greek text as
    // lang="el" lets the browser apply Greek rules ("ΘΕΣΣΑΛΟΝΙΚΗ"). Returns null (no attribute) for anything else.
    public static string? Language(this string? text) =>
        text != null && text.Any(c => c is >= 'Ͱ' and <= 'Ͽ' or >= 'ἀ' and <= '῿') ? "el" : null;
}

// Column sizes shared by the database schema and the code that fills those columns.
public static class TextLimits
{
    // Notifications, and the reasons a draft gives for classes it couldn't place.
    public const int Long = 500;
}
