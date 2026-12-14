using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Extensions;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Integration;

// Greek alongside English, step 1: which language a request is in (the switch's cookie, then the account at sign-in,
// then the browser's languages, then English), the "Ελληνικά | English" switch on every page, and the layout and
// error pages in Greek. Owner's answers Q1 A (a switch on every page, saved on the account) and Q2 A (the device's
// language until someone chooses; saved at registration).
[Collection(IntegrationTests.Name)]
public partial class LanguageTests(SecretariArtFactory factory) : IAsyncLifetime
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

    [GeneratedRegex("<html lang=\"([^\"]*)\"")]
    private static partial Regex HtmlLang();

    private static async Task<(string Lang, string Page)> OpenAsync(HttpClient browser, string path)
    {
        HttpResponseMessage response = await browser.GetAsync(path);
        string page = await response.Content.ReadAsStringAsync();
        return (HtmlLang().Match(page).Groups[1].Value, WebUtility.HtmlDecode(page));
    }

    private HttpClient Browser(string? acceptLanguage = null, bool followRedirects = true)
    {
        HttpClient browser = factory.CreateBrowser(followRedirects);
        if (acceptLanguage != null)
        {
            browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd(acceptLanguage);
        }
        return browser;
    }

    private static Task<HttpResponseMessage> SwitchAsync(HttpClient browser, string fromPage, string language, string? returnUrl = null)
    {
        var fields = new Dictionary<string, string> { ["language"] = language };
        if (returnUrl != null)
        {
            fields["returnUrl"] = returnUrl;
        }
        return browser.SubmitFormAsync(fromPage, "/language", fields);
    }

    // --- Which language a request is in ---

    [Theory]
    [InlineData(null, "en-GB")]
    [InlineData("el-GR,el;q=0.9,en;q=0.8", "el-GR")]
    [InlineData("el", "el-GR")]
    [InlineData("en-US,en;q=0.9,el;q=0.8", "en-GB")]
    [InlineData("fr-FR,el;q=0.5", "el-GR")]
    [InlineData("fr-FR,de;q=0.5", "en-GB")]
    [InlineData("en;q=0.4,el;q=0.6", "el-GR")]
    public async Task Before_ChoosingTheBrowsersLanguage_Decides_GreekIfItComesFirst(string? acceptLanguage, string lang)
    {
        (string actual, _) = await OpenAsync(Browser(acceptLanguage), "/account/login");

        Assert.Equal(lang, actual);
    }

    [Fact]
    public async Task AGreekBrowser_GetsTheSignInPageAndItsLayoutInGreek()
    {
        (string lang, string page) = await OpenAsync(Browser("el-GR"), "/account/login");

        Assert.Equal("el-GR", lang);
        Assert.Contains("Η γραμματεία για σχολές τεχνών.", page);
        Assert.DoesNotContain("The front office for schools of the arts.", page);
        // The switch: Greek is what's being read, English the button.
        Assert.Contains("<span class=\"language-switch-current\" lang=\"el\" aria-current=\"true\">Ελληνικά</span>", page);
        Assert.Contains("name=\"language\" value=\"en\" lang=\"en\">English</button>", page);
    }

    [Fact]
    public async Task TheSwitch_IsOnEveryPage_SignedOutAndSignedIn()
    {
        HttpClient browser = Browser();
        foreach (string path in new[] { "/account/login", "/account/register", "/account/forgot-password", "/no-such-page" })
        {
            (_, string page) = await OpenAsync(browser, path);
            Assert.Contains("action=\"language\"", page);
        }

        await browser.SignInAsync("eleni@demo.secretariart.app");
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        foreach (string path in new[] { "/", "/account/profile", $"/admin/{athens}/members", "/no-such-page", "/account/access-denied" })
        {
            (_, string page) = await OpenAsync(browser, path);
            Assert.Contains("action=\"language\"", page);
        }
    }

    [Fact]
    public async Task TheAddress_CantChooseTheLanguage()
    {
        // No ?culture= provider: a shared link opens in the reader's own language.
        (string lang, _) = await OpenAsync(Browser("en-GB"), "/account/login?culture=el-GR&ui-culture=el-GR");

        Assert.Equal("en-GB", lang);
    }

    [Theory]
    [InlineData("c%3Dfr-FR%7Cuic%3Dfr-FR")]
    [InlineData("not-a-culture-at-all")]
    [InlineData("c%3Dxx-%3Cscript%3E%7Cuic%3D")]
    public async Task AForgedOrUnknownCultureCookie_GivesEnglish_WithoutAnError(string cookie)
    {
        HttpClient browser = Browser();
        browser.DefaultRequestHeaders.Add("Cookie", $".AspNetCore.Culture={cookie}");

        HttpResponseMessage response = await browser.GetAsync("/account/login");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("en-GB", HtmlLang().Match(await response.Content.ReadAsStringAsync()).Groups[1].Value);
    }

    // --- The switch ---

    [Fact]
    public async Task SignedOut_TheSwitch_SetsTheBrowsersLanguage_AndComesBack()
    {
        HttpClient browser = Browser(followRedirects: false);

        HttpResponseMessage switched = await SwitchAsync(browser, "/account/login", "el", "/account/register?returnUrl=%2Fjoin");

        Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode);
        Assert.Equal("/account/register?returnUrl=%2Fjoin", switched.Headers.Location?.OriginalString);
        Assert.Contains(switched.Headers.GetValues("Set-Cookie"), c => c.StartsWith(".AspNetCore.Culture=") && c.Contains("httponly"));
        Assert.Equal("el-GR", (await OpenAsync(browser, "/account/login")).Lang);

        // And back, even though nothing in the browser asks for English.
        await SwitchAsync(browser, "/account/login", "en", "/account/login");
        Assert.Equal("en-GB", (await OpenAsync(browser, "/account/login")).Lang);
    }

    [Fact]
    public async Task TheChoice_ComesBeforeTheBrowsersLanguage()
    {
        HttpClient browser = Browser("el-GR");
        Assert.Equal("el-GR", (await OpenAsync(browser, "/account/login")).Lang);

        await SwitchAsync(browser, "/account/login", "en", "/account/login");

        Assert.Equal("en-GB", (await OpenAsync(browser, "/account/login")).Lang);
    }

    [Theory]
    [InlineData("//evil.example/account/login")]
    [InlineData("https://evil.example/")]
    [InlineData("/\\evil.example")]
    [InlineData("")]
    public async Task TheSwitch_NeverLeavesTheSite(string returnUrl)
    {
        HttpResponseMessage switched = await SwitchAsync(Browser(followRedirects: false), "/account/login", "el", returnUrl);

        Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode);
        Assert.Equal("/", switched.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task TheSwitch_RefusesAPostWithoutTheFormsToken_OrAnotherLanguage()
    {
        HttpClient browser = Browser(followRedirects: false);
        HttpResponseMessage forged = await browser.PostAsync("/language",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["language"] = "el", ["returnUrl"] = "/" }));
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.False(forged.Headers.Contains("Set-Cookie") && forged.Headers.GetValues("Set-Cookie").Any(c => c.StartsWith(".AspNetCore.Culture=")));

        Assert.Equal(HttpStatusCode.BadRequest, (await SwitchAsync(browser, "/account/login", "fr", "/")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SwitchAsync(browser, "/account/login", "", "/")).StatusCode);
    }

    [Fact]
    public async Task SignedIn_TheSwitch_SavesTheChoiceOnTheAccount_WhichFollowsThePersonToAnotherBrowser()
    {
        HttpClient phone = Browser();
        string email = await phone.RegisterNewUserAsync("Giorgos");
        Assert.Equal("en", factory.Query(db => db.Users.Single(u => u.Email == email).Language));

        await SwitchAsync(phone, "/", "el", "/account/profile");

        Assert.Equal("el", factory.Query(db => db.Users.Single(u => u.Email == email).Language));
        Assert.Equal("el-GR", (await OpenAsync(phone, "/")).Lang);

        // The office computer: an English browser, never switched. Signing in brings the account's language.
        HttpClient office = Browser("en-GB", followRedirects: false);
        Assert.Equal("en-GB", (await OpenAsync(office, "/account/login")).Lang);
        HttpResponseMessage signedIn = await office.SignInAsync(email);
        Assert.Contains(signedIn.Headers.GetValues("Set-Cookie"), c => c.StartsWith(".AspNetCore.Culture=") && c.Contains("el-GR"));
        Assert.Equal("el-GR", (await OpenAsync(office, "/")).Lang);

        // Signing out keeps it (the browser remembers), and so does signing in again.
        await office.SubmitFormAsync("/", "/account/logout", new());
        Assert.Equal("el-GR", (await OpenAsync(office, "/account/login")).Lang);
        await office.SignInAsync(email);
        Assert.Equal("el-GR", (await OpenAsync(office, "/")).Lang);
    }

    // Owner, 11 Dec: pressing the switch on Sign in and then signing in keeps that choice, and the account takes it.
    [Fact]
    public async Task SwitchingOnSignIn_ThenSigningIn_KeepsTheChoice_AndSavesItOnTheAccount()
    {
        string email = await Browser().RegisterNewUserAsync("Kostas");
        Assert.Equal("en", factory.Query(db => db.Users.Single(u => u.Email == email).Language));
        HttpClient browser = Browser("en-GB", followRedirects: false);

        await SwitchAsync(browser, "/account/login", "el", "/account/login");
        HttpResponseMessage signedIn = await browser.SignInAsync(email);

        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.Equal("el", factory.Query(db => db.Users.Single(u => u.Email == email).Language));
        Assert.Equal("el-GR", (await OpenAsync(browser, "/")).Lang);
        // Used up: signing out and in again on this browser, after choosing English on another device, follows the account.
        factory.Query(db => db.Users.Where(u => u.Email == email).ExecuteUpdate(set => set.SetProperty(u => u.Language, Languages.English)));
        await browser.SubmitFormAsync("/", "/account/logout", new());
        await browser.SignInAsync(email);
        Assert.Equal("en-GB", (await OpenAsync(browser, "/")).Lang);
    }

    // Without a press, the browser's own language or an old cookie doesn't change the account: the account wins.
    [Fact]
    public async Task WithoutAPress_TheAccountWins_OverTheBrowserAndAnOldCookie()
    {
        string email = await Browser().RegisterNewUserAsync("Lena");
        HttpClient browser = Browser("el-GR", followRedirects: false);
        browser.DefaultRequestHeaders.Add("Cookie", ".AspNetCore.Culture=c%3Del-GR%7Cuic%3Del-GR");

        await browser.SignInAsync(email);

        Assert.Equal("en", factory.Query(db => db.Users.Single(u => u.Email == email).Language));
    }

    // A forged "chosen" cookie can only say el or en, and only for whoever signs in on that browser.
    [Fact]
    public async Task AForgedChosenMarker_WithAnotherValue_IsIgnored()
    {
        string email = await Browser().RegisterNewUserAsync("Yiannis");
        HttpClient browser = Browser(followRedirects: false);
        browser.DefaultRequestHeaders.Add("Cookie", $"{LanguageCookie.ChosenName}=fr");

        await browser.SignInAsync(email);

        Assert.Equal("en", factory.Query(db => db.Users.Single(u => u.Email == email).Language));
    }

    [Fact]
    public async Task SigningIn_WithAnAccountThatNeverChose_LeavesTheBrowsersLanguageAlone()
    {
        // Sofia never chose: of the demo people only Eleni, Nikos, Dimitra and Giorgos have a language (Greek step 8).
        Assert.Null(factory.Query(db => db.Users.Single(u => u.Email == "sofia@demo.secretariart.app").Language));
        HttpClient browser = Browser("el-GR", followRedirects: false);

        HttpResponseMessage signedIn = await browser.SignInAsync("sofia@demo.secretariart.app");

        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.DoesNotContain(signedIn.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [], c => c.StartsWith(".AspNetCore.Culture="));
        Assert.Equal("el-GR", (await OpenAsync(browser, "/")).Lang);
    }

    // A reset signs in when it also confirms the address (an account never confirmed, step 9).
    [Fact]
    public async Task APasswordReset_SignsInWithTheAccountsLanguage()
    {
        string email = $"rena.{Guid.NewGuid():N}@test.example";
        await Browser("el-GR").SubmitFormAsync("/account/register", "/account/register", new()
        {
            ["Input.FirstName"] = "Rena", ["Input.LastName"] = "Tester", ["Input.Email"] = email, ["Input.PhoneNumber"] = "+30 690 000 0000",
            ["Input.Password"] = DbInitializer.DemoPassword, ["Input.ConfirmPassword"] = DbInitializer.DemoPassword,
        });
        Assert.Equal("el", factory.Query(db => db.Users.Single(u => u.Email == email).Language));
        HttpClient visitor = Browser("en-GB", followRedirects: false);
        await visitor.SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = email });
        await factory.AccountEmailsSentAsync();
        EmailMessage message = factory.Emails.To(email).Last();
        string link = new Uri(Regex.Match(message.Body, @"http\S+/account/reset-password\S+").Value).PathAndQuery;
        var query = System.Web.HttpUtility.ParseQueryString(new Uri("http://localhost" + link).Query);

        HttpResponseMessage reset = await visitor.SubmitFormAsync(link, "/account/reset-password", new()
        {
            ["Input.Email"] = query["email"]!, ["Input.Code"] = query["code"]!,
            ["Input.Password"] = "Another!2026", ["Input.ConfirmPassword"] = "Another!2026",
        });

        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        Assert.Contains(reset.Headers.GetValues("Set-Cookie"), c => c.StartsWith(".AspNetCore.Culture=") && c.Contains("el-GR"));
    }

    [Fact]
    public async Task SwitchingBeforeAPasswordReset_TheChoiceWins_AndIsSaved()
    {
        string email = $"thanos.{Guid.NewGuid():N}@test.example";
        await Browser("en-GB").SubmitFormAsync("/account/register", "/account/register", new()
        {
            ["Input.FirstName"] = "Thanos", ["Input.LastName"] = "Tester", ["Input.Email"] = email, ["Input.PhoneNumber"] = "+30 690 000 0000",
            ["Input.Password"] = DbInitializer.DemoPassword, ["Input.ConfirmPassword"] = DbInitializer.DemoPassword,
        });
        Assert.Equal("en", factory.Query(db => db.Users.Single(u => u.Email == email).Language));
        HttpClient visitor = Browser("en-GB", followRedirects: false);
        await visitor.SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = email });
        await factory.AccountEmailsSentAsync();
        string link = new Uri(Regex.Match(factory.Emails.To(email).Last().Body, @"http\S+/account/reset-password\S+").Value).PathAndQuery;
        var query = System.Web.HttpUtility.ParseQueryString(new Uri("http://localhost" + link).Query);

        await SwitchAsync(visitor, link, "el", link);
        HttpResponseMessage reset = await visitor.SubmitFormAsync(link, "/account/reset-password", new()
        {
            ["Input.Email"] = query["email"]!, ["Input.Code"] = query["code"]!,
            ["Input.Password"] = "Another!2026", ["Input.ConfirmPassword"] = "Another!2026",
        });

        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        Assert.Equal("el", factory.Query(db => db.Users.Single(u => u.Email == email).Language));
        Assert.Contains(reset.Headers.GetValues("Set-Cookie"), c => c.StartsWith(".AspNetCore.Culture=") && c.Contains("el-GR"));
    }

    [Fact]
    public async Task SavingMyAccount_RefreshesTheSignIn_AndBringsTheAccountsLanguage()
    {
        HttpClient browser = Browser(followRedirects: false);
        string email = await Browser().RegisterNewUserAsync("Petra");
        await browser.SignInAsync(email);
        // Chosen on another device meanwhile.
        factory.Query(db => db.Users.Where(u => u.Email == email)
            .ExecuteUpdate(set => set.SetProperty(u => u.Language, Languages.Greek)));

        HttpResponseMessage saved = await browser.SubmitFormAsync("/account/profile", "/account/profile", new()
        {
            ["_handler"] = "profile", ["Profile.FirstName"] = "Petroula", ["Profile.LastName"] = "Tester", ["Profile.PhoneNumber"] = "+30 210 123 4567",
        });

        Assert.Contains(saved.Headers.GetValues("Set-Cookie"), c => c.StartsWith(".AspNetCore.Culture=") && c.Contains("el-GR"));
    }

    [Fact]
    public async Task Registering_SavesThePagesLanguage_OnTheNewAccount()
    {
        HttpClient greek = Browser("el-GR,el;q=0.9");
        string email = await greek.RegisterNewUserAsync("Eleftheria");

        Assert.Equal("el", factory.Query(db => db.Users.Single(u => u.Email == email).Language));

        // Signing in on an English browser later: Greek, as registered.
        HttpClient other = Browser("en-GB");
        await other.SignInAsync(email);
        Assert.Equal("el-GR", (await OpenAsync(other, "/")).Lang);
    }

    // --- The layout and error pages in Greek ---

    [Fact]
    public async Task SignedIn_TheNavigationAndAccountMenu_AreInGreek()
    {
        HttpClient browser = Browser("el-GR");
        await browser.SignInReadingAsync("eleni@demo.secretariart.app", Languages.Greek);
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);

        (string lang, string page) = await OpenAsync(browser, $"/admin/{athens}/members");

        Assert.Equal("el-GR", lang);
        foreach (string greek in new[] { "Μετάβαση στο περιεχόμενο", "Αρχική", "Διαχείριση", "Ο λογαριασμός μου", "Αποσύνδεση",
                     "Καταχώριση οργανισμού", "Ένταξη σε οργανισμό", "Μέλη", "Εγγραφές", "Αίθουσες", "Ωρολόγιο πρόγραμμα", "Διαχειρίζεστε" })
        {
            Assert.Contains(greek, page);
        }
        Assert.Contains("aria-label=\"Μενού λογαριασμού: Eleni\"", page);
        // Typed names stay as typed.
        Assert.Contains("Athens Drama School", page);
    }

    [Fact]
    public async Task ErrorPages_AreInTheVisitorsLanguage()
    {
        // Signed out, an unknown address asks for sign-in first: the error pages themselves are open to anyone.
        (string lang, string tooMany) = await OpenAsync(Browser("el-GR"), "/error/429");
        Assert.Equal("el-GR", lang);
        Assert.Contains("Πάρα πολλές προσπάθειες", tooMany);
        Assert.Contains("Περιμένετε ένα λεπτό και δοκιμάστε ξανά.", tooMany);

        HttpClient student = Browser("el-GR");
        await student.SignInReadingAsync("giorgos@demo.secretariart.app", Languages.Greek);
        (_, string notFound) = await OpenAsync(student, "/no-such-page");
        Assert.Contains("Δεν βρήκαμε αυτή τη σελίδα", notFound);
        Assert.Contains("Επιστροφή στην αρχική", notFound);
        // The navigation of an error page (loaded before rendering) is in Greek too.
        Assert.Contains("Αρχική", notFound);
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        (_, string denied) = await OpenAsync(student, $"/admin/{athens}/members");
        Assert.Contains("Δεν έχετε πρόσβαση σε αυτή τη σελίδα", denied);

        (_, string english) = await OpenAsync(Browser(), "/error/404");
        Assert.Contains("We couldn't find that page", english);
    }
}

