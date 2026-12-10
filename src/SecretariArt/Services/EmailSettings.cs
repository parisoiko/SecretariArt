using MailKit.Security;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Options;
using MimeKit;

namespace SecretariArt.Services;

// How email leaves the app: saved to a folder (development, tests, QA) or sent to an SMTP server.
public enum EmailDelivery
{
    Pickup,
    Smtp
}

// Section "Email". Checked at start by EmailSettingsValidator: a wrong setting stops the app with a message, rather
// than surfacing in the first email someone never gets.
public class EmailSettings
{
    // Pickup or Smtp. Development may leave it out (Pickup); everywhere else it must be said, so a server never ends
    // up saving its email to a folder because somebody forgot a setting.
    public EmailDelivery? Delivery { get; set; }

    // The sender: an address, or "Name <address>". Required for Smtp (the provider only relays mail from a domain the
    // school's deployment has set up); the folder sender falls back to DefaultFrom.
    public string? From { get; set; }

    public const string DefaultFrom = "SecretariArt <no-reply@secretariart.app>";

    // Where the folder sender drops messages, relative to the app's content root.
    public string PickupDirectory { get; set; } = "App_Data/mail";

    // The site's public address, used for links in emails (e.g. "https://secretariart.example"). Required outside
    // Development (checked at start), so a forged Host header can't redirect a link. Only in Development may it be
    // empty: links then use the address of the request.
    public string? PublicUrl { get; set; }

    public SmtpSettings Smtp { get; set; } = new();

    // Step 6 (owner, Q2 A: "class changes made within about 10 minutes are grouped"): how long a class change waits
    // for others to the same person at the same school, to go out with them as one email. 0 sends each at once.
    public int GroupMinutes { get; set; } = 10;

    public const int MaxGroupMinutes = 60;

    public EmailDelivery DeliveryOrDefault => Delivery ?? EmailDelivery.Pickup;

    // The From mailbox, read once the settings are valid.
    public MailboxAddress FromMailbox() => MailboxAddress.Parse(string.IsNullOrWhiteSpace(From) ? DefaultFrom : From);

    // An absolute http(s) address with a host: what PublicUrl must be outside Development.
    public static bool IsPublicUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0;
}

// Section "Email:Smtp". UserName and Password come only from environment variables (Email__Smtp__Password) or
// user-secrets, never from an appsettings file that is checked in or copied into the image (EmailSettingsValidator).
public class SmtpSettings
{
    public string? Host { get; set; }

    // 587 is the submission port every provider offers, with STARTTLS.
    public int Port { get; set; } = 587;

    // StartTls (the default) refuses a server that doesn't offer encryption, where Auto would quietly send in clear;
    // SslOnConnect for port 465; None only for a local test server such as Mailpit.
    public SecureSocketOptions Security { get; set; } = SecureSocketOptions.StartTls;

    public string? UserName { get; set; }

    public string? Password { get; set; }

    // Connecting, sending and every reply from the server: a hung server mustn't hold a page (password reset) forever.
    public int TimeoutSeconds { get; set; } = 30;

    public const int MaxTimeoutSeconds = 300;

    // Hosts where unencrypted SMTP (Security = None) is allowed outside Development: this machine, or the Mailpit
    // container next to the app (docker-compose.yml). Anywhere else the password and every email would cross the
    // network in clear.
    public static readonly string[] LocalHosts = ["localhost", "127.0.0.1", "::1", "mailpit"];
}

// All the start-up checks on "Email", each with the setting it names and how to fix it.
public class EmailSettingsValidator(IHostEnvironment environment, IConfiguration configuration) : IValidateOptions<EmailSettings>
{
    // The secrets that must never sit in a settings file (keys as configuration spells them).
    public static readonly string[] SecretKeys = ["Email:Smtp:UserName", "Email:Smtp:Password"];

