using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using SecretariArt.Services;

namespace SecretariArt.Tests.Services;

// Email step 1: the MIME message both senders write (EmailMime), the folder and SMTP senders, and the start-up checks
// on the "Email" settings. No network: SMTP goes to SmtpStub on a loopback port.
public sealed class EmailDeliveryTests : IDisposable
{
    private static readonly MailboxAddress From = MailboxAddress.Parse("SecretariArt <no-reply@secretariart.test>");
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sa-mail-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // --- The message ---

    [Fact]
    public void APlainMessage_IsOneTextPart_FromTheConfiguredSender()
    {
        MimeMessage message = EmailMime.Build(new EmailMessage("maria@test.example", "Hello", "Line one\nLine two"), From, Now);

        TextPart text = Assert.IsType<TextPart>(message.Body);
        Assert.True(text.IsPlain);
        Assert.Equal("Line one\nLine two", message.TextBody?.ReplaceLineEndings("\n"));
        Assert.Equal("SecretariArt", Assert.Single(message.From.Mailboxes).Name);
        Assert.Equal("no-reply@secretariart.test", Assert.Single(message.From.Mailboxes).Address);
        Assert.Equal(Now, message.Date);
        // On the sender's domain, not this computer's name.
        Assert.EndsWith("@secretariart.test", message.MessageId);
        Assert.Empty(message.ReplyTo);
    }

    [Fact]
    public void WithAnHtmlBody_BothPartsGoInOneMessage_PlainFirst()
    {
        MimeMessage message = EmailMime.Build(
            new EmailMessage("maria@test.example", "Hello", "Plain words") { HtmlBody = "<p>Html words</p>" }, From, Now);

        MultipartAlternative both = Assert.IsType<MultipartAlternative>(message.Body);
        Assert.Equal(["text/plain", "text/html"], both.Select(part => part.ContentType.MimeType));
        Assert.Equal("Plain words", message.TextBody);
        Assert.Equal("<p>Html words</p>", message.HtmlBody);
    }

    [Fact]
    public void FromNameAndReplyTo_AreUsed_AndAGreekNameSurvivesTheTrip()
    {
        MimeMessage message = EmailMime.Build(new EmailMessage("maria@test.example", "Δραματική Σχολή: your classes changed", "Body")
        {
            FromName = "Δραματική Σχολή – Αθήνα via SecretariArt",
            ReplyTo = "office@athensdrama.test",
        }, From, Now);

        MimeMessage read = RoundTrip(message);
        MailboxAddress from = Assert.Single(read.From.Mailboxes);
        Assert.Equal("Δραματική Σχολή – Αθήνα via SecretariArt", from.Name);
        // Only the name is the school's; the address stays the configured one.
        Assert.Equal("no-reply@secretariart.test", from.Address);
        Assert.Equal("office@athensdrama.test", Assert.Single(read.ReplyTo.Mailboxes).Address);
        Assert.Equal("Δραματική Σχολή: your classes changed", read.Subject);
    }

    [Theory]
    [InlineData("Atelier\r\nBcc: everyone@example.com")]
    [InlineData("Atelier\nBcc: everyone@example.com")]
    [InlineData("Atelier\u2028Bcc: everyone@example.com")]
    public void ALineBreakInADisplayNameOrHeader_NeverStartsAnotherHeader(string school)
    {
        MimeMessage message = EmailMime.Build(new EmailMessage("maria@test.example", school, "Body")
        {
            FromName = school,
            Headers = new Dictionary<string, string> { ["List-Id"] = school },
        }, From, Now);

        MimeMessage read = RoundTrip(message);
        Assert.Empty(read.Bcc);
        Assert.Equal("Atelier Bcc: everyone@example.com", read.Subject);
        Assert.Equal("Atelier Bcc: everyone@example.com", Assert.Single(read.From.Mailboxes).Name);
        Assert.Equal("Atelier Bcc: everyone@example.com", read.Headers["List-Id"]);
        Assert.DoesNotContain(read.Headers, header => header.Field == "Bcc");
    }

