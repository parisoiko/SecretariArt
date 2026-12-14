using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using SecretariArt.Client.Text;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

// A class in the draft, with what the checks say about it if the draft were in place.
// Problems and warnings are phrases, worded by the page in its reader's language (Greek step 5).
public record DraftClass(ClassSession Session, CourseGroup Group, Classroom Room, bool IsNew, IReadOnlyList<Phrase> Problems, IReadOnlyList<Phrase> Warnings);

// Why: the stored phrase, or (a draft made before Greek step 5) the stored English, OldReason.
public record DraftGapView(CourseGroup Group, int Missing, Phrase? Reason, string OldReason);

// The draft as the admin sees it: every class of the week it would give (kept and new), what it couldn't place, and
// whether it still fits the timetable as it is now.
public record DraftView(ScheduleDraft Draft, ScheduleContext Context, IReadOnlyList<DraftClass> Classes, IReadOnlyList<DraftGapView> Gaps,
    IReadOnlyList<Phrase> OutOfDate)
{
    // Start over only: check-ins to today's classes that using the draft would cancel, shown before choosing (QA, G2).
    public int CheckInsCancelled { get; init; }
    public int CurrentCount { get; init; }

    public int NewCount => Classes.Count(c => c.IsNew);
    public int Needed => Context.Groups.Sum(g => g.Course!.SessionsPerWeek);
    public bool CanUse => OutOfDate.Count == 0 && NewCount > 0;
}

public interface ITimetableDraftService
{
    Task<ServiceResult> GenerateAsync(int organizationId, GenerationMode mode, string userId, CancellationToken cancellationToken = default);
    Task<DraftView?> GetAsync(int organizationId);
    Task<bool> ExistsAsync(int organizationId);
    Task<ServiceResult> UseAsync(int organizationId);
    Task<ServiceResult> DiscardAsync(int organizationId);
}

