using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Integration;

// B6 step 7: removing an admin through the real remove page (Q1: several admins per school, never none). Each test makes
// its own second admin (a new account that joins Athens as a teacher) and takes that Admin row away at the end, so
// Athens keeps Eleni as its one demo admin for the other tests.
[Collection(IntegrationTests.Name)]
public class MemberRemoveAdminPageTests(SecretariArtFactory factory)
{
    private const string Eleni = "eleni@demo.secretariart.app";     // admin, Athens
    private const string Dimitra = "dimitra@demo.secretariart.app"; // teacher, Athens (not an admin)
    private string EleniId => factory.Query(db => db.Users.Single(u => u.Email == Eleni).Id);
    private int Athens => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);

    private string RemovePage(string userId) => $"/admin/{Athens}/members/{userId}/remove";
    private string MembersPage => $"/admin/{Athens}/members";

    private static List<KeyValuePair<string, string>> Ticked(params MembershipRole[] roles) =>
        [new("_handler", "remove-member"), .. roles.Select(r => new KeyValuePair<string, string>("Input.Roles", r.ToString()))];

    private static async Task<string> HtmlAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    private async Task<HttpClient> EleniAsync()
    {
        HttpClient eleni = factory.CreateBrowser();
        await eleni.SignInAsync(Eleni);
        return eleni;
    }

    // A new person who joins Athens as a teacher, approved, then made an admin by Eleni. Returns them signed in.
    private async Task<(string Id, string Email, HttpClient Client)> NewAdminAsync(string firstName)
    {
        HttpClient person = factory.CreateBrowser();
        string email = await person.RegisterNewUserAsync(firstName);
        await person.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = "Teacher" });
        string id = factory.Query(db => db.Users.Single(u => u.Email == email).Id);
        using IServiceScope scope = factory.Services.CreateScope();
        var memberships = scope.ServiceProvider.GetRequiredService<IMembershipService>();
        int request = factory.Query(db => db.Memberships.Single(m => m.UserId == id).Id);
        Assert.True((await memberships.ApproveAsync(Athens, request, EleniId)).Succeeded);
        Assert.True((await memberships.MakeAdminAsync(Athens, id, EleniId)).Succeeded);
        return (id, email, person);
    }

    private MembershipStatus AdminStatusOf(string userId) =>
        factory.Query(db => db.Memberships.Single(m => m.UserId == userId && m.OrganizationId == Athens && m.Role == MembershipRole.Admin).Status);

    private void TakeAdminRowsAway(string userId) =>
        factory.Query(db =>
        {
            db.Memberships.RemoveRange(db.Memberships.Where(m => m.UserId == userId && m.Role == MembershipRole.Admin));
            return db.SaveChanges();
        });

    [Fact]
    public async Task AnAdmin_RemovesAnotherAdmin_WhoLosesThePagesAtOnce_AndIsTold()
    {
        HttpClient eleni = await EleniAsync();
        // Eleni alone: no Remove link on her own row.
        Assert.DoesNotContain($"members/{EleniId}/remove", await eleni.GetStringAsync(MembersPage));

        var (ariadneId, ariadneEmail, ariadne) = await NewAdminAsync("Ariadne");
        try
        {
            // Two admins: both rows link to the remove page, Eleni's own included.
            string members = await eleni.GetStringAsync(MembersPage);
            Assert.Contains($"href=\"admin/{Athens}/members/{ariadneId}/remove\"", members);
            Assert.Contains($"href=\"admin/{Athens}/members/{EleniId}/remove\"", members);
            Assert.Equal(HttpStatusCode.OK, (await ariadne.GetAsync($"/admin/{Athens}/schedule")).StatusCode);

            string form = WebUtility.HtmlDecode(await eleni.GetStringAsync(RemovePage(ariadneId)));
            Assert.Matches("""<input[^>]*id="role-admin"[^>]*checked""", form);
            Assert.Contains("They lose the admin pages at once.", form);
            Assert.Contains("The school's other admins are told.", form);
            Assert.DoesNotContain("You're removing yourself", form);

            HttpResponseMessage removed = await eleni.SubmitFormPairsAsync(RemovePage(ariadneId), RemovePage(ariadneId), Ticked(MembershipRole.Admin));

            Assert.Equal(MembersPage, removed.RequestMessage!.RequestUri!.AbsolutePath);
            Assert.Contains("Ariadne Tester is no longer an admin here.", await HtmlAsync(removed));
            Assert.Equal(MembershipStatus.Removed, AdminStatusOf(ariadneId));
            // Her next request is refused, with no new sign-in; she stays a teacher.
            Assert.Equal("/account/access-denied", (await ariadne.GetAsync($"/admin/{Athens}/schedule")).RequestMessage!.RequestUri!.AbsolutePath);
            Assert.Equal(MembershipStatus.Active,
                factory.Query(db => db.Memberships.Single(m => m.UserId == ariadneId && m.OrganizationId == Athens && m.Role == MembershipRole.Teacher).Status));
            // Told by bell and email; Eleni alone again has no Remove link on her row.
            Assert.Contains("Athens Drama School: you're no longer an admin there.", WebUtility.HtmlDecode(await ariadne.GetStringAsync("/notifications")));
            await factory.SendQueuedEmailsAsync();
            // (Being made an admin, above, was emailed too: email notifications step 4.)
            Assert.Single(factory.Emails.To(ariadneEmail), m => m.Subject == "You're no longer an admin at Athens Drama School");
            Assert.DoesNotContain($"members/{EleniId}/remove", await eleni.GetStringAsync(MembersPage));
        }
        finally
        {
            TakeAdminRowsAway(ariadneId);
        }
    }

    [Fact]
    public async Task RemovingYourself_WarnsFirst_ThenLandsOnHome_AndTheOtherAdminIsTold()
    {
        var (id, _, themis) = await NewAdminAsync("Themis");
        try
        {
            string form = WebUtility.HtmlDecode(await themis.GetStringAsync(RemovePage(id)));
            Assert.Contains("You're removing yourself. Without the Admin role you lose these pages as soon as you press Remove.", form);
            Assert.Contains("You lose these admin pages at once, and go to your Home page.", form);

            HttpResponseMessage removed = await themis.SubmitFormPairsAsync(RemovePage(id), RemovePage(id), Ticked(MembershipRole.Admin));

            // Home, not "access denied".
            Assert.Equal("/", removed.RequestMessage!.RequestUri!.AbsolutePath);
            Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
            Assert.Contains("You're no longer an admin at Athens Drama School.", await HtmlAsync(removed));
            Assert.Equal(MembershipStatus.Removed, AdminStatusOf(id));
            Assert.Equal("/account/access-denied", (await themis.GetAsync(MembersPage)).RequestMessage!.RequestUri!.AbsolutePath);
            HttpClient eleni = await EleniAsync();
            Assert.Contains("Athens Drama School: Themis Tester removed themselves as an admin.",
                WebUtility.HtmlDecode(await eleni.GetStringAsync("/notifications")));
        }
        finally
        {
            TakeAdminRowsAway(id);
        }
    }

    // QA H1: someone who took their own role off reads as History words it, "Removed themselves", with no "by" and
    // their own name: on the Removed list, and on their request when they ask to come back. Both languages.
    [Fact]
    public async Task SomeoneWhoRemovedThemselves_ReadsSo_OnMembers_WithNoBy()
    {
        using IDisposable languages = factory.KeepingLanguages();
        var (id, _, iakovos) = await NewAdminAsync("Iakovos");
        var (otherId, _, other) = await NewAdminAsync("Ourania");
        try
        {
            await iakovos.SubmitFormPairsAsync(RemovePage(id), RemovePage(id), Ticked(MembershipRole.Admin));
            Assert.Equal(MembershipStatus.Removed, AdminStatusOf(id));
            // Ourania takes her own teacher role off and asks to come back as a teacher.
            await other.SubmitFormPairsAsync(RemovePage(otherId), RemovePage(otherId), Ticked(MembershipRole.Teacher));
            await other.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = "Teacher" });

            const string When = @"\d{1,2} \w{3} \d{4}, \d\d:\d\d";
            HttpClient eleni = factory.CreateBrowser();
            await eleni.SignInReadingAsync(Eleni, Languages.English);
            string members = Regex.Replace(WebUtility.HtmlDecode(await eleni.GetStringAsync(MembersPage)), @"\s+", " ");
            Assert.Matches($@"Iakovos Tester</span> <span class=""role-badge role-admin""[^>]*>.*?Removed themselves on {When}</span>", members);
            Assert.DoesNotContain("by Iakovos Tester", members);
            Assert.Matches(@"Ourania Tester</span>.*?They removed themselves on \d{1,2} \w{3} \d{4}</p>", members);
            Assert.DoesNotContain("Ourania Tester removed them", members);

            HttpClient greek = factory.CreateBrowser();
            await greek.SignInReadingAsync(Eleni, Languages.Greek);
            string inGreek = Regex.Replace(WebUtility.HtmlDecode(await greek.GetStringAsync(MembersPage)), @"\s+", " ");
            Assert.Matches($@"Iakovos Tester</span> <span class=""role-badge role-admin""[^>]*>.*?Αποχώρησε στις {When}</span>", inGreek);
            Assert.Matches(@"Ourania Tester</span>.*?Αποχώρησε στις \d{1,2} \w{3} \d{4}</p>", inGreek);
            Assert.DoesNotContain("από τη διαχείριση", inGreek);
        }
        finally
        {
            TakeAdminRowsAway(id);
            TakeAdminRowsAway(otherId);
            factory.Query(db => db.Memberships.Where(m => m.UserId == otherId && m.Status == MembershipStatus.Pending)
                .ExecuteUpdate(set => set.SetProperty(m => m.Status, MembershipStatus.Removed)));
        }
    }

    // Review of H1: the reader who took their own role off reads it in the second person, on the Removed list and on
    // their request to come back. Both languages.
    [Fact]
    public async Task YourOwnRemoval_ReadsInTheSecondPerson_OnMembers()
    {
        using IDisposable languages = factory.KeepingLanguages();
        var (id, email, phoebe) = await NewAdminAsync("Phoebe");
        try
        {
            await phoebe.SubmitFormPairsAsync(RemovePage(id), RemovePage(id), Ticked(MembershipRole.Teacher));
            const string When = @"\d{1,2} \w{3} \d{4}";

            HttpClient english = factory.CreateBrowser();
            await english.SignInReadingAsync(email, Languages.English);
            string members = Regex.Replace(WebUtility.HtmlDecode(await english.GetStringAsync(MembersPage)), @"\s+", " ");
            Assert.Matches($@"Phoebe Tester</span> <span class=""role-badge role-teacher""[^>]*>.*?Removed yourself on {When}, \d\d:\d\d</span>", members);
            Assert.DoesNotContain("by you", members);
            HttpClient greek = factory.CreateBrowser();
            await greek.SignInReadingAsync(email, Languages.Greek);
            string inGreek = Regex.Replace(WebUtility.HtmlDecode(await greek.GetStringAsync(MembersPage)), @"\s+", " ");
            Assert.Matches($@"Phoebe Tester</span> <span class=""role-badge role-teacher""[^>]*>.*?Αποχωρήσατε στις {When}, \d\d:\d\d</span>", inGreek);

            // She asks to come back as a teacher: her own request says so too.
            await phoebe.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = "Teacher" });
            members = Regex.Replace(WebUtility.HtmlDecode(await english.GetStringAsync(MembersPage)), @"\s+", " ");
            Assert.Matches($@"Phoebe Tester</span>.*?You removed yourself on {When}</p>", members);
            inGreek = Regex.Replace(WebUtility.HtmlDecode(await greek.GetStringAsync(MembersPage)), @"\s+", " ");
            Assert.Matches($@"Phoebe Tester</span>.*?Αποχωρήσατε στις {When}</p>", inGreek);
            // Another admin still reads the third person.
            HttpClient eleni = await EleniAsync();
            Assert.Matches($@"Phoebe Tester</span>.*?They removed themselves on {When}</p>",
                Regex.Replace(WebUtility.HtmlDecode(await eleni.GetStringAsync(MembersPage)), @"\s+", " "));
        }
        finally
        {
            TakeAdminRowsAway(id);
            factory.Query(db => db.Memberships.Where(m => m.UserId == id && m.Status == MembershipStatus.Pending)
                .ExecuteUpdate(set => set.SetProperty(m => m.Status, MembershipStatus.Removed)));
        }
    }

    // QA R2: on your own remove page every line speaks to you, Teacher and Student parts included; another admin
    // opening the same person's page still reads "they". Removing your student role links to "Your payments".
    [Fact]
    public async Task YourOwnRemovePage_SpeaksToYou_WhileAnotherAdminReadsThey()
    {
        var (id, _, iason) = await NewAdminAsync("Iason");
        await iason.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = "Student" });
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            var memberships = scope.ServiceProvider.GetRequiredService<IMembershipService>();
            int request = factory.Query(db => db.Memberships.Single(m => m.UserId == id && m.Role == MembershipRole.Student).Id);
            Assert.True((await memberships.ApproveAsync(Athens, request, EleniId)).Succeeded);
            var billing = scope.ServiceProvider.GetRequiredService<IBillingService>();
            Assert.True((await billing.AddChargeAsync(Athens, id, new ChargeInput("Costume hire", 20, new DateOnly(2026, 12, 20)))).Succeeded);
        }
        int courseId = factory.Query(db => db.Courses.First(c => c.OrganizationId == Athens).Id);
        string groupName = $"Self {Guid.NewGuid().ToString("N")[..6]}";
        int groupId = factory.Query(db =>
        {
            var group = new CourseGroup { OrganizationId = Athens, CourseId = courseId, Name = groupName, Capacity = 5, TeacherId = id };
            db.CourseGroups.Add(group);
            db.CourseTeachers.Add(new CourseTeacher { CourseId = courseId, TeacherId = id });
            db.TeacherAvailability.AddRange(
                new TeacherAvailability { OrganizationId = Athens, TeacherId = id, Day = DayOfWeek.Monday, From = new(10, 0), To = new(12, 0) },
                new TeacherAvailability { OrganizationId = Athens, TeacherId = id, Day = DayOfWeek.Friday, From = new(10, 0), To = new(12, 0) });
            db.SaveChanges();
            return group.Id;
        });
        try
        {
            string mine = WebUtility.HtmlDecode(await iason.GetStringAsync(RemovePage(id)));
            Assert.Contains("Tick the roles you're giving up here. Under each is what goes with it", mine);
            Assert.Contains("Remove yourself as", mine);
            Assert.Contains("You come off the teacher list of 1 course.", mine);
            Assert.Contains("2 periods of availability you posted here are deleted.", mine);
            Assert.Contains("1 group you teach needs a new teacher; the classes stay on the timetable:", mine);
            Assert.Contains("No new monthly fees are made for you.", mine);
            Assert.Contains("€20.00 still owed stays in the books, and on your own payments page.", mine);
            Assert.Contains("You lose these admin pages at once", mine);
            foreach (string them in new[] { "they no longer have", "Remove them as", "They come off", "they posted", "their classes", "for them.", "their own payments" })
            {
                Assert.DoesNotContain(them, mine);
            }

            HttpClient eleni = await EleniAsync();
            string theirs = WebUtility.HtmlDecode(await eleni.GetStringAsync(RemovePage(id)));
            Assert.Contains("Tick the roles they no longer have here. Under each is what goes with it", theirs);
            Assert.Contains("Remove them as", theirs);
            Assert.Contains("They come off the teacher list of 1 course.", theirs);
            Assert.Contains("2 periods of availability they posted here are deleted.", theirs);
            Assert.Contains("1 group needs a new teacher; their classes stay on the timetable:", theirs);
            Assert.Contains("No new monthly fees are made for them.", theirs);
            Assert.Contains("€20.00 still owed stays in the books, and on their own payments page.", theirs);
            Assert.DoesNotContain("you posted", theirs);

            // Giving up the student role only: still an admin, back on Members, told in the second person.
            HttpResponseMessage removed = await iason.SubmitFormPairsAsync(RemovePage(id), RemovePage(id), Ticked(MembershipRole.Student));
            string members = await HtmlAsync(removed);
            Assert.Equal(MembersPage, removed.RequestMessage!.RequestUri!.AbsolutePath);
            Assert.Contains("You're no longer a student at Athens Drama School.", members);
            Assert.Contains("Your payments (€20.00 owed)", members);
            Assert.DoesNotContain("Their payments", members);
        }
        finally
        {
            factory.Query(db =>
            {
                db.CourseGroups.RemoveRange(db.CourseGroups.Where(g => g.Id == groupId));
                db.CourseTeachers.RemoveRange(db.CourseTeachers.Where(t => t.TeacherId == id));
                db.TeacherAvailability.RemoveRange(db.TeacherAvailability.Where(a => a.TeacherId == id));
                return db.SaveChanges();
            });
            TakeAdminRowsAway(id);
        }
    }

    // Removing only your teacher role keeps you an admin: back to Members as usual.
    [Fact]
    public async Task RemovingYourOtherRole_KeepsYouOnMembers()
    {
        var (id, _, xanthippi) = await NewAdminAsync("Xanthippi");
        try
        {
            HttpResponseMessage removed = await xanthippi.SubmitFormPairsAsync(RemovePage(id), RemovePage(id), Ticked(MembershipRole.Teacher));

            Assert.Equal(MembersPage, removed.RequestMessage!.RequestUri!.AbsolutePath);
            Assert.Contains("You're no longer a teacher at Athens Drama School.", await HtmlAsync(removed));
            Assert.Equal(MembershipStatus.Active, AdminStatusOf(id));
        }
        finally
        {
            TakeAdminRowsAway(id);
        }
    }

    // Another school's admin, by a changed address: under Athens Nikos is nobody (not found; a post finds no one to
    // remove), and under Patras Eleni is refused outright. Nothing changes either way.
    [Fact]
    public async Task AnotherSchoolsAdmin_CantBeRemoved_UnderEitherAddress()
    {
        HttpClient eleni = await EleniAsync();
        string nikosId = factory.Query(db => db.Users.Single(u => u.Email == "nikos@demo.secretariart.app").Id);
        int patras = factory.Query(db => db.Organizations.Single(o => o.InviteCode == "PATRAS26").Id);
        string underAthens = RemovePage(nikosId);
        string underPatras = $"/admin/{patras}/members/{nikosId}/remove";

        Assert.Equal(HttpStatusCode.NotFound, (await eleni.GetAsync(underAthens)).StatusCode);
        HttpResponseMessage athensPost = await eleni.SubmitFormPairsAsync(MembersPage, underAthens, Ticked(MembershipRole.Admin));
        Assert.Equal(MembersPage, athensPost.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("There's no one to remove there", await HtmlAsync(athensPost));

        Assert.Equal("/account/access-denied", (await eleni.GetAsync(underPatras)).RequestMessage!.RequestUri!.AbsolutePath);
        HttpResponseMessage patrasPost = await eleni.SubmitFormPairsAsync(MembersPage, underPatras, Ticked(MembershipRole.Admin));
        Assert.Equal("/account/access-denied", patrasPost.RequestMessage!.RequestUri!.AbsolutePath);

        Assert.Equal(MembershipStatus.Active, factory.Query(db =>
            db.Memberships.Single(m => m.UserId == nikosId && m.OrganizationId == patras && m.Role == MembershipRole.Admin).Status));
        Assert.Equal(0, factory.Query(db => db.Notifications.Count(n => n.UserId == nikosId && n.Text.Contains("no longer"))));
    }

    [Fact]
    public async Task SomeoneWhoIsNotAnAdmin_IsDenied_PageAndPost()
    {
        HttpClient dimitra = factory.CreateBrowser();
        await dimitra.SignInAsync(Dimitra);

        Assert.Equal("/account/access-denied", (await dimitra.GetAsync(RemovePage(EleniId))).RequestMessage!.RequestUri!.AbsolutePath);
        // A post with a token from a page she can open.
        HttpResponseMessage post = await dimitra.SubmitFormPairsAsync("/join", RemovePage(EleniId), Ticked(MembershipRole.Admin));
        Assert.Equal("/account/access-denied", post.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Equal(MembershipStatus.Active, AdminStatusOf(EleniId));
    }
}