    [Theory]
    [InlineData("office@athensdrama.test\r\nBcc: x@example.com")]
    [InlineData("office@athensdrama.test, x@example.com")]
    [InlineData("")]
    public void AReplyToThatIsntOneAddress_IsRefused(string replyTo) =>
        Assert.Throws<ArgumentException>(() =>
            EmailMime.Build(new EmailMessage("maria@test.example", "Hello", "Body") { ReplyTo = replyTo }, From, Now));

    [Theory]
    [InlineData("Bcc")]
    [InlineData("to")]
    [InlineData("Content-Type")]
    [InlineData("X-Evil: yes\r\nBcc")]
    [InlineData("List Unsubscribe")]
    public void AnExtraHeader_CantReplaceTheMessagesOwn_OrBeMalformed(string name) =>
        Assert.Throws<ArgumentException>(() => EmailMime.Build(new EmailMessage("maria@test.example", "Hello", "Body")
        {
            Headers = new Dictionary<string, string> { [name] = "x@example.com" },
        }, From, Now));

    // --- The folder sender ---

    [Fact]
    public async Task Pickup_WritesAMultipartEml_AndTheHtmlBesideIt()
    {
        PickupDirectoryEmailSender sender = Pickup();

        await sender.SendAsync(new EmailMessage("maria@test.example", "Hello", "Plain words https://secretariart.test/x?a=1&b=2")
        {
            HtmlBody = "<p>Html words</p>",
        });

        string eml = Assert.Single(Directory.GetFiles(_folder, "*.eml"));
        MimeMessage saved = await MimeMessage.LoadAsync(eml);
        Assert.IsType<MultipartAlternative>(saved.Body);
        Assert.Equal("<p>Html words</p>", saved.HtmlBody);
        Assert.Equal("<p>Html words</p>", await File.ReadAllTextAsync(Path.ChangeExtension(eml, ".html")));
        // 8bit: the link reads as it is in the file, as QA reads it (no quoted-printable "=3D").
        Assert.Contains("https://secretariart.test/x?a=1&b=2", await File.ReadAllTextAsync(eml));
        MailboxAddress from = Assert.Single(saved.From.Mailboxes);
        Assert.Equal(("SecretariArt", "no-reply@secretariart.app"), (from.Name, from.Address));
    }

    [Fact]
    public async Task Pickup_APlainMessage_HasNoHtmlFile()
    {
        await Pickup().SendAsync(new EmailMessage("maria@test.example", "Hello", "Plain words"));

        Assert.Single(Directory.GetFiles(_folder, "*.eml"));
        Assert.Empty(Directory.GetFiles(_folder, "*.html"));
    }

    // --- The SMTP sender ---

