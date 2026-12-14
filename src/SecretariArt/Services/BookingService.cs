using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;
using SecretariArt.Client.Text;

namespace SecretariArt.Services;

// One dated class of a per-class course: "Life drawing, group A, Thursday 27 November 18:00", with its places.
public record ClassDate(
    ClassSession Session, Organization Organization, DateOnly Date, int Places, int Taken, Booking? Mine, bool CancelledLate = false,
    decimal? YourPrice = null)
{
    public DateTime Starts => Date.ToDateTime(Session.Starts);
    public int Left => Math.Max(0, Places - Taken);

    // What one class costs this student, with their discounts (QA, P15); the course price when there's no student.
    public decimal Price => YourPrice ?? Session.Group!.Course!.Price;
}

// The people checked in to one dated class, for its teacher and the admins.
public record ClassRoster(ClassDate Class, IReadOnlyList<Booking> Bookings, PaymentSettings Settings, bool Started);

public interface IBookingService
{
    Task<List<ClassDate>> GetUpcomingForStudentAsync(string studentId);
    Task<ServiceResult> BookAsync(string studentId, int sessionId, DateOnly date);
    Task<ServiceResult> CancelAsync(string studentId, int bookingId);

    // Per-class classes from a week ago to two weeks ahead: a teacher's own, or all of an organisation's.
    Task<List<ClassDate>> GetForTeacherAsync(string teacherId);
    Task<List<ClassDate>> GetForOrganizationAsync(int organizationId);

    // teacherId: only if that person teaches the class; null for an admin of the organisation.
    Task<ClassRoster?> GetRosterAsync(int organizationId, int sessionId, DateOnly date, string? teacherId);
    Task<ServiceResult> SetNoShowAsync(int organizationId, int bookingId, bool noShow, string? teacherId);

    // Each organisation's cancellation rule, to say "cancel by 14:00" next to each check-in.
    Task<IReadOnlyDictionary<int, PaymentSettings>> GetSettingsAsync(IEnumerable<int> organizationIds);
}

// Its answers to the student or teacher who pressed a button are worded in their page's language (T, and dates and
// money in the request's culture, Greek step 3); the notices it sends others are worded in each one's own language (Greek step 6).
public class BookingService(SecretariArtDbContext db, TimeProvider clock, IStringLocalizer<ScheduleText> T) : IBookingService
{
    private const int DaysBack = 7;
    private const int DaysAhead = 14;

    // Whether a check-in is charged: kept and attended; or, if the organisation bills no-shows, kept but not attended,
    // or cancelled too late.
    public static bool Billable(Booking booking, PaymentSettings settings) =>
        booking.CancelledAt == null ? !booking.NoShow || settings.BillNoShows : booking.CancelledLate && settings.BillNoShows;

    public async Task<List<ClassDate>> GetUpcomingForStudentAsync(string studentId)
    {
        DateTime now = clock.SchoolNow();
        DateOnly today = DateOnly.FromDateTime(now);
        var sessions = await PerClassSessions()
            .Where(s => s.Group!.Enrolments.Any(e => e.StudentId == studentId) &&
                        db.Memberships.Any(m => m.UserId == studentId && m.OrganizationId == s.OrganizationId &&
                                                m.Role == MembershipRole.Student && m.Status == MembershipStatus.Active))
            .ToListAsync();
        var classes = await DatesAsync(sessions, today, today.AddDays(PaymentDefaults.BookingDaysAhead - 1), studentId);
        var discounts = await DiscountsAsync(studentId);
        return classes.Where(c => c.Starts > now)
            .Select(c => c with { YourPrice = YourPrice(c.Session.Group!.Course!, studentId, discounts) }).ToList();
    }

    public async Task<ServiceResult> BookAsync(string studentId, int sessionId, DateOnly date)
    {
        ClassSession? session = await PerClassSessions()
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.Group!.Enrolments.Any(e => e.StudentId == studentId));
        if (session == null || !await db.Memberships.HasApprovedAsync(studentId, session.OrganizationId, MembershipRole.Student))
        {
            return ServiceResult.Fail(T["Book.NotYours"]);
        }

