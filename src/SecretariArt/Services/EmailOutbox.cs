using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;

namespace SecretariArt.Services;

public interface IEmailOutbox
{
    // Adds the email to the caller's unit of work, as INotificationService.AddAsync does for the bell: the caller's
    // SaveChanges stores it with the change it tells of, so a change that is rolled back sends nothing. EmailWorker
    // sends it afterwards. userId: the account it goes to; organizationId: the school it is about, if any.
    void Queue(EmailMessage message, NotificationKind kind, string? userId, int? organizationId);

    // The same, for an email in the common layout (EmailLayout): renders both parts of `content` for `to`, then
    // queues it. Rendering touches no database, so the caller's unit of work is as Queue leaves it.
    Task QueueAsync(string to, EmailContent content, NotificationKind kind, string? userId, int? organizationId);
}

public class EmailOutbox(SecretariArtDbContext db, TimeProvider clock, EmailRenderer renderer) : IEmailOutbox
{
    public async Task QueueAsync(string to, EmailContent content, NotificationKind kind, string? userId, int? organizationId) =>
        Queue(await renderer.RenderAsync(to, content), kind, userId, organizationId);

    public void Queue(EmailMessage message, NotificationKind kind, string? userId, int? organizationId)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        db.OutgoingEmails.Add(new OutgoingEmail
        {
            OrganizationId = organizationId,
            UserId = userId,
            To = message.To,
            Kind = kind,
            Subject = message.Subject,
            Body = message.Body,
            HtmlBody = message.HtmlBody,
            FromName = message.FromName,
            ReplyTo = message.ReplyTo,
            Headers = message.Headers is { Count: > 0 } headers ? JsonSerializer.Serialize(headers) : null,
            Status = OutgoingEmailStatus.Queued,
            NextAttemptAt = now,
            CreatedAt = now,
        });
    }
}

// What one run of the outbox did, for the worker's log and the tests.
public record OutboxRun(int Sent, int Retrying, int Failed);

