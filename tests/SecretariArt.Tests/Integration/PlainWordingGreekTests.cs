using System.Net;
using System.Text.RegularExpressions;
using SecretariArt.Models;

namespace SecretariArt.Tests.Integration;

// Greek step 2: the account forms (Register, Sign in, the password pages, My account, send the link again, register an
// organisation, join) posted empty and wrong from a Greek page: none of .NET's or Identity's wording, and every field
// the model checks says why in Greek, under itself, linked to it (aria-describedby). Step 4 adds the school's set-up
// forms (rules, classrooms, courses, groups, bundles, rejecting a join request, settings); step 5 the timetable and
// payment forms and the platform admin's reject form.
public partial class PlainWordingTests
{
    [Fact]
    public async Task EveryRefusedSetUpForm_SpeaksOurGreek()
    {
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        int course = factory.Query(db => db.Courses.Where(c => c.OrganizationId == athens).OrderBy(c => c.Id).Select(c => c.Id).First());
        string admin = $"/admin/{athens}";
        // Someone of our own asking to join Athens: the admin's reject form (the demo's pending ones may be decided).
        HttpClient newcomer = factory.CreateBrowser();
        string email = await newcomer.RegisterNewUserAsync("Plaingreek");
        await newcomer.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student) });
        int membership = factory.Query(db => db.Memberships.Single(m => m.User!.Email == email && m.OrganizationId == athens).Id);

        Func<Task<string>> At(string url) => () => Task.FromResult(url);
        Form[] forms =
        [
            new("Rules", Eleni, At($"{admin}/rules"), "rules", [("Input.Days", Kind.Options), ("Input.DayStarts", Kind.Time), ("Input.DayEnds", Kind.Time),
                ("Input.SlotMinutes", Kind.Option), ("Input.MinSessionMinutes", Kind.WholeNumber), ("Input.MaxSessionMinutes", Kind.WholeNumber),
                ("Input.MinSessionsPerWeek", Kind.WholeNumber), ("Input.MaxSessionsPerWeek", Kind.WholeNumber),
                ("Input.BreakBetweenSessionsMinutes", Kind.WholeNumber), ("Input.MaxTeachingHoursPerDay", Kind.WholeNumber),
                ("Input.TermStarts", Kind.Date), ("Input.TermEnds", Kind.Date)]),
            new("Classroom", Eleni, At($"{admin}/classrooms/new"), "classroom", [("Input.Name", Kind.Text), ("Input.Capacity", Kind.WholeNumber),
                ("Input.Floor", Kind.Option), ("Input.Features", Kind.Options), ("Input.Notes", Kind.Text)]),
            new("Course", Eleni, At($"{admin}/courses/new"), "course", [("Input.Name", Kind.Text), ("Input.Description", Kind.Text),
                ("Input.SessionMinutes", Kind.WholeNumber), ("Input.SessionsPerWeek", Kind.WholeNumber)]),
            new("Group", Eleni, At($"{admin}/courses/{course}/groups/new"), "group", [("Input.Name", Kind.Text), ("Input.Capacity", Kind.WholeNumber),
                ("Input.TeacherId", Kind.Unchecked)]),
            new("Bundle", Eleni, At($"{admin}/bundles/new"), "bundle", [("Input.Name", Kind.Text), ("Input.Description", Kind.Text),
                ("Input.CourseIds", Kind.Options)]),
            new("Reject a member", Eleni, At($"{admin}/members/{membership}/reject"), "reject", [("Input.Reason", Kind.Text)]),
            new("Settings", Eleni, At($"{admin}/settings"), "organization-settings", [("Input.OfficeEmail", Kind.Email)]),
        ];

        // Ελληνικά pressed on Sign in (Eleni chose English, demo, Greek step 8), and put back afterwards.
        using IDisposable _ = factory.KeepingLanguages();
        HttpClient eleni = GreekVisitor();
        await eleni.SignInReadingAsync(Eleni, Languages.Greek);
        foreach (Form form in forms)
        {
            string url = await form.Page();
            string get = await eleni.GetStringAsync(url);
            Assert.Contains("<html lang=\"el-GR\"", get);
            AssertPlain(form.Name + " (the page)", get);
            foreach (bool empty in new[] { true, false })
            {
                // The office email is optional: empty is a save, so only its wrong value is posted.
                if (empty && form.Name == "Settings")
                {
                    continue;
                }
                var fields = form.Fields.Select(f => new KeyValuePair<string, string>(f.Field, empty ? "" : Wrong(f.Kind))).ToList();
                fields.Add(new("_handler", form.Handler!));
                HttpResponseMessage response = await eleni.SubmitFormPairsAsync(url, url, fields);
                string page = await response.Content.ReadAsStringAsync();
                string what = $"{form.Name} ({(empty ? "empty" : "wrong")})";
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{what}: {response.StatusCode}");
                Assert.True(page.Contains("invalid-feedback") || page.Contains("form-alert"), $"{what} wasn't refused.");
                Assert.Contains("<html lang=\"el-GR\"", page);
                AssertPlain(what, page);
                AssertEachFieldSaysWhyInGreek(what, form, page);
                if (page.Contains("aria-invalid=\"true\""))
                {
                    FieldErrorAssertions.AssertErrorsLinked(page);
                }
            }
        }
    }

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

    // Greek step 5: the timetable and payment forms, and the platform admin's reject form, posted empty and wrong from a
    // Greek page.
    [Fact]
    public async Task EveryRefusedTimetableAndPaymentForm_SpeaksOurGreek()
    {
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        string giorgos = factory.Query(db => db.Users.Single(u => u.Email == "giorgos@demo.secretariart.app").Id);
        int session = factory.Query(db => db.ClassSessions.Where(s => s.OrganizationId == athens).OrderBy(s => s.Id).Select(s => s.Id).First());
        int firstPriced = factory.Query(db => db.Courses.Where(c => c.OrganizationId == athens).OrderBy(c => c.Name).Select(c => c.Id).First());
        string admin = $"/admin/{athens}";
        // An organisation request of our own, for the platform's reject form (the demo's may have been decided).
        HttpClient newcomer = factory.CreateBrowser();
        await newcomer.RegisterNewUserAsync("Plainorg");
        string orgName = $"Greek Plain {Guid.NewGuid():N}"[..24];
        await newcomer.SubmitFormAsync("/organizations/request", "/organizations/request", new()
        {
            ["Input.Name"] = orgName, ["Input.Type"] = nameof(OrganizationType.DanceSchool), ["Input.City"] = "Volos", ["Input.ContactEmail"] = "office@plain.example",
        });
        int request = factory.Query(db => db.Organizations.Single(o => o.Name == orgName).Id);

        Func<Task<string>> At(string url) => () => Task.FromResult(url);
        Form[] forms =
        [
            new("Add a class", Eleni, At($"{admin}/schedule"), "add-class", [("Input.GroupId", Kind.Option), ("Input.Day", Kind.Option),
                ("Input.Starts", Kind.Time), ("Input.ClassroomId", Kind.Option)]),
            new("Move a class", Eleni, At($"{admin}/schedule/{session}/edit"), "move", [("Input.Day", Kind.Option), ("Input.Starts", Kind.Time),
                ("Input.ClassroomId", Kind.Option)]),
            new("Payment settings", Eleni, At($"{admin}/payments/settings"), "settings", [("Input.DueDay", Kind.WholeNumber),
                ("Input.ReminderDays", Kind.WholeNumber), ("Input.CancelHours", Kind.WholeNumber)]),
            new("Named discount", Eleni, At($"{admin}/payments/settings"), "discount", [("NewDiscount.Name", Kind.Text), ("NewDiscount.Percent", Kind.Unchecked)]),
            new("Give a discount", Eleni, At($"{admin}/payments/students/{giorgos}"), "discount", [("GiveDiscount.Kind", Kind.Unchecked),
                ("GiveDiscount.Percent", Kind.Unchecked), ("GiveDiscount.Reason", Kind.Text), ("GiveDiscount.Scope", Kind.Unchecked)]),
            new("Add a charge", Eleni, At($"{admin}/payments/students/{giorgos}"), "charge", [("NewCharge.Description", Kind.Text),
                ("NewCharge.Amount", Kind.Unchecked), ("NewCharge.DueOn", Kind.Date)]),
            new("Prices", Eleni, At($"{admin}/payments/prices"), "prices", [("Input.Courses[0].Pricing", Kind.Option),
                ("Input.Courses[0].Price", Kind.Unchecked)], new() { ["Input.Courses[0].Id"] = firstPriced.ToString() }),
            new("Reject an organisation", Platform, At($"/platform/organizations/{request}/reject"), "reject", [("Input.Reason", Kind.Text)]),
        ];

        using IDisposable _ = factory.KeepingLanguages();
        var browsers = new Dictionary<string, HttpClient>();
        foreach (Form form in forms)
        {
            if (!browsers.TryGetValue(form.User!, out HttpClient? browser))
            {
                browsers[form.User!] = browser = GreekVisitor();
                await browser.SignInReadingAsync(form.User!, Languages.Greek);
            }
            string url = await form.Page();
            string get = await browser.GetStringAsync(url);
            Assert.Contains("<html lang=\"el-GR\"", get);
            AssertPlain(form.Name + " (the page)", get);
            foreach (bool empty in new[] { true, false })
            {
                var fields = form.Fields.Select(f => new KeyValuePair<string, string>(f.Field, empty ? "" : Wrong(f.Kind)))
                    .Concat(form.Fixed ?? []).ToList();
                fields.Add(new("_handler", form.Handler!));
                HttpResponseMessage response = await browser.SubmitFormPairsAsync(url, url, fields);
                string page = await response.Content.ReadAsStringAsync();
                string what = $"{form.Name} ({(empty ? "empty" : "wrong")})";
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{what}: {response.StatusCode}");
                Assert.True(page.Contains("invalid-feedback") || page.Contains("form-alert"), $"{what} wasn't refused.");
                Assert.Contains("<html lang=\"el-GR\"", page);
                AssertPlain(what, page);
                AssertEachFieldSaysWhyInGreek(what, form, page);
                if (page.Contains("aria-invalid=\"true\""))
                {
                    FieldErrorAssertions.AssertErrorsLinked(page);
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
