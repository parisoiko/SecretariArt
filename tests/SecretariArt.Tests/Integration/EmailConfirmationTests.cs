using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SecretariArt.Data;
using SecretariArt.Data.Migrations;
using SecretariArt.Models;
using SecretariArt.Services;
using static SecretariArt.Tests.Integration.FieldErrorAssertions;

namespace SecretariArt.Tests.Integration;

// Email notifications step 9 (owner, Q5 A): an address is confirmed before its account can sign in; Register answers
// the same whether or not the address has an account; account emails leave after the page has answered.
[Collection(IntegrationTests.Name)]
public class EmailConfirmationTests(SecretariArtFactory factory)
{
    private const string Confirm = "Confirm your email address for SecretariArt";
    private const string Already = "You already have a SecretariArt account";

    // ---- Register ----

    [Fact]
    public async Task Register_ANewAndATakenAddress_AnswerTheSame_AndEachGetsItsOwnEmail()
    {
        // Both addresses "same.<32 hex>@test.example", so the pages can be compared once the hex is masked.
        string taken = await factory.CreateBrowser().RegisterNewUserAsync("Same");
        string fresh = $"same.{Guid.NewGuid():N}@test.example";

        HttpResponseMessage forTaken = await RegisterAsync(factory.CreateBrowser(), taken, "Someone");
        HttpResponseMessage forFresh = await RegisterAsync(factory.CreateBrowser(), fresh, "Someone");

        Assert.Equal(forFresh.StatusCode, forTaken.StatusCode);
        Assert.Equal(Normalise(await forFresh.Content.ReadAsStringAsync()), Normalise(await forTaken.Content.ReadAsStringAsync()));
        string page = WebUtility.HtmlDecode(await forTaken.Content.ReadAsStringAsync());
        Assert.Contains("Check your email", page);
        Assert.Contains("We've sent a link to", page);
        Assert.DoesNotContain("already", page);

        await factory.AccountEmailsSentAsync();
        // The new address: its confirmation link; the taken one: "you already have an account", with a way to sign in
        // and a link to choose a new password, and nothing changed (still the first name it had, one account).
        Assert.Equal(Confirm, Assert.Single(factory.Emails.To(fresh)).Subject);
        EmailMessage already = Assert.Single(factory.Emails.To(taken));
        Assert.Equal(Already, already.Subject);
        Assert.Contains("Hello Same,", already.Body);
        Assert.Contains($"/account/login?email={Uri.EscapeDataString(taken)}", already.Body);
        Assert.Matches(@"/account/reset-password\?email=\S+&code=\S+", already.Body);
        Assert.DoesNotContain("confirm-email", already.Body);
        Assert.Equal(1, factory.Query(db => db.Users.Count(u => u.Email == taken)));
        Assert.Equal("Same", factory.Query(db => db.Users.Single(u => u.Email == taken).FirstName));

        // The reset link in it works.
        string reset = new Uri(Regex.Match(already.Body, @"http\S+/account/reset-password\S+").Value).PathAndQuery;
        HttpResponseMessage changed = await factory.CreateBrowser().SubmitFormAsync(reset, "/account/reset-password", ResetFields(reset, "Brand!New2026"));
        Assert.Contains("Your password has been changed", await changed.Content.ReadAsStringAsync());
    }

