using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using SecretariArt.Client.Text;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

public record RulesInput(
    TeachingDays TeachingDays, TimeOnly DayStarts, TimeOnly DayEnds, int SlotMinutes,
    int MinSessionMinutes, int MaxSessionMinutes, int MinSessionsPerWeek, int MaxSessionsPerWeek,
    int BreakBetweenSessionsMinutes, int? MaxTeachingHoursPerDay, DateOnly? TermStarts, DateOnly? TermEnds);

public interface IRulesService
{
    // The saved rules, or the defaults (not yet saved) for an organisation that hasn't set any.
    Task<OrganizationRules> GetAsync(int organizationId);
    Task<bool> HasSavedAsync(int organizationId);
    Task<ServiceResult> SaveAsync(int organizationId, RulesInput input);
}

// Its answers are worded in the language of the admin saving (Greek step 4).
public class RulesService(SecretariArtDbContext db, TimeProvider clock, IStringLocalizer<AdminText> T) : IRulesService
{
    public async Task<OrganizationRules> GetAsync(int organizationId) =>
        await db.OrganizationRules.AsNoTracking().FirstOrDefaultAsync(r => r.OrganizationId == organizationId)
        ?? new OrganizationRules { OrganizationId = organizationId };

    public Task<bool> HasSavedAsync(int organizationId) =>
        db.OrganizationRules.AnyAsync(r => r.OrganizationId == organizationId);

    public async Task<ServiceResult> SaveAsync(int organizationId, RulesInput input)
    {
        if (Validate(input) is ServiceResult refused)
        {
            return refused;
        }

        OrganizationRules? rules = await db.OrganizationRules.FirstOrDefaultAsync(r => r.OrganizationId == organizationId);
        if (rules == null)
        {
            rules = new OrganizationRules { OrganizationId = organizationId };
            db.OrganizationRules.Add(rules);
        }

        rules.TeachingDays = input.TeachingDays;
        rules.DayStarts = input.DayStarts;
        rules.DayEnds = input.DayEnds;
        rules.SlotMinutes = input.SlotMinutes;
        rules.MinSessionMinutes = input.MinSessionMinutes;
        rules.MaxSessionMinutes = input.MaxSessionMinutes;
        rules.MinSessionsPerWeek = input.MinSessionsPerWeek;
        rules.MaxSessionsPerWeek = input.MaxSessionsPerWeek;
        rules.BreakBetweenSessionsMinutes = input.BreakBetweenSessionsMinutes;
        rules.MaxTeachingHoursPerDay = input.MaxTeachingHoursPerDay;
        rules.TermStarts = input.TermStarts;
        rules.TermEnds = input.TermEnds;
        rules.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync();

        // Saving is allowed even if existing courses no longer fit (the admin may be tightening the rules on
        // purpose), but they must hear about it: the courses page flags each one.
        var courses = await db.Courses.AsNoTracking().Where(c => c.OrganizationId == organizationId).ToListAsync();
        var misfits = courses.Where(c => CourseRules.Problems(c.SessionMinutes, c.SessionsPerWeek, rules).Any())
            .Select(c => c.Name).ToList();
        return ServiceResult.Ok(misfits.Count == 0
            ? T["Rules.Saved"]
            : T.Plural("Rules.Saved.Misfits", misfits.Count, string.Join(", ", misfits)));
    }

    // Each refusal names the field it's about, as the form's own checks do (RulesViewModel.Validate): a comparison is
    // put on the field that's second in the form (the day's end, the longest session).
    private ServiceResult? Validate(RulesInput input)
    {
        if (input.TeachingDays == TeachingDays.None)
        {
            return ServiceResult.Fail(T["Rules.Refused.Days"], nameof(RulesInput.TeachingDays));
        }
        if (input.DayEnds <= input.DayStarts)
        {
            return ServiceResult.Fail(T["Rules.Refused.DayEnds"], nameof(RulesInput.DayEnds));
        }
        if (!OrganizationRulesDefaults.SlotChoices.Contains(input.SlotMinutes))
        {
            return ServiceResult.Fail(T["Rules.Refused.Slot"], nameof(RulesInput.SlotMinutes));
        }
        if (input.MinSessionMinutes > input.MaxSessionMinutes)
        {
            return ServiceResult.Fail(T["Rules.Refused.Shortest"], nameof(RulesInput.MaxSessionMinutes));
        }
        if (input.MinSessionMinutes % input.SlotMinutes != 0 || input.MaxSessionMinutes % input.SlotMinutes != 0)
        {
            return ServiceResult.Fail(T["Rules.Refused.Multiple", input.SlotMinutes],
                input.MinSessionMinutes % input.SlotMinutes != 0 ? nameof(RulesInput.MinSessionMinutes) : nameof(RulesInput.MaxSessionMinutes));
        }
        if (input.MaxSessionMinutes > (input.DayEnds - input.DayStarts).TotalMinutes)
        {
            return ServiceResult.Fail(T["Rules.Refused.Fit"], nameof(RulesInput.MaxSessionMinutes));
        }
        if (input.MinSessionsPerWeek > input.MaxSessionsPerWeek)
        {
            return ServiceResult.Fail(T["Rules.Refused.PerWeek"], nameof(RulesInput.MaxSessionsPerWeek));
        }
        if (input.TermStarts is DateOnly starts && input.TermEnds is DateOnly ends && ends <= starts)
        {
            return ServiceResult.Fail(T["Rules.Refused.TermEnds"], nameof(RulesInput.TermEnds));
        }
        if (input.TermStarts.HasValue != input.TermEnds.HasValue)
        {
            return ServiceResult.Fail(T["Rules.Refused.TermBoth"],
                input.TermStarts.HasValue ? nameof(RulesInput.TermEnds) : nameof(RulesInput.TermStarts));
        }
        return null;
    }
}

// Whether a course's length and frequency fit the organisation's rules. Used when saving a course (refused, under the
// field concerned) and when listing courses after the rules changed (flagged). Worded in the culture given (the
// admin's page's); English without one.
public static class CourseRules
{
    public static IEnumerable<string> Problems(int sessionMinutes, int sessionsPerWeek, OrganizationRules rules, CultureInfo? culture = null) =>
        new[] { LengthProblem(sessionMinutes, rules, culture), FrequencyProblem(sessionsPerWeek, rules, culture) }.OfType<string>();

    public static string? LengthProblem(int sessionMinutes, OrganizationRules rules, CultureInfo? culture = null) =>
        sessionMinutes < rules.MinSessionMinutes || sessionMinutes > rules.MaxSessionMinutes
            ? ResourceText.Format<AdminText>("Course.Problem.Length", Or(culture),
                DisplayNames.Minutes(rules.MinSessionMinutes, Or(culture)), DisplayNames.Minutes(rules.MaxSessionMinutes, Or(culture)))
            : sessionMinutes % rules.SlotMinutes != 0
                ? ResourceText.Format<AdminText>("Course.Problem.Step", Or(culture), rules.SlotMinutes)
                : null;

    public static string? FrequencyProblem(int sessionsPerWeek, OrganizationRules rules, CultureInfo? culture = null) =>
        sessionsPerWeek < rules.MinSessionsPerWeek || sessionsPerWeek > rules.MaxSessionsPerWeek
            ? ResourceText.Format<AdminText>("Course.Problem.Frequency", Or(culture), rules.MinSessionsPerWeek, rules.MaxSessionsPerWeek)
            : null;

    private static CultureInfo Or(CultureInfo? culture) => culture ?? Languages.EnglishCulture;
}
