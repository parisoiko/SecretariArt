using System.Net;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Integration;

// B6 step 1: the two gaps a Removed membership would fall through, on the real pages. There's no remove page yet
// (step 3), so the removal itself goes through the service.
[Collection(IntegrationTests.Name)]
public class MemberRemovalFlowTests(SecretariArtFactory factory)
{
    private const string Eleni = "eleni@demo.secretariart.app";
    private string EleniId => factory.Query(db => db.Users.Single(u => u.Email == Eleni).Id);

    private int Athens => factory.Query(db => db.Organizations.Single(o => o.Name == "Athens Drama School").Id);

    // A new person joins Athens as a student, Eleni approves, then removes them. Returns their browser and membership.
    // beforeRemoval runs once they're a student (to give them a charge, say).
    private async Task<(HttpClient Student, int MembershipId)> RemovedStudentAsync(
        string firstName, Func<IBillingService, string, Task>? beforeRemoval = null)
    {
        HttpClient student = factory.CreateBrowser();
        string email = await student.RegisterNewUserAsync(firstName);
        await student.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student) });
        Membership request = factory.Query(db => db.Memberships.Single(m => m.User!.Email == email));
        int membershipId = request.Id;
        string userId = request.UserId;
        string eleniId = factory.Query(db => db.Users.Single(u => u.Email == Eleni).Id);

        using IServiceScope scope = factory.Services.CreateScope();
        var memberships = scope.ServiceProvider.GetRequiredService<IMembershipService>();
        Assert.True((await memberships.ApproveAsync(Athens, membershipId, EleniId)).Succeeded);
        Assert.Contains("Athens Drama School", await student.GetStringAsync("/"));
        if (beforeRemoval != null)
        {
            await beforeRemoval(scope.ServiceProvider.GetRequiredService<IBillingService>(), userId);
        }
        ServiceResult removed = await memberships.RemoveAsync(Athens, userId, [MembershipRole.Student], eleniId);
        Assert.True(removed.Succeeded, removed.Error);
        return (student, membershipId);
    }

    [Fact]
    public async Task ARemovedStudentWhoOwes_StillReachesMyPayments_FromTheNavigationAndHome()
    {
        var (student, membershipId) = await RemovedStudentAsync("Vasso", async (billing, userId) =>
            Assert.True((await billing.AddChargeAsync(Athens, userId,
                new ChargeInput("Costume hire", 35, new DateOnly(2026, 12, 20)))).Succeeded));
        Assert.Equal(MembershipStatus.Removed, factory.Query(db => db.Memberships.Single(m => m.Id == membershipId).Status));

        HttpResponseMessage payments = await student.GetAsync("/payments");
        string page = WebUtility.HtmlDecode(await payments.Content.ReadAsStringAsync());
        string home = WebUtility.HtmlDecode(await student.GetStringAsync("/"));

        Assert.Equal("/payments", payments.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("Athens Drama School", page);
        Assert.Contains("Costume hire", page);
        Assert.Contains("href=\"payments\"", page);
        Assert.Contains("href=\"payments\"", home);
        // Not the newcomer's welcome, but the way back in stays.
        Assert.DoesNotContain("Join with an invite code", home);
        Assert.Contains("href=\"join\"", home);
        Assert.Contains("Join with a code", home);
    }

    [Fact]
    public async Task ARemovedStudent_KeepsTheBellAndTheirNotifications_EvenOnceRead()
    {
        var (student, membershipId) = await RemovedStudentAsync("Rena");
        string userId = factory.Query(db => db.Memberships.Single(m => m.Id == membershipId).UserId);
        factory.Query(db =>
        {
            db.Notifications.Add(new Notification
            {
                UserId = userId, OrganizationId = Athens, Text = "Athens Drama School: your check-in was cancelled.",
                CreatedAt = DateTime.UtcNow, ReadAt = DateTime.UtcNow,
            });
            return db.SaveChanges();
        });

        HttpResponseMessage page = await student.GetAsync("/notifications");
        string html = WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync());

        Assert.Equal("/notifications", page.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("your check-in was cancelled", html);
        Assert.Contains("href=\"notifications\"", WebUtility.HtmlDecode(await student.GetStringAsync("/")));
    }

    [Fact]
    public async Task ARemovedStudentsHome_DoesNotShowTheSchool_AsWaitingForApproval()
    {
        var (student, _) = await RemovedStudentAsync("Fotini");

        string home = WebUtility.HtmlDecode(await student.GetStringAsync("/"));

        Assert.DoesNotContain("Waiting for approval", home);
        Assert.DoesNotContain("Your requests", home);
        Assert.DoesNotContain("Athens Drama School", home);
    }

    [Fact]
    public async Task ACraftedApprove_DoesNotBringARemovedStudentBack()
    {
        var (_, membershipId) = await RemovedStudentAsync("Lambros");
        HttpClient eleni = factory.CreateBrowser();
        await eleni.SignInAsync(Eleni);

        HttpResponseMessage post = await eleni.SubmitFormAsync($"/admin/{Athens}/members", $"/admin/{Athens}/members/{membershipId}/approve", []);

        Assert.Contains("This request has already been handled.", WebUtility.HtmlDecode(await post.Content.ReadAsStringAsync()));
        Assert.Equal(MembershipStatus.Removed, factory.Query(db => db.Memberships.Single(x => x.Id == membershipId).Status));
    }

    // B6 step 2: a removed teacher's availability goes, the page stops offering the school, and the same post is refused.
    [Fact]
    public async Task ARemovedTeacher_LosesTheirAvailabilityThere_AndCanNoLongerPostIt()
    {
        HttpClient teacher = factory.CreateBrowser();
        string email = await teacher.RegisterNewUserAsync("Stelios");
        await teacher.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Teacher) });
        Membership request = factory.Query(db => db.Memberships.Single(m => m.User!.Email == email));
        string eleniId = factory.Query(db => db.Users.Single(u => u.Email == Eleni).Id);
        using IServiceScope scope = factory.Services.CreateScope();
        var memberships = scope.ServiceProvider.GetRequiredService<IMembershipService>();
        Assert.True((await memberships.ApproveAsync(Athens, request.Id, EleniId)).Succeeded);
        Dictionary<string, string> slot = new()
        {
            ["OrganizationId"] = Athens.ToString(), ["Day"] = nameof(DayOfWeek.Wednesday), ["From"] = "15:00", ["To"] = "19:00",
        };
        HttpResponseMessage saved = await teacher.SubmitFormAsync("/schedule?tab=availability", "/schedule/availability", slot);
        Assert.Contains("Saved: Wednesday 15:00–19:00.", WebUtility.HtmlDecode(await saved.Content.ReadAsStringAsync()));
        Assert.Contains($"id=\"availability-{Athens}\"", await teacher.GetStringAsync("/schedule?tab=availability"));

        ServiceResult removed = await memberships.RemoveAsync(Athens, request.UserId, [MembershipRole.Teacher], eleniId);
        Assert.True(removed.Succeeded, removed.Error);

        Assert.Equal(0, factory.Query(db => db.TeacherAvailability.Count(a => a.TeacherId == request.UserId)));
        Assert.DoesNotContain($"id=\"availability-{Athens}\"", await teacher.GetStringAsync("/schedule?tab=availability"));
        HttpResponseMessage refused = await teacher.SubmitFormAsync("/schedule?tab=availability", "/schedule/availability", slot);
        Assert.Contains(TestText.Schedule[AvailabilityService.NotATeacher].Value, WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()));
        Assert.Equal(0, factory.Query(db => db.TeacherAvailability.Count(a => a.TeacherId == request.UserId)));
    }
}
