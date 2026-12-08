using System.Net;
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
            Assert.Equal("You're no longer an admin at Athens Drama School", Assert.Single(factory.Emails.To(ariadneEmail)).Subject);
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
