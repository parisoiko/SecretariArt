namespace SecretariArt.Models;

// Human-readable names for enums shown on pages.
public static class DisplayNames
{
    public static string Display(this OrganizationType type) => type switch
    {
        OrganizationType.DramaSchool => "Drama school",
        OrganizationType.Conservatoire => "Conservatoire",
        OrganizationType.DanceSchool => "Dance school",
        OrganizationType.MusicSchool => "Music school",
        OrganizationType.Atelier => "Atelier",
        OrganizationType.RehearsalSpace => "Rehearsal space",
        _ => "Other",
    };

    public static string Display(this FloorType floor) => floor switch
    {
        FloorType.SprungDanceFloor => "Sprung dance floor",
        FloorType.Stage => "Stage",
        FloorType.Carpet => "Carpet",
        FloorType.Concrete => "Concrete",
        _ => "Standard",
    };

    public static string Display(this RoomFeatures feature) => feature switch
    {
        RoomFeatures.SoundSystem => "Sound system",
        RoomFeatures.StageLighting => "Stage lighting",
        _ => feature.ToString(),
    };

    // Every single feature (no None, no combinations), in declaration order: for checkbox lists and badges.
    public static readonly RoomFeatures[] AllFeatures =
        Enum.GetValues<RoomFeatures>().Where(f => f != RoomFeatures.None).ToArray();

    public static IEnumerable<RoomFeatures> Split(this RoomFeatures features) =>
        AllFeatures.Where(f => features.HasFlag(f));

    public static readonly TeachingDays[] AllDays =
        Enum.GetValues<TeachingDays>().Where(d => d != TeachingDays.None).ToArray();

    // "Mon–Sat", "Mon, Wed, Fri": short enough for a summary line.
    public static string Display(this TeachingDays days)
    {
        var chosen = AllDays.Where(d => days.HasFlag(d)).Select(d => Array.IndexOf(AllDays, d)).ToList();
        if (chosen.Count == 0)
        {
            return "No days";
        }

        static string Short(int index) => AllDays[index].ToString()[..3];
        bool consecutive = chosen.Count > 2 && chosen[^1] - chosen[0] == chosen.Count - 1;
        return consecutive ? $"{Short(chosen[0])}–{Short(chosen[^1])}" : string.Join(", ", chosen.Select(Short));
    }

    // The week as people read a timetable: Monday first.
    public static readonly DayOfWeek[] Week =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    public static TeachingDays ToTeachingDay(this DayOfWeek day) => (TeachingDays)(1 << (((int)day + 6) % 7));

    public static IEnumerable<DayOfWeek> Days(this TeachingDays days) => Week.Where(d => days.HasFlag(d.ToTeachingDay()));

    public static string Short(this DayOfWeek day) => day.ToString()[..3];

    // Monday 0 … Sunday 6: a day's place in the timetable week (DayOfWeek counts from Sunday).
    public static int WeekIndex(this DayOfWeek day) => ((int)day + 6) % 7;

    // "Acting (group A)": how a group is named in messages and notifications.
    public static string Title(this CourseGroup group) => $"{group.Course?.Name} (group {group.Name})";

    // "Tuesday 18:00–19:30".
    public static string TimeRange(DayOfWeek day, TimeOnly from, TimeOnly to) => $"{day} {from:HH:mm}–{to:HH:mm}";

    public static string When(this ClassSession session) => TimeRange(session.Day, session.Starts, session.Ends);

    // Cut to fit a column of this many characters, with "…" when it was cut.
    public static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..(maxLength - 1)] + "…";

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

    // "1 course", "3 courses".
    public static string Plural(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

    public static string Plural(int count, string noun, string plural) => $"{count} {(count == 1 ? noun : plural)}";

    // Euros, the British way: "€1,234.50". One currency for now, like the time zone (SchoolTime).
    public static string Money(decimal amount) =>
        (amount < 0 ? "−€" : "€") + Math.Abs(amount).ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));

    // "Thu 27 Nov", "Thursday 27 November", "November 2026".
    public static string ShortDate(DateOnly date) => date.ToString("ddd d MMM", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
    public static string LongDate(DateOnly date) => date.ToString("dddd d MMMM", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
    public static string DayAndDate(DateOnly date) => date.ToString("dddd, d MMMM", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
    // "8 Dec", as the Members page shows when someone asked or was decided on.
    public static string DayMonth(DateTime date) => date.ToString("d MMM", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
    public static string MonthName(DateOnly month) => month.ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));

    // "1 h 30 min", "45 min", "2 h".
    public static string Minutes(int minutes) => (minutes / 60, minutes % 60) switch
    {
        (0, var m) => $"{m} min",
        (var h, 0) => $"{h} h",
        (var h, var m) => $"{h} h {m} min",
    };

    // The pages are lang="en", so CSS upper-casing would keep Greek accents ("ΘΕΣΣΑΛΟΝΊΚΗ"). Marking Greek text as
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
