using System.Net;
using SecretariArt.Models;

namespace SecretariArt.Tests.Integration;

// The app with one tiny limit at a time, to see each limit stop a script: sign-in, registration and invite codes.
// Each has its own app and database (limits count per address, and every test client shares one), so neither the
// shared app (limits out of the way) nor the other limits' tests are affected.
public class TinyLimitFactory(string limit, int permits) : SecretariArtFactory
{
    protected override IEnumerable<(string Limit, int Permits)> Limits =>
        base.Limits.Select(l => l.Limit == limit ? (l.Limit, permits) : l);
}

public class SignInLimitFactory() : TinyLimitFactory("SignIn", 3);
public class RegisterLimitFactory() : TinyLimitFactory("Register", 2);
public class InviteCodeLimitFactory() : TinyLimitFactory("InviteCodes", 2);
// 4: one for signing in once the new account is confirmed (step 9: registering no longer signs in), then three guesses.
public class MyAccountLimitFactory() : TinyLimitFactory("SignIn", 4);

public class SignInLimitTests(SignInLimitFactory factory) : IClassFixture<SignInLimitFactory>
{
    [Fact]
    public async Task GuessingPasswords_IsStopped_WithAPageThatSaysHowLongToWait()
    {
        HttpClient browser = factory.CreateBrowser();
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.SignInAsync("nobody@test.example", "Wrong!2026")).StatusCode);
        }

        HttpResponseMessage stopped = await browser.SignInAsync("nobody@test.example", "Wrong!2026");

        Assert.Equal(HttpStatusCode.TooManyRequests, stopped.StatusCode);
        Assert.True(stopped.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        string page = WebUtility.HtmlDecode(await stopped.Content.ReadAsStringAsync());
        Assert.Contains("Too many attempts", page);
        Assert.Contains("Please wait a minute and try again.", page);

        // A script posting without the form's token gets the same answer, not a 400 from the error page itself.
        HttpResponseMessage scripted = await browser.PostAsync("/account/login",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["Email"] = "x", ["Password"] = "x" }));
        Assert.Equal(HttpStatusCode.TooManyRequests, scripted.StatusCode);
        Assert.Contains("Too many attempts", await scripted.Content.ReadAsStringAsync());
    }
}

public class RegisterLimitTests(RegisterLimitFactory factory) : IClassFixture<RegisterLimitFactory>
{
    [Fact]
    public async Task RegisteringManyAccountsFromOneAddress_IsStopped()
    {
        HttpClient browser = factory.CreateBrowser();
        var empty = new Dictionary<string, string> { ["Input.FirstName"] = "", ["Input.Email"] = "" };

        Assert.Equal(HttpStatusCode.OK, (await browser.SubmitFormAsync("/account/register", "/account/register", empty)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SubmitFormAsync("/account/register", "/account/register", empty)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.SubmitFormAsync("/account/register", "/account/register", empty)).StatusCode);
    }
}

public class InviteCodeLimitTests(InviteCodeLimitFactory factory) : IClassFixture<InviteCodeLimitFactory>
{
    [Fact]
    public async Task GuessingInviteCodes_IsStoppedPerPerson()
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.RegisterNewUserAsync("Guesser");

        // Opening the empty Join page looks nothing up, so it isn't counted (it is the same Blazor page as the post).
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/join")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/join/AAAA2222")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/join/BBBB3333")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.GetAsync("/join/CCCC4444")).StatusCode);

        // Someone else is counted on their own, even from the same address.
        HttpClient other = factory.CreateBrowser();
        await other.RegisterNewUserAsync("Honest");
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/join/ATHENS26")).StatusCode);
    }
}

public class RecoveryLimitFactory() : TinyLimitFactory("AccountRecovery", 2);

// "Forgot your password?" is a Blazor page: the limit is on the page, but only posting the form counts.
public class RecoveryLimitTests(RecoveryLimitFactory factory) : IClassFixture<RecoveryLimitFactory>
{
    [Fact]
    public async Task AskingForResetLinks_IsStopped_ButOpeningThePageIsNot()
    {
        HttpClient browser = factory.CreateBrowser();
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/account/forgot-password")).StatusCode);
        }

        var form = new Dictionary<string, string> { ["Input.Email"] = "nobody@test.example" };
        Assert.Equal(HttpStatusCode.OK, (await browser.SubmitFormAsync("/account/forgot-password", "/account/forgot-password", form)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SubmitFormAsync("/account/forgot-password", "/account/forgot-password", form)).StatusCode);

        HttpResponseMessage stopped = await browser.SubmitFormAsync("/account/forgot-password", "/account/forgot-password", form);
        Assert.Equal(HttpStatusCode.TooManyRequests, stopped.StatusCode);
        Assert.Contains("Too many attempts", await stopped.Content.ReadAsStringAsync());
    }
}

