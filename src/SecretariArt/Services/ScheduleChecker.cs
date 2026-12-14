using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

// Everything the conflict checks need about one organisation's timetable, loaded once (ScheduleService.LoadAsync)
// so a page can check every session, or try hundreds of slots for suggestions, without more queries.
public class ScheduleContext
{
    public required Organization Organization { get; init; }
    public required OrganizationRules Rules { get; init; }
    public required IReadOnlyList<Classroom> Rooms { get; init; }

    // With Course, Teacher and Enrolments (with Student).
    public required IReadOnlyList<CourseGroup> Groups { get; init; }
    public required IReadOnlyList<ClassSession> Sessions { get; init; }
    public required IReadOnlyList<TeacherAvailability> Availability { get; init; }

    // Other organisations' sessions of the same people: taught or attended by anyone who teaches or studies here.
    // Only counted when the terms overlap (OtherRules).
    public required IReadOnlyList<ClassSession> TaughtElsewhere { get; init; }
    public required IReadOnlyList<(string StudentId, ClassSession Session)> AttendedElsewhere { get; init; }
    public required IReadOnlyDictionary<int, OrganizationRules> OtherRules { get; init; }

    public CourseGroup? Group(int id) => Groups.FirstOrDefault(g => g.Id == id);
    public Classroom? Room(int id) => Rooms.FirstOrDefault(r => r.Id == id);

    // Teaching elsewhere only clashes if both organisations are teaching in the same weeks.
    public bool SameWeeks(int otherOrganizationId) =>
        ScheduleChecker.TermsOverlap(Rules, OtherRules.GetValueOrDefault(otherOrganizationId));

    // The same organisation with a different timetable: to check a draft as if it were in place.
    public ScheduleContext WithSessions(IReadOnlyList<ClassSession> sessions) => new()
    {
        Organization = Organization, Rules = Rules, Rooms = Rooms, Groups = Groups, Sessions = sessions, Availability = Availability,
        TaughtElsewhere = TaughtElsewhere, AttendedElsewhere = AttendedElsewhere, OtherRules = OtherRules,
    };
}

// Problems and warnings are phrases (a key and its facts), worded when shown, in the reader's language (Greek step 5).
public record ScheduleCheck(TimeOnly Ends, IReadOnlyList<Phrase> Problems, IReadOnlyList<Phrase> Warnings)
{
    public bool Allowed => Problems.Count == 0;
}

