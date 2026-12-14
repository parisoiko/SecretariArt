using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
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

public class EmailOutbox(SecretariArtDbContext db, TimeProvider clock, EmailRenderer renderer, IOptions<EmailSettings> settings) : IEmailOutbox
{
    public async Task QueueAsync(string to, EmailContent content, NotificationKind kind, string? userId, int? organizationId) =>
        Add(await renderer.RenderAsync(to, content), content, kind, userId, organizationId);

    public void Queue(EmailMessage message, NotificationKind kind, string? userId, int? organizationId) =>
        Add(message, null, kind, userId, organizationId);

    // When it may leave (step 6, NotificationEmails.Timing): payment emails made at night wait for the morning; class
    // changes wait Email:GroupMinutes for others to the same person and school, to go out together (only with their
    // words kept, to one person, about one school: what merging needs); everything else at once.
    private void Add(EmailMessage message, EmailContent? content, NotificationKind kind, string? userId, int? organizationId)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        EmailTiming timing = NotificationEmails.Timing(kind);
        int groupMinutes = settings.Value.GroupMinutes;
        bool grouped = timing == EmailTiming.Grouped && content != null && userId != null && organizationId != null && groupMinutes > 0;
        DateTime due = timing == EmailTiming.Daytime ? EmailDigest.Daytime(now)
            : grouped ? now + TimeSpan.FromMinutes(groupMinutes)
            : now;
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
            Content = content == null ? null : EmailDigest.Serialize(content),
            Grouped = grouped,
            Status = OutgoingEmailStatus.Queued,
            NextAttemptAt = due,
            CreatedAt = now,
        });
    }
}

// What one run of the outbox did, for the worker's log and the tests. Sent: emails that left (a grouped one counts
// once). Merged: rows that went out inside another's email. Capped: rows held back by the daily limit (never sent).
// Skipped: rows not sent because the person turned their kind off while they waited.
public record OutboxRun(int Sent, int Retrying, int Failed, int Merged = 0, int Capped = 0, int Skipped = 0);

