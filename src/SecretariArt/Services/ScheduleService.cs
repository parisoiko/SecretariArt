using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using SecretariArt.Client.Text;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

public record SessionInput(int GroupId, int ClassroomId, DayOfWeek Day, TimeOnly Starts);

// A session as the editor shows it: with what's wrong with it now (rules, enrolments or rooms may have changed since),
// as phrases the page words in its reader's language (Greek step 5).
public record SessionView(ClassSession Session, CourseGroup Group, Classroom Room, IReadOnlyList<Phrase> Problems, IReadOnlyList<Phrase> Warnings);

public record GroupProgress(CourseGroup Group, int Placed)
{
    public int Needed => Group.Course!.SessionsPerWeek;
    public bool Done => Placed >= Needed;
}

public record Suggestion(DayOfWeek Day, TimeOnly Starts, TimeOnly Ends, Classroom Room, IReadOnlyList<Phrase> Warnings);

public record OrganizationSchedule(
    OrganizationRules Rules, IReadOnlyList<SessionView> Sessions, IReadOnlyList<GroupProgress> Groups, IReadOnlyList<Classroom> Rooms);

// One class in someone's own calendar, across all their organisations.
public record PersonalSession(ClassSession Session, Organization Organization, bool Teaching, PersonalClash? Clash);

// The other class one of someone's own classes clashes with, which may be at another school: its course's name, its
// school's name and its times, nothing more (the person sees only their own classes). Worded when shown, in the
// reader's language: "Clashes with Ballet at Patras Dance Studio (18:00–19:30)." / "Συγκρούεται με …".
public record PersonalClash(string Course, string School, TimeOnly Starts, TimeOnly Ends)
{
    public string Words(System.Globalization.CultureInfo? culture = null) =>
        Resources.ResourceText.Format<Resources.ScheduleText>("Clash.With", culture ?? Languages.EnglishCulture, Course, School,
            Starts.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            Ends.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
}

public interface IScheduleService
{
    Task<OrganizationSchedule> GetAsync(int organizationId);
    Task<SessionView?> FindAsync(int organizationId, int sessionId);
    Task<ScheduleCheck?> CheckAsync(int organizationId, SessionInput input, int? sessionId);
    Task<ServiceResult> CreateAsync(int organizationId, SessionInput input);
    Task<ServiceResult> UpdateAsync(int organizationId, int sessionId, SessionInput input);
    Task<ServiceResult> DeleteAsync(int organizationId, int sessionId);
    Task<List<Suggestion>> SuggestAsync(int organizationId, int groupId, int perDay = 3);
    Task<List<PersonalSession>> GetPersonalAsync(string userId);

    // Each class's number of problems and notes: compared before and after a change made elsewhere (e.g. Rules),
    // to tell the admin how many classes it just flagged.
    Task<IReadOnlyDictionary<int, int>> FlagsAsync(int organizationId);

