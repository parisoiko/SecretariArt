using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;

namespace SecretariArt.Services;

// What removing a person from an organisation would take with it (B6), for the remove page to show before anything
// happens. Roles: what they hold here now (approved). Student and Teacher: set when they hold that role here.
public record RemovalPreview(ApplicationUser Person, IReadOnlyList<MembershipRole> Roles, StudentRemoval? Student, TeacherRemoval? Teacher);

// A student's side: places that end, upcoming check-ins that are cancelled, discounts that go, and what they still
// owe here (which stays in the books).
public record StudentRemoval(int Enrolments, int UpcomingCheckIns, int Discounts, decimal Owed);

// A teacher's side: the groups they teach here, which will need a new teacher (their classes stay); how many courses
// list them as a teacher; and how many periods of availability they've posted here.
public record TeacherRemoval(IReadOnlyList<TaughtGroup> Groups, int Courses, int AvailabilitySlots);

// A group a removed teacher teaches, with what the page needs to link to it (its course page) and its weekly classes.
public record TaughtGroup(int GroupId, int CourseId, string CourseName, string Title, int WeeklyClasses);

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
            .Include(m => m.RemovedBy)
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
            .ToListAsync();
        if (held.Count == 0)
        {
            return null;
        }

        // Ordered in memory: the database orders the stored text (Student before Teacher), RemoveAsync the enum.
        var roles = held.Select(m => m.Role).Order().ToList();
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
        TeacherRemoval? teacher = null;
        if (roles.Contains(MembershipRole.Teacher))
        {
            var groups = await db.CourseGroups.AsNoTracking().Include(g => g.Course)
                .Where(g => g.OrganizationId == organizationId && g.TeacherId == userId).ToListAsync();
            var groupIds = groups.Select(g => g.Id).ToList();
            var classes = await db.ClassSessions.Where(s => s.OrganizationId == organizationId && groupIds.Contains(s.GroupId))
                .GroupBy(s => s.GroupId).Select(g => new { GroupId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.GroupId, g => g.Count);
            teacher = new TeacherRemoval(
                groups.OrderBy(g => g.Course!.Name).ThenBy(g => g.Name)
                    .Select(g => new TaughtGroup(g.Id, g.CourseId, g.Course!.Name, g.Title(), classes.GetValueOrDefault(g.Id))).ToList(),
                await db.CourseTeachers.CountAsync(t => t.Course!.OrganizationId == organizationId && t.TeacherId == userId),
                await db.TeacherAvailability.CountAsync(a => a.OrganizationId == organizationId && a.TeacherId == userId));
        }
        return new RemovalPreview(held[0].User!, roles, student, teacher);
    }

    // Takes the ticked roles away from a person here. The membership rows stay, marked Removed with when and by whom.
    // A student is first billed for the classes they attended (with their discounts and bundles as they are now);
    // then their places end as Unenrol ends them (upcoming check-ins cancelled, the student told) and their discounts
    // here go, in one save. Every charge and payment stays, so what they owe is still in the books and on their My
    // payments. A teacher comes off every group they teach here (the classes stay, with "no teacher yet") and off the
    // courses' teacher lists, and their availability here goes, in the same save. Only this organisation's rows are
    // touched: a person's other schools see nothing.
    //
    // All in one transaction that starts by claiming the membership rows (Active → Removed, in the database), so two
    // admins removing the same person at once can't both go ahead: the second one's claim waits for the first to
    // finish, then finds nothing Active and is told they were already removed. Anything else that changes under the
    // removal (the teacher edits their availability, another admin saves the course) rolls the whole thing back,
    // claim and charges included, and the admin is asked to try again.
    public async Task<ServiceResult> RemoveAsync(
        int organizationId, string userId, IReadOnlyCollection<MembershipRole> roles, string byUserId)
    {
        var (removing, refusal) = await RemovableAsync(organizationId, userId, roles);
        if (refusal != null)
        {
            return refusal;
        }

        string name = removing![0].User!.FullName;
        string what = string.Join(" and ", removing.Select(m => m.Role.LowerName()));
        var ids = removing.Select(m => m.Id).ToList();
        DateTime now = Now;

        bool student = removing.Any(m => m.Role == MembershipRole.Student);
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (student)
        {
            // Before the claim: billing counts the classes before a removal as settled (RemovedAt), and bills them
            // with their discounts and bundles as they are now, before those go. If another admin's removal wins
            // the claim below, these charges are rolled back with the rest (theirs made the same ones).
            await billing.BillAttendedAsync(organizationId, userId);
        }
        int claimed = await db.Memberships
            .Where(m => ids.Contains(m.Id) && m.OrganizationId == organizationId && m.Status == MembershipStatus.Active)
            .ExecuteUpdateAsync(set => set
                .SetProperty(m => m.Status, MembershipStatus.Removed)
                .SetProperty(m => m.RemovedAt, now)
                .SetProperty(m => m.RemovedById, byUserId));
        if (claimed != ids.Count)
        {
            // Another admin was quicker (with all of these roles or some of them): theirs stands, this one undoes.
            await transaction.RollbackAsync();
            db.ChangeTracker.Clear();
            return AlreadyRemoved(name, what);
        }
        // The claim went straight to the database: rows this context already tracks would still say Active.
        foreach (var entry in db.ChangeTracker.Entries<Membership>().Where(e => ids.Contains(e.Entity.Id)).ToList())
        {
            await entry.ReloadAsync();
        }

        int orphaned = 0;
        try
        {
            if (student)
            {
                await RemoveStudentSideAsync(organizationId, userId);
            }
            if (removing.Any(m => m.Role == MembershipRole.Teacher))
            {
                orphaned = await RemoveTeacherSideAsync(organizationId, userId);
            }
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync();
            db.ChangeTracker.Clear();
            return ServiceResult.Fail("Something changed at the same moment; try again.");
        }
        return ServiceResult.Ok($"{name} is no longer a {what} here." +
            (orphaned > 0 ? $" {DisplayNames.Plural(orphaned, "group has", "groups have")} no teacher now: choose one on the course page." : ""));
    }

    // The memberships to remove (read only: the removal claims them in the database), or why not.
    private async Task<(List<Membership>? Removing, ServiceResult? Refusal)> RemovableAsync(
        int organizationId, string userId, IReadOnlyCollection<MembershipRole> roles)
    {
        if (roles.Count == 0)
        {
            return (null, ServiceResult.Fail("Tick the roles to remove.", RolesField));
        }

        var memberships = await db.Memberships.AsNoTracking().Include(m => m.User)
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

        // The admin's side (never the last one) comes in B6 step 7.
        if (removing.Any(m => m.Role == MembershipRole.Admin))
        {
            return (null, ServiceResult.Fail("An admin can't be removed yet.", RolesField));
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

    // They stop teaching their groups here (Q3: automatically; the classes stay and the schedule shows "no teacher
    // yet"), come off the courses' teacher lists and lose their availability here. As when a course's teacher list
    // changes, nobody else is told: a group's students aren't told when its teacher changes, and the teacher hears
    // about the whole removal at once (B6 step 4). Returns how many groups have no teacher now. The caller saves.
    //
    // Known gap, accepted: a group or course form saved at exactly the same moment, having read the teacher before
    // this commits, can put them back (UpdateGroupAsync sets the teacher it was posted; the course form's check that
    // teachers are approved ran before the claim). The group then shows someone who isn't a teacher here any more,
    // until an admin chooses another; they don't regain any access. Locking every group and course a removal might touch
    // would cost more than this rare double edit is worth.
    private async Task<int> RemoveTeacherSideAsync(int organizationId, string userId)
    {
        var groups = await db.CourseGroups.Where(g => g.OrganizationId == organizationId && g.TeacherId == userId).ToListAsync();
        foreach (CourseGroup group in groups)
        {
            group.TeacherId = null;
        }

        db.CourseTeachers.RemoveRange(
            await db.CourseTeachers.Where(t => t.Course!.OrganizationId == organizationId && t.TeacherId == userId).ToListAsync());
        db.TeacherAvailability.RemoveRange(
            await db.TeacherAvailability.Where(a => a.OrganizationId == organizationId && a.TeacherId == userId).ToListAsync());
        return groups.Count;
    }

    // Filtering by organisation too means an admin can never decide on another organisation's requests.
    private Task<Membership?> FindForDecisionAsync(int organizationId, int membershipId) =>
        db.Memberships
            .Include(m => m.User)
            .FirstOrDefaultAsync(m => m.Id == membershipId && m.OrganizationId == organizationId);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
}
