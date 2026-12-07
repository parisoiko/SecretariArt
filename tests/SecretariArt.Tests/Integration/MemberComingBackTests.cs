using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Integration;

// B6 step 5 (Q5): someone removed asks to join again with the invite link, the admin sees they were removed before,
// approves, and they're back with the role only. Through the real join, remove and approve forms; each test uses
// people it made itself, so the demo data the other tests read stays as it was.
[Collection(IntegrationTests.Name)]
public class MemberComingBackTests(SecretariArtFactory factory)
{
    private const string Eleni = "eleni@demo.secretariart.app";   // admin, Athens

    // The page writes dates in British English, whatever the server's culture.
    private static readonly System.Globalization.CultureInfo EnGb = System.Globalization.CultureInfo.GetCultureInfo("en-GB");

    private int Athens => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
    private string Members => $"/admin/{Athens}/members";

    private static async Task<string> HtmlAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    private async Task<HttpClient> SignedInAsync(string email)
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInAsync(email);
        return browser;
    }

    private Membership MembershipOf(string email, MembershipRole role) =>
        factory.Query(db => db.Memberships.Single(m => m.User!.Email == email && m.OrganizationId == Athens && m.Role == role));

    // The person asks with the invite link's form (/join/ATHENS26).
    private static async Task<string> AskWithTheLinkAsync(HttpClient person, MembershipRole role) =>
        await HtmlAsync(await person.SubmitFormAsync("/join/ATHENS26", "/join/ATHENS26",
            new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = role.ToString() }));

    // An admin presses Approve on the person's waiting request on Members.
    private async Task<string> ApproveAsync(HttpClient admin, int membershipId) =>
        await HtmlAsync(await admin.SubmitFormAsync(Members, $"{Members}/{membershipId}/approve", []));

    // An admin removes the person in this role through the remove page.
    private async Task<string> RemoveAsync(HttpClient admin, string userId, MembershipRole role)
    {
        string page = $"{Members}/{userId}/remove";
        return await HtmlAsync(await admin.SubmitFormPairsAsync(page, page,
            [new("_handler", "remove-member"), new("Input.Roles", role.ToString())]));
    }

    // Members' "Removed" list, from its summary to the end of the panel ("" when there's none).
    private static string RemovedList(string members)
    {
        int start = members.IndexOf("<span class=\"fw-semibold\">Removed</span>", StringComparison.Ordinal);
        return start < 0 ? "" : members[start..members.IndexOf("</details>", start, StringComparison.Ordinal)];
    }

    // The waiting request for this person on Members (its row, with any notes).
    private static string WaitingRow(string members, string fullName)
    {
        int name = members.IndexOf($">{fullName}</span> <span class=\"role-badge", StringComparison.Ordinal);
        Assert.True(name >= 0, $"No waiting request from {fullName}.");
        int start = members.LastIndexOf("<div class=\"request-row\">", name, StringComparison.Ordinal);
        int next = members.IndexOf("<div class=\"request-row\">", name, StringComparison.Ordinal);
        int end = members.IndexOf("</section>", name, StringComparison.Ordinal);
        return members[start..(next >= 0 && next < end ? next : end)];
    }

    [Fact]
    public async Task AStudentComesBack_WithTheInviteLink_AndIsApprovedWithoutTheirOldPlacesOrDiscounts()
    {
        HttpClient student = factory.CreateBrowser();
        string email = await student.RegisterNewUserAsync("Kleio");
        await student.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student) });
        HttpClient eleni = await SignedInAsync(Eleni);
        Assert.Contains("Kleio Tester is now a student here.", await ApproveAsync(eleni, MembershipOf(email, MembershipRole.Student).Id));
        string userId = MembershipOf(email, MembershipRole.Student).UserId;

        // A place in a group, a discount and a charge, as a student would have.
        CourseGroup group = factory.Query(db => db.CourseGroups.First(g => g.OrganizationId == Athens));
        factory.Query(db =>
        {
            db.Enrolments.Add(new Enrolment { OrganizationId = Athens, StudentId = userId, CourseId = group.CourseId, GroupId = group.Id });
            db.StudentDiscounts.Add(new StudentDiscount { OrganizationId = Athens, StudentId = userId, Percent = 10, Reason = "Early bird" });
            return db.SaveChanges();
        });
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            var billing = scope.ServiceProvider.GetRequiredService<IBillingService>();
            Assert.True((await billing.AddChargeAsync(Athens, userId, new ChargeInput("Costume hire", 35, new DateOnly(2026, 12, 20)))).Succeeded);
        }
        Assert.Contains("Kleio Tester is no longer a student here.", await RemoveAsync(eleni, userId, MembershipRole.Student));
        Assert.Contains("Kleio Tester", RemovedList(await eleni.GetStringAsync(Members)));
        DateTime removedAt = MembershipOf(email, MembershipRole.Student).RemovedAt!.Value;

        // She asks again with the invite link: her Home shows the request waiting, as for anyone.
        string home = await AskWithTheLinkAsync(student, MembershipRole.Student);
        Assert.Contains("Request sent. Athens Drama School will confirm your membership.", home);
        Assert.Contains("Waiting for approval", home);
        Assert.Equal(MembershipStatus.Pending, MembershipOf(email, MembershipRole.Student).Status);

        // Eleni sees she removed her before, on Members (waiting, not in the Removed list) and on Home.
        string members = WebUtility.HtmlDecode(await eleni.GetStringAsync(Members));
        string row = WaitingRow(members, "Kleio Tester");
        Assert.Matches($@"You removed them\s+on {removedAt.ToSchoolTime().ToString("d MMM yyyy", EnGb)}", row);
        Assert.Contains("Approving doesn't bring back their old places, discounts or groups.", row);
        Assert.DoesNotContain("turned down", row);
        Assert.DoesNotContain("Kleio Tester", RemovedList(members));
        Assert.Matches(@"Kleio Tester</span> wants to join as a student</p>\s*<p class=""request-meta"">.*? · removed before</p>",
            WebUtility.HtmlDecode(await eleni.GetStringAsync("/")));

        // Approved: a student again, with nothing of before but what she owes.
        Assert.Contains("Kleio Tester is now a student here.", await ApproveAsync(eleni, MembershipOf(email, MembershipRole.Student).Id));
        Assert.Equal(MembershipStatus.Active, MembershipOf(email, MembershipRole.Student).Status);
        Assert.Equal(0, factory.Query(db => db.Enrolments.Count(e => e.StudentId == userId)));
        Assert.Equal(0, factory.Query(db => db.StudentDiscounts.Count(d => d.StudentId == userId)));
        HttpResponseMessage payments = await student.GetAsync("/payments");
        Assert.Equal(HttpStatusCode.OK, payments.StatusCode);
        Assert.Contains("Costume hire", await HtmlAsync(payments));
        Assert.Contains("Athens Drama School", WebUtility.HtmlDecode(await student.GetStringAsync("/")));
        Assert.DoesNotContain("Waiting for approval", WebUtility.HtmlDecode(await student.GetStringAsync("/")));
        // Back in the People table, out of Waiting and Removed.
        members = WebUtility.HtmlDecode(await eleni.GetStringAsync(Members));
        Assert.DoesNotContain("Kleio Tester", RemovedList(members));
        Assert.Contains($"href=\"admin/{Athens}/members/{userId}/remove\"", members);
        Assert.DoesNotMatch($@"Kleio Tester</span> <span class=""role-badge", members);
    }

    [Fact]
    public async Task ATeacherRemovedByAnotherAdmin_IsNamedOnTheRequest_AndCanPostAvailabilityOnceBack()
    {
        // A second admin at Athens (made directly: making admins is step 6), who does the removal.
        HttpClient other = factory.CreateBrowser();
        string otherEmail = await other.RegisterNewUserAsync("Myrto");
        string otherId = factory.Query(db => db.Users.Single(u => u.Email == otherEmail).Id);
        int otherAdmin = factory.Query(db =>
        {
            var admin = new Membership
            {
                UserId = otherId, OrganizationId = Athens, Role = MembershipRole.Admin, Status = MembershipStatus.Active,
                RequestedAt = DateTime.UtcNow, DecidedAt = DateTime.UtcNow,
            };
            db.Memberships.Add(admin);
            db.SaveChanges();
            return admin.Id;
        });
        try
        {
            HttpClient teacher = factory.CreateBrowser();
            string email = await teacher.RegisterNewUserAsync("Anthi");
            await teacher.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Teacher) });
            HttpClient eleni = await SignedInAsync(Eleni);
            await ApproveAsync(eleni, MembershipOf(email, MembershipRole.Teacher).Id);
            string userId = MembershipOf(email, MembershipRole.Teacher).UserId;
            Dictionary<string, string> slot = new()
            {
                ["OrganizationId"] = Athens.ToString(), ["Day"] = nameof(DayOfWeek.Wednesday), ["From"] = "15:00", ["To"] = "19:00",
            };
            Assert.Contains("Saved: Wednesday 15:00–19:00.",
                await HtmlAsync(await teacher.SubmitFormAsync("/schedule?tab=availability", "/schedule/availability", slot)));

            await other.SignInAsync(otherEmail);
            Assert.Contains("Anthi Tester is no longer a teacher here.", await RemoveAsync(other, userId, MembershipRole.Teacher));
            Assert.Equal(0, factory.Query(db => db.TeacherAvailability.Count(a => a.TeacherId == userId)));

            Assert.Contains("Waiting for approval", await AskWithTheLinkAsync(teacher, MembershipRole.Teacher));
            DateTime removedAt = MembershipOf(email, MembershipRole.Teacher).RemovedAt!.Value;

            // Eleni didn't remove her, so the note names who did; the other admin reads "You".
            Assert.Matches($@"Myrto Tester</span> removed them\s+on {removedAt.ToSchoolTime().ToString("d MMM yyyy", EnGb)}",
                WaitingRow(WebUtility.HtmlDecode(await eleni.GetStringAsync(Members)), "Anthi Tester"));
            Assert.Matches(@"You removed them\s+on ", WaitingRow(WebUtility.HtmlDecode(await other.GetStringAsync(Members)), "Anthi Tester"));

            Assert.Contains("Anthi Tester is now a teacher here.", await ApproveAsync(eleni, MembershipOf(email, MembershipRole.Teacher).Id));

            // Back with nothing: no groups, no course lists, no availability; but posting it works again.
            Assert.Equal(0, factory.Query(db => db.CourseGroups.Count(g => g.TeacherId == userId)));
            Assert.Equal(0, factory.Query(db => db.CourseTeachers.Count(t => t.TeacherId == userId)));
            Assert.Equal(0, factory.Query(db => db.TeacherAvailability.Count(a => a.TeacherId == userId)));
            Assert.Contains($"id=\"availability-{Athens}\"", await teacher.GetStringAsync("/schedule?tab=availability"));
            Assert.Contains("Saved: Wednesday 15:00–19:00.",
                await HtmlAsync(await teacher.SubmitFormAsync("/schedule?tab=availability", "/schedule/availability", slot)));
            Assert.Equal(1, factory.Query(db => db.TeacherAvailability.Count(a => a.TeacherId == userId && a.OrganizationId == Athens)));
        }
        finally
        {
            // Athens goes back to one admin, for the tests that count on it.
            factory.Query(db =>
            {
                db.Memberships.Remove(db.Memberships.Single(m => m.Id == otherAdmin));
                return db.SaveChanges();
            });
        }
    }

    [Fact]
    public async Task SomeoneRemovedThenTurnedDown_ShowsBothNotes_WhenTheyAskAgain()
    {
        HttpClient student = factory.CreateBrowser();
        string email = await student.RegisterNewUserAsync("Danae");
        await student.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student) });
        HttpClient eleni = await SignedInAsync(Eleni);
        await ApproveAsync(eleni, MembershipOf(email, MembershipRole.Student).Id);
        await RemoveAsync(eleni, MembershipOf(email, MembershipRole.Student).UserId, MembershipRole.Student);
        await AskWithTheLinkAsync(student, MembershipRole.Student);
        int id = MembershipOf(email, MembershipRole.Student).Id;
        string rejectPage = $"{Members}/{id}/reject";
        await eleni.SubmitFormAsync(rejectPage, rejectPage, new() { ["_handler"] = "reject", ["Input.Reason"] = "The class is full" });
        Assert.Equal(MembershipStatus.Rejected, MembershipOf(email, MembershipRole.Student).Status);

        // Turned down: listed there, not under Removed; her Home says so, and asking again at once must wait.
        string members = WebUtility.HtmlDecode(await eleni.GetStringAsync(Members));
        Assert.DoesNotContain("Danae Tester", RemovedList(members));
        Assert.Contains("Danae Tester", members[members.IndexOf("Turned down recently", StringComparison.Ordinal)..]);
        Assert.Contains("turned down your request a moment ago", await AskWithTheLinkAsync(student, MembershipRole.Student));

        // After the wait, the request carries both: removed before, and turned down before (with the reason).
        DateTime rejectedAt = DateTime.UtcNow - RejectionReasons.RejoinWait - TimeSpan.FromMinutes(1);
        factory.Query(db =>
        {
            Membership row = db.Memberships.Single(m => m.Id == id);
            row.LastRejectedAt = row.DecidedAt = rejectedAt;
            return db.SaveChanges();
        });
        Assert.Contains("Waiting for approval", await AskWithTheLinkAsync(student, MembershipRole.Student));
        string row = WaitingRow(WebUtility.HtmlDecode(await eleni.GetStringAsync(Members)), "Danae Tester");
        Assert.Matches(@"You removed them\s+on ", row);
        Assert.Matches($@"You turned down their last request on {rejectedAt.ToSchoolTime().ToString("d MMM yyyy", EnGb)}", row);
        Assert.Contains("Reason: “The class is full”", row);
        Assert.Matches(@"Danae Tester</span> wants to join as a student</p>\s*<p class=""request-meta"">.*? · removed before · turned down before</p>",
            WebUtility.HtmlDecode(await eleni.GetStringAsync("/")));
    }
}