// The rules of a timetable. Problems stop a session being saved; warnings are saved but shown, because the admin may
// know better (e.g. a teacher who hasn't posted availability yet but agreed by phone).
// Each is a phrase of ScheduleText ("Check.*") holding the facts the English always gave, so a class at another school
// is still named only by its time, never its course or school, in either language.
public static class ScheduleChecker
{
    public static ScheduleCheck Check(ScheduleContext context, CourseGroup group, Classroom room,
        DayOfWeek day, TimeOnly starts, TimeOnly ends, int? exceptSessionId)
    {
        var problems = new List<Phrase>();
        var warnings = new List<Phrase>();
        Course course = group.Course!;
        OrganizationRules rules = context.Rules;
        var others = context.Sessions.Where(s => s.Id != exceptSessionId).ToList();

        // ---- Rules ----
        if (!rules.TeachingDays.HasFlag(day.ToTeachingDay()))
        {
            problems.Add(Phrase.Of("Check.NotTeachingDay", PhraseArg.Name(context.Organization.Name), PhraseArg.Day(day)));
        }
        if (ends <= starts || starts < rules.DayStarts || ends > rules.DayEnds)
        {
            problems.Add(Phrase.Of("Check.OutsideDay", PhraseArg.Time(rules.DayStarts), PhraseArg.Time(rules.DayEnds), PhraseArg.Time(ends)));
        }
        else if ((starts.ToTimeSpan() - rules.DayStarts.ToTimeSpan()).TotalMinutes % rules.SlotMinutes != 0)
        {
            problems.Add(Phrase.Of("Check.OffSlot", PhraseArg.Number(rules.SlotMinutes), PhraseArg.Time(rules.DayStarts)));
        }

        // ---- Room ----
        RoomFeatures missing = course.RequiredFeatures & ~room.Features;
        if (missing != RoomFeatures.None)
        {
            problems.Add(Phrase.Of("Check.RoomMissing", PhraseArg.Name(room.Name), PhraseArg.Features(missing), PhraseArg.Name(course.Name)));
        }
        // Per-class courses: check-ins never exceed the room (BookingService), so only the places matter.
        if (room.Capacity < group.Enrolments.Count && course.Pricing != CoursePricing.PerClass)
        {
            problems.Add(Phrase.Of("Check.RoomTooSmall", PhraseArg.Name(room.Name), PhraseArg.Number(room.Capacity), PhraseArg.Name(group.Name),
                PhraseArg.Count("Check.Enrolled", group.Enrolments.Count)));
        }
        else if (room.Capacity < group.Capacity)
        {
            warnings.Add(Phrase.Of("Check.RoomFewerPlaces", PhraseArg.Name(room.Name), PhraseArg.Number(room.Capacity),
                PhraseArg.Count("Check.Places", group.Capacity)));
        }

        int gap = rules.BreakBetweenSessionsMinutes;
        foreach (ClassSession other in others.Where(s => s.ClassroomId == room.Id && s.Overlaps(day, starts, ends, gap)))
        {
            bool onlyTheGap = !other.Overlaps(day, starts, ends);
            problems.Add(onlyTheGap
                ? Phrase.Of(RoomTakenGap, PhraseArg.Name(room.Name), PhraseArg.Of(Describe(context, other)), PhraseArg.Count("Check.Minutes", gap))
                : Phrase.Of(RoomTaken, PhraseArg.Name(room.Name), PhraseArg.Of(Describe(context, other))));
        }

        // ---- The group itself ----
        if (others.Any(s => s.GroupId == group.Id && s.Overlaps(day, starts, ends)))
        {
            problems.Add(Phrase.Of(GroupMeets, PhraseArg.Name(group.Name), PhraseArg.Name(course.Name)));
        }

        // ---- Teacher ----
        ApplicationUser? teacher = group.Teacher;
        if (teacher == null)
        {
            warnings.Add(Phrase.Of("Check.NoTeacher", PhraseArg.Name(group.Name)));
        }
        else
        {
            foreach (ClassSession other in others.Where(s => s.GroupId != group.Id && context.Group(s.GroupId)?.TeacherId == teacher.Id &&
                                                             s.Overlaps(day, starts, ends)))
            {
                problems.Add(Phrase.Of(TeacherTeaches, PhraseArg.Name(teacher.FullName), PhraseArg.Of(Describe(context, other))));
            }
            // The other class's own time: that's the one the admin can't see from here (QA, S8).
            if (context.TaughtElsewhere.FirstOrDefault(s => s.Group!.TeacherId == teacher.Id && s.Overlaps(day, starts, ends) &&
                                                            context.SameWeeks(s.OrganizationId)) is ClassSession elsewhere)
            {
                problems.Add(Phrase.Of(TeacherElsewhere, PhraseArg.Name(teacher.FullName), PhraseArg.When(elsewhere.Day, elsewhere.Starts, elsewhere.Ends)));
            }

            bool studiesThen =
                context.AttendedElsewhere.Any(a => a.StudentId == teacher.Id && a.Session.Overlaps(day, starts, ends) && context.SameWeeks(a.Session.OrganizationId)) ||
                others.Any(s => s.Overlaps(day, starts, ends) && context.Group(s.GroupId)!.Enrolments.Any(e => e.StudentId == teacher.Id));
            if (studiesThen)
            {
                warnings.Add(Phrase.Of("Check.TeacherStudies", PhraseArg.Name(teacher.FullName)));
            }

            var posted = context.Availability.Where(a => a.TeacherId == teacher.Id).ToList();
            if (posted.Count == 0)
            {
                warnings.Add(Phrase.Of("Check.NoAvailability", PhraseArg.Name(teacher.FullName)));
            }
            else if (!posted.Any(a => a.Covers(day, starts, ends)))
            {
                warnings.Add(Phrase.Of("Check.OutsideAvailability", PhraseArg.Name(teacher.FullName)));
            }

            if (rules.MaxTeachingHoursPerDay is int maxHours)
            {
                double minutes = (ends - starts).TotalMinutes + others
                    .Where(s => s.Day == day && context.Group(s.GroupId)?.TeacherId == teacher.Id)
                    .Sum(s => (s.Ends - s.Starts).TotalMinutes);
                if (minutes > maxHours * 60)
                {
                    warnings.Add(Phrase.Of("Check.TeacherHours", PhraseArg.Name(teacher.FullName), PhraseArg.Minutes((int)minutes), PhraseArg.Day(day),
                        PhraseArg.Number(maxHours)));
                }
            }
        }

        // ---- Students ----
        var students = group.Enrolments.ToDictionary(e => e.StudentId, e => e.Student);
        var clashing = others
            .Where(s => s.GroupId != group.Id && s.Overlaps(day, starts, ends))
            .SelectMany(s => context.Group(s.GroupId)!.Enrolments.Where(e => students.ContainsKey(e.StudentId))
                .Select(e => (Student: students[e.StudentId], Session: s)))
            .ToList();
        if (clashing.Count > 0)
        {
            // A student whose account wasn't loaded is "a student" ("ένα άτομο"), worded with the rest in the reader's language.
            var names = clashing.Select(c => c.Student?.FullName).Distinct().ToList();
            PhraseArg who = PhraseArg.Names(names);
            problems.Add(Phrase.Of(names.Count == 1 ? StudentAlsoTakes : StudentsAlsoTake, who, PhraseArg.Of(Describe(context, clashing[0].Session))));
        }

        // Busy elsewhere either way: a class they take there, or one they teach there.
        int busyElsewhere = context.AttendedElsewhere
            .Where(a => students.ContainsKey(a.StudentId) && a.Session.Overlaps(day, starts, ends) && context.SameWeeks(a.Session.OrganizationId))
            .Select(a => a.StudentId)
            .Concat(context.TaughtElsewhere
                .Where(s => students.ContainsKey(s.Group!.TeacherId!) && s.Overlaps(day, starts, ends) && context.SameWeeks(s.OrganizationId))
                .Select(s => s.Group!.TeacherId!))
            .Distinct().Count();
        if (busyElsewhere > 0)
        {
            warnings.Add(Phrase.Plural("Check.BusyElsewhere", busyElsewhere));
        }

        // ---- Completeness ----
        int placed = others.Count(s => s.GroupId == group.Id);
        if (exceptSessionId == null && placed >= course.SessionsPerWeek)
        {
            warnings.Add(Phrase.Of("Check.GroupComplete", PhraseArg.Name(group.Name), PhraseArg.Count("Check.Sessions", course.SessionsPerWeek)));
        }
        if ((int)(ends - starts).TotalMinutes != course.SessionMinutes)
        {
            warnings.Add(Phrase.Of("Check.Length", PhraseArg.Minutes((int)(ends - starts).TotalMinutes), PhraseArg.Name(course.Name),
                PhraseArg.Minutes(course.SessionMinutes)));
        }

        return new ScheduleCheck(ends, problems, warnings);
    }

    // The problems' keys the generator sorts its reasons by (TimetableGenerator.Blocked).
    public const string RoomTaken = "Check.RoomTaken", RoomTakenGap = "Check.RoomTaken.Gap", GroupMeets = "Check.GroupMeets",
        TeacherTeaches = "Check.TeacherTeaches", TeacherElsewhere = "Check.TeacherElsewhere",
        StudentAlsoTakes = "Check.StudentAlsoTakes", StudentsAlsoTake = "Check.StudentsAlsoTake";

    public static bool TermsOverlap(OrganizationRules? a, OrganizationRules? b) =>
        a?.TermStarts is not DateOnly aStarts || a.TermEnds is not DateOnly aEnds ||
        b?.TermStarts is not DateOnly bStarts || b.TermEnds is not DateOnly bEnds ||
        (aStarts <= bEnds && bStarts <= aEnds);

    // "Acting I (group A) on Tuesday 18:00–19:30" / "Acting I (τμήμα A), Τρίτη 18:00–19:30".
    public static Phrase Describe(ScheduleContext context, ClassSession session) =>
        Phrase.Of("Check.Session", PhraseArg.Group(context.Group(session.GroupId)), PhraseArg.When(session.Day, session.Starts, session.Ends));
}
