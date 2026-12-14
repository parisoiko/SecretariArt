using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

// Clashes created by changes outside the schedule editor: enrolling a student in a group whose classes overlap
// their other classes, or giving a group a teacher who already teaches at those times. Same rules as the editor
// (ScheduleChecker): within an organisation a student clash is refused; teaching twice at once is refused anywhere.
// The clash is described for the admin making the change, in the culture given (their page's; Greek step 4), and
// says no more in Greek than in English: another school's class is never named.
public static class TimetableClashes
{
    // The student's classes in this organisation that overlap the group's, ignoring the course itself (a move
    // between groups of one course replaces that course's classes). extraGroupIds: groups being added in the same
    // operation (a bundle), not saved yet.
    public static async Task<string?> ForStudentAsync(
        SecretariArtDbContext db, int organizationId, string studentId, CourseGroup group, IEnumerable<int>? extraGroupIds = null,
        CultureInfo? culture = null)
    {
        var newSessions = await SessionsOf(db, [group.Id]);
        if (newSessions.Count == 0)
        {
            return null;
        }

        var groupIds = await db.Enrolments
            .Where(e => e.OrganizationId == organizationId && e.StudentId == studentId && e.CourseId != group.CourseId)
            .Select(e => e.GroupId).ToListAsync();
        groupIds.AddRange(extraGroupIds ?? []);

        ClassSession? clash = (await SessionsOf(db, groupIds))
            .FirstOrDefault(s => newSessions.Any(n => n.Overlaps(s.Day, s.Starts, s.Ends)));
        return clash == null ? null : Describe(clash, culture);
    }

    // "Acting I (group A) on Tuesday 18:00–19:30" / "Acting I (τμήμα A), Τρίτη 18:00–19:30".
    private static string Describe(ClassSession clash, CultureInfo? culture) =>
        ResourceText.Format<AdminText>("Clash.Class", Or(culture), clash.Group!.Title(Or(culture)), clash.When(Or(culture)));

    private static CultureInfo Or(CultureInfo? culture) => culture ?? Languages.EnglishCulture;

    // Another class the teacher teaches (in any organisation, in the same weeks) at the same time as the group's.
    public static async Task<string?> ForTeacherAsync(SecretariArtDbContext db, string teacherId, CourseGroup group, CultureInfo? culture = null)
    {
        var groupSessions = await SessionsOf(db, [group.Id]);
        if (groupSessions.Count == 0)
        {
            return null;
        }

        var taught = await db.ClassSessions.AsNoTracking()
            .Include(s => s.Group).ThenInclude(g => g!.Course)
            .Where(s => s.Group!.TeacherId == teacherId && s.GroupId != group.Id)
            .ToListAsync();
        var organizationIds = taught.Select(s => s.OrganizationId).Append(group.OrganizationId).Distinct().ToList();
        var rules = await db.OrganizationRules.AsNoTracking().Where(r => organizationIds.Contains(r.OrganizationId))
            .ToDictionaryAsync(r => r.OrganizationId);

        ClassSession? clash = taught.FirstOrDefault(t => groupSessions.Any(s => s.Overlaps(t.Day, t.Starts, t.Ends)) &&
            ScheduleChecker.TermsOverlap(rules.GetValueOrDefault(group.OrganizationId), rules.GetValueOrDefault(t.OrganizationId)));
        if (clash == null)
        {
            return null;
        }
        return clash.OrganizationId == group.OrganizationId
            ? Describe(clash, culture)
            : ResourceText.Format<AdminText>("Clash.Elsewhere", Or(culture), clash.When(Or(culture)));
    }

    private static Task<List<ClassSession>> SessionsOf(SecretariArtDbContext db, IEnumerable<int> groupIds)
    {
        var ids = groupIds.Distinct().ToList();
        return db.ClassSessions.AsNoTracking().Include(s => s.Group).ThenInclude(g => g!.Course)
            .Where(s => ids.Contains(s.GroupId)).ToListAsync();
    }
}
