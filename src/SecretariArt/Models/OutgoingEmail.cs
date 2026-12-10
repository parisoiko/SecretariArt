namespace SecretariArt.Models;

// What an outgoing email is about. Kept on the row after its body is cleared (who was told what, and when).
public enum EmailKind
{
    // "You're no longer a student at …" (MembershipService.RemoveAsync, RemovalNotice).
    Removed
}

// Queued: waiting for its next try (NextAttemptAt). Sending: a worker has claimed it (until NextAttemptAt, the lease).
// Sent, or Failed after the last try.
public enum OutgoingEmailStatus
{
    Queued,
    Sending,
    Sent,
    Failed
}

// Email notifications step 2: one email waiting to leave, or that left (the outbox). Written in the same save as the
// change it tells of (IEmailOutbox.Queue), so an email exists exactly when its change does, and sent afterwards by
// EmailWorker (EmailOutboxSender), retried with back-off. Account emails with a one-use link (password reset) never
// come here: a live link must not sit in a table.
public class OutgoingEmail
{
    public int Id { get; set; }

    // The school the email is about, when there is one: an email names only its own school.
    public int? OrganizationId { get; set; }
    public Organization? Organization { get; set; }

    // The person it goes to (their account), and the address it was sent to.
    public string? UserId { get; set; }
    public ApplicationUser? User { get; set; }
    public string To { get; set; } = "";

    public EmailKind Kind { get; set; }
    public string Subject { get; set; } = "";

    // The message itself (EmailMessage). Cleared 30 days after it was sent or failed (personal data), with To and
    // Subject (set to ""); the row keeps who (UserId), which school, what kind and when.
    public string? Body { get; set; }
    public string? HtmlBody { get; set; }
    public string? FromName { get; set; }
    public string? ReplyTo { get; set; }
    // Extra header lines, as JSON ({"List-Unsubscribe": "…"}).
    public string? Headers { get; set; }

    public OutgoingEmailStatus Status { get; set; }
    // Tries so far, counted when a worker claims it (a worker that dies mid-send still used one).
    public int Attempts { get; set; }
    // Queued: not before then. Sending: the claim lasts until then; after it, another worker may take the row over.
    public DateTime NextAttemptAt { get; set; }
    // The claim that holds it: only that worker records the outcome.
    public Guid? ClaimId { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? FailedAt { get; set; }
    public DateTime? BodyClearedAt { get; set; }
}
