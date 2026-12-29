using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

// What removing a person from an organisation would take with it (B6), for the remove page to show before anything
// happens. Roles: what they hold here now (approved). Student and Teacher: set when they hold that role here.
// LastAdmin: they are an admin here and nobody else is, so the Admin role stays (B6 step 7).
public record RemovalPreview(
    ApplicationUser Person, IReadOnlyList<MembershipRole> Roles, StudentRemoval? Student, TeacherRemoval? Teacher, bool LastAdmin);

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
    // decidedById: the admin deciding, recorded on the membership (DecidedById).
    Task<ServiceResult> ApproveAsync(int organizationId, int membershipId, string decidedById);
    Task<ServiceResult> RejectAsync(int organizationId, int membershipId, string reason, string decidedById);
    Task<bool> IsActiveAdminAsync(string userId, int organizationId);
    Task<List<ApplicationUser>> GetActivePeopleAsync(int organizationId, MembershipRole role);
    Task<bool> HasActiveRoleAsync(string userId, int organizationId, MembershipRole role);
    Task<RemovalPreview?> PreviewRemovalAsync(int organizationId, string userId);
    // siteBaseUrl: the request's own address ("https://host/"), for the email's link only when Email:PublicUrl isn't set
    // (Development only: elsewhere the app refuses to start without it).
    Task<ServiceResult> RemoveAsync(
        int organizationId, string userId, IReadOnlyCollection<MembershipRole> roles, string byUserId, string? siteBaseUrl = null);

    // The roles a person holds here now (approved), with their account; empty for anyone else, whichever organisation
    // they belong to.
    Task<List<Membership>> GetHeldRolesAsync(int organizationId, string userId);
    Task<ServiceResult> MakeAdminAsync(int organizationId, string userId, string byUserId);
}

