using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SecretariArt.Extensions;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Integration;

// Greek step 7: a class email to someone who chose Greek carries its turn-off link in Greek, and the link opens the
// turn-off page, which a Greek browser reads in Greek and which turns off that one kind. The one-click header is the
// same as in English.
public class GreekTurnOffFlowTests(SecretariArtFactory factory) : IClassFixture<SecretariArtFactory>
{
    [Fact]
    public async Task AGreekReadersTurnOffLink_IsGreek_AndTurnsOffThatKind()
    {
        HttpClient browser = factory.CreateBrowser();
        string address = await browser.RegisterNewUserAsync("Nefeli");
        await browser.SubmitFormAsync("/account/profile", "/language", new() { ["language"] = Languages.Greek, ["returnUrl"] = "/account/profile" });
        string userId = factory.Query(db => db.Users.Single(u => u.Email == address).Id);
        int athens = factory.Query(db => db.Organizations.Single(o => o.Name == "Athens Drama School").Id);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            // The app's own services, with a public address for the links (the test host has none, and no request here).
            IServiceProvider services = scope.ServiceProvider;
            var notifications = new NotificationService(services.GetRequiredService<SecretariArtDbContext>(), services.GetRequiredService<TimeProvider>(),
                services.GetRequiredService<IOptions<LocalizationSettings>>(), services.GetRequiredService<IEmailOutbox>(),
                Options.Create(new EmailSettings { PublicUrl = "http://localhost" }), services.GetRequiredService<EmailTurnOffTokens>());
            await notifications.AddAsync([userId], athens, NotificationKind.ClassChanged,
                Wording.Of(c => Languages.Of(c) == Languages.Greek ? "Athens Drama School: νέα ώρα μαθήματος." : "Athens Drama School: a new class."),
                "/schedule");
            await scope.ServiceProvider.GetRequiredService<SecretariArtDbContext>().SaveChangesAsync();
        }

        try
        {
            OutgoingEmail email = factory.Query(db => db.OutgoingEmails.Single(e => e.UserId == userId && e.Kind == NotificationKind.ClassChanged));
            Assert.Equal("Athens Drama School: άλλαξαν οι ώρες μαθημάτων σας", email.Subject);
            Match link = Regex.Match(email.Body!, @"\nΑπενεργοποίηση των email για αλλαγές στις ώρες μαθημάτων: (https?://\S+)\n");
            Assert.True(link.Success, email.Body);
            Assert.Contains("Απενεργοποίηση των email για αλλαγές στις ώρες μαθημάτων</a>", WebUtility.HtmlDecode(email.HtmlBody!));
            Assert.Contains("/emails/turn-off/one-click?token=", email.Headers);

            // Opened in a Greek browser, signed out (a phone's mail app): the page asks, in Greek, and changes nothing yet.
            HttpClient visitor = factory.CreateBrowser();
            visitor.DefaultRequestHeaders.AcceptLanguage.ParseAdd("el-GR");
            string page = new Uri(link.Groups[1].Value).PathAndQuery;
            string asked = WebUtility.HtmlDecode(await visitor.GetStringAsync(page));
            Assert.Contains("Απενεργοποίηση των email για αλλαγές στις ώρες μαθημάτων;", asked);
            Assert.Empty(factory.Query(db => db.EmailPreferences.Where(p => p.UserId == userId).ToList()));

            string token = WebUtility.HtmlDecode(Regex.Match(await visitor.GetStringAsync(page), "name=\"Input.Token\" value=\"([^\"]+)\"").Groups[1].Value);
            HttpResponseMessage done = await visitor.SubmitFormAsync(page, "/emails/turn-off", new() { ["_handler"] = "turn-off-emails", ["Input.Token"] = token });

            Assert.Contains("Τα email για αλλαγές στις ώρες μαθημάτων είναι απενεργοποιημένα", WebUtility.HtmlDecode(await done.Content.ReadAsStringAsync()));
            Assert.Equal([NotificationKind.ClassChanged], factory.Query(db => db.EmailPreferences.Where(p => p.UserId == userId).Select(p => p.Kind).ToList()));
        }
        finally
        {
            // The factory's database is shared with other test classes: leave no bell, email or setting behind.
            factory.Query(db => db.Notifications.Where(n => n.UserId == userId).ExecuteDelete() +
                                db.OutgoingEmails.Where(e => e.UserId == userId).ExecuteDelete() +
                                db.EmailPreferences.Where(p => p.UserId == userId).ExecuteDelete());
        }
    }
}
