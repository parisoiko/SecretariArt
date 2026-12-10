namespace SecretariArt.Models;

// A school, studio or art space using SecretariArt. Created on request and approved by a platform admin.
public class Organization
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public OrganizationType Type { get; set; }
    public string City { get; set; } = "";
    public string ContactEmail { get; set; } = "";
    public string? ContactPhone { get; set; }

    // Email notifications step 8 (owner, Q4 A): where replies to this school's emails go (their Reply-To), set by its
    // admins on Settings. Optional: without it the emails' footer says replies aren't read. One plain address, stored
    // trimmed (OrganizationService.SaveOfficeEmailAsync checks it as EmailMime will). Not ContactEmail: that is the
    // requester's address for the platform admins, never shown to the school's families.
    public string? OfficeEmail { get; set; }

    // As long as an account's email address may be (Identity's own column).
    public const int OfficeEmailMaxLength = 256;

    public OrganizationStatus Status { get; set; } = OrganizationStatus.Pending;

    // Handed out by the organisation's admins; people use it to ask to join. Only set once approved.
    public string? InviteCode { get; set; }

    public string RequestedById { get; set; } = "";
    public ApplicationUser? RequestedBy { get; set; }
    public DateTime RequestedAt { get; set; }
    public DateTime? ReviewedAt { get; set; }

    // Shown to the requester, so a rejected request isn't a dead end.
    public string? RejectionReason { get; set; }

    public List<Membership> Memberships { get; set; } = [];
}

public enum OrganizationType
{
    DramaSchool,
    Conservatoire,
    DanceSchool,
    MusicSchool,
    Atelier,
    RehearsalSpace,
    Other,
}

public enum OrganizationStatus
{
    Pending,
    Active,
    Rejected,
}