    [Fact]
    public async Task Smtp_DeliversTheMessage_SigningInWhenAUserIsSet()
    {
        await using var server = new SmtpStub();
        SmtpEmailSender sender = Smtp(server.Port, userName: "relay-user", password: "relay-pass");

        await sender.SendAsync(new EmailMessage("maria@test.example", "Δραματική Σχολή: hello", "Plain words")
        {
            HtmlBody = "<p>Html words</p>",
            ReplyTo = "office@athensdrama.test",
        });

        SmtpStub.Delivery delivery = Assert.Single(server.Received);
        Assert.Equal("no-reply@secretariart.test", delivery.MailFrom);
        Assert.Equal(["maria@test.example"], delivery.Recipients);
        Assert.Equal("|relay-user|relay-pass", delivery.Credentials);
        MimeMessage received = MimeMessage.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(delivery.Data)));
        Assert.Equal("Δραματική Σχολή: hello", received.Subject);
        Assert.Equal("Plain words", received.TextBody?.TrimEnd());
        Assert.Equal("<p>Html words</p>", received.HtmlBody?.TrimEnd());
        Assert.Equal("office@athensdrama.test", Assert.Single(received.ReplyTo.Mailboxes).Address);
    }

    [Fact]
    public async Task Smtp_WithoutAUser_DoesntSignIn()
    {
        await using var server = new SmtpStub();

        await Smtp(server.Port).SendAsync(new EmailMessage("maria@test.example", "Hello", "Plain words"));

        Assert.Null(Assert.Single(server.Received).Credentials);
    }

    // Callers log what they catch, and a server's refusal quotes the address: only the codes come through.
    [Fact]
    public async Task Smtp_ARefusedRecipient_Throws_WithoutTheAddress()
    {
        await using var server = new SmtpStub { RefuseRecipients = true };

        EmailNotSentException refused = await Assert.ThrowsAsync<EmailNotSentException>(() =>
            Smtp(server.Port).SendAsync(new EmailMessage("maria@test.example", "Hello", "Plain words")));

        Assert.DoesNotContain("maria", refused.ToString());
        Assert.Null(refused.InnerException);
        Assert.Empty(server.Received);
    }

    [Fact]
    public async Task Smtp_ANoServer_Throws()
    {
        // A port bound for the whole test but never listened on: connecting is refused, and nothing else can take it.
        using var bound = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
        bound.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        int port = ((System.Net.IPEndPoint)bound.LocalEndPoint!).Port;

        await Assert.ThrowsAnyAsync<Exception>(() => Smtp(port).SendAsync(new EmailMessage("maria@test.example", "Hello", "Body")));
    }

    // --- The settings, checked at start ---

    [Fact]
    public void Development_NeedsNoEmailSettings() =>
        Assert.True(Validate(new EmailSettings(), "Development").Succeeded);

    [Fact]
    public void OutsideDevelopment_TheDeliveryMustBeSaid()
    {
        ValidateOptionsResult result = Validate(new EmailSettings { PublicUrl = "https://secretariart.example" }, "Production");

        Assert.True(result.Failed);
        Assert.Contains("Email:Delivery must be set outside Development", result.FailureMessage);
        Assert.True(Validate(new EmailSettings { PublicUrl = "https://secretariart.example", Delivery = EmailDelivery.Pickup }, "Production").Succeeded);
    }

    [Fact]
    public void Smtp_NeedsAHostAndASender()
    {
        ValidateOptionsResult result = Validate(new EmailSettings { Delivery = EmailDelivery.Smtp }, "Development");

        Assert.Contains("Email:Smtp:Host must be set", result.FailureMessage);
        Assert.Contains("Email:From must be set when Email:Delivery is Smtp", result.FailureMessage);
        Assert.True(Validate(SmtpSettings(), "Development").Succeeded);
    }

    [Theory]
    [InlineData("not an address")]
    [InlineData("a@x.test, b@x.test")]
    public void TheSender_MustBeOneAddress(string from)
    {
        EmailSettings settings = SmtpSettings();
        settings.From = from;

        Assert.Contains("Email:From must be one email address", Validate(settings, "Development").FailureMessage);
    }

    [Fact]
    public void Smtp_AUserNeedsAPassword_AndAPortMustExist()
    {
        EmailSettings settings = SmtpSettings();
        settings.Smtp.UserName = "relay-user";
        settings.Smtp.Port = 0;

        ValidateOptionsResult result = Validate(settings, "Development");

        Assert.Contains("UserName and Email:Smtp:Password go together", result.FailureMessage);
        Assert.Contains("Email:Smtp:Port must be between 1 and 65535", result.FailureMessage);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(301)]
    public void Smtp_TheTimeoutIsBounded(int seconds)
    {
        EmailSettings settings = SmtpSettings();
        settings.Smtp.TimeoutSeconds = seconds;

        Assert.Contains("Email:Smtp:TimeoutSeconds must be between 1 and 300", Validate(settings, "Development").FailureMessage);
    }

    // Step 6: how long class changes wait to be grouped. 0 sends each at once; more than an hour isn't "about ten minutes".
    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public void GroupMinutes_IsBounded(int minutes, bool valid)
    {
        ValidateOptionsResult result = Validate(new EmailSettings { GroupMinutes = minutes }, "Development");

        Assert.Equal(valid, result.Succeeded);
        if (!valid)
        {
            Assert.Contains("Email:GroupMinutes must be between 0 and 60", result.FailureMessage);
        }
    }

    // Outside Development the password and every email are encrypted on the way; clear text only to a server on this
    // machine or the Mailpit container. Auto and StartTlsWhenAvailable fall back to clear text, so they're refused.
    [Theory]
    [InlineData("StartTls", "smtp.secretariart.test", true)]
    [InlineData("SslOnConnect", "smtp.secretariart.test", true)]
    [InlineData("None", "localhost", true)]
    [InlineData("None", "127.0.0.1", true)]
    [InlineData("None", "mailpit", true)]
    [InlineData("None", "smtp.secretariart.test", false)]
    [InlineData("Auto", "smtp.secretariart.test", false)]
    [InlineData("StartTlsWhenAvailable", "smtp.secretariart.test", false)]
    [InlineData("Auto", "localhost", false)]
    public void OutsideDevelopment_SmtpMustBeEncrypted_UnlessLocal(string security, string host, bool allowed)
    {
        EmailSettings settings = SmtpSettings();
        settings.PublicUrl = "https://secretariart.example";
        settings.Smtp.Host = host;
        settings.Smtp.Security = Enum.Parse<SecureSocketOptions>(security);

        ValidateOptionsResult result = Validate(settings, "Production");

        Assert.Equal(allowed, result.Succeeded);
        if (!allowed)
        {
            Assert.Contains("Email:Smtp:Security must be StartTls (port 587) or SslOnConnect (port 465) outside Development", result.FailureMessage);
        }
        // Development may use any (a developer's own test server).
        Assert.True(Validate(settings, "Development").Succeeded);
    }

    // The password may come from the environment or user-secrets, never from a settings file that is checked in or
    // copied into the image.
    [Theory]
    [InlineData("appsettings.json", true)]
    [InlineData("appsettings.Production.json", true)]
    [InlineData("secrets.json", false)]
    public void TheSmtpPassword_IsRefusedFromAnAppsettingsFile(string file, bool refused)
    {
        Directory.CreateDirectory(_folder);
        string path = Path.Combine(_folder, file);
        File.WriteAllText(path, """{ "Email": { "Smtp": { "Password": "in-a-file" } } }""");
        IConfigurationRoot configuration = new ConfigurationBuilder().AddJsonFile(path).Build();

        ValidateOptionsResult result = new EmailSettingsValidator(new Host("Development"), configuration).Validate(null, new EmailSettings());

        Assert.Equal(refused, result.Failed);
        if (refused)
        {
            Assert.Contains("Email:Smtp:Password must not be in an appsettings file", result.FailureMessage);
            // The message names the setting, never its value.
            Assert.DoesNotContain("in-a-file", result.FailureMessage);
        }
    }

    [Fact]
    public void TheSmtpPassword_FromTheEnvironment_IsFine()
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Email:Smtp:Password"] = "from-env" }).Build();

        Assert.True(new EmailSettingsValidator(new Host("Production"), configuration)
            .Validate(null, new EmailSettings { PublicUrl = "https://secretariart.example", Delivery = EmailDelivery.Pickup }).Succeeded);
    }

    private static EmailSettings SmtpSettings() => new()
    {
        Delivery = EmailDelivery.Smtp,
        From = "SecretariArt <no-reply@secretariart.test>",
        Smtp = { Host = "smtp.secretariart.test" },
    };

    private static ValidateOptionsResult Validate(EmailSettings settings, string environment) =>
        new EmailSettingsValidator(new Host(environment), new ConfigurationBuilder().Build()).Validate(null, settings);

    private PickupDirectoryEmailSender Pickup() => new(
        Options.Create(new EmailSettings { PickupDirectory = _folder }), new RemovalNoticeTests.TestEnvironment(),
        TimeProvider.System, NullLogger<PickupDirectoryEmailSender>.Instance);

    private static SmtpEmailSender Smtp(int port, string? userName = null, string? password = null) => new(
        Options.Create(new EmailSettings
        {
            Delivery = EmailDelivery.Smtp,
            From = From.ToString(),
            Smtp = { Host = "127.0.0.1", Port = port, Security = SecureSocketOptions.None, UserName = userName, Password = password, TimeoutSeconds = 5 },
        }),
        TimeProvider.System, NullLogger<SmtpEmailSender>.Instance);

    private static MimeMessage RoundTrip(MimeMessage message)
    {
        var stream = new MemoryStream();
        message.WriteTo(stream);
        stream.Position = 0;
        return MimeMessage.Load(stream);
    }

    private sealed class Host(string environment) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environment;
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