// Localization:Greek turned off (on everywhere since step 8, but a deployment may turn it off): English only, whatever
// the browser or a cookie says, and no switch.
public class EnglishOnlyFactory : SecretariArtFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Localization:Greek", "false");
    }
}

public class GreekOffTests(EnglishOnlyFactory factory) : IClassFixture<EnglishOnlyFactory>
{
    [Fact]
    public async Task WithGreekOff_EveryoneGetsEnglish_AndThereIsNoSwitch()
    {
        HttpClient browser = factory.CreateBrowser(followRedirects: false);
        browser.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue("el-GR"));
        browser.DefaultRequestHeaders.Add("Cookie", ".AspNetCore.Culture=c%3Del-GR%7Cuic%3Del-GR");

        string page = WebUtility.HtmlDecode(await browser.GetStringAsync("/account/login"));

        Assert.Contains("<html lang=\"en-GB\">", page);
        Assert.Contains("The front office for schools of the arts.", page);
        Assert.DoesNotContain("action=\"language\"", page);
        Assert.DoesNotContain("Ελληνικά", page);

        HttpResponseMessage switched = await browser.SubmitFormAsync("/account/login", "/language",
            new() { ["language"] = "el", ["returnUrl"] = "/" });
        Assert.Equal(HttpStatusCode.NotFound, switched.StatusCode);
    }

    [Fact]
    public async Task WithGreekOff_ANewAccountHasNoLanguage_AndSigningInSetsNoCookie()
    {
        HttpClient greek = factory.CreateBrowser();
        greek.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue("el-GR"));
        string email = await greek.RegisterNewUserAsync("Sofia");
        Assert.Null(factory.Query(db => db.Users.Single(u => u.Email == email).Language));

        // Even an account that chose Greek earlier (before Greek was turned off).
        factory.Query(db => db.Users.Where(u => u.Email == email)
            .ExecuteUpdate(set => set.SetProperty(u => u.Language, Languages.Greek)));
        HttpResponseMessage signedIn = await factory.CreateBrowser(followRedirects: false).SignInAsync(email);

        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.DoesNotContain(signedIn.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [], c => c.StartsWith(".AspNetCore.Culture="));
    }
}

