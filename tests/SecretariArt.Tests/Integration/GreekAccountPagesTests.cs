using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;
using static SecretariArt.Tests.Integration.FieldErrorAssertions;

namespace SecretariArt.Tests.Integration;

// Greek step 2: the account pages (Register, Sign in, confirm, forgot and reset password, send the link again, My
// account and its email settings, the turn-off page, join and register an organisation) and their emails in Greek.
// The "no English left" check reads each page in each of its states as a Greek reader would see and hear it, and fails
// on any word in Latin letters that isn't on a short list (the site's name, "email", the switch's "English", typed names
// and codes), which catches text nobody keyed.
[Collection(IntegrationTests.Name)]
public partial class GreekAccountPagesTests(SecretariArtFactory factory)
{
    // Latin-letter words a Greek page may still show: the site's name, "email" (Greek uses the word, see the glossary),
    // the language switch's "English", and what people typed (a newcomer's name and initials, the demo schools' names).
    private static readonly string[] Allowed =
    [
        "SecretariArt", "Email", "email", "English", "Anna Tester", "Anna", "AT", "Athens Drama School", "Patras Dance Studio",
    ];

    private HttpClient Greek(bool followRedirects = true)
    {
        HttpClient browser = factory.CreateBrowser(followRedirects);
        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd("el-GR");
        return browser;
    }

    // A new account, confirmed and signed in, with Ελληνικά chosen on the switch (saved on the account).
    private async Task<(HttpClient Browser, string Email)> GreekNewcomerAsync()
    {
        HttpClient browser = factory.CreateBrowser();
        string email = await browser.RegisterNewUserAsync("Anna");
        await browser.SubmitFormAsync("/account/profile", "/language", new() { ["language"] = Languages.Greek, ["returnUrl"] = "/account/profile" });
        return (browser, email);
    }

    // ---- No English left ----

