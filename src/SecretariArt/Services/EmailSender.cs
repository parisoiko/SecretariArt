using System.Globalization;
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
        // The configured sender may have no display name ("no-reply@school.example"): MimeKit takes null for none.
        string? fromName = email.FromName is { } name ? HeaderValue(name) : from.Name;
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
    // whatever the caller forgot. Invisible format characters (zero-width spaces, the right-to-left override U+202E)
    // are taken out altogether (step 8 review): in a sender's name they could hide or reverse what follows, making
    // "School" + U+202E + " via SecretariArt" read as something else. MimeKit then encodes what isn't ASCII (Greek names).
    public static string HeaderValue(string value) => HeaderBreaks().Replace(FormatCharacters().Replace(value, ""), " ").Trim();

    // Exactly one plain address: "maria@x.example\r\nCc: …" is refused rather than cleaned into something that
    // might still parse as two.
    private static MailboxAddress Mailbox(string address, string what) =>
        OneAddress(address.Trim()) ?? throw new ArgumentException($"The {what} isn't one email address.", nameof(address));

    // Whether `address` (as it is, untrimmed) is exactly one plain address, as Build accepts for To and Reply-To. A
    // school's office email is checked with this before it is saved (step 8), so a saved one can never make its
    // school's emails fail here.
    public static bool IsOneAddress(string address) => OneAddress(address) != null;

    private static MailboxAddress? OneAddress(string address) =>
        !HeaderBreaks().IsMatch(address) && MailboxAddress.TryParse(address, out MailboxAddress? mailbox) &&
        mailbox.Address == address && address.Contains('@')
            ? mailbox
            : null;

    // The sender's name on a school's emails (step 8, owner's Q4 A): "Athens Drama School via SecretariArt", at the one
    // SecretariArt address. "via SecretariArt" stays whatever the school is called, so the school reads as a customer
    // of the platform, never as the platform itself (security check, step 3). The name is cleaned as a header value
    // (a line break can't start another header) and a long one is cut at a word, so the whole name fits in an inbox's
    // sender column with "via SecretariArt" still showing. In the reader's language (Greek step 7: "Athens Drama School
    // μέσω SecretariArt"); without one, English.
    public static string SchoolSender(string school, CultureInfo? culture = null) =>
        SchoolSenderName(school) + SchoolSenderSuffix(culture);

    // The school's part of its sender: cleaned and cut, the same in every language (pages show it beside the suffix).
    public static string SchoolSenderName(string school)
    {
        string name = HeaderValue(school);
        if (name.Length > SchoolSenderMaxLength)
        {
            int space = name.LastIndexOf(' ', SchoolSenderMaxLength - 1);
            int cut = space >= SchoolSenderMaxLength / 2 ? space : SchoolSenderMaxLength - 1;
            // Never between the two halves of a character outside the basic plane (an emoji, a rare letter).
            if (char.IsHighSurrogate(name[cut - 1]))
            {
                cut--;
            }
            name = name[..cut].TrimEnd(' ', ',', '-', '.', ':', ';') + "…";
        }
        return name;
    }

    // What follows the school's name in its sender, in a language (" via SecretariArt", " μέσω SecretariArt"): the
    // Settings page and the platform's name check show it in the page's.
    // A key of its own, so the cut above and the pages' splitting never depend on where a translation puts the name.
    public static string SchoolSenderSuffix(CultureInfo? culture = null) =>
        SecretariArt.Resources.ResourceText.Get<SecretariArt.Resources.EmailsText>("Sender.Via",
            culture ?? SecretariArt.Models.Languages.EnglishCulture);

    // The most of a school's name its emails' sender shows, the "…" included.
    public const int SchoolSenderMaxLength = 40;

    [GeneratedRegex(@"[\p{Cc}\p{Zl}\p{Zp}]+")]
    private static partial Regex HeaderBreaks();

    [GeneratedRegex(@"\p{Cf}+")]
    public static partial Regex FormatCharacters();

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
