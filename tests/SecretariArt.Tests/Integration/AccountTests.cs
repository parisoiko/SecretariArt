using System.Net;
using SecretariArt.Data;
using SecretariArt.Models;
using static SecretariArt.Tests.Integration.FieldErrorAssertions;

namespace SecretariArt.Tests.Integration;

[Collection(IntegrationTests.Name)]
public class AccountTests(SecretariArtFactory factory) : IAsyncLifetime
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

    [Theory]
    [InlineData("/")]
    [InlineData("/schedule")]
    [InlineData("/admin")]
    public async Task Pages_RequireSigningIn(string path)
    {
        HttpResponseMessage response = await factory.CreateBrowser(followRedirects: false).GetAsync(path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("http://localhost/account/login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Register_CreatesTheAccount_WhichSignsInOnceConfirmed()
    {
        HttpClient browser = factory.CreateBrowser();
        string email = await browser.RegisterNewUserAsync("Ioanna");

        Assert.Equal("Ioanna", factory.Query(db => db.Users.Single(u => u.Email == email).FirstName));
        Assert.Equal("+30 690 000 0000", factory.Query(db => db.Users.Single(u => u.Email == email).PhoneNumber));
    }

    [Theory]
    [InlineData("PhoneNumber", "abc", "Enter a phone number")]
    [InlineData("Email", "not-an-email", "Enter a valid email address")]
    [InlineData("ConfirmPassword", "Different!2026", "The passwords don't match.")]
    [InlineData("Password", "short", "Your password needs at least 8 characters, a capital Latin letter (A–Z) and a number.")]
    [InlineData("FirstName", "", "Enter your first name.")]
    public async Task Register_RejectsInvalidInput(string field, string value, string expectedError)
    {
        var fields = new Dictionary<string, string>
        {
            ["Input.FirstName"] = "Petros", ["Input.LastName"] = "Tester", ["Input.Email"] = $"petros.{Guid.NewGuid():N}@test.example",
            ["Input.PhoneNumber"] = "+30 690 000 0000", ["Input.Password"] = DbInitializer.DemoPassword, ["Input.ConfirmPassword"] = DbInitializer.DemoPassword,
        };
        fields["Input." + field] = value;

        HttpResponseMessage response = await factory.CreateBrowser().SubmitFormAsync("/account/register", "/account/register", fields);

        Assert.Contains(expectedError, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
    }

    // Step 9 (owner, Q5 A): a taken address no longer says so on the page (it gets "you already have an account" by
    // email instead, EmailConfirmationTests); the form answers "Check your email", as for any new address.
    [Fact]
    public async Task Register_WithAnEmailThatIsAlreadyUsed_SaysNothingAboutIt()
    {
        HttpResponseMessage response = await factory.CreateBrowser().SubmitFormAsync("/account/register", "/account/register", new()
        {
            ["Input.FirstName"] = "Eleni", ["Input.LastName"] = "Again", ["Input.Email"] = "eleni@demo.secretariart.app",
            ["Input.PhoneNumber"] = "+30 690 000 0000", ["Input.Password"] = DbInitializer.DemoPassword, ["Input.ConfirmPassword"] = DbInitializer.DemoPassword,
        });

        string page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("Check your email", page);
        Assert.DoesNotContain("already an account", page);
        Assert.DoesNotContain("Sign in instead", page);
        await factory.AccountEmailsSentAsync();
        Assert.Equal("Eleni", factory.Query(db => db.Users.Single(u => u.Email == "eleni@demo.secretariart.app").FirstName));
    }

    // QA B15: every rule the password breaks, in one sentence under Password, at the first try (not the length first and
    // Identity's rules on the next), named by the field (B14). Also when another field is wrong too.
    [Theory]
    [InlineData("abc", "Your password needs at least 8 characters, a capital Latin letter (A–Z) and a number.")]
    [InlineData("abcdefgh", "Your password needs a capital Latin letter (A–Z) and a number.")]
    [InlineData("Abcdefgh", "Your password needs a number.")]
    [InlineData("ABCDEFG1", "Your password needs a small Latin letter (a–z).")]
    // Spaces alone are no password: one message, not the rules as well.
    [InlineData("        ", "Choose a password.")]
    public async Task Register_WithAWeakPassword_SaysEverythingItLacks_InOneMessage(string password, string expected)
    {
        foreach (string email in new[] { $"weak-{Guid.NewGuid():N}@example.com", "not-an-email" })
        {
            HttpResponseMessage response = await factory.CreateBrowser().SubmitFormAsync("/account/register", "/account/register", new()
            {
                ["Input.FirstName"] = "Weak", ["Input.LastName"] = "Password", ["Input.Email"] = email,
                ["Input.PhoneNumber"] = "+30 690 000 0000", ["Input.Password"] = password, ["Input.ConfirmPassword"] = password,
            });

            string page = await response.Content.ReadAsStringAsync();
            AssertErrorsLinked(page, new Dictionary<string, string> { ["password"] = expected });
            Assert.Matches(@"<input(?=[^>]*id=""password"")(?=[^>]*aria-invalid=""true"")(?=[^>]*aria-describedby=""password-error password-hint"")[^>]*>", page);
            // Exactly this sentence, nothing else (no second rule, no .NET wording).
            Assert.Matches($@"id=""password-error"" class=""[^""]*"">{System.Text.RegularExpressions.Regex.Escape(expected)}</div>", WebUtility.HtmlDecode(page));
            Assert.Contains("At least 8 characters, with a capital and a small Latin letter (A–Z, a–z) and a number.", WebUtility.HtmlDecode(page));
        }
    }

    // The wrong-password message is the form's, not a field's: a focusable alert (milestone 8), the same for an unknown
    // email, so it never says which of the two was wrong.
    [Fact]
    public async Task SignIn_WithTheWrongPassword_ShowsOneGenericAlert()
    {
        string wrongPassword = await (await factory.CreateBrowser().SignInAsync("giorgos@demo.secretariart.app", "Wrong!2026")).Content.ReadAsStringAsync();
        string unknownEmail = await (await factory.CreateBrowser().SignInAsync($"nobody.{Guid.NewGuid():N}@test.example", "Wrong!2026")).Content.ReadAsStringAsync();

        AssertFormAlert(wrongPassword, "Wrong email or password.");
        AssertFormAlert(unknownEmail, "Wrong email or password.");
    }

    [Fact]
    public async Task SignIn_TakesYouToYourOrganisations()
    {
        HttpResponseMessage response = await factory.CreateBrowser().SignInReadingAsync("giorgos@demo.secretariart.app", Languages.English);
        string body = await response.Content.ReadAsStringAsync();

        Assert.Contains("Hello, Giorgos", body);
        Assert.Contains("Athens Drama School", body);
    }

    [Fact]
    public async Task SignIn_IgnoresReturnUrlsOutsideTheSite()
    {
        HttpClient browser = factory.CreateBrowser(followRedirects: false);
        HttpResponseMessage response = await browser.SubmitFormAsync("/account/login",
            "/account/login?returnUrl=https%3A%2F%2Fevil.example", new()
            {
                ["Input.Email"] = "giorgos@demo.secretariart.app", ["Input.Password"] = DbInitializer.DemoPassword,
            });

        // Blazor's redirect is absolute: this site's home page, not evil.example.
        Assert.Equal("http://localhost/", response.Headers.Location!.ToString());
    }

    // Browsers drop tabs and line breaks from an address, so "/\t/evil.example" would become "//evil.example", another
    // site; a backslash counts as a slash. Each of these must land on this site's Home, after signing in and after
    // registering (security review, milestone 8).
    [Theory]
    [InlineData("/%09/evil.example")]
    [InlineData("/%0a/evil.example")]
    [InlineData("/%0d%0a/evil.example")]
    [InlineData("/%5c%5cevil.example")]
    [InlineData("/%5c/evil.example")]
    [InlineData("~/%09/evil.example")]
    [InlineData("%09//evil.example")]
    public async Task SignInAndRegister_IgnoreReturnUrlsThatBrowsersReadAsAnotherSite(string returnUrl)
    {
        HttpClient browser = factory.CreateBrowser(followRedirects: false);
        HttpResponseMessage signedIn = await browser.SubmitFormAsync("/account/login", $"/account/login?returnUrl={returnUrl}", new()
        {
            ["Input.Email"] = "giorgos@demo.secretariart.app", ["Input.Password"] = DbInitializer.DemoPassword,
        });
        Assert.Equal("http://localhost/", signedIn.Headers.Location?.ToString());

        // Registering signs nobody in (step 9): the address the confirmation email takes them to, and from there sign in,
        // drops the returnUrl.
        HttpClient newcomer = factory.CreateBrowser(followRedirects: false);
        string email = $"petra.{Guid.NewGuid():N}@test.example";
        HttpResponseMessage registered = await newcomer.SubmitFormAsync("/account/register", $"/account/register?returnUrl={returnUrl}", new()
        {
            ["Input.FirstName"] = "Petra", ["Input.LastName"] = "Tester", ["Input.Email"] = email,
            ["Input.PhoneNumber"] = "+30 690 000 0000", ["Input.Password"] = DbInitializer.DemoPassword, ["Input.ConfirmPassword"] = DbInitializer.DemoPassword,
        });
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        await factory.AccountEmailsSentAsync();
        string link = BrowserExtensions.ConfirmationLink(Assert.Single(factory.Emails.To(email)));
        Assert.DoesNotContain("returnUrl", link);
        HttpResponseMessage confirmed = await newcomer.ConfirmAsync(link);
        Assert.Equal("http://localhost/account/login", confirmed.Headers.Location?.ToString());
    }

    // Blazor's InputText writes a field's value into the page, password fields included: the account pages clear the
    // passwords before showing a refused form again, so a typed password never comes back in the HTML.
    [Fact]
    public async Task RefusedForms_NeverSendTheTypedPasswordBack()
    {
        const string typed = "Secret!Typed2026";
        string signIn = await (await factory.CreateBrowser().SignInAsync("giorgos@demo.secretariart.app", typed)).Content.ReadAsStringAsync();
        string register = await (await factory.CreateBrowser().SubmitFormAsync("/account/register", "/account/register", new()
        {
            ["Input.Email"] = "not-an-email", ["Input.Password"] = typed, ["Input.ConfirmPassword"] = typed,
        })).Content.ReadAsStringAsync();

        Assert.Contains("Wrong email or password.", signIn);
        Assert.Contains("<label for=\"password\" class=\"form-label\">Password</label>", signIn);
        Assert.DoesNotContain(typed, signIn);
        Assert.Contains("Enter a valid email address", register);
        Assert.DoesNotContain(typed, register);
    }
}
