using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Models;

namespace SecretariArt.Tests.Integration;

// Greek step 8: "no English left", complete. The other Greek*PagesTests read the pages of steps 2 to 7, mostly at
// Athens; this one reads what they leave out: the other demo school as its own admin reads it (Nikos at Patras Dance
// Studio, where Contemporary is paid per class and no-shows are billed: per-class prices, a dated class's check-ins,
// the no-show settings, a student who checks in), the Administration chooser of someone who runs two schools, the
// error pages (404, 403, 429, 500) signed in and out, "no access", and My account with its email settings for each
// role. EveryPage_IsReadInGreek_BySomeDetector keeps the list whole: a new page fails it until a detector reads it.
public class GreekEveryPageTests(GreekStudentTeacherPagesTests.App factory) : IClassFixture<GreekStudentTeacherPagesTests.App>
{
    private const string Nikos = "nikos@demo.secretariart.app";       // admin, Patras (chose English: pinned to Greek here)
    private const string Dimitra = "dimitra@demo.secretariart.app";   // teacher Athens, student Patras (chose Greek)
    private const string Giorgos = "giorgos@demo.secretariart.app";   // student, Athens (chose Greek)
    private const string Elena = "elena@demo.secretariart.app";       // teacher, Patras
    private const string Platform = "platform@demo.secretariart.app";

    private async Task<HttpClient> GreekAsync(string email)
    {
        HttpClient browser = factory.CreateBrowser();
        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd("el-GR");
        await browser.SignInReadingAsync(email, Languages.Greek);
        return browser;
    }

    private HttpClient GreekVisitor()
    {
        HttpClient browser = factory.CreateBrowser();
        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd("el-GR");
        return browser;
    }