public class MembershipService(
    SecretariArtDbContext db, TimeProvider clock, INotificationService notifications, IBillingService billing,
    IOptions<EmailSettings> emailSettings, IStringLocalizer<AccountText> text, IStringLocalizer<AdminText> T) : IMembershipService
{
    // Answers to the admin who pressed are worded in their request's language (Greek step 4); notices to the person
    // and to other admins in each one's own language (Greek step 6).
    private static CultureInfo Culture => CultureInfo.CurrentCulture;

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
            return ServiceResult.Fail(text["Join.Refused.AdminRole"], RoleField);
        }

        Organization? organization = await FindByInviteCodeAsync(inviteCode);
        if (organization == null)
        {
            return ServiceResult.Fail(text["Join.Refused.UnknownCode"], InviteCodeField);
        }

        Membership? existing = await db.Memberships.FirstOrDefaultAsync(m =>
            m.UserId == userId && m.OrganizationId == organization.Id && m.Role == role);

        // In the language of the person asking (their page's, Greek step 2). One sentence per role rather than a role
        // word put into one: Greek names the role as its label, in quotes (owner, Q6 A).
        switch (existing?.Status)
        {
            case MembershipStatus.Active:
                return ServiceResult.Fail(text[$"Join.Refused.Already.{role}", organization.Name]);
            case MembershipStatus.Pending:
                return ServiceResult.Fail(text[$"Join.Refused.Waiting.{role}", organization.Name]);
            case MembershipStatus.Rejected:
                TimeSpan wait = (existing.LastRejectedAt ?? existing.DecidedAt ?? DateTime.MinValue) + RejectionReasons.RejoinWait - Now;
                if (wait > TimeSpan.Zero)
                {
                    int minutes = (int)Math.Ceiling(wait.TotalMinutes);
                    return ServiceResult.Fail(text[minutes == 1 ? "Join.Refused.Wait.One" : "Join.Refused.Wait.Other", organization.Name, minutes]);
                }

                // Asking again re-opens the old request instead of adding a duplicate. LastRejectedAt, the reason and
                // DecidedById (who turned it down) stay, so the admin sees this person was turned away before, and by
                // whom.
                return await ReopenAsync(existing, organization.Name, MembershipEventKind.AskedAgainAfterTurnDown);
            case MembershipStatus.Removed:
                // Coming back after a removal (B6, Q5): the same row becomes a request again, for the admin to
                // decide. RemovedAt and RemovedById stay, so the admin sees they removed this person before. Who
                // approved them before says nothing about this request (ReopenAsync clears it).
                return await ReopenAsync(existing, organization.Name, MembershipEventKind.AskedAgainAfterRemoval);
            default:
                var membership = new Membership
                {
                    UserId = userId,
                    OrganizationId = organization.Id,
                    Role = role,
                    RequestedAt = Now,
                };
                db.Memberships.Add(membership);
                // Saved with the new row, so a request not saved records nothing.
                MembershipHistory.Add(db, membership, MembershipEventKind.Asked, membership.RequestedAt, userId);
                try
                {
                    await db.SaveChangesAsync();
                }
                catch (DbUpdateException)
                {
                    // A second click at the same moment: the unique index refused this row (and its event), the other
                    // click's request stands. Anything else is a real error.
                    db.ChangeTracker.Clear();
                    ServiceResult? lost = await LostToAnotherClickAsync(userId, organization.Id, role, organization.Name);
                    if (lost == null)
                    {
                        throw;
                    }
                    return lost;
                }
                return ServiceResult.Ok();
        }
    }

    // After a join that lost to another click at the same moment: what the person is told, from the row as it is now
    // (waiting, or already approved if an admin was quick). Null when there's no such row: the failure was something else.
    private async Task<ServiceResult?> LostToAnotherClickAsync(string userId, int organizationId, MembershipRole role, string school)
    {
        MembershipStatus? now = await db.Memberships.AsNoTracking()
            .Where(m => m.UserId == userId && m.OrganizationId == organizationId && m.Role == role)
            .Select(m => (MembershipStatus?)m.Status).FirstOrDefaultAsync();
        return now switch
        {
            MembershipStatus.Active => ServiceResult.Fail(text[$"Join.Refused.Already.{role}", school]),
            MembershipStatus.Pending => ServiceResult.Fail(text[$"Join.Refused.Waiting.{role}", school]),
            _ => null,
        };
    }

    // A turned-down or removed row becomes a request again (membership history, step 3): claimed by conditional update
    // on the status as read (and, after a turn-down, on that turn-down: one decided again in between is another), with
    // its event in the same transaction, so two clicks at once re-open it once and record one "asked again"; the slower
    // one is told how the request stands now.
    private async Task<ServiceResult> ReopenAsync(Membership existing, string school, MembershipEventKind kind)
    {
        DateTime now = Now;
        MembershipStatus was = existing.Status;
        DateTime? turnedDownAt = existing.LastRejectedAt;
        bool forgetDecider = was == MembershipStatus.Removed;
        IQueryable<Membership> row = db.Memberships
            .Where(m => m.Id == existing.Id && m.OrganizationId == existing.OrganizationId && m.Status == was);
        if (was == MembershipStatus.Rejected)
        {
            row = row.Where(m => m.LastRejectedAt == turnedDownAt);
        }
        await using var transaction = await db.Database.BeginTransactionAsync();
        int claimed = await row
            .ExecuteUpdateAsync(set => set
                .SetProperty(m => m.Status, MembershipStatus.Pending)
                .SetProperty(m => m.RequestedAt, now)
                .SetProperty(m => m.DecidedAt, (DateTime?)null)
                .SetProperty(m => m.DecidedById, m => forgetDecider ? null : m.DecidedById));
        if (claimed == 0)
        {
            await transaction.RollbackAsync();
            return await LostToAnotherClickAsync(existing.UserId, existing.OrganizationId, existing.Role, school)
                ?? ServiceResult.Fail(text[$"Join.Refused.Waiting.{existing.Role}", school]);
        }
        db.AsStored(existing, m =>
        {
            m.Status = MembershipStatus.Pending;
            m.RequestedAt = now;
            m.DecidedAt = null;
            if (forgetDecider)
            {
                m.DecidedById = null;
            }
        });
        MembershipHistory.Add(db, existing, kind, now, existing.UserId);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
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
            .Include(m => m.DecidedBy)
            .OrderBy(m => m.User!.LastName).ThenBy(m => m.User!.FirstName).ThenBy(m => m.Role)
            .ToListAsync();

    public Task<Membership?> FindPendingAsync(int organizationId, int membershipId) =>
        db.Memberships.AsNoTracking()
            .Include(m => m.User)
            .FirstOrDefaultAsync(m => m.Id == membershipId && m.OrganizationId == organizationId &&
                                      m.Status == MembershipStatus.Pending);

    // Step 7 (email notifications): the person is told, bell and email, in the same save. The decision is claimed with
    // a conditional update that requires the request still to be as the admin found it, so two admins deciding at once
    // make one decision and one notice; the other is told it's already handled. That includes an approve racing a
    // reject: the approve was meant for a waiting request, not for one just turned down (approving a turned-down one
    // after all is still possible, from a page that shows it turned down).
    public async Task<ServiceResult> ApproveAsync(int organizationId, int membershipId, string decidedById)
    {
        Membership? membership = await FindForDecisionAsync(organizationId, membershipId);
        if (membership == null)
        {
            return ServiceResult.Fail(T["Decision.NotFound"]);
        }

        // A rejection can be undone by approving after all, so a mistaken Reject isn't final. A removal can't (B6): a
        // removed person asks again through the invite code, so nobody comes back by a crafted approve.
        if (membership.Status is not (MembershipStatus.Pending or MembershipStatus.Rejected))
        {
            return AlreadyHandled();
        }

        DateTime now = Now;
        string school = await SchoolNameAsync(organizationId);
        await using var transaction = await db.Database.BeginTransactionAsync();
        int claimed = await db.Memberships
            .Where(m => m.Id == membership.Id && m.OrganizationId == organizationId && m.Status == membership.Status)
            .ExecuteUpdateAsync(set => set
                .SetProperty(m => m.Status, MembershipStatus.Active)
                .SetProperty(m => m.DecidedAt, now)
                .SetProperty(m => m.DecidedById, decidedById));
        if (claimed == 0)
        {
            await transaction.RollbackAsync();
            return AlreadyHandled();
        }
        db.AsStored(db.Memberships.Local.FirstOrDefault(m => m.Id == membership.Id), m =>
        {
            m.Status = MembershipStatus.Active;
            m.DecidedAt = now;
            m.DecidedById = decidedById;
        });
        MembershipHistory.Add(db, membership, MembershipEventKind.Approved, now, decidedById);
        // Approved in the database already (the update above, in this transaction), so the email's footer says
        // "because you're a student at …".
        await notifications.AddAsync([membership.UserId], organizationId, NotificationKind.JoinApproved,
            Wording.Of(c => ResourceText.Format<NotificationsText>("Notice.Join.Approved", c, school,
                DisplayNames.RolesInSentence([membership.Role], article: true, c))), "/");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return ServiceResult.Ok(T[$"Approve.Done.{membership.Role}", membership.User!.FullName]);
    }

    public async Task<ServiceResult> RejectAsync(int organizationId, int membershipId, string reason, string decidedById)
    {
        Membership? membership = await FindForDecisionAsync(organizationId, membershipId);
        if (membership == null)
        {
            return ServiceResult.Fail(T["Decision.NotFound"]);
        }

        if (membership.Status != MembershipStatus.Pending)
        {
            return AlreadyHandled();
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return ServiceResult.Fail(T["Reject.GiveReason"], RejectionReasons.Field);
        }

        DateTime now = Now;
        string reasonGiven = reason.Trim();
        string school = await SchoolNameAsync(organizationId);
        await using var transaction = await db.Database.BeginTransactionAsync();
        int claimed = await db.Memberships
            .Where(m => m.Id == membership.Id && m.OrganizationId == organizationId && m.Status == MembershipStatus.Pending)
            .ExecuteUpdateAsync(set => set
                .SetProperty(m => m.Status, MembershipStatus.Rejected)
                .SetProperty(m => m.DecidedAt, now)
                .SetProperty(m => m.DecidedById, decidedById)
                .SetProperty(m => m.LastRejectedAt, now)
                .SetProperty(m => m.RejectionReason, reasonGiven));
        if (claimed == 0)
        {
            await transaction.RollbackAsync();
            return AlreadyHandled();
        }
        db.AsStored(db.Memberships.Local.FirstOrDefault(m => m.Id == membership.Id), m =>
        {
            m.Status = MembershipStatus.Rejected;
            m.DecidedAt = now;
            m.DecidedById = decidedById;
            m.LastRejectedAt = now;
            m.RejectionReason = reasonGiven;
        });
        // Each turn-down keeps its own reason (owner, Q5); the row keeps only the latest.
        MembershipHistory.Add(db, membership, MembershipEventKind.TurnedDown, now, decidedById, reasonGiven);
        // The reason is what the form asked for "so the person knows why": it goes to them, never to the log. A long
        // one is cut on the bell (its column's limit); Home shows it whole.
        await notifications.AddAsync([membership.UserId], organizationId, NotificationKind.JoinTurnedDown,
            Wording.Quoting((c, quoted) => ResourceText.Format<NotificationsText>("Notice.Join.TurnedDown", c, school,
                DisplayNames.RolesInSentence([membership.Role], article: true, c), quoted), reasonGiven), "/");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return ServiceResult.Ok(T[$"Reject.Done.{membership.Role}", membership.User!.FullName]);
    }

    private ServiceResult AlreadyHandled() => ServiceResult.Fail(T["Decision.AlreadyHandled"]);

    private Task<string> SchoolNameAsync(int organizationId) =>
        db.Organizations.AsNoTracking().Where(o => o.Id == organizationId).Select(o => o.Name).SingleAsync();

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
                    .Select(g => new TaughtGroup(g.Id, g.CourseId, g.Course!.Name, g.Title(Culture), classes.GetValueOrDefault(g.Id))).ToList(),
                await db.CourseTeachers.CountAsync(t => t.Course!.OrganizationId == organizationId && t.TeacherId == userId),
                await db.TeacherAvailability.CountAsync(a => a.OrganizationId == organizationId && a.TeacherId == userId));
        }
        bool lastAdmin = roles.Contains(MembershipRole.Admin) && !await OtherAdminRemainsAsync(organizationId, userId);
        return new RemovalPreview(held[0].User!, roles, student, teacher, lastAdmin);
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
    //
    // The person is told once (B6 step 4, Q6): a bell notification and an email, both saved with the removal (the
    // email in the outbox, IEmailOutbox), so neither exists for a removal that rolled back. EmailWorker sends the email
    // afterwards and retries it; a failed send undoes nothing. Their cancelled check-ins are counted in that one
    // message rather than announced one by one.
    //
    // An admin (B6 step 7, Q1): any admin can remove another, or themselves, but never the last one. They lose the
    // admin pages at once (the policy reads the database on every request; a live island checks on every change), and
    // the school's other admins are told on their bell, as when one is made. "Never the last one" must hold when two
    // admins remove each other at the same moment, so it's checked inside the transaction, after locking every active
    // admin row of the school, and again by the claim itself (see ClaimAsync). After the lock, the admin doing it must
    // still be one: another admin may have removed them a moment ago, and their removal of someone else then stops.
    //
    // "An admin" here is one definition throughout (the lock, the checks, the claim and who is told): an Approved
    // Admin membership, whatever the school's own status. The claim can only compare membership rows, so the others
    // must count the same rows; and these pages only open for an active school anyway (the policy), so Live would
    // never pick anyone different.
    public async Task<ServiceResult> RemoveAsync(
        int organizationId, string userId, IReadOnlyCollection<MembershipRole> roles, string byUserId, string? siteBaseUrl = null)
    {
        var (removing, refusal) = await RemovableAsync(organizationId, userId, roles);
        if (refusal != null)
        {
            return refusal;
        }

        string name = removing![0].User!.FullName;
        var ids = removing.Select(m => m.Id).ToList();
        DateTime now = Now;
        bool self = userId == byUserId;

        bool student = removing.Any(m => m.Role == MembershipRole.Student);
        bool admin = removing.Any(m => m.Role == MembershipRole.Admin);
        bool classes = removing.Any(m => m.Role is MembershipRole.Teacher or MembershipRole.Student);
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (classes)
        {
            // First of all (before the admins' lock, so every removal takes the two in the same order): see
            // DropCalendarFeedIfLastAsync.
            await LockCalendarFeedAsync(userId);
        }
        if (admin)
        {
            // First, before anything else is written: every removal of an admin here queues behind this one from
            // now until the commit, and then sees who is still an admin.
            await LockAdminsAsync(organizationId);
            if (!self && !await Admins(organizationId).AnyAsync(m => m.UserId == byUserId))
            {
                await transaction.RollbackAsync();
                return ServiceResult.Fail(T["Remove.NoLongerAdmin"]);
            }
            if (!await OtherAdminRemainsAsync(organizationId, userId))
            {
                await transaction.RollbackAsync();
                return LastAdmin(name, self);
            }
        }
        if (student)
        {
            // Before the claim: billing counts the classes before a removal as settled (RemovedAt), and bills them
            // with their discounts and bundles as they are now, before those go. If another admin's removal wins
            // the claim below, these charges are rolled back with the rest (theirs made the same ones).
            await billing.BillAttendedAsync(organizationId, userId);
        }
        int claimed = await ClaimAsync(organizationId, userId, ids, admin, byUserId, now);
        if (claimed != ids.Count)
        {
            // Another admin was quicker (with all of these roles or some of them): theirs stands, this one undoes and
            // names the roles that went. Or, with every row still there, the claim found no other admin left.
            await transaction.RollbackAsync();
            db.ChangeTracker.Clear();
            var gone = await db.Memberships.AsNoTracking()
                .Where(m => ids.Contains(m.Id) && m.Status != MembershipStatus.Active).ToListAsync();
            if (gone.Count > 0)
            {
                return AlreadyRemoved(name, gone.Select(m => m.Role).ToList());
            }
            return admin ? LastAdmin(name, self) : ServiceResult.Fail(T["Remove.Race"]);
        }
        // The claim went straight to the database: rows this context already tracks would still say Active.
        foreach (var entry in db.ChangeTracker.Entries<Membership>().Where(e => ids.Contains(e.Entity.Id)).ToList())
        {
            await entry.ReloadAsync();
        }
        // One event per role claimed, saved with the removal: one rolled back below (or a lost race above) records
        // nothing, and ChangeTracker.Clear drops these with the rest.
        foreach (Membership membership in removing)
        {
            MembershipHistory.Add(db, membership, MembershipEventKind.Removed, now, byUserId);
        }

        List<CourseGroup> groups = [];
        string school;
        try
        {
            int cancelled = 0;
            bool owes = false;
            if (student)
            {
                cancelled = await RemoveStudentSideAsync(organizationId, userId);
                owes = await OwesAsync(organizationId, userId);
            }
            if (removing.Any(m => m.Role == MembershipRole.Teacher))
            {
                groups = await RemoveTeacherSideAsync(organizationId, userId);
            }
            if (classes)
            {
                await DropCalendarFeedIfLastAsync(userId);
            }
            ApplicationUser person = removing[0].User!;
            school = await db.Organizations.Where(o => o.Id == organizationId).Select(o => o.Name).SingleAsync();
            string? publicUrl = emailSettings.Value.PublicUrl is { Length: > 0 } configured ? configured : siteBaseUrl;
            RemovalNotice notice = RemovalNotice.For(school, person.FirstName, [.. removing.Select(m => m.Role)], groups, cancelled, owes, publicUrl);
            // The bell and the email, in the same save as the removal: a removal that is undone (below, or a lost
            // race) tells nobody. Both in their own language (Greek steps 6 and 7).
            await notifications.AddAsync([userId], organizationId, NotificationKind.Removed, Wording.Of(notice.Bell),
                notice.BellUrl, notice.Email);
            if (admin)
            {
                await TellOtherAdminsAsync(organizationId, school, person, removing.Select(m => m.Role).ToList(), groups.Count, byUserId);
            }
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync();
            db.ChangeTracker.Clear();
            return ServiceResult.Fail(T["Remove.Race"]);
        }

        // Someone who has just given up their own admin role can't open the course pages: the other admins choose.
        string teacherless = groups.Count == 0 ? ""
            : " " + T.Plural(self && admin ? "Remove.Teacherless.Others" : "Remove.Teacherless", groups.Count);
        // Someone removing themselves reads this wherever they land (Home, once they're no longer an admin), so it
        // names the school.
        string removed = DisplayNames.RolesInSentence(removing.Select(m => m.Role), article: true, Culture);
        bool one = removing.Count == 1;
        return ServiceResult.Ok((self
            ? T[one ? "Remove.Done.Self.One" : "Remove.Done.Self.Other", removed, school]
            : T[one ? "Remove.Done.Them.One" : "Remove.Done.Them.Other", name, removed]) + teacherless);
    }

    // The no-op update takes a write lock on every active admin row of this school, held until the transaction ends.
    // SQL Server (read committed, with or without read-committed snapshot): a second removal's lock waits here for the
    // first to commit or roll back; once it goes on, its next statements read what the first committed. Without it,
    // two removals could each see the other still active and both go ahead. SQLite: a transaction already holds the
    // database's write lock from its start (Microsoft.Data.Sqlite sends BEGIN IMMEDIATE), so removals run one at a time
    // anyway; this costs nothing there.
    //
    // It touches only the admin rows: the index on (OrganizationId, Role, Status) finds them without reading the
    // school's other memberships, so a teacher's or student's removal running at the same time never waits on it (nor
    // it on them), and the two can't deadlock. It sets DecidedAt, a column no index holds, to itself, so the index
    // isn't rewritten.
    private Task<int> LockAdminsAsync(int organizationId) =>
        Admins(organizationId).ExecuteUpdateAsync(set => set.SetProperty(m => m.DecidedAt, m => m.DecidedAt));

    // Calendar milestone, step 2: someone who no longer teaches or studies anywhere loses their calendar subscription
    // link. They can't open My schedule any more to turn it off, and coming back later must not bring an old link
    // (perhaps one that leaked) back to life: they start with none. Being removed from one school of several keeps it;
    // that school simply leaves the feed.
    //
    // Two removals of the same person at two schools at once would each still see the other's role as live (read
    // committed snapshot reads the committed value), and neither would drop the link. So each takes the person's link
    // row first (a no-op update, held until the end of the transaction): the second waits for the first to commit,
    // and its later statements see that removal. No link, nothing to lock and nothing to drop. SQLite runs removals
    // one at a time anyway (see LockAdminsAsync).
    private Task<int> LockCalendarFeedAsync(string userId) =>
        db.CalendarFeeds.Where(f => f.UserId == userId).ExecuteUpdateAsync(set => set.SetProperty(f => f.CreatedAt, f => f.CreatedAt));

    // After the claim, in the same transaction: a rolled-back removal keeps the link.
    private async Task DropCalendarFeedIfLastAsync(string userId)
    {
        if (!await db.Memberships.Live().AnyAsync(m => m.UserId == userId && m.Role != MembershipRole.Admin))
        {
            await db.CalendarFeeds.Where(f => f.UserId == userId).ExecuteDeleteAsync();
        }
    }

    // The school's admins, by the one definition this removal uses (see RemoveAsync).
    private IQueryable<Membership> Admins(int organizationId) =>
        db.Memberships.Approved(MembershipRole.Admin).Where(m => m.OrganizationId == organizationId);

    // Whether someone other than this person is an active admin here.
    private Task<bool> OtherAdminRemainsAsync(int organizationId, string userId) =>
        Admins(organizationId).AnyAsync(m => m.UserId != userId);

    // Active → Removed, in the database, only for rows still Active: two admins removing the same person can't both
    // go ahead. With the Admin role, the claim also requires someone else to be an active admin here, in the same
    // statement: the rule holds in the write itself, not only in the check before it. Without it, the claim reads no
    // admin row at all (a teacher's or student's removal stays clear of the admins' lock).
    private Task<int> ClaimAsync(int organizationId, string userId, List<int> ids, bool admin, string byUserId, DateTime now)
    {
        IQueryable<Membership> rows = db.Memberships
            .Where(m => ids.Contains(m.Id) && m.OrganizationId == organizationId && m.Status == MembershipStatus.Active);
        if (admin)
        {
            rows = rows.Where(m => db.Memberships.Any(o => o.OrganizationId == organizationId && o.Role == MembershipRole.Admin &&
                                                           o.Status == MembershipStatus.Active && o.UserId != userId));
        }
        return rows.ExecuteUpdateAsync(set => set
            .SetProperty(m => m.Status, MembershipStatus.Removed)
            .SetProperty(m => m.RemovedAt, now)
            .SetProperty(m => m.RemovedById, byUserId));
    }

    // The school's other admins hear that one was removed, as when one is made (the owner's decision): not the person
    // removed, who has their own message, nor the admin who did it. Read after the claim, so never the one removed.
    // roles: every role removed; groups: how many of their groups have no teacher now (the other admins choose one).
    // Each admin's in their own language (Greek step 6).
    private async Task TellOtherAdminsAsync(
        int organizationId, string school, ApplicationUser person, IReadOnlyList<MembershipRole> roles, int groups, string byUserId)
    {
        var others = await Admins(organizationId)
            .Where(m => m.UserId != person.Id && m.UserId != byUserId)
            .Select(m => m.UserId).ToListAsync();
        bool self = byUserId == person.Id;
        // Loaded whole (one row) so the name is ApplicationUser.FullName, not a second copy of its format.
        string? by = self ? null : (await db.Users.AsNoTracking().SingleAsync(u => u.Id == byUserId)).FullName;
        bool many = roles.Distinct().Count() > 1;
        await notifications.AddAsync(others, organizationId, NotificationKind.AdminNotice, Wording.Of(c =>
        {
            string what = DisplayNames.RolesInSentence(roles, article: true, c);
            string text = self
                ? many
                    ? ResourceText.Format<NotificationsText>("Notice.Admins.RemovedSelf.Roles", c, school, person.FullName, what)
                    : ResourceText.Format<NotificationsText>("Notice.Admins.RemovedSelf.Role", c, school, person.FullName, what)
                : many
                    ? ResourceText.Format<NotificationsText>("Notice.Admins.Removed.Roles", c, school, by, person.FullName, what)
                    : ResourceText.Format<NotificationsText>("Notice.Admins.Removed.Role", c, school, by, person.FullName, what);
            return groups > 0 ? text + " " + ResourceText.Plural<NotificationsText>("Notice.Admins.NoTeacher", groups, c) : text;
        }), $"/admin/{organizationId}/members");
    }

    // The last admin stays one: refused for the whole form (it's about the school, not about a tick).
    private ServiceResult LastAdmin(string name, bool self) =>
        ServiceResult.Fail(self ? T["Remove.LastAdmin.Self"] : T["Remove.LastAdmin.Them", name]);

    // Whether the student still owes this school anything (after the removal billed what they attended). In memory:
    // SQLite (the tests) can't sum decimals.
    private async Task<bool> OwesAsync(int organizationId, string userId) =>
        (await db.Charges.AsNoTracking().Include(c => c.Payments)
            .Where(c => c.OrganizationId == organizationId && c.StudentId == userId).ToListAsync())
        .Sum(c => c.Balance) > 0;

    // The memberships to remove (read only: the removal claims them in the database), or why not.
    private async Task<(List<Membership>? Removing, ServiceResult? Refusal)> RemovableAsync(
        int organizationId, string userId, IReadOnlyCollection<MembershipRole> roles)
    {
        if (roles.Count == 0)
        {
            return (null, ServiceResult.Fail(T["Remove.TickRoles"], RolesField));
        }

        var memberships = await db.Memberships.AsNoTracking().Include(m => m.User)
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId).ToListAsync();
        if (memberships.Count == 0)
        {
            return (null, ServiceResult.Fail(T["Person.NotFound"]));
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
                    return (null, AlreadyRemoved(name, [role]));
                case MembershipStatus.Active:
                    removing.Add(membership);
                    break;
                default:
                    return (null, ServiceResult.Fail(T["Remove.NotRole", name, DisplayNames.RolesInSentence([role], article: true, Culture)], RolesField));
            }
        }

        return (removing, null);
    }

    private ServiceResult AlreadyRemoved(string name, IReadOnlyCollection<MembershipRole> roles) =>
        ServiceResult.Fail(T[roles.Distinct().Count() == 1 ? "Remove.Already.One" : "Remove.Already.Other",
            name, DisplayNames.RolesInSentence(roles, article: true, Culture)]);

    // Their places end (as Unenrol does) and their discounts here go: a returning student's are decided again.
    // Charges, payments and past check-ins stay. Returns how many upcoming check-ins were cancelled: the student hears
    // about them in the removal's one message, not one notification each. The caller saves.
    private async Task<int> RemoveStudentSideAsync(int organizationId, string userId)
    {
        var enrolments = await db.Enrolments.Include(e => e.Course)
            .Where(e => e.OrganizationId == organizationId && e.StudentId == userId).ToListAsync();
        int cancelled = 0;
        foreach (Enrolment enrolment in enrolments)
        {
            cancelled += await EnrolmentService.EndAsync(db, notifications: null, clock, enrolment);
        }

        db.StudentDiscounts.RemoveRange(
            await db.StudentDiscounts.Where(d => d.OrganizationId == organizationId && d.StudentId == userId).ToListAsync());
        return cancelled;
    }

    // They stop teaching their groups here (Q3: automatically; the classes stay and the schedule shows "no teacher
    // yet"), come off the courses' teacher lists and lose their availability here. As when a course's teacher list
    // changes, nobody else is told: a group's students aren't told when its teacher changes, and the teacher hears
    // about the whole removal at once (B6 step 4). Returns the groups that have no teacher now (their titles, by
    // course). The caller saves.
    //
    // Known gap, accepted: a group or course form saved at exactly the same moment, having read the teacher before
    // this commits, can put them back (UpdateGroupAsync sets the teacher it was posted; the course form's check that
    // teachers are approved ran before the claim). The group then shows someone who isn't a teacher here any more,
    // until an admin chooses another; they don't regain any access. Locking every group and course a removal might touch
    // would cost more than this rare double edit is worth.
    private async Task<List<CourseGroup>> RemoveTeacherSideAsync(int organizationId, string userId)
    {
        var groups = await db.CourseGroups.Include(g => g.Course).Where(g => g.OrganizationId == organizationId && g.TeacherId == userId).ToListAsync();
        foreach (CourseGroup group in groups)
        {
            group.TeacherId = null;
        }

        db.CourseTeachers.RemoveRange(
            await db.CourseTeachers.Where(t => t.Course!.OrganizationId == organizationId && t.TeacherId == userId).ToListAsync());
        db.TeacherAvailability.RemoveRange(
            await db.TeacherAvailability.Where(a => a.OrganizationId == organizationId && a.TeacherId == userId).ToListAsync());
        return groups.OrderBy(g => g.Course!.Name).ThenBy(g => g.Name).ToList();
    }

    // ---- Making someone an admin (B6 step 6, Q1: several admins per school) ----

    public async Task<List<Membership>> GetHeldRolesAsync(int organizationId, string userId) =>
        // Ordered in memory: the database would order the stored text (Student before Teacher).
        (await db.Memberships.AsNoTracking().Include(m => m.User)
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId && m.Status == MembershipStatus.Active)
            .ToListAsync())
        .OrderBy(m => m.Role).ToList();

    // An admin gives an approved teacher or student here the Admin role too: decided now, by them, so the Admin
    // membership is Active at once (nobody can ask to be an admin: JoinAsync refuses it). Their other roles stay. If
    // they had an Admin row before (removed, or any other state a row can be in), that row is re-used: the unique
    // index allows one row per person, organisation and role. They're told on their bell, saved with the change; no
    // email (the plan's choice).
    //
    // Two admins at once: the unique index refuses the second new row, and re-using a row is a conditional update
    // (only while it isn't Active), so only one goes ahead and only one notification is made; the other is told
    // they're already an admin. Who made them one is recorded (DecidedById), and the school's other admins are told.
    //
    // Known gap, accepted: a removal of their teacher or student role committing at the same moment can leave them an
    // admin only. Both admins asked for what happened; the People table shows it.
    public async Task<ServiceResult> MakeAdminAsync(int organizationId, string userId, string byUserId)
    {
        var memberships = await db.Memberships.AsNoTracking().Include(m => m.User)
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId).ToListAsync();
        if (memberships.Count == 0)
        {
            // Someone of another organisation (a changed address) gets the same answer as nobody at all.
            return ServiceResult.Fail(T["Person.NotFound"]);
        }

        string name = memberships[0].User!.FullName;
        Membership? admin = memberships.FirstOrDefault(m => m.Role == MembershipRole.Admin);
        if (admin?.Status == MembershipStatus.Active)
        {
            return AlreadyAdmin(name);
        }
        var kept = memberships.Where(m => m.Role != MembershipRole.Admin && m.Status == MembershipStatus.Active)
            .Select(m => m.Role).Order().ToList();
        if (kept.Count == 0)
        {
            // Waiting for approval, turned down or removed: only an approved teacher or student can be made an admin.
            return ServiceResult.Fail(T["MakeAdmin.NotMember", name]);
        }

        string school = await db.Organizations.Where(o => o.Id == organizationId).Select(o => o.Name).SingleAsync();
        // Loaded whole (one row) so the name is ApplicationUser.FullName, not a second copy of its format.
        string by = (await db.Users.AsNoTracking().SingleAsync(u => u.Id == byUserId)).FullName;
        // The school's other admins hear about it too (the owner's decision): not the new admin, who has their own
        // message, nor the admin who did it. Only this school's.
        var otherAdmins = await db.Memberships.Live()
            .Where(m => m.OrganizationId == organizationId && m.Role == MembershipRole.Admin && m.UserId != userId && m.UserId != byUserId)
            .Select(m => m.UserId).ToListAsync();
        DateTime now = Now;
        bool adding = false;
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            if (admin == null)
            {
                admin = new Membership
                {
                    UserId = userId, OrganizationId = organizationId, Role = MembershipRole.Admin,
                    Status = MembershipStatus.Active, RequestedAt = now, DecidedAt = now, DecidedById = byUserId,
                };
                db.Memberships.Add(admin);
                adding = true;
            }
            else
            {
                // As ApproveAsync: RemovedAt and any rejection stay, as history.
                int claimed = await db.Memberships
                    .Where(m => m.Id == admin.Id && m.OrganizationId == organizationId && m.Status != MembershipStatus.Active)
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(m => m.Status, MembershipStatus.Active)
                        .SetProperty(m => m.DecidedAt, now)
                        .SetProperty(m => m.DecidedById, byUserId));
                if (claimed == 0)
                {
                    await transaction.RollbackAsync();
                    return AlreadyAdmin(name);
                }
            }
            // With the new row (the unique index refuses a second one, and this with it) or after the claim.
            MembershipHistory.Add(db, admin, MembershipEventKind.MadeAdmin, now, byUserId);
            // Each in their own language (Greek step 6).
            await notifications.AddAsync([userId], organizationId, NotificationKind.MadeAdmin,
                Wording.Of(c => ResourceText.Format<NotificationsText>("Notice.MadeAdmin", c, school)), $"/admin/{organizationId}/members");
            await notifications.AddAsync(otherAdmins, organizationId, NotificationKind.AdminNotice,
                Wording.Of(c => ResourceText.Format<NotificationsText>("Notice.Admins.Made", c, school, by, name)), $"/admin/{organizationId}/members");
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException) when (adding)
        {
            // The unique index: another admin's new row was saved first. Anything else is a real error. No explicit
            // rollback: disposing the transaction does it, and a rollback that failed here would hide the real error.
            db.ChangeTracker.Clear();
            if (!await db.Memberships.AnyAsync(m => m.OrganizationId == organizationId && m.UserId == userId &&
                                                    m.Role == MembershipRole.Admin && m.Status == MembershipStatus.Active))
            {
                throw;
            }
            return AlreadyAdmin(name);
        }

        return ServiceResult.Ok(T[kept.Count == 1 ? "MakeAdmin.Done.One" : "MakeAdmin.Done.Other", name,
            DisplayNames.RolesInSentence(kept, culture: Culture)]);
    }

    private ServiceResult AlreadyAdmin(string name) => ServiceResult.Fail(T["MakeAdmin.Already", name]);

    // Filtering by organisation too means an admin can never decide on another organisation's requests.
    // Read only: the decision itself is a conditional update (ApproveAsync, RejectAsync).
    private Task<Membership?> FindForDecisionAsync(int organizationId, int membershipId) =>
        db.Memberships.AsNoTracking()
            .Include(m => m.User)
            .FirstOrDefaultAsync(m => m.Id == membershipId && m.OrganizationId == organizationId);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
}