    // Someone started an account with this address and never confirmed it (perhaps not its owner): registering again
    // gets a link to choose a password, not a confirmation of the old account (whose password someone else may know),
    // and every confirmation link sent before stops working. Choosing the password confirms the address, signs in and
    // asks the person to check the name and phone number someone else may have typed (owner's default).
    [Fact]
    public async Task Register_AnAddressNeverConfirmed_GetsAChoosePasswordLink_ThatAlsoConfirms()
    {
        string email = $"started.{Guid.NewGuid():N}@test.example";
        await RegisterAsync(factory.CreateBrowser(), email, "Stranger");
        await factory.AccountEmailsSentAsync();
        string strangersLink = BrowserExtensions.ConfirmationLink(Assert.Single(factory.Emails.To(email)));
        factory.Emails.Clear();

        await RegisterAsync(factory.CreateBrowser(), email, "Owner");
        await factory.AccountEmailsSentAsync();

        EmailMessage message = Assert.Single(factory.Emails.To(email));
        Assert.Equal(Already, message.Subject);
        // No name: it's only what someone typed, unconfirmed.
        Assert.Contains("Hello,\n", message.Body);
        Assert.DoesNotContain("Stranger", message.Body + message.HtmlBody);
        Assert.DoesNotContain("confirm-email", message.Body);
        // The link sent to the first registration no longer works, even with its password.
        Assert.Contains("This link doesn't work", WebUtility.HtmlDecode(await factory.CreateBrowser().GetStringAsync(strangersLink)));
        Assert.Contains("This link doesn't work", WebUtility.HtmlDecode(await (await factory.CreateBrowser().ConfirmAsync(strangersLink, OtherForm)).Content.ReadAsStringAsync()));

        string reset = new Uri(Regex.Match(message.Body, @"http\S+/account/reset-password\S+").Value).PathAndQuery;
        HttpClient owner = factory.CreateBrowser();
        HttpResponseMessage done = await owner.SubmitFormAsync(reset, "/account/reset-password", ResetFields(reset, "Owners!Own2026"));

        Assert.True(factory.Query(db => db.Users.Single(u => u.Email == email).EmailConfirmed));
        Assert.Equal("/account/profile", done.RequestMessage!.RequestUri!.AbsolutePath);
        string profile = WebUtility.HtmlDecode(await done.Content.ReadAsStringAsync());
        Assert.Contains("Check your name and phone number: they were typed when this account was started.", profile);
        // Nothing cleared: the name is there to check.
        Assert.Contains("value=\"Stranger\"", profile);
        // The first password no longer works; the new one does.
        Assert.Contains("Wrong email or password", await (await factory.CreateBrowser().SignInAsync(email)).Content.ReadAsStringAsync());
        Assert.Contains("Welcome, Stranger", await (await factory.CreateBrowser().SignInAsync(email, "Owners!Own2026")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Register_DoesNotSignIn_AndTheEmailHasTheConfirmLink()
    {
        HttpClient browser = factory.CreateBrowser();
        string email = $"newcomer.{Guid.NewGuid():N}@test.example";

        await RegisterAsync(browser, email, "Nea");

        // Not signed in: Home sends the browser to sign in.
        HttpResponseMessage home = await browser.GetAsync("/");
        Assert.Equal("/account/login", home.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.False(factory.Query(db => db.Users.Single(u => u.Email == email).EmailConfirmed));
        await factory.AccountEmailsSentAsync();
        EmailMessage message = Assert.Single(factory.Emails.To(email));
        Assert.Equal(Confirm, message.Subject);
        Assert.Equal("SecretariArt", message.FromName ?? "SecretariArt");
        Assert.Null(message.ReplyTo);
        Assert.Contains("Hello,\n", message.Body);
        Assert.Contains("within 24 hours", message.Body);
        string link = BrowserExtensions.ConfirmationLink(message);
        Assert.StartsWith("/account/confirm-email?userId=", link);
        Assert.Contains($"href=\"http://localhost{WebUtility.HtmlEncode(link)}\"", message.HtmlBody);
    }

    // ---- Signing in before confirming ----

    [Fact]
    public async Task SignIn_BeforeConfirming_SaysSoAndOffersTheLink_ButOnlyWithTheRightPassword()
    {
        string email = $"early.{Guid.NewGuid():N}@test.example";
        await RegisterAsync(factory.CreateBrowser(), email, "Early");

        string right = await (await factory.CreateBrowser().SignInAsync(email)).Content.ReadAsStringAsync();
        string wrong = await (await factory.CreateBrowser().SignInAsync(email, "Wrong!2026")).Content.ReadAsStringAsync();

        AssertFormAlert(right, "Confirm your email address first: open the link we sent you when you created your account.");
        Assert.Contains($"account/resend-confirmation?email={Uri.EscapeDataString(email)}", WebUtility.HtmlDecode(right));
        // Without the password, it reads as any wrong password: nothing says the address has an account.
        AssertFormAlert(wrong, "Wrong email or password.");
        Assert.DoesNotContain("resend-confirmation", wrong);
        Assert.DoesNotContain("Confirm your email", wrong);
        // Not signed in either way.
        Assert.Contains("Welcome back", right);
    }

    [Fact]
    public async Task SignIn_BeforeConfirming_WrongPasswordsStillLockTheAccount()
    {
        string email = $"guessed.{Guid.NewGuid():N}@test.example";
        await RegisterAsync(factory.CreateBrowser(), email, "Guessed");

        for (int i = 0; i < 5; i++)
        {
            await factory.CreateBrowser().SignInAsync(email, "Wrong!2026");
        }

        AssertFormAlert(await (await factory.CreateBrowser().SignInAsync(email)).Content.ReadAsStringAsync(), "Too many failed attempts. Try again in a few minutes.");
    }

    // ---- The confirm page ----

    [Fact]
    public async Task ConfirmLink_OpeningChangesNothing_TheButtonConfirms_AndThenSignInWorks()
    {
        string email = $"confirm.{Guid.NewGuid():N}@test.example";
        await RegisterAsync(factory.CreateBrowser(), email, "Klio");
        await factory.AccountEmailsSentAsync();
        string link = BrowserExtensions.ConfirmationLink(Assert.Single(factory.Emails.To(email)));

        // Opening it (a mail scanner, a link preview) confirms nothing.
        string opened = await factory.CreateBrowser().GetStringAsync(link);
        Assert.Contains("Confirm my email address", opened);
        Assert.DoesNotContain(email, opened);
        Assert.False(factory.Query(db => db.Users.Single(u => u.Email == email).EmailConfirmed));

        HttpClient browser = factory.CreateBrowser();
        string confirmed = await (await browser.ConfirmAsync(link)).Content.ReadAsStringAsync();
        Assert.Contains("Your email address is confirmed. Sign in to start.", confirmed);
        Assert.Contains("Welcome back", confirmed);
        Assert.True(factory.Query(db => db.Users.Single(u => u.Email == email).EmailConfirmed));
        Assert.Contains("Welcome, Klio", await (await browser.SignInAsync(email)).Content.ReadAsStringAsync());

        // The link again: done already, not an error.
        Assert.Contains("Your email address is confirmed", await factory.CreateBrowser().GetStringAsync(link));
        Assert.Contains("Your email address is confirmed", await (await factory.CreateBrowser().ConfirmAsync(link, OtherForm)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ConfirmLink_ChangedOrForAnotherAccount_ConfirmsNothing()
    {
        string first = $"first.{Guid.NewGuid():N}@test.example";
        string second = $"second.{Guid.NewGuid():N}@test.example";
        await RegisterAsync(factory.CreateBrowser(), first, "First");
        await RegisterAsync(factory.CreateBrowser(), second, "Second");
        await factory.AccountEmailsSentAsync();
        string link = BrowserExtensions.ConfirmationLink(Assert.Single(factory.Emails.To(first)));
        string secondId = factory.Query(db => db.Users.Single(u => u.Email == second).Id);
        string firstId = factory.Query(db => db.Users.Single(u => u.Email == first).Id);

        string otherAccount = link.Replace(Uri.EscapeDataString(firstId), Uri.EscapeDataString(secondId));
        string code = Regex.Match(link, "code=([^&]+)").Groups[1].Value;
        string tampered = link.Replace(code, code[..^4] + (code.EndsWith("AAAA") ? "BBBB" : "AAAA"));
        string missing = link[..link.IndexOf("&code=", StringComparison.Ordinal)];

        foreach (string bad in new[] { otherAccount, tampered, missing })
        {
            Assert.Contains("This link doesn't work", WebUtility.HtmlDecode(await factory.CreateBrowser().GetStringAsync(bad)));
            // A post with the bad link's fields (as a crafted form would send) changes nothing either.
            HttpResponseMessage posted = await factory.CreateBrowser().ConfirmAsync(bad, OtherForm);
            Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
            Assert.Contains("This link doesn't work", WebUtility.HtmlDecode(await posted.Content.ReadAsStringAsync()));
        }
        // A post to the good page carrying another account's id: refused too.
        HttpResponseMessage crafted = await factory.CreateBrowser().SubmitFormAsync(link, link, new()
        {
            ["_handler"] = "confirm-email", ["Input.UserId"] = secondId, ["Input.Code"] = code, ["Input.Password"] = DbInitializer.DemoPassword,
        });
        Assert.Contains("This link doesn't work", WebUtility.HtmlDecode(await crafted.Content.ReadAsStringAsync()));

        Assert.False(factory.Query(db => db.Users.Single(u => u.Email == first).EmailConfirmed));
        Assert.False(factory.Query(db => db.Users.Single(u => u.Email == second).EmailConfirmed));
    }

    // Review, step 9 (pre-hijacking): someone signs up with another person's address. The address's owner gets the
    // confirmation email; pressing its button without that stranger's password confirms nothing. Wrong passwords count
    // towards the lockout. The page offers the owner the way in: choosing a new password.
    [Fact]
    public async Task ConfirmLink_NeedsTheAccountsPassword()
    {
        string email = $"hijack.{Guid.NewGuid():N}@test.example";
        await RegisterAsync(factory.CreateBrowser(), email, "Stranger");
        await factory.AccountEmailsSentAsync();
        EmailMessage message = Assert.Single(factory.Emails.To(email));
        Assert.Contains($"/account/forgot-password?email={Uri.EscapeDataString(email)}", message.Body);
        string link = BrowserExtensions.ConfirmationLink(message);

        string opened = await factory.CreateBrowser().GetStringAsync(link);
        Assert.Contains("Didn't create this account, or don't know the password?", WebUtility.HtmlDecode(opened));
        Assert.Contains("href=\"account/forgot-password\"", opened);

        string empty = await (await factory.CreateBrowser().ConfirmAsync(link, password: "")).Content.ReadAsStringAsync();
        AssertErrorsLinked(empty, new Dictionary<string, string> { ["password"] = "Enter the password you chose for this account." });
        string wrong = await (await factory.CreateBrowser().ConfirmAsync(link, password: "Owners!Guess2026")).Content.ReadAsStringAsync();
        AssertErrorsLinked(wrong, new Dictionary<string, string> { ["password"] = "That isn't the password of this account." });
        Assert.DoesNotContain("Owners!Guess2026", wrong);
        Assert.False(factory.Query(db => db.Users.Single(u => u.Email == email).EmailConfirmed));

        // Five wrong in all: locked, even with the right one now.
        for (int i = 0; i < 4; i++)
        {
            await factory.CreateBrowser().ConfirmAsync(link, password: "Owners!Guess2026");
        }
        string locked = await (await factory.CreateBrowser().ConfirmAsync(link)).Content.ReadAsStringAsync();
        AssertFormAlert(locked, "Too many failed attempts. Try again in a few minutes.");
        Assert.False(factory.Query(db => db.Users.Single(u => u.Email == email).EmailConfirmed));
    }

    // The /join/{code} link someone started from survives the confirmation: after signing in they're back on it.
    [Fact]
    public async Task ConfirmLink_KeepsWhereThePersonWasGoing()
    {
        string email = $"joiner.{Guid.NewGuid():N}@test.example";
        HttpClient browser = factory.CreateBrowser();
        await RegisterAsync(browser, email, "Joiner", "/account/register?returnUrl=%2Fjoin%2FPATRAS26");
        await factory.AccountEmailsSentAsync();
        string link = BrowserExtensions.ConfirmationLink(Assert.Single(factory.Emails.To(email)));
        Assert.Contains("returnUrl=%2Fjoin%2FPATRAS26", link);

        HttpResponseMessage confirmed = await browser.ConfirmAsync(link);
        Assert.Equal("/account/login?returnUrl=%2Fjoin%2FPATRAS26", confirmed.RequestMessage!.RequestUri!.PathAndQuery);
        HttpResponseMessage signedIn = await browser.SubmitFormAsync("/account/login?returnUrl=%2Fjoin%2FPATRAS26", "/account/login?returnUrl=%2Fjoin%2FPATRAS26", new()
        {
            ["Input.Email"] = email, ["Input.Password"] = DbInitializer.DemoPassword,
        });
        Assert.Contains("Join Patras Dance Studio", await signedIn.Content.ReadAsStringAsync());
    }

    // ---- Send the link again ----

    [Fact]
    public async Task SendTheLinkAgain_RefusesAnInvalidEmail_UnderItsField()
    {
        HttpResponseMessage refused = await factory.CreateBrowser()
            .SubmitFormAsync("/account/resend-confirmation", "/account/resend-confirmation", new() { ["Input.Email"] = "not-an-email" });

        AssertErrorsLinked(await refused.Content.ReadAsStringAsync(), new Dictionary<string, string> { ["email"] = "Enter a valid email address, e.g. name@example.com." });
    }

    // ---- Helpers ----

    // A page with a form, for a post to a confirm page that shows no button (a crafted post).
    internal const string OtherForm = "/account/resend-confirmation";

    internal static Task<HttpResponseMessage> RegisterAsync(HttpClient browser, string email, string firstName, string page = "/account/register") =>
        browser.SubmitFormAsync(page, page, new()
        {
            ["Input.FirstName"] = firstName, ["Input.LastName"] = "Tester", ["Input.Email"] = email,
            ["Input.PhoneNumber"] = "+30 690 000 0000", ["Input.Password"] = DbInitializer.DemoPassword, ["Input.ConfirmPassword"] = DbInitializer.DemoPassword,
        });

    private static Dictionary<string, string> ResetFields(string link, string password)
    {
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri("http://localhost" + link).Query);
        return new()
        {
            ["Input.Email"] = query["email"].ToString(), ["Input.Code"] = query["code"].ToString(),
            ["Input.Password"] = password, ["Input.ConfirmPassword"] = password,
        };
    }

    // Addresses differ only in their 32 hex characters; anti-forgery tokens differ per request.
    internal static string Normalise(string html) =>
        Regex.Replace(Regex.Replace(html, "[0-9a-f]{32}", "X"), "[A-Za-z0-9+/_-]{40,}=*", "T");
}

// A link's 24 hours, with the app's clock moved on.
public sealed class EmailConfirmationExpiryTests : IDisposable
{
    private readonly ClockFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task ConfirmLink_After24Hours_HasExpired_AndANewOneWorks()
    {
        string email = $"late.{Guid.NewGuid():N}@test.example";
        await EmailConfirmationTests.RegisterAsync(_factory.CreateBrowser(), email, "Late");
        await _factory.AccountEmailsSentAsync();
        string link = BrowserExtensions.ConfirmationLink(Assert.Single(_factory.Emails.To(email)));

        _factory.Clock.Advance(TimeSpan.FromHours(23));
        Assert.Contains("Confirm my email address", await _factory.CreateBrowser().GetStringAsync(link));
        _factory.Clock.Advance(TimeSpan.FromHours(2));

        string page = await _factory.CreateBrowser().GetStringAsync(link);
        Assert.Contains("This link has expired", page);
        Assert.Contains("account/resend-confirmation", page);
        Assert.Contains("This link has expired", await (await _factory.CreateBrowser().ConfirmAsync(link, EmailConfirmationTests.OtherForm)).Content.ReadAsStringAsync());
        Assert.False(_factory.Query(db => db.Users.Single(u => u.Email == email).EmailConfirmed));

        await _factory.CreateBrowser().SubmitFormAsync("/account/resend-confirmation", "/account/resend-confirmation", new() { ["Input.Email"] = email });
        await _factory.AccountEmailsSentAsync();
        string fresh = BrowserExtensions.ConfirmationLink(_factory.Emails.To(email).Last());
        await _factory.CreateBrowser().ConfirmAsync(fresh);
        Assert.True(_factory.Query(db => db.Users.Single(u => u.Email == email).EmailConfirmed));
    }

    // Identity's own codes and ours each stay in their lane: a password reset code isn't a confirmation code, and a
    // reset (which changes the security stamp) ends older confirmation links.
    [Fact]
    public async Task AConfirmationCode_IsOnlyForConfirming_AndAResetEndsIt()
    {
        string email = $"lanes.{Guid.NewGuid():N}@test.example";
        await EmailConfirmationTests.RegisterAsync(_factory.CreateBrowser(), email, "Lanes");
        await _factory.AccountEmailsSentAsync();
        string link = BrowserExtensions.ConfirmationLink(Assert.Single(_factory.Emails.To(email)));

        using IServiceScope scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        ApplicationUser user = (await users.FindByEmailAsync(email))!;
        string resetToken = await users.GeneratePasswordResetTokenAsync(user);
        string resetAsConfirm = $"/account/confirm-email?userId={Uri.EscapeDataString(user.Id)}&code={PasswordResetService.EncodeCode(resetToken)}";
        Assert.Contains("This link doesn't work", WebUtility.HtmlDecode(await _factory.CreateBrowser().GetStringAsync(resetAsConfirm)));

        string confirmToken = PasswordResetService.DecodeCode(Regex.Match(link, "code=([^&]+)").Groups[1].Value);
        Assert.False((await users.ResetPasswordAsync(user, confirmToken, "Other!Pass2026")).Succeeded);

        Assert.True((await users.ResetPasswordAsync(user, resetToken, "Other!Pass2026")).Succeeded);
        Assert.Contains("This link doesn't work", WebUtility.HtmlDecode(await _factory.CreateBrowser().GetStringAsync(link)));
    }

    [Fact]
    public async Task SendTheLinkAgain_AnswersTheSame_ForUnknownConfirmedAndWaiting_AndOnlyTheWaitingOneGetsALink()
    {
        string waiting = $"again.{Guid.NewGuid():N}@test.example";
        await EmailConfirmationTests.RegisterAsync(_factory.CreateBrowser(), waiting, "Waiting");
        string confirmed = await _factory.CreateBrowser().RegisterNewUserAsync("Again");
        string unknown = $"again.{Guid.NewGuid():N}@test.example";
        await _factory.AccountEmailsSentAsync();
        _factory.Emails.Clear();
        // Past the gap since registering sent the first link.
        _factory.Clock.Advance(TimeSpan.FromMinutes(6));

        var pages = new List<string>();
        foreach (string email in new[] { waiting, confirmed, unknown })
        {
            HttpResponseMessage response = await _factory.CreateBrowser()
                .SubmitFormAsync("/account/resend-confirmation", "/account/resend-confirmation", new() { ["Input.Email"] = email });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            pages.Add(EmailConfirmationTests.Normalise(await response.Content.ReadAsStringAsync()));
        }
        Assert.Single(pages.Distinct());
        Assert.Contains("Check your email", pages[0]);

        await _factory.AccountEmailsSentAsync();
        Assert.Empty(_factory.Emails.To(confirmed));
        Assert.Empty(_factory.Emails.To(unknown));
        string link = BrowserExtensions.ConfirmationLink(Assert.Single(_factory.Emails.To(waiting)));
        await _factory.CreateBrowser().ConfirmAsync(link);
        Assert.True(_factory.Query(db => db.Users.Single(u => u.Email == waiting).EmailConfirmed));
    }

    // At most one account email of each kind to one address every 5 minutes (review, step 9): the page answers the
    // same, the second email isn't sent.
    [Fact]
    public async Task AskingTwiceWithinFiveMinutes_SendsOneEmail()
    {
        string email = await _factory.CreateBrowser().RegisterNewUserAsync("Twice");
        var pages = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            HttpResponseMessage sent = await _factory.CreateBrowser()
                .SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = email });
            pages.Add(EmailConfirmationTests.Normalise(await sent.Content.ReadAsStringAsync()));
        }
        await _factory.AccountEmailsSentAsync();
        Assert.Single(pages.Distinct());
        Assert.Single(_factory.Emails.To(email));

        _factory.Clock.Advance(TimeSpan.FromMinutes(6));
        await _factory.CreateBrowser().SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = email });
        await _factory.AccountEmailsSentAsync();
        Assert.Equal(2, _factory.Emails.To(email).Count);
    }

    // A password reset signs every other browser out within minutes (the cookie is checked against the security stamp
    // every 2 minutes): someone who had an account at another person's address loses it when the owner resets.
    [Fact]
    public async Task AReset_SignsOtherSessionsOut_WithinMinutes()
    {
        HttpClient stranger = _factory.CreateBrowser();
        string email = await stranger.RegisterNewUserAsync("Squatter");
        Assert.Equal("/", (await stranger.GetAsync("/")).RequestMessage!.RequestUri!.AbsolutePath);

        await _factory.CreateBrowser().SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = email });
        await _factory.AccountEmailsSentAsync();
        string reset = new Uri(Regex.Match(_factory.Emails.To(email).Last().Body, @"http\S+/account/reset-password\S+").Value).PathAndQuery;
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri("http://localhost" + reset).Query);
        await _factory.CreateBrowser().SubmitFormAsync(reset, "/account/reset-password", new()
        {
            ["Input.Email"] = query["email"].ToString(), ["Input.Code"] = query["code"].ToString(),
            ["Input.Password"] = "Owners!Own2026", ["Input.ConfirmPassword"] = "Owners!Own2026",
        });

        _factory.Clock.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal("/account/login", (await stranger.GetAsync("/")).RequestMessage!.RequestUri!.AbsolutePath);
    }

    public sealed class ClockFactory : SecretariArtFactory
    {
        public MovingClock Clock { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(Clock);
            });
        }
    }

    // The real time, moved on by what a test adds.
    public sealed class MovingClock : TimeProvider
    {
        private TimeSpan _ahead;

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _ahead;

        public void Advance(TimeSpan by) => _ahead += by;
    }
}

