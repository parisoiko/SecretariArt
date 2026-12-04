using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;

namespace SecretariArt.Services;

public interface ICurrentUserMemberships
{
    Task<IReadOnlyList<Membership>> GetAsync();
    Task<UserRoles> GetRolesAsync();
}

// What the signed-in user is, across all their organisations. Drives the navigation and the home page.
// HasCharges: they have charges somewhere, student there or not (B6: a removed student still owes what they owe).
public record UserRoles(bool IsAdmin, bool IsTeacher, bool IsStudent, bool HasCharges = false)
{
    // My payments, its link and Home's payment deadlines: for students, and for anyone billed somewhere.
    public bool SeesPayments => IsStudent || HasCharges;
}

// Scoped: the layout, the navigation and the page all ask during one request, but the database is queried once.
public class CurrentUserMemberships(IHttpContextAccessor httpContextAccessor, IMembershipService memberships, SecretariArtDbContext db)
    : ICurrentUserMemberships
{
    private IReadOnlyList<Membership>? _cached;
    private UserRoles? _roles;

    public async Task<IReadOnlyList<Membership>> GetAsync()
    {
        if (_cached != null)
        {
            return _cached;
        }

        _cached = UserId is string userId ? await memberships.GetForUserAsync(userId) : [];
        return _cached;
    }

    public async Task<UserRoles> GetRolesAsync()
    {
        if (_roles != null)
        {
            return _roles;
        }

        var active = (await GetAsync())
            .Where(m => m.IsLive)
            .ToList();
        bool isStudent = active.Any(m => m.Role == MembershipRole.Student);

        _roles = new UserRoles(
            IsAdmin: active.Any(m => m.Role == MembershipRole.Admin),
            IsTeacher: active.Any(m => m.Role == MembershipRole.Teacher),
            IsStudent: isStudent,
            HasCharges: !isStudent && UserId is string userId && await db.Charges.AnyAsync(c => c.StudentId == userId));
        return _roles;
    }

    private string? UserId => httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
}