    private int Patras => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "PATRAS26").Id);

    private string UserId(string email) => factory.Query(db => db.Users.Single(u => u.Email == email).Id);

    // What the schools and people typed, shown as typed in every language (as in the other detectors): names of every
    // kind and what a school wrote, people by their whole name, and the schools' own people by first name and initials
    // too (never a last name alone: "Platform Admin" must not open the word "Admin").
    private string[] Typed() => factory.Query(db =>
    {
        var members = db.Users.Where(u => db.Memberships.Any(m => m.UserId == u.Id) || u.Email == Platform).AsEnumerable().ToList();
        IEnumerable<string?> words =
        [
            .. db.Organizations.Select(o => o.Name), .. db.Organizations.Select(o => o.City), .. db.Organizations.Select(o => o.RejectionReason),
            .. db.Courses.Select(c => c.Name), .. db.Courses.Select(c => c.Description), .. db.Bundles.Select(b => b.Name),
            .. db.Bundles.Select(b => b.Description), .. db.CourseGroups.Select(g => g.Name), .. db.Classrooms.Select(c => c.Name),
            .. db.Classrooms.Select(c => c.Notes), .. db.Memberships.Select(m => m.RejectionReason), .. db.MembershipEvents.Select(e => e.Reason),
            .. db.Discounts.Select(d => d.Name), .. db.StudentDiscounts.Select(d => d.Reason), .. db.Charges.Select(c => c.DiscountNote),
            .. db.Charges.Where(c => c.Kind == ChargeKind.Other).Select(c => c.Description), .. db.Charges.Select(c => c.CancelReason),
            .. db.Payments.Select(p => p.Reference),
            .. db.Users.AsEnumerable().Select(u => u.FullName),
            .. members.SelectMany(u => new[] { u.FirstName, u.Initials }),
        ];
        return words.Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w!).Distinct().ToArray();
    });

    private sealed class Reader
    {
        public List<(string What, string Html)> Pages { get; } = [];

        // status: what the page answers (an error page answers with its own code).
        public async Task<string> Get(HttpClient browser, string what, string url, HttpStatusCode status = HttpStatusCode.OK)
        {
            HttpResponseMessage response = await browser.GetAsync(url);
            Assert.True(response.StatusCode == status, $"{what}: {response.StatusCode}");
            string html = await response.Content.ReadAsStringAsync();
            Pages.Add((what, html));
            return html;
        }
    }

    private void AssertNoEnglishLeft(Reader reader, int atLeast)
    {
        string[] typed = Typed();
        var problems = reader.Pages
            .Select(p => (p.What, Lang: Regex.Match(p.Html, "<html lang=\"([^\"]*)\"").Groups[1].Value,
                Words: GreekAccountPagesTests.EnglishWords(p.Html, typed)))
            .Where(p => p.Lang != "el-GR" || p.Words.Count > 0)
            .Select(p => $"{p.What} ({p.Lang}): {string.Join(", ", p.Words)}")
            .ToList();
        Assert.True(problems.Count == 0, "English left on Greek pages:\n" + string.Join("\n", problems));
        Assert.True(reader.Pages.Count >= atLeast, $"Only {reader.Pages.Count} pages read.");
    }

    // Patras as Nikos reads it in Greek: every admin page, including the per-class course's prices and check-ins, the
    // roster of one dated class, the no-show settings and a student who pays per class (Dimitra).
    [Fact]
    public async Task TheOtherSchoolsAdminPages_InGreek_HaveNoEnglishLeft()
    {
        int patras = Patras;
        string root = $"/admin/{patras}";
        (int room, int course, int group, int session) = factory.Query(db => (
            db.Classrooms.First(c => c.OrganizationId == patras).Id,
            db.Courses.Single(c => c.OrganizationId == patras && c.Name == "Contemporary").Id,
            db.CourseGroups.First(g => g.OrganizationId == patras && g.Course!.Name == "Contemporary").Id,
            db.ClassSessions.First(s => s.OrganizationId == patras && s.Group!.Course!.Name == "Contemporary").Id));
        string dimitra = UserId(Dimitra), elena = UserId(Elena), nikos = UserId(Nikos);

        HttpClient browser = await GreekAsync(Nikos);
        var reader = new Reader();
        Task<string> Get(string what, string url) => reader.Get(browser, what, url);

        await Get("Members", $"{root}/members");
        await Get("Remove a teacher", $"{root}/members/{elena}/remove");
        await Get("Remove a student", $"{root}/members/{dimitra}/remove");
        await Get("Remove yourself, the only admin", $"{root}/members/{nikos}/remove");
        await Get("Make admin", $"{root}/members/{elena}/make-admin");
        await Get("History: a teacher", $"{root}/members/{elena}/history");
        await Get("History: a student who teaches elsewhere", $"{root}/members/{dimitra}/history");
        await Get("History: the first admin, yourself", $"{root}/members/{nikos}/history");
        await Get("Member changes", $"{root}/members/changes");
        await Get("Member changes: a search", $"{root}/members/changes?q=Dimitra");
        await Get("Rules", $"{root}/rules");
        await Get("Classrooms", $"{root}/classrooms");
        await Get("Classroom: new", $"{root}/classrooms/new");
        await Get("Classroom: edit", $"{root}/classrooms/{room}/edit");
        await Get("Courses", $"{root}/courses");
        await Get("Course: new", $"{root}/courses/new");
        await Get("Course: per class", $"{root}/courses/{course}");
        await Get("Course: edit", $"{root}/courses/{course}/edit");
        await Get("Group: new", $"{root}/courses/{course}/groups/new");
        await Get("Group: edit", $"{root}/courses/groups/{group}/edit");
        // Patras has no bundles: the empty list and its first one.
        await Get("Bundles: none yet", $"{root}/bundles");
        await Get("Bundle: new", $"{root}/bundles/new");
        await Get("Enrolments", $"{root}/enrolments");
        await Get("A student's enrolments", $"{root}/enrolments/students/{dimitra}");
        await Get("Settings", $"{root}/settings");

        await Get("Timetable", $"{root}/schedule");
        await Get("Timetable: one teacher", $"{root}/schedule?teacherId={elena}");
        await Get("One class", $"{root}/schedule/{session}/edit");
        await Get("Generate", $"{root}/schedule/generate");
        await Get("Draft: none", $"{root}/schedule/draft");

        await Get("Books", $"{root}/payments");
        await Get("Books: students", $"{root}/payments?view=students");
        await Get("Books: everything", $"{root}/payments?filter=All");
        string student = await Get("A student paying per class", $"{root}/payments/students/{dimitra}");
        Assert.Contains("Contemporary", student);
        await Get("Prices: per class", $"{root}/payments/prices");
        string settings = WebUtility.HtmlDecode(await Get("Payment settings: no-shows billed", $"{root}/payments/settings"));
        Assert.Contains("<html lang=\"el-GR\"", settings);
        string checkIns = await Get("Check-ins", $"{root}/payments/check-ins");
        List<string> rosters = Regex.Matches(checkIns, $@"href=""(admin/{patras}/payments/check-ins/\d+/\d{{4}}-\d\d-\d\d)""")
            .Select(m => m.Groups[1].Value).Distinct().Take(2).ToList();
        Assert.NotEmpty(rosters);
        foreach (string roster in rosters)
        {
            await Get($"Check-ins of one class ({roster})", "/" + roster);
        }

        // Dimitra, a student who checks in to Contemporary, and Elena, its teacher, at Patras.
        HttpClient dimitraBrowser = await GreekAsync(Dimitra);
        await reader.Get(dimitraBrowser, "Dimitra: check in", "/schedule?tab=book");
        await reader.Get(dimitraBrowser, "Dimitra: My payments", "/payments");
        HttpClient elenaBrowser = await GreekAsync(Elena);
        await reader.Get(elenaBrowser, "Elena: My schedule", "/schedule");
        await reader.Get(elenaBrowser, "Elena: availability", "/schedule?tab=availability");

        AssertNoEnglishLeft(reader, 37);
    }

    // The pages no school owns: errors signed in and out, "no access", Administration's chooser, and My account (with
    // its email settings, which depend on the person's roles) as a student, a teacher, an admin and the platform admin.
    [Fact]
    public async Task ErrorsAccessAndMyAccount_InGreek_HaveNoEnglishLeft()
    {
        var reader = new Reader();
        int athens = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);

        HttpClient visitor = GreekVisitor();
        await reader.Get(visitor, "Signed out: 404", "/error/404", HttpStatusCode.NotFound);
        await reader.Get(visitor, "Signed out: 403", "/error/403", HttpStatusCode.Forbidden);
        await reader.Get(visitor, "Signed out: 429", "/error/429", HttpStatusCode.TooManyRequests);
        await reader.Get(visitor, "Signed out: 500", "/error/500", HttpStatusCode.InternalServerError);
        await reader.Get(visitor, "Signed out: no access", "/account/access-denied");

        HttpClient giorgos = await GreekAsync(Giorgos);
        await reader.Get(giorgos, "Giorgos: no such page", "/no-such-page", HttpStatusCode.NotFound);
        await reader.Get(giorgos, "Giorgos: 429", "/error/429", HttpStatusCode.TooManyRequests);
        await reader.Get(giorgos, "Giorgos: 500", "/error/500", HttpStatusCode.InternalServerError);
        string denied = await reader.Get(giorgos, "Giorgos: an admin page, sent to no access", $"/admin/{athens}/members");
        Assert.Contains("Δεν έχετε πρόσβαση σε αυτή τη σελίδα", WebUtility.HtmlDecode(denied));
        await reader.Get(giorgos, "Giorgos: no access", "/account/access-denied");
        await reader.Get(giorgos, "Giorgos: My account", "/account/profile");

        await reader.Get(await GreekAsync(Dimitra), "Dimitra: My account", "/account/profile");
        await reader.Get(await GreekAsync(Elena), "Elena: My account", "/account/profile");
        await reader.Get(await GreekAsync(Platform), "Platform: My account", "/account/profile");

        // Nikos runs Patras; made an admin of Athens too, Administration asks which school (one school goes straight to
        // its Members page).
        HttpClient nikos = await GreekAsync(Nikos);
        await reader.Get(nikos, "Nikos: My account", "/account/profile");
        HttpResponseMessage straight = await nikos.GetAsync("/admin");
        Assert.EndsWith($"/admin/{Patras}/members", straight.RequestMessage!.RequestUri!.AbsolutePath);
        string nikosId = UserId(Nikos);
        factory.Query(db =>
        {
            db.Memberships.Add(new Membership
            {
                UserId = nikosId, OrganizationId = athens, Role = MembershipRole.Admin, Status = MembershipStatus.Active,
                RequestedAt = factory.UtcNow, DecidedAt = factory.UtcNow,
            });
            return db.SaveChanges();
        });
        try
        {
            string chooser = WebUtility.HtmlDecode(await reader.Get(nikos, "Nikos: Administration, two schools", "/admin"));
            Assert.Contains("Επιλέξτε τον οργανισμό που θα διαχειριστείτε.", chooser);
            Assert.Contains("Athens Drama School", chooser);
        }
        finally
        {
            factory.Query(db => db.Memberships.Where(m => m.UserId == nikosId && m.OrganizationId == athens).ExecuteDelete());
        }

        AssertNoEnglishLeft(reader, 16);
    }

    // Every page of the site, and which detector reads it in Greek. A page added later fails here until a detector
    // reads it (and is named below): "no English left" stays complete.
    private static readonly Dictionary<string, string> ReadBy = new()
    {
        ["/"] = nameof(GreekStudentTeacherPagesTests),
        ["/schedule"] = nameof(GreekStudentTeacherPagesTests),
        ["/schedule/check-ins/{OrganizationId:int}/{SessionId:int}/{Date}"] = nameof(GreekStudentTeacherPagesTests),
        ["/payments"] = nameof(GreekStudentTeacherPagesTests),
        ["/notifications"] = nameof(GreekStudentTeacherPagesTests),

        ["/account/register"] = nameof(GreekAccountPagesTests),
        ["/account/login"] = nameof(GreekAccountPagesTests),
        ["/account/forgot-password"] = nameof(GreekAccountPagesTests),
        ["/account/reset-password"] = nameof(GreekAccountPagesTests),
        ["/account/resend-confirmation"] = nameof(GreekAccountPagesTests),
        ["/account/confirm-email"] = nameof(GreekAccountPagesTests),
        ["/account/profile"] = nameof(GreekAccountPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/emails/turn-off"] = nameof(GreekAccountPagesTests),
        ["/join"] = nameof(GreekAccountPagesTests),
        ["/join/{Code}"] = nameof(GreekAccountPagesTests),
        ["/organizations/request"] = nameof(GreekAccountPagesTests),

        ["/admin/{OrganizationId:int}/members"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/members/{MembershipId:int}/reject"] = nameof(GreekAdminSetUpPagesTests),
        ["/admin/{OrganizationId:int}/members/{UserId}/make-admin"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/members/{UserId}/remove"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/members/{UserId}/history"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/members/changes"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/rules"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/classrooms"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/classrooms/new"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/classrooms/{ClassroomId:int}/edit"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/courses"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/courses/new"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/courses/{CourseId:int}"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/courses/{CourseId:int}/edit"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/courses/{CourseId:int}/groups/new"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/courses/groups/{GroupId:int}/edit"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/bundles"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/bundles/new"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/bundles/{BundleId:int}/edit"] = nameof(GreekAdminSetUpPagesTests),
        ["/admin/{OrganizationId:int}/enrolments"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/enrolments/students/{StudentId}"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/settings"] = nameof(GreekAdminSetUpPagesTests) + ", " + nameof(GreekEveryPageTests),

        ["/admin/{OrganizationId:int}/schedule"] = nameof(GreekTimetablePaymentPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/schedule/{SessionId:int}/edit"] = nameof(GreekTimetablePaymentPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/schedule/generate"] = nameof(GreekTimetablePaymentPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/schedule/draft"] = nameof(GreekTimetablePaymentPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/payments"] = nameof(GreekTimetablePaymentPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/payments/students/{StudentId}"] = nameof(GreekTimetablePaymentPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/payments/prices"] = nameof(GreekTimetablePaymentPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/payments/settings"] = nameof(GreekTimetablePaymentPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/payments/check-ins"] = nameof(GreekTimetablePaymentPagesTests) + ", " + nameof(GreekEveryPageTests),
        ["/admin/{OrganizationId:int}/payments/check-ins/{SessionId:int}/{Date}"] = nameof(GreekEveryPageTests),
        ["/platform/organizations"] = nameof(GreekTimetablePaymentPagesTests),
        ["/platform/organizations/all"] = nameof(GreekTimetablePaymentPagesTests),
        ["/platform/organizations/{Id:int}/reject"] = nameof(GreekTimetablePaymentPagesTests),

        ["/admin"] = nameof(GreekEveryPageTests),
        ["/account/access-denied"] = nameof(GreekEveryPageTests),
        ["/error/{StatusCode:int}"] = nameof(GreekEveryPageTests),
    };

    [Fact]
    public void EveryPage_IsReadInGreek_BySomeDetector()
    {
        string[] pages = typeof(Program).Assembly.GetTypes()
            .SelectMany(t => t.GetCustomAttributes<Microsoft.AspNetCore.Components.RouteAttribute>())
            .Select(r => r.Template)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(pages);
        string[] unread = pages.Where(p => !ReadBy.ContainsKey(p)).ToArray();
        Assert.True(unread.Length == 0, "Pages no Greek detector reads (add them to a Greek*PagesTests, then here):\n" + string.Join("\n", unread));
        // And no page listed that has gone: the list says what the detectors read.
        Assert.Empty(ReadBy.Keys.Except(pages));
    }
}