    // Everything the conflict checks need: for the timetable generator and drafts.
    Task<ScheduleContext> LoadContextAsync(int organizationId);
}

// Its answers (refusals, "added", "moved") are worded for the admin who pressed, in their request's language (Greek
// step 5); the notices it sends to the group's teacher and students are worded in each one's own language (Greek step 6).
public class ScheduleService(
    SecretariArtDbContext db, IRulesService rulesService, INotificationService notifications, TimeProvider clock,
    IStringLocalizer<ScheduleText> T) : IScheduleService
{
    public async Task<OrganizationSchedule> GetAsync(int organizationId)
    {
        ScheduleContext context = await LoadContextAsync(organizationId);
        var sessions = context.Sessions
            .Select(s => View(context, s))
            .OrderBy(v => v.Session.Day.WeekIndex()).ThenBy(v => v.Session.Starts)
            .ToList();
        var groups = context.Groups
            .Select(g => new GroupProgress(g, context.Sessions.Count(s => s.GroupId == g.Id)))
            .OrderBy(p => p.Done).ThenBy(p => p.Group.Course!.Name).ThenBy(p => p.Group.Name)
            .ToList();
        return new OrganizationSchedule(context.Rules, sessions, groups, context.Rooms);
    }

    public async Task<IReadOnlyDictionary<int, int>> FlagsAsync(int organizationId)
    {
        ScheduleContext context = await LoadContextAsync(organizationId);
        return context.Sessions.Select(s => View(context, s))
            .ToDictionary(v => v.Session.Id, v => v.Problems.Count + v.Warnings.Count);
    }

    public async Task<SessionView?> FindAsync(int organizationId, int sessionId)
    {
        ScheduleContext context = await LoadContextAsync(organizationId);
        ClassSession? session = context.Sessions.FirstOrDefault(s => s.Id == sessionId);
        return session == null ? null : View(context, session);
    }

    public async Task<ScheduleCheck?> CheckAsync(int organizationId, SessionInput input, int? sessionId)
    {
        ScheduleContext context = await LoadContextAsync(organizationId);
        return Check(context, input, sessionId);
    }

    public async Task<ServiceResult> CreateAsync(int organizationId, SessionInput input)
    {
        ScheduleContext context = await LoadContextAsync(organizationId);
        if (Check(context, input, null) is not ScheduleCheck check)
        {
            return NotFound();
        }
        if (!check.Allowed)
        {
            return Refused(check);
        }

        CourseGroup group = context.Group(input.GroupId)!;
        Classroom room = context.Room(input.ClassroomId)!;
        var session = new ClassSession
        {
            OrganizationId = organizationId, GroupId = group.Id, ClassroomId = room.Id,
            Day = input.Day, Starts = input.Starts, Ends = check.Ends, UpdatedAt = Now,
        };
        db.ClassSessions.Add(session);
        await NotifyAsync(context, group, (school, c) => ResourceText.Format<NotificationsText>("Notice.Class.New", c, school, group.Title(c), session.When(c), room.Name));
        await db.SaveChangesAsync();
        return Saved(T["Session.Added", group.Title(Culture), session.When(Culture), room.Name], check, session.Id);
    }

    // Moves a session (day, time, room). The group stays: a different group is a different session.
    public async Task<ServiceResult> UpdateAsync(int organizationId, int sessionId, SessionInput input)
    {
        ScheduleContext context = await LoadContextAsync(organizationId);
        ClassSession? session = await db.ClassSessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.OrganizationId == organizationId);
        if (session == null)
        {
            return SessionNotFound();
        }

        input = input with { GroupId = session.GroupId };
        if (Check(context, input, sessionId) is not ScheduleCheck check)
        {
            return NotFound();
        }
        if (!check.Allowed)
        {
            return Refused(check);
        }

        CourseGroup group = context.Group(session.GroupId)!;
        Classroom room = context.Room(input.ClassroomId)!;
        (DayOfWeek day, TimeOnly starts, TimeOnly ends, int roomIdBefore) = (session.Day, session.Starts, session.Ends, session.ClassroomId);
        string? roomBefore = context.Room(roomIdBefore)?.Name;
        // A new day or time makes upcoming check-ins wrong (a new room alone doesn't): they're cancelled and the
        // students told. Decided on the class's present time, before it moves.
        int cancelled = (input.Day, input.Starts) == (session.Day, session.Starts) ? 0
            : await BookingService.CancelUpcomingAsync(db, notifications, clock, [session.Id],
                Wording.Of(c => ResourceText.Format<NotificationsText>("Notice.Why.ClassMoved", c, DisplayNames.TimeRange(input.Day, input.Starts, check.Ends, c))));
        session.Day = input.Day;
        session.Starts = input.Starts;
        session.Ends = check.Ends;
        session.ClassroomId = room.Id;
        session.UpdatedAt = Now;
        // The room as stored (its id), not as worded.
        if ((day, starts, ends, roomIdBefore) == (session.Day, session.Starts, session.Ends, room.Id))
        {
            return ServiceResult.Ok(T["Session.Unchanged"]);
        }

        await NotifyAsync(context, group, (school, c) => ResourceText.Format<NotificationsText>("Notice.Class.Moved", c, school, group.Title(c),
            ResourceText.Format<NotificationsText>("Notice.Class.Where", c, DisplayNames.TimeRange(day, starts, ends, c), roomBefore),
            ResourceText.Format<NotificationsText>("Notice.Class.Where", c, DisplayNames.TimeRange(input.Day, input.Starts, check.Ends, c), room.Name)));
        await db.SaveChangesAsync();
        return Saved(T["Session.Moved", group.Title(Culture), session.When(Culture), room.Name] + Cancelled(cancelled), check);
    }

