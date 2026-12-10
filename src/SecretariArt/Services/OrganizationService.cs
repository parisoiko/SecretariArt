using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;

namespace SecretariArt.Services;

public record OrganizationRequest(string Name, OrganizationType Type, string City, string ContactEmail, string? ContactPhone);

public interface IOrganizationService
{
    Task<ServiceResult> RequestAsync(string userId, OrganizationRequest request);
    Task<List<Organization>> GetPendingAsync();
    Task<ServiceResult> ApproveAsync(int organizationId);
    Task<ServiceResult> RejectAsync(int organizationId, string reason);
    Task<List<Organization>> GetAllAsync(OrganizationStatus? status);
    Task<Organization?> FindAsync(int organizationId);
    Task<Organization?> FindPendingRequestAsync(int organizationId);
    Task<string> RegenerateInviteCodeAsync(int organizationId);
}

public class OrganizationService(
    SecretariArtDbContext db, IInviteCodeGenerator codes, TimeProvider clock, INotificationService notifications) : IOrganizationService
{
    // Enough for a real person; stops one account from flooding the platform admins with requests.
    public const int MaxPendingRequestsPerUser = 3;

    public async Task<ServiceResult> RequestAsync(string userId, OrganizationRequest request)
    {
        int pending = await db.Organizations
            .CountAsync(o => o.RequestedById == userId && o.Status == OrganizationStatus.Pending);
        if (pending >= MaxPendingRequestsPerUser)
        {
            return ServiceResult.Fail($"You already have {DisplayNames.Plural(pending, "request")} waiting for approval.");
        }

        string name = request.Name.Trim();
        var taken = await db.Organizations.Where(o => o.Status != OrganizationStatus.Rejected).Select(o => o.Name).ToListAsync();
        if (taken.Any(n => TextMatch.SameName(n, name)))
        {
            return ServiceResult.Fail("An organisation with this name already exists or is waiting for approval.", nameof(OrganizationRequest.Name));
        }

        db.Organizations.Add(new Organization
        {
            Name = name,
            Type = request.Type,
            City = request.City.Trim(),
            ContactEmail = request.ContactEmail.Trim(),
            ContactPhone = string.IsNullOrWhiteSpace(request.ContactPhone) ? null : request.ContactPhone.Trim(),
            RequestedById = userId,
            RequestedAt = Now,
        });
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public Task<List<Organization>> GetPendingAsync() =>
        db.Organizations
            .Where(o => o.Status == OrganizationStatus.Pending)
            .Include(o => o.RequestedBy)
            .OrderBy(o => o.RequestedAt)
            .ToListAsync();

    // Every organisation and past decision, for the platform admin's overview. Newest decisions first.
    public Task<List<Organization>> GetAllAsync(OrganizationStatus? status) =>
        db.Organizations.AsNoTracking()
            .Where(o => status == null || o.Status == status)
            .Include(o => o.RequestedBy)
            .OrderByDescending(o => o.ReviewedAt ?? o.RequestedAt)
            .ToListAsync();

    // Step 7 (email notifications): the requester is told, bell and email, in the same save. The decision is claimed
    // with a conditional update (only while the request is still Pending), so two platform admins deciding at once
    // make one decision and one notice. The notice belongs to the requested organisation (OrganizationId), turned
    // down or not: see NotificationKind.OrganizationTurnedDown.
    public async Task<ServiceResult> ApproveAsync(int organizationId)
    {
        Organization? organization = await db.Organizations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == organizationId);
        if (CannotDecide(organization) is { } refusal)
        {
            return refusal;
        }

        DateTime now = Now;
        string code = await NewUniqueCodeAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!await ClaimAsync(organizationId, OrganizationStatus.Active, now, code, null))
        {
            await transaction.RollbackAsync();
            return AlreadyHandled;
        }

        // Whoever asked for the organisation becomes its first admin.
        db.Memberships.Add(new Membership
        {
            UserId = organization!.RequestedById,
            OrganizationId = organization.Id,
            Role = MembershipRole.Admin,
            Status = MembershipStatus.Active,
            RequestedAt = organization.RequestedAt,
            DecidedAt = now,
        });
        await notifications.AddAsync([organization.RequestedById], organization.Id, NotificationKind.OrganizationApproved,
            DisplayNames.Truncate($"{organization.Name}: your organisation was approved, and you're its admin. To " +
                                  "invite your teachers and students, share its invite code from Members.", TextLimits.Long), "/");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> RejectAsync(int organizationId, string reason)
    {
        Organization? organization = await db.Organizations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == organizationId);
        if (CannotDecide(organization) is { } refusal)
        {
            return refusal;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return ServiceResult.Fail("Give a reason, so the requester knows why.", RejectionReasons.Field);
        }

        string reasonGiven = reason.Trim();
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!await ClaimAsync(organizationId, OrganizationStatus.Rejected, Now, null, reasonGiven))
        {
            await transaction.RollbackAsync();
            return AlreadyHandled;
        }
        // The reason goes to the requester, never to the log. A long one is cut on the bell; Home shows it whole.
        await notifications.AddAsync([organization!.RequestedById], organization.Id, NotificationKind.OrganizationTurnedDown,
            DisplayNames.Truncate($"{organization.Name}: your request to register this organisation was turned down. The reason given: “{reasonGiven}”",
                TextLimits.Long), "/");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return ServiceResult.Ok($"The request for {organization.Name} was rejected.");
    }

    // Decides the request only while it is still Pending; false when another decision got there first.
    private async Task<bool> ClaimAsync(int organizationId, OrganizationStatus status, DateTime now, string? inviteCode, string? reason)
    {
        int claimed = await db.Organizations
            .Where(o => o.Id == organizationId && o.Status == OrganizationStatus.Pending)
            .ExecuteUpdateAsync(set => set
                .SetProperty(o => o.Status, status)
                .SetProperty(o => o.ReviewedAt, now)
                .SetProperty(o => o.InviteCode, inviteCode)
                .SetProperty(o => o.RejectionReason, reason));
        if (claimed == 1)
        {
            db.AsStored(db.Organizations.Local.FirstOrDefault(o => o.Id == organizationId), o =>
            {
                o.Status = status;
                o.ReviewedAt = now;
                o.InviteCode = inviteCode;
                o.RejectionReason = reason;
            });
        }
        return claimed == 1;
    }

    private static readonly ServiceResult AlreadyHandled = ServiceResult.Fail("This request has already been handled.");

    private static ServiceResult? CannotDecide(Organization? organization) => organization switch
    {
        null => ServiceResult.Fail("We couldn't find that request."),
        { Status: not OrganizationStatus.Pending } => AlreadyHandled,
        _ => null,
    };

    // A request still waiting for a decision, with who sent it (for the reject page).
    public Task<Organization?> FindPendingRequestAsync(int organizationId) =>
        db.Organizations.AsNoTracking()
            .Include(o => o.RequestedBy)
            .FirstOrDefaultAsync(o => o.Id == organizationId && o.Status == OrganizationStatus.Pending);

    public Task<Organization?> FindAsync(int organizationId) =>
        db.Organizations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == organizationId);

    // Lets an admin invalidate a code that has been shared too widely.
    public async Task<string> RegenerateInviteCodeAsync(int organizationId)
    {
        Organization organization = await db.Organizations.SingleAsync(o => o.Id == organizationId);
        organization.InviteCode = await NewUniqueCodeAsync();
        await db.SaveChangesAsync();
        return organization.InviteCode;
    }

    private async Task<string> NewUniqueCodeAsync()
    {
        // 31^8 possible codes, so a clash is extremely unlikely; checking keeps the unique index happy anyway.
        string code;
        do
        {
            code = codes.NewCode();
        }
        while (await db.Organizations.AnyAsync(o => o.InviteCode == code));
        return code;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
}
