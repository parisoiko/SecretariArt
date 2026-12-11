using System.Net;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Models;
using SecretariArt.Services;
using static SecretariArt.Tests.Integration.FieldErrorAssertions;

namespace SecretariArt.Tests.Integration;

// Email notifications step 5 through the real pages: the Emails form on My account, the turn-off page an email's
// footer links to (signed out), and the one-click address mail programs post to (no cookie, no antiforgery token).
[Collection(IntegrationTests.Name)]
public class EmailSettingsPageTests(SecretariArtFactory factory)
{
    private const string Profile = "/account/profile";

    private async Task<(HttpClient Browser, string UserId)> NewPersonAsync(string firstName)
    {
        HttpClient browser = factory.CreateBrowser();
        string email = await browser.RegisterNewUserAsync(firstName);
        return (browser, factory.Query(db => db.Users.Single(u => u.Email == email).Id));
    }

    private List<NotificationKind> TurnedOff(string userId) =>
        factory.Query(db => db.EmailPreferences.Where(p => p.UserId == userId).Select(p => p.Kind).ToList()).Order().ToList();

    private string Token(string userId, NotificationKind kind) =>
        factory.Services.GetRequiredService<EmailTurnOffTokens>().Create(userId, kind);

    private static string TurnOffPage(string token) => $"/emails/turn-off?token={Uri.EscapeDataString(token)}";

    private static string OneClick(string token) => $"/emails/turn-off/one-click?token={Uri.EscapeDataString(token)}";

    private static FormUrlEncodedContent OneClickBody() => new(new Dictionary<string, string> { ["List-Unsubscribe"] = "One-Click" });

    private static IEnumerable<KeyValuePair<string, string>> Ticked(params string[] kinds) =>
        [new("_handler", "emails"), .. kinds.Select(k => new KeyValuePair<string, string>("Emails.Receive", k))];

    private static bool IsTicked(string html, NotificationKind kind) =>
        System.Text.RegularExpressions.Regex.IsMatch(html, $"""<input[^>]*id="email-{kind}"[^>]*checked""");

    // A redirect's address without the site ("/account/emails"), absolute or not.
    private static string PathAndQuery(Uri location)
    {
        string url = location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
        return url.StartsWith('/') ? url : "/" + url;
    }

    // ---- My account ----

