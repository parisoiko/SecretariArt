using System.Net;
using System.Text.RegularExpressions;
using SecretariArt.Models;

namespace SecretariArt.Tests.Integration;

// Greek step 2: the account forms (Register, Sign in, the password pages, My account, send the link again, register an
// organisation, join) posted empty and wrong from a Greek page: none of .NET's or Identity's wording, and every field
// the model checks says why in Greek, under itself, linked to it (aria-describedby). The admin forms follow in steps 4
// and 5.
public partial class PlainWordingTests
{
    [Fact]
    public async Task EveryRefusedAccountForm_SpeaksOurGreek()
    {
        HttpClient newcomer = factory.CreateBrowser();
        string email = await newcomer.RegisterNewUserAsync("Plainwords");
        await newcomer.SubmitFormAsync("/account/profile", "/language", new() { ["language"] = Languages.Greek, ["returnUrl"] = "/account/profile" });
        await factory.CreateBrowser().SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = email });
        await factory.AccountEmailsSentAsync();
        string resetLink = new Uri(Regex.Match(factory.Emails.To(email).Last().Body, @"http\S+/account/reset-password\S+").Value).PathAndQuery;

        Func<Task<string>> At(string url) => () => Task.FromResult(url);
        Form[] forms =
        [
            new("Register", null, At("/account/register"), null, [("Input.FirstName", Kind.Text), ("Input.LastName", Kind.Text), ("Input.Email", Kind.Email),
                ("Input.PhoneNumber", Kind.Text), ("Input.Password", Kind.Password), ("Input.ConfirmPassword", Kind.Confirm)]),
            new("Sign in", null, At("/account/login"), null, [("Input.Email", Kind.Email), ("Input.Password", Kind.Unchecked)]),
            new("Forgot password", null, At("/account/forgot-password"), null, [("Input.Email", Kind.Email)]),
            new("Send the link again", null, At("/account/resend-confirmation"), null, [("Input.Email", Kind.Email)]),
            new("Reset password", null, At(resetLink), null, [("Input.Email", Kind.Text), ("Input.Code", Kind.Text), ("Input.Password", Kind.Password),
                ("Input.ConfirmPassword", Kind.Confirm)]),
            new("My account: details", "new", At("/account/profile"), "profile", [("Profile.FirstName", Kind.Text), ("Profile.LastName", Kind.Text),
                ("Profile.PhoneNumber", Kind.Text)]),
            new("My account: password", "new", At("/account/profile"), "password", [("Password.CurrentPassword", Kind.Unchecked),
                ("Password.NewPassword", Kind.Password), ("Password.ConfirmPassword", Kind.Confirm)]),
            new("Request an organisation", "new", At("/organizations/request"), null, [("Input.Name", Kind.Text), ("Input.Type", Kind.Option),
                ("Input.City", Kind.Text), ("Input.ContactEmail", Kind.Email), ("Input.ContactPhone", Kind.Text)]),
            new("Join", "new", At("/join"), null, [("Input.InviteCode", Kind.Text), ("Input.Role", Kind.Option)]),
        ];

        foreach (Form form in forms)
        {
            HttpClient browser = form.User == null ? GreekVisitor() : newcomer;
            string url = await form.Page();
            string get = await browser.GetStringAsync(url);
            Assert.Contains("<html lang=\"el-GR\"", get);
            AssertPlain(form.Name + " (the page)", get);
            foreach (bool empty in new[] { true, false })
            {
                var fields = form.Fields.Select(f => new KeyValuePair<string, string>(f.Field, empty ? "" : Wrong(f.Kind))).ToList();
                if (form.Handler != null)
                {
                    fields.Add(new("_handler", form.Handler));
                }
                HttpResponseMessage response = await browser.SubmitFormPairsAsync(url, url, fields);
                string page = await response.Content.ReadAsStringAsync();
                string what = $"{form.Name} ({(empty ? "empty" : "wrong")})";
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{what}: {response.StatusCode}");
                Assert.True(page.Contains("invalid-feedback") || page.Contains("form-alert"), $"{what} wasn't refused.");
                AssertPlain(what, page);
                AssertEachFieldSaysWhyInGreek(what, form, page);
                // Each field marked invalid names its message, which holds text (the reset page's hidden fields speak
                // in the alert instead, so they're left out).
                string shown = Regex.Replace(page, @"<input type=""hidden""[^>]*>", "");
                if (shown.Contains("aria-invalid=\"true\""))
                {
                    FieldErrorAssertions.AssertErrorsLinked(shown);
                }
            }
        }
    }

    private HttpClient GreekVisitor()
    {
        HttpClient browser = factory.CreateBrowser();
        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd("el-GR");
        return browser;
    }

    // Every message under a field (and the form's alert) is Greek: it has Greek letters and no English word left,
    // apart from the example address.
    private static void AssertEachFieldSaysWhyInGreek(string what, Form form, string html)
    {
        // Everything wrong: every field the model checks speaks (an optional one left empty has nothing to say).
        if (what.EndsWith("(wrong)"))
        {
            AssertEachFieldSaysWhy(form, html);
        }
        foreach (Match message in Regex.Matches(html, @"<div (?:id=""[^""]+"" )?class=""(?:invalid-feedback[^""]*|alert alert-danger form-alert[^""]*)""[^>]*>([^<]+)</div>"))
        {
            string text = WebUtility.HtmlDecode(message.Groups[1].Value).Trim();
            Assert.True(Regex.IsMatch(text, @"\p{IsGreek}"), $"{what}: \"{text}\" isn't Greek.");
            Assert.Empty(GreekAccountPagesTests.EnglishWords($"<p>{WebUtility.HtmlEncode(text)}</p>"));
        }
    }
}
