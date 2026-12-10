using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SecretariArt.Data;
using SecretariArt.Services;
using SecretariArt.Tests.Integration;

namespace SecretariArt.Tests.Services;

// What services need to send email, for service tests: a sender that keeps the messages, the site's public address
// for links, the outbox on the test's database (email notifications step 2) and what it holds.
public static class TestEmail
{
    public const string PublicUrl = "https://secretariart.test";

    public static CapturedEmails Sender() => new();

    public static IOptions<EmailSettings> Settings(string? publicUrl = PublicUrl) => Options.Create(new EmailSettings { PublicUrl = publicUrl });

    public static EmailOutbox Outbox(SecretariArtDbContext db, TimeProvider clock) => new(db, clock, Renderer());

    // The bell and its emails (email notifications step 4), queuing to the outbox on the test's database.
    public static NotificationService Notifications(SecretariArtDbContext db, TimeProvider clock, string? publicUrl = PublicUrl) =>
        new(db, clock, Outbox(db, clock), Settings(publicUrl));

    // The email layout's renderer, as the app has it; one for all tests (it keeps no state between renders).
    private static readonly EmailRenderer SharedRenderer = new(NullLoggerFactory.Instance);

    public static EmailRenderer Renderer() => SharedRenderer;

    // What the outbox holds (saved, whatever this context still tracks), oldest first, as the worker would send it;
    // only those to `to` when given.
    public static List<EmailMessage> Queued(SecretariArtDbContext db, string? to = null) =>
        db.OutgoingEmails.AsNoTracking().Where(e => to == null || e.To == to).OrderBy(e => e.Id).ToList()
            .Select(EmailOutboxSender.Message).ToList();

    // The worker's sender on the test's database, sending through `sender`.
    public static EmailOutboxSender Worker(SecretariArtDbContext db, TimeProvider clock, IEmailSender sender) =>
        new(db, sender, clock, NullLogger<EmailOutboxSender>.Instance);
}

// A sender that always fails, as a mail provider that's down would.
public sealed class ThrowingEmailSender : IEmailSender
{
    public int Attempts { get; private set; }

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        Attempts++;
        throw new IOException("The mail folder is full.");
    }
}
