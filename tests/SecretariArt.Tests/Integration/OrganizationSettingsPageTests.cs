using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Models;
using SecretariArt.Services;
using static SecretariArt.Tests.Integration.FieldErrorAssertions;

namespace SecretariArt.Tests.Integration;

// Email notifications step 8, through the real pages: an organisation's admins set its office email on Settings (the
// Reply-To of its emails), and the platform admin's approval page flags a requested name that could pass for
// SecretariArt or another site. Athens' office email is put back to none after each test.
[Collection(IntegrationTests.Name)]
public class OrganizationSettingsPageTests(SecretariArtFactory factory) : IAsyncLifetime
{
    // Tests here pin demo people's languages (SignInReadingAsync saves them on the account): each test puts them
    // back as they were, so the shared database keeps the demo's seeded languages between tests and classes.
    private IDisposable? _languages;

    public Task InitializeAsync()
    {
        _languages = factory.KeepingLanguages();
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _languages?.Dispose();
        return Task.CompletedTask;
    }

    private const string Eleni = "eleni@demo.secretariart.app";     // admin, Athens
    private const string Dimitra = "dimitra@demo.secretariart.app"; // teacher, Athens; student, Patras
    private const string Giorgos = "giorgos@demo.secretariart.app"; // student, Athens
    private const string PlatformAdmin = "platform@demo.secretariart.app";

