using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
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

    [Fact]
    public void ATeachersGroups_AreNamedUpToThree_AndTheRestCounted()
    {
        string[] groups = ["Acting (group A)", "Acting (group B)", "Mime (group A)", "Voice (group A)", "Voice (group B)"];

        RemovalNotice notice = RemovalNotice.For("Atelier", "Dimitra", "teacher", groups, 0, owes: false, "https://x.test");

        Assert.Equal("Atelier: you're no longer a teacher there. " +
                     "You no longer teach Acting (group A), Acting (group B), Mime (group A) and 2 more groups.", notice.Bell);
        Assert.Contains("and 1 more group.", RemovalNotice.For("Atelier", "D", "teacher", groups[..4], 0, false, null).Bell);
        Assert.Contains("You no longer teach Acting (group A), Acting (group B) and Mime (group A).",
            RemovalNotice.For("Atelier", "D", "teacher", groups[..3], 0, false, null).Bell);
    }

    [Fact]
    public void AStudentWhoOwesNothing_IsNotSentToMyPayments_AndSeveralCheckInsArePlural()
    {
        RemovalNotice notice = RemovalNotice.For("Atelier", "Maria", "student", [], 2, owes: false, "https://x.test");

        Assert.Equal("Atelier: you're no longer a student there. Your 2 upcoming check-ins were cancelled: you won't be billed for them.", notice.Bell);
        Assert.Null(notice.BellUrl);
        Assert.DoesNotContain("My payments", notice.Body);
        Assert.DoesNotContain("https://", notice.Body);
    }

    [Fact]
    public void WithNoAddressForTheSite_TheEmailNamesMyPayments_WithoutALink()
    {
        RemovalNotice notice = RemovalNotice.For("Atelier", "Maria", "student", [], 0, owes: true, siteUrl: null);

        Assert.EndsWith("\n\nWhat you still owe there is on My payments.\n", notice.Body);
    }

    [Fact]
    public void ALongBellText_IsCutToFitItsColumn()
    {
        string[] groups = [new string('C', 150) + " (group A)", new string('D', 150) + " (group A)", new string('E', 150) + " (group A)"];

        RemovalNotice notice = RemovalNotice.For(new string('S', 150), "D", "teacher and student", groups, 3, owes: true, null);

        Assert.Equal(TextLimits.Long, notice.Bell.Length);
        // The groups are cut, never the pointer to My payments.
        Assert.EndsWith("… What you still owe there is on My payments.", notice.Bell);

        RemovalNotice owingNothing = RemovalNotice.For(new string('S', 150), "D", "teacher", groups, 0, owes: false, null);
        Assert.Equal(TextLimits.Long, owingNothing.Bell.Length);
        Assert.EndsWith("…", owingNothing.Bell);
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
        RemovalNotice notice = RemovalNotice.For(school, "Maria", "student", [], 0, owes: false, null);

        await sender.SendAsync(new EmailMessage("maria@test.example\r\nCc: x@example.com", notice.Subject, notice.Body));

        // Line endings as the source file has them (a checkout may turn them into CRLF).
        string eml = (await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(_folder, "*.eml")))).Replace("\r\n", "\n");
        string[] headers = eml[..eml.IndexOf("\n\n", StringComparison.Ordinal)].Split('\n');
        Assert.Equal(["From", "To", "Subject", "Date", "Content-Type"], headers.Select(h => h.Split(':')[0]));
        Assert.Equal("Subject: You're no longer a student at Atelier Bcc: everyone@example.com", headers[2]);
        Assert.Equal("To: maria@test.example Cc: x@example.com", headers[1]);
    }

    [Fact]
    public void HeaderValue_KeepsOrdinaryText_AndGreek()
    {
        Assert.Equal("You're no longer a student at Δραματική Σχολή – Αθήνα",
            PickupDirectoryEmailSender.HeaderValue("You're no longer a student at Δραματική Σχολή – Αθήνα"));
        Assert.Equal("a b", PickupDirectoryEmailSender.HeaderValue("a\tb\0"));
    }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "Tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string EnvironmentName { get; set; } = "Testing";
    }
}
