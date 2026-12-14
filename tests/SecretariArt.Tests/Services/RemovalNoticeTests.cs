using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Services;

// B6 step 4: what a removed person is told (RemovalNotice), and the email sender keeping a school's name from
// breaking the email's header lines.
public sealed class RemovalNoticeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sa-mail-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // The bell as the removal words it (RemovalNotice.BellText), in English: what a person who never chose a language reads.
    private static string Bell(string role, IReadOnlyList<string> groups, int cancelledCheckIns, bool owes) =>
        RemovalNotice.BellText("Atelier", role, severalRoles: false, groups, cancelledCheckIns, owes, TestCulture.English);

    [Fact]
    public void ATeachersGroups_AreNamedUpToThree_AndTheRestCounted()
    {
        string[] groups = ["Acting (group A)", "Acting (group B)", "Mime (group A)", "Voice (group A)", "Voice (group B)"];

        Assert.Equal("Atelier: you're no longer a teacher there. " +
                     "You no longer teach Acting (group A), Acting (group B), Mime (group A) and 2 more groups.", Bell("a teacher", groups, 0, false));
        Assert.Contains("and 1 more group.", Bell("a teacher", groups[..4], 0, false));
        Assert.Contains("You no longer teach Acting (group A), Acting (group B) and Mime (group A).", Bell("a teacher", groups[..3], 0, false));
    }

    [Fact]
    public void AStudentWhoOwesNothing_IsNotSentToMyPayments_AndSeveralCheckInsArePlural()
    {
        RemovalNotice notice = RemovalNotice.For("Atelier", "Maria", [MembershipRole.Student], [], 2, owes: false, "https://x.test");

        Assert.Equal("Atelier: you're no longer a student there. Your 2 upcoming check-ins were cancelled: you won't be billed for them.", Bell("a student", [], 2, false));
        Assert.Null(notice.BellUrl);
        Assert.Null(notice.Email(TestCulture.English).Link);
        Assert.DoesNotContain("My payments", notice.Email(TestCulture.English).PlainText());
        Assert.DoesNotContain("https://", notice.Email(TestCulture.English).PlainText());
    }

    [Fact]
    public void WithNoAddressForTheSite_TheEmailNamesMyPayments_WithoutALink()
    {
        RemovalNotice notice = RemovalNotice.For("Atelier", "Maria", [MembershipRole.Student], [], 0, owes: true, siteUrl: null);

        Assert.Null(notice.Email(TestCulture.English).Link);
        Assert.Equal("What you still owe there is on My payments.", notice.Email(TestCulture.English).Paragraphs[^1]);
        Assert.Contains("\n\nWhat you still owe there is on My payments.\n\n-- \n", notice.Email(TestCulture.English).PlainText());
    }

    [Fact]
    public void ALongBellText_IsCutToFitItsColumn()
    {
        string[] groups = [new string('C', 150) + " (group A)", new string('D', 150) + " (group A)", new string('E', 150) + " (group A)"];

        string bell = RemovalNotice.BellText(new string('S', 150), "a teacher and student", false, groups, 3, owes: true, TestCulture.English);

        Assert.Equal(TextLimits.Long, bell.Length);
        // The groups are cut, never the pointer to My payments.
        Assert.EndsWith("… What you still owe there is on My payments.", bell);

        string owingNothing = RemovalNotice.BellText(new string('S', 150), "a teacher", false, groups, 0, owes: false, TestCulture.English);
        Assert.Equal(TextLimits.Long, owingNothing.Length);
        Assert.EndsWith("…", owingNothing);
    }

    [Theory]
    [InlineData("Atelier\r\nBcc: everyone@example.com")]
    [InlineData("Atelier\nBcc: everyone@example.com")]
    [InlineData("Atelier\rBcc: everyone@example.com")]
    [InlineData("Atelier\u2028Bcc: everyone@example.com")]
    [InlineData("Atelier\u0085Bcc: everyone@example.com")]
    public async Task ALineBreakInASchoolsName_NeverStartsAnotherHeader(string school)
    {
        var sender = new PickupDirectoryEmailSender(
            Options.Create(new EmailSettings { PickupDirectory = _folder }), new TestEnvironment(),
            TimeProvider.System, NullLogger<PickupDirectoryEmailSender>.Instance);
        RemovalNotice notice = RemovalNotice.For(school, "Maria", [MembershipRole.Student], [], 0, owes: false, null);

        await sender.SendAsync(await TestEmail.Renderer().RenderAsync("maria@test.example", notice.Email(TestCulture.English)));

        // Read back as a mail program would: one recipient, no Bcc or Cc, and the whole name in the subject.
        MimeMessage saved = await MimeMessage.LoadAsync(Assert.Single(Directory.GetFiles(_folder, "*.eml")));
        Assert.Equal("maria@test.example", Assert.Single(saved.To.Mailboxes).Address);
        Assert.Empty(saved.Bcc);
        Assert.Empty(saved.Cc);
        Assert.Equal("You're no longer a student at Atelier Bcc: everyone@example.com", saved.Subject);
    }

    // A recipient that isn't one plain address isn't cleaned into something that might still parse: nothing is written.
    [Theory]
    [InlineData("maria@test.example\r\nCc: x@example.com")]
    [InlineData("maria@test.example, x@example.com")]
    [InlineData("Maria <maria@test.example>")]
    [InlineData("not an address")]
    public async Task ARecipientThatIsntOneAddress_IsRefused(string to)
    {
        var sender = new PickupDirectoryEmailSender(
            Options.Create(new EmailSettings { PickupDirectory = _folder }), new TestEnvironment(),
            TimeProvider.System, NullLogger<PickupDirectoryEmailSender>.Instance);

        await Assert.ThrowsAsync<ArgumentException>(() => sender.SendAsync(new EmailMessage(to, "Hello", "Body")));

        Assert.False(Directory.Exists(_folder) && Directory.GetFiles(_folder).Length > 0);
    }

    [Fact]
    public void HeaderValue_KeepsOrdinaryText_AndGreek()
    {
        Assert.Equal("You're no longer a student at Δραματική Σχολή – Αθήνα",
            EmailMime.HeaderValue("You're no longer a student at Δραματική Σχολή – Αθήνα"));
        Assert.Equal("a b", EmailMime.HeaderValue("a\tb\0"));
    }

    internal sealed class TestEnvironment : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "Tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string EnvironmentName { get; set; } = "Testing";
    }
}
