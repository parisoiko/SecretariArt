using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

// Calendar milestone, step 1 (docs/plans/2026-12-15-calendar-export.md): one person's classes as an iCalendar file,
// for their phone's or computer's calendar. One calendar per person, across all their schools and roles, built from
// what My schedule shows (ScheduleService.GetPersonalAsync: live memberships only, so a school they've left or not
// yet joined adds nothing).
public interface ICalendarService
{
    // siteUrl: the request's own address ("https://host/"), used only when Email:PublicUrl isn't set (Development).
    Task<string> BuildAsync(string userId, string? siteUrl = null);

    // Whether BuildAsync would hold any event: My schedule offers the download only then (an empty file is no use).
    Task<bool> HasEventsAsync(string userId);
}

public class CalendarService(SecretariArtDbContext db, IScheduleService schedule, TimeProvider clock, IOptions<EmailSettings> emailSettings)
    : ICalendarService
{
    // A weekly series starts four weeks back, so last month stays visible (plan default 2).
    public const int WeeksBack = 4;

    // A school with no term end: the series runs this far ahead of today, and moves on with every new download or
    // refresh, so a copy left on a phone runs out by itself instead of repeating for ever (plan default 2).
    public const int AllYearWeeksAhead = 26;

    // The end of every UID. Fixed, not the site's address: a UID is the event's identity for good, and a change of
    // Email:PublicUrl would otherwise duplicate every event in everyone's calendar.
    public const string UidSuffix = "@secretariart";

    // The file's name, for the download and the subscription link alike (a browser opening the link saves it under
    // this name, never under the secret token).
    public const string FileName = "secretariart-classes.ics";

    // SEQUENCE counts seconds since this moment: it must grow whenever an event's times or dates change (RFC 5545
    // 3.8.7.4), even twice in one minute (QA C2: minutes tied), and stay a 32-bit number (RFC 5545 INTEGER), which
    // seconds since 2020 do until 2088 (ticks wouldn't). Values once counted in minutes only jump up, so it still rises.
    private static readonly DateTime SequenceEpoch = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public async Task<string> BuildAsync(string userId, string? siteUrl = null)
    {
        // The person's saved language, else English, never the request's: a calendar app fetching the step 2 link has
        // no cookie, and the download says the same as the link would (plan default 5).
        string? language = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Language).FirstOrDefaultAsync();
        CultureInfo culture = Languages.Culture(language);

        string site = (emailSettings.Value.PublicUrl is { Length: > 0 } configured ? configured : siteUrl ?? "").TrimEnd('/');
        string link = ResourceText.Format<ScheduleText>("Calendar.Link", culture, $"{site}/schedule");

        var writer = new ICalWriter()
            .Begin("VCALENDAR")
            .Property("VERSION", "2.0")
            .Property("PRODID", "-//SecretariArt//Calendar//EN")
            .Property("CALSCALE", "GREGORIAN")
            .Property("METHOD", "PUBLISH")
            .Text("NAME", ResourceText.Get<ScheduleText>("Calendar.Name", culture))
            .Text("X-WR-CALNAME", ResourceText.Get<ScheduleText>("Calendar.Name", culture))
            .Property("X-WR-TIMEZONE", ICalWriter.AthensZone)
            .AthensTimeZone();
        string stamp = ICalWriter.Utc(clock.GetUtcNow().UtcDateTime);
        // Sorted by stored values (the UID), never by worded text: the same timetable gives the same file.
        foreach (CalendarEntry entry in (await EntriesAsync(userId)).OrderBy(e => e.Uid, StringComparer.Ordinal))
        {
            Write(writer, entry, culture, link, stamp);
        }
        return writer.End("VCALENDAR").ToString();
    }

    public async Task<bool> HasEventsAsync(string userId) => (await EntriesAsync(userId)).Count > 0;

    // Every event of the person's calendar, as facts: the one place both BuildAsync and HasEventsAsync read.
    private async Task<List<CalendarEntry>> EntriesAsync(string userId)
    {
        DateOnly today = clock.SchoolToday();
        var events = await WeeklyAsync(userId, today);
        events.AddRange(await CheckInsAsync(userId, today, events.Select(e => e.Session.Id).ToHashSet()));
        return events;
    }

    // Every weekly class someone teaches or attends, as one repeating event each. A class they both teach and attend
    // is there once, as teaching. A course paid per class attended isn't a weekly event for its students: they get
    // the dated classes they checked in to instead (owner, Q2 A). Its teacher teaches it every week, so it is for them.
    private async Task<List<CalendarEntry>> WeeklyAsync(string userId, DateOnly today)
    {
        var personal = await schedule.GetPersonalAsync(userId);
        var organizationIds = personal.Select(p => p.Organization.Id).Distinct().ToList();
        var rules = await db.OrganizationRules.AsNoTracking().Where(r => organizationIds.Contains(r.OrganizationId))
            .ToDictionaryAsync(r => r.OrganizationId);

        var entries = new List<CalendarEntry>();
        foreach (PersonalSession personalSession in personal.GroupBy(p => p.Session.Id).Select(g => g.OrderByDescending(p => p.Teaching).First()))
        {
            ClassSession session = personalSession.Session;
            if (!personalSession.Teaching && session.Group!.Course!.Pricing == CoursePricing.PerClass)
            {
                continue;
            }
            OrganizationRules? schoolRules = rules.GetValueOrDefault(session.OrganizationId);
            if (Series(session.Day, session.Starts, schoolRules, today, session.UpdatedAt) is not { } series)
            {
                continue;
            }
            // What the dates and times were last decided by: the class, the school's term, or the window sliding on.
            DateTime modified = Latest(session.UpdatedAt, schoolRules?.UpdatedAt, AthensToUtc(series.Since.ToDateTime(TimeOnly.MinValue)));
            entries.Add(new CalendarEntry(
                $"class-{session.Id}{UidSuffix}", session, personalSession.Organization, personalSession.Teaching,
                series.First, series.Last, modified));
        }
        return entries;
    }

    // The dated classes of per-class courses the person checked in to, from four weeks back: each a single event.
    // Cancelled check-ins aren't there (cancelling, or BookingService.CancelUpcomingAsync when a class goes, drops them
    // at the next download or refresh), nor those at a school where they're no longer a student.
    private async Task<List<CalendarEntry>> CheckInsAsync(string userId, DateOnly today, HashSet<int> weekly)
    {
        DateOnly from = today.AddDays(-7 * WeeksBack);
        var bookings = await db.Bookings.AsNoTracking()
            .Include(b => b.Session).ThenInclude(s => s!.Group).ThenInclude(g => g!.Course)
            .Include(b => b.Session).ThenInclude(s => s!.Classroom)
            .Where(b => b.StudentId == userId && b.CancelledAt == null && b.SessionId != null && b.Date >= from &&
                        // The class must be that school's own (a check-in names both; never trust one for the other).
                        b.Session!.OrganizationId == b.OrganizationId &&
                        db.Memberships.Live().Any(m => m.UserId == userId && m.OrganizationId == b.OrganizationId && m.Role == MembershipRole.Student))
            .ToListAsync();
        var organizationIds = bookings.Select(b => b.OrganizationId).Distinct().ToList();
        var organizations = await db.Organizations.AsNoTracking().Where(o => organizationIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id);

        return bookings
            // A class they also teach is already there every week, as teaching.
            .Where(b => !weekly.Contains(b.SessionId!.Value))
            // Only what the class's current times truly describe: a check-in for a class that started before the class
            // last changed (moved, or a new room; the moment, not the day: QA C1) could show the wrong hour or day, and
            // a missing past class is better than a wrong one.
            .Where(b => b.Date.DayOfWeek == b.Session!.Day && StartsAfter(b.Date, b.Session.Starts, b.Session.UpdatedAt))
            .Select(b => new CalendarEntry(
                $"checkin-{b.Id}{UidSuffix}", b.Session!, organizations[b.OrganizationId], false, b.Date, null,
                Latest(b.BookedAt, b.Session!.UpdatedAt, null)))
            .ToList();
    }

    // The dates a weekly class on this day runs between, in this school's term (plan default 2): from the first
    // meeting on or after the term's start and four weeks ago that starts after the class's last change (a meeting
    // before that moment, even earlier the same day, would show at its new time or room, wrongly: QA C1), to the last
    // meeting on or before the term's end, or 26 weeks from today when the school has no term end. Null when no
    // meeting falls in between (a term that's over, or one starting after the all-year window).
    // Since: the school date from which today's answer holds as it is (the day the four-week or 26-week window last
    // moved the first or last date; earliest possible otherwise), so SEQUENCE can rise when the window slides on. A
    // first date a change pushed a week on answers from that change, which LAST-MODIFIED counts already.
    public static (DateOnly First, DateOnly Last, DateOnly Since)? Series(
        DayOfWeek day, TimeOnly starts, OrganizationRules? rules, DateOnly today, DateTime? changedUtc = null)
    {
        DateOnly window = today.AddDays(-7 * WeeksBack);
        DateOnly from = window;
        if (rules?.TermStarts is DateOnly termStarts && termStarts > from)
        {
            from = termStarts;
        }
        if (changedUtc is DateTime changed && SchoolDate(changed) > from)
        {
            from = SchoolDate(changed);
        }
        DateOnly to = rules?.TermEnds ?? today.AddDays(7 * AllYearWeeksAhead);
        DateOnly first = from.AddDays(((int)day - (int)from.DayOfWeek + 7) % 7);
        // Changed on that day after (or as) its meeting began: the series starts a week later.
        bool afterTheChange = changedUtc is not DateTime change || StartsAfter(first, starts, change);
        if (!afterTheChange)
        {
            first = first.AddDays(7);
        }
        DateOnly last = to.AddDays(-(((int)to.DayOfWeek - (int)day + 7) % 7));
        if (first > last)
        {
            return null;
        }

        DateOnly since = DateOnly.MinValue;
        if (from == window && afterTheChange)
        {
            // The first meeting on or after (today - 28) stays this one from 22 days after it to 28 days after it.
            since = first.AddDays(7 * WeeksBack - 6);
        }
        if (rules?.TermEnds == null)
        {
            // The last meeting on or before (today + 182) stays this one from 182 days before it to 176 days before it.
            DateOnly endMoved = last.AddDays(-7 * AllYearWeeksAhead);
            since = endMoved > since ? endMoved : since;
        }
        return (first, last, since);
    }

    // "Acting I · A", or "Teaching: Acting I · A" / "Διδασκαλία: Acting I · A". Names as the school typed them, and no
    // person's name (owner, Q3 A): the teacher is one tap away on My schedule.
    private static string Summary(ClassSession session, bool teaching, CultureInfo culture)
    {
        string name = $"{session.Group!.Course!.Name} · {session.Group.Name}";
        return teaching ? ResourceText.Format<ScheduleText>("Calendar.Teaching", culture, name) : name;
    }

    private static void Write(ICalWriter writer, CalendarEntry entry, CultureInfo culture, string link, string stamp)
    {
        ClassSession session = entry.Session;
        string start = ICalWriter.Local(entry.First.ToDateTime(session.Starts));
        string end = ICalWriter.Local(entry.First.ToDateTime(session.Ends));
        writer.Begin("VEVENT")
            .Property("UID", entry.Uid)
            .Property("DTSTAMP", stamp)
            .Property("LAST-MODIFIED", ICalWriter.Utc(entry.Modified))
            .Property("SEQUENCE", Sequence(entry.Modified).ToString(CultureInfo.InvariantCulture))
            .Property($"DTSTART;TZID={ICalWriter.AthensZone}", start)
            .Property($"DTEND;TZID={ICalWriter.AthensZone}", end);
        if (entry.Until is DateOnly until)
        {
            // UNTIL in UTC, as RFC 5545 requires with a zoned start: the last meeting's own start, so it's included.
            writer.Property("RRULE", $"FREQ=WEEKLY;UNTIL={ICalWriter.Utc(AthensToUtc(until.ToDateTime(session.Starts)))}");
        }
        writer.Text("SUMMARY", Summary(session, entry.Teaching, culture))
            // "Studio 2, Athens Drama School".
            .Text("LOCATION", $"{session.Classroom!.Name}, {entry.Organization.Name}")
            // The school, and a link to My schedule (where the teacher, clashes and changes are).
            .Text("DESCRIPTION", $"{entry.Organization.Name}\n{link}")
            .End("VEVENT");
    }

    // The latest of these UTC moments, never before the epoch.
    private static DateTime Latest(DateTime a, DateTime? b, DateTime? c)
    {
        DateTime latest = SequenceEpoch;
        foreach (DateTime? moment in new DateTime?[] { a, b, c })
        {
            if (moment is DateTime value && value > latest)
            {
                latest = value;
            }
        }
        return DateTime.SpecifyKind(latest, DateTimeKind.Utc);
    }

    private static int Sequence(DateTime modified) => (int)Math.Min(int.MaxValue, (modified - SequenceEpoch).TotalSeconds);

    // Whether the class on this school date, at this school time, starts after this UTC moment.
    private static bool StartsAfter(DateOnly date, TimeOnly starts, DateTime utc) =>
        AthensToUtc(date.ToDateTime(starts)) > DateTime.SpecifyKind(utc, DateTimeKind.Utc);

    // The school date of a moment stored in UTC.
    private static DateOnly SchoolDate(DateTime utc) => DateOnly.FromDateTime(utc.ToSchoolTime());

    // A school wall-clock time in UTC. A time the spring clock change skips (03:00–04:00 on its Sunday) is read an
    // hour later, as clocks do; classes don't start then, but the conversion mustn't throw.
    private static DateTime AthensToUtc(DateTime local)
    {
        if (local <= DateTime.MinValue.AddDays(1))
        {
            return SequenceEpoch;
        }
        DateTime unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (SchoolTime.Zone.IsInvalidTime(unspecified))
        {
            unspecified = unspecified.AddHours(1);
        }
        return TimeZoneInfo.ConvertTimeToUtc(unspecified, SchoolTime.Zone);
    }

    // One event: a weekly series (Until set) or a single dated class. Facts only: worded when written.
    private sealed record CalendarEntry(
        string Uid, ClassSession Session, Organization Organization, bool Teaching, DateOnly First, DateOnly? Until, DateTime Modified);
}