    public async Task<ServiceResult> DeleteAsync(int organizationId, int sessionId)
    {
        ScheduleContext context = await LoadContextAsync(organizationId);
        ClassSession? session = await db.ClassSessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.OrganizationId == organizationId);
        if (session == null)
        {
            return SessionNotFound();
        }

        CourseGroup group = context.Group(session.GroupId)!;
        int cancelled = await BookingService.CancelUpcomingAsync(db, notifications, clock, [session.Id],
            Wording.Of(c => ResourceText.Get<NotificationsText>("Notice.Why.ClassRemoved", c)));
        db.ClassSessions.Remove(session);
        await NotifyAsync(context, group, (school, c) => ResourceText.Format<NotificationsText>("Notice.Class.Removed", c, school, group.Title(c), session.When(c)));
        await db.SaveChangesAsync();
        return ServiceResult.Ok(T["Session.Removed", group.Title(Culture), session.When(Culture)] + Cancelled(cancelled));
    }

    // Free slots for a group: every teaching day and start time on the grid, in the smallest suitable room that's
    // free. Slots without warnings come first (e.g. inside the teacher's availability).
    public async Task<List<Suggestion>> SuggestAsync(int organizationId, int groupId, int perDay = 3)
    {
        ScheduleContext context = await LoadContextAsync(organizationId);
        CourseGroup? group = context.Group(groupId);
        if (group == null)
        {
            return [];
        }

        OrganizationRules rules = context.Rules;
        var rooms = context.Rooms.OrderBy(r => r.Capacity).ThenBy(r => r.Name).ToList();
        var found = new List<Suggestion>();
        foreach (DayOfWeek day in rules.TeachingDays.Days())
        {
            for (TimeOnly starts = rules.DayStarts; starts.AddMinutes(group.Course!.SessionMinutes) <= rules.DayEnds && starts >= rules.DayStarts;
                 starts = starts.AddMinutes(rules.SlotMinutes))
            {
                TimeOnly ends = starts.AddMinutes(group.Course.SessionMinutes);
                if (ends <= starts)
                {
                    break; // past midnight
                }

                foreach (Classroom room in rooms)
                {
                    ScheduleCheck check = ScheduleChecker.Check(context, group, room, day, starts, ends, null);
                    if (check.Allowed)
                    {
                        found.Add(new Suggestion(day, starts, ends, room, check.Warnings));
                        break; // one room per slot is enough
                    }
                }
            }
        }

        // The best few on every teaching day (fewest notes, then on the hour, then earliest), so the whole week is
        // visible rather than the first morning minute by minute. Days when the group already meets come last: a
        // twice-a-week group is nudged onto a second day (QA, S9).
        var meets = context.Sessions.Where(s => s.GroupId == group.Id).Select(s => s.Day).ToHashSet();
        return found
            .GroupBy(s => s.Day)
            .OrderBy(d => meets.Contains(d.Key)).ThenBy(d => d.Key.WeekIndex())
            .SelectMany(d => d
                .OrderBy(s => s.Warnings.Count)
                .ThenBy(s => s.Starts.Minute == 0 ? 0 : 1)
                .ThenBy(s => s.Starts)
                .Take(perDay)
                .OrderBy(s => s.Starts))
            .ToList();
    }

    // Everything someone teaches or attends, in every organisation where they're active, with clashes marked.
    public async Task<List<PersonalSession>> GetPersonalAsync(string userId)
    {
        var memberships = await db.Memberships.AsNoTracking()
            .Live().Where(m => m.UserId == userId)
            .Select(m => new { m.OrganizationId, m.Role }).ToListAsync();
        var teachingIn = memberships.Where(m => m.Role == MembershipRole.Teacher).Select(m => m.OrganizationId).ToHashSet();
        var studyingIn = memberships.Where(m => m.Role == MembershipRole.Student).Select(m => m.OrganizationId).ToHashSet();

        IQueryable<ClassSession> sessions = db.ClassSessions.AsNoTracking()
            .Include(s => s.Group).ThenInclude(g => g!.Course)
            .Include(s => s.Group).ThenInclude(g => g!.Teacher)
            .Include(s => s.Classroom);
        var taught = await sessions.Where(s => s.Group!.TeacherId == userId && teachingIn.Contains(s.OrganizationId)).ToListAsync();
        var attended = await sessions.Where(s => s.Group!.Enrolments.Any(e => e.StudentId == userId) && studyingIn.Contains(s.OrganizationId)).ToListAsync();

        var organizationIds = teachingIn.Union(studyingIn).ToList();
        var organizations = await db.Organizations.AsNoTracking().Where(o => organizationIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id);
        var rules = await db.OrganizationRules.AsNoTracking().Where(r => organizationIds.Contains(r.OrganizationId)).ToDictionaryAsync(r => r.OrganizationId);

        var all = taught.Select(s => (Session: s, Teaching: true)).Concat(attended.Select(s => (Session: s, Teaching: false))).ToList();
        return all.Select(entry =>
            {
                var other = all.FirstOrDefault(o => !ReferenceEquals(o.Session, entry.Session) &&
                    o.Session.Overlaps(entry.Session.Day, entry.Session.Starts, entry.Session.Ends) &&
                    ScheduleChecker.TermsOverlap(rules.GetValueOrDefault(entry.Session.OrganizationId), rules.GetValueOrDefault(o.Session.OrganizationId)));
                PersonalClash? clash = other.Session == null ? null
                    : new PersonalClash(other.Session.Group!.Course!.Name, organizations[other.Session.OrganizationId].Name,
                        other.Session.Starts, other.Session.Ends);
                return new PersonalSession(entry.Session, organizations[entry.Session.OrganizationId], entry.Teaching, clash);
            })
            .OrderBy(p => p.Session.Day.WeekIndex()).ThenBy(p => p.Session.Starts)
            .ToList();
    }

    // ---- Helpers ----

    private static ScheduleCheck? Check(ScheduleContext context, SessionInput input, int? sessionId)
    {
        CourseGroup? group = context.Group(input.GroupId);
        Classroom? room = context.Room(input.ClassroomId);
        return group == null || room == null
            ? null
            : ScheduleChecker.Check(context, group, room, input.Day, input.Starts, input.Starts.AddMinutes(group.Course!.SessionMinutes), sessionId);
    }

    private static SessionView View(ScheduleContext context, ClassSession session)
    {
        CourseGroup group = context.Group(session.GroupId)!;
        Classroom room = context.Room(session.ClassroomId)!;
        ScheduleCheck check = ScheduleChecker.Check(context, group, room, session.Day, session.Starts, session.Ends, session.Id);
        // "Already has its sessions" only matters when adding; here the extra session itself is the problem.
        int placed = context.Sessions.Count(s => s.GroupId == group.Id);
        var warnings = check.Warnings.ToList();
        if (placed > group.Course!.SessionsPerWeek)
        {
            warnings.Add(Phrase.Of("Check.TooMany", PhraseArg.Name(group.Name), PhraseArg.Number(placed), PhraseArg.Name(group.Course.Name),
                PhraseArg.Number(group.Course.SessionsPerWeek)));
        }
        return new SessionView(session, group, room, check.Problems, warnings);
    }

    // words: the notice in a language, given the school's name (worded for each person, Greek step 6).
    private Task NotifyAsync(ScheduleContext context, CourseGroup group, Func<string, CultureInfo, string> words)
    {
        var people = group.Enrolments.Select(e => e.StudentId).ToList();
        if (group.TeacherId != null)
        {
            people.Add(group.TeacherId);
        }
        return notifications.AddAsync(people, context.Organization.Id, NotificationKind.ClassChanged,
            Wording.Of(c => words(context.Organization.Name, c)), "/schedule");
    }

    // The admin's own language: the request's.
    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    // "Saved with a note": the warnings, worded now for the admin who saved. Nothing of them is stored: the class's page
    // works them out again, in its reader's language, each time it's opened.
    private ServiceResult Saved(string message, ScheduleCheck check, int? createdId = null) =>
        ServiceResult.Ok(check.Warnings.Count == 0 ? message : T["Session.Note", message, Words(check.Warnings)], createdId);

    // A clash or a rule broken: every problem, worded for the admin, as one refusal of the whole form.
    private ServiceResult Refused(ScheduleCheck check) => ServiceResult.Fail(Words(check.Problems));

    private static string Words(IEnumerable<Phrase> phrases) => string.Join(" ", phrases.Select(p => p.Words(Culture)));

    private string Cancelled(int count) => count > 0 ? T.Plural("Session.CheckInsCancelled", count) : "";

    public async Task<ScheduleContext> LoadContextAsync(int organizationId)
    {
        Organization organization = await db.Organizations.AsNoTracking().FirstAsync(o => o.Id == organizationId);
        OrganizationRules rules = await rulesService.GetAsync(organizationId);
        var rooms = await db.Classrooms.AsNoTracking().Where(r => r.OrganizationId == organizationId).ToListAsync();
        var groups = await db.CourseGroups.AsNoTracking().AsSplitQuery().Where(g => g.OrganizationId == organizationId)
            .Include(g => g.Course).Include(g => g.Teacher)
            .Include(g => g.Enrolments).ThenInclude(e => e.Student)
            .ToListAsync();
        var sessions = await db.ClassSessions.AsNoTracking().Where(s => s.OrganizationId == organizationId).ToListAsync();
        var availability = await db.TeacherAvailability.AsNoTracking().Where(a => a.OrganizationId == organizationId).ToListAsync();

        var teacherIds = groups.Where(g => g.TeacherId != null).Select(g => g.TeacherId!).Distinct().ToList();
        var people = groups.SelectMany(g => g.Enrolments.Select(e => e.StudentId)).Concat(teacherIds).Distinct().ToList();

        // Everyone who teaches or studies here: a student here may teach somewhere else (QA, S1).
        var taughtElsewhere = await db.ClassSessions.AsNoTracking().Include(s => s.Group)
            .Where(s => s.OrganizationId != organizationId && s.Group!.TeacherId != null && people.Contains(s.Group.TeacherId))
            .ToListAsync();
        // A join rather than SelectMany over the navigation: SQLite (the tests) can't translate that (SQL APPLY).
        var attendedElsewhere = (await (
                from e in db.Enrolments.AsNoTracking()
                where e.OrganizationId != organizationId && people.Contains(e.StudentId)
                join s in db.ClassSessions.AsNoTracking() on e.GroupId equals s.GroupId
                select new { e.StudentId, Session = s }).ToListAsync())
            .Select(a => (a.StudentId, a.Session)).ToList();

        var otherIds = taughtElsewhere.Select(s => s.OrganizationId).Concat(attendedElsewhere.Select(a => a.Session.OrganizationId)).Distinct().ToList();
        var otherRules = await db.OrganizationRules.AsNoTracking().Where(r => otherIds.Contains(r.OrganizationId))
            .ToDictionaryAsync(r => r.OrganizationId);

        return new ScheduleContext
        {
            Organization = organization, Rules = rules, Rooms = rooms, Groups = groups, Sessions = sessions,
            Availability = availability, TaughtElsewhere = taughtElsewhere, AttendedElsewhere = attendedElsewhere, OtherRules = otherRules,
        };
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private ServiceResult NotFound() => ServiceResult.Fail(T["Session.ChooseGroupAndRoom"]);
    private ServiceResult SessionNotFound() => ServiceResult.Fail(T["Session.NotFound"]);
}