// Greek step 8 (plan, default 11): the demo shows two languages from one school at once. Dimitra and Giorgos are seeded
// with Greek chosen, Eleni and Nikos with English, everyone else with none; signing in brings each one's own language,
// whatever the browser asks for. Its own database, as seeded: nothing here changes anyone's language.
public class DemoLanguagesTests(SecretariArtFactory factory) : IClassFixture<SecretariArtFactory>
{
    [Fact]
    public void TheDemoPeople_AreSeededWithTheirLanguages()
    {
        Dictionary<string, string?> languages = factory.Query(db => db.Users
            .Where(u => u.Email!.EndsWith("@demo.secretariart.app"))
            .ToDictionary(u => u.Email!.Split('@', StringSplitOptions.None)[0], u => u.Language));

        Assert.Equal(Languages.Greek, languages["dimitra"]);
        Assert.Equal(Languages.Greek, languages["giorgos"]);
        Assert.Equal(Languages.English, languages["eleni"]);
        Assert.Equal(Languages.English, languages["nikos"]);
        Assert.All(languages.Where(l => l.Key is not ("dimitra" or "giorgos" or "eleni" or "nikos")), l => Assert.Null(l.Value));
    }

    [Theory]
    [InlineData("giorgos@demo.secretariart.app", "en-GB", "el-GR")]
    [InlineData("dimitra@demo.secretariart.app", "en-GB", "el-GR")]
    [InlineData("eleni@demo.secretariart.app", "el-GR", "en-GB")]
    [InlineData("nikos@demo.secretariart.app", "el-GR", "en-GB")]
    public async Task SigningIn_BringsTheDemoPersonsOwnLanguage_NotTheBrowsers(string email, string browserAsks, string lang)
    {
        HttpClient browser = factory.CreateBrowser();
        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd(browserAsks);

        string home = await (await browser.SignInAsync(email)).Content.ReadAsStringAsync();

        Assert.Contains($"<html lang=\"{lang}\"", home);
    }
}
