using System.Net;
using System.Text.RegularExpressions;
using SecretariArt.Data;
using SecretariArt.Services;

namespace SecretariArt.Tests.Integration;

// "Forgot password", "My account" and the security headers, through the real forms.
[Collection(IntegrationTests.Name)]
public class AccountSelfServiceTests(SecretariArtFactory factory)
{
    private const string NewPassword = "Brand!New2026";

    [Fact]
    public async Task ForgotPassword_EmailsALinkThatSetsANewPassword()
    {
        HttpClient owner = factory.CreateBrowser();
        string email = await owner.RegisterNewUserAsync("Rena");

        HttpClient visitor = factory.CreateBrowser();
        HttpResponseMessage sent = await visitor.SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = email });
        Assert.Contains("Check your email", await sent.Content.ReadAsStringAsync());
        await factory.AccountEmailsSentAsync();

        EmailMessage message = Assert.Single(factory.Emails.To(email));
        string link = ResetLink(message);
        // Step 3: the HTML part's button and the address under it open the same link.
        Assert.Equal(2, Regex.Matches(message.HtmlBody!, "href=\"([^\"]*)\"").Count);
        Assert.All(Regex.Matches(message.HtmlBody!, "href=\"([^\"]*)\""),
            href => Assert.Equal(link, new Uri(WebUtility.HtmlDecode(href.Groups[1].Value)).PathAndQuery));
        HttpResponseMessage reset = await visitor.SubmitFormAsync(link, "/account/reset-password", ResetFields(link, NewPassword));
        Assert.Contains("Your password has been changed", await reset.Content.ReadAsStringAsync());

        // The old password no longer works; the new one does.
        Assert.Contains("Wrong email or password", await (await factory.CreateBrowser().SignInAsync(email)).Content.ReadAsStringAsync());
        Assert.Contains("Welcome, Rena", await (await factory.CreateBrowser().SignInAsync(email, NewPassword)).Content.ReadAsStringAsync());

        // A link works once.
        HttpResponseMessage again = await visitor.SubmitFormAsync(link, "/account/reset-password", ResetFields(link, "Another!2026"));
        Assert.Contains("has expired or has already been used", await again.Content.ReadAsStringAsync());
    }

    // The Blazor form (Components/Pages/Account/ForgotPassword.razor): the email from the sign-in page's link, and the
    // validation messages of ForgotPasswordViewModel, checked on the server.
    [Theory]
    [InlineData("", "Enter your email address.")]
    [InlineData("not-an-email", "Enter a valid email address")]
    public async Task ForgotPassword_RefusesAMissingOrInvalidEmail_AndSendsNothing(string typed, string expectedError)
    {
        HttpClient visitor = factory.CreateBrowser();
        Assert.Contains("value=\"rena@test.example\"", await visitor.GetStringAsync("/account/forgot-password?email=rena%40test.example"));

        HttpResponseMessage refused = await visitor.SubmitFormAsync("/account/forgot-password", "/account/forgot-password",
            new() { ["Input.Email"] = typed });

        string page = await refused.Content.ReadAsStringAsync();
        Assert.Contains(expectedError, page);
        Assert.DoesNotContain("Check your email", page);
    }

    [Fact]
    public async Task ForgotPassword_AnswersTheSameForAnUnknownEmail_AndSendsNothing()
    {
        string email = $"nobody.{Guid.NewGuid():N}@test.example";
        HttpResponseMessage sent = await factory.CreateBrowser()
            .SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = email });

        Assert.Contains("Check your email", await sent.Content.ReadAsStringAsync());
        await factory.AccountEmailsSentAsync();
        Assert.Empty(factory.Emails.To(email));
    }

    [Fact]
    public async Task ResetPassword_WithAForgedCode_IsRefused()
    {
        HttpClient owner = factory.CreateBrowser();
        string email = await owner.RegisterNewUserAsync("Fotis");
        string link = $"/account/reset-password?email={Uri.EscapeDataString(email)}&code=bm90LWEtdG9rZW4";

        HttpResponseMessage reset = await factory.CreateBrowser().SubmitFormAsync(link, "/account/reset-password", ResetFields(link, NewPassword));

        Assert.Contains("has expired or has already been used", await reset.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ResetPassword_UnlocksALockedAccount()
    {
        HttpClient owner = factory.CreateBrowser();
        string email = await owner.RegisterNewUserAsync("Lena");
        for (int i = 0; i < 5; i++)
        {
            await factory.CreateBrowser().SignInAsync(email, "Wrong!2026");
        }
        Assert.Contains("Too many failed attempts", await (await factory.CreateBrowser().SignInAsync(email)).Content.ReadAsStringAsync());

        await factory.CreateBrowser().SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = email });
        await factory.AccountEmailsSentAsync();
        string link = ResetLink(factory.Emails.To(email).Last());
        await factory.CreateBrowser().SubmitFormAsync(link, "/account/reset-password", ResetFields(link, NewPassword));

        Assert.Contains("Welcome, Lena", await (await factory.CreateBrowser().SignInAsync(email, NewPassword)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task MyAccount_SavesNewDetails_AndTheMenuShowsTheNewName()
    {
        HttpClient browser = factory.CreateBrowser();
        string email = await browser.RegisterNewUserAsync("Petra");

        // "_handler" picks which of the page's two forms is posted (its FormName).
        HttpResponseMessage saved = await browser.SubmitFormAsync("/account/profile", "/account/profile", new()
        {
            ["_handler"] = "profile",
            ["Profile.FirstName"] = "Petroula",
            ["Profile.LastName"] = "Nikolaou",
            ["Profile.PhoneNumber"] = "+30 210 123 4567",
        });

        string page = await saved.Content.ReadAsStringAsync();
        Assert.Contains("Your details have been saved.", page);
        Assert.Contains("Account menu for Petroula", page);
        Assert.Equal(("Petroula", "Nikolaou", "+30 210 123 4567"),
            factory.Query(db => db.Users.Where(u => u.Email == email).Select(u => new ValueTuple<string, string, string?>(u.FirstName, u.LastName, u.PhoneNumber)).Single()));
    }

    [Fact]
    public async Task MyAccount_ChangesThePassword_OnlyWithTheCurrentOne()
    {
        HttpClient browser = factory.CreateBrowser();
        string email = await browser.RegisterNewUserAsync("Kostas");

        HttpResponseMessage wrong = await browser.SubmitFormAsync("/account/profile", "/account/profile", PasswordFields("Wrong!2026"));
        string refused = await wrong.Content.ReadAsStringAsync();
        Assert.Contains("That isn&#x27;t your current password.", refused);
        // Neither typed password comes back in the page (InputText would write them as values).
        Assert.DoesNotContain("Wrong!2026", refused);
        Assert.DoesNotContain(NewPassword, refused);
        // Only the posted form was bound: the details form still shows what's stored.
        Assert.Contains("value=\"Kostas\"", refused);

        // Refused by the form's own validation (OnInvalidSubmit) rather than by Identity: no echo either.
        var mismatched = PasswordFields(DbInitializer.DemoPassword);
        mismatched["Password.ConfirmPassword"] = "Other!Typed2026";
        string invalid = await (await browser.SubmitFormAsync("/account/profile", "/account/profile", mismatched)).Content.ReadAsStringAsync();
        Assert.Contains("The passwords don&#x27;t match.", invalid);
        Assert.DoesNotContain(DbInitializer.DemoPassword, invalid);
        Assert.DoesNotContain(NewPassword, invalid);
        Assert.DoesNotContain("Other!Typed2026", invalid);

        HttpResponseMessage changed = await browser.SubmitFormAsync("/account/profile", "/account/profile", PasswordFields(DbInitializer.DemoPassword));
        Assert.Contains("Your password has been changed.", await changed.Content.ReadAsStringAsync());
        Assert.Contains("Welcome, Kostas", await (await factory.CreateBrowser().SignInAsync(email, NewPassword)).Content.ReadAsStringAsync());

        // This browser stays signed in.
        Assert.Contains("My account", await browser.GetStringAsync("/account/profile"));
    }

    // After a refused change the address bar shows /account/profile/password; opening it again must not fail (QA, A2).
    [Fact]
    public async Task MyAccount_PasswordAddress_OpenedDirectly_GoesBackToThePage()
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.RegisterNewUserAsync("Nefeli");

        HttpResponseMessage response = await browser.GetAsync("/account/profile/password");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("/account/profile", response.RequestMessage!.RequestUri!.AbsolutePath);
    }

    // "Skip to content" is the first link on every signed-in page; on admin pages it skips the sidebar too (QA, A5, A6).
    [Fact]
    public async Task SkipLink_LeadsPastTheHeader_AndPastTheAdminSidebar()
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInAsync("eleni@demo.secretariart.app");
        int athens = factory.Query(db => db.Organizations.Single(o => o.Name == "Athens Drama School").Id);

        string home = await browser.GetStringAsync("/");
        string account = await browser.GetStringAsync("/account/profile");
        string blazorAdmin = await browser.GetStringAsync($"/admin/{athens}/courses");
        HttpResponseMessage missing = await browser.GetAsync("/no-such-page-here");

        // Blazor pages: the page's own address with #content. With <base href="/">, a bare "#content" meant
        // "/#content", which is Home: from any other page the skip link opened Home (QA, B1).
        Assert.Contains("<a class=\"skip-link\" href=\"/#content\" data-enhance-nav=\"false\">", home);
        Assert.Contains("id=\"content\"", home);
        Assert.Contains("<a class=\"skip-link\" href=\"/account/profile#content\"", account);
        // An error page is shown at the address that was asked for, so it skips to the content there.
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Contains("<a class=\"skip-link\" href=\"/no-such-page-here#content\"", await missing.Content.ReadAsStringAsync());
        // Blazor admin pages: their own address, past the sidebar.
        Assert.Contains($"<a class=\"skip-link\" href=\"/admin/{athens}/courses#admin-content\"", blazorAdmin);
        Assert.Contains("id=\"admin-content\"", blazorAdmin);
        // The section is announced in the sidebar (QA, B4).
        Assert.Contains("aria-current=\"page\"", blazorAdmin);

        // A page with a query string: the skip link keeps it, so it stays on the tab it's on.
        HttpClient student = factory.CreateBrowser();
        await student.SignInAsync("giorgos@demo.secretariart.app");
        string schedule = await student.GetStringAsync("/schedule?tab=week");
        Assert.Contains("<a class=\"skip-link\" href=\"/schedule?tab=week#content\"", schedule);
    }

    [Fact]
    public async Task Pages_SendSecurityHeaders_AndHaveNoInlineScripts()
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInAsync("giorgos@demo.secretariart.app");

        // Since step 15b no page has an inline script: they are all files (site.js), so the policy's nonce is only a
        // fallback, removed in step 17.
        foreach (string address in new[] { "/schedule", "/payments" })
        {
            HttpResponseMessage response = await browser.GetAsync(address);
            string policy = response.Headers.GetValues("Content-Security-Policy").Single();
            Assert.Contains("frame-ancestors 'none'", policy);
            Assert.Contains("script-src 'self'", policy);
            Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.DoesNotMatch(@"<script(?![^>]*src=)[^>]*>", await response.Content.ReadAsStringAsync());
        }
    }

    // QA B15 on the reset link's form: every missing rule in one sentence under New password; the link still works after.
    [Theory]
    [InlineData("abc", "Your password needs at least 8 characters, a capital Latin letter (A–Z) and a number.")]
    [InlineData("abcdefgh", "Your password needs a capital Latin letter (A–Z) and a number.")]
    [InlineData("Abcdefgh", "Your password needs a number.")]
    public async Task ResetPassword_WithAWeakPassword_SaysEverythingItLacks(string weak, string expected)
    {
        string email = await factory.CreateBrowser().RegisterNewUserAsync("Weakreset");
        await factory.CreateBrowser().SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = email });
        await factory.AccountEmailsSentAsync();
        string link = ResetLink(Assert.Single(factory.Emails.To(email)));
        HttpClient visitor = factory.CreateBrowser();

        string refused = await (await visitor.SubmitFormAsync(link, "/account/reset-password", ResetFields(link, weak))).Content.ReadAsStringAsync();

        FieldErrorAssertions.AssertErrorsLinked(refused, new Dictionary<string, string> { ["password"] = expected });
        Assert.Matches($@"id=""password-error"" class=""[^""]*"">{Regex.Escape(expected)}</div>", WebUtility.HtmlDecode(refused));
        Assert.Contains("At least 8 characters, with a capital and a small Latin letter (A–Z, a–z) and a number.", WebUtility.HtmlDecode(refused));
        Assert.Contains("Your password has been changed", await (await visitor.SubmitFormAsync(link, "/account/reset-password", ResetFields(link, NewPassword))).Content.ReadAsStringAsync());
    }

    // An expired or used link is the form's problem, not a field's: the focusable alert (milestone 8).
    [Fact]
    public async Task ResetPassword_WithAnExpiredLink_ShowsTheFormsAlert()
    {
        string email = await factory.CreateBrowser().RegisterNewUserAsync("Oldlink");
        string link = $"/account/reset-password?email={Uri.EscapeDataString(email)}&code=bm90LWEtdG9rZW4";

        string page = await (await factory.CreateBrowser().SubmitFormAsync(link, "/account/reset-password", ResetFields(link, NewPassword))).Content.ReadAsStringAsync();

        FieldErrorAssertions.AssertFormAlert(page, "This reset link has expired or has already been used. Ask for a new one.");
    }

    // QA B15 on My account: the new password's missing rules in one sentence; a wrong current password under its own field.
    [Theory]
    [InlineData("abc", "Your password needs at least 8 characters, a capital Latin letter (A–Z) and a number.")]
    [InlineData("abcdefgh", "Your password needs a capital Latin letter (A–Z) and a number.")]
    [InlineData("Abcdefgh", "Your password needs a number.")]
    public async Task MyAccount_WithAWeakNewPassword_SaysEverythingItLacks(string weak, string expected)
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.RegisterNewUserAsync("Weakchange");
        var fields = PasswordFields(DbInitializer.DemoPassword);
        fields["Password.NewPassword"] = weak;
        fields["Password.ConfirmPassword"] = weak;

        string refused = await (await browser.SubmitFormAsync("/account/profile", "/account/profile", fields)).Content.ReadAsStringAsync();

        FieldErrorAssertions.AssertErrorsLinked(refused, new Dictionary<string, string> { ["Password_NewPassword"] = expected });
        Assert.Matches($@"id=""Password_NewPassword-error"" class=""[^""]*"">{Regex.Escape(expected)}</div>", WebUtility.HtmlDecode(refused));
        Assert.Contains("At least 8 characters, with a capital and a small Latin letter (A–Z, a–z) and a number. Other devices will be signed out.", WebUtility.HtmlDecode(refused));

        // A wrong current password with a good new one: Identity's PasswordMismatch, in our words, under Current password.
        string wrong = await (await browser.SubmitFormAsync("/account/profile", "/account/profile", PasswordFields("Wrong!2026"))).Content.ReadAsStringAsync();
        FieldErrorAssertions.AssertErrorsLinked(wrong, new Dictionary<string, string> { ["Password_CurrentPassword"] = "That isn't your current password." });
    }

    private static string ResetLink(EmailMessage message) =>
        new Uri(Regex.Match(message.Body, @"http\S+/account/reset-password\S+").Value).PathAndQuery;

    private static Dictionary<string, string> ResetFields(string link, string password)
    {
        var query = System.Web.HttpUtility.ParseQueryString(new Uri("http://localhost" + link).Query);
        return new()
        {
            ["Input.Email"] = query["email"]!, ["Input.Code"] = query["code"]!, ["Input.Password"] = password, ["Input.ConfirmPassword"] = password,
        };
    }

    private static Dictionary<string, string> PasswordFields(string current) => new()
    {
        ["_handler"] = "password",
        ["Password.CurrentPassword"] = current,
        ["Password.NewPassword"] = NewPassword,
        ["Password.ConfirmPassword"] = NewPassword,
    };
}