// Sends what the outbox holds (EmailWorker every minute; tests call it directly). Safe with two app instances: rows
// are claimed with one conditional update (only rows still due), the same technique as MembershipService.ClaimAsync,
// so two workers never both take a row. A failed send is tried again after 1 min, 5 min, 30 min, 2 h and 6 h, then
// the row is marked Failed and logged. Never logged: the address, the subject's person or the body (only the row's
// id and kind, and counts).
// Step 6: a claimed class change takes the same person's other class changes at that school from its first
// Email:GroupMinutes along (each taken by a conditional update, so a row goes out in one email at most and is never
// also claimed on its own), and they leave as one email. Before sending: the daily limit (EmailDigest.DailyLimit).
public class EmailOutboxSender(
    SecretariArtDbContext db, IEmailSender sender, TimeProvider clock, ILogger<EmailOutboxSender> logger,
    EmailRenderer renderer, IOptions<EmailSettings> settings)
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
        int sent = 0, retrying = 0, failed = 0, merged = 0, capped = 0, skipped = 0;
        // One row at a time, each claimed just before it is sent. Stopping (the app shutting down) is checked before
        // each claim, never between a claim and its send, so no row is left claimed with a try spent and not made.
        for (int run = 0; run < MaxPerRun && !cancellationToken.IsCancellationRequested; run++)
        {
            if (await ClaimNextAsync(cancellationToken) is not OutgoingEmail email)
            {
                break;
            }
            (OutgoingEmailStatus outcome, int carried, int notWanted) = await SendAsync(email, cancellationToken);
            skipped += notWanted;
            switch (outcome)
            {
                case OutgoingEmailStatus.Sent: sent++; merged += carried; break;
                case OutgoingEmailStatus.Queued: retrying++; break;
                case OutgoingEmailStatus.Failed: failed++; break;
                case OutgoingEmailStatus.Capped: capped += 1 + carried; break;
            }
        }
        return new OutboxRun(sent, retrying, failed, merged, capped, skipped);
    }

    // Clears what personal data an email sent or given up on more than KeepBodies ago holds: the address, subject (it
    // names the school and the person's role there), text, headers (List-Unsubscribe carries the person's turn-off
    // token, as the footer link in the text does) and the words kept for grouping. The row keeps who (UserId), which
    // school, what kind and when. Rows that went out inside another's email, were held back by the daily limit or
    // were turned off while waiting: KeepBodies after they were made. Returns how many.
    public Task<int> ClearOldBodiesAsync(CancellationToken cancellationToken = default)
    {
        DateTime now = Now;
        DateTime before = now - KeepBodies;
        return db.OutgoingEmails
            .Where(e => e.BodyClearedAt == null &&
                        ((e.Status == OutgoingEmailStatus.Sent && e.SentAt <= before) ||
                         (e.Status == OutgoingEmailStatus.Failed && e.FailedAt <= before) ||
                         ((e.Status == OutgoingEmailStatus.Merged || e.Status == OutgoingEmailStatus.Capped ||
                           e.Status == OutgoingEmailStatus.Skipped) && e.CreatedAt <= before)))
            .ExecuteUpdateAsync(set => set
                .SetProperty(e => e.To, "")
                .SetProperty(e => e.Subject, "")
                .SetProperty(e => e.Body, (string?)null)
                .SetProperty(e => e.HtmlBody, (string?)null)
                .SetProperty(e => e.Headers, (string?)null)
                .SetProperty(e => e.Content, (string?)null)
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

    // Sends one claimed row (with the class changes it takes along), or holds it back: turned off while waiting, or
    // past the daily limit. Returns the outcome and how many other rows went with it (or were held with it).
    // Everything after the claim is inside the try: a row that can't be read or written (its stored words broken, say)
    // is retried and in the end Failed like one the provider refused, and the run goes on to the next row.
    private async Task<(OutgoingEmailStatus Outcome, int Carried, int Skipped)> SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        // A worker stopped during the last try (its claim ran out): no more tries.
        if (email.Attempts > MaxAttempts)
        {
            await RecordAsync(email, OutgoingEmailStatus.Failed);
            int given = await SettleMergedAsync(email, OutgoingEmailStatus.Failed);
            logger.LogError("Email {Id} ({Kind}) was given up after {Attempts} tries.", email.Id, email.Kind, email.Attempts - 1);
            return (OutgoingEmailStatus.Failed, given, 0);
        }

        // The message that leaves, when the worker writes it (several changes in one, or the limit's email): stored on
        // the row once sent, so the row says what was sent.
        EmailMessage? written = null;
        int carried = 0, skippedCount = 0;
        // The work between the claim and the send isn't cancelled with the worker (as RecordAsync isn't): stopping
        // there would spend a try without making it. Stopping is checked before each claim instead.
        CancellationToken uncancelled = CancellationToken.None;
        try
        {
            List<OutgoingEmail> group = email.Grouped ? await TakeGroupAsync(email, uncancelled) : [];
            EmailMessage message = Message(email);

            // Turned off since it was queued (step 6 review): a receipt waiting for the morning, or a class change
            // waiting for others, isn't sent; the rest of a group still is.
            IReadOnlySet<NotificationKind> off = await TurnedOffAsync(email.UserId, uncancelled);
            List<OutgoingEmail> skipped = [.. group.Where(r => off.Contains(r.Kind))];
            if (skipped.Count > 0)
            {
                await SkipMergedAsync(email, skipped.Select(r => r.Id));
                group = [.. group.Except(skipped)];
                skippedCount = skipped.Count;
            }
            bool headOff = off.Contains(email.Kind);
            skippedCount += headOff ? 1 : 0;
            if (headOff && group.Count == 0)
            {
                await RecordAsync(email, OutgoingEmailStatus.Skipped);
                return (OutgoingEmailStatus.Skipped, 0, skippedCount);
            }
            carried = group.Count;
            // The head carries the email even when its own change was turned off: the email then tells only the others.
            List<OutgoingEmail> told = [.. (headOff ? group : group.Append(email)).OrderBy(e => e.CreatedAt).ThenBy(e => e.Id)];
            if (told.Count > 1 || headOff)
            {
                EmailContent merged = EmailDigest.Merge([.. told.Select(r => EmailDigest.Deserialize(r.Content)!)]);
                written = message = WithSender(await renderer.RenderAsync(email.To, merged), merged, email);
            }

            if (email.UserId != null && email.OrganizationId != null)
            {
                int sentToday = await SentTodayAsync(email, uncancelled);
                bool pastTheLimit = NotificationEmails.GoesPastTheLimit(email.Kind);
                if (sentToday > EmailDigest.DailyLimit && !pastTheLimit)
                {
                    await RecordAsync(email, OutgoingEmailStatus.Capped);
                    return (OutgoingEmailStatus.Capped, await SettleMergedAsync(email, OutgoingEmailStatus.Capped), skippedCount);
                }
                if (sentToday == EmailDigest.DailyLimit && !pastTheLimit)
                {
                    written = message = await OverflowAsync(email, uncancelled);
                    logger.LogWarning("Email {Id} ({Kind}) reached the limit of {Limit} emails a day to one person from one school; " +
                                      "the rest of the day's stay under the bell.", email.Id, email.Kind, EmailDigest.DailyLimit);
                }
            }

            await sender.SendAsync(message, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            if (email.Attempts >= MaxAttempts)
            {
                await RecordAsync(email, OutgoingEmailStatus.Failed);
                int given = await SettleMergedAsync(email, OutgoingEmailStatus.Failed);
                logger.LogError(exception, "Email {Id} ({Kind}) couldn't be sent after {Attempts} tries; giving up.",
                    email.Id, email.Kind, email.Attempts);
                return (OutgoingEmailStatus.Failed, given, skippedCount);
            }
            TimeSpan wait = RetryAfter[email.Attempts - 1];
            await RecordAsync(email, OutgoingEmailStatus.Queued, wait);
            logger.LogWarning(exception, "Email {Id} ({Kind}) couldn't be sent (try {Attempt} of {Max}); trying again in {Wait}.",
                email.Id, email.Kind, email.Attempts, MaxAttempts, wait);
            return (OutgoingEmailStatus.Queued, 0, skippedCount);
        }
        await RecordAsync(email, OutgoingEmailStatus.Sent, written: written);
        return (OutgoingEmailStatus.Sent, carried, skippedCount);
    }

    // The class changes that go with this one (step 6): the same person's, at the same school, made before this one's
    // window closed (its first Email:GroupMinutes), never tried on their own. They're taken by one conditional update
    // that requires each still to be waiting, and this claim still to hold `head`: a row another worker claimed, or
    // took into its own email, first is left alone, so no change goes out twice. On a retry (or after a worker stopped
    // mid-send) the rows taken before are still this row's (MergedIntoId), so the same email goes again.
    // Only rows whose words were kept (Content) can be merged; every grouped row has them, so one without is a bug:
    // logged (ids only), and it is left to go on its own, never dropped.
    private async Task<List<OutgoingEmail>> TakeGroupAsync(OutgoingEmail head, CancellationToken cancellationToken)
    {
        DateTime until = head.CreatedAt + TimeSpan.FromMinutes(settings.Value.GroupMinutes);
        IQueryable<OutgoingEmail> waiting = db.OutgoingEmails
            .Where(e => e.Grouped && e.Id != head.Id && e.UserId == head.UserId && e.OrganizationId == head.OrganizationId &&
                        e.Status == OutgoingEmailStatus.Queued && e.Attempts == 0 && e.CreatedAt < until);
        if (head.Content == null)
        {
            logger.LogError("Email {Id} ({Kind}) is grouped but has no stored words; it goes alone, and its group's other changes on their own.",
                head.Id, head.Kind);
            return [];
        }
        List<int> wordless = await waiting.Where(e => e.Content == null).Select(e => e.Id).ToListAsync(cancellationToken);
        if (wordless.Count > 0)
        {
            logger.LogError("Emails {Ids} are grouped but have no stored words; each goes on its own.", wordless);
        }
        await waiting.Where(e => e.Content != null)
            .Where(e => db.OutgoingEmails.Any(h => h.Id == head.Id && h.ClaimId == head.ClaimId))
            .ExecuteUpdateAsync(set => set
                .SetProperty(e => e.Status, OutgoingEmailStatus.Merged)
                .SetProperty(e => e.MergedIntoId, head.Id), cancellationToken);
        return await db.OutgoingEmails.AsNoTracking().Where(e => e.MergedIntoId == head.Id && e.Status == OutgoingEmailStatus.Merged)
            .OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).ToListAsync(cancellationToken);
    }

    // The kinds this person has turned off (step 5), of those that can be turned off: a stored row for any other kind
    // changes nothing, as when queuing.
    private async Task<IReadOnlySet<NotificationKind>> TurnedOffAsync(string? userId, CancellationToken cancellationToken)
    {
        if (userId == null)
        {
            return new HashSet<NotificationKind>();
        }
        List<NotificationKind> kinds = await db.EmailPreferences.AsNoTracking().Where(p => p.UserId == userId)
            .Select(p => p.Kind).ToListAsync(cancellationToken);
        return kinds.Where(NotificationEmails.CanTurnOff).ToHashSet();
    }

    // A group whose email ended Failed or Capped: its merged rows end the same way, so no row stays "Merged" (which
    // reads as sent). Returns how many.
    private Task<int> SettleMergedAsync(OutgoingEmail head, OutgoingEmailStatus status)
    {
        DateTime now = Now;
        DateTime? failedAt = status == OutgoingEmailStatus.Failed ? now : null;
        return db.OutgoingEmails.Where(e => e.MergedIntoId == head.Id && e.Status == OutgoingEmailStatus.Merged)
            .ExecuteUpdateAsync(set => set
                .SetProperty(e => e.Status, status)
                .SetProperty(e => e.FailedAt, failedAt), CancellationToken.None);
    }

    // Merged rows of this head the person turned off: Skipped. Only rows still merged into it, as every write here
    // touches only what this claim holds.
    private Task<int> SkipMergedAsync(OutgoingEmail head, IEnumerable<int> ids)
    {
        List<int> list = [.. ids];
        return db.OutgoingEmails
            .Where(e => list.Contains(e.Id) && e.MergedIntoId == head.Id && e.Status == OutgoingEmailStatus.Merged)
            .ExecuteUpdateAsync(set => set.SetProperty(e => e.Status, OutgoingEmailStatus.Skipped), CancellationToken.None);
    }

    // Emails this person has had from this school since midnight school time, this one aside, of those the limit can
    // hold back. Leaving a school and becoming an admin always go and aren't counted: otherwise a removal sent as the
    // 21st would leave the next ordinary email Capped without the "more news under the bell" email ever going.
    private Task<int> SentTodayAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        DateTime since = EmailDigest.SchoolDayStart(Now);
        return db.OutgoingEmails.CountAsync(e => e.UserId == email.UserId && e.OrganizationId == email.OrganizationId &&
                                                 e.Id != email.Id && e.Status == OutgoingEmailStatus.Sent && e.SentAt >= since &&
                                                 !AlwaysSent.Contains(e.Kind),
            cancellationToken);
    }

    // The kinds that go even past the limit (NotificationEmails.GoesPastTheLimit).
    private static readonly NotificationKind[] AlwaysSent =
        [.. Enum.GetValues<NotificationKind>().Where(NotificationEmails.GoesPastTheLimit)];

    // The email sent instead of the one over the limit: what that one said gives the greeting, the footer and the
    // language (Greek step 7). A row without its words (none should be) gets English, as rows from before step 7 do.
    private async Task<EmailMessage> OverflowAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        string school = await db.Organizations.AsNoTracking().Where(o => o.Id == email.OrganizationId)
            .Select(o => o.Name).SingleAsync(cancellationToken);
        EmailContent about = EmailDigest.Deserialize(email.Content) ?? new EmailContent
        {
            Subject = school,
            Greeting = EmailContent.Greet(null, Languages.English),
            Why = Resources.ResourceText.Format<Resources.EmailsText>("Notify.Why.Account", Languages.EnglishCulture, school),
            School = school,
            FromSchool = true,
        };
        string? site = settings.Value.PublicUrl is { Length: > 0 } configured ? configured : EmailDigest.SiteOf(about);
        EmailContent overflow = EmailDigest.Overflow(about, school, site);
        return WithSender(await renderer.RenderAsync(email.To, overflow), overflow, email);
    }

    // The sender name and Reply-To of an email the worker writes itself. From the content it was written from (step 8):
    // the merged email's footer is the newest change's, so its Reply-To must be too, or an office email changed
    // within the window would have the footer name one address and Reply-To another (step 8 review). Content queued
    // before step 8 says nothing of the school's sender: then the row's (null for those rows, as before).
    private static EmailMessage WithSender(EmailMessage message, EmailContent content, OutgoingEmail row) =>
        content.FromSchool ? message : message with { FromName = row.FromName, ReplyTo = row.ReplyTo };

    // The outcome, only while this claim still holds the row. Not cancelled with the worker: a message that has left
    // must be marked Sent, or it would go again. written: the message that left, when the worker wrote it (step 6).
    private async Task RecordAsync(OutgoingEmail email, OutgoingEmailStatus status, TimeSpan wait = default, EmailMessage? written = null)
    {
        DateTime now = Now;
        DateTime next = status == OutgoingEmailStatus.Queued ? now + wait : email.NextAttemptAt;
        DateTime? sentAt = status == OutgoingEmailStatus.Sent ? now : null;
        DateTime? failedAt = status == OutgoingEmailStatus.Failed ? now : null;
        string? writtenHeaders = written?.Headers is { Count: > 0 } headers ? JsonSerializer.Serialize(headers) : null;
        int recorded = await db.OutgoingEmails.Where(e => e.Id == email.Id && e.ClaimId == email.ClaimId)
            .ExecuteUpdateAsync(set =>
            {
                set.SetProperty(e => e.Status, status)
                    .SetProperty(e => e.ClaimId, (Guid?)null)
                    .SetProperty(e => e.NextAttemptAt, next)
                    .SetProperty(e => e.SentAt, sentAt)
                    .SetProperty(e => e.FailedAt, failedAt);
                if (written != null)
                {
                    set.SetProperty(e => e.Subject, written.Subject)
                        .SetProperty(e => e.Body, written.Body)
                        .SetProperty(e => e.HtmlBody, written.HtmlBody)
                        .SetProperty(e => e.Headers, writtenHeaders);
                }
            }, CancellationToken.None);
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
