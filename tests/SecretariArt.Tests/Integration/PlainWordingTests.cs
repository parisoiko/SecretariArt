using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Integration;

// Milestone 8 (b): a refused form speaks our plain British English, never .NET's or Identity's defaults ("The First name
// field is required.", "The field Password must be a string with a minimum length of 8…", "Passwords must have at least
// one digit", "The value '1.5' is not valid for 'Capacity'."). Every form is posted twice, once empty and once with
// everything wrong (too long, unreadable numbers, dates and times, made-up options, a weak password), and the whole
// page that comes back is searched for the framework's phrases.
[Collection(IntegrationTests.Name)]
public partial class PlainWordingTests(SecretariArtFactory factory)
{
    private const string Eleni = "eleni@demo.secretariart.app";
    private const string Platform = "platform@demo.secretariart.app";

    // What .NET's DataAnnotations, Blazor's form mapping and inputs, and Identity say by default.
    // Regular expressions (case-sensitive): "The field X …" as DataAnnotations starts, not "the field" in our own text.
    private static readonly string[] DefaultPhrases =
    [
        "The field [A-Z]", "field is required", "must be a string", "is not valid", "is invalid", "must be a number",
        "must be a date", "must be between", "minimum length", "maximum length", "e-mail", "Passwords must",
        "is already taken", "The value '", "The value &#x27;", "Incorrect password", "Invalid token", "Optimistic concurrency",
        "An unknown failure",
    ];

    // Unchecked: a field the model doesn't check (the service does, once the rest is right), so it has nothing to say
    // while other fields are wrong. Confirm: a password that doesn't match the one above it.
    private enum Kind { Text, Email, Password, Confirm, WholeNumber, Date, Time, Option, Options, Unchecked }

    private sealed record Form(string Name, string? User, Func<Task<string>> Page, string? Handler, (string Field, Kind Kind)[] Fields,
        Dictionary<string, string>? Fixed = null);

