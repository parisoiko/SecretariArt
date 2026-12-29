using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using SecretariArt.Client.Text;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;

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

    // Step 8: the school's office email, where replies to its emails go (Reply-To). Empty clears it. changedById: the
    // admin who changed it (the school's other admins are told who).
    Task<ServiceResult> SaveOfficeEmailAsync(int organizationId, string? officeEmail, string changedById);
}

public partial class OrganizationService(
    SecretariArtDbContext db, IInviteCodeGenerator codes, TimeProvider clock, INotificationService notifications,
    IEmailOutbox outbox, IStringLocalizer<AccountText> text, IStringLocalizer<AdminText> T) : IOrganizationService
{
    // Enough for a real person; stops one account from flooding the platform admins with requests.
    public const int MaxPendingRequestsPerUser = 3;

    public async Task<ServiceResult> RequestAsync(string userId, OrganizationRequest request)
    {
        int pending = await db.Organizations
            .CountAsync(o => o.RequestedById == userId && o.Status == OrganizationStatus.Pending);
        if (pending >= MaxPendingRequestsPerUser)
        {
            return ServiceResult.Fail(text.Plural("Request.Refused.TooMany", pending));
        }

        string name = request.Name.Trim();
        // Step 8 review: the name goes into the sender of every email the school sends. Invisible characters (a
        // zero-width space, the right-to-left override) could hide "SecretariArt" from the approval page's check or
        // reverse how the sender reads, and line breaks have no place in a name.
        if (InvisibleCharacters().IsMatch(name))
        {
            return ServiceResult.Fail(text["Request.Refused.Invisible"], nameof(OrganizationRequest.Name));
        }
        var taken = await db.Organizations.Where(o => o.Status != OrganizationStatus.Rejected).Select(o => o.Name).ToListAsync();
        if (taken.Any(n => TextMatch.SameName(n, name)))
        {
            return ServiceResult.Fail(text["Request.Refused.Taken"], nameof(OrganizationRequest.Name));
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

        // Whoever asked for the organisation becomes its first admin. Recorded with no one as its decider: the
        // platform approved the school, and platform staff aren't named to schools (membership history, step 3).
        var firstAdmin = new Membership
        {
            UserId = organization!.RequestedById,
            OrganizationId = organization.Id,
            Role = MembershipRole.Admin,
            Status = MembershipStatus.Active,
            RequestedAt = organization.RequestedAt,
            DecidedAt = now,
        };
        db.Memberships.Add(firstAdmin);
        MembershipHistory.Add(db, firstAdmin, MembershipEventKind.FirstAdmin, now, byId: null);
        await notifications.AddAsync([organization.RequestedById], organization.Id, NotificationKind.OrganizationApproved,
            Wording.Of(c => ResourceText.Format<NotificationsText>("Notice.Organization.Approved", c, organization.Name)), "/");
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
            return ServiceResult.Fail(T["Platform.GiveReason"], RejectionReasons.Field);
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
            Wording.Quoting((c, quoted) => ResourceText.Format<NotificationsText>("Notice.Organization.TurnedDown", c, organization.Name, quoted), reasonGiven), "/");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return ServiceResult.Ok(T["Platform.Rejected", organization.Name]);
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

    // The answers to the platform admin who decided, in their language (Greek step 5); the requester's notice above
    // in their own language (Greek step 6).
    private ServiceResult AlreadyHandled => ServiceResult.Fail(T["Platform.AlreadyHandled"]);

    private ServiceResult? CannotDecide(Organization? organization) => organization switch
    {
        null => ServiceResult.Fail(T["Platform.RequestNotFound"]),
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

    // Trimmed, and checked as the email will use it: one plain address (EmailMime.IsOneAddress, what a Reply-To must
    // be) that also looks like one to a person (EmailAddressAttribute, as on the other forms). So a saved office email
    // can never make the school's emails fail, and nothing but an address goes into the header. The organisation
    // comes from the page's route (the OrganizationAdmin policy checked it); only its own row is changed.
    // A change is announced (step 8 review, decided overnight for the owner, to confirm): whoever controls the office
    // email reads every reply to the school's emails, so a stolen admin session pointing it elsewhere must not go
    // unnoticed. The school's other admins get a bell and an email (OfficeEmailChanged: can't be turned off, never
    // held back by the daily limit), and the old address, if there was one, a short email saying it was replaced
    // (from the school, with no Reply-To: never the new address). All in the save that changes it.
    public async Task<ServiceResult> SaveOfficeEmailAsync(int organizationId, string? officeEmail, string changedById)
    {
        string? address = string.IsNullOrWhiteSpace(officeEmail) ? null : officeEmail.Trim();
        if (address is { Length: > Organization.OfficeEmailMaxLength })
        {
            return ServiceResult.Fail(T["Settings.UpTo", Organization.OfficeEmailMaxLength], nameof(Organization.OfficeEmail));
        }
        if (address != null && (!EmailMime.IsOneAddress(address) || !new EmailAddressAttribute().IsValid(address)))
        {
            return ServiceResult.Fail(T[InvalidOfficeEmail], nameof(Organization.OfficeEmail));
        }

        Organization? organization = await db.Organizations.FirstOrDefaultAsync(o => o.Id == organizationId);
        if (organization == null)
        {
            return ServiceResult.Fail(T["Settings.OrganizationNotFound"]);
        }
        string? old = organization.OfficeEmail;
        organization.OfficeEmail = address;
        // The same address, perhaps written differently: nothing to announce.
        if (!string.Equals(old, address, StringComparison.OrdinalIgnoreCase))
        {
            await AnnounceOfficeEmailAsync(organization, old, address, changedById);
        }
        await db.SaveChangesAsync();
        return ServiceResult.Ok(address == null ? T["Settings.Saved.NoReplies"] : T["Settings.Saved.Replies", address]);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]")]
    private static partial System.Text.RegularExpressions.Regex InvisibleCharacters();

    private async Task AnnounceOfficeEmailAsync(Organization organization, string? old, string? address, string changedById)
    {
        string school = organization.Name;
        string? who = await db.Users.Where(u => u.Id == changedById).Select(u => u.FirstName + " " + u.LastName).SingleOrDefaultAsync();
        // Each admin's in their own language (Greek step 6).
        Wording text = Wording.Of(c =>
        {
            string by = who ?? ResourceText.Get<NotificationsText>("Notice.Office.SomeAdmin", c);
            return (old, address) switch
            {
                (null, _) => ResourceText.Format<NotificationsText>("Notice.Office.Set", c, school, by, address),
                (_, null) => ResourceText.Format<NotificationsText>("Notice.Office.Removed", c, school, by, old),
                _ => ResourceText.Format<NotificationsText>("Notice.Office.Changed", c, school, by, old, address),
            };
        });
        List<string> others = await db.Memberships.Approved(MembershipRole.Admin)
            .Where(m => m.OrganizationId == organization.Id && m.UserId != changedById).Select(m => m.UserId).ToListAsync();

        // At most OfficeChangeEmailsADay of these emails a day to any one admin or address from this school (step 8
        // review): flipping the address back and forth (A, B, A, …) mustn't flood either inbox. Past it, admins get
        // the bell alone and an old address nothing.
        IQueryable<OutgoingEmail> today = db.OutgoingEmails.Where(e => e.Kind == NotificationKind.OfficeEmailChanged &&
            e.OrganizationId == organization.Id && e.CreatedAt >= EmailDigest.SchoolDayStart(Now));
        var emailedToday = await today.Where(e => e.UserId != null && others.Contains(e.UserId))
            .GroupBy(e => e.UserId).Select(g => new { UserId = g.Key!, Count = g.Count() }).ToListAsync();
        HashSet<string> full = [.. emailedToday.Where(e => e.Count >= OfficeChangeEmailsADay).Select(e => e.UserId)];

        string url = $"/admin/{organization.Id}/settings";
        foreach (bool emailed in new[] { true, false })
        {
            List<string> people = [.. others.Where(id => full.Contains(id) != emailed)];
            if (people.Count > 0)
            {
                await notifications.AddAsync(people, organization.Id, NotificationKind.OfficeEmailChanged, text, url, sendEmail: emailed);
            }
        }
        if (old != null && await today.CountAsync(e => e.UserId == null && e.To == old) < OfficeChangeEmailsADay)
        {
            await outbox.QueueAsync(old, OldOfficeNotice(school, old, Languages.Culture(Languages.Of(CultureInfo.CurrentUICulture))), NotificationKind.OfficeEmailChanged, null, organization.Id);
        }
    }

    // See AnnounceOfficeEmailAsync.
    public const int OfficeChangeEmailsADay = 3;

    // To the address that was the office email. It names neither the admin nor the new address: whoever reads this
    // inbox may no longer be at the school. In the language of the admin who changed it (Greek step 7): the address
    // belongs to the school's office, not to an account with a language of its own, and the admin is the school.
    public static EmailContent OldOfficeNotice(string school, string old, CultureInfo culture)
    {
        string Word(string key) => ResourceText.Format<EmailsText>(key, culture, school, old);
        return new()
        {
            Subject = Word("OldOffice.Subject"),
            Greeting = EmailContent.Greet(null, Languages.Of(culture)),
            Paragraphs = [Word("OldOffice.Text")],
            Why = Word("OldOffice.Why"),
            School = school,
            // From the school; replies aren't read (the footer says so, and asks them to contact the school).
            FromSchool = true,
            Language = Languages.Of(culture),
        };
    }

    // One address only (no names, no lists): what a Reply-To header can carry.
    // The key of the refusal (AdminText), worded in the admin's language.
    public const string InvalidOfficeEmail = "Settings.InvalidOfficeEmail";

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