    [Fact]
    public async Task MyAccount_ListsTheEmails_SavesTheBoxes_AndShowsThemAgain()
    {
        (HttpClient browser, string userId) = await NewPersonAsync("Aliki");
        string page = await browser.GetStringAsync(Profile);

        // Everything is on to start with; the compulsory ones are listed without boxes.
        Assert.Contains("id=\"emails\"", page);
        Assert.True(IsTicked(page, NotificationKind.ClassChanged));
        Assert.True(IsTicked(page, NotificationKind.PaymentReceived));
        Assert.DoesNotContain("id=\"email-PaymentReminder\"", page);
        // They teach nowhere: no box for the groups they teach.
        Assert.DoesNotContain("id=\"email-TeachingChanged\"", page);
        Assert.Contains("Payment reminders", page);
        Assert.Contains("can't be turned off", WebUtility.HtmlDecode(page));

        HttpResponseMessage saved = await browser.SubmitFormPairsAsync(Profile, Profile, Ticked(nameof(NotificationKind.PaymentReceived)));

        string after = await saved.Content.ReadAsStringAsync();
        Assert.Equal(Profile, saved.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("Your email settings have been saved.", after);
        Assert.True(IsTicked(after, NotificationKind.PaymentReceived));
        Assert.False(IsTicked(after, NotificationKind.ClassChanged));
        Assert.Equal([NotificationKind.ClassChanged, NotificationKind.CheckInCancelled, NotificationKind.ChargeWaived], TurnedOff(userId));
    }

    // QA E3: the emails' settings link has no fragment, so it survives sign-in: signed out, it asks you to sign in and
    // comes back to itself, which then opens My account at the Emails section.
    [Fact]
    public async Task TheSettingsLink_SignedOut_SignsIn_ThenOpensTheEmailsSection()
    {
        Assert.Equal("/account/emails", EmailLinks.SettingsPath);
        HttpClient browser = factory.CreateBrowser(followRedirects: false);

        HttpResponseMessage signedOut = await browser.GetAsync(EmailLinks.SettingsPath);
        Assert.Equal(HttpStatusCode.Redirect, signedOut.StatusCode);
        string login = PathAndQuery(signedOut.Headers.Location!);
        Assert.Equal("/account/login?ReturnUrl=%2Faccount%2Femails", login);

        HttpResponseMessage signedIn = await browser.SubmitFormAsync(login, login,
            new() { ["Input.Email"] = "giorgos@demo.secretariart.app", ["Input.Password"] = Data.DbInitializer.DemoPassword });
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.Equal(EmailLinks.SettingsPath, PathAndQuery(signedIn.Headers.Location!));

        HttpResponseMessage settings = await browser.GetAsync(EmailLinks.SettingsPath);
        Assert.Equal(HttpStatusCode.Redirect, settings.StatusCode);
        Assert.Equal("/account/profile#emails", settings.Headers.Location!.OriginalString);

        // Emails sent before the fix link to the section itself: still My account, with the Emails form.
        HttpResponseMessage old = await browser.GetAsync("/account/profile");
        Assert.Equal(HttpStatusCode.OK, old.StatusCode);
        Assert.Contains("id=\"emails\"", await old.Content.ReadAsStringAsync());
    }

    // QA E4: before any save, each box's aria-describedby names only what is on the page (the empty message too).
    [Fact]
    public async Task MyAccount_TheBoxesNameOnlyWhatIsOnThePage()
    {
        (HttpClient browser, _) = await NewPersonAsync("Rena");
        string page = await browser.GetStringAsync(Profile);

        Assert.Contains("aria-describedby=\"Emails_Receive-error email-ClassChanged-hint\"", page);
        AssertDescribedByOnPage(page);
    }

    [Fact]
    public async Task MyAccount_NothingTicked_TurnsOffOnlyWhatCanBeTurnedOff()
    {
        (HttpClient browser, string userId) = await NewPersonAsync("Vasso");

        // Nothing ticked posts no Emails.Receive at all; the compulsory kinds aren't on the form to leave out.
        await browser.SubmitFormPairsAsync(Profile, Profile, Ticked());

        // (Groups you teach has no box for them, so it stays on.)
        Assert.Equal([NotificationKind.ClassChanged, NotificationKind.CheckInCancelled, NotificationKind.PaymentReceived, NotificationKind.ChargeWaived],
            TurnedOff(userId));
    }

    [Fact]
    public async Task MyAccount_ACraftedKind_IsRefusedUnderTheBoxes_AndNothingChanges()
    {
        (HttpClient browser, string userId) = await NewPersonAsync("Manos");

        HttpResponseMessage refused = await browser.SubmitFormPairsAsync(Profile, Profile,
            Ticked(nameof(NotificationKind.ClassChanged), nameof(NotificationKind.AdminNotice)));

        string html = await refused.Content.ReadAsStringAsync();
        AssertErrorsLinked(html, new Dictionary<string, string>
        {
            ["email-ClassChanged"] = "Choose one of the options.",
            ["email-PaymentReceived"] = "Choose one of the options.",
        });
        AssertNoFormAlert(html);
        Assert.DoesNotContain("Your email settings have been saved.", html);
        // What was ticked comes back as it was posted.
        Assert.True(IsTicked(html, NotificationKind.ClassChanged));
        Assert.False(IsTicked(html, NotificationKind.PaymentReceived));
        Assert.Empty(TurnedOff(userId));
    }

    // ---- The turn-off page ----

    [Fact]
    public async Task TheLink_SignedOut_AsksFirst_ThenTurnsOffOnlyThatKind()
    {
        (_, string userId) = await NewPersonAsync("Nefeli");
        string token = Token(userId, NotificationKind.ClassChanged), link = TurnOffPage(token);
        HttpClient visitor = factory.CreateBrowser();

        // Opening it (as a mail scanner does, over and over) changes nothing.
        for (int i = 0; i < 3; i++)
        {
            HttpResponseMessage opened = await visitor.GetAsync(link);
            Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
            Assert.Contains("Turn off emails about class changes?", WebUtility.HtmlDecode(await opened.Content.ReadAsStringAsync()));
        }
        Assert.Empty(TurnedOff(userId));

        // The button posts the token back (a hidden field), as the page's form has it.
        Assert.Contains($"name=\"Input.Token\" value=\"{token}\"", await visitor.GetStringAsync(link));
        HttpResponseMessage done = await visitor.SubmitFormAsync(link, "/emails/turn-off", new() { ["_handler"] = "turn-off-emails", ["Input.Token"] = token });

        string page = WebUtility.HtmlDecode(await done.Content.ReadAsStringAsync());
        Assert.Equal("/emails/turn-off", done.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("Emails about class changes are off", page);
        Assert.Equal([NotificationKind.ClassChanged], TurnedOff(userId));
        // Nobody is named on the page (the link may have been forwarded).
        Assert.DoesNotContain("Nefeli", page);
        Assert.DoesNotContain("@test.example", page);
    }

    [Fact]
    public async Task TheLink_ActsOnWhomItNames_NotOnWhoeverIsSignedIn()
    {
        (_, string hers) = await NewPersonAsync("Ourania");
        (HttpClient someoneElse, string his) = await NewPersonAsync("Panos");

        string token = Token(hers, NotificationKind.PaymentReceived);
        await someoneElse.SubmitFormAsync(TurnOffPage(token), "/emails/turn-off", new() { ["_handler"] = "turn-off-emails", ["Input.Token"] = token });

        Assert.Equal([NotificationKind.PaymentReceived], TurnedOff(hers));
        Assert.Empty(TurnedOff(his));
    }

    [Fact]
    public async Task AChangedLink_SaysItDoesntWork_AndChangesNothing()
    {
        (_, string userId) = await NewPersonAsync("Rodanthi");
        string token = Token(userId, NotificationKind.ClassChanged);
        string changed = token[..^3] + (token[^3] == 'A' ? "BBB" : "AAA");
        HttpClient visitor = factory.CreateBrowser();

        string page = WebUtility.HtmlDecode(await visitor.GetStringAsync(TurnOffPage(changed)));
        Assert.Contains("This link doesn't work", page);
        // No turn-off button (the language switch above the page is the only one).
        Assert.DoesNotContain("<button", page[page.IndexOf("<main")..]);

        // A post with it anyway (a crafted one, with a real page's antiforgery token).
        HttpResponseMessage posted = await visitor.SubmitFormAsync(TurnOffPage(token), "/emails/turn-off",
            new() { ["_handler"] = "turn-off-emails", ["Input.Token"] = changed });
        Assert.Contains("This link doesn't work", WebUtility.HtmlDecode(await posted.Content.ReadAsStringAsync()));
        Assert.Empty(TurnedOff(userId));
    }

    [Fact]
    public async Task ALinkForAnEmailThatCantBeTurnedOff_DoesntWork()
    {
        (_, string userId) = await NewPersonAsync("Sotiris");
        string token = Token(userId, NotificationKind.PaymentReminder);

        Assert.Contains("This link doesn't work", WebUtility.HtmlDecode(await factory.CreateBrowser().GetStringAsync(TurnOffPage(token))));
        Assert.Equal(HttpStatusCode.BadRequest, (await factory.CreateClient().PostAsync(OneClick(token), OneClickBody())).StatusCode);
        Assert.Empty(TurnedOff(userId));
    }

    // ---- One click (RFC 8058) ----

    [Fact]
    public async Task OneClick_WorksWithoutACookieOrAntiforgeryToken_AndTurnsOffOnlyThatKind()
    {
        (_, string userId) = await NewPersonAsync("Theano");
        // A bare client: no cookies, no page loaded first, as a mail provider's server posts.
        HttpClient mailProvider = factory.CreateClient(new() { HandleCookies = false, AllowAutoRedirect = false });

        HttpResponseMessage posted = await mailProvider.PostAsync(OneClick(Token(userId, NotificationKind.CheckInCancelled)), OneClickBody());

        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        Assert.Equal([NotificationKind.CheckInCancelled], TurnedOff(userId));
        // Again (providers retry): still fine.
        Assert.Equal(HttpStatusCode.OK, (await mailProvider.PostAsync(OneClick(Token(userId, NotificationKind.CheckInCancelled)), OneClickBody())).StatusCode);
        Assert.Equal([NotificationKind.CheckInCancelled], TurnedOff(userId));
    }

    [Fact]
    public async Task OneClick_IgnoresWhoIsSignedIn()
    {
        (_, string hers) = await NewPersonAsync("Ifigeneia");
        (HttpClient signedIn, string his) = await NewPersonAsync("Lambros");

        // His cookie goes with the post; only the token counts.
        Assert.Equal(HttpStatusCode.OK, (await signedIn.PostAsync(OneClick(Token(hers, NotificationKind.ClassChanged)), OneClickBody())).StatusCode);

        Assert.Equal([NotificationKind.ClassChanged], TurnedOff(hers));
        Assert.Empty(TurnedOff(his));
    }

    [Fact]
    public async Task OneClick_WithAChangedToken_IsRefused()
    {
        (_, string userId) = await NewPersonAsync("Kleio");
        string token = Token(userId, NotificationKind.ClassChanged);
        HttpClient mailProvider = factory.CreateClient(new() { HandleCookies = false });

        Assert.Equal(HttpStatusCode.BadRequest, (await mailProvider.PostAsync(OneClick(token[..^2]), OneClickBody())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await mailProvider.PostAsync("/emails/turn-off/one-click", OneClickBody())).StatusCode);
        Assert.Empty(TurnedOff(userId));
    }

    [Fact]
    public async Task OpeningTheOneClickAddress_LeadsToThePage_AndChangesNothing()
    {
        (_, string userId) = await NewPersonAsync("Myrto");
        string token = Token(userId, NotificationKind.ClassChanged);
        HttpClient visitor = factory.CreateBrowser(followRedirects: false);

        HttpResponseMessage opened = await visitor.GetAsync(OneClick(token));

        Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
        Assert.Equal(TurnOffPage(token), opened.Headers.Location!.OriginalString);
        Assert.Empty(TurnedOff(userId));
    }
}