    [Fact]
    public async Task EveryRefusedForm_SpeaksOurWords()
    {
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        int course = factory.Query(db => db.Courses.Where(c => c.OrganizationId == athens).OrderBy(c => c.Id).Select(c => c.Id).First());
        string giorgos = factory.Query(db => db.Users.Single(u => u.Email == "giorgos@demo.secretariart.app").Id);
        string admin = $"/admin/{athens}";
        // Prices posts by row: the course shown first (by name), so the posted row is row 0 on the page that comes back.
        int firstPriced = factory.Query(db => db.Courses.Where(c => c.OrganizationId == athens).OrderBy(c => c.Name).Select(c => c.Id).First());

        // Someone of our own to reset a password for, ask to join Athens (pending: the admin's reject form) and ask for an
        // organisation (pending: the platform's reject form). The demo's pending ones may have been decided by other tests.
        HttpClient newcomer = factory.CreateBrowser();
        string email = await newcomer.RegisterNewUserAsync("Plainwords");
        await newcomer.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student) });
        string orgName = $"Plain Words {Guid.NewGuid():N}"[..24];
        await newcomer.SubmitFormAsync("/organizations/request", "/organizations/request", new()
        {
            ["Input.Name"] = orgName, ["Input.Type"] = nameof(OrganizationType.DanceSchool), ["Input.City"] = "Volos", ["Input.ContactEmail"] = "office@plain.example",
        });
        string newcomerId = factory.Query(db => db.Users.Single(u => u.Email == email).Id);
        int membership = factory.Query(db => db.Memberships.Single(m => m.UserId == newcomerId && m.OrganizationId == athens).Id);
        int request = factory.Query(db => db.Organizations.Single(o => o.Name == orgName).Id);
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
            new("Reset password", null, At(resetLink), null, [("Input.Email", Kind.Text), ("Input.Code", Kind.Text), ("Input.Password", Kind.Password),
                ("Input.ConfirmPassword", Kind.Confirm)]),
            new("My account: details", "new", At("/account/profile"), "profile", [("Profile.FirstName", Kind.Text), ("Profile.LastName", Kind.Text),
                ("Profile.PhoneNumber", Kind.Text)]),
            new("My account: password", "new", At("/account/profile"), "password", [("Password.CurrentPassword", Kind.Unchecked),
                ("Password.NewPassword", Kind.Password), ("Password.ConfirmPassword", Kind.Confirm)]),
            new("Request an organisation", "new", At("/organizations/request"), null, [("Input.Name", Kind.Text), ("Input.Type", Kind.Option),
                ("Input.City", Kind.Text), ("Input.ContactEmail", Kind.Email), ("Input.ContactPhone", Kind.Text)]),
            new("Join", "new", At("/join"), null, [("Input.InviteCode", Kind.Text), ("Input.Role", Kind.Option)]),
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
            new("Add a class", Eleni, At($"{admin}/schedule"), "add-class", [("Input.GroupId", Kind.Option), ("Input.Day", Kind.Option),
                ("Input.Starts", Kind.Time), ("Input.ClassroomId", Kind.Option)]),
            new("Payment settings", Eleni, At($"{admin}/payments/settings"), "settings", [("Input.DueDay", Kind.WholeNumber),
                ("Input.ReminderDays", Kind.WholeNumber), ("Input.CancelHours", Kind.WholeNumber)]),
            new("Named discount", Eleni, At($"{admin}/payments/settings"), "discount", [("NewDiscount.Name", Kind.Text), ("NewDiscount.Percent", Kind.Unchecked)]),
            new("Give a discount", Eleni, At($"{admin}/payments/students/{giorgos}"), "discount", [("GiveDiscount.Kind", Kind.Unchecked),
                ("GiveDiscount.Percent", Kind.Unchecked), ("GiveDiscount.Reason", Kind.Text), ("GiveDiscount.Scope", Kind.Unchecked)]),
            new("Add a charge", Eleni, At($"{admin}/payments/students/{giorgos}"), "charge", [("NewCharge.Description", Kind.Text),
                ("NewCharge.Amount", Kind.Unchecked), ("NewCharge.DueOn", Kind.Date)]),
            new("Reject a member", Eleni, At($"{admin}/members/{membership}/reject"), "reject", [("Input.Reason", Kind.Text)]),
            new("Reject an organisation", Platform, At($"/platform/organizations/{request}/reject"), "reject", [("Input.Reason", Kind.Text)]),
            new("Prices", Eleni, At($"{admin}/payments/prices"), "prices", [("Input.Courses[0].Pricing", Kind.Option),
                ("Input.Courses[0].Price", Kind.Unchecked)], new() { ["Input.Courses[0].Id"] = firstPriced.ToString() }),
        ];

        HttpClient signedInAsNewcomer = newcomer;
        var browsers = new Dictionary<string, HttpClient>();
        foreach (Form form in forms)
        {
            HttpClient browser = form.User switch
            {
                null => factory.CreateBrowser(),
                "new" => signedInAsNewcomer,
                string user => browsers.TryGetValue(user, out HttpClient? b) ? b : browsers[user] = await SignedIn(user),
            };
            string url = await form.Page();
            AssertPlain(form.Name + " (the page)", await browser.GetStringAsync(url));
            foreach (bool empty in new[] { true, false })
            {
                var fields = form.Fields.Select(f => new KeyValuePair<string, string>(f.Field, empty ? "" : Wrong(f.Kind)))
                    .Concat(form.Fixed ?? []).ToList();
                if (form.Handler != null)
                {
                    fields.Add(new("_handler", form.Handler));
                }
                HttpResponseMessage response = await browser.SubmitFormPairsAsync(url, url, fields);
                string page = await response.Content.ReadAsStringAsync();
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{form.Name}: {response.StatusCode}");
                Assert.True(page.Contains("invalid-feedback") || page.Contains("form-alert"), $"{form.Name} ({(empty ? "empty" : "wrong")}) wasn't refused.");
                AssertPlain($"{form.Name} ({(empty ? "empty" : "wrong")})", page);
                if (!empty)
                {
                    AssertEachFieldSaysWhy(form, page);
                }
            }
        }
    }

    // A value the form can't read ("1.5" people) gets ours, by the field's type, and only that: not "Enter how many
    // people it holds." as well, which [Required] adds because the field was left empty.
    [Fact]
    public async Task AnUnreadableValue_GetsOneMessageInOurWords()
    {
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        HttpClient admin = await SignedIn(Eleni);
        string url = $"/admin/{athens}/classrooms/new";

        string page = await (await admin.SubmitFormAsync(url, url, new()
        {
            ["_handler"] = "classroom", ["Input.Name"] = $"Unreadable {Guid.NewGuid():N}"[..20], ["Input.Capacity"] = "1.5", ["Input.Floor"] = "Trampoline",
        })).Content.ReadAsStringAsync();

        FieldErrorAssertions.AssertErrorsLinked(page, new Dictionary<string, string> { ["capacity"] = "Enter a whole number.", ["floor"] = "Choose one of the options." });
        Assert.Matches(@"id=""capacity-error"" class=""[^""]*"">Enter a whole number\.</div>", page);
        Assert.DoesNotContain("Enter how many people it holds.", page);
    }

    // Payment settings the same (QA, W3): letters in the due day, reminder days and cancellation hours (only by tampering,
    // the boxes are type="number") get "Enter a whole number.", not the empty-box message. The server writes back what
    // was sent, so the box shows it where a browser can ("1.5"; a number box clears "abc").
    [Theory]
    [InlineData("abc")]
    [InlineData("1.5")]
    public async Task PaymentSettings_AnUnreadableNumber_GetsOneMessageInOurWords(string typed)
    {
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        HttpClient admin = await SignedIn(Eleni);
        string url = $"/admin/{athens}/payments/settings";

        string page = await (await admin.SubmitFormAsync(url, url, new()
        {
            ["_handler"] = "settings", ["Input.DueDay"] = typed, ["Input.ReminderDays"] = typed, ["Input.CancelHours"] = typed,
        })).Content.ReadAsStringAsync();

        FieldErrorAssertions.AssertErrorsLinked(page, new Dictionary<string, string>
        {
            ["due-day"] = "Enter a whole number.", ["reminder-days"] = "Enter a whole number.", ["cancel-hours"] = "Enter a whole number.",
        });
        Assert.DoesNotContain("Enter the day of the month.", page);
        Assert.DoesNotContain("Enter the number of days", page);
        Assert.DoesNotContain("Enter the number of hours.", page);
        foreach (string id in new[] { "due-day", "reminder-days", "cancel-hours" })
        {
            Assert.Matches($@"<input(?=[^>]*id=""{id}"")(?=[^>]*value=""{Regex.Escape(typed)}"")[^>]*>", page);
        }
    }

    // The other forms of pages with several forms (a FormName) had the same gap as Payment settings: Add a class (a day
    // and a time that aren't one, a group and room id that aren't numbers) and a student's one-off charge (a due date).
    [Fact]
    public async Task OtherNamedForms_AnUnreadableValue_GetsOneMessageInOurWords()
    {
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
        string giorgos = factory.Query(db => db.Users.Single(u => u.Email == "giorgos@demo.secretariart.app").Id);
        HttpClient admin = await SignedIn(Eleni);
        string schedule = $"/admin/{athens}/schedule";
        int sessions = factory.Query(db => db.ClassSessions.Count());
        // Opening a student's page bills what's due, so count only one-off charges like the one posted.
        int charges = factory.Query(db => db.Charges.Count(c => c.StudentId == giorgos && c.Kind == ChargeKind.Other));

        string classPage = await (await admin.SubmitFormAsync(schedule, schedule, new()
        {
            ["_handler"] = "add-class", ["Input.GroupId"] = "one", ["Input.Day"] = "Funday", ["Input.Starts"] = "noon", ["Input.ClassroomId"] = "x",
        })).Content.ReadAsStringAsync();
        FieldErrorAssertions.AssertErrorsLinked(classPage, new Dictionary<string, string>
        {
            ["add-class-group"] = "Choose one of the options.", ["add-class-day"] = "Choose one of the options.",
            ["add-class-starts"] = "Enter a time.", ["add-class-room"] = "Choose one of the options.",
        });
        Assert.DoesNotContain("Choose the day.", classPage);
        Assert.DoesNotContain("Enter the start time.", classPage);

        string student = $"/admin/{athens}/payments/students/{giorgos}";
        string chargePage = await (await admin.SubmitFormAsync(student, student, new()
        {
            ["_handler"] = "charge", ["NewCharge.Description"] = "Books", ["NewCharge.Amount"] = "10", ["NewCharge.DueOn"] = "soon",
        })).Content.ReadAsStringAsync();
        FieldErrorAssertions.AssertErrorsLinked(chargePage, new Dictionary<string, string> { ["charge-due"] = "Enter a date." });
        Assert.DoesNotContain("Enter the due date.", chargePage);

        Assert.Equal(sessions, factory.Query(db => db.ClassSessions.Count()));
        Assert.Equal(charges, factory.Query(db => db.Charges.Count(c => c.StudentId == giorgos && c.Kind == ChargeKind.Other)));
    }

    // The form's own check and Identity's PasswordValidator agree on every password, rule by rule.
    [Theory]
    [InlineData("")]
    [InlineData("        ")]
    [InlineData("abc")]
    [InlineData("abcdefgh")]
    [InlineData("Abcdefgh")]
    [InlineData("ABCDEFG1")]
    [InlineData("Αθήνα2026!")]
    [InlineData("Demo!2026")]
    public Task TheFormsCheck_AgreesWithIdentity(string password) => AssertAgrees(password, strict: false);

    // The same with every rule switched on (a symbol, 5 different characters, 12 long), surrogate pairs included.
    [Theory]
    [InlineData("")]
    [InlineData("aaaaaaaaaaaa")]
    [InlineData("Abcdefghijk1")]
    [InlineData("Aa1!Aa1!Aa1!")]
    [InlineData("\U0001D538\U0001D538\U0001D538\U0001D538\U0001D538\U0001D538")]
    [InlineData("Ab1!\U0001F600\U0001F600\U0001F600\U0001F600")]
    [InlineData("Strong!Pass2026")]
    public Task TheFormsCheck_AgreesWithIdentity_UnderStrictRules(string password) => AssertAgrees(password, strict: true);

    private async Task AssertAgrees(string password, bool strict)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<ApplicationUser> users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        if (strict)
        {
            // This scope's own UserManager, with its own options: the app's stay as they are.
            users.Options = new IdentityOptions
            {
                Password = new PasswordOptions { RequiredLength = 12, RequireNonAlphanumeric = true, RequiredUniqueChars = 5 },
            };
        }
        var identity = new List<IdentityError>();
        foreach (IPasswordValidator<ApplicationUser> validator in users.PasswordValidators)
        {
            identity.AddRange((await validator.ValidateAsync(users, new ApplicationUser(), password)).Errors);
        }

        Assert.Equal(identity.Select(e => e.Code).Order(), PasswordRules.Missing(password, users.Options.Password).Order());
        Assert.Equal(PasswordRules.Message(identity, users.Options.Password), PasswordRules.Message(password, users.Options.Password));
        // Identity's own descriptions are ours too (PlainIdentityErrors is the registered describer).
        Assert.All(identity, e => Assert.StartsWith("Your password needs ", e.Description));
    }

    // Cheap and catches a new form early: every [Required], [StringLength], [Range], [EmailAddress], [Compare],
    // [MinLength] and [RegularExpression] anywhere in the app (and its WebAssembly islands) gives its own message.
    [Fact]
    public void EveryValidationAttribute_HasOurMessage()
    {
        Assembly[] ours = [typeof(Messages).Assembly, typeof(SecretariArt.Client.Payments.CoursePriceField).Assembly];
        var missing = ours.SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .SelectMany(p => p.GetCustomAttributes<ValidationAttribute>().Select(a => (t, p, a))))
            .Where(x => x.a is not DataTypeAttribute && !ours.Contains(x.a.GetType().Assembly))
            .Where(x => string.IsNullOrEmpty(x.a.ErrorMessage) && x.a.ErrorMessageResourceType == null)
            .Select(x => $"{x.t.Name}.{x.p.Name} [{x.a.GetType().Name.Replace("Attribute", "")}]")
            .ToList();

        Assert.True(missing.Count == 0, "Give these an ErrorMessage (ViewModels/Messages.cs has the shared ones): " + string.Join(", ", missing));
    }

    private async Task<HttpClient> SignedIn(string email)
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInAsync(email);
        return browser;
    }

    private static string Wrong(Kind kind) => kind switch
    {
        Kind.Text => new string('x', 1001),
        Kind.Email => "not-an-email",
        Kind.Password => "abc",
        Kind.WholeNumber => "1.5",
        Kind.Date => "31-31-2026",
        Kind.Time => "25:99",
        Kind.Option or Kind.Options => "Nonsense",
        Kind.Confirm => "Not!The2026Same",
        Kind.Unchecked => "x",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static void AssertPlain(string what, string html)
    {
        // The whole page, attributes included (an aria-label or a title is read out too).
        foreach (string phrase in DefaultPhrases)
        {
            Match found = Regex.Match(html, phrase);
            int at = found.Index;
            Assert.False(found.Success, $"{what} shows .NET's wording \"{phrase}\": …{html.Substring(Math.Max(0, at - 120), Math.Min(240, html.Length - Math.Max(0, at - 120)))}…");
        }
    }

    // With everything wrong, every field the model checks says why, under itself: its input's id names a message
    // element ("{id}-error"), and that holds text. A field with no message element (a hidden field, a list of boxes)
    // is the guard's business, not this check's.
    private static void AssertEachFieldSaysWhy(Form form, string html)
    {
        foreach ((string field, Kind kind) in form.Fields.Where(f => f.Kind is not (Kind.Unchecked or Kind.Options)))
        {
            Match input = Regex.Match(html, $@"<(?:input|select|textarea)\b(?=[^>]*\sname=""{Regex.Escape(field)}"")[^>]*\sid=""([^""]+)""");
            if (!input.Success)
            {
                continue;
            }
            string id = input.Groups[1].Value;
            Match message = Regex.Match(html, $@"<div id=""{Regex.Escape(id)}-error""[^>]*>([^<]*)</div>");
            if (message.Success)
            {
                Assert.True(message.Groups[1].Value.Trim().Length > 0, $"{form.Name}: {field} ({kind}, \"{Wrong(kind)[..Math.Min(10, Wrong(kind).Length)]}\") says nothing under #{id}.");
            }
        }
    }
}
