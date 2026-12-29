using SecretariArt.Models;

namespace SecretariArt.Data;

// The one way to record a membership event (membership history, step 3): every service that changes a membership calls
// it, so a new kind of change can't forget its event. Call it after the change's claim succeeded and before the save
// that commits the change, inside its transaction: the event is saved with the change, and a change that is rolled back
// (a lost race, a failed save) records nothing.
public static class MembershipHistory
{
    // membership: the row it happened to, as the service has it. An existing row is referred to by its id only (the copy
    // may be untracked: attaching it would save it again); a new row (Id 0, just added to this context) by reference, so
    // both are inserted in the same save.
    public static MembershipEvent Add(SecretariArtDbContext db, Membership membership, MembershipEventKind kind, DateTime at,
        string? byId, string? reason = null)
    {
        var entry = new MembershipEvent
        {
            OrganizationId = membership.OrganizationId,
            UserId = membership.UserId,
            Role = membership.Role,
            Kind = kind,
            At = at,
            ById = byId,
            Reason = kind == MembershipEventKind.TurnedDown ? reason : null,
        };
        if (membership.Id == 0)
        {
            entry.Membership = membership;
        }
        else
        {
            entry.MembershipId = membership.Id;
        }
        db.MembershipEvents.Add(entry);
        return entry;
    }
}
