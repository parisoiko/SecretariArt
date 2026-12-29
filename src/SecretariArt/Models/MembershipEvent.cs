namespace SecretariArt.Models;

// One thing that happened to one role of one person at one school (membership history, step 3; plan
// docs/plans/2026-12-28-membership-history-and-cleanup.md, part B). Facts only: the pages word them in their own
// language (Kind, Role, ById's current name, At in school time), never stored text. Added with the change itself, in
// its transaction, after its claim succeeded (MembershipHistory.Add), so a decision that lost a race records nothing.
// Only read for showing: what someone can do now is the Membership row's, never this table's.
public class MembershipEvent
{
    public int Id { get; set; }

    // The school whose history this is: every query filters by it (from the route).
    public int OrganizationId { get; set; }
    public Organization? Organization { get; set; }

    // The membership row (person + school + role) it happened to. Goes with it.
    public int MembershipId { get; set; }
    public Membership? Membership { get; set; }

    // The person, and the role: copies of the membership's, so a school's history is read without joining it.
    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    public MembershipRole Role { get; set; }

    public MembershipEventKind Kind { get; set; }

    // UTC, from TimeProvider.
    public DateTime At { get; set; }

    // Who did it: the person (asking), the admin (deciding, removing, making admin), themselves (removing themselves).
    // Null for a school's first admin (the platform approved the school; platform staff aren't named to schools) and for
    // old decisions whose decider wasn't kept.
    public string? ById { get; set; }
    public ApplicationUser? By { get; set; }

    // A turn-down's reason, each time (owner, Q5): an admin's words about a person, shown to that school's admins only.
    public string? Reason { get; set; }

    // Filled in from what the membership rows kept before history was recorded (owner, Q4): the latest of each, not the
    // full story ("earlier changes weren't recorded one by one").
    public bool FromBefore { get; set; }
}

// Stored as text (string enum): append new kinds, never rename one.
public enum MembershipEventKind
{
    // A first request to join (a new membership row).
    Asked,

    // The row re-opened: asked again after being turned down, or after being removed.
    AskedAgainAfterTurnDown,
    AskedAgainAfterRemoval,

    // An admin approved a request (also a turned-down one, after all).
    Approved,

    // An admin turned a request down; Reason holds why.
    TurnedDown,

    // An admin took the role away, or the person gave it up themselves (ById = the person).
    Removed,

    // An admin gave an approved teacher or student the Admin role.
    MadeAdmin,

    // The person who asked for the school became its first admin when the platform approved it.
    FirstAdmin,
}
