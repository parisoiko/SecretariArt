namespace SecretariArt.Models;

// Email notifications step 5 (owner, Q3 A): one kind of email a person turned off. A row means "don't email me this
// kind"; no row means it's sent (everything is on to start with). One list per person, for every school they belong to
// (owner: preferences are about their inbox, not about a school), so there's no OrganizationId. Only kinds that
// NotificationEmails marks as optional are ever stored or read: a row for any other kind changes nothing.
// The bell keeps everything whatever is here.
public class EmailPreference
{
    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    // Stored as text, like NotificationKind everywhere.
    public NotificationKind Kind { get; set; }

    public DateTime TurnedOffAt { get; set; }
}