// Sends what the outbox holds (EmailWorker every minute; tests call it directly). Safe with two app instances: rows
// are claimed with one conditional update (only rows still due), the same technique as MembershipService.ClaimAsync,
// so two workers never both take a row. A failed send is tried again after 1 min, 5 min, 30 min, 2 h and 6 h, then
// the row is marked Failed and logged. Never logged: the address, the subject's person or the body (only the row's
// id and kind).
public class EmailOutboxSender(
    SecretariArtDbContext db, IEmailSender sender, TimeProvider clock, ILogger<EmailOutboxSender> logger)
{
    // Waits after the 1st, 2nd, … failed try; after the last of them fails too, the row is Failed.
    public static readonly TimeSpan[] RetryAfter =
    [
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(6)
    ];

    // The first try and one after each wait.
    public static int MaxAttempts => RetryAfter.Length + 1;

    // How long a claim holds a row. Each claim is for one row and one send, made just before it: longer than any send
    // can take (the SMTP timeout is at most 5 minutes), so a row is only taken over from a worker that stopped (a
    // crash, a restart) mid-send, never from one that is still sending it.
    public static readonly TimeSpan ClaimLasts = TimeSpan.FromMinutes(15);

    // Bodies hold personal data: cleared this long after the email was sent or given up on.
    public static readonly TimeSpan KeepBodies = TimeSpan.FromDays(30);

    // At most this many sends a run, so a run always ends; the rest go on the next one, a minute later.
    private const int MaxPerRun = 200;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<OutboxRun> SendDueAsync(CancellationToken cancellationToken = default)
    {
        int sent = 0, retrying = 0, failed = 0;
        // One row at a time, each claimed just before it is sent. Stopping (the app shutting down) is checked before
        // each claim, never between a claim and its send, so no row is left claimed with a try spent and not made.
        for (int run = 0; run < MaxPerRun && !cancellationToken.IsCancellationRequested; run++)
        {
            if (await ClaimNextAsync(cancellationToken) is not OutgoingEmail email)
            {
                break;
            }
            switch (await SendAsync(email, cancellationToken))
            {
                case OutgoingEmailStatus.Sent: sent++; break;
                case OutgoingEmailStatus.Queued: retrying++; break;
                case OutgoingEmailStatus.Failed: failed++; break;
            }
        }
        return new OutboxRun(sent, retrying, failed);
    }

    // Clears what personal data an email sent or given up on more than KeepBodies ago holds: the address, subject (it
    // names the school and the person's role there), text and headers (List-Unsubscribe carries the person's turn-off
    // token, as the footer link in the text does). The row keeps who (UserId), which school,
    // what kind and when. Returns how many.
    public Task<int> ClearOldBodiesAsync(CancellationToken cancellationToken = default)
    {
        DateTime now = Now;
        DateTime before = now - KeepBodies;
        return db.OutgoingEmails
            .Where(e => e.BodyClearedAt == null &&
                        ((e.Status == OutgoingEmailStatus.Sent && e.SentAt <= before) ||
                         (e.Status == OutgoingEmailStatus.Failed && e.FailedAt <= before)))
            .ExecuteUpdateAsync(set => set
                .SetProperty(e => e.To, "")
                .SetProperty(e => e.Subject, "")
                .SetProperty(e => e.Body, (string?)null)
                .SetProperty(e => e.HtmlBody, (string?)null)
                .SetProperty(e => e.Headers, (string?)null)
                .SetProperty(e => e.BodyClearedAt, now), cancellationToken);
    }

    // Due: waiting and its time has come, or claimed by a worker whose claim has run out.
    private static Expression<Func<OutgoingEmail, bool>> Due(DateTime now) =>
        e => (e.Status == OutgoingEmailStatus.Queued || e.Status == OutgoingEmailStatus.Sending) && e.NextAttemptAt <= now;

    // Picks the oldest due row, then claims it in one statement that requires it still to be due: if another worker
    // claimed it in between (its NextAttemptAt moved on), nothing is updated and the next due row is tried. On SQL
    // Server the update re-reads the row under its lock, so two claims can't both succeed. Null: nothing is due.
    private async Task<OutgoingEmail?> ClaimNextAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            DateTime now = Now;
            int? id = await db.OutgoingEmails.AsNoTracking().Where(Due(now))
                .OrderBy(e => e.NextAttemptAt).ThenBy(e => e.Id).Select(e => (int?)e.Id).FirstOrDefaultAsync(cancellationToken);
            if (id == null)
            {
                return null;
            }
            Guid claim = Guid.NewGuid();
            int claimed = await db.OutgoingEmails.Where(e => e.Id == id).Where(Due(now))
                .ExecuteUpdateAsync(set => set
                    .SetProperty(e => e.Status, OutgoingEmailStatus.Sending)
                    .SetProperty(e => e.ClaimId, claim)
                    .SetProperty(e => e.NextAttemptAt, now + ClaimLasts)
                    .SetProperty(e => e.Attempts, e => e.Attempts + 1), cancellationToken);
            if (claimed == 1)
            {
                return await db.OutgoingEmails.AsNoTracking().SingleAsync(e => e.Id == id && e.ClaimId == claim, cancellationToken);
            }
        }
    }

    private async Task<OutgoingEmailStatus> SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        // A worker stopped during the last try (its claim ran out): no more tries.
        if (email.Attempts > MaxAttempts)
        {
            await RecordAsync(email, OutgoingEmailStatus.Failed);
            logger.LogError("Email {Id} ({Kind}) was given up after {Attempts} tries.", email.Id, email.Kind, email.Attempts - 1);
            return OutgoingEmailStatus.Failed;
        }
        try
        {
            await sender.SendAsync(Message(email), cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            if (email.Attempts >= MaxAttempts)
            {
                await RecordAsync(email, OutgoingEmailStatus.Failed);
                logger.LogError(exception, "Email {Id} ({Kind}) couldn't be sent after {Attempts} tries; giving up.",
                    email.Id, email.Kind, email.Attempts);
                return OutgoingEmailStatus.Failed;
            }
            TimeSpan wait = RetryAfter[email.Attempts - 1];
            await RecordAsync(email, OutgoingEmailStatus.Queued, wait);
            logger.LogWarning(exception, "Email {Id} ({Kind}) couldn't be sent (try {Attempt} of {Max}); trying again in {Wait}.",
                email.Id, email.Kind, email.Attempts, MaxAttempts, wait);
            return OutgoingEmailStatus.Queued;
        }
        await RecordAsync(email, OutgoingEmailStatus.Sent);
        return OutgoingEmailStatus.Sent;
    }

    // The outcome, only while this claim still holds the row. Not cancelled with the worker: a message that has left
    // must be marked Sent, or it would go again.
    private async Task RecordAsync(OutgoingEmail email, OutgoingEmailStatus status, TimeSpan wait = default)
    {
        DateTime now = Now;
        DateTime next = status == OutgoingEmailStatus.Queued ? now + wait : email.NextAttemptAt;
        DateTime? sentAt = status == OutgoingEmailStatus.Sent ? now : null;
        DateTime? failedAt = status == OutgoingEmailStatus.Failed ? now : null;
        int recorded = await db.OutgoingEmails.Where(e => e.Id == email.Id && e.ClaimId == email.ClaimId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(e => e.Status, status)
                .SetProperty(e => e.ClaimId, (Guid?)null)
                .SetProperty(e => e.NextAttemptAt, next)
                .SetProperty(e => e.SentAt, sentAt)
                .SetProperty(e => e.FailedAt, failedAt), CancellationToken.None);
        if (recorded == 0)
        {
            logger.LogWarning("Email {Id} ({Kind}) was taken over by another worker before its outcome was recorded.", email.Id, email.Kind);
        }
    }

    // The message a row holds, as the sender gets it.
    public static EmailMessage Message(OutgoingEmail email) => new(email.To, email.Subject, email.Body ?? "")
    {
        HtmlBody = email.HtmlBody,
        FromName = email.FromName,
        ReplyTo = email.ReplyTo,
        Headers = email.Headers == null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(email.Headers),
    };
}