// An unknown address takes as long to refuse as a wrong password (review, step 9): the typed password is checked
// against a hash either way. Structure, not timing: the password hasher runs for an unknown address.
public sealed class UnknownSignInTests : IDisposable
{
    private readonly CountingFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task SigningInWithAnUnknownAddress_ChecksAPasswordHashToo()
    {
        int before = _factory.Hasher.Verified;
        string page = await (await _factory.CreateBrowser().SignInAsync($"nobody.{Guid.NewGuid():N}@test.example", "Wrong!2026")).Content.ReadAsStringAsync();

        AssertFormAlert(page, "Wrong email or password.");
        Assert.Equal(before + 1, _factory.Hasher.Verified);
    }

    private sealed class CountingFactory : SecretariArtFactory
    {
        public CountingHasher Hasher { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IPasswordHasher<ApplicationUser>>();
                services.AddSingleton<IPasswordHasher<ApplicationUser>>(Hasher);
            });
        }
    }

    public sealed class CountingHasher : IPasswordHasher<ApplicationUser>
    {
        private readonly PasswordHasher<ApplicationUser> _real = new();
        private int _verified;

        public int Verified => Volatile.Read(ref _verified);

        public string HashPassword(ApplicationUser user, string password) => _real.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(ApplicationUser user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref _verified);
            return _real.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }
}