public class GenerationLimitFactory() : TinyLimitFactory("Generation", 2);

// Generating a timetable costs seconds of CPU. The limit is on the Blazor page; opening it doesn't count, posting does.
public class GenerationLimitTests(GenerationLimitFactory factory) : IClassFixture<GenerationLimitFactory>
{
    [Fact]
    public async Task GeneratingOverAndOver_IsStopped_ButOpeningThePageIsNot()
    {
        HttpClient admin = factory.CreateBrowser();
        await admin.SignInAsync("eleni@demo.secretariart.app");
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        string page = $"/admin/{athens}/schedule/generate";

        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(page)).StatusCode);
        }
        // "Fill the gaps" with nothing to fill: quick, and still a post that counts.
        Dictionary<string, string> fillGaps = new() { ["_handler"] = "generate", ["Mode"] = "FillGaps" };
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.SubmitFormAsync(page, page, fillGaps)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await admin.SubmitFormAsync(page, page, fillGaps)).StatusCode);
    }
}

// Guessing the current password on My account counts against sign-in's limit (the owner's decision, milestone 8).
public class MyAccountLimitTests(MyAccountLimitFactory factory) : IClassFixture<MyAccountLimitFactory>
{
    [Fact]
    public async Task GuessingTheCurrentPassword_IsStopped()
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.RegisterNewUserAsync("Guesspass");
        var guess = new Dictionary<string, string>
        {
            ["_handler"] = "password", ["Password.CurrentPassword"] = "Wrong!2026",
            ["Password.NewPassword"] = "Brand!New2026", ["Password.ConfirmPassword"] = "Brand!New2026",
        };

        for (int i = 0; i < 3; i++)
        {
            HttpResponseMessage refused = await browser.SubmitFormAsync("/account/profile", "/account/profile", guess);
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            Assert.Contains("That isn&#x27;t your current password.", await refused.Content.ReadAsStringAsync());
        }

        HttpResponseMessage stopped = await browser.SubmitFormAsync("/account/profile", "/account/profile", guess);
        Assert.Equal(HttpStatusCode.TooManyRequests, stopped.StatusCode);
        // Opening the page isn't an attempt.
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/account/profile")).StatusCode);
    }
}

public class MemberChangesLimitFactory() : TinyLimitFactory("MemberChanges", 2);

// Removing people (B6): opening the remove page doesn't count, posting it does. The posts here tick nothing, so they
// are refused and nobody is removed.
public class MemberChangesLimitTests(MemberChangesLimitFactory factory) : IClassFixture<MemberChangesLimitFactory>
{
    [Fact]
    public async Task RemovingOverAndOver_IsStopped_ButOpeningThePageIsNot()
    {
        HttpClient admin = factory.CreateBrowser();
        await admin.SignInAsync("eleni@demo.secretariart.app");
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        string giorgos = factory.Query(db => db.Users.Single(u => u.Email == "giorgos@demo.secretariart.app").Id);
        string page = $"/admin/{athens}/members/{giorgos}/remove";

        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(page)).StatusCode);
        }
        Dictionary<string, string> nothingTicked = new() { ["_handler"] = "remove-member" };
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.SubmitFormAsync(page, page, nothingTicked)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await admin.SubmitFormAsync(page, page, nothingTicked)).StatusCode);
    }
}

// Email notifications step 7 (security review): deciding a request emails the person, so turning down (the
// admin's own words) and approving count with the other member changes, per person. The posts here are refused by
// validation or find nothing, so nobody is told anything.
public class DecisionLimitTests(MemberChangesLimitFactory factory) : IClassFixture<MemberChangesLimitFactory>
{
    [Fact]
    public async Task DecidingRequestsOverAndOver_IsStopped_ForSchoolAdminsAndThePlatformAdmin()
    {
        HttpClient admin = factory.CreateBrowser();
        await admin.SignInAsync("eleni@demo.secretariart.app");
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        // Katerina's request, waiting.
        int request = factory.Query(db => db.Memberships.Single(m => m.OrganizationId == athens && m.Status == MembershipStatus.Pending).Id);
        string reject = $"/admin/{athens}/members/{request}/reject";
        Dictionary<string, string> noReason = new() { ["Input.Reason"] = " " };

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(reject)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.SubmitFormAsync(reject, reject, noReason)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.SubmitFormAsync($"/admin/{athens}/members", $"/admin/{athens}/members/999999/approve", [])).StatusCode);
        // The third post, on either: refused. Opening the page still works.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await admin.SubmitFormAsync(reject, reject, noReason)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await admin.SubmitFormAsync($"/admin/{athens}/members", $"/admin/{athens}/members/999999/approve", [])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(reject)).StatusCode);

        // The platform admin's own count: rejecting without a reason twice, then refused; approving too.
        HttpClient platform = factory.CreateBrowser();
        await platform.SignInAsync("platform@demo.secretariart.app");
        int sofias = factory.Query(db => db.Organizations.Single(o => o.Status == OrganizationStatus.Pending).Id);
        string platformReject = $"/platform/organizations/{sofias}/reject";
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await platform.SubmitFormAsync(platformReject, platformReject, noReason)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await platform.SubmitFormAsync(platformReject, platformReject, noReason)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await platform.PostAsync("/platform/organizations",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["_handler"] = "approve", ["ApproveId"] = "999999" }))).StatusCode);
        Assert.Equal(OrganizationStatus.Pending, factory.Query(db => db.Organizations.Single(o => o.Id == sofias).Status));
    }
}

