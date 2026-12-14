using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SecretariArt.Data;
using SecretariArt.Extensions;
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

    public static EmailOutbox Outbox(SecretariArtDbContext db, TimeProvider clock, IOptions<EmailSettings>? settings = null) =>
        new(db, clock, Renderer(), settings ?? Settings());

    // The bell and its emails (email notifications step 4), queuing to the outbox on the test's database.
    public static NotificationService Notifications(SecretariArtDbContext db, TimeProvider clock, string? publicUrl = PublicUrl) =>
        new(db, clock, Localization(), Outbox(db, clock), Settings(publicUrl), TurnOffTokens());

    // Greek on, as in Development and QA (Greek step 6: each person's notice in their own language); greek: false, as
    // in production until step 8.
    public static IOptions<LocalizationSettings> Localization(bool greek = true) => Options.Create(new LocalizationSettings { Greek = greek });

    // The signed tokens in turn-off links (step 5), with keys that live as long as the test run: one set for every
    // test, so a token made by one service reads in another, as in the app.
    private static readonly EmailTurnOffTokens SharedTokens = new(new EphemeralDataProtectionProvider());

    public static EmailTurnOffTokens TurnOffTokens() => SharedTokens;

    // Which emails people get (step 5), on the test's database.
    public static EmailPreferenceService Preferences(SecretariArtDbContext db, TimeProvider clock) => new(db, clock, TurnOffTokens(), TestText.Account);

    // The email layout's renderer, as the app has it; one for all tests (it keeps no state between renders).
    private static readonly EmailRenderer SharedRenderer = new(NullLoggerFactory.Instance);

    public static EmailRenderer Renderer() => SharedRenderer;

    // What the outbox holds (saved, whatever this context still tracks), oldest first, as the worker would send it;
    // only those to `to` when given.
    public static List<EmailMessage> Queued(SecretariArtDbContext db, string? to = null) =>
        db.OutgoingEmails.AsNoTracking().Where(e => to == null || e.To == to).OrderBy(e => e.Id).ToList()
            .Select(EmailOutboxSender.Message).ToList();

    // The worker's sender on the test's database, sending through `sender`.
    public static EmailOutboxSender Worker(SecretariArtDbContext db, TimeProvider clock, IEmailSender sender, IOptions<EmailSettings>? settings = null) =>
        new(db, sender, clock, NullLogger<EmailOutboxSender>.Instance, Renderer(), settings ?? Settings());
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