public class TimetableDraftService(
    SecretariArtDbContext db, IScheduleService schedule, INotificationService notifications, TimeProvider clock, IConfiguration configuration,
    GenerationSlots slots, IStringLocalizer<ScheduleText> T)
    : ITimetableDraftService
{
    // Long enough for a school's week; the solver stops sooner when it has proved its answer is the best.
    private TimeSpan TimeLimit => TimeSpan.FromSeconds(configuration.GetValue("Generation:TimeLimitSeconds", 20.0));

    public async Task<ServiceResult> GenerateAsync(int organizationId, GenerationMode mode, string userId, CancellationToken cancellationToken = default)
    {
        ScheduleContext context = await schedule.LoadContextAsync(organizationId);
        if (context.Groups.Count == 0)
        {
            return ServiceResult.Fail(T["Draft.NoGroups"]);
        }
        if (context.Rooms.Count == 0)
        {
            return ServiceResult.Fail(T["Draft.NoRooms"]);
        }
        if (mode == GenerationMode.FillGaps && context.Groups.All(g => context.Sessions.Count(s => s.GroupId == g.Id) >= g.Course!.SessionsPerWeek))
        {
            return ServiceResult.Fail(T["Draft.AllPlaced"]);
        }

        // Only a few runs at a time across the whole server (GenerationSlots); the rest wait their turn briefly.
        if (!await slots.WaitAsync(cancellationToken))
        {
            return ServiceResult.Fail(T["Draft.Busy"]);
        }
        TimetablePlan plan;
        try
        {
            // CPU work for a few seconds: off the request thread, so the server keeps answering others meanwhile.
            plan = await Task.Run(() => TimetableGenerator.Plan(context, mode, TimeLimit, cancellationToken), cancellationToken);
        }
        finally
        {
            slots.Release();
        }

        await db.ScheduleDrafts.Where(d => d.OrganizationId == organizationId).ExecuteDeleteAsync();
        var draft = new ScheduleDraft
        {
            OrganizationId = organizationId, Mode = mode, CreatedById = userId, CreatedAt = clock.GetUtcNow().UtcDateTime,
            Optimal = plan.Optimal, Milliseconds = plan.Milliseconds,
            Sessions = plan.Sessions.Select(p => new DraftSession
            {
                GroupId = p.GroupId, ClassroomId = p.ClassroomId, Day = p.Day, Starts = p.Starts, Ends = p.Ends,
                GroupLabel = Label(context.Group(p.GroupId)),
            }).ToList(),
            Gaps = plan.Gaps.Select(g => new DraftGap
            {
                GroupId = g.GroupId, Missing = g.Missing, Wording = g.Reason.ToJson(),
            }).ToList(),
        };
        db.ScheduleDrafts.Add(draft);
        await db.SaveChangesAsync();

        int missing = plan.Gaps.Sum(g => g.Missing);
        string seconds = (plan.Milliseconds / 1000.0).ToString("0.#", CultureInfo.CurrentCulture);
        return ServiceResult.Ok(T.Plural("Draft.Ready", plan.Sessions.Count, seconds) +
            (missing > 0 ? T.Plural("Draft.Ready.Missing", missing) : T["Draft.Ready.End"]) + T["Draft.Ready.NothingYet"]);
    }

    public Task<bool> ExistsAsync(int organizationId) => db.ScheduleDrafts.AnyAsync(d => d.OrganizationId == organizationId);

    public async Task<DraftView?> GetAsync(int organizationId)
    {
        ScheduleDraft? draft = await db.ScheduleDrafts.AsNoTracking().Include(d => d.Sessions).Include(d => d.Gaps)
            .FirstOrDefaultAsync(d => d.OrganizationId == organizationId);
        if (draft == null)
        {
            return null;
        }
        ScheduleContext context = await schedule.LoadContextAsync(organizationId);
        return View(draft, context) with
        {
            CurrentCount = context.Sessions.Count,
            CheckInsCancelled = draft.Mode == GenerationMode.StartOver ? await UpcomingCheckInsAsync(context) : 0,
        };
    }

    // Puts the draft in the timetable, after checking it against the timetable as it is now: anything changed since
    // (a class added by hand, a room or group deleted, new enrolments) that makes it break a rule stops it.
    public async Task<ServiceResult> UseAsync(int organizationId)
    {
        ScheduleDraft? draft = await db.ScheduleDrafts.Include(d => d.Sessions)
            .FirstOrDefaultAsync(d => d.OrganizationId == organizationId);
        if (draft == null)
        {
            return ServiceResult.Fail(T["Draft.NoneToUse"]);
        }
        ScheduleContext context = await schedule.LoadContextAsync(organizationId);
        DraftView view = View(draft, context);
        if (view.OutOfDate.Count > 0)
        {
            return ServiceResult.Fail(T["Draft.OutOfDate", string.Join(" ", view.OutOfDate.Take(3).Select(p => p.Words(CultureInfo.CurrentUICulture)))]);
        }
        if (view.NewCount == 0)
        {
            return ServiceResult.Fail(T["Draft.NothingToAdd"]);
        }

        DateTime now = clock.GetUtcNow().UtcDateTime;
        var before = await db.ClassSessions.Where(s => s.OrganizationId == organizationId).ToListAsync();
        int cancelled = 0;
        if (draft.Mode == GenerationMode.StartOver)
        {
            // Upcoming check-ins were for classes that are going: cancelled, and the students told. Past ones stay.
            cancelled = await BookingService.CancelUpcomingAsync(db, notifications, clock, before.Select(s => s.Id).ToList(),
                Wording.Of(c => ResourceText.Get<NotificationsText>("Notice.Why.TimetableRebuilt", c)));
            db.ClassSessions.RemoveRange(before);
        }
        var added = draft.Sessions.Select(s => new ClassSession
        {
            OrganizationId = organizationId, GroupId = s.GroupId, ClassroomId = s.ClassroomId, Day = s.Day,
            Starts = s.Starts, Ends = s.Ends, UpdatedAt = now,
        }).ToList();
        db.ClassSessions.AddRange(added);
        db.ScheduleDrafts.Remove(draft);
        await NotifyPeopleAsync(context, draft.Mode, before, added);
        await db.SaveChangesAsync();

        // Worded for the admin who pressed (their request's language); the notices above in each person's (Greek step 6).
        return ServiceResult.Ok(draft.Mode == GenerationMode.StartOver
            ? (before.Count == 0 ? T.Plural("Draft.Used.First", added.Count) : T.Plural("Draft.Used.Replaced", added.Count, before.Count)) +
              (cancelled > 0 ? T.Plural("Draft.Used.Cancelled", cancelled) : "")
            : T.Plural("Draft.Used.Added", added.Count));
    }

    public async Task<ServiceResult> DiscardAsync(int organizationId)
    {
        int deleted = await db.ScheduleDrafts.Where(d => d.OrganizationId == organizationId).ExecuteDeleteAsync();
        return deleted == 0 ? ServiceResult.Fail(T["Draft.NoneToDiscard"]) : ServiceResult.Ok(T["Draft.Discarded"]);
    }

    // ---- Helpers ----

    // The week the draft would give, each class checked as if the draft were in place. Draft classes get negative ids
    // so the checks can tell them apart from the real ones.
    private static DraftView View(ScheduleDraft draft, ScheduleContext context)
    {
        var kept = draft.Mode == GenerationMode.FillGaps ? context.Sessions.ToList() : [];
        var outOfDate = new List<Phrase>();
        var planned = new List<ClassSession>();
        foreach (var gone in draft.Sessions.Where(s => context.Group(s.GroupId) == null).GroupBy(s => s.GroupId))
        {
            int count = gone.Count();
            string label = gone.First().GroupLabel;
            outOfDate.Add(label.Length > 0
                ? Phrase.Plural("Draft.GroupGone", count, PhraseArg.Name(label))
                // Drafts made before groups' names were stored.
                : Phrase.Plural("Draft.GroupGoneUnnamed", count));
        }
        foreach (var room in draft.Sessions.Where(s => context.Group(s.GroupId) != null && context.Room(s.ClassroomId) == null).GroupBy(s => s.ClassroomId))
        {
            var group = context.Group(room.First().GroupId)!;
            outOfDate.Add(Phrase.Of("Draft.RoomGone", PhraseArg.Group(group)));
        }
        foreach (DraftSession s in draft.Sessions)
        {
            if (context.Group(s.GroupId) == null || context.Room(s.ClassroomId) == null)
            {
                continue;
            }
            planned.Add(new ClassSession
            {
                Id = -s.Id, OrganizationId = draft.OrganizationId, GroupId = s.GroupId, ClassroomId = s.ClassroomId,
                Day = s.Day, Starts = s.Starts, Ends = s.Ends,
            });
        }

        ScheduleContext proposed = context.WithSessions(kept.Concat(planned).ToList());
        var classes = new List<DraftClass>();
        foreach (ClassSession session in kept.Concat(planned))
        {
            CourseGroup group = proposed.Group(session.GroupId)!;
            Classroom room = proposed.Room(session.ClassroomId)!;
            ScheduleCheck check = ScheduleChecker.Check(proposed, group, room, session.Day, session.Starts, session.Ends, session.Id);
            bool isNew = session.Id < 0;
            classes.Add(new DraftClass(session, group, room, isNew, check.Problems, check.Warnings));
            // Kept classes may already have problems of their own (they're flagged on the Schedule tab); only a new
            // class breaking a rule means the draft is out of date.
            if (isNew && check.Problems.Count > 0)
            {
                outOfDate.Add(Phrase.Of("Draft.NewClassBreaks", PhraseArg.Group(group), PhraseArg.Day(session.Day), PhraseArg.Time(session.Starts),
                    PhraseArg.Of(check.Problems[0])));
            }
        }

        var gaps = draft.Gaps.Select(g => (Gap: g, Group: context.Group(g.GroupId)))
            .Where(x => x.Group != null)
            .Select(x => new DraftGapView(x.Group!, x.Gap.Missing, x.Gap.Why(), x.Gap.Reason)).ToList();
        return new DraftView(draft, context,
            classes.OrderBy(c => c.Session.Day.WeekIndex()).ThenBy(c => c.Session.Starts).ToList(),
            gaps, outOfDate.DistinctBy(p => p.ToJson()).ToList());
    }

    // A group by its names as typed ("Acting I · A"), stored with the draft for a refusal to name it if it's deleted:
    // nothing in it to translate.
    private static string Label(CourseGroup? group) => group == null ? "" : $"{group.Course?.Name} · {group.Name}";

    // Check-ins to today's classes still to come: what using a Start over draft would cancel.
    private async Task<int> UpcomingCheckInsAsync(ScheduleContext context)
    {
        DateTime now = clock.SchoolNow();
        DateOnly today = DateOnly.FromDateTime(now);
        var ids = context.Sessions.Select(s => s.Id).ToList();
        var starts = context.Sessions.ToDictionary(s => s.Id, s => s.Starts);
        var upcoming = await db.Bookings.AsNoTracking()
            .Where(b => b.SessionId != null && ids.Contains(b.SessionId.Value) && b.CancelledAt == null && b.Date >= today)
            .Select(b => new { b.Date, SessionId = b.SessionId!.Value }).ToListAsync();
        return upcoming.Count(b => b.Date.ToDateTime(starts[b.SessionId]) > now);
    }

    // One notification per person, listing their classes in the new week (or the new ones, when filling gaps), rather
    // than one per class.
    private async Task NotifyPeopleAsync(ScheduleContext context, GenerationMode mode, IReadOnlyList<ClassSession> before, IReadOnlyList<ClassSession> added)
    {
        var touchedGroups = added.Select(s => s.GroupId)
            .Concat(mode == GenerationMode.StartOver ? before.Select(s => s.GroupId) : []).ToHashSet();
        var byPerson = new Dictionary<string, List<ClassSession>>();
        foreach (CourseGroup group in context.Groups.Where(g => touchedGroups.Contains(g.Id)))
        {
            // Distinct: someone who both teaches and studies in the group gets its classes once.
            var people = group.Enrolments.Select(e => e.StudentId).Append(group.TeacherId).OfType<string>().Distinct();
            foreach (string person in people)
            {
                if (!byPerson.TryGetValue(person, out var list))
                {
                    byPerson[person] = list = [];
                }
                list.AddRange(added.Where(s => s.GroupId == group.Id));
            }
        }

        string organization = context.Organization.Name;
        var notices = new List<PersonalNotice>();
        foreach (var (person, classes) in byPerson)
        {
            var ordered = classes.OrderBy(s => s.Day.WeekIndex()).ThenBy(s => s.Starts).ToList();
            bool firstTimetable = before.Count == 0;
            notices.Add(new PersonalNotice(person, Wording.Of(c => DisplayNames.Truncate(DraftNotice(context, organization, mode, firstTimetable, ordered, c),
                TextLimits.Long))));
        }
        // One batch: the people, their roles and the school are read once, however many are told.
        await notifications.AddEachAsync(context.Organization.Id, NotificationKind.ClassChanged, "/schedule", notices);
    }

    // One person's notice of the timetable used, in their language (Greek step 6). Like the single-class notices:
    // course and group, day, time and room (QA, G3); three named, the rest on their Schedule.
    private static string DraftNotice(
        ScheduleContext context, string organization, GenerationMode mode, bool firstTimetable, IReadOnlyList<ClassSession> classes, CultureInfo c)
    {
        var described = classes
            .Select(s => ResourceText.Format<NotificationsText>("Notice.Draft.Class", c, context.Group(s.GroupId)!.Title(c), s.When(c),
                context.Room(s.ClassroomId)?.Name))
            .ToList();
        // Greek has commas inside each class and ";" is its question mark: its items are set apart by "·".
        string separator = Languages.Of(c) == Languages.Greek ? "· " : "; ";
        string named = string.Join(separator, described.Take(3));
        string list = described.Count == 0 ? ""
            : described.Count > 3 ? ResourceText.Format<NotificationsText>("Notice.Draft.More", c, named, described.Count - 3)
            : ResourceText.Format<NotificationsText>("Notice.Draft.End", c, named);
        return mode == GenerationMode.StartOver
            ? described.Count == 0
                ? ResourceText.Format<NotificationsText>("Notice.Draft.Off", c, organization)
                : firstTimetable
                    ? ResourceText.Format<NotificationsText>("Notice.Draft.Ready", c, organization, list)
                    : ResourceText.Format<NotificationsText>("Notice.Draft.Rebuilt", c, organization, list)
            : described.Count == 1
                ? ResourceText.Format<NotificationsText>("Notice.Draft.NewOne", c, organization, list)
                : ResourceText.Format<NotificationsText>("Notice.Draft.NewMany", c, organization, list);
    }
}