        DateTime now = clock.SchoolNow();
        DateOnly today = DateOnly.FromDateTime(now);
        Course course = session.Group!.Course!;
        string name = Named(session, date);
        if (date.DayOfWeek != session.Day || date < today || date > today.AddDays(PaymentDefaults.BookingDaysAhead - 1))
        {
            return ServiceResult.Fail(T["Book.NotInWeeks", PaymentDefaults.BookingDaysAhead / 7]);
        }
        if (date.ToDateTime(session.Starts) <= now)
        {
            return ServiceResult.Fail(T["Book.Started", name]);
        }
        OrganizationRules? rules = await db.OrganizationRules.AsNoTracking().FirstOrDefaultAsync(r => r.OrganizationId == session.OrganizationId);
        if (!rules.InTerm(date))
        {
            return ServiceResult.Fail(T["Book.OutsideTerm", DisplayNames.LongDate(date, Culture)]);
        }

        Booking? booking = await db.Bookings.FirstOrDefaultAsync(b => b.SessionId == sessionId && b.Date == date && b.StudentId == studentId);
        if (booking is { CancelledAt: null })
        {
            return ServiceResult.Fail(T["Book.Already", name]);
        }
        int taken = await db.Bookings.CountAsync(b => b.SessionId == sessionId && b.Date == date && b.CancelledAt == null);
        if (taken >= Places(session))
        {
            return ServiceResult.Fail(T["Book.Full", name, T.Plural("Places", Places(session))]);
        }

        if (booking == null)
        {
            db.Bookings.Add(new Booking
            {
                OrganizationId = session.OrganizationId, SessionId = sessionId, CourseId = course.Id, Date = date, StudentId = studentId,
                BookedAt = clock.GetUtcNow().UtcDateTime,
            });
        }
        else
        {
            // Checking in again after cancelling: the same check-in comes back, no longer cancelled.
            booking.CancelledAt = null;
            booking.CancelledLate = false;
            booking.BookedAt = clock.GetUtcNow().UtcDateTime;
        }
        await db.SaveChangesAsync();

