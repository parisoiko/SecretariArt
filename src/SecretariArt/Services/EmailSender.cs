using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace SecretariArt.Services;

public record EmailMessage(string To, string Subject, string Body);

// How the app sends email. The only implementation writes messages to a folder (see below); a real provider
// (SMTP, SendGrid, …) is one more class implementing this interface, registered in ServiceCollectionExtensions.
// Subjects may carry names other people typed: an implementation keeps line breaks out of its header lines.
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

public class EmailSettings
{
    // Where the folder sender drops messages, relative to the app's content root.
    public string PickupDirectory { get; set; } = "App_Data/mail";

    // The site's public address, used for links in emails (e.g. "https://secretariart.example"). Required outside
    // Development (checked at start, ServiceCollectionExtensions), so a forged Host header can't redirect a link. Only
    // in Development may it be empty: links then use the address of the request.
    public string? PublicUrl { get; set; }

    // An absolute http(s) address with a host: what PublicUrl must be outside Development.
    public static bool IsPublicUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0;
}

// Saves each message as an .eml file (opens in any mail client) instead of sending it: enough for development and
// demos, where nobody should receive real email. The log says where the file went, without the address.
public partial class PickupDirectoryEmailSender(
    IOptions<EmailSettings> settings,
    IWebHostEnvironment environment,
    TimeProvider clock,
    ILogger<PickupDirectoryEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        string folder = Path.Combine(environment.ContentRootPath, settings.Value.PickupDirectory);
        Directory.CreateDirectory(folder);

        DateTimeOffset now = clock.GetUtcNow();
        string path = Path.Combine(folder, $"{now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.eml");
        string eml = $"""
            From: SecretariArt <no-reply@secretariart.app>
            To: {HeaderValue(message.To)}
            Subject: {HeaderValue(message.Subject)}
            Date: {now:R}
            Content-Type: text/plain; charset=utf-8

            {message.Body}
            """;
        await File.WriteAllTextAsync(path, eml, Encoding.UTF8, cancellationToken);
        logger.LogInformation("Email \"{Subject}\" saved to {Path}.", HeaderValue(message.Subject), path);
    }

    // One header line. Subjects carry text other people typed (a school's name), and a line break there would end the
    // header and start another ("Bcc: …") or the body. So every control character (CR, LF, tab, …) and the Unicode
    // line and paragraph separators (a run of them, as CR LF) become one space, here where every message passes,
    // whatever the caller forgot.
    public static string HeaderValue(string value) => HeaderBreaks().Replace(value, " ").Trim();

    [GeneratedRegex(@"[\p{Cc}\p{Zl}\p{Zp}]+")]
    private static partial Regex HeaderBreaks();
}
