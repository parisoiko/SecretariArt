using System.Net;
using System.Text.RegularExpressions;
using SecretariArt.Models;
using SecretariArt.Services;
using static SecretariArt.Tests.Integration.FieldErrorAssertions;

namespace SecretariArt.Tests.Integration;

// The two journeys of milestone 1: an organisation is requested and approved; people join it with its invite code.
[Collection(IntegrationTests.Name)]
public class OrganizationFlowTests(SecretariArtFactory factory) : IAsyncLifetime
{
    // Tests here pin demo people's languages (SignInReadingAsync saves them on the account): each test puts them
    // back as they were, so the shared database keeps the demo's seeded languages between tests and classes.
    private IDisposable? _languages;

    public Task InitializeAsync()
    {
        _languages = factory.KeepingLanguages();
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _languages?.Dispose();
        return Task.CompletedTask;
    }

    private const string PlatformAdmin = "platform@demo.secretariart.app";

    private int OrganizationId(string name) => factory.Query(db => db.Organizations.Single(o => o.Name == name).Id);

    [Fact]
    public async Task RequestedOrganisation_IsApprovedByThePlatformAdmin_AndTheRequesterBecomesItsAdmin()
    {
        HttpClient owner = factory.CreateBrowser();
        await owner.RegisterNewUserAsync("Marina");
        string name = $"Studio {Guid.NewGuid():N}"[..20];

        HttpResponseMessage sent = await owner.SubmitFormAsync("/organizations/request", "/organizations/request", new()
        {
            ["Input.Name"] = name, ["Input.Type"] = nameof(OrganizationType.DanceSchool), ["Input.City"] = "Volos",
            ["Input.ContactEmail"] = "office@studio.example",
        });
        string home = await sent.Content.ReadAsStringAsync();
        Assert.Contains("We&#x27;ve received your request", home);
        Assert.Contains("Under review", home);

        HttpClient platform = factory.CreateBrowser();
        await platform.SignInAsync(PlatformAdmin);
        Assert.Contains(name, await platform.GetStringAsync("/platform/organizations"));
        int id = OrganizationId(name);
        // One "approve" form for the page; the clicked row's button sends its id.
        HttpResponseMessage approvedPage = await platform.SubmitFormAsync("/platform/organizations", "/platform/organizations", new()
        {
            ["_handler"] = "approve", ["ApproveId"] = id.ToString(),
        });
        Assert.Contains("Organisation approved.", await approvedPage.Content.ReadAsStringAsync());

        Organization approved = factory.Query(db => db.Organizations.Single(o => o.Id == id));
        Assert.Equal(OrganizationStatus.Active, approved.Status);
        Assert.Matches("^[A-Z2-9]{8}$", approved.InviteCode);

        string ownerHome = await owner.GetStringAsync("/");
        Assert.Contains(name, ownerHome);
        Assert.Contains(">Admin<", ownerHome);
        Assert.Contains("Administration", ownerHome);
        string members = await owner.GetStringAsync($"/admin/{id}/members");
        Assert.Contains(approved.InviteCode!, members);
        // The copy button (a WebAssembly island since step 20) gets the link as a parameter: serialised into the page's
        // component marker as JSON, base64-encoded ("parameterValues").
        string parameters = string.Join(" ", Regex.Matches(members, "\"parameterValues\":\"([^\"]+)\"")
            .Select(m => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[1].Value))));
        Assert.Contains($"http://localhost/join/{approved.InviteCode}", parameters);
    }

    [Fact]
    public async Task ApprovingAnUnknownOrDecidedRequest_ChangesNothing_AndSaysSo()
    {
        HttpClient platform = factory.CreateBrowser();
        await platform.SignInAsync(PlatformAdmin);
        int athens = OrganizationId("Athens Drama School");

        // A button value edited by hand: the "approve" form is always on the page, so the service answers.
        foreach ((int id, string answer) in new[] { (999999, "We couldn&#x27;t find that request."), (athens, "This request has already been handled.") })
        {
            HttpResponseMessage response = await platform.SubmitFormAsync("/platform/organizations", "/platform/organizations", new()
            {
                ["_handler"] = "approve", ["ApproveId"] = id.ToString(),
            });
            Assert.Equal("/platform/organizations", response.RequestMessage!.RequestUri!.AbsolutePath);
            Assert.Contains(answer, await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task PlatformPages_AreOnlyForPlatformAdmins()
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInAsync("eleni@demo.secretariart.app");

        HttpResponseMessage response = await browser.GetAsync("/platform/organizations");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode); // the access-denied page
        Assert.Contains("have access to this page", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task JoiningWithTheInviteCode_WaitsForTheAdmin_ThenGivesAccess()
    {
        HttpClient student = factory.CreateBrowser();
        string email = await student.RegisterNewUserAsync("Lydia");

        HttpResponseMessage sent = await student.SubmitFormAsync("/join", "/join", new()
        {
            ["Input.InviteCode"] = "athens26", ["Input.Role"] = nameof(MembershipRole.Student),
        });
        string home = await sent.Content.ReadAsStringAsync();
        Assert.Contains("Athens Drama School will confirm your membership", home);
        Assert.Contains("Waiting for approval", home);
        Assert.DoesNotContain("href=\"schedule\"", home);

        HttpClient admin = factory.CreateBrowser();
        await admin.SignInAsync("eleni@demo.secretariart.app");
        int athens = OrganizationId("Athens Drama School");
        Assert.Contains("Lydia Tester", await admin.GetStringAsync($"/admin/{athens}/members"));
        int membershipId = factory.Query(db => db.Memberships.Single(m => m.User!.Email == email).Id);
        await admin.SubmitFormAsync($"/admin/{athens}/members", $"/admin/{athens}/members/{membershipId}/approve", []);

        string after = await student.GetStringAsync("/");
        Assert.Contains("href=\"schedule\"", after);
        Assert.Contains(">Student<", after);
    }

    [Fact]
    public async Task Joining_WithAnUnknownCode_ExplainsTheProblem()
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.RegisterNewUserAsync("Kostas");

        HttpResponseMessage response = await browser.SubmitFormAsync("/join", "/join", new()
        {
            ["Input.InviteCode"] = "NOPE2345", ["Input.Role"] = nameof(MembershipRole.Teacher),
        });

        // The code's refusal, under the code, with no alert (milestone 8).
        string page = await response.Content.ReadAsStringAsync();
        AssertErrorsLinked(page, new Dictionary<string, string> { ["invite-code"] = "That invite code doesn't match any organisation." });
        AssertNoFormAlert(page);

        // Already a member: another role or another code could be the fix, so it's the form's, in the alert.
        HttpClient giorgos = factory.CreateBrowser();
        await giorgos.SignInReadingAsync("giorgos@demo.secretariart.app", Languages.English);
        HttpResponseMessage member = await giorgos.SubmitFormAsync("/join", "/join", new()
        {
            ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student),
        });
        AssertFormAlert(await member.Content.ReadAsStringAsync(), "You're already a student at Athens Drama School.");
    }

    // Milestone 8: a name already taken is the name's refusal; too many requests waiting is about no field.
    [Fact]
    public async Task RequestingAnOrganisation_PutsATakenNameUnderName_AndTooManyRequestsInTheAlert()
    {
        HttpClient browser = factory.CreateBrowser();
        string email = await browser.RegisterNewUserAsync("Ilias");
        Dictionary<string, string> Request(string name) => new()
        {
            ["Input.Name"] = name, ["Input.Type"] = nameof(OrganizationType.Conservatoire), ["Input.City"] = "Volos", ["Input.ContactEmail"] = "office@volos.example",
        };

        HttpResponseMessage taken = await browser.SubmitFormAsync("/organizations/request", "/organizations/request", Request("athens drama school"));
        string page = await taken.Content.ReadAsStringAsync();
        AssertErrorsLinked(page, new Dictionary<string, string> { ["name"] = "An organisation with this name already exists" });
        AssertNoFormAlert(page);

        string userId = factory.Query(db => db.Users.Single(u => u.Email == email).Id);
        factory.Query(db =>
        {
            for (int i = 0; i < SecretariArt.Services.OrganizationService.MaxPendingRequestsPerUser; i++)
            {
                db.Organizations.Add(new Organization
                {
                    Name = $"Waiting {Guid.NewGuid():N}"[..20], City = "Volos", ContactEmail = "office@volos.example", RequestedById = userId,
                });
            }
            return db.SaveChanges();
        });
        try
        {
            HttpResponseMessage tooMany = await browser.SubmitFormAsync("/organizations/request", "/organizations/request", Request($"Volos {Guid.NewGuid():N}"[..14]));
            AssertFormAlert(await tooMany.Content.ReadAsStringAsync(), "You already have 3 requests waiting for approval.");
        }
        finally
        {
            factory.Query(db =>
            {
                db.Organizations.RemoveRange(db.Organizations.Where(o => o.RequestedById == userId));
                return db.SaveChanges();
            });
        }
    }

    [Fact]
    public async Task InviteLink_SendsNewVisitorsToRegister_AndBack()
    {
        HttpResponseMessage response = await factory.CreateBrowser(followRedirects: false).GetAsync("/join/PATRAS26");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        // NavigateTo answers with an absolute address (http://localhost/…), where MVC wrote a path.
        Assert.Equal("/account/register?returnUrl=%2Fjoin%2FPATRAS26", response.Headers.Location!.PathAndQuery);

        HttpClient signedIn = factory.CreateBrowser();
        await signedIn.RegisterNewUserAsync("Stella");
        Assert.Contains("Join Patras Dance Studio", await signedIn.GetStringAsync("/join/PATRAS26"));
    }

    [Fact]
    public async Task AnAdmin_ApprovesAJoinRequestFromHome_AndComesBackHome()
    {
        HttpClient newcomer = factory.CreateBrowser();
        string email = await newcomer.RegisterNewUserAsync("Thalia");
        await newcomer.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student) });
        Assert.Contains("Waiting for approval", await newcomer.GetStringAsync("/"));

        HttpClient eleni = factory.CreateBrowser();
        await eleni.SignInAsync("eleni@demo.secretariart.app");
        string eleniHome = WebUtility.HtmlDecode(await eleni.GetStringAsync("/"));
        Assert.Contains("wants to join as a student", eleniHome);
        Assert.Contains("aria-label=\"Approve Thalia Tester\"", eleniHome);

        // Home's Approve is a plain form posting to the MVC action, with the token from <AntiforgeryToken />.
        int athens = OrganizationId("Athens Drama School");
        int request = factory.Query(db => db.Memberships.Single(m => m.User!.Email == email).Id);
        HttpResponseMessage approved = await eleni.SubmitFormAsync("/", $"/admin/{athens}/members/{request}/approve?returnUrl=%2F", []);

        string home = WebUtility.HtmlDecode(await approved.Content.ReadAsStringAsync());
        Assert.Equal("/", approved.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("Thalia Tester is now a student here.", home);
        Assert.DoesNotContain("Approve Thalia Tester", home);
        Assert.Equal(MembershipStatus.Active, factory.Query(db => db.Memberships.Single(m => m.Id == request).Status));
    }

    [Fact]
    public async Task AnAdmin_CannotManageAnotherOrganisation()
    {
        HttpClient patrasAdmin = factory.CreateBrowser();
        await patrasAdmin.SignInAsync("nikos@demo.secretariart.app");
        int athens = OrganizationId("Athens Drama School");

        string page = await patrasAdmin.GetStringAsync($"/admin/{athens}/members");
        Assert.Contains("have access to this page", page);

        // Even a hand-made POST (with a valid token from his own page) is refused.
        int katerina = factory.Query(db => db.Memberships.Single(m => m.User!.Email == "katerina@demo.secretariart.app").Id);
        int patras = OrganizationId("Patras Dance Studio");
        HttpResponseMessage post = await patrasAdmin.SubmitFormAsync(
            $"/admin/{patras}/members", $"/admin/{athens}/members/{katerina}/approve", []);
        Assert.Contains("have access to this page", await post.Content.ReadAsStringAsync());
        Assert.Equal(MembershipStatus.Pending, factory.Query(db => db.Memberships.Single(m => m.Id == katerina).Status));
    }

    [Fact]
    public async Task TwoRolesInOneOrganisation_ShowAsOneCard_AndOneMembersRow()
    {
        HttpClient person = factory.CreateBrowser();
        string email = await person.RegisterNewUserAsync("Stavros");
        foreach (string role in new[] { nameof(MembershipRole.Teacher), nameof(MembershipRole.Student) })
        {
            await person.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = role });
        }

        HttpClient admin = factory.CreateBrowser();
        await admin.SignInAsync("eleni@demo.secretariart.app");
        int athens = OrganizationId("Athens Drama School");
        foreach (int id in factory.Query(db => db.Memberships.Where(m => m.User!.Email == email).Select(m => m.Id).ToList()))
        {
            await admin.SubmitFormAsync($"/admin/{athens}/members", $"/admin/{athens}/members/{id}/approve", []);
        }

        string home = await person.GetStringAsync("/");
        Assert.Single(Regex.Matches(home, ">Athens Drama School</h3>"));
        Assert.Contains(">Teacher<", home);
        Assert.Contains(">Student<", home);

        string members = await admin.GetStringAsync($"/admin/{athens}/members");
        // One row (the email also sits in the row's search key, so count it where it's shown).
        // Shown with line-break hints (Html.Email): before the "@" and each ".".
        string shown = email.Replace("@", "<wbr>@").Replace(".", "<wbr>.");
        Assert.Single(Regex.Matches(members, ">" + Regex.Escape(shown)));
    }

    [Fact]
    public async Task ARejectedRequest_IsListedAndCanBeApprovedAfterAll()
    {
        HttpClient student = factory.CreateBrowser();
        string email = await student.RegisterNewUserAsync("Irini");
        await student.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student) });
        int requestId = factory.Query(db => db.Memberships.Single(m => m.User!.Email == email).Id);

        HttpClient admin = factory.CreateBrowser();
        await admin.SignInAsync("eleni@demo.secretariart.app");
        int athens = OrganizationId("Athens Drama School");
        string membersUrl = $"/admin/{athens}/members";

        // Reject has its own page, naming the person, and refuses to go ahead without a reason.
        string rejectUrl = $"{membersUrl}/{requestId}/reject";
        string rejectPage = await admin.GetStringAsync(rejectUrl);
        Assert.Contains("Reject Irini Tester&#x27;s request", rejectPage);
        // A Blazor page in the admin layout (MemberReject.razor): the sidebar, one heading, the skip link past the sidebar.
        Assert.Contains("class=\"admin-nav\"", rejectPage);
        Assert.Single(Regex.Matches(rejectPage, "<h1"));
        Assert.Contains($"href=\"{rejectUrl}#admin-content\"", rejectPage);
        Assert.Contains("id=\"admin-content\"", rejectPage);
        string noReason = await (await admin.SubmitFormAsync(rejectUrl, rejectUrl, new() { ["Input.Reason"] = " " }))
            .Content.ReadAsStringAsync();
        Assert.Contains("Give a reason, so they know why.", noReason);
        Assert.Equal(MembershipStatus.Pending, factory.Query(db => db.Memberships.Single(m => m.Id == requestId).Status));

        string afterReject = await (await admin.SubmitFormAsync(rejectUrl, rejectUrl, new() { ["Input.Reason"] = "Our spring classes are full." }))
            .Content.ReadAsStringAsync();
        Assert.Contains("Irini Tester&#x27;s request to join as a student was turned down", afterReject);
        Assert.Contains("under Turned down recently", afterReject);  // the section's name on Members (QA, B2)
        Assert.Contains("Our spring classes are full.", afterReject);
        Assert.Contains("Approve after all", afterReject);

        // The person sees the reason, and has to wait before asking again.
        Assert.Contains("Reason: “Our spring classes are full.”", WebUtility.HtmlDecode(await student.GetStringAsync("/")));
        // They're told, on the bell and by email, with the reason (email notifications step 7); the admin isn't.
        Assert.Contains("Athens Drama School: your request to join as a student was turned down. The reason given: “Our spring classes are full.”",
            WebUtility.HtmlDecode(await student.GetStringAsync("/notifications")));
        await factory.SendQueuedEmailsAsync();
        EmailMessage turnedDown = Assert.Single(factory.Emails.To(email));
        Assert.Equal("Athens Drama School: your request to join was turned down", turnedDown.Subject);
        Assert.Contains("The reason given: “Our spring classes are full.”", turnedDown.Body);
        Assert.Contains("Your schools and requests are on your Home page:\nhttp://localhost/\n", turnedDown.Body);
        string tooSoon = await (await student.SubmitFormAsync("/join", "/join", new()
        {
            ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student),
        })).Content.ReadAsStringAsync();
        Assert.Contains("You can ask again in 10 minutes.", tooSoon);

        string afterApprove = await (await admin.SubmitFormAsync(membersUrl, $"{membersUrl}/{requestId}/approve", []))
            .Content.ReadAsStringAsync();
        Assert.Contains("Irini Tester is now a student here.", afterApprove);
        Assert.Equal(MembershipStatus.Active, factory.Query(db => db.Memberships.Single(m => m.Id == requestId).Status));
        await factory.SendQueuedEmailsAsync();
        Assert.Equal(["Athens Drama School: your request to join was turned down", "Athens Drama School: your request to join was approved"],
            factory.Emails.To(email).Select(m => m.Subject));
    }

    // QA E1: Reject pressed on a page opened before the request was approved elsewhere (another tab, another admin).
    // Not a bare 400: Members says it was handled, the request stays approved, and only the approval is emailed.
    [Fact]
    public async Task RejectOnAnOutOfDatePage_SaysTheRequestWasHandled_AndChangesNothing()
    {
        HttpClient student = factory.CreateBrowser();
        string email = await student.RegisterNewUserAsync("Ilektra");
        await student.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student) });
        int requestId = factory.Query(db => db.Memberships.Single(m => m.User!.Email == email).Id);

        HttpClient admin = factory.CreateBrowser();
        await admin.SignInAsync("eleni@demo.secretariart.app");
        int athens = OrganizationId("Athens Drama School");
        string membersUrl = $"/admin/{athens}/members";
        string rejectUrl = $"{membersUrl}/{requestId}/reject";
        string stalePage = await admin.GetStringAsync(rejectUrl);

        await admin.SubmitFormAsync(membersUrl, $"{membersUrl}/{requestId}/approve", []);
        await factory.SendQueuedEmailsAsync();
        Assert.Single(factory.Emails.To(email));

        HttpResponseMessage response = await PostStaleAsync(admin, stalePage, rejectUrl, "reject", new() { ["Input.Reason"] = "Classes are full." });

        string page = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(membersUrl, response.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("This request has already been handled.", page);
        Assert.DoesNotContain("alert-success", page);
        Assert.Equal(MembershipStatus.Active, factory.Query(db => db.Memberships.Single(m => m.Id == requestId).Status));
        await factory.SendQueuedEmailsAsync();
        Assert.Equal(["Athens Drama School: your request to join was approved"], factory.Emails.To(email).Select(m => m.Subject));
    }

    // The same on the platform's reject page: an organisation request turned down in another tab.
    [Fact]
    public async Task PlatformRejectOnAnOutOfDatePage_SaysTheRequestWasHandled_AndChangesNothing()
    {
        HttpClient requester = factory.CreateBrowser();
        string requesterEmail = await requester.RegisterNewUserAsync("Lambros");
        string name = $"Kiln {Guid.NewGuid():N}"[..20];
        await requester.SubmitFormAsync("/organizations/request", "/organizations/request", new()
        {
            ["Input.Name"] = name, ["Input.Type"] = nameof(OrganizationType.Atelier), ["Input.City"] = "Lamia",
            ["Input.ContactEmail"] = "office@kiln.example",
        });
        int id = OrganizationId(name);

        HttpClient platform = factory.CreateBrowser();
        await platform.SignInAsync(PlatformAdmin);
        string rejectUrl = $"/platform/organizations/{id}/reject";
        string stalePage = await platform.GetStringAsync(rejectUrl);
        await platform.SubmitFormAsync(rejectUrl, rejectUrl, new() { ["Input.Reason"] = "Please use the official name." });
        await factory.SendQueuedEmailsAsync();
        Assert.Single(factory.Emails.To(requesterEmail));

        HttpResponseMessage response = await PostStaleAsync(platform, stalePage, rejectUrl, "reject", new() { ["Input.Reason"] = "A second reason." });

        string page = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("/platform/organizations", response.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("This request has already been handled.", page);
        Assert.DoesNotContain("alert-success", page);
        Organization request = factory.Query(db => db.Organizations.Single(o => o.Id == id));
        Assert.Equal(OrganizationStatus.Rejected, request.Status);
        Assert.Equal("Please use the official name.", request.RejectionReason);
        await factory.SendQueuedEmailsAsync();
        Assert.Single(factory.Emails.To(requesterEmail));
    }

    // Posts a form as it was on a page loaded earlier (its anti-forgery token and Blazor form name), as a tab left open does.
    private static Task<HttpResponseMessage> PostStaleAsync(
        HttpClient client, string page, string postUrl, string formName, Dictionary<string, string> fields)
    {
        string token = Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        fields["__RequestVerificationToken"] = WebUtility.HtmlDecode(token);
        fields["_handler"] = formName;
        return client.PostAsync(postUrl, new FormUrlEncodedContent(fields));
    }

    [Fact]
    public async Task DecidingOnAMissingRequest_IsShownAsAProblem_NotASuccess()
    {
        HttpClient admin = factory.CreateBrowser();
        await admin.SignInAsync("eleni@demo.secretariart.app");
        int athens = OrganizationId("Athens Drama School");

        string page = await (await admin.SubmitFormAsync(
            $"/admin/{athens}/members", $"/admin/{athens}/members/999999/approve", [])).Content.ReadAsStringAsync();

        Assert.Contains("alert-warning", page);
        Assert.Contains("We couldn&#x27;t find that request.", page);
        Assert.DoesNotContain("alert-success", page);
    }

    [Fact]
    public async Task AnAdminOnlyAccount_HasNoScheduleOrPayments()
    {
        // Nikos only administers Patras Dance Studio.
        HttpClient nikos = factory.CreateBrowser();
        await nikos.SignInAsync("nikos@demo.secretariart.app");

        string home = await nikos.GetStringAsync("/");
        Assert.Contains("href=\"admin\"", home);
        Assert.DoesNotContain("href=\"schedule\"", home);
        Assert.DoesNotContain("href=\"payments\"", home);
        Assert.DoesNotContain("bell-link", home); // no notifications ever come to an admin-only account (QA, S10)

        // Typing the address leads Home rather than to an empty personal page.
        HttpResponseMessage nikosSchedule = await nikos.GetAsync("/schedule");
        Assert.Contains("Hello, Nikos", await nikosSchedule.Content.ReadAsStringAsync());
        Assert.Contains("Hello, Nikos", await nikos.GetStringAsync("/notifications"));
    }

    [Fact]
    public async Task ThePlatformAdmin_SeesEveryOrganisation_AndRejectsWithAReason()
    {
        HttpClient requester = factory.CreateBrowser();
        string requesterEmail = await requester.RegisterNewUserAsync("Orestis");
        string name = $"Atelier {Guid.NewGuid():N}"[..20];
        await requester.SubmitFormAsync("/organizations/request", "/organizations/request", new()
        {
            ["Input.Name"] = name, ["Input.Type"] = nameof(OrganizationType.Atelier), ["Input.City"] = "Chania",
            ["Input.ContactEmail"] = "office@atelier.example",
        });
        int id = OrganizationId(name);

        HttpClient platform = factory.CreateBrowser();
        await platform.SignInAsync(PlatformAdmin);
        string home = await platform.GetStringAsync("/");
        Assert.Contains("Organisation requests", home);
        Assert.DoesNotContain("<h3>Join an organisation</h3>", home); // the Home card; the account menu keeps its link

        string rejectUrl = $"/platform/organizations/{id}/reject";
        string rejectPage = await platform.GetStringAsync(rejectUrl);
        Assert.Contains($"Reject the request for {name}", rejectPage);
        Assert.Contains("requested by Orestis Tester", rejectPage);
        await platform.SubmitFormAsync(rejectUrl, rejectUrl, new() { ["Input.Reason"] = "Please use your school's official name." });

        string all = await platform.GetStringAsync("/platform/organizations/all");
        Assert.Contains("Athens Drama School", all);
        Assert.Contains(name, all);
        Assert.Contains("Please use your school&#x27;s official name.", all);
        string rejectedOnly = await platform.GetStringAsync("/platform/organizations/all?status=Rejected");
        Assert.DoesNotContain("Athens Drama School", rejectedOnly);
        Assert.Contains(name, rejectedOnly);

        Assert.Contains("Reason: “Please use your school's official name.”", WebUtility.HtmlDecode(await requester.GetStringAsync("/")));
        // Told on the bell and by email, about that organisation only (email notifications step 7).
        Assert.Contains($"{name}: your request to register this organisation was turned down. The reason given: “Please use your school's official name.”",
            WebUtility.HtmlDecode(await requester.GetStringAsync("/notifications")));
        await factory.SendQueuedEmailsAsync();
        EmailMessage told = Assert.Single(factory.Emails.To(requesterEmail));
        Assert.Equal($"{name}: your organisation request was turned down", told.Subject);
        Assert.Contains("The reason given: “Please use your school's official name.”", told.Body);
        Assert.Equal(id, factory.Query(db => db.OutgoingEmails.Single(e => e.To == requesterEmail).OrganizationId));
    }

    [Fact]
    public async Task Joining_WithoutARole_AsksForOneInPlainWords()
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.RegisterNewUserAsync("Nefeli");

        HttpResponseMessage response = await browser.SubmitFormAsync("/join", "/join", new() { ["Input.InviteCode"] = "ATHENS26" });

        string page = await response.Content.ReadAsStringAsync();
        Assert.Contains("Choose whether you&#x27;re joining as a student or a teacher.", page);
        // InputRadio doesn't mark itself invalid: each radio does it by hand, and names the message (QA, B14).
        AssertErrorsLinked(page, "Choose whether you're joining as a student or a teacher.");
        Assert.Equal(2, Regex.Matches(page, @"<input(?=[^>]*type=""radio"")(?=[^>]*aria-invalid=""true"")(?=[^>]*aria-describedby=""role-error"")[^>]*>").Count);
    }

    [Fact]
    public async Task Navigation_FollowsTheUsersRolesAcrossOrganisations()
    {
        // Dimitra teaches in Athens and studies in Patras: Schedule and Payments, but no Administration.
        HttpClient dimitra = factory.CreateBrowser();
        await dimitra.SignInReadingAsync("dimitra@demo.secretariart.app", Languages.English);
        string home = await dimitra.GetStringAsync("/");

        Assert.Contains("href=\"schedule\"", home);
        Assert.Contains("href=\"payments\"", home);
        Assert.DoesNotContain("href=\"admin\"", home);

        string schedule = await dimitra.GetStringAsync("/schedule");
        Assert.Contains("My week", schedule);
        Assert.Contains("Availability", schedule);
        // She teaches in Athens and studies in Patras: the demo timetable makes two of her classes clash.
        Assert.Contains("Clashes with Ballet for beginners at Patras Dance Studio", schedule);
    }

    // The policy checks the organisation in the route; a posted organizationId must not be able to swap it for another.
    [Fact]
    public async Task An_admin_cannot_reach_another_organisation_through_a_form_field()
    {
        int athens = OrganizationId("Athens Drama School");
        int patras = OrganizationId("Patras Dance Studio");
        string? patrasCode = factory.Query(db => db.Organizations.Single(o => o.Id == patras).InviteCode);
        string? athensCode = factory.Query(db => db.Organizations.Single(o => o.Id == athens).InviteCode);

        HttpClient admin = factory.CreateBrowser();
        await admin.SignInAsync("eleni@demo.secretariart.app");
        // Members' "new invite code" form (_handler), with an extra field naming another organisation.
        HttpResponseMessage tampered = await admin.SubmitFormAsync($"/admin/{athens}/members", $"/admin/{athens}/members",
            new() { ["_handler"] = "invite-code", ["organizationId"] = patras.ToString() });

        // Refused by the policy (not just a malformed post): the no-access page, and neither code changed. The same form
        // without the extra field does change the code (RunningTwoOrganisations…, on a fresh organisation).
        Assert.Equal("/account/access-denied", tampered.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Equal(patrasCode, factory.Query(db => db.Organizations.Single(o => o.Id == patras).InviteCode));
        Assert.Equal(athensCode, factory.Query(db => db.Organizations.Single(o => o.Id == athens).InviteCode));
    }

    // "Administration" in the navigation (Components/Pages/AdminIndex.razor): one organisation goes straight to its
    // Members page; someone who runs none is refused. It sits outside Pages/Admin, whose policy needs an organisation.
    [Fact]
    public async Task Administration_TakesAnAdminToTheirMembers_AndRefusesOthers()
    {
        HttpClient eleni = factory.CreateBrowser();
        await eleni.SignInAsync("eleni@demo.secretariart.app");
        HttpResponseMessage admin = await eleni.GetAsync("/admin");
        Assert.Equal($"/admin/{OrganizationId("Athens Drama School")}/members", admin.RequestMessage!.RequestUri!.AbsolutePath);

        HttpClient giorgos = factory.CreateBrowser();
        await giorgos.SignInReadingAsync("giorgos@demo.secretariart.app", Languages.English);
        HttpResponseMessage refused = await giorgos.GetAsync("/admin");
        Assert.Equal("/account/access-denied", refused.RequestMessage!.RequestUri!.AbsolutePath);
    }

    // Approve is an endpoint (Extensions/MemberEndpoints.cs) and checks the anti-forgery token itself: a post without one
    // is refused and the request stays waiting. (Every other test sends a token, so they couldn't notice a missing check.)
    [Fact]
    public async Task Approve_WithoutTheFormsToken_IsRefused_AndChangesNothing()
    {
        HttpClient student = factory.CreateBrowser();
        string email = await student.RegisterNewUserAsync("Theano");
        await student.SubmitFormAsync("/join", "/join", new()
        {
            ["Input.InviteCode"] = "ATHENS26", ["Input.Role"] = nameof(MembershipRole.Student),
        });
        int athens = OrganizationId("Athens Drama School");
        int request = factory.Query(db => db.Memberships.Single(m => m.User!.Email == email).Id);

        HttpClient eleni = factory.CreateBrowser(followRedirects: false);
        await eleni.SignInAsync("eleni@demo.secretariart.app");
        HttpResponseMessage noToken = await eleni.PostAsync($"/admin/{athens}/members/{request}/approve",
            new FormUrlEncodedContent(new Dictionary<string, string>()));

        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
        Assert.Equal(MembershipStatus.Pending, factory.Query(db => db.Memberships.Single(m => m.Id == request).Status));

        // With the Members page's token it goes through.
        await eleni.SubmitFormAsync($"/admin/{athens}/members", $"/admin/{athens}/members/{request}/approve", []);
        Assert.Equal(MembershipStatus.Active, factory.Query(db => db.Memberships.Single(m => m.Id == request).Status));
    }

    // Someone who runs two organisations (no one in the demo data does): /admin is a chooser listing both, the switcher on
    // one's Members page offers the other's Members page, and a new invite code posted from Members takes effect.
    [Fact]
    public async Task RunningTwoOrganisations_GetsTheChooserAndTheSwitcher_AndANewInviteCodeWorks()
    {
        HttpClient owner = factory.CreateBrowser();
        await owner.RegisterNewUserAsync("Dafni");
        HttpClient platform = factory.CreateBrowser();
        await platform.SignInAsync(PlatformAdmin);
        async Task<int> RequestAndApproveAsync()
        {
            string name = $"Atelier {Guid.NewGuid():N}"[..20];
            await owner.SubmitFormAsync("/organizations/request", "/organizations/request", new()
            {
                ["Input.Name"] = name, ["Input.Type"] = nameof(OrganizationType.Atelier), ["Input.City"] = "Chania",
                ["Input.ContactEmail"] = "office@atelier.example",
            });
            int id = OrganizationId(name);
            await platform.SubmitFormAsync("/platform/organizations", "/platform/organizations", new()
            {
                ["_handler"] = "approve", ["ApproveId"] = id.ToString(),
            });
            return id;
        }
        int first = await RequestAndApproveAsync(), second = await RequestAndApproveAsync();

        HttpResponseMessage chooser = await owner.GetAsync("/admin");
        Assert.Equal("/admin", chooser.RequestMessage!.RequestUri!.AbsolutePath);
        string list = await chooser.Content.ReadAsStringAsync();
        Assert.Contains($"href=\"admin/{first}/members\"", list);
        Assert.Contains($"href=\"admin/{second}/members\"", list);

        string members = await owner.GetStringAsync($"/admin/{first}/members");
        Assert.Contains("Switch to", members);
        Assert.Contains($"href=\"/admin/{second}/members\"", members);

        string oldCode = factory.Query(db => db.Organizations.Single(o => o.Id == first).InviteCode)!;
        HttpResponseMessage renewed = await owner.SubmitFormAsync($"/admin/{first}/members", $"/admin/{first}/members",
            new() { ["_handler"] = "invite-code" });
        string newCode = factory.Query(db => db.Organizations.Single(o => o.Id == first).InviteCode)!;
        Assert.NotEqual(oldCode, newCode);
        Assert.Contains($"New invite code: {newCode}.", await renewed.Content.ReadAsStringAsync());
    }

    // The Blazor admin layout (Components/Layout/AdminLayout.razor) on Members: the heading and intro come from the page
    // through sections, the invite bar sits beside them, the sidebar marks Members as current, the organisation switcher
    // shows, and "Skip to content" skips the sidebar too. Home has no switcher.
    [Fact]
    public async Task Members_HasTheAdminLayout()
    {
        int athens = OrganizationId("Athens Drama School");
        HttpClient eleni = factory.CreateBrowser();
        await eleni.SignInAsync("eleni@demo.secretariart.app");

        string members = await eleni.GetStringAsync($"/admin/{athens}/members");

        Assert.Contains("<h1>Members</h1>", members);
        Assert.Contains("<p>Everyone who teaches or studies here, and people asking to join.</p>", members);
        Assert.Contains("class=\"invite-bar\"", members);
        Assert.Matches($"<a href=\"/admin/{athens}/members\" class=\"admin-nav-link active\" aria-current=\"page\">", members);
        Assert.Contains("class=\"dropdown org-switcher\"", members);
        Assert.Contains($"<a class=\"skip-link\" href=\"/admin/{athens}/members#admin-content\"", members);
        Assert.Contains("id=\"admin-content\"", members);
        Assert.DoesNotContain("org-switcher", await eleni.GetStringAsync("/"));
    }
}
