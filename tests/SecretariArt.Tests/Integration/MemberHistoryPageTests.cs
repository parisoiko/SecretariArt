using System.Net;
using System.Text.RegularExpressions;
using SecretariArt.Models;

namespace SecretariArt.Tests.Integration;

// Membership history, step 4: a person's history page, through the real forms (join, turn down, ask again, approve,
// remove). For that school's admins only; anyone with no membership row at the school is "not found", the same as a
// made-up id. Tests that change things use people they made themselves.
[Collection(IntegrationTests.Name)]
public class MemberHistoryPageTests(SecretariArtFactory factory)
{
    private const string Eleni = "eleni@demo.secretariart.app";     // admin, Athens
    private const string Nikos = "nikos@demo.secretariart.app";     // admin, Patras
    private const string Dimitra = "dimitra@demo.secretariart.app"; // teacher Athens, student Patras
    private const string Giorgos = "giorgos@demo.secretariart.app"; // student, Athens
    private const string Katerina = "katerina@demo.secretariart.app"; // waiting, Athens
    private const string Elena = "elena@demo.secretariart.app";     // teacher, Patras only

    private int Athens => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
    private string Members => $"/admin/{Athens}/members";
    private string History(string userId) => $"{Members}/{userId}/history";
    private string UserId(string email) => factory.Query(db => db.Users.Single(u => u.Email == email).Id);

    private Membership MembershipOf(string email, MembershipRole role) =>
        factory.Query(db => db.Memberships.Single(m => m.User!.Email == email && m.OrganizationId == Athens && m.Role == role));

