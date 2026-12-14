using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

public record AvailabilityInput(int OrganizationId, DayOfWeek Day, TimeOnly From, TimeOnly To);

// A teacher's own weekly availability, per organisation they teach at.
public record TeachingPlace(Organization Organization, OrganizationRules Rules, IReadOnlyList<TeacherAvailability> Slots);

public interface IAvailabilityService
{
    Task<List<TeachingPlace>> GetForTeacherAsync(string teacherId);
    Task<ServiceResult> AddAsync(string teacherId, AvailabilityInput input);
    Task<ServiceResult> RemoveAsync(string teacherId, int availabilityId);
}

// Its answers go to the teacher on their own page: worded in its language (Greek step 3).
public class AvailabilityService(
    SecretariArtDbContext db, IMembershipService memberships, IRulesService rules, IStringLocalizer<ScheduleText> T) : IAvailabilityService
{
    // The key of the refusal to someone who isn't an approved teacher there (the endpoint says it too).
    public const string NotATeacher = "Availability.NotATeacher";

    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    public async Task<List<TeachingPlace>> GetForTeacherAsync(string teacherId)
    {
        var organizations = await db.Memberships.AsNoTracking()
            .Live().Where(m => m.UserId == teacherId && m.Role == MembershipRole.Teacher)
            .Select(m => m.Organization!).OrderBy(o => o.Name).ToListAsync();
        var slots = await db.TeacherAvailability.AsNoTracking().Where(a => a.TeacherId == teacherId).ToListAsync();

        var places = new List<TeachingPlace>();
        foreach (Organization organization in organizations)
        {
            places.Add(new TeachingPlace(organization, await rules.GetAsync(organization.Id),
                slots.Where(s => s.OrganizationId == organization.Id)
                    .OrderBy(s => s.Day.WeekIndex()).ThenBy(s => s.From).ToList()));
        }
        return places;
    }

    // Overlapping or touching periods on the same day are merged, so "10–12" plus "12–14" reads as "10–14".
    public async Task<ServiceResult> AddAsync(string teacherId, AvailabilityInput input)
    {
        if (!await memberships.HasActiveRoleAsync(teacherId, input.OrganizationId, MembershipRole.Teacher))
        {
            return ServiceResult.Fail(T[NotATeacher]);
        }
        if (input.To <= input.From)
        {
            return ServiceResult.Fail(T["Availability.EndBeforeStart"], nameof(AvailabilityInput.To));
        }

        OrganizationRules organizationRules = await rules.GetAsync(input.OrganizationId);
        var sameDay = await db.TeacherAvailability
            .Where(a => a.TeacherId == teacherId && a.OrganizationId == input.OrganizationId && a.Day == input.Day)
            .ToListAsync();
        var touching = sameDay.Where(a => a.From <= input.To && input.From <= a.To).ToList();

        TimeOnly from = touching.Select(a => a.From).Append(input.From).Min();
        TimeOnly to = touching.Select(a => a.To).Append(input.To).Max();
        db.TeacherAvailability.RemoveRange(touching);
        db.TeacherAvailability.Add(new TeacherAvailability
        {
            TeacherId = teacherId, OrganizationId = input.OrganizationId, Day = input.Day, From = from, To = to,
        });
        await db.SaveChangesAsync();

        string range = DisplayNames.TimeRange(input.Day, from, to, Culture);
        string message = touching.Count > 0 ? T["Availability.Saved.Joined", range] : T["Availability.Saved", range];
        bool outside = !organizationRules.TeachingDays.HasFlag(input.Day.ToTeachingDay()) ||
                       from < organizationRules.DayStarts || to > organizationRules.DayEnds;
        return ServiceResult.Ok(outside
            ? $"{message} {T["Availability.Outside", organizationRules.TeachingDays.Display(Culture),
                organizationRules.DayStarts.ToString("HH:mm", CultureInfo.InvariantCulture), organizationRules.DayEnds.ToString("HH:mm", CultureInfo.InvariantCulture)]}"
            : message);
    }

    public async Task<ServiceResult> RemoveAsync(string teacherId, int availabilityId)
    {
        TeacherAvailability? slot = await db.TeacherAvailability.FirstOrDefaultAsync(a => a.Id == availabilityId && a.TeacherId == teacherId);
        if (slot == null)
        {
            return ServiceResult.Fail(T["Availability.SlotNotFound"]);
        }

        db.TeacherAvailability.Remove(slot);
        await db.SaveChangesAsync();
        return ServiceResult.Ok(T["Availability.Removed", DisplayNames.TimeRange(slot.Day, slot.From, slot.To, Culture)]);
    }
}