public class NotifyingChangesLimitFactory() : TinyLimitFactory("NotifyingChanges", 2);

// Changes that notify and email people (email notifications step 4): one limit per person across the pages and
// endpoints that make them. Opening the pages doesn't count; posting does. The posts here are refused by validation
// (no day, no time), so nothing changes and nobody is told.
public class NotifyingChangesLimitTests(NotifyingChangesLimitFactory factory) : IClassFixture<NotifyingChangesLimitFactory>
{
    [Fact]
    public async Task ChangingOverAndOver_IsStopped_AcrossPagesAndEndpoints_ButOpeningPagesIsNot()
    {
        HttpClient admin = factory.CreateBrowser();
        await admin.SignInAsync("eleni@demo.secretariart.app");
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        int session = factory.Query(db => db.ClassSessions.Where(s => s.OrganizationId == athens).OrderBy(s => s.Id).First().Id);
        int charge = factory.Query(db => db.Charges.Where(c => c.OrganizationId == athens).OrderBy(c => c.Id).First().Id);
        string page = $"/admin/{athens}/schedule/{session}/edit";

        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(page)).StatusCode);
        }
        Dictionary<string, string> nothingChosen = new() { ["_handler"] = "move", ["Input.Day"] = "", ["Input.Starts"] = "" };
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.SubmitFormAsync(page, page, nothingChosen)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await admin.SubmitFormAsync(page, page, nothingChosen)).StatusCode);

        // The same count covers the payment endpoints: recording a payment is refused too, before anything is read.
        HttpResponseMessage payment = await admin.PostAsync($"/admin/{athens}/payments/charges/{charge}/payments",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["Amount"] = "1" }));
        Assert.Equal(HttpStatusCode.TooManyRequests, payment.StatusCode);
        // And the organisation's Settings (email notifications step 8: the office email goes into every email it sends).
        HttpResponseMessage settings = await admin.PostAsync($"/admin/{athens}/settings",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["_handler"] = "organization-settings", ["Input.OfficeEmail"] = "x@example.com" }));
        Assert.Equal(HttpStatusCode.TooManyRequests, settings.StatusCode);
        Assert.Null(factory.Query(db => db.Organizations.Single(o => o.Id == athens).OfficeEmail));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/admin/{athens}/payments/students/{factory.Query(db => db.Charges.Single(c => c.Id == charge).StudentId)}")).StatusCode);
    }
}

public class TurnOffEmailsLimitFactory() : TinyLimitFactory("TurnOffEmails", 2);

// Email notifications step 5: the turn-off links work signed out, so they're counted per address. A token can't be
// guessed (it's signed); the limit only stops a script keeping the database busy. Opening the page isn't counted.
public class TurnOffEmailsLimitTests(TurnOffEmailsLimitFactory factory) : IClassFixture<TurnOffEmailsLimitFactory>
{
    [Fact]
    public async Task PostingTurnOffLinksOverAndOver_IsStopped_ButOpeningThePageIsNot()
    {
        HttpClient visitor = factory.CreateBrowser();
        var oneClick = new FormUrlEncodedContent(new Dictionary<string, string> { ["List-Unsubscribe"] = "One-Click" });

        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsync("/emails/turn-off/one-click?token=forged", oneClick)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsync("/emails/turn-off/one-click?token=forged", oneClick)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await visitor.PostAsync("/emails/turn-off/one-click?token=forged", oneClick)).StatusCode);
        // The page's own button shares the limit.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await visitor.PostAsync("/emails/turn-off",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["_handler"] = "turn-off-emails", ["Input.Token"] = "forged" }))).StatusCode);

        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/emails/turn-off?token=forged")).StatusCode);
        }
    }
}