        PaymentSettings settings = await db.PaymentSettings.ForOrganizationAsync(session.OrganizationId);
        DateTime deadline = date.ToDateTime(session.Starts).AddHours(-settings.CancelHours);
        // Inside the cancellation window already: say so, rather than give a deadline that has passed (QA, P10).
        if (settings.BillNoShows && now > deadline)
        {
            string price = DisplayNames.Money(YourPrice(course, studentId, await DiscountsAsync(studentId)), Culture);
            return ServiceResult.Ok(T["Book.Done.Late", name, T.Plural("Hours", settings.CancelHours), price]);
        }
        return ServiceResult.Ok(settings.BillNoShows
            ? T["Book.Done.CancelBy", name, $"{DisplayNames.ShortDate(DateOnly.FromDateTime(deadline), Culture)} {deadline.ToString("HH:mm", CultureInfo.InvariantCulture)}"]
            : T["Book.Done", name]);
    }

    public async Task<ServiceResult> CancelAsync(string studentId, int bookingId)
    {
        Booking? booking = await db.Bookings.Include(b => b.Session).ThenInclude(s => s!.Group).ThenInclude(g => g!.Course)
            .FirstOrDefaultAsync(b => b.Id == bookingId && b.StudentId == studentId && b.CancelledAt == null);
        if (booking?.Session == null)
        {
            return ServiceResult.Fail(T["Book.NoCheckIn"]);
        }

        ClassSession session = booking.Session!;
        DateTime now = clock.SchoolNow();
        DateTime starts = booking.Date.ToDateTime(session.Starts);
        string name = Named(session, booking.Date);
        if (starts <= now)
        {
            return ServiceResult.Fail(T["Book.Cancel.Started", name]);
        }

        PaymentSettings settings = await db.PaymentSettings.ForOrganizationAsync(booking.OrganizationId);
        booking.CancelledAt = clock.GetUtcNow().UtcDateTime;
        booking.CancelledLate = now > starts.AddHours(-settings.CancelHours);
        await db.SaveChangesAsync();

        if (!booking.CancelledLate || !settings.BillNoShows)
        {
            return ServiceResult.Ok(T["Book.Cancelled", name]);
        }
        string price = DisplayNames.Money(YourPrice(session.Group!.Course!, studentId, await DiscountsAsync(studentId)), Culture);
        return ServiceResult.Ok(T["Book.Cancelled.Late", name, T.Plural("Hours", settings.CancelHours), price]);
    }

    public async Task<List<ClassDate>> GetForTeacherAsync(string teacherId)
    {
        var sessions = await PerClassSessions()
            .Where(s => s.Group!.TeacherId == teacherId &&
                        db.Memberships.Any(m => m.UserId == teacherId && m.OrganizationId == s.OrganizationId &&
                                                m.Role == MembershipRole.Teacher && m.Status == MembershipStatus.Active))
            .ToListAsync();
        DateOnly today = clock.SchoolToday();
        return await DatesAsync(sessions, today.AddDays(-DaysBack), today.AddDays(DaysAhead), null);
    }

    public async Task<List<ClassDate>> GetForOrganizationAsync(int organizationId)
    {
        var sessions = await PerClassSessions().Where(s => s.OrganizationId == organizationId).ToListAsync();
        DateOnly today = clock.SchoolToday();
        return await DatesAsync(sessions, today.AddDays(-DaysBack), today.AddDays(DaysAhead), null);
    }

    public async Task<ClassRoster?> GetRosterAsync(int organizationId, int sessionId, DateOnly date, string? teacherId)
    {
        ClassSession? session = await PerClassSessions()
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.OrganizationId == organizationId && (teacherId == null || s.Group!.TeacherId == teacherId));
        if (session == null || date.DayOfWeek != session.Day)
        {
            return null;
        }

        ClassDate? classDate = (await DatesAsync([session], date, date, null)).FirstOrDefault();
        if (classDate == null)
        {
            return null;
        }
        var bookings = await db.Bookings.AsNoTracking().Include(b => b.Student)
            .Where(b => b.SessionId == sessionId && b.Date == date && (b.CancelledAt == null || b.CancelledLate))
            .ToListAsync();
        return new ClassRoster(classDate,
            bookings.OrderBy(b => b.CancelledAt != null).ThenBy(b => b.Student!.LastName).ThenBy(b => b.Student!.FirstName).ToList(),
            await db.PaymentSettings.ForOrganizationAsync(organizationId), classDate.Starts <= clock.SchoolNow());
    }

    public async Task<ServiceResult> SetNoShowAsync(int organizationId, int bookingId, bool noShow, string? teacherId)
    {
        Booking? booking = await db.Bookings.Include(b => b.Student).Include(b => b.Session).ThenInclude(s => s!.Group)
            .FirstOrDefaultAsync(b => b.Id == bookingId && b.OrganizationId == organizationId && b.CancelledAt == null && b.Session != null &&
                                      (teacherId == null || b.Session!.Group!.TeacherId == teacherId));
        if (booking == null)
        {
            return ServiceResult.Fail(T["Roster.NoCheckIn"]);
        }
        if (booking.Date.ToDateTime(booking.Session!.Starts) > clock.SchoolNow())
        {
            return ServiceResult.Fail(T["Roster.NotStarted"]);
        }
        // Once the month is billed, the charge is what counts: changing the check-in would no longer change it.
        if (booking.ChargeId != null)
        {
            return ServiceResult.Fail(T["Roster.Billed", DisplayNames.MonthName(booking.Date.FirstOfMonth(), Culture), booking.Student!.FullName]);
        }

        booking.NoShow = noShow;
        await db.SaveChangesAsync();
        return ServiceResult.Ok(noShow ? T["Roster.MarkedAway", booking.Student!.FullName] : T["Roster.MarkedThere", booking.Student!.FullName]);
    }

    public async Task<IReadOnlyDictionary<int, PaymentSettings>> GetSettingsAsync(IEnumerable<int> organizationIds)
    {
        var ids = organizationIds.Distinct().ToList();
        var saved = await db.PaymentSettings.AsNoTracking().Where(s => ids.Contains(s.OrganizationId)).ToDictionaryAsync(s => s.OrganizationId);
        return ids.ToDictionary(id => id, id => saved.GetValueOrDefault(id) ?? new PaymentSettings { OrganizationId = id });
    }

    // When weekly classes come off the timetable or move: their upcoming check-ins are for a class that won't happen
    // (or not then), so they're cancelled and each student is told. Past ones stay: they may still be billed. The
    // caller saves; returns how many were cancelled.
    public static async Task<int> CancelUpcomingAsync(
        SecretariArtDbContext db, INotificationService? notifications, TimeProvider clock, IReadOnlyCollection<int> sessionIds, Wording why,
        string? studentId = null)
    {
        var upcoming = await UpcomingAsync(db, clock, sessionIds, studentId);
        if (upcoming.Count == 0)
        {
            return 0;
        }
        if (notifications != null)
        {
            var organizationIds = upcoming.Select(b => b.OrganizationId).Distinct().ToList();
            var names = await db.Organizations.Where(o => organizationIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Name);
            // One notice (and email) per student and school for everything this change cancelled, not one per check-in
            // (owner's decision): deleting a course can cancel several of a student's classes at once.
            foreach (var school in upcoming.GroupBy(b => b.OrganizationId))
            {
                var notices = school.GroupBy(b => b.StudentId)
                    .Select(mine =>
                    {
                        var theirs = mine.OrderBy(b => b.Date).ThenBy(b => b.Session!.Starts).ToList();
                        return new PersonalNotice(mine.Key, Wording.Of(c => CancelledText(names[school.Key], theirs, why.In(c), c),
                            c => CancelledText(names[school.Key], theirs, why.In(c), c, email: true)));
                    })
                    .ToList();
                await notifications.AddEachAsync(school.Key, NotificationKind.CheckInCancelled, "/schedule?tab=book", notices);
            }
        }
        db.Bookings.RemoveRange(upcoming);
        return upcoming.Count;
    }

    // Check-ins named in one notice; the rest are counted ("and 2 more").
    public const int CheckInsNamed = 3;

    // "Atelier: your check-in to Life drawing on Wednesday 9 September at 19:00 was cancelled because …", or for
    // several: "Atelier: your 3 check-ins to A, B and C were cancelled because …". The list is cut to fit the column
    // before the ending goes on, so the "won't be billed" sentence is never cut off.
    // In the reader's language (Greek step 6). email: the email's words (Greek step 7), whole, and without the bell's
    // pointer to the Schedule (the email's button opens it).
    private static string CancelledText(string school, IReadOnlyList<Booking> bookings, string why, CultureInfo culture, bool email = false)
    {
        if (bookings.Count == 1)
        {
            string one = ResourceText.Format<NotificationsText>(email ? "Notice.CheckIn.Cancelled.Email" : "Notice.CheckIn.Cancelled", culture,
                school, ClassName(bookings[0].Session!, bookings[0].Date, culture), why);
            return email ? one : DisplayNames.Truncate(one, TextLimits.Long);
        }
        var named = bookings.Take(CheckInsNamed).Select(b => ClassName(b.Session!, b.Date, culture)).ToList();
        int more = bookings.Count - named.Count;
        string list = more > 0
            ? ResourceText.Format<NotificationsText>("Notice.CheckIn.AndMore", culture, string.Join(", ", named), more)
            : ResourceText.AndList(named, culture);
        // Two or more here (one has its own sentence above), so the count needs no singular form.
        string ending = " " + ResourceText.Get<NotificationsText>(email ? "Notice.CheckIn.CancelledManyEnding.Email" : "Notice.CheckIn.CancelledManyEnding", culture);
        string many = ResourceText.Format<NotificationsText>("Notice.CheckIn.CancelledMany", culture, school, bookings.Count, list, why);
        return email ? many + ending : DisplayNames.Truncate(many, TextLimits.Long - ending.Length) + ending;
    }

    // The check-ins CancelUpcomingAsync would cancel: not cancelled, to classes that haven't started yet (school
    // time). Also what the remove page counts before anything happens (B6).
    public static async Task<List<Booking>> UpcomingAsync(
        SecretariArtDbContext db, TimeProvider clock, IReadOnlyCollection<int> sessionIds, string? studentId = null)
    {
        if (sessionIds.Count == 0)
        {
            return [];
        }
        DateTime now = clock.SchoolNow();
        DateOnly today = DateOnly.FromDateTime(now);
        return (await db.Bookings.Include(b => b.Session).ThenInclude(s => s!.Group).ThenInclude(g => g!.Course)
                .Where(b => b.SessionId != null && sessionIds.Contains(b.SessionId.Value) && b.CancelledAt == null && b.Date >= today &&
                            (studentId == null || b.StudentId == studentId))
                .ToListAsync())
            .Where(b => b.Date.ToDateTime(b.Session!.Starts) > now)
            .ToList();
    }

    // ---- Helpers ----

    private Task<List<StudentDiscount>> DiscountsAsync(string studentId) =>
        db.StudentDiscounts.AsNoTracking().Include(d => d.Discount).Where(d => d.StudentId == studentId).ToListAsync();

    private static decimal YourPrice(Course course, string studentId, IEnumerable<StudentDiscount> discounts) =>
        course.Price - BillingService.ApplyDiscounts(course.Price,
            BillingService.Applicable(discounts.Where(d => d.OrganizationId == course.OrganizationId), studentId, course.Id, null)).Discount;

    private IQueryable<ClassSession> PerClassSessions() =>
        db.ClassSessions.AsNoTracking()
            .Include(s => s.Group).ThenInclude(g => g!.Course)
            .Include(s => s.Group).ThenInclude(g => g!.Teacher)
            .Include(s => s.Classroom)
            .Where(s => s.Group!.Course!.Pricing == CoursePricing.PerClass && s.Group.Course.Organization!.Status == OrganizationStatus.Active);

    // Every date from..to on which these weekly classes meet (inside the term), with places taken and the student's
    // own check-in.
    private async Task<List<ClassDate>> DatesAsync(IReadOnlyList<ClassSession> sessions, DateOnly from, DateOnly to, string? studentId)
    {
        if (sessions.Count == 0)
        {
            return [];
        }

        var organizationIds = sessions.Select(s => s.OrganizationId).Distinct().ToList();
        var organizations = await db.Organizations.AsNoTracking().Where(o => organizationIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id);
        var rules = await db.OrganizationRules.AsNoTracking().Where(r => organizationIds.Contains(r.OrganizationId)).ToDictionaryAsync(r => r.OrganizationId);
        var sessionIds = sessions.Select(s => s.Id).ToList();
        var bookings = await db.Bookings.AsNoTracking()
            .Where(b => b.SessionId != null && sessionIds.Contains(b.SessionId.Value) && b.Date >= from && b.Date <= to)
            .ToListAsync();

        var result = new List<ClassDate>();
        foreach (ClassSession session in sessions)
        {
            for (DateOnly date = from; date <= to; date = date.AddDays(1))
            {
                if (date.DayOfWeek != session.Day || !rules.GetValueOrDefault(session.OrganizationId).InTerm(date))
                {
                    continue;
                }
                var these = bookings.Where(b => b.SessionId == session.Id && b.Date == date).ToList();
                result.Add(new ClassDate(session, organizations[session.OrganizationId], date, Places(session),
                    these.Count(b => b.CancelledAt == null),
                    studentId == null ? null : these.FirstOrDefault(b => b.StudentId == studentId && b.CancelledAt == null),
                    studentId != null && these.Any(b => b.StudentId == studentId && b.CancelledAt != null && b.CancelledLate)));
            }
        }
        return result.OrderBy(c => c.Date).ThenBy(c => c.Session.Starts).ThenBy(c => c.Session.Group!.Course!.Name).ToList();
    }

    // Places in one class: the group's places, or fewer if the room is smaller.
    private static int Places(ClassSession session) => Math.Min(session.Group!.Capacity, session.Classroom!.Capacity);

    // "Contemporary on Tuesday 2 December at 18:00".
    // The request's culture: these answers go to the person who pressed the button, on their page.
    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    // "Contemporary on Tuesday 8 December at 18:00" / "Contemporary, Τρίτη 8 Δεκεμβρίου στις 18:00", for the answers above.
    private string Named(ClassSession session, DateOnly date) =>
        T["Book.ClassName", session.Group!.Course!.Name, DisplayNames.LongDate(date, Culture), session.Starts.ToString("HH:mm", CultureInfo.InvariantCulture)];

    // For the notices sent to others, in each one's language (Greek step 6): "Contemporary on Tuesday 8 December at
    // 18:00" / "Contemporary (Τρίτη 8 Δεκεμβρίου, 18:00)".
    private static string ClassName(ClassSession session, DateOnly date, CultureInfo culture) =>
        ResourceText.Format<NotificationsText>("Notice.CheckIn.Class", culture, session.Group!.Course!.Name, DisplayNames.LongDate(date, culture),
            session.Starts.ToString("HH:mm", CultureInfo.InvariantCulture));
}
