using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;

namespace SecretariArt.Services;

// What removing a person from an organisation would take with it (B6), for the remove page to show before anything
// happens. Roles: what they hold here now (approved). Student: set when they're a student here. A teacher's side
// (their groups) joins in step 2.
public record RemovalPreview(ApplicationUser Person, IReadOnlyList<MembershipRole> Roles, StudentRemoval? Student);

// A student's side: places that end, upcoming check-ins that are cancelled, discounts that go, and what they still
// owe here (which stays in the books).
public record StudentRemoval(int Enrolments, int UpcomingCheckIns, int Discounts, decimal Owed);

public interface IMembershipService
{
    Task<Organization?> FindByInviteCodeAsync(string code);
    Task<ServiceResult> JoinAsync(string userId, string inviteCode, MembershipRole role);
    Task<List<Membership>> GetForUserAsync(string userId);
    Task<List<Membership>> GetForOrganizationAsync(int organizationId);
    Task<Membership?> FindPendingAsync(int organizationId, int membershipId);
    Task<ServiceResult> ApproveAsync(int organizationId, int membershipId);
    Task<ServiceResult> RejectAsync(int organizationId, int membershipId, string reason);
    Task<bool> IsActiveAdminAsync(string userId, int organizationId);
    Task<List<ApplicationUser>> GetActivePeopleAsync(int organizationId, MembershipRole role);
    Task<bool> HasActiveRoleAsync(string userId, int organizationId, MembershipRole role);
    Task<RemovalPreview?> PreviewRemovalAsync(int organizationId, string userId);
    Task<ServiceResult> RemoveAsync(int organizationId, string userId, IReadOnlyCollection<MembershipRole> roles, string byUserId);
}

