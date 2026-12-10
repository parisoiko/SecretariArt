using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Integration;

// B6 step 6: making a member an admin, through the real page. Each test uses people it made itself (new accounts that
// join Athens) and takes away any Admin row it made, so Athens keeps its one demo admin for the other tests.
[Collection(IntegrationTests.Name)]
public class MemberMakeAdminPageTests(SecretariArtFactory factory)
{
    private const string Eleni = "eleni@demo.secretariart.app";   // admin, Athens
    private string EleniId => factory.Query(db => db.Users.Single(u => u.Email == Eleni).Id);
    private const string Elena = "elena@demo.secretariart.app";   // teacher, Patras
    private const string Dimitra = "dimitra@demo.secretariart.app"; // teacher, Athens (not an admin)

    private int Athens => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
    private int Patras => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "PATRAS26").Id);

    private static string MakeAdminPage(int organizationId, string userId) => $"/admin/{organizationId}/members/{userId}/make-admin";

    private static readonly Dictionary<string, string> Confirm = new() { ["_handler"] = "make-admin" };

    private async Task<HttpClient> EleniAsync()
    {
        HttpClient eleni = factory.CreateBrowser();
        await eleni.SignInAsync(Eleni);
        return eleni;
    }

    // A new person who joins Athens in these roles; approved unless said otherwise. Returns their user id and email.
    private async Task<(string Id, string Email)> NewMemberAsync(string firstName, bool approve, params MembershipRole[] roles)
    {
        HttpClient person = factory.CreateBrowser();
        string email = await person.RegisterNewUserAsync(firstName);
        foreach (MembershipRole role in roles)
        {
            await person.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = role.ToString() });
        }
        if (approve)
        {
            using IServiceScope scope = factory.Services.CreateScope();
            var memberships = scope.ServiceProvider.GetRequiredService<IMembershipService>();
            foreach (int id in factory.Query(db => db.Memberships.Where(m => m.User!.Email == email).Select(m => m.Id).ToList()))
            {
                Assert.True((await memberships.ApproveAsync(Athens, id, EleniId)).Succeeded);
            }
        }
        return (factory.Query(db => db.Users.Single(u => u.Email == email).Id), email);
    }

    private bool HasAdminRow(string userId, int organizationId) =>
        factory.Query(db => db.Memberships.Any(m => m.UserId == userId && m.OrganizationId == organizationId && m.Role == MembershipRole.Admin));

    private void TakeAdminRowsAway(string userId) =>
        factory.Query(db =>
        {
            db.Memberships.RemoveRange(db.Memberships.Where(m => m.UserId == userId && m.Role == MembershipRole.Admin));
            return db.SaveChanges();
        });

    private static async Task<string> HtmlAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    [Fact]
    public async Task MakingATeacherAnAdmin_GivesThemTheAdminPages_AndKeepsTheirTeaching()
    {
        var (userId, email) = await NewMemberAsync("Aris", approve: true, MembershipRole.Teacher);
        try
        {
            HttpClient eleni = await EleniAsync();
            string page = MakeAdminPage(Athens, userId);

            // Before: People links to the page; the person can't open the admin pages.
            Assert.Contains($"href=\"admin/{Athens}/members/{userId}/make-admin\"", await eleni.GetStringAsync($"/admin/{Athens}/members"));
            HttpClient aris = factory.CreateBrowser();
            await aris.SignInAsync(email);
            Assert.Equal("/account/access-denied", (await aris.GetAsync($"/admin/{Athens}/members")).RequestMessage!.RequestUri!.AbsolutePath);

            // The page says what an admin can do, and that they stay a teacher.
            string form = WebUtility.HtmlDecode(await eleni.GetStringAsync(page));
            Assert.Contains("Make Aris Tester an admin", form);
            Assert.Contains("set prices and discounts, add charges, record payments and waive fees.", form);
            Assert.Contains("They stay a teacher here, as now", form);

            HttpResponseMessage made = await eleni.SubmitFormAsync(page, page, Confirm);
            string members = await HtmlAsync(made);

            Assert.Equal($"/admin/{Athens}/members", made.RequestMessage!.RequestUri!.AbsolutePath);
            Assert.Contains("Aris Tester is now an admin here, and stays a teacher.", members);
            // People: both badges, and no Make admin link any more; Remove stays (for the teacher role).
            Assert.Matches(@"Aris Tester</span>\s*</span>\s*</td>\s*<td data-label=""Role""><span class=""role-badge role-admin"">Admin</span><span class=""role-badge role-teacher"">Teacher</span>", members);
            Assert.DoesNotContain($"members/{userId}/make-admin", members);
            Assert.Contains($"members/{userId}/remove", members);
            Assert.Equal(MembershipStatus.Active,
                factory.Query(db => db.Memberships.Single(m => m.UserId == userId && m.OrganizationId == Athens && m.Role == MembershipRole.Admin).Status));
            Assert.Equal(MembershipStatus.Active,
                factory.Query(db => db.Memberships.Single(m => m.UserId == userId && m.OrganizationId == Athens && m.Role == MembershipRole.Teacher).Status));

            // They're told on their bell and by email (email notifications step 4, Q1), and the admin pages open for
            // them now, with no new sign-in.
            Assert.Contains("Athens Drama School: you're now an admin there.", WebUtility.HtmlDecode(await aris.GetStringAsync("/notifications")));
            await factory.SendQueuedEmailsAsync();
            // (Their approval as a teacher, above, had its own email: step 7.)
            EmailMessage told = Assert.Single(factory.Emails.To(email), m => m.Subject.EndsWith("admin", StringComparison.Ordinal));
            Assert.Equal("Athens Drama School: you're now an admin", told.Subject);
            Assert.Contains($"http://localhost/admin/{Athens}/members", told.Body);
            HttpResponseMessage adminPages = await aris.GetAsync($"/admin/{Athens}/members");
            Assert.Equal(HttpStatusCode.OK, adminPages.StatusCode);
            Assert.Equal($"/admin/{Athens}/members", adminPages.RequestMessage!.RequestUri!.AbsolutePath);
            Assert.Equal(HttpStatusCode.OK, (await aris.GetAsync($"/admin/{Athens}/schedule")).StatusCode);
            Assert.Equal("/account/access-denied", (await aris.GetAsync($"/admin/{Patras}/members")).RequestMessage!.RequestUri!.AbsolutePath);

            // The remove page offers both ticks: Athens has another admin, so the Admin role can go too (B6 step 7).
            string remove = WebUtility.HtmlDecode(await eleni.GetStringAsync($"/admin/{Athens}/members/{userId}/remove"));
            Assert.Contains("id=\"role-teacher\"", remove);
            Assert.Contains("id=\"role-admin\"", remove);
            Assert.DoesNotContain("They stay an admin here", remove);

            // The page now says they're an admin already.
            Assert.Matches(@"<span[^>]*>Aris</span> is already an admin here\.", WebUtility.HtmlDecode(await eleni.GetStringAsync(page)));

            // Who made them an admin, and when (school time): "you" for Eleni, her name for Aris.
            string on = DateTime.UtcNow.ToSchoolTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
            Assert.Equal(EleniId, factory.Query(db => db.Memberships.Single(m => m.UserId == userId && m.OrganizationId == Athens && m.Role == MembershipRole.Admin).DecidedById));
            Assert.Matches($@"Aris Tester</span>.*?Made admin by you on {on}", Regex.Replace(members, @"\s+", " "));
            string arisView = Regex.Replace(WebUtility.HtmlDecode(await aris.GetStringAsync($"/admin/{Athens}/members")), @"\s+", " ");
            Assert.Matches($@"Made admin by <span[^>]*>Eleni Papadopoulou</span> on {on}", arisView);

            // Eleni makes someone else an admin: Aris, now another admin here, is told; Eleni isn't.
            var (secondId, _) = await NewMemberAsync("Zoe", approve: true, MembershipRole.Student);
            try
            {
                await eleni.SubmitFormAsync(MakeAdminPage(Athens, secondId), MakeAdminPage(Athens, secondId), Confirm);
                Assert.Contains("Athens Drama School: Eleni Papadopoulou made Zoe Tester an admin.",
                    WebUtility.HtmlDecode(await aris.GetStringAsync("/notifications")));
                Assert.Equal(0, factory.Query(db => db.Notifications.Count(n => n.UserId == EleniId && n.Text.Contains("Zoe Tester"))));
            }
            finally
            {
                TakeAdminRowsAway(secondId);
            }
        }
        finally
        {
            TakeAdminRowsAway(userId);
        }
    }

    // Approving through the Members page's Approve form (the /approve endpoint) records the admin who did it.
    [Fact]
    public async Task ApprovingThroughTheEndpoint_RecordsWhoDecided()
    {
        var (userId, _) = await NewMemberAsync("Antigoni", approve: false, MembershipRole.Student);
        int requestId = factory.Query(db => db.Memberships.Single(m => m.UserId == userId && m.OrganizationId == Athens).Id);
        HttpClient eleni = await EleniAsync();

        HttpResponseMessage approved = await eleni.SubmitFormAsync($"/admin/{Athens}/members", $"/admin/{Athens}/members/{requestId}/approve", []);

        Assert.Contains("Antigoni Tester is now a student here.", await HtmlAsync(approved));
        Membership row = factory.Query(db => db.Memberships.Single(m => m.Id == requestId));
        Assert.Equal((MembershipStatus.Active, EleniId), (row.Status, row.DecidedById));
    }

    // Who turned a request down, named on the request when it comes again (DecidedById), or neutral when unknown.
    [Fact]
    public async Task AskingAgainAfterATurnDown_NamesWhoTurnedItDown_WhenItsKnown()
    {
        var (userId, _) = await NewMemberAsync("Ermioni", approve: false, MembershipRole.Student);
        string dimitraId = factory.Query(db => db.Users.Single(u => u.Email == Dimitra).Id);
        DateTime rejectedAt = DateTime.UtcNow.AddDays(-1);
        string on = rejectedAt.ToSchoolTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
        void TurnedDownBy(string? decidedById) => factory.Query(db =>
        {
            Membership row = db.Memberships.Single(m => m.UserId == userId && m.OrganizationId == Athens);
            (row.LastRejectedAt, row.RejectionReason, row.DecidedById) = (rejectedAt, "Full", decidedById);
            return db.SaveChanges();
        });
        HttpClient eleni = await EleniAsync();
        async Task<string> MembersAsync() => Regex.Replace(WebUtility.HtmlDecode(await eleni.GetStringAsync($"/admin/{Athens}/members")), @"\s+", " ");

        TurnedDownBy(EleniId);
        Assert.Contains($"You turned down their last request on {on}", await MembersAsync());
        // Any other person who decided is named (here a demo account, as the name is all that matters).
        TurnedDownBy(dimitraId);
        Assert.Matches($@"<span[^>]*>Dimitra Chatoupi</span> turned down their last request on {on}", await MembersAsync());
        TurnedDownBy(null);
        Assert.Contains($"Their last request was turned down on {on}", await MembersAsync());
    }

    // Not an admin here: both pages refuse her outright, page and post (a token from a page she can open).
    [Fact]
    public async Task SomeoneWhoIsntAnAdminHere_IsRefusedBothPages()
    {
        HttpClient dimitra = factory.CreateBrowser();
        await dimitra.SignInAsync(Dimitra);
        var (target, _) = await NewMemberAsync("Pelagia", approve: true, MembershipRole.Student);
        string makeAdmin = MakeAdminPage(Athens, target), remove = $"/admin/{Athens}/members/{target}/remove";

        foreach (string page in new[] { makeAdmin, remove })
        {
            Assert.Equal("/account/access-denied", (await dimitra.GetAsync(page)).RequestMessage!.RequestUri!.AbsolutePath);
        }
        HttpResponseMessage postMakeAdmin = await dimitra.SubmitFormAsync("/account/profile", makeAdmin, new() { ["_handler"] = "make-admin" });
        Assert.Equal("/account/access-denied", postMakeAdmin.RequestMessage!.RequestUri!.AbsolutePath);
        HttpResponseMessage postRemove = await dimitra.SubmitFormPairsAsync("/account/profile", remove,
            [new("_handler", "remove-member"), new("Input.Roles", nameof(MembershipRole.Student))]);
        Assert.Equal("/account/access-denied", postRemove.RequestMessage!.RequestUri!.AbsolutePath);

        Assert.False(HasAdminRow(target, Athens));
        Assert.Equal(MembershipStatus.Active, factory.Query(db => db.Memberships.Single(m => m.UserId == target && m.OrganizationId == Athens).Status));
    }

    [Fact]
    public async Task PostingTwice_SaysTheyreAlreadyAnAdmin()
    {
        var (userId, _) = await NewMemberAsync("Melina", approve: true, MembershipRole.Student);
        try
        {
            HttpClient eleni = await EleniAsync();
            string page = MakeAdminPage(Athens, userId);
            // Both posts carry a token from the page as it was before the first one.
            string form = await eleni.GetStringAsync(page);
            string token = WebUtility.HtmlDecode(Regex.Match(form, """name="__RequestVerificationToken" value="([^"]+)" """.TrimEnd()).Groups[1].Value);
            FormUrlEncodedContent Post() => new([new("_handler", "make-admin"), new("__RequestVerificationToken", token)]);

            HttpResponseMessage first = await eleni.PostAsync(page, Post());
            HttpResponseMessage second = await eleni.PostAsync(page, Post());

            Assert.Contains("Melina Tester is now an admin here, and stays a student.", await HtmlAsync(first));
            Assert.Equal($"/admin/{Athens}/members", second.RequestMessage!.RequestUri!.AbsolutePath);
            Assert.Contains("Melina Tester is already an admin here.", await HtmlAsync(second));
            Assert.Equal(1, factory.Query(db => db.Notifications.Count(n => n.UserId == userId && n.Text.Contains("now an admin"))));
        }
        finally
        {
            TakeAdminRowsAway(userId);
        }
    }

    [Fact]
    public async Task AnotherOrganisationsMember_IsNotFound_AndACraftedPostChangesNothing()
    {
        HttpClient eleni = await EleniAsync();
        string elenaId = factory.Query(db => db.Users.Single(u => u.Email == Elena).Id);
        string crafted = MakeAdminPage(Athens, elenaId);

        Assert.Equal(HttpStatusCode.NotFound, (await eleni.GetAsync(crafted)).StatusCode);

        // A token from a real make-admin page here, posted to the address of Patras's teacher.
        var (ownTeacher, _) = await NewMemberAsync("Lefteris", approve: true, MembershipRole.Teacher);
        HttpResponseMessage post = await eleni.SubmitFormAsync(MakeAdminPage(Athens, ownTeacher), crafted, Confirm);

        Assert.Equal($"/admin/{Athens}/members", post.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("We couldn't find that person here.", await HtmlAsync(post));
        Assert.False(HasAdminRow(elenaId, Athens));
        Assert.False(HasAdminRow(elenaId, Patras));
        Assert.False(HasAdminRow(ownTeacher, Athens));

        // Under Patras's own address, the policy refuses Eleni outright: page and post.
        Assert.Equal("/account/access-denied", (await eleni.GetAsync(MakeAdminPage(Patras, elenaId))).RequestMessage!.RequestUri!.AbsolutePath);
        HttpResponseMessage underPatras = await eleni.SubmitFormAsync(MakeAdminPage(Athens, ownTeacher), MakeAdminPage(Patras, elenaId), Confirm);
        Assert.Equal("/account/access-denied", underPatras.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.False(HasAdminRow(elenaId, Patras));
    }

    [Fact]
    public async Task SomeoneOnlyWaitingForApproval_IsNotFound_AndACraftedPostIsRefused()
    {
        var (pending, _) = await NewMemberAsync("Kalliopi", approve: false, MembershipRole.Student);
        HttpClient eleni = await EleniAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await eleni.GetAsync(MakeAdminPage(Athens, pending))).StatusCode);
        Assert.DoesNotContain($"members/{pending}/make-admin", await eleni.GetStringAsync($"/admin/{Athens}/members"));

        var (ownStudent, _) = await NewMemberAsync("Nektarios", approve: true, MembershipRole.Student);
        HttpResponseMessage post = await eleni.SubmitFormAsync(MakeAdminPage(Athens, ownStudent), MakeAdminPage(Athens, pending), Confirm);

        Assert.Equal($"/admin/{Athens}/members", post.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("Kalliopi Tester isn't a teacher or student here.", await HtmlAsync(post));
        Assert.False(HasAdminRow(pending, Athens));
        Assert.Equal(MembershipStatus.Pending,
            factory.Query(db => db.Memberships.Single(m => m.UserId == pending && m.OrganizationId == Athens).Status));
    }
}