    [Fact]
    public async Task TheAccountPages_InGreek_HaveNoEnglishLeft()
    {
        var pages = new List<(string What, string Html)>();
        async Task Get(HttpClient browser, string what, string url) =>
            pages.Add((what, await (await browser.GetAsync(url)).Content.ReadAsStringAsync()));
        async Task Post(HttpClient browser, string what, string page, string action, Dictionary<string, string> fields) =>
            pages.Add((what, await (await browser.SubmitFormAsync(page, action, fields)).Content.ReadAsStringAsync()));

        // Signed out.
        HttpClient visitor = Greek();
        await Get(visitor, "Register", "/account/register");
        await Post(visitor, "Register refused", "/account/register", "/account/register", new() { ["Input.Email"] = "nope", ["Input.Password"] = "abc" });
        string fresh = $"greek.{Guid.NewGuid():N}@test.example";
        await Post(Greek(), "Register: check your email", "/account/register", "/account/register", RegisterFields(fresh));
        await Get(visitor, "Sign in", "/account/login");
        await Post(visitor, "Sign in refused", "/account/login", "/account/login", new() { ["Input.Email"] = fresh, ["Input.Password"] = "Wrong!2026" });
        await Post(visitor, "Sign in empty", "/account/login", "/account/login", new() { ["Input.Email"] = "", ["Input.Password"] = "" });
        await Get(visitor, "Forgot password", "/account/forgot-password");
        await Post(visitor, "Forgot password: sent", "/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = fresh });
        await Get(visitor, "Send the link again", "/account/resend-confirmation");
        await Post(visitor, "Send the link again: sent", "/account/resend-confirmation", "/account/resend-confirmation", new() { ["Input.Email"] = fresh });
        await Get(visitor, "Confirm: a broken link", "/account/confirm-email?userId=nobody&code=nothing");

        await factory.AccountEmailsSentAsync();
        string confirm = BrowserExtensions.ConfirmationLink(factory.Emails.To(fresh).First(m => m.Body.Contains("/account/confirm-email")));
        await Get(visitor, "Confirm: ready", confirm);
        HttpResponseMessage wrong = await visitor.ConfirmAsync(confirm, password: "Wrong!2026");
        pages.Add(("Confirm: wrong password", await wrong.Content.ReadAsStringAsync()));
        HttpResponseMessage confirmed = await visitor.ConfirmAsync(confirm);
        pages.Add(("Confirm: done, on Sign in", await confirmed.Content.ReadAsStringAsync()));
        await Get(visitor, "Confirm: already confirmed", confirm);

        string reset = new Uri(Regex.Match(factory.Emails.To(fresh).Last(m => m.Body.Contains("/account/reset-password")).Body,
            @"http\S+/account/reset-password\S+").Value).PathAndQuery;
        await Get(visitor, "Reset password", reset);
        await Post(visitor, "Reset password refused", reset, "/account/reset-password",
            new() { ["Input.Password"] = "abc", ["Input.ConfirmPassword"] = "abd" });
        await Post(visitor, "Reset password: an expired link", reset, "/account/reset-password",
            new() { ["Input.Code"] = "bm90aGluZw", ["Input.Password"] = "Brand!New2026", ["Input.ConfirmPassword"] = "Brand!New2026" });

        // The turn-off page, in each of its states.
        string userId = factory.Query(db => db.Users.Single(u => u.Email == fresh).Id);
        string token = factory.Services.GetRequiredService<EmailTurnOffTokens>().Create(userId, NotificationKind.ClassChanged);
        string turnOff = $"/emails/turn-off?token={Uri.EscapeDataString(token)}";
        await Get(visitor, "Turn off: a broken link", "/emails/turn-off?token=nothing");
        await Get(visitor, "Turn off: ask", turnOff);
        await Post(visitor, "Turn off: done", turnOff, "/emails/turn-off", new() { ["_handler"] = "turn-off-emails", ["Input.Token"] = token });

        // Signed in, Greek chosen.
        (HttpClient anna, _) = await GreekNewcomerAsync();
        await Get(anna, "My account", "/account/profile");
        await Post(anna, "My account: details refused", "/account/profile", "/account/profile",
            new() { ["_handler"] = "profile", ["Profile.FirstName"] = "", ["Profile.LastName"] = "", ["Profile.PhoneNumber"] = "x" });
        await Post(anna, "My account: password refused", "/account/profile", "/account/profile",
            new() { ["_handler"] = "password", ["Password.CurrentPassword"] = "Wrong!2026", ["Password.NewPassword"] = "abc", ["Password.ConfirmPassword"] = "abc" });
        await Post(anna, "My account: emails saved", "/account/profile", "/account/profile",
            new() { ["_handler"] = "emails", ["Emails.Receive"] = nameof(NotificationKind.PaymentReceived) });
        await Post(anna, "My account: details saved", "/account/profile", "/account/profile",
            new() { ["_handler"] = "profile", ["Profile.FirstName"] = "Anna", ["Profile.LastName"] = "Tester", ["Profile.PhoneNumber"] = "+30 690 000 0000" });
        await Get(anna, "Join", "/join");
        await Post(anna, "Join refused", "/join", "/join", new() { ["Input.InviteCode"] = "NOSUCH99", ["Input.Role"] = "" });
        await Get(anna, "Join by link", "/join/ATHENS26");
        await Get(anna, "Join by a broken link", "/join/NOSUCH99");
        await Get(anna, "Register an organisation", "/organizations/request");
        await Post(anna, "Register an organisation refused", "/organizations/request", "/organizations/request",
            new() { ["Input.Name"] = "", ["Input.Type"] = "", ["Input.ContactEmail"] = "nope", ["Input.ContactPhone"] = "x" });

        var problems = pages
            .Select(p => (p.What, Lang: Regex.Match(p.Html, "<html lang=\"([^\"]*)\"").Groups[1].Value, Words: EnglishWords(p.Html)))
            .Where(p => p.Lang != "el-GR" || p.Words.Count > 0)
            .Select(p => $"{p.What} ({p.Lang}): {string.Join(", ", p.Words)}")
            .ToList();
        Assert.True(problems.Count == 0, "English left on Greek pages:\n" + string.Join("\n", problems));
        Assert.Equal(32, pages.Count);
    }

    // What a reader sees or hears: the text between tags, and the attributes read out or shown (aria-label, title,
    // placeholder, data-confirm, alt); not scripts, styles, comments (Blazor's markers) or hidden values.
    // typed: more of what people typed, shown as typed in every language (step 3: the demo schools' courses, rooms, …).
    // Text marked lang="en" is English on purpose (the bell's notices written in English: the demo's, from before Greek step 6).
    internal static List<string> EnglishWords(string html, IEnumerable<string>? typed = null)
    {
        html = Regex.Replace(html, "<!--.*?-->", " ", RegexOptions.Singleline);
        html = Regex.Replace(html, @"<(\w+)\b[^>]*\slang=""en""[^>]*>.*?</\1>", " ", RegexOptions.Singleline);
        // Words split by markup but read as one: an address broken for wrapping (EmailText's <wbr />), the logo's
        // two-coloured "Secretari" + "Art".
        html = Regex.Replace(html, @"<wbr\s*/?>|</span><span class=""brand-art"">", "");
        html = Regex.Replace(html, @"<(script|style|template)\b.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        IEnumerable<string> attributes = Regex.Matches(html, @"\s(?:aria-label|title|placeholder|data-confirm|alt)=""([^""]*)""")
            .Select(m => m.Groups[1].Value);
        string text = WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ") + " " + string.Join(" ", attributes));
        // Addresses aren't words.
        text = Regex.Replace(text, @"\S+@\S+|https?://\S+", " ");
        // Whole words only: "Admin" allowed inside a name mustn't hide an "Admin" badge, nor "Acting" a stray "Actings".
        foreach (string allowed in Allowed.Concat(typed ?? []).OrderByDescending(a => a.Length))
        {
            text = Regex.Replace(text, $@"(?<!\p{{L}}){Regex.Escape(allowed)}(?!\p{{L}})", " ");
        }
        // Two letters or more: "A–Z" and "a–z" in the password rules are the letters themselves.
        return Regex.Matches(text, @"(?<![\p{L}\p{N}])[A-Za-z]{2,}(?![\p{L}\p{N}])").Select(m => m.Value).Distinct().ToList();
    }

    [Fact]
    public void TheCheck_FindsEnglish()
    {
        Assert.Equal(["Sign", "in"], EnglishWords("<html><body><h1>Sign in</h1><!--Blazor:{\"x\":\"English\"}--></body></html>"));
        Assert.Equal(["Close"], EnglishWords("<button aria-label=\"Close\">×</button><input type=\"hidden\" value=\"Hidden\" />"));
        Assert.Empty(EnglishWords("<p>Γράψτε το email σας, π.χ. name@example.com (A–Z). Ελληνικά | English · SecretariArt</p>"));
        // Step 3: text marked English on purpose (a stored notice), and what a school typed, aren't forgotten words.
        Assert.Empty(EnglishWords("<li><span class=\"notification-text\" lang=\"en\">Your class moved.</span> 8 Δεκ</li>"));
        Assert.Equal(["Monday"], EnglishWords("<p>Acting I · Studio 1 · Monday</p>", ["Acting I", "Studio 1"]));
    }

    // ---- Register answers the same in both languages ----

    [Theory]
    [InlineData("el-GR", "Ελέγξτε το email σας", "Στείλαμε έναν σύνδεσμο")]
    [InlineData("en-GB", "Check your email", "We've sent a link to")]
    public async Task Register_ANewAndATakenAddress_AnswerTheSame_InEachLanguage(string culture, string heading, string sent)
    {
        string taken = await factory.CreateBrowser().RegisterNewUserAsync("Same");
        string fresh = $"same.{Guid.NewGuid():N}@test.example";

        HttpResponseMessage forTaken = await EmailConfirmationTests.RegisterAsync(Browser(culture), taken, "Someone");
        HttpResponseMessage forFresh = await EmailConfirmationTests.RegisterAsync(Browser(culture), fresh, "Someone");

        Assert.Equal(forFresh.StatusCode, forTaken.StatusCode);
        string page = await forTaken.Content.ReadAsStringAsync();
        Assert.Equal(EmailConfirmationTests.Normalise(await forFresh.Content.ReadAsStringAsync()), EmailConfirmationTests.Normalise(page));
        Assert.Contains($"<html lang=\"{culture}\"", page);
        Assert.Contains(heading, WebUtility.HtmlDecode(page));
        Assert.Contains(sent, WebUtility.HtmlDecode(page));

        // Each gets its own email: the new address in the page's language, the taken one in its account's (English,
        // registered on an English page), worked out after the answer.
        await factory.AccountEmailsSentAsync();
        Assert.Contains($"<html lang=\"{culture}\"", Assert.Single(factory.Emails.To(fresh)).HtmlBody);
        Assert.Contains("<html lang=\"en-GB\"", Assert.Single(factory.Emails.To(taken)).HtmlBody);
    }

    private HttpClient Browser(string culture)
    {
        HttpClient browser = factory.CreateBrowser();
        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
        return browser;
    }

    private static Dictionary<string, string> RegisterFields(string email) => new()
    {
        ["Input.FirstName"] = "Anna", ["Input.LastName"] = "Tester", ["Input.Email"] = email, ["Input.PhoneNumber"] = "+30 690 000 0000",
        ["Input.Password"] = DbInitializer.DemoPassword, ["Input.ConfirmPassword"] = DbInitializer.DemoPassword,
    };

    // ---- The account emails in Greek ----

    // Registered on a Greek page: the confirmation email is Greek (both parts, "Γεια σας," with no name), its link opens
    // the Greek confirm page, and the account keeps Greek as its language.
    [Fact]
    public async Task Register_OnAGreekPage_SendsAGreekConfirmation_AndTheFlowStaysGreek()
    {
        string email = $"greek.{Guid.NewGuid():N}@test.example";
        HttpClient browser = Greek();
        await EmailConfirmationTests.RegisterAsync(browser, email, "Anna");
        await factory.AccountEmailsSentAsync();

        EmailMessage message = Assert.Single(factory.Emails.To(email));
        Assert.Equal("Επιβεβαιώστε τη διεύθυνση email σας για το SecretariArt", message.Subject);
        Assert.StartsWith("Γεια σας,\n\nΣας ευχαριστούμε που δημιουργήσατε λογαριασμό στο SecretariArt.", message.Body);
        Assert.Contains("Στάλθηκε από το SecretariArt.", message.Body);
        Assert.Contains("<html lang=\"el-GR\">", message.HtmlBody);
        Assert.Contains("Επιβεβαίωση της διεύθυνσης email μου", message.HtmlBody);
        Assert.Contains("Ή ανοίξτε αυτή τη διεύθυνση:", message.HtmlBody);
        Assert.DoesNotContain("Anna", message.Body);
        Assert.Equal(Languages.Greek, factory.Query(db => db.Users.Single(u => u.Email == email).Language));

        string link = BrowserExtensions.ConfirmationLink(message);
        Assert.Contains("Επιβεβαίωση της διεύθυνσης email", WebUtility.HtmlDecode(await browser.GetStringAsync(link)));
        string signIn = WebUtility.HtmlDecode(await (await browser.ConfirmAsync(link)).Content.ReadAsStringAsync());
        Assert.Contains("Η διεύθυνση email σας επιβεβαιώθηκε. Συνδεθείτε για να ξεκινήσετε.", signIn);
        Assert.Contains("Καλώς ήρθατε ξανά", signIn);
    }

    // The account's language decides an email to an existing account (owner, step 2 review); the page's only when the
    // account has none. Every case leaves after the page's answer, which stays the same.
    private void SetLanguage(string email, string? language) =>
        factory.Query(db => db.Users.Where(u => u.Email == email)
            .ExecuteUpdate(set => set.SetProperty(u => u.Language, language)));

    // A taken address, asked from a Greek page: an English account gets English; one with no language gets Greek,
    // with no name (Q5 A), for a confirmed account and for one never confirmed.
    [Fact]
    public async Task Register_ATakenAddress_UsesTheAccountsLanguage_ElseThePages()
    {
        string english = await factory.CreateBrowser().RegisterNewUserAsync("Same");
        string none = await factory.CreateBrowser().RegisterNewUserAsync("Same");
        SetLanguage(none, null);
        string waiting = $"waiting.{Guid.NewGuid():N}@test.example";
        await EmailConfirmationTests.RegisterAsync(factory.CreateBrowser(), waiting, "Waiting");
        await factory.AccountEmailsSentAsync();
        factory.Emails.Remove(Assert.Single(factory.Emails.To(waiting)));
        SetLanguage(waiting, null);

        await EmailConfirmationTests.RegisterAsync(Greek(), english, "Someone");
        await EmailConfirmationTests.RegisterAsync(Greek(), none, "Someone");
        await EmailConfirmationTests.RegisterAsync(Greek(), waiting, "Someone");
        await factory.AccountEmailsSentAsync();

        EmailMessage inEnglish = Assert.Single(factory.Emails.To(english));
        Assert.Equal("You already have a SecretariArt account", inEnglish.Subject);
        Assert.StartsWith("Hello Same,", inEnglish.Body);

        EmailMessage already = Assert.Single(factory.Emails.To(none));
        Assert.Equal("Έχετε ήδη λογαριασμό στο SecretariArt", already.Subject);
        Assert.StartsWith("Γεια σας,\n\n", already.Body);
        Assert.DoesNotContain("Same", already.Body);
        Assert.Contains("Για να συνδεθείτε με τον κωδικό πρόσβασης που είχατε επιλέξει", already.Body);
        Assert.Contains("<html lang=\"el-GR\">", already.HtmlBody);

        EmailMessage notYet = Assert.Single(factory.Emails.To(waiting));
        Assert.Equal("Έχετε ήδη λογαριασμό στο SecretariArt", notYet.Subject);
        Assert.Contains("η διεύθυνση δεν επιβεβαιώθηκε ποτέ", notYet.Body);
        Assert.Contains("Επιλογή κωδικού πρόσβασης", notYet.HtmlBody);
        // Asking on a Greek page doesn't change an account's own language.
        Assert.Equal(Languages.English, factory.Query(db => db.Users.Single(u => u.Email == english).Language));
    }

    // Forgot password from a Greek page: an English account's reset email is English; an account with no language
    // gets Greek, its link opening the Greek page.
    [Fact]
    public async Task ForgotPassword_UsesTheAccountsLanguage_ElseThePages()
    {
        string english = await factory.CreateBrowser().RegisterNewUserAsync("Anna");
        string none = await factory.CreateBrowser().RegisterNewUserAsync("Anna");
        SetLanguage(none, null);

        HttpClient browser = Greek();
        string sent = WebUtility.HtmlDecode(await (await browser.SubmitFormAsync("/account/forgot-password", "/account/forgot-password",
            new() { ["Input.Email"] = none })).Content.ReadAsStringAsync());
        await browser.SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = english });
        await factory.AccountEmailsSentAsync();

        Assert.Contains("αντιστοιχεί σε λογαριασμό, στείλαμε εκεί έναν σύνδεσμο", sent);
        Assert.Equal("Reset your SecretariArt password", Assert.Single(factory.Emails.To(english)).Subject);
        EmailMessage reset = Assert.Single(factory.Emails.To(none));
        Assert.Equal("Επαναφορά του κωδικού πρόσβασης στο SecretariArt", reset.Subject);
        // Confirmed, but Greek has no name in its greeting.
        Assert.StartsWith("Γεια σας,\n\n", reset.Body);
        string link = new Uri(Regex.Match(reset.Body, @"http\S+/account/reset-password\S+").Value).PathAndQuery;
        Assert.Contains("Επιλογή νέου κωδικού πρόσβασης", WebUtility.HtmlDecode(await browser.GetStringAsync(link)));
    }

    // ---- Refused forms in Greek ----

    // Every account form posted empty and wrong from a Greek page: Greek messages under their fields, linked to them
    // (aria-describedby), and none of .NET's or Identity's English.
    [Fact]
    public async Task RefusedForms_SpeakGreek_UnderTheirFields()
    {
        HttpClient visitor = Greek();
        string page = await (await visitor.SubmitFormAsync("/account/register", "/account/register", new()
        {
            ["Input.FirstName"] = "", ["Input.LastName"] = new string('x', 101), ["Input.Email"] = "nope", ["Input.PhoneNumber"] = "12",
            ["Input.Password"] = "abc", ["Input.ConfirmPassword"] = "abd",
        })).Content.ReadAsStringAsync();
        AssertErrorsLinked(page, new Dictionary<string, string>
        {
            ["first-name"] = "Γράψτε το όνομά σας.",
            ["last-name"] = "Χρησιμοποιήστε έως 100 χαρακτήρες.",
            ["email"] = "Γράψτε μια έγκυρη διεύθυνση email, π.χ. name@example.com.",
            ["phone"] = "Γράψτε έναν αριθμό τηλεφώνου με 7 έως 20 ψηφία, π.χ. +30 690 123 4567.",
            ["password"] = "Ο κωδικός πρόσβασης πρέπει να έχει τουλάχιστον 8 χαρακτήρες, ένα κεφαλαίο λατινικό γράμμα (A–Z) και έναν αριθμό.",
            ["confirm-password"] = "Οι κωδικοί πρόσβασης δεν ταιριάζουν.",
        });

        page = await (await visitor.SubmitFormAsync("/account/login", "/account/login", new() { ["Input.Email"] = "", ["Input.Password"] = "" }))
            .Content.ReadAsStringAsync();
        AssertErrorsLinked(page, new Dictionary<string, string>
        {
            ["email"] = "Γράψτε τη διεύθυνση email σας.", ["password"] = "Γράψτε τον κωδικό πρόσβασής σας.",
        });
        page = await (await visitor.SubmitFormAsync("/account/login", "/account/login",
            new() { ["Input.Email"] = $"nobody.{Guid.NewGuid():N}@test.example", ["Input.Password"] = "Wrong!2026" })).Content.ReadAsStringAsync();
        AssertFormAlert(page, "Λάθος email ή κωδικός πρόσβασης.");

        page = await (await visitor.SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = "" }))
            .Content.ReadAsStringAsync();
        AssertErrorsLinked(page, new Dictionary<string, string> { ["email"] = "Γράψτε τη διεύθυνση email σας." });

        (HttpClient anna, _) = await GreekNewcomerAsync();
        page = await (await anna.SubmitFormAsync("/account/profile", "/account/profile", new()
        {
            ["_handler"] = "password", ["Password.CurrentPassword"] = "Wrong!2026", ["Password.NewPassword"] = "Brand!New2026",
            ["Password.ConfirmPassword"] = "Brand!New2026",
        })).Content.ReadAsStringAsync();
        // Identity's refusal, in Greek, under its field.
        AssertErrorsLinked(page, new Dictionary<string, string> { ["Password_CurrentPassword"] = "Αυτός δεν είναι ο τρέχων κωδικός πρόσβασής σας." });

        page = await (await anna.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "NOSUCH99", ["Input.Role"] = "" }))
            .Content.ReadAsStringAsync();
        // The role's radios name their message (they have no ids of their own).
        AssertErrorsLinked(page, "Επιλέξτε ρόλο: «Σπουδαστής» ή «Εκπαιδευτικός».");
        // A service's refusal under its field: the code that matches nothing.
        page = await (await anna.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "NOSUCH99", ["Input.Role"] = nameof(MembershipRole.Student) }))
            .Content.ReadAsStringAsync();
        AssertErrorsLinked(page, new Dictionary<string, string>
        {
            ["invite-code"] = "Αυτός ο κωδικός πρόσκλησης δεν αντιστοιχεί σε κανέναν οργανισμό.",
        });

        page = await (await anna.SubmitFormAsync("/organizations/request", "/organizations/request", new()
        {
            ["Input.Name"] = "Athens Drama School", ["Input.Type"] = nameof(OrganizationType.Atelier), ["Input.City"] = "Βόλος",
            ["Input.ContactEmail"] = "office@plain.example",
        })).Content.ReadAsStringAsync();
        AssertErrorsLinked(page, new Dictionary<string, string> { ["name"] = "Υπάρχει ήδη οργανισμός με αυτό το όνομα ή περιμένει έγκριση." });
    }
}
