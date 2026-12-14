using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using SecretariArt.Services;

namespace SecretariArt.Tests.Services;

// Email notifications step 3: every email in one layout, an HTML part (EmailLayout, rendered with HtmlRenderer) and a
// plain-text part built from the same content (EmailContent.PlainText).
public sealed partial class EmailLayoutTests : IDisposable
{
    private const string School = "<b>Athens</b> & \"Lyceum\" 'Arts'";
    private const string Name = "Maria <script>alert(1)</script>";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sa-mail-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static Task<EmailMessage> RemovalEmail(string school = School, string name = Name, bool owes = true) =>
        TestEmail.Renderer().RenderAsync("maria@test.example",
            RemovalNotice.For(school, name, [SecretariArt.Models.MembershipRole.Student], [], 2, owes, TestEmail.PublicUrl).Email(TestCulture.English));

    [Fact]
    public async Task BothParts_ArePresent_AndTheHtmlSaysEveryLineOfTheText()
    {
        EmailMessage email = await TestEmail.Renderer().RenderAsync("rena@test.example",
            PasswordResetService.ResetEmail("Rena", $"{TestEmail.PublicUrl}/account/reset-password?email=rena&code=abc"));

        Assert.Equal("Reset your SecretariArt password", email.Subject);
        Assert.NotNull(email.HtmlBody);
        string html = VisibleText(email.HtmlBody);
        foreach (string line in email.Body.Split('\n').Where(l => l.Trim() is { Length: > 0 } and not "--"))
        {
            Assert.Contains(line, html);
        }
        // The button's words are the HTML's own; the text part shows the address on its own line instead.
        Assert.Contains("Choose a new password", html);
        Assert.Contains($"within two hours:\n{TestEmail.PublicUrl}/account/reset-password?email=rena&code=abc\n", email.Body);
        Assert.Equal("Reset your SecretariArt password", Regex.Match(email.HtmlBody, "<title>(.*)</title>").Groups[1].Value);
    }

    [Fact]
    public async Task ASchoolAndPersonsTypedNames_AreEncodedInTheHtml_AndReadAsTypedInTheText()
    {
        EmailMessage email = await RemovalEmail();

        Assert.DoesNotContain("<b>", email.HtmlBody);
        Assert.DoesNotContain("<script", email.HtmlBody);
        Assert.Contains("&lt;b&gt;Athens&lt;/b&gt; &amp; &quot;Lyceum&quot; &#x27;Arts&#x27;", email.HtmlBody);
        Assert.Contains("Hello Maria &lt;script&gt;alert(1)&lt;/script&gt;,", email.HtmlBody);
        // In the HTML a mail program shows, and in the text, they read as typed.
        Assert.Contains($"You're no longer a student at {School}.", VisibleText(email.HtmlBody!));
        Assert.StartsWith($"Hello {Name},\n\nYou're no longer a student at {School}.", email.Body);
        Assert.Contains($"You get this email because you were a student at {School}.\nSent by SecretariArt for {School}.\n", email.Body);
        Assert.Equal($"You're no longer a student at {School}", email.Subject);
    }

    // Greek letters go through as they are (the default encoder would write each one as &#x…;), while markup in the
    // same names is still encoded.
    [Fact]
    public async Task GreekNames_StayGreekInTheHtml_AndMarkupInThemIsStillEncoded()
    {
        EmailMessage email = await RemovalEmail("Δραματική Σχολή <Αθήνα> & \"Λύκειο\"", "Ελευθερία");

        Assert.Contains("Hello Ελευθερία,", email.HtmlBody);
        Assert.Contains("Δραματική Σχολή &lt;Αθήνα&gt; &amp; &quot;Λύκειο&quot;", email.HtmlBody);
        Assert.DoesNotContain("&#x3", email.HtmlBody);
        Assert.DoesNotContain("<Αθήνα>", email.HtmlBody);
        Assert.Contains("You're no longer a student at Δραματική Σχολή <Αθήνα> & \"Λύκειο\".", email.Body);
    }

    [Fact]
    public async Task EveryLink_StartsWithThePublicUrl_AndTheHtmlLoadsNothingFromElsewhere()
    {
        EmailMessage email = await RemovalEmail();

        string[] links = [.. Regex.Matches(email.HtmlBody!, "href=\"([^\"]*)\"").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value))];
        Assert.Equal([$"{TestEmail.PublicUrl}/payments", $"{TestEmail.PublicUrl}/payments"], links);
        Assert.Contains($"My payments:\n{TestEmail.PublicUrl}/payments\n", email.Body);
        // No images (tracking pixels), stylesheets or scripts: nothing to fetch, nothing to tell who opened it.
        Assert.DoesNotMatch("<(img|link|script|iframe)\\b|src=|url\\(", email.HtmlBody!);
        Assert.All(Regex.Matches(WebUtility.HtmlDecode(email.HtmlBody!), @"https?://[^\s""<]*"),
            address => Assert.StartsWith($"{TestEmail.PublicUrl}/", address.Value));
    }

    [Fact]
    public async Task WithNothingOwed_ThereIsNoButton_AndThePartsStillAgree()
    {
        EmailMessage email = await RemovalEmail("Atelier", "Maria", owes: false);

        Assert.DoesNotContain("<a ", email.HtmlBody);
        Assert.DoesNotContain("http", email.Body);
        string html = VisibleText(email.HtmlBody!);
        Assert.Contains("Your 2 upcoming check-ins were cancelled: you won't be billed for them.", html);
        Assert.Contains("Your 2 upcoming check-ins were cancelled: you won't be billed for them.", email.Body);
    }

    // What the pickup folder holds, as a mail program reads it: one multipart message with both parts, and the
    // HTML part again as an .html file beside it.
    [Fact]
    public async Task ThePickupFolder_SavesAMultipartMessage_AndTheHtmlBesideIt()
    {
        var sender = new PickupDirectoryEmailSender(
            Options.Create(new EmailSettings { PickupDirectory = _folder }), new RemovalNoticeTests.TestEnvironment(),
            TimeProvider.System, NullLogger<PickupDirectoryEmailSender>.Instance);
        EmailMessage email = await RemovalEmail();

        await sender.SendAsync(email);

        MimeMessage saved = await MimeMessage.LoadAsync(Assert.Single(Directory.GetFiles(_folder, "*.eml")));
        Assert.IsType<MultipartAlternative>(saved.Body);
        Assert.Equal(email.Body, saved.TextBody, ignoreLineEndingDifferences: true);
        Assert.Equal(email.HtmlBody, saved.HtmlBody, ignoreLineEndingDifferences: true);
        Assert.Equal(email.HtmlBody, await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(_folder, "*.html"))));
    }

    // The words a mail program shows: no <head> (title, styles), tags as line breaks, entities decoded.
    private static string VisibleText(string html)
    {
        string body = html[html.IndexOf("<body", StringComparison.Ordinal)..];
        string text = WebUtility.HtmlDecode(Tags().Replace(body, "\n"));
        return string.Join("\n", text.Split('\n').Select(l => Spaces().Replace(l, " ").Trim()).Where(l => l.Length > 0)) + "\n";
    }

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