    private int Athens => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
    private int Patras => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "PATRAS26").Id);

    private static string SettingsPage(int organizationId) => $"/admin/{organizationId}/settings";

    private static Dictionary<string, string> Office(string typed) => new() { ["_handler"] = "organization-settings", ["Input.OfficeEmail"] = typed };

    private string? Stored(int organizationId) => factory.Query(db => db.Organizations.Single(o => o.Id == organizationId).OfficeEmail);

    private void SetOffice(int organizationId, string? office) => factory.Query(db =>
    {
        db.Organizations.Single(o => o.Id == organizationId).OfficeEmail = office;
        return db.SaveChanges();
    });

    private async Task<HttpClient> SignedInAsync(string email)
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInReadingAsync(email, Languages.English);
        return browser;
    }

    [Fact]
    public async Task AnAdminSetsTheOfficeEmail_AndTheSchoolsEmailsReplyToIt()
    {
        try
        {
            HttpClient eleni = await SignedInAsync(Eleni);
            string page = SettingsPage(Athens);

            Assert.Contains($"href=\"/admin/{Athens}/settings\"", await eleni.GetStringAsync($"/admin/{Athens}/members"));
            string form = WebUtility.HtmlDecode(await eleni.GetStringAsync(page));
            Assert.Contains("Emails to your students and teachers come from <strong><span>Athens Drama School</span> via SecretariArt</strong>.", form);

            HttpResponseMessage saved = await eleni.SubmitFormAsync(page, page, Office("  office@athensdrama.test "));

            Assert.Equal(page, saved.RequestMessage!.RequestUri!.AbsolutePath);
            string after = WebUtility.HtmlDecode(await saved.Content.ReadAsStringAsync());
            Assert.Contains("Settings saved. Replies to your emails now go to office@athensdrama.test.", after);
            Assert.Contains("value=\"office@athensdrama.test\"", after);
            Assert.Equal("office@athensdrama.test", Stored(Athens));

            // The next email to Giorgos from Athens replies to the office; one to Dimitra from Patras doesn't. A kind that
            // leaves at once (payment emails made at night wait until 08:00, so the test would depend on the hour).
            factory.Emails.Clear();
            // Both read English here (the demo seeds them with Greek: Greek step 8); put back after the test.
            factory.SetLanguage(Giorgos, Languages.English);
            factory.SetLanguage(Dimitra, Languages.English);
            using (IServiceScope scope = factory.Services.CreateScope())
            {
                var notifications = scope.ServiceProvider.GetRequiredService<INotificationService>();
                var db = scope.ServiceProvider.GetRequiredService<SecretariArt.Data.SecretariArtDbContext>();
                string giorgos = db.Users.Single(u => u.Email == Giorgos).Id, dimitra = db.Users.Single(u => u.Email == Dimitra).Id;
                await notifications.AddAsync([giorgos], Athens, NotificationKind.JoinApproved, Wording.Same("Athens Drama School: your request to join was approved."), "/");
                await notifications.AddAsync([dimitra], Patras, NotificationKind.JoinApproved, Wording.Same("Patras Dance Studio: your request to join was approved."), "/");
                await db.SaveChangesAsync();
            }
            await factory.SendQueuedEmailsAsync();
            EmailMessage athens = Assert.Single(factory.Emails.To(Giorgos));
            Assert.Equal(("Athens Drama School via SecretariArt", "office@athensdrama.test"), (athens.FromName, athens.ReplyTo));
            EmailMessage patras = Assert.Single(factory.Emails.To(Dimitra));
            Assert.Equal(("Patras Dance Studio via SecretariArt", (string?)null), (patras.FromName, patras.ReplyTo));

            // Emptying the field takes it away again.
            HttpResponseMessage cleared = await eleni.SubmitFormAsync(page, page, Office(""));
            string clearedHtml = WebUtility.HtmlDecode(await cleared.Content.ReadAsStringAsync());
            Assert.Contains("Settings saved. Your emails now say that replies aren't read.", clearedHtml);
            Assert.Null(Stored(Athens));
            // The old address is told it no longer gets replies (from the school, with no Reply-To).
            await factory.SendQueuedEmailsAsync();
            EmailMessage toOld = Assert.Single(factory.Emails.To("office@athensdrama.test"));
            Assert.Equal(("Athens Drama School: this address is no longer its office email", "Athens Drama School via SecretariArt", (string?)null),
                (toOld.Subject, toOld.FromName, toOld.ReplyTo));
        }
        finally
        {
            SetOffice(Athens, null);
        }
    }

    // Two addresses fail the field's own check; a name with an address ("Office <…>") passes it but isn't one plain
    // address, which the service refuses. Either way: under the field, linked to it, what was typed kept, no alert.
    [Theory]
    [InlineData("office@athensdrama.test, x@example.com", "Enter a valid email address, e.g. name@example.com.")]
    [InlineData("Office <office@athensdrama.test>", "Enter one email address, e.g. office@example.com.")]
    public async Task AnOfficeEmailThatIsntOneAddress_IsRefusedUnderTheField(string typed, string message)
    {
        SetOffice(Athens, "office@athensdrama.test");
        try
        {
            HttpClient eleni = await SignedInAsync(Eleni);
            string page = SettingsPage(Athens);

            HttpResponseMessage refused = await eleni.SubmitFormAsync(page, page, Office(typed));

            string html = await refused.Content.ReadAsStringAsync();
            AssertErrorsLinked(html, new Dictionary<string, string> { ["office-email"] = message });
            AssertNoFormAlert(html);
            Assert.Contains($"value=\"{WebUtility.HtmlEncode(typed)}\"", html);
            Assert.Equal("office@athensdrama.test", Stored(Athens));
        }
        finally
        {
            SetOffice(Athens, null);
        }
    }

    // The organisation is the route's: Eleni can't open or post Patras' settings (with a token from her own page),
    // and a teacher can't open Athens'.
    [Fact]
    public async Task AnotherSchoolsSettings_AreRefused_PageAndPost()
    {
        HttpClient eleni = await SignedInAsync(Eleni);

        Assert.Equal("/account/access-denied", (await eleni.GetAsync(SettingsPage(Patras))).RequestMessage!.RequestUri!.AbsolutePath);
        HttpResponseMessage crafted = await eleni.SubmitFormAsync(SettingsPage(Athens), SettingsPage(Patras), Office("evil@example.com"));
        Assert.Equal("/account/access-denied", crafted.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Null(Stored(Patras));
        Assert.Null(Stored(Athens));

        HttpClient dimitra = await SignedInAsync(Dimitra);
        Assert.Equal("/account/access-denied", (await dimitra.GetAsync(SettingsPage(Athens))).RequestMessage!.RequestUri!.AbsolutePath);
        HttpResponseMessage teacherPost = await dimitra.SubmitFormAsync("/account/profile", SettingsPage(Athens), Office("evil@example.com"));
        Assert.Equal("/account/access-denied", teacherPost.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Null(Stored(Athens));
    }

    // A name with a web address, an email address or "SecretariArt" in it is flagged beside the request (never
    // blocked: Approve is still there); an ordinary one isn't.
    [Theory]
    [InlineData("SecretariArt Security Team", "it contains the word SecretariArt.")]
    [InlineData("Verify at secretariart-login.com", "it contains a web address and the word SecretariArt.")]
    [InlineData("Write to help@studio.example", "it contains an email address.")]
    [InlineData("Volos Dance Studio", null)]
    public async Task ThePlatformApprovalPage_FlagsANameThatCouldMislead(string name, string? flag)
    {
        string unique = $"{name} {Guid.NewGuid():N}"[..(name.Length + 6)];
        int id = factory.Query(db =>
        {
            var organization = new Organization
            {
                Name = unique, Type = OrganizationType.DanceSchool, City = "Volos", ContactEmail = "owner@studio.example",
                RequestedById = db.Users.Single(u => u.Email == Giorgos).Id, RequestedAt = DateTime.UtcNow,
            };
            db.Organizations.Add(organization);
            db.SaveChanges();
            return organization.Id;
        });
        try
        {
            HttpClient platform = await SignedInAsync(PlatformAdmin);
            string html = WebUtility.HtmlDecode(await platform.GetStringAsync("/platform/organizations"));

            string row = html[html.IndexOf(unique, StringComparison.Ordinal)..];
            row = row[..row.IndexOf("</tr>", StringComparison.Ordinal)];
            if (flag == null)
            {
                Assert.DoesNotContain("name-warning", row);
            }
            else
            {
                Assert.Contains("class=\"name-warning", row);
                Assert.Contains(flag, row);
                // The sender as the emails write it, in the page's language (Greek step 7: no longer marked English).
                Assert.Contains($"Its emails would come from \"{EmailMime.SchoolSender(unique)}\"", System.Text.RegularExpressions.Regex.Replace(row, "<[^>]+>", ""));
                Assert.DoesNotContain("<span lang=\"en\">", row);
            }
            Assert.Contains($"name=\"ApproveId\" value=\"{id}\"", row);
        }
        finally
        {
            factory.Query(db => db.Organizations.Where(o => o.Id == id).ExecuteDelete());
        }
    }
}
