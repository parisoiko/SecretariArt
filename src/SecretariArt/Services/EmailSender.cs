using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;

namespace SecretariArt.Services;

// One email to one person. Body is the plain text (always sent); HtmlBody, when there is one, goes beside it in the
// same message (multipart/alternative), and mail programs show the one they prefer. FromName replaces the sender's
// display name (the address stays the configured one); ReplyTo is where answers go; Headers are extra header lines
// (List-Unsubscribe, …), never the ones the message is built from.
public record EmailMessage(string To, string Subject, string Body)
{
    public string? HtmlBody { get; init; }
    public string? FromName { get; init; }
    public string? ReplyTo { get; init; }
    public IReadOnlyDictionary<string, string>? Headers { get; init; }
}

// How the app sends email: PickupDirectoryEmailSender (a folder) or SmtpEmailSender, chosen by Email:Delivery in
// ServiceCollectionExtensions. Both build the message with EmailMime, where header values are cleaned.
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

// The MIME message both senders write, so what QA reads in the folder is what an SMTP server receives.
public static partial class EmailMime
{
    // Header lines the message is built from: an extra header may not replace or repeat them.
    private static readonly HashSet<string> OwnHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "From", "Sender", "Reply-To", "To", "Cc", "Bcc", "Subject", "Date", "Message-Id", "MIME-Version",
        "Content-Type", "Content-Transfer-Encoding", "Content-Disposition", "Return-Path"
    };

    public static MimeMessage Build(EmailMessage email, MailboxAddress from, DateTimeOffset date)
    {
        var message = new MimeMessage();
        string fromName = email.FromName is { } name ? HeaderValue(name) : from.Name;
        message.From.Add(new MailboxAddress(fromName, from.Address));
        message.To.Add(Mailbox(email.To, "recipient"));
        if (email.ReplyTo != null)
        {
            message.ReplyTo.Add(Mailbox(email.ReplyTo, "reply-to address"));
        }
        message.Subject = HeaderValue(email.Subject);
        message.Date = date;
        // On the sender's own domain (MimeKit would use this computer's name).
        message.MessageId = MimeUtils.GenerateMessageId(from.Domain);
        foreach ((string header, string value) in email.Headers ?? new Dictionary<string, string>())
        {
            if (!HeaderName().IsMatch(header) || OwnHeaders.Contains(header))
            {
                throw new ArgumentException($"\"{HeaderValue(header)}\" can't be added as a header.", nameof(email));
            }
            message.Headers.Add(header, HeaderValue(value));
        }

        // 8bit: the text stays readable in the saved .eml (QA reads the links in it). An SMTP server without 8BITMIME
        // gets it re-encoded by MailKit before sending.
        var text = new TextPart("plain") { Text = email.Body, ContentTransferEncoding = ContentEncoding.EightBit };
        if (email.HtmlBody == null)
        {
            message.Body = text;
        }
        else
        {
            var html = new TextPart("html") { Text = email.HtmlBody, ContentTransferEncoding = ContentEncoding.EightBit };
            message.Body = new MultipartAlternative { text, html };
        }
        return message;
    }

    // One header line. Subjects and display names carry text other people typed (a school's name), and a line break
    // there would end the header and start another ("Bcc: …") or the body. So every control character (CR, LF, tab, …)
    // and the Unicode line and paragraph separators (a run of them) become one space, here where every message passes,
    // whatever the caller forgot. MimeKit then encodes what isn't ASCII (Greek names).
    public static string HeaderValue(string value) => HeaderBreaks().Replace(value, " ").Trim();

    // Exactly one plain address: "maria@x.example\r\nCc: …" is refused rather than cleaned into something that
    // might still parse as two.
    private static MailboxAddress Mailbox(string address, string what)
    {
        string trimmed = address.Trim();
        if (HeaderBreaks().IsMatch(trimmed) || !MailboxAddress.TryParse(trimmed, out MailboxAddress? mailbox) ||
            mailbox.Address != trimmed || !trimmed.Contains('@'))
        {
            throw new ArgumentException($"The {what} isn't one email address.", nameof(address));
        }
        return mailbox;
    }

    [GeneratedRegex(@"[\p{Cc}\p{Zl}\p{Zp}]+")]
    private static partial Regex HeaderBreaks();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9-]*$")]
    private static partial Regex HeaderName();
}

// Saves each message as an .eml file (opens in any mail client) instead of sending it: for development, tests and QA,
// where nobody should receive real email. A message with an HTML part also gets an .html file of that part beside it,
// to open in a browser. The log says where the file went, without the address.
public class PickupDirectoryEmailSender(
    IOptions<EmailSettings> settings,
    IWebHostEnvironment environment,
    TimeProvider clock,
    ILogger<PickupDirectoryEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = clock.GetUtcNow();
        MimeMessage mime = EmailMime.Build(message, settings.Value.FromMailbox(), now);

        string folder = Path.Combine(environment.ContentRootPath, settings.Value.PickupDirectory);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"{now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}");
        await mime.WriteToAsync(path + ".eml", cancellationToken);
        if (message.HtmlBody != null)
        {
            await File.WriteAllTextAsync(path + ".html", message.HtmlBody, Encoding.UTF8, cancellationToken);
        }
        // Not the subject: it names the school and the person's role there (the outbox logs the email's kind).
        logger.LogInformation("Email saved to {Path}.eml.", path);
    }
}
