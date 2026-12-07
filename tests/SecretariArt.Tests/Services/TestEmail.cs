using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SecretariArt.Services;
using SecretariArt.Tests.Integration;

namespace SecretariArt.Tests.Services;

// What MembershipService needs to send email (B6 step 4), for service tests: a sender that keeps the messages, the
// site's public address for links, and a logger that discards.
public static class TestEmail
{
    public const string PublicUrl = "https://secretariart.test";

    public static CapturedEmails Sender() => new();

    public static IOptions<EmailSettings> Settings(string? publicUrl = PublicUrl) => Options.Create(new EmailSettings { PublicUrl = publicUrl });

    public static ILogger<MembershipService> Log => NullLogger<MembershipService>.Instance;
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