    private async Task<HttpClient> SignedInAsync(string email)
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInAsync(email);
        return browser;
    }

    private static async Task<string> TextAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    // The worded events, newest first, as the page lists them.
    private static List<string> Whats(string html) =>
        Regex.Matches(html, "<p class=\"history-what mb-0\">([^<]*)</p>").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();

    private static Task<HttpResponseMessage> AskAsync(HttpClient person, MembershipRole role) =>
        person.SubmitFormAsync("/join/ATHENS26", "/join/ATHENS26", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = role.ToString() });

    [Fact]
    public async Task EveryChange_IsListed_NewestFirst_WithWhoDidIt_AndTheReasonAsPlainText()
    {
        HttpClient student = factory.CreateBrowser();
        string email = await student.RegisterNewUserAsync("Ianthe");
        string userId = UserId(email);
        HttpClient eleni = await SignedInAsync(Eleni);
        const string reason = "<b>Full</b> & \"late\"";

        await AskAsync(student, MembershipRole.Student);
        int id = MembershipOf(email, MembershipRole.Student).Id;
        string rejectPage = $"{Members}/{id}/reject";
        await eleni.SubmitFormAsync(rejectPage, rejectPage, new() { ["_handler"] = "reject", ["Input.Reason"] = reason });
        // Past the wait before asking again after a turn-down.
        DateTime rejectedAt = factory.UtcNow - RejectionReasons.RejoinWait - TimeSpan.FromMinutes(1);
        factory.Query(db =>
        {
            Membership row = db.Memberships.Single(m => m.Id == id);
            row.LastRejectedAt = row.DecidedAt = rejectedAt;
            return db.SaveChanges();
        });
        await AskAsync(student, MembershipRole.Student);
        await eleni.SubmitFormAsync(Members, $"{Members}/{id}/approve", []);
        string removePage = $"{Members}/{userId}/remove";
        await eleni.SubmitFormPairsAsync(removePage, removePage, [new("_handler", "remove-member"), new("Input.Roles", "Student")]);

        // Members links to it from the Removed list.
        string members = await eleni.GetStringAsync(Members);
        Assert.Contains($"href=\"admin/{Athens}/members/{userId}/history\"", members[members.IndexOf(">Removed<", StringComparison.Ordinal)..]);

        HttpResponseMessage response = await eleni.GetAsync(History(userId));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string raw = await response.Content.ReadAsStringAsync();
        string html = WebUtility.HtmlDecode(raw);

        Assert.Contains("History: Ianthe Tester", html);
        Assert.Equal(
            ["Removed as a student", "Approved as a student", "Asked again to join as a student, after being turned down",
             "Request to join as a student turned down", "Asked to join as a student"],
            Whats(html));
        Assert.Equal(3, Regex.Matches(html, @"· </span>\s*<span>by you</span>").Count);
        // All recorded as they happened: no "earlier changes" note.
        Assert.DoesNotContain("weren't recorded one by one", html);
        // Their role now: removed.
        Assert.Matches(@"role-student"">Student</span>\s*<span class=""text-muted small"">removed</span>", html);

        // The reason as plain text, encoded, and nowhere but its line: no attribute, no island.
        Assert.Contains("Reason: “<b>Full</b> & \"late\"”", html);
        Assert.Contains("&lt;b&gt;Full&lt;/b&gt; &amp; ", raw);
        Assert.DoesNotContain("<b>Full</b>", raw);
        Assert.Single(Regex.Matches(raw, "Full"));
        Assert.DoesNotMatch("=\"[^\"]*Full", raw);
        // No address on the page, the person's or anyone's.
        Assert.DoesNotContain(email, raw);
        Assert.DoesNotContain(Eleni, raw);
    }

    [Fact]
    public async Task TheFirstAdmin_ReadsAsTheSchoolsApproval_AndOldRowsCarryTheNote()
    {
        HttpClient eleni = await SignedInAsync(Eleni);

        string own = WebUtility.HtmlDecode(await eleni.GetStringAsync(History(UserId(Eleni))));
        Assert.Contains("Made the first admin", own);
        Assert.Matches(@"· </span>\s*<span>when SecretariArt approved the school</span>", own);
        Assert.DoesNotContain("platform@", own);
        Assert.Contains("Earlier changes weren't recorded one by one; this is what was kept.", own);

        string giorgos = WebUtility.HtmlDecode(await eleni.GetStringAsync(History(UserId(Giorgos))));
        Assert.Contains("History: Giorgos", giorgos);
        Assert.Contains("Earlier changes weren't recorded one by one", giorgos);
        Assert.Contains("Approved as a student", giorgos);
        Assert.Contains("Asked to join as a student", giorgos);
    }

    [Fact]
    public async Task AnotherSchoolsEvents_NeverShow()
    {
        HttpClient eleni = await SignedInAsync(Eleni);
        string dimitra = WebUtility.HtmlDecode(await eleni.GetStringAsync(History(UserId(Dimitra))));

        // Her Athens teaching, never her Patras ballet.
        Assert.Contains("Approved as a teacher", dimitra);
        Assert.DoesNotContain(Whats(dimitra), what => what.Contains("student", StringComparison.Ordinal));
        Assert.DoesNotContain("role-student", dimitra);
    }

    [Fact]
    public async Task SomeoneWithNoMembershipHere_AndAMadeUpId_AreTheSameNotFound()
    {
        HttpClient eleni = await SignedInAsync(Eleni);

        string elenaId = UserId(Elena), madeUpId = Guid.NewGuid().ToString();
        HttpResponseMessage patrasOnly = await eleni.GetAsync(History(elenaId));
        HttpResponseMessage madeUp = await eleni.GetAsync(History(madeUpId));

        Assert.Equal(HttpStatusCode.NotFound, patrasOnly.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, madeUp.StatusCode);
        string a = await patrasOnly.Content.ReadAsStringAsync(), b = await madeUp.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Elena", a);
        // The same page, word for word, once the per-request tokens and the address asked for are set aside.
        static string Shape(string html, string id) => Regex.Replace(html.Replace(id, "{id}"), "value=\"[^\"]*\"", "");
        Assert.Equal(Shape(b, madeUpId), Shape(a, elenaId));
    }

    [Theory]
    [InlineData(Dimitra)]   // a teacher here
    [InlineData(Giorgos)]   // a student here
    [InlineData(Nikos)]     // another school's admin
    public async Task OnlyThisSchoolsAdmins_MayOpenIt(string email)
    {
        HttpClient browser = await SignedInAsync(email);
        HttpResponseMessage response = await browser.GetAsync(History(UserId(Giorgos)));
        Assert.Equal("/account/access-denied", response.RequestMessage!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Members_LinksEachPerson_ToTheirHistory()
    {
        HttpClient eleni = await SignedInAsync(Eleni);
        string members = await eleni.GetStringAsync(Members);

        // The people table (island) and the waiting list.
        Assert.Contains($"href=\"admin/{Athens}/members/{UserId(Giorgos)}/history\"", members);
        string waiting = members[..members.IndexOf("id=\"people\"", StringComparison.Ordinal)];
        Assert.Contains($"href=\"admin/{Athens}/members/{UserId(Katerina)}/history\"", waiting);
        // Katerina, still waiting, has a page of her own: she asked, nothing else.
        string katerina = WebUtility.HtmlDecode(await eleni.GetStringAsync(History(UserId(Katerina))));
        Assert.Equal(["Asked to join as a student"], Whats(katerina));
        Assert.Contains("waiting for approval", katerina);
    }

    [Fact]
    public async Task ATurnedDownRequest_LinksToTheHistory_FromItsList()
    {
        HttpClient person = factory.CreateBrowser();
        string email = await person.RegisterNewUserAsync("Theano");
        await AskAsync(person, MembershipRole.Teacher);
        HttpClient eleni = await SignedInAsync(Eleni);
        string rejectPage = $"{Members}/{MembershipOf(email, MembershipRole.Teacher).Id}/reject";
        await eleni.SubmitFormAsync(rejectPage, rejectPage, new() { ["_handler"] = "reject", ["Input.Reason"] = "No places this term" });

        string members = WebUtility.HtmlDecode(await eleni.GetStringAsync(Members));
        string turnedDown = members[members.IndexOf("Turned down recently", StringComparison.Ordinal)..];
        Assert.Contains($"href=\"admin/{Athens}/members/{UserId(email)}/history\"", turnedDown);
        Assert.Contains("aria-label=\"History: Theano Tester\"", turnedDown);
    }
}