public class MembershipService(
    SecretariArtDbContext db, TimeProvider clock, INotificationService notifications, IBillingService billing) : IMembershipService
{
    public Task<Organization?> FindByInviteCodeAsync(string code)
    {
        string normalized = InviteCodeGenerator.Normalize(code);
        return db.Organizations.AsNoTracking()
            .FirstOrDefaultAsync(o => o.InviteCode == normalized && o.Status == OrganizationStatus.Active);
    }

    // The join form's fields a refusal can name (milestone 8). Already a member, or asked already: the form's, as
    // another role or another code could each be the fix.
    public const string InviteCodeField = "InviteCode", RoleField = "Role";

    public async Task<ServiceResult> JoinAsync(string userId, string inviteCode, MembershipRole role)
    {
        // Admins are appointed, never self-requested.
        if (role == MembershipRole.Admin)
        {
            return ServiceResult.Fail("You can join as a student or a teacher.", RoleField);
        }

        Organization? organization = await FindByInviteCodeAsync(inviteCode);
        if (organization == null)
        {
            return ServiceResult.Fail("That invite code doesn't match any organisation. Check it with the organisation.", InviteCodeField);
        }

        Membership? existing = await db.Memberships.FirstOrDefaultAsync(m =>
            m.UserId == userId && m.OrganizationId == organization.Id && m.Role == role);

        string roleName = role.LowerName();
        switch (existing?.Status)
        {
            case MembershipStatus.Active:
                return ServiceResult.Fail($"You're already a {roleName} at {organization.Name}.");
            case MembershipStatus.Pending:
                return ServiceResult.Fail($"Your request to join {organization.Name} as a {roleName} is already waiting for approval.");
            case MembershipStatus.Rejected:
                TimeSpan wait = (existing.LastRejectedAt ?? existing.DecidedAt ?? DateTime.MinValue) + RejectionReasons.RejoinWait - Now;
                if (wait > TimeSpan.Zero)
                {
                    int minutes = (int)Math.Ceiling(wait.TotalMinutes);
                    return ServiceResult.Fail(
                        $"{organization.Name} turned down your request a moment ago. You can ask again in {minutes} minute{(minutes == 1 ? "" : "s")}.");
                }

                // Asking again re-opens the old request instead of adding a duplicate. LastRejectedAt and the reason
                // stay, so the admin sees this person was turned away before.
                existing.Status = MembershipStatus.Pending;
                existing.RequestedAt = Now;
                existing.DecidedAt = null;
                break;
            case MembershipStatus.Removed:
                // Coming back after a removal (B6, Q5): the same row becomes a request again, for the admin to
                // decide. RemovedAt and RemovedById stay, so the admin sees they removed this person before.
                existing.Status = MembershipStatus.Pending;
                existing.RequestedAt = Now;
                existing.DecidedAt = null;
                break;
            default:
                db.Memberships.Add(new Membership
                {
                    UserId = userId,
                    OrganizationId = organization.Id,
                    Role = role,
                    RequestedAt = Now,
                });
                break;
        }

        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public Task<List<Membership>> GetForUserAsync(string userId) =>
        db.Memberships.AsNoTracking()
            .Where(m => m.UserId == userId)
            .Include(m => m.Organization)
            .OrderBy(m => m.Organization!.Name).ThenBy(m => m.Role)
            .ToListAsync();

    public Task<List<Membership>> GetForOrganizationAsync(int organizationId) =>
        db.Memberships.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId)
            .Include(m => m.User)
            .OrderBy(m => m.User!.LastName).ThenBy(m => m.User!.FirstName).ThenBy(m => m.Role)
            .ToListAsync();

    public Task<Membership?> FindPendingAsync(int organizationId, int membershipId) =>
        db.Memberships.AsNoTracking()
            .Include(m => m.User)
            .FirstOrDefaultAsync(m => m.Id == membershipId && m.OrganizationId == organizationId &&
                                      m.Status == MembershipStatus.Pending);

    public async Task<ServiceResult> ApproveAsync(int organizationId, int membershipId)
    {
        Membership? membership = await FindForDecisionAsync(organizationId, membershipId);
        if (membership == null)
        {
            return ServiceResult.Fail("We couldn't find that request.");
        }

        // A rejection can be undone by approving after all, so a mistaken Reject isn't final. A removal can't (B6): a
        // removed person asks again through the invite code, so nobody comes back by a crafted approve.
        if (membership.Status is not (MembershipStatus.Pending or MembershipStatus.Rejected))
        {
            return ServiceResult.Fail("This request has already been handled.");
        }

        membership.Status = MembershipStatus.Active;
        membership.DecidedAt = Now;
        await db.SaveChangesAsync();
        return ServiceResult.Ok($"{membership.User!.FullName} is now a {membership.Role.LowerName()} here.");
    }

    public async Task<ServiceResult> RejectAsync(int organizationId, int membershipId, string reason)
    {
        Membership? membership = await FindForDecisionAsync(organizationId, membershipId);
        if (membership == null)
        {
            return ServiceResult.Fail("We couldn't find that request.");
        }

        if (membership.Status != MembershipStatus.Pending)
        {
            return ServiceResult.Fail("This request has already been handled.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return ServiceResult.Fail("Give a reason, so the person knows why.", RejectionReasons.Field);
        }

        membership.Status = MembershipStatus.Rejected;
        membership.DecidedAt = Now;
        membership.LastRejectedAt = Now;
        membership.RejectionReason = reason.Trim();
        await db.SaveChangesAsync();
        return ServiceResult.Ok(
            $"{membership.User!.FullName}'s request to join as a {membership.Role.LowerName()} was rejected. " +
            "You'll find it under Turned down recently if you change your mind.");
    }

    public Task<bool> IsActiveAdminAsync(string userId, int organizationId) =>
        db.Memberships.Live().AnyAsync(m => m.UserId == userId && m.OrganizationId == organizationId && m.Role == MembershipRole.Admin);

    // The approved teachers (or students) of an organisation, for choosing who teaches or who is enrolled.
    public Task<List<ApplicationUser>> GetActivePeopleAsync(int organizationId, MembershipRole role) =>
        db.Memberships.AsNoTracking()
            .Approved(role).Where(m => m.OrganizationId == organizationId)
            .Select(m => m.User!)
            .OrderBy(u => u.LastName).ThenBy(u => u.FirstName)
            .ToListAsync();

    public Task<bool> HasActiveRoleAsync(string userId, int organizationId, MembershipRole role) =>
        db.Memberships.HasApprovedAsync(userId, organizationId, role);

    // ---- Removing a person (B6) ----

    // The remove form's field a refusal can name: the roles ticked.
    public const string RolesField = "Roles";

    public async Task<RemovalPreview?> PreviewRemovalAsync(int organizationId, string userId)
    {
        var held = await db.Memberships.AsNoTracking().Include(m => m.User)
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId && m.Status == MembershipStatus.Active)
            .OrderBy(m => m.Role).ToListAsync();
        if (held.Count == 0)
        {
            return null;
        }

        var roles = held.Select(m => m.Role).ToList();
        StudentRemoval? student = null;
        if (roles.Contains(MembershipRole.Student))
        {
            var groupIds = await db.Enrolments.Where(e => e.OrganizationId == organizationId && e.StudentId == userId)
                .Select(e => e.GroupId).ToListAsync();
            var sessionIds = await db.ClassSessions.Where(s => s.OrganizationId == organizationId && groupIds.Contains(s.GroupId))
                .Select(s => s.Id).ToListAsync();
            int discounts = await db.StudentDiscounts.CountAsync(d => d.OrganizationId == organizationId && d.StudentId == userId);
            // In memory: SQLite (the tests) can't sum decimals. Owed includes the classes attended but not billed yet,
            // which the removal bills.
            var charges = await db.Charges.AsNoTracking().Include(c => c.Payments)
                .Where(c => c.OrganizationId == organizationId && c.StudentId == userId).ToListAsync();
            decimal owed = charges.Sum(c => c.Balance) + await billing.UnbilledAttendedAsync(organizationId, userId);
            student = new StudentRemoval(groupIds.Count, (await BookingService.UpcomingAsync(db, clock, sessionIds, userId)).Count,
                discounts, owed);
        }
        return new RemovalPreview(held[0].User!, roles, student);
    }

    // Takes the ticked roles away from a person here. The membership rows stay, marked Removed with when and by whom.
    // A student is first billed for the classes they attended (with their discounts and bundles as they are now);
    // then their places end as Unenrol ends them (upcoming check-ins cancelled, the student told) and their discounts
    // here go, in one save. Every charge and payment stays, so what they owe is still in the books and on their My
    // payments. Only this organisation's rows are touched: a person's other schools see nothing.
    public async Task<ServiceResult> RemoveAsync(
        int organizationId, string userId, IReadOnlyCollection<MembershipRole> roles, string byUserId)
    {
        var (removing, refusal) = await RemovableAsync(organizationId, userId, roles);
        if (refusal != null)
        {
            return refusal;
        }

        if (removing!.Any(m => m.Role == MembershipRole.Student))
        {
            // Its own save, before the places and discounts go. Billing clears the unit of work if another request
            // made the same charges a moment ago, so what's removed is looked up again after it.
            await billing.BillAttendedAsync(organizationId, userId);
            (removing, refusal) = await RemovableAsync(organizationId, userId, roles);
            if (refusal != null)
            {
                return refusal;
            }
            await RemoveStudentSideAsync(organizationId, userId);
        }

        string name = removing![0].User!.FullName;
        string what = string.Join(" and ", removing.Select(m => m.Role.LowerName()));
        DateTime now = Now;
        foreach (Membership membership in removing)
        {
            membership.Status = MembershipStatus.Removed;
            membership.RemovedAt = now;
            membership.RemovedById = byUserId;
        }
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another admin removed them at the same moment (their places were already gone): theirs stands.
            db.ChangeTracker.Clear();
            return AlreadyRemoved(name, what);
        }
        return ServiceResult.Ok($"{name} is no longer a {what} here.");
    }

    // The memberships to remove (tracked), or why not.
    private async Task<(List<Membership>? Removing, ServiceResult? Refusal)> RemovableAsync(
        int organizationId, string userId, IReadOnlyCollection<MembershipRole> roles)
    {
        if (roles.Count == 0)
        {
            return (null, ServiceResult.Fail("Tick the roles to remove.", RolesField));
        }

        var memberships = await db.Memberships.Include(m => m.User)
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId).ToListAsync();
        if (memberships.Count == 0)
        {
            return (null, ServiceResult.Fail("We couldn't find that person here."));
        }

        string name = memberships[0].User!.FullName;
        var removing = new List<Membership>();
        foreach (MembershipRole role in roles.Distinct().Order())
        {
            Membership? membership = memberships.FirstOrDefault(m => m.Role == role);
            switch (membership?.Status)
            {
                case MembershipStatus.Removed:
                    // A second click on Remove, or another admin was quicker.
                    return (null, AlreadyRemoved(name, role.LowerName()));
                case MembershipStatus.Active:
                    removing.Add(membership);
                    break;
                default:
                    return (null, ServiceResult.Fail($"{name} isn't a {role.LowerName()} here.", RolesField));
            }
        }

        // The teacher's side comes in B6 step 2, the admin's (never the last one) in step 7.
        if (removing.Any(m => m.Role != MembershipRole.Student))
        {
            return (null, ServiceResult.Fail("Only a student can be removed for now.", RolesField));
        }
        return (removing, null);
    }

    private static ServiceResult AlreadyRemoved(string name, string what) =>
        ServiceResult.Fail($"{name} was already removed as a {what}.");

    // Their places end (as Unenrol does) and their discounts here go: a returning student's are decided again.
    // Charges, payments and past check-ins stay. The caller saves.
    private async Task RemoveStudentSideAsync(int organizationId, string userId)
    {
        var enrolments = await db.Enrolments.Include(e => e.Course)
            .Where(e => e.OrganizationId == organizationId && e.StudentId == userId).ToListAsync();
        foreach (Enrolment enrolment in enrolments)
        {
            await EnrolmentService.EndAsync(db, notifications, clock, enrolment);
        }

        db.StudentDiscounts.RemoveRange(
            await db.StudentDiscounts.Where(d => d.OrganizationId == organizationId && d.StudentId == userId).ToListAsync());
    }

    // Filtering by organisation too means an admin can never decide on another organisation's requests.
    private Task<Membership?> FindForDecisionAsync(int organizationId, int membershipId) =>
        db.Memberships
            .Include(m => m.User)
            .FirstOrDefaultAsync(m => m.Id == membershipId && m.OrganizationId == organizationId);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
}