// The page answers before the email is sent (security check, step 1): with a sender that doesn't finish until the test
// lets it, Forgot password and Register still answer at once, and the emails go afterwards.
public sealed class AccountEmailQueueTests : IDisposable
{
    private readonly GatedFactory _factory = new();

    public void Dispose()
    {
        _factory.Sender.Open();
        _factory.Dispose();
    }

    [Fact]
    public async Task ThePageAnswers_BeforeASlowSenderRuns_AndTheEmailStillGoes()
    {
        // A known address (its confirmation went through the gate, opened for it).
        _factory.Sender.Open();
        string known = await _factory.CreateBrowser().RegisterNewUserAsync("Slow");
        _factory.Sender.Close();
        int before = _factory.Sender.Sent.Count;

        HttpClient browser = _factory.CreateBrowser();
        // Sending inline would wait for the gate: the page wouldn't answer within 10 seconds (and Dispose opens the gate,
        // so a failing run ends instead of hanging).
        HttpResponseMessage forgot = await Answered(browser.SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = known }));
        HttpResponseMessage register = await Answered(EmailConfirmationTests.RegisterAsync(browser, $"slow.{Guid.NewGuid():N}@test.example", "Slow"));

        Assert.Contains("Check your email", await forgot.Content.ReadAsStringAsync());
        Assert.Contains("Check your email", await register.Content.ReadAsStringAsync());
        Assert.Equal(before, _factory.Sender.Sent.Count);
        Assert.True(_factory.Services.GetRequiredService<AccountEmailQueue>().Pending > 0);

        _factory.Sender.Open();
        await _factory.AccountEmailsSentAsync();

        Assert.Equal(before + 2, _factory.Sender.Sent.Count);
        Assert.Contains(_factory.Sender.Sent, m => m.To == known && m.Subject == "Reset your SecretariArt password");
    }

    private static async Task<HttpResponseMessage> Answered(Task<HttpResponseMessage> request)
    {
        Assert.Same(request, await Task.WhenAny(request, Task.Delay(TimeSpan.FromSeconds(10))));
        return await request;
    }

    // A send that throws is logged and the next one still goes.
    [Fact]
    public async Task AFailedSend_DoesNotStopTheQueue()
    {
        _factory.Sender.Open();
        _factory.Sender.FailNext = true;
        string first = $"fails.{Guid.NewGuid():N}@test.example";
        string second = $"works.{Guid.NewGuid():N}@test.example";

        await EmailConfirmationTests.RegisterAsync(_factory.CreateBrowser(), first, "Fails");
        await EmailConfirmationTests.RegisterAsync(_factory.CreateBrowser(), second, "Works");
        await _factory.AccountEmailsSentAsync();

        Assert.DoesNotContain(_factory.Sender.Sent, m => m.To == first);
        Assert.Contains(_factory.Sender.Sent, m => m.To == second);
    }

    private sealed class GatedFactory : SecretariArtFactory
    {
        public GatedSender Sender { get; } = new();

        protected override bool CaptureEmails => false;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(Sender);
            });
        }
    }

    // Sends only while open; closed, a send waits.
    private sealed class GatedSender : IEmailSender
    {
        private volatile TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<EmailMessage> _sent = [];

        public bool FailNext { get; set; }

        public List<EmailMessage> Sent
        {
            get { lock (_sent) return [.. _sent]; }
        }

        public void Open() => _gate.TrySetResult();

        public void Close() => _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            await _gate.Task.WaitAsync(cancellationToken);
            if (FailNext)
            {
                FailNext = false;
                throw new InvalidOperationException("The mail server said no.");
            }
            lock (_sent) _sent.Add(message);
        }
    }
}

// The migration that marks every account made before step 9 as confirmed: its SQL, run on a database with one of each.
public sealed class MarkAccountsConfirmedTests
{
    [Fact]
    public void EveryExistingAccount_IsMarkedConfirmed()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        using var db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        db.Users.AddRange(
            new ApplicationUser { UserName = "old@test.example", Email = "old@test.example", FirstName = "Old", EmailConfirmed = false },
            new ApplicationUser { UserName = "done@test.example", Email = "done@test.example", FirstName = "Done", EmailConfirmed = true });
        db.SaveChanges();

        db.Database.ExecuteSqlRaw(MarkAccountsConfirmed.Sql);

        db.ChangeTracker.Clear();
        Assert.All(db.Users.ToList(), u => Assert.True(u.EmailConfirmed));
        // And it is what the migration runs.
        var builder = new Microsoft.EntityFrameworkCore.Migrations.MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
        var up = typeof(MarkAccountsConfirmed).GetMethod("Up", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        up.Invoke(new MarkAccountsConfirmed(), [builder]);
        var sql = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(Assert.Single(builder.Operations));
        Assert.Equal(MarkAccountsConfirmed.Sql, sql.Sql);
    }
}
