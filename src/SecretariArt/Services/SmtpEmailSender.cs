using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;
using MimeKit;

namespace SecretariArt.Services;

// Sends through an SMTP server (Email:Delivery = Smtp): any provider the school picks (Postmark, Amazon SES, Brevo,
// a Microsoft 365 or Google Workspace mailbox) is a setting, not code. One connection per message: the app sends a
// handful an hour, and a fresh connection never trips over one the server has dropped. A failure throws; callers log
// it and carry on (a password reset answers as for an unknown address; a removal stands).
// Never logged: the recipient, the body, the user name or password.
public class SmtpEmailSender(
    IOptions<EmailSettings> settings,
    TimeProvider clock,
    ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        EmailSettings email = settings.Value;
        SmtpSettings smtp = email.Smtp;
        MimeMessage mime = EmailMime.Build(message, email.FromMailbox(), clock.GetUtcNow());

        // EmailSettingsValidator stops the app at start when Delivery is Smtp and Host is missing; this sender built
        // some other way (a test) fails like any send that can't reach a server, which callers already handle.
        string host = smtp.Host ?? throw new EmailNotSentException("Email:Smtp:Host isn't set.");
        using var client = new SmtpClient { Timeout = smtp.TimeoutSeconds * 1000 };
        await client.ConnectAsync(host, smtp.Port, smtp.Security, cancellationToken);
        // The validator also makes UserName and Password go together: both (sign in) or neither (a relay that trusts
        // this machine).
        if (!string.IsNullOrEmpty(smtp.UserName) && smtp.Password is string password)
        {
            await client.AuthenticateAsync(smtp.UserName, password, cancellationToken);
        }
        try
        {
            await client.SendAsync(mime, cancellationToken);
        }
        catch (SmtpCommandException refused)
        {
            // The server's own words often quote the recipient ("550 5.1.1 <maria@…>: no such user"), and callers log
            // what they catch: pass on the codes only.
            throw new EmailNotSentException(
                $"The SMTP server refused the message: {refused.ErrorCode}, status {(int)refused.StatusCode}.");
        }
        // Sent once the server has accepted the message: a QUIT that fails afterwards isn't a failed send.
        try
        {
            await client.DisconnectAsync(quit: true, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogDebug(exception, "The SMTP server didn't close the connection cleanly after accepting a message.");
        }
        // Not the subject: it names the school and the person's role there (the outbox logs the email's kind).
        logger.LogInformation("Email sent through {Host}.", smtp.Host);
    }
}

// A send the server refused, without the server's words (they may quote an address).
public class EmailNotSentException(string message) : Exception(message);