    public ValidateOptionsResult Validate(string? name, EmailSettings email)
    {
        List<string> problems = [];
        bool development = environment.IsDevelopment();

        if (!development && !EmailSettings.IsPublicUrl(email.PublicUrl))
        {
            problems.Add("Email:PublicUrl must be set to the site's public address, an absolute http or https URL such as " +
                         "https://secretariart.example (environment variable Email__PublicUrl). Links in emails are built from it; " +
                         "only Development may leave it empty.");
        }
        if (!development && email.Delivery == null)
        {
            problems.Add("Email:Delivery must be set outside Development (environment variable Email__Delivery): Smtp to send " +
                         "email through the server in Email:Smtp, or Pickup to only save it as files in Email:PickupDirectory.");
        }
        if (!string.IsNullOrWhiteSpace(email.From) && !IsMailbox(email.From))
        {
            problems.Add("Email:From must be one email address, such as no-reply@secretariart.example or " +
                         "\"SecretariArt <no-reply@secretariart.example>\".");
        }
        if (email.DeliveryOrDefault == EmailDelivery.Smtp)
        {
            if (string.IsNullOrWhiteSpace(email.Smtp.Host))
            {
                problems.Add("Email:Smtp:Host must be set when Email:Delivery is Smtp: the SMTP server's name, such as smtp.example.com.");
            }
            if (email.Smtp.Port is < 1 or > 65535)
            {
                problems.Add("Email:Smtp:Port must be between 1 and 65535 (587 with StartTls, 465 with SslOnConnect).");
            }
            if (email.Smtp.TimeoutSeconds is < 1 or > SmtpSettings.MaxTimeoutSeconds)
            {
                problems.Add($"Email:Smtp:TimeoutSeconds must be between 1 and {SmtpSettings.MaxTimeoutSeconds}.");
            }
            if (!development && !SecureEnough(email.Smtp))
            {
                problems.Add("Email:Smtp:Security must be StartTls (port 587) or SslOnConnect (port 465) outside Development, " +
                             "so the SMTP password and every email are encrypted on the way; None is only allowed for a " +
                             "local test server (localhost, 127.0.0.1 or mailpit).");
            }
            if (string.IsNullOrWhiteSpace(email.From))
            {
                problems.Add("Email:From must be set when Email:Delivery is Smtp: an address on a domain your mail provider " +
                             "sends for, such as no-reply@secretariart.example.");
            }
            if (string.IsNullOrEmpty(email.Smtp.UserName) != string.IsNullOrEmpty(email.Smtp.Password))
            {
                problems.Add("Email:Smtp:UserName and Email:Smtp:Password go together: set both (to sign in to the server) or neither.");
            }
        }
        if (email.GroupMinutes is < 0 or > EmailSettings.MaxGroupMinutes)
        {
            problems.Add($"Email:GroupMinutes must be between 0 and {EmailSettings.MaxGroupMinutes}: how long a class change " +
                         "waits for others to the same person, to go out with them as one email (10 by default; 0 sends each at once).");
        }
        foreach (string key in SecretKeys.Where(InSettingsFile))
        {
            problems.Add($"{key} must not be in an appsettings file: set it as an environment variable " +
                         $"({key.Replace(":", "__")}) or, on a developer machine, with dotnet user-secrets.");
        }

        return problems.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(problems);
    }

    // Encryption required, or a server on this machine / the Mailpit container. Auto and StartTlsWhenAvailable are
    // refused too: both fall back to clear text when the server (or someone in between) doesn't offer TLS.
    private static bool SecureEnough(SmtpSettings smtp) =>
        smtp.Security is SecureSocketOptions.StartTls or SecureSocketOptions.SslOnConnect ||
        (smtp.Security == SecureSocketOptions.None &&
         SmtpSettings.LocalHosts.Contains(smtp.Host?.Trim(), StringComparer.OrdinalIgnoreCase));

    private static bool IsMailbox(string value) =>
        MailboxAddress.TryParse(value, out MailboxAddress? mailbox) && mailbox.Address.Contains('@');

    // Whether an appsettings*.json file sets the key. User-secrets are JSON too, but in secrets.json outside the
    // project, so the file name tells them apart.
    private bool InSettingsFile(string key) =>
        configuration is IConfigurationRoot root &&
        root.Providers.OfType<JsonConfigurationProvider>().Any(provider =>
            Path.GetFileName(provider.Source.Path ?? "").StartsWith("appsettings", StringComparison.OrdinalIgnoreCase) &&
            provider.TryGet(key, out string? value) && !string.IsNullOrEmpty(value));
}
