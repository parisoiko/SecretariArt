using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Models;
using SecretariArt.Services;
using static SecretariArt.Tests.Integration.FieldErrorAssertions;

namespace SecretariArt.Tests.Integration;

// B6 step 3: the remove page, through the real form. Each test removes people it made itself (new accounts that join
// Athens), so the demo data the other tests read stays as it was.
[Collection(IntegrationTests.Name)]
public class MemberRemovePageTests(SecretariArtFactory factory)
{
    private const string Eleni = "eleni@demo.secretariart.app";   // admin, Athens
    private string EleniId => factory.Query(db => db.Users.Single(u => u.Email == Eleni).Id);
    private const string Nikos = "nikos@demo.secretariart.app";   // admin, Patras
    private const string Elena = "elena@demo.secretariart.app";   // teacher, Patras

    private int Athens => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
    private int Patras => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "PATRAS26").Id);

    private string RemovePage(int organizationId, string userId) => $"/admin/{organizationId}/members/{userId}/remove";

    private async Task<HttpClient> EleniAsync()
    {
        HttpClient eleni = factory.CreateBrowser();
        await eleni.SignInAsync(Eleni);
        return eleni;
    }

    // A new person who joins Athens in these roles, each approved. Returns their user id.
    private async Task<string> NewMemberAsync(string firstName, params MembershipRole[] roles)
    {
        HttpClient person = factory.CreateBrowser();
        string email = await person.RegisterNewUserAsync(firstName);
        foreach (MembershipRole role in roles)
        {
            await person.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = role.ToString() });
        }
        using IServiceScope scope = factory.Services.CreateScope();
        var memberships = scope.ServiceProvider.GetRequiredService<IMembershipService>();
        foreach (int id in factory.Query(db => db.Memberships.Where(m => m.User!.Email == email).Select(m => m.Id).ToList()))
        {
            Assert.True((await memberships.ApproveAsync(Athens, id, EleniId)).Succeeded);
        }
        return factory.Query(db => db.Users.Single(u => u.Email == email).Id);
    }

    private MembershipStatus StatusOf(string userId, MembershipRole role) =>
        factory.Query(db => db.Memberships.Single(m => m.UserId == userId && m.OrganizationId == Athens && m.Role == role).Status);

    private static async Task<string> HtmlAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    // Ticks are posted as Input.Roles, once each; none at all is a post with no roles.
    private static List<KeyValuePair<string, string>> Ticked(params MembershipRole[] roles) =>
        [new("_handler", "remove-member"), .. roles.Select(r => new KeyValuePair<string, string>("Input.Roles", r.ToString()))];

    [Fact]
    public async Task RemovingAStudent_EndsThem_AndLinksToWhatTheyOwe()
    {
        string userId = await NewMemberAsync("Vangelis", MembershipRole.Student);
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            var billing = scope.ServiceProvider.GetRequiredService<IBillingService>();
            Assert.True((await billing.AddChargeAsync(Athens, userId, new ChargeInput("Costume hire", 35, new DateOnly(2026, 12, 20)))).Succeeded);
        }
        HttpClient eleni = await EleniAsync();
        string page = RemovePage(Athens, userId);

        // The People table links to the page, which shows the tick (ticked) and what goes with it.
        Assert.Contains($"href=\"admin/{Athens}/members/{userId}/remove\"", await eleni.GetStringAsync($"/admin/{Athens}/members"));
        string form = WebUtility.HtmlDecode(await eleni.GetStringAsync(page));
        Assert.Matches("""<input[^>]*id="role-student"[^>]*checked""", form);
        Assert.Contains("No new monthly fees are made for them.", form);
        Assert.Contains("€35.00 still owed stays in the books", form);

        HttpResponseMessage removed = await eleni.SubmitFormPairsAsync(page, page, Ticked(MembershipRole.Student));
        string members = await HtmlAsync(removed);

        Assert.Equal($"/admin/{Athens}/members", removed.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("Vangelis Tester is no longer a student here.", members);
        Assert.Contains($"href=\"/admin/{Athens}/payments/students/{userId}\"", members);
        Assert.Contains("Their payments (€35.00 owed)", members);
        Assert.Equal(MembershipStatus.Removed, StatusOf(userId, MembershipRole.Student));
        string eleniId = factory.Query(db => db.Users.Single(u => u.Email == Eleni).Id);
        Assert.Equal(eleniId, factory.Query(db => db.Memberships.Single(m => m.UserId == userId).RemovedById));
        // The Removed list: who, which role, by whom; no longer in People.
        Assert.Matches(@"<span class=""fw-semibold"">Removed</span>", members);
        Assert.Matches(@"Vangelis Tester</span>\s*<span class=""role-badge role-student""", members);
        Assert.Matches(@"Removed \d{1,2} \w{3} \d{4}, \d\d:\d\d by you", members);
        Assert.DoesNotContain($"members/{userId}/remove", members);
        // The payments page still opens for them.
        Assert.Equal(HttpStatusCode.OK, (await eleni.GetAsync($"/admin/{Athens}/payments/students/{userId}")).StatusCode);

        // Step 4: they're told once, by email (a link to My payments on this site's address) and on their bell.
        // The email is queued with the removal and leaves when the worker runs.
        string email = factory.Query(db => db.Users.Single(u => u.Id == userId).Email!);
        // (The charge above was emailed too, as a new charge: email notifications step 4.)
        Assert.Empty(factory.Emails.To(email));
        await factory.SendQueuedEmailsAsync();
        EmailMessage sent = Assert.Single(factory.Emails.To(email), m => m.Subject.StartsWith("You're no longer"));
        Assert.Equal("You're no longer a student at Athens Drama School", sent.Subject);
        Assert.Equal("Hello Vangelis,\n\nYou're no longer a student at Athens Drama School.\n" +
                     "\nWhat you still owe there is on My payments:\nhttp://localhost/payments\n" +
                     "\n-- \nYou get this email because you were a student at Athens Drama School.\nSent by SecretariArt for Athens Drama School.\n" +
                     "Replies to this email aren't read: please contact Athens Drama School directly.\n" +
                     "Manage your email settings: http://localhost/account/profile#emails\n", sent.Body);
        // Step 3: the same words in the HTML part, with a button to the same page.
        Assert.Contains("<a href=\"http://localhost/payments\"", sent.HtmlBody);
        Assert.Contains("You&#x27;re no longer a student at Athens Drama School.", sent.HtmlBody);
        HttpClient vangelis = factory.CreateBrowser();
        await vangelis.SignInAsync(email);
        string bell = WebUtility.HtmlDecode(await vangelis.GetStringAsync("/notifications"));
        Assert.Contains("you're no longer a student there. What you still owe there is on My payments.", bell);
    }

    // QA R1: a removed student's payments page has no "Change enrolments" (that page is "not found" for them) and says
    // they're no longer a student. The owner's decisions: no discounts for them, but a one-off charge still works, even
    // with nothing owed (the page opens for a former student with no charges), and their bell says when they left.
    [Fact]
    public async Task ARemovedStudentsPayments_HasNoEnrolmentsLinkOrDiscounts_ButTakesACharge()
    {
        string userId = await NewMemberAsync("Lefteris", MembershipRole.Student);
        HttpClient eleni = await EleniAsync();
        string payments = $"/admin/{Athens}/payments/students/{userId}";
        string enrolmentsLink = $"href=\"admin/{Athens}/enrolments/students/{userId}\"";

        // A current student: the link, and no note.
        string current = WebUtility.HtmlDecode(await eleni.GetStringAsync(payments));
        Assert.Contains(enrolmentsLink, current);
        Assert.Contains("No courses at the moment", current);
        Assert.DoesNotContain("No longer a student here", current);

        await eleni.SubmitFormPairsAsync(RemovePage(Athens, userId), RemovePage(Athens, userId), Ticked(MembershipRole.Student));
        Assert.Equal(MembershipStatus.Removed, StatusOf(userId, MembershipRole.Student));

        // Nothing owed, and still the page opens (not "not found").
        HttpResponseMessage opened = await eleni.GetAsync(payments);
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        string removed = await HtmlAsync(opened);
        Assert.DoesNotContain("Change enrolments", removed);
        Assert.DoesNotContain($"enrolments/students/{userId}", removed);
        Assert.Contains("No longer a student here", removed);
        Assert.DoesNotContain("No courses at the moment", removed);
        // No discount (the owner's decision): the form and its section are gone. A one-off charge stays, and works.
        Assert.DoesNotContain("Give discount", removed);
        Assert.DoesNotContain("id=\"discounts\"", removed);
        Assert.Contains("Add a one-off charge", removed);
        Assert.Contains("Give discount", current);

        HttpResponseMessage charged = await eleni.SubmitFormAsync(payments, payments, new()
        {
            ["_handler"] = "charge", ["NewCharge.Description"] = "Late costume return", ["NewCharge.Amount"] = "12.50", ["NewCharge.DueOn"] = "2026-12-28",
        });
        Assert.Equal(payments, charged.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("Late costume return (€12.50) added to Lefteris Tester's account.", await HtmlAsync(charged));
        Assert.Equal(12.50m, factory.Query(db => db.Charges.Single(c => c.StudentId == userId && c.Description == "Late costume return").Amount));
        Assert.Equal(Athens, factory.Query(db => db.Charges.Single(c => c.StudentId == userId && c.Description == "Late costume return").OrganizationId));
        // Their bell says when they left (the school's date of the removal).
        DateTime leftAt = factory.Query(db => db.Memberships.Single(m => m.UserId == userId).RemovedAt!.Value);
        string left = leftAt.ToSchoolTime().ToString("d MMM", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
        Assert.Equal($"Athens Drama School (you left on {left}): new charge: Late costume return, €12.50, due on Monday 28 December.",
            factory.Query(db => db.Notifications.Single(n => n.UserId == userId && n.Text.Contains("new charge")).Text));

        // A discount posted from a page opened before the removal: refused, said at the top, nothing saved.
        HttpResponseMessage discount = await eleni.SubmitFormAsync(payments, payments, new()
        {
            ["_handler"] = "discount", ["GiveDiscount.Kind"] = "custom", ["GiveDiscount.Percent"] = "10", ["GiveDiscount.Reason"] = "Kind", ["GiveDiscount.Scope"] = "all",
        });
        Assert.Equal(HttpStatusCode.OK, discount.StatusCode);
        Assert.Contains("That person isn't an approved student of this organisation.", await HtmlAsync(discount));
        Assert.Equal(0, factory.Query(db => db.StudentDiscounts.Count(d => d.StudentId == userId)));

        // Another school's admin can't charge Athens's former student under their own school's address.
        HttpClient nikos = factory.CreateBrowser();
        await nikos.SignInAsync(Nikos);
        string nikosStudent = factory.Query(db => db.Memberships
            .First(m => m.OrganizationId == Patras && m.Role == MembershipRole.Student && m.Status == MembershipStatus.Active).UserId);
        string underPatras = $"/admin/{Patras}/payments/students/{userId}";
        Assert.Equal(HttpStatusCode.NotFound, (await nikos.GetAsync(underPatras)).StatusCode);
        await nikos.SubmitFormAsync($"/admin/{Patras}/payments/students/{nikosStudent}", underPatras, new()
        {
            ["_handler"] = "charge", ["NewCharge.Description"] = "Crafted", ["NewCharge.Amount"] = "5", ["NewCharge.DueOn"] = "2026-12-28",
        });
        Assert.Equal(0, factory.Query(db => db.Charges.Count(c => c.StudentId == userId && c.OrganizationId == Patras)));
        Assert.Equal(0, factory.Query(db => db.Charges.Count(c => c.Description == "Crafted")));
    }

    // The page shows a charge form only when the service would take the charge: someone who was never a student here
    // but has a charge here (from before these rules) gets their account, with no forms, and a crafted post saves nothing.
    [Fact]
    public async Task SomeoneNeverAStudentHere_WithACharge_HasNoChargeOrDiscountForm()
    {
        string userId = await NewMemberAsync("Spyros", MembershipRole.Teacher);
        factory.Query(db =>
        {
            db.Charges.Add(new Charge
            {
                OrganizationId = Athens, StudentId = userId, Kind = ChargeKind.Other, Description = "Old locker fee",
                BaseAmount = 8, Amount = 8, DueOn = new DateOnly(2026, 12, 20), CreatedAt = DateTime.UtcNow,
            });
            return db.SaveChanges();
        });
        HttpClient eleni = await EleniAsync();
        string payments = $"/admin/{Athens}/payments/students/{userId}";

        string html = WebUtility.HtmlDecode(await eleni.GetStringAsync(payments));
        Assert.Contains("Old locker fee", html);
        Assert.DoesNotContain("Add a one-off charge", html);
        Assert.DoesNotContain("Give discount", html);

        HttpResponseMessage crafted = await eleni.SubmitFormAsync(payments, payments, new()
        {
            ["_handler"] = "charge", ["NewCharge.Description"] = "Crafted", ["NewCharge.Amount"] = "5", ["NewCharge.DueOn"] = "2026-12-28",
        });
        Assert.Equal(HttpStatusCode.OK, crafted.StatusCode);
        Assert.Contains("That person isn't an approved student of this organisation.", await HtmlAsync(crafted));
        Assert.Equal(1, factory.Query(db => db.Charges.Count(c => c.StudentId == userId)));
    }

    [Fact]
    public async Task RemovingATeacher_TakesThemOffTheirGroups_AndLinksToEachCourse()
    {
        string userId = await NewMemberAsync("Kostis", MembershipRole.Teacher);
        int courseId = factory.Query(db => db.Courses.First(c => c.OrganizationId == Athens).Id);
        string name = $"Removal {Guid.NewGuid().ToString("N")[..6]}";
        // Two groups of one course: one link, to the course page where both get a teacher.
        List<int> groupIds = factory.Query(db =>
        {
            var groups = new[] { name, name + "b" }.Select(n => new CourseGroup { OrganizationId = Athens, CourseId = courseId, Name = n, Capacity = 5, TeacherId = userId }).ToList();
            db.CourseGroups.AddRange(groups);
            db.CourseTeachers.Add(new CourseTeacher { CourseId = courseId, TeacherId = userId });
            db.SaveChanges();
            return groups.Select(g => g.Id).ToList();
        });
        string courseName = factory.Query(db => db.Courses.Single(c => c.Id == courseId).Name);
        try
        {
            HttpClient eleni = await EleniAsync();
            string page = RemovePage(Athens, userId);
            string form = WebUtility.HtmlDecode(await eleni.GetStringAsync(page));
            Assert.Contains("2 groups need a new teacher", form);
            Assert.Contains($"(group {name}), 0 classes a week", form);
            Assert.Contains("They come off the teacher list of 1 course.", form);

            HttpResponseMessage removed = await eleni.SubmitFormPairsAsync(page, page, Ticked(MembershipRole.Teacher));
            string members = await HtmlAsync(removed);

            Assert.Contains("Kostis Tester is no longer a teacher here. 2 groups have no teacher now", members);
            Assert.Single(Regex.Matches(members, $"href=\"/admin/{Athens}/courses/{courseId}\""));
            Assert.Contains($"{courseName}: choose a teacher for 2 groups", members);
            Assert.Equal(MembershipStatus.Removed, StatusOf(userId, MembershipRole.Teacher));
            Assert.All(groupIds, id => Assert.Null(factory.Query(db => db.CourseGroups.Single(g => g.Id == id).TeacherId)));
        }
        finally
        {
            factory.Query(db =>
            {
                db.CourseGroups.RemoveRange(db.CourseGroups.Where(g => groupIds.Contains(g.Id)));
                return db.SaveChanges();
            });
        }
    }

    [Fact]
    public async Task ATeacherAndStudent_HasATickForEach_AndBothGoByDefault()
    {
        string userId = await NewMemberAsync("Marina", MembershipRole.Teacher, MembershipRole.Student);
        HttpClient eleni = await EleniAsync();
        string page = RemovePage(Athens, userId);

        string form = await eleni.GetStringAsync(page);
        Assert.Matches("""<input[^>]*id="role-student"[^>]*checked""", form);
        Assert.Matches("""<input[^>]*id="role-teacher"[^>]*checked""", form);

        HttpResponseMessage removed = await eleni.SubmitFormPairsAsync(page, page, Ticked(MembershipRole.Student, MembershipRole.Teacher));

        Assert.Contains("Marina Tester is no longer a teacher and student here.", await HtmlAsync(removed));
        Assert.Equal(MembershipStatus.Removed, StatusOf(userId, MembershipRole.Student));
        Assert.Equal(MembershipStatus.Removed, StatusOf(userId, MembershipRole.Teacher));
    }

    [Fact]
    public async Task OneTickOfTwo_LeavesTheOtherRole()
    {
        string userId = await NewMemberAsync("Pavlos", MembershipRole.Teacher, MembershipRole.Student);
        HttpClient eleni = await EleniAsync();
        string page = RemovePage(Athens, userId);

        await eleni.SubmitFormPairsAsync(page, page, Ticked(MembershipRole.Teacher));

        Assert.Equal(MembershipStatus.Removed, StatusOf(userId, MembershipRole.Teacher));
        Assert.Equal(MembershipStatus.Active, StatusOf(userId, MembershipRole.Student));
        // Still a student here: the page opens again, now with the one tick.
        string again = await eleni.GetStringAsync(page);
        Assert.Contains("id=\"role-student\"", again);
        Assert.DoesNotContain("id=\"role-teacher\"", again);
    }

    [Fact]
    public async Task NothingTicked_IsRefusedUnderTheTicks()
    {
        string userId = await NewMemberAsync("Nefeli", MembershipRole.Student);
        HttpClient eleni = await EleniAsync();
        string page = RemovePage(Athens, userId);

        HttpResponseMessage refused = await eleni.SubmitFormPairsAsync(page, page, Ticked());
        string html = await refused.Content.ReadAsStringAsync();

        Assert.Equal(page, refused.RequestMessage!.RequestUri!.AbsolutePath);
        AssertErrorsLinked(html, new Dictionary<string, string> { ["role-student"] = "Tick the roles to remove." });
        AssertNoFormAlert(html);
        // What they ticked comes back: nothing.
        Assert.DoesNotMatch("""<input[^>]*id="role-student"[^>]*checked""", html);
        Assert.Equal(MembershipStatus.Active, StatusOf(userId, MembershipRole.Student));
    }

    [Fact]
    public async Task AnotherOrganisationsPerson_IsNotFound_AndACraftedPostChangesNothing()
    {
        HttpClient eleni = await EleniAsync();
        string elenaId = factory.Query(db => db.Users.Single(u => u.Email == Elena).Id);
        string crafted = RemovePage(Athens, elenaId);

        Assert.Equal(HttpStatusCode.NotFound, (await eleni.GetAsync(crafted)).StatusCode);

        // A token from a real remove page here, posted to the address of Patras's teacher.
        string ownStudent = await NewMemberAsync("Thanos", MembershipRole.Student);
        HttpResponseMessage post = await eleni.SubmitFormPairsAsync(RemovePage(Athens, ownStudent), crafted, Ticked(MembershipRole.Teacher));

        Assert.Equal($"/admin/{Athens}/members", post.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("There's no one to remove there", await HtmlAsync(post));
        Assert.Equal(MembershipStatus.Active,
            factory.Query(db => db.Memberships.Single(m => m.UserId == elenaId && m.OrganizationId == Patras && m.Role == MembershipRole.Teacher).Status));
        Assert.Equal(MembershipStatus.Active, StatusOf(ownStudent, MembershipRole.Student));

        // Under Patras's own address, the policy refuses Eleni outright: page and post.
        Assert.Equal("/account/access-denied", (await eleni.GetAsync(RemovePage(Patras, elenaId))).RequestMessage!.RequestUri!.AbsolutePath);
        HttpResponseMessage underPatras = await eleni.SubmitFormPairsAsync(RemovePage(Athens, ownStudent), RemovePage(Patras, elenaId), Ticked(MembershipRole.Teacher));
        Assert.Equal("/account/access-denied", underPatras.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Equal(MembershipStatus.Active,
            factory.Query(db => db.Memberships.Single(m => m.UserId == elenaId && m.OrganizationId == Patras && m.Role == MembershipRole.Teacher).Status));
    }

    // The school's only admin (Nikos at Patras, who is nothing else there): no Remove link, the page explains why,
    // and a crafted post naming the Admin role is refused on the page, above where the form would be.
    [Fact]
    public async Task TheOnlyAdmin_HasNoRemoveLink_AndACraftedPostIsRefusedForTheWholeForm()
    {
        HttpClient nikos = factory.CreateBrowser();
        await nikos.SignInAsync(Nikos);
        string nikosId = factory.Query(db => db.Users.Single(u => u.Email == Nikos).Id);
        string page = RemovePage(Patras, nikosId);

        Assert.DoesNotContain($"members/{nikosId}/remove", await nikos.GetStringAsync($"/admin/{Patras}/members"));
        string html = WebUtility.HtmlDecode(await nikos.GetStringAsync(page));
        Assert.Contains("You're the only admin here, and the school needs at least one. Make someone else an admin first.", html);
        Assert.DoesNotContain("Input.Roles", html);

        // A crafted post naming the Admin role, with a token from a page that has the form, is refused.
        string ownStudent = factory.Query(db => db.Memberships
            .First(m => m.OrganizationId == Patras && m.Role == MembershipRole.Student && m.Status == MembershipStatus.Active).UserId);
        HttpResponseMessage refused = await nikos.SubmitFormPairsAsync(RemovePage(Patras, ownStudent), page, Ticked(MembershipRole.Admin));
        Assert.Equal(page, refused.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Matches("""role="alert"[^>]*>[^<]*You're the only admin here, and the school needs at least one: make someone else an admin first\.""",
            await HtmlAsync(refused));
        Assert.Equal(MembershipStatus.Active,
            factory.Query(db => db.Memberships.Single(m => m.UserId == nikosId && m.OrganizationId == Patras && m.Role == MembershipRole.Admin).Status));
    }

    [Fact]
    public async Task RemovingTwice_SaysSo_AndChangesNothingMore()
    {
        string userId = await NewMemberAsync("Irini", MembershipRole.Student);
        HttpClient eleni = await EleniAsync();
        string page = RemovePage(Athens, userId);
        // Both posts carry a token from the page as it was before the first one.
        string form = await eleni.GetStringAsync(page);
        string token = Regex.Match(form, """name="__RequestVerificationToken" value="([^"]+)" """.TrimEnd()).Groups[1].Value;
        var post = new FormUrlEncodedContent([.. Ticked(MembershipRole.Student), new("__RequestVerificationToken", WebUtility.HtmlDecode(token))]);

        await eleni.PostAsync(page, post);
        HttpResponseMessage second = await eleni.PostAsync(page, new FormUrlEncodedContent(
            [.. Ticked(MembershipRole.Student), new("__RequestVerificationToken", WebUtility.HtmlDecode(token))]));

        Assert.Equal($"/admin/{Athens}/members", second.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("There's no one to remove there: they may have been removed already.", await HtmlAsync(second));
        Assert.Equal(MembershipStatus.Removed, StatusOf(userId, MembershipRole.Student));
    }

    // A teacher who is also an admin here, beside Eleni: both ticks show (B6 step 7), and removing only the teacher
    // role twice, the second post is told so above the form (the Admin tick is still there to post to).
    [Fact]
    public async Task RemovingATeacherWhoIsAlsoAnAdmin_Twice_SaysTheyWereAlreadyRemoved()
    {
        string userId = await NewMemberAsync("Alkis", MembershipRole.Teacher);
        int adminRow = factory.Query(db =>
        {
            var admin = new Membership
            {
                UserId = userId, OrganizationId = Athens, Role = MembershipRole.Admin, Status = MembershipStatus.Active,
                RequestedAt = DateTime.UtcNow, DecidedAt = DateTime.UtcNow,
            };
            db.Memberships.Add(admin);
            db.SaveChanges();
            return admin.Id;
        });
        try
        {
            HttpClient eleni = await EleniAsync();
            string page = RemovePage(Athens, userId);
            string form = WebUtility.HtmlDecode(await eleni.GetStringAsync(page));
            Assert.Contains("id=\"role-teacher\"", form);
            Assert.Matches("""<input[^>]*id="role-admin"[^>]*checked""", form);
            Assert.Contains("They lose the admin pages at once.", form);
            Assert.DoesNotContain("They stay an admin here", form);
            string token = Regex.Match(form, """name="__RequestVerificationToken" value="([^"]+)" """.TrimEnd()).Groups[1].Value;
            FormUrlEncodedContent Post() => new([.. Ticked(MembershipRole.Teacher), new("__RequestVerificationToken", token)]);

            HttpResponseMessage first = await eleni.PostAsync(page, Post());
            HttpResponseMessage second = await eleni.PostAsync(page, Post());

            Assert.Contains("Alkis Tester is no longer a teacher here.", await HtmlAsync(first));
            Assert.Equal(page, second.RequestMessage!.RequestUri!.AbsolutePath);
            Assert.Matches("""role="alert"[^>]*>Alkis Tester was already removed as a teacher\.""", await HtmlAsync(second));
            Assert.Equal(MembershipStatus.Removed, StatusOf(userId, MembershipRole.Teacher));
            Assert.Equal(MembershipStatus.Active, StatusOf(userId, MembershipRole.Admin));
        }
        finally
        {
            // Athens keeps its one admin for the other tests.
            factory.Query(db =>
            {
                db.Memberships.RemoveRange(db.Memberships.Where(m => m.Id == adminRow));
                return db.SaveChanges();
            });
        }
    }
}
