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

        string link = ResetLink(Assert.Single(factory.Emails.To(email)));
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
    [InlineData("", "The Email field is required.")]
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
        // The last MVC admin page, until step 15b: a student's page in the books.
        string giorgos = factory.Query(db => db.Users.Single(u => u.Email == "giorgos@demo.secretariart.app").Id);
        string admin = await browser.GetStringAsync($"/admin/{athens}/payments/students/{giorgos}");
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
        // MVC admin pages (no <base>): their own link, past the sidebar; and the current section is announced (QA, B4).
        Assert.Contains("<a class=\"skip-link\" href=\"#admin-content\">", admin);
        Assert.Contains("id=\"admin-content\"", admin);
        Assert.Contains("aria-current=\"page\"", admin);
        // Blazor admin pages: their own address, past the sidebar.
        Assert.Contains($"<a class=\"skip-link\" href=\"/admin/{athens}/courses#admin-content\"", blazorAdmin);
        Assert.Contains("id=\"admin-content\"", blazorAdmin);
    }

    [Fact]
    public async Task Pages_SendSecurityHeaders_AndOurInlineScriptsCarryTheNonce()
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInAsync("eleni@demo.secretariart.app");
        int athens = factory.Query(db => db.Organizations.Single(o => o.Name == "Athens Drama School").Id);

        // An MVC page with an inline script (a student's page in the books, until step 15b): Blazor pages have none;
        // theirs are in site.js.
        string giorgos = factory.Query(db => db.Users.Single(u => u.Email == "giorgos@demo.secretariart.app").Id);
        HttpResponseMessage response = await browser.GetAsync($"/admin/{athens}/payments/students/{giorgos}");

        string policy = response.Headers.GetValues("Content-Security-Policy").Single();
        string nonce = Regex.Match(policy, "'nonce-([^']+)'").Groups[1].Value;
        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains($"<script nonce=\"{nonce}\"", await response.Content.ReadAsStringAsync());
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
