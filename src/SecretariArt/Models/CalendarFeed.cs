namespace SecretariArt.Models;

// Calendar milestone, step 2 (docs/plans/2026-12-15-calendar-export.md, default 7): a person's subscription link, the
// address their calendar app fetches (/calendar/{Token}.ics) without signing in. At most one per person (UserId is the
// key): "Make a new link" replaces the token, "Turn off" deletes the row, and the old address then answers 404 like
// one that never existed. Per person, for all their schools (the feed is built from their live memberships each time),
// so there's no OrganizationId, like EmailPreference.
//
// The token is stored as it is, not hashed, so My schedule can show the link again (a laptop added after the phone);
// a hash would mean a new link, and the phone's copy would stop. Anyone who can read this table can already read every
// timetable it would show.
public class CalendarFeed
{
    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    // 32 random bytes, base64url (43 characters).
    public string Token { get; set; } = "";

    public DateTime CreatedAt { get; set; }
}
