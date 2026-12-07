namespace SecretariArt.Models;

// A person's role in one organisation. The same person can be a Teacher in one organisation and a Student in another
// (or both in the same one): every role is its own membership, approved separately.
public class Membership
{
    public int Id { get; set; }

    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    public int OrganizationId { get; set; }
    public Organization? Organization { get; set; }

    public MembershipRole Role { get; set; }
    public MembershipStatus Status { get; set; } = MembershipStatus.Pending;

    public DateTime RequestedAt { get; set; }
    public DateTime? DecidedAt { get; set; }

    // The admin who made the last decision on this row (B6 step 6): approved it, turned it down, or made the person
    // an admin. Null for decisions made before it was recorded, for an organisation's first admin (the platform
    // approved the organisation), and once a removed person asks again. Kept when a turned-down person asks again,
    // so the request can say who turned it down.
    public string? DecidedById { get; set; }
    public ApplicationUser? DecidedBy { get; set; }

    // Kept when the person asks again (the same row is re-opened), so the admin sees they were turned away before
    // and why, and so the waiting time before asking again can be enforced.
    public DateTime? LastRejectedAt { get; set; }
    public string? RejectionReason { get; set; }

    // B6: an admin took this role away (Status Removed). The row stays rather than being deleted, so the history
    // survives (who was here, why a balance belongs to someone) and the row is re-used if the person comes back.
    public DateTime? RemovedAt { get; set; }
    public string? RemovedById { get; set; }
    public ApplicationUser? RemovedBy { get; set; }

    // What grants anything: approved, in an organisation that is itself active (not awaiting approval, not rejected).
    // For lists already loaded with their Organization; queries use MembershipQueries.Live(). Not stored (no setter).
    public bool IsLive => Status == MembershipStatus.Active && Organization?.Status == OrganizationStatus.Active;
}

public enum MembershipRole
{
    Admin,
    Teacher,
    Student,
}

public enum MembershipStatus
{
    Pending,
    Active,
    Rejected,

    // Was Active until an admin removed it (B6). Grants nothing, like every status but Active.
    Removed,
}
