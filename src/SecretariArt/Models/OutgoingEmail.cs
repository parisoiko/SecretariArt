namespace SecretariArt.Models;

// Queued: waiting for its next try (NextAttemptAt). Sending: a worker has claimed it (until NextAttemptAt, the lease).
// Sent, or Failed after the last try.
// Merged (step 6): taken into another row's email (MergedIntoId), a class change grouped with others; it went out
// when that row was Sent. If that row ends Failed, Capped or Skipped instead, its merged rows are given the same status.
// Capped (step 6): not sent, because the person had already had the day's limit of emails from that school (and the
// one "more under the bell" email); the bell has it.
// Skipped (step 6): not sent, because the person turned this kind of email off while it was waiting (a receipt
// waiting for the morning, a class change waiting for others); the bell has it.
// Stored as text: never rename a value without a migration that renames the stored rows.
public enum OutgoingEmailStatus
{
    Queued,
    Sending,
    Sent,
    Failed,
    Merged,
    Capped,
    Skipped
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

    // What it's about: the kind of the notification it came with (one list for both, NotificationKind). Kept on the
    // row after its body is cleared (who was told what, and when).
    public NotificationKind Kind { get; set; }
    public string Subject { get; set; } = "";

    // The message itself (EmailMessage). Cleared 30 days after it was sent or failed (personal data), with To and
    // Subject (set to ""); the row keeps who (UserId), which school, what kind and when.
    public string? Body { get; set; }
    public string? HtmlBody { get; set; }
    public string? FromName { get; set; }
    public string? ReplyTo { get; set; }
    // Extra header lines, as JSON ({"List-Unsubscribe": "…"}).
    public string? Headers { get; set; }

    // What the email says (EmailContent as JSON), kept so the worker can write a new email from several rows: the
    // grouped class changes in one, or the "more under the bell" email at the daily limit (step 6). Cleared with the
    // body. Null for emails queued as a finished message (IEmailOutbox.Queue).
    public string? Content { get; set; }

    // Step 6 (owner, Q2 A): a class change, waiting up to Email:GroupMinutes from its creation so the person's other
    // class changes at the same school in that time go out with it as one email (EmailOutboxSender merges them).
    public bool Grouped { get; set; }

    // Merged: the row whose email carried this one.
    public int? MergedIntoId { get; set; }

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
