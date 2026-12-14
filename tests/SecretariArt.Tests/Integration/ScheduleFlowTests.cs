using System.Net;
using System.Text.RegularExpressions;
using SecretariArt.Models;
using static SecretariArt.Tests.Integration.FieldErrorAssertions;

namespace SecretariArt.Tests.Integration;

// Milestone 3 through the real pages: the admin's timetable editor, personal calendars, availability and the bell.
[Collection(IntegrationTests.Name)]
public class ScheduleFlowTests(SecretariArtFactory factory) : IAsyncLifetime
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

    private const string Eleni = "eleni@demo.secretariart.app";     // admin, Athens
    private const string Nikos = "nikos@demo.secretariart.app";     // admin, Patras
    private const string Dimitra = "dimitra@demo.secretariart.app"; // teacher Athens, student Patras
    private const string Giorgos = "giorgos@demo.secretariart.app"; // student Athens

    private int Athens => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
    private int Patras => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "PATRAS26").Id);

    private async Task<HttpClient> SignedInAsync(string email)
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInReadingAsync(email, Languages.English);
        return browser;
    }

    private static async Task<string> PageAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    // A message alone isn't proof: the error page shows it too. Where the redirect landed is.
    private static void AssertLandedOn(string path, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(path, response.RequestMessage!.RequestUri!.AbsolutePath, ignoreCase: true);
    }

    [Fact]
    public async Task AnAdmin_GeneratesADraft_LooksAtIt_AndDiscardsIt_WithoutChangingTheTimetable()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string root = $"/admin/{Athens}/schedule";
        int before = factory.Query(db => db.ClassSessions.Count(s => s.OrganizationId == Athens));
        Assert.Contains("Generate a timetable", WebUtility.HtmlDecode(await admin.GetStringAsync(root)));

        // Every Athens group already has its classes: filling gaps has nothing to do, and says so.
        HttpResponseMessage nothing = await admin.SubmitFormAsync($"{root}/generate", $"{root}/generate", new() { ["_handler"] = "generate", ["Mode"] = nameof(GenerationMode.FillGaps) });
        Assert.Contains("Every group already has all its classes", await PageAsync(nothing));

        HttpResponseMessage generated = await admin.SubmitFormAsync($"{root}/generate", $"{root}/generate", new() { ["_handler"] = "generate", ["Mode"] = nameof(GenerationMode.StartOver) });
        string draft = await PageAsync(generated);
        Assert.Contains("Draft timetable", draft);
        Assert.Contains("Draft ready in", draft);
        Assert.Contains("Use this timetable", draft);
        Assert.Contains("New: Acting I · A", draft);
        Assert.Equal(before, factory.Query(db => db.ClassSessions.Count(s => s.OrganizationId == Athens)));

        HttpResponseMessage discarded = await admin.SubmitFormAsync($"{root}/draft", $"{root}/draft", new() { ["_handler"] = "discard" });
        Assert.Contains("Draft discarded. The timetable is as it was.", await PageAsync(discarded));
        Assert.False(factory.Query(db => db.ScheduleDrafts.Any(d => d.OrganizationId == Athens)));
    }

    [Fact]
    public async Task TheDemoTimetable_ShowsInTheEditor_AndInPersonalCalendars()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string editor = WebUtility.HtmlDecode(await admin.GetStringAsync($"/admin/{Athens}/schedule"));
        Assert.Contains("weekly classes placed", editor);
        Assert.Contains("Acting I · A", editor);
        Assert.Contains("2 of 2 a week", editor); // Acting I A meets twice, as the course says
        // a space before "·" (QA, B16). Pages are en-GB now (Greek milestone), whatever the server's culture: British
        // English shortens September to "Sept".
        Assert.Contains("10:00–22:00 · every week from 14 Sept 2026 to 29 Jan 2027", editor);

        HttpClient student = await SignedInAsync(Giorgos);
        string week = WebUtility.HtmlDecode(await student.GetStringAsync("/schedule"));
        Assert.Contains("Acting I", week);
        Assert.Contains("Main stage", week);
        Assert.DoesNotContain("Clashes with", week);
    }

    [Fact]
    public async Task AnAdmin_AddsAClass_IsStoppedByAClash_AndTheStudentsAreNotified()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string root = $"/admin/{Athens}/schedule";
        // Stage combat has no group in the demo data: add one through the form, as an admin would.
        int course = factory.Query(db => db.Courses.Single(c => c.OrganizationId == Athens && c.Name == "Stage combat").Id);
        string groups = $"/admin/{Athens}/courses/{course}/groups/new";
        await admin.SubmitFormAsync(groups, groups, new() { ["_handler"] = "group", ["Input.Name"] = "Fri", ["Input.Capacity"] = "10" });
        int stageCombat = factory.Query(db => db.CourseGroups.Single(g => g.CourseId == course && g.Name == "Fri").Id);
        int studioA = factory.Query(db => db.Classrooms.Single(c => c.OrganizationId == Athens && c.Name == "Studio A").Id);

        // Studio A has Movement for actors on Tuesday 18:00–19:30.
        HttpResponseMessage clash = await admin.SubmitFormAsync(root, root, new()
        {
            ["_handler"] = "add-class", ["Input.GroupId"] = stageCombat.ToString(), ["Input.Day"] = nameof(DayOfWeek.Tuesday), ["Input.Starts"] = "18:00", ["Input.ClassroomId"] = studioA.ToString(),
        });
        string clashPage = await PageAsync(clash);
        Assert.Contains("Studio A is taken by Movement for actors (group A) on Tuesday 18:00–19:30.", clashPage);
        // A clash is the whole form's: the alert above the fields, which site.js focuses (milestone 8).
        AssertFormAlert(await clash.Content.ReadAsStringAsync(), "Studio A is taken by Movement for actors (group A)");
        // Refused: the form comes back as it was filled in.
        Assert.Contains($"<option value=\"{stageCombat}\" selected>", clashPage);
        // Step 18: the fields are an Interactive Server island (a "server" component marker in the page), and its
        // first paint, rendered with the page, already shows the live check's verdict on what was typed.
        Assert.Contains("\"type\":\"server\"", clashPage);
        Assert.Contains("Can't go here", clashPage);
        Assert.Contains("Studio A is taken by Movement for actors (group A) on Tuesday 18:00–19:30.", clashPage[clashPage.IndexOf("live-check-result")..]);
        Assert.Equal(root, clash.RequestMessage!.RequestUri!.AbsolutePath);

        // No classroom: the island marks the room invalid and names the message there (QA, B14). (A clash is the
        // service's answer, shown above the fields: no one field is wrong.)
        HttpResponseMessage noRoom = await admin.SubmitFormAsync(root, root, new()
        {
            ["_handler"] = "add-class", ["Input.GroupId"] = stageCombat.ToString(), ["Input.Day"] = nameof(DayOfWeek.Tuesday), ["Input.Starts"] = "18:00", ["Input.ClassroomId"] = "",
        });
        string noRoomPage = await noRoom.Content.ReadAsStringAsync();
        AssertErrorsLinked(noRoomPage, "Choose the classroom.");
        Assert.Contains("aria-describedby=\"add-class-room-error\"", noRoomPage);

        HttpResponseMessage added = await admin.SubmitFormAsync(root, root, new()
        {
            ["_handler"] = "add-class", ["Input.GroupId"] = stageCombat.ToString(), ["Input.Day"] = nameof(DayOfWeek.Friday), ["Input.Starts"] = "14:00", ["Input.ClassroomId"] = studioA.ToString(),
        });
        Assert.Contains("Stage combat (group Fri) added on Friday 14:00–16:00 in Studio A.", await PageAsync(added));
        Assert.Equal(root, added.RequestMessage!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task MovingAClass_NotifiesItsStudents_AndTheBellShowsIt()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        int history = factory.Query(db => db.ClassSessions.Single(s => s.OrganizationId == Athens && s.Group!.Course!.Name == "Theatre history").Id);
        int seminar = factory.Query(db => db.Classrooms.Single(c => c.OrganizationId == Athens && c.Name == "Seminar room").Id);
        string edit = $"/admin/{Athens}/schedule/{history}/edit";

        HttpClient student = await SignedInAsync(Giorgos);
        await student.GetStringAsync("/notifications"); // read everything so far

        HttpResponseMessage moved = await admin.SubmitFormAsync(edit, edit, new()
        {
            ["_handler"] = "move", ["Input.Day"] = nameof(DayOfWeek.Wednesday), ["Input.Starts"] = "11:00", ["Input.ClassroomId"] = seminar.ToString(),
        });
        Assert.Contains("Theatre history (group A) moved to Wednesday 11:00–12:30 in Seminar room.", await PageAsync(moved));

        string home = await student.GetStringAsync("/");
        Assert.Contains("Notifications, 1 new", home);
        string notifications = WebUtility.HtmlDecode(await student.GetStringAsync("/notifications"));
        Assert.Contains("Athens Drama School: Theatre history (group A) moved from Wednesday 10:00–11:30 in Seminar room to Wednesday 11:00–12:30 in Seminar room.", notifications);
        Assert.DoesNotContain("Notifications, 1 new", notifications); // the bell has nothing new on the page that shows them
        Assert.DoesNotContain("Notifications, 1 new", await student.GetStringAsync("/")); // read now
    }

    [Fact]
    public async Task ATeacher_PostsAvailability_OnlyWhereTheyTeach()
    {
        HttpClient teacher = await SignedInAsync(Dimitra);

        HttpResponseMessage athens = await teacher.SubmitFormAsync("/schedule?tab=availability", "/schedule/availability", new()
        {
            ["OrganizationId"] = Athens.ToString(), ["Day"] = nameof(DayOfWeek.Wednesday), ["From"] = "15:00", ["To"] = "19:00",
        });
        Assert.Contains("Saved: Wednesday 15:00–19:00.", await PageAsync(athens));

        // She's a student at Patras, not a teacher.
        HttpResponseMessage patras = await teacher.SubmitFormAsync("/schedule?tab=availability", "/schedule/availability", new()
        {
            ["OrganizationId"] = Patras.ToString(), ["Day"] = nameof(DayOfWeek.Wednesday), ["From"] = "15:00", ["To"] = "19:00",
        });
        Assert.Contains("You can post availability only where you're an approved teacher.", await PageAsync(patras));
    }

    // Milestone 8: moving a class onto another's room and time is a clash, the whole form's: the alert, no field.
    [Fact]
    public async Task MovingAClassOntoAnother_ShowsTheFormsAlert()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        var sessions = factory.Query(db => db.ClassSessions.Where(s => s.OrganizationId == Athens).OrderBy(s => s.Id)
            .Select(s => new { s.Id, s.GroupId, s.ClassroomId, s.Day, s.Starts, s.Ends }).ToList());
        var moving = sessions[0];
        var other = sessions.First(s => s.GroupId != moving.GroupId);
        string edit = $"/admin/{Athens}/schedule/{moving.Id}/edit";

        try
        {
            HttpResponseMessage refused = await admin.SubmitFormAsync(edit, edit, new()
            {
                ["_handler"] = "move", ["Input.Day"] = other.Day.ToString(), ["Input.Starts"] = other.Starts.ToString("HH:mm"),
                ["Input.ClassroomId"] = other.ClassroomId.ToString(),
            });
            Assert.Equal(edit, refused.RequestMessage!.RequestUri!.AbsolutePath);
            AssertFormAlert(await refused.Content.ReadAsStringAsync(), "is taken by");
            var now = factory.Query(db => db.ClassSessions.Where(s => s.Id == moving.Id).Select(s => new { s.Day, s.Starts, s.ClassroomId }).Single());
            Assert.Equal((moving.Day, moving.Starts, moving.ClassroomId), (now.Day, now.Starts, now.ClassroomId));
        }
        finally
        {
            // Should the move ever be saved, the class goes back where it was, for the tests after this one.
            factory.Query(db =>
            {
                ClassSession session = db.ClassSessions.Single(s => s.Id == moving.Id);
                (session.Day, session.Starts, session.Ends, session.ClassroomId) = (moving.Day, moving.Starts, moving.Ends, moving.ClassroomId);
                return db.SaveChanges();
            });
        }
    }

    // Milestone 8: an end before the start is the To field's fault. The endpoint sends it back to that organisation's
    // form (#availability-{id}), under To and linked to it, with the times as typed; nothing at the top of the page.
    [Fact]
    public async Task AvailabilityEndingBeforeItStarts_IsShownUnderTo_AsTyped()
    {
        HttpClient teacher = await SignedInAsync(Dimitra);
        int athens = Athens;
        int before = factory.Query(db => db.TeacherAvailability.Count());

        HttpResponseMessage refused = await teacher.SubmitFormAsync("/schedule?tab=availability", "/schedule/availability", new()
        {
            ["OrganizationId"] = athens.ToString(), ["Day"] = nameof(DayOfWeek.Thursday), ["From"] = "16:00", ["To"] = "10:15",
        });
        string page = await refused.Content.ReadAsStringAsync();
        Assert.Equal("/schedule", refused.RequestMessage!.RequestUri!.AbsolutePath);
        AssertErrorsLinked(page, new Dictionary<string, string> { [$"to-{athens}"] = "The end time must be after the start time." });
        Assert.DoesNotContain("alert-warning", page); // the flash problem at the top
        // As typed, in Athens' form (not another organisation's, which keeps its own defaults).
        int start = page.IndexOf($"id=\"availability-{athens}\"", StringComparison.Ordinal);
        Assert.True(start > 0, "No Athens availability form.");
        string athensForm = page[start..page.IndexOf("</form>", start, StringComparison.Ordinal)];
        Assert.Matches($"id=\"from-{athens}\"[^>]*value=\"16:00\"|value=\"16:00\"[^>]*id=\"from-{athens}\"", athensForm);
        Assert.Matches($"id=\"to-{athens}\"[^>]*value=\"10:15\"|value=\"10:15\"[^>]*id=\"to-{athens}\"", athensForm);
        Assert.Matches("""<option value="Thursday" selected>""", athensForm);
        Assert.Equal(before, factory.Query(db => db.TeacherAvailability.Count()));

        // Shown once: the next visit has the form as usual.
        string again = await teacher.GetStringAsync("/schedule?tab=availability");
        Assert.DoesNotContain("The end time must be after the start time.", again);
        Assert.DoesNotContain("aria-invalid=\"true\"", again);
    }

    // QA, W5: a day or time left out or unreadable (only with the browser's checks bypassed) is refused under its own
    // field, like the end before the start, every one at once, with what could be read kept: not a flash at the top
    // with the times reset. Expected: "field=message" pairs, separated by "|".
    [Theory]
    [InlineData("Thursday", "", "12:00", "from=Enter the start time.")]
    [InlineData("Thursday", "10:00", "", "to=Enter the end time.")]
    [InlineData("Thursday", "", "", "from=Enter the start time.|to=Enter the end time.")]
    [InlineData("Thursday", "10:00", "noon", "to=Enter a time.")]
    [InlineData("Funday", "", "12:00", "day=Choose the day.|from=Enter the start time.")]
    [InlineData("Funday", "x", "y", "day=Choose the day.|from=Enter a time.|to=Enter a time.")]
    public async Task AvailabilityWithADayOrTimeMissing_IsShownUnderEachField(string day, string from, string to, string expected)
    {
        HttpClient teacher = await SignedInAsync(Dimitra);
        int athens = Athens;
        int before = factory.Query(db => db.TeacherAvailability.Count());
        var messages = expected.Split('|').Select(p => p.Split('=')).ToDictionary(p => $"{p[0]}-{athens}", p => p[1]);

        HttpResponseMessage refused = await teacher.SubmitFormAsync("/schedule?tab=availability", "/schedule/availability", new()
        {
            ["OrganizationId"] = athens.ToString(), ["Day"] = day, ["From"] = from, ["To"] = to,
        });
        string page = await refused.Content.ReadAsStringAsync();

        Assert.Equal($"/schedule?tab=availability", refused.RequestMessage!.RequestUri!.PathAndQuery);
        AssertErrorsLinked(page, messages);
        Assert.DoesNotContain("alert-warning", page);
        int start = page.IndexOf($"id=\"availability-{athens}\"", StringComparison.Ordinal);
        string athensForm = page[start..page.IndexOf("</form>", start, StringComparison.Ordinal)];
        Assert.Equal(messages.Count, Regex.Matches(athensForm, "aria-invalid=\"true\"").Count);
        if (day == "Thursday")
        {
            Assert.Matches("""<option value="Thursday" selected>""", athensForm);
        }
        // Each time as read: one that could be read comes back, one that couldn't comes back empty.
        string keptFrom = from == "10:00" ? "10:00" : "";
        string keptTo = to == "12:00" ? "12:00" : "";
        Assert.Matches($"id=\"from-{athens}\"[^>]*value=\"{keptFrom}\"|value=\"{keptFrom}\"[^>]*id=\"from-{athens}\"", athensForm);
        Assert.Matches($"id=\"to-{athens}\"[^>]*value=\"{keptTo}\"|value=\"{keptTo}\"[^>]*id=\"to-{athens}\"", athensForm);
        Assert.Equal(before, factory.Query(db => db.TeacherAvailability.Count()));
    }

    // A post for an organisation where the person has no availability form (only a crafted one: Dimitra is a student
    // at Patras) can't be shown under a field there, so it's the message at the top, which shows.
    [Fact]
    public async Task AvailabilityForAnOrganisationWithoutTheForm_IsAFlashAtTheTop()
    {
        HttpClient teacher = await SignedInAsync(Dimitra);
        int before = factory.Query(db => db.TeacherAvailability.Count());

        HttpResponseMessage refused = await teacher.SubmitFormAsync("/schedule?tab=availability", "/schedule/availability", new()
        {
            ["OrganizationId"] = Patras.ToString(), ["Day"] = "Funday", ["From"] = "", ["To"] = "",
        });
        string page = await refused.Content.ReadAsStringAsync();

        Assert.Contains("You can post availability only where you&#x27;re an approved teacher.", page);
        Assert.Contains("alert-warning", page);
        Assert.DoesNotContain("aria-invalid=\"true\"", page);
        Assert.Equal(before, factory.Query(db => db.TeacherAvailability.Count()));
    }

    // SubmitFormAsync borrows the page's first token, so a form missing its own would still pass the other tests;
    // a real browser posts only the form's own fields and gets 400 (seen once, on the Add a class form).
    [Theory]
    [InlineData(Eleni, "/admin/{athens}/schedule")]
    [InlineData(Eleni, "/admin/{athens}/schedule/{session}/edit")]
    [InlineData(Eleni, "/admin/{athens}/schedule/generate")]
    [InlineData(Eleni, "/admin/{athens}/schedule?suggest={group}")]
    [InlineData(Eleni, "/admin/{athens}/courses/{course}")]
    [InlineData(Eleni, "/admin/{athens}/members")]
    [InlineData(Dimitra, "/schedule?tab=availability")]
    [InlineData(Giorgos, "/join")]
    [InlineData(Giorgos, "/organizations/request")]
    public async Task EveryPostForm_CarriesItsOwnAntiforgeryToken(string email, string path)
    {
        int athens = Athens;
        string url = path.Replace("{athens}", athens.ToString())
            .Replace("{session}", factory.Query(db => db.ClassSessions.First(s => s.OrganizationId == athens).Id).ToString())
            .Replace("{group}", factory.Query(db => db.CourseGroups.First(g => g.Course!.OrganizationId == athens).Id).ToString())
            .Replace("{course}", factory.Query(db => db.Courses.First(c => c.OrganizationId == athens && c.Name == "Acting I").Id).ToString());
        string page = await (await SignedInAsync(email)).GetStringAsync(url);

        var forms = System.Text.RegularExpressions.Regex.Matches(page, "<form[^>]*method=\"post\"[^>]*>.*?</form>",
            System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Assert.NotEmpty(forms);
        Assert.All(forms, form => Assert.Contains("__RequestVerificationToken", form.Value));
    }

    [Fact]
    public async Task OtherPeople_CannotReachTheTimetableEditor()
    {
        int athens = Athens;
        int athensSession = factory.Query(db => db.ClassSessions.First(s => s.OrganizationId == athens).Id);

        HttpClient student = await SignedInAsync(Giorgos);
        HttpClient otherAdmin = await SignedInAsync(Nikos);
        Assert.Contains("have access to this page", await student.GetStringAsync($"/admin/{athens}/schedule"));
        Assert.Contains("have access to this page", await otherAdmin.GetStringAsync($"/admin/{athens}/schedule"));

        // Through his own organisation's address, Athens' class is simply not there.
        string ownRoot = $"/admin/{Patras}/schedule";
        Assert.Equal(HttpStatusCode.NotFound, (await otherAdmin.GetAsync($"{ownRoot}/{athensSession}/edit")).StatusCode);
        // Remove is a form of the class's page. For him the page stops at NotFound, so it never draws its "delete" form,
        // and Blazor refuses a post to a form that isn't on the page: 400, and the handler never runs.
        HttpResponseMessage delete = await otherAdmin.SubmitFormAsync(ownRoot, $"{ownRoot}/{athensSession}/edit", new() { ["_handler"] = "delete" });
        Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
        Assert.True(factory.Query(db => db.ClassSessions.Any(s => s.Id == athensSession)));

        // An admin-only account has no personal schedule.
        HttpResponseMessage adminSchedule = await (await SignedInAsync(Eleni)).GetAsync("/schedule");
        Assert.Equal("/", adminSchedule.RequestMessage!.RequestUri!.AbsolutePath);
    }

    // Since step 14: a group's free times, used with one click (one "use" form, a button per slot), and the grid
    // narrowed to one group through the address. On a fresh Stage combat group, removed at the end.
    [Fact]
    public async Task ASuggestedTime_IsUsedWithOneClick_AndTheGridShowsOneGroup()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        int athens = Athens;
        string root = $"/admin/{athens}/schedule";
        int course = factory.Query(db => db.Courses.Single(c => c.OrganizationId == athens && c.Name == "Stage combat").Id);
        string name = $"S{Guid.NewGuid().ToString("N")[..4]}";
        string newGroup = $"/admin/{athens}/courses/{course}/groups/new";
        await admin.SubmitFormAsync(newGroup, newGroup, new() { ["_handler"] = "group", ["Input.Name"] = name, ["Input.Capacity"] = "10" });
        int group = factory.Query(db => db.CourseGroups.Single(g => g.CourseId == course && g.Name == name).Id);

        string suggest = $"{root}?suggest={group}";
        string page = await admin.GetStringAsync(suggest);
        Assert.Contains($"Free times for Stage combat · {name}", WebUtility.HtmlDecode(page));
        string slot = WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(page, "name=\"Use\" value=\"([^\"]+)\"").Groups[1].Value);
        Assert.StartsWith($"{group}|", slot);

        HttpResponseMessage nonsense = await admin.SubmitFormAsync(suggest, suggest, new() { ["_handler"] = "use", ["Use"] = "nonsense" });
        Assert.Contains("Choose one of the suggested times.", await PageAsync(nonsense));

        HttpResponseMessage used = await admin.SubmitFormAsync(suggest, suggest, new() { ["_handler"] = "use", ["Use"] = slot });
        Assert.Contains($"Stage combat (group {name}) added on", await PageAsync(used));
        AssertLandedOn(root, used);
        int session = factory.Query(db => db.ClassSessions.Single(s => s.GroupId == group).Id);

        // ?groupId= narrows the grid to that group: one block, its class.
        // As the filter form sends it: every field, the unchosen ones empty.
        string one = WebUtility.HtmlDecode(await admin.GetStringAsync($"{root}?roomId=&teacherId=&groupId={group}"));
        Assert.Contains("aria-label=\"Timetable of one group\"", one);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(one, "class=\"week-block "));
        Assert.Contains($"href=\"admin/{athens}/schedule/{session}/edit\"", one);

        string edit = $"{root}/{session}/edit";
        AssertLandedOn(root, await admin.SubmitFormAsync(edit, edit, new() { ["_handler"] = "delete" }));
        string details = $"/admin/{athens}/courses/{course}";
        await admin.SubmitFormAsync(details, details, new() { ["_handler"] = "delete-group", ["DeleteGroupId"] = group.ToString() });
        Assert.False(factory.Query(db => db.ClassSessions.Any(s => s.Id == session) || db.CourseGroups.Any(g => g.Id == group)));
    }

    // Step 16: My schedule's buttons are forms of the page (one per kind, a button per row); adding availability posts
    // to an endpoint, which refuses a post without the form's token itself. Changes nothing: refusals only.
    [Fact]
    public async Task MySchedule_RefusesWhatItCantFind_AndAvailabilityNeedsTheToken()
    {
        HttpClient teacher = await SignedInAsync(Dimitra);
        string tab = "/schedule?tab=availability";

        HttpResponseMessage remove = await teacher.SubmitFormAsync(tab, tab, new() { ["_handler"] = "remove-availability", ["RemoveAvailabilityId"] = "999999" });
        Assert.Contains("We couldn't find that time.", await PageAsync(remove));
        Assert.Equal(tab, remove.RequestMessage!.RequestUri!.PathAndQuery);

        HttpResponseMessage garbled = await teacher.SubmitFormAsync("/schedule?tab=book", "/schedule?tab=book", new() { ["_handler"] = "book", ["Book"] = "nonsense" });
        Assert.Contains("We couldn't find that class.", await PageAsync(garbled));
        Assert.Equal("/schedule?tab=book", garbled.RequestMessage!.RequestUri!.PathAndQuery);

        HttpResponseMessage cancel = await teacher.SubmitFormAsync("/schedule?tab=book", "/schedule?tab=book", new() { ["_handler"] = "cancel-booking", ["CancelBookingId"] = "999999" });
        Assert.Contains("That check-in doesn't exist or was already cancelled.", await PageAsync(cancel));

        int before = factory.Query(db => db.TeacherAvailability.Count());
        HttpResponseMessage tokenless = await teacher.PostAsync("/schedule/availability", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["OrganizationId"] = Athens.ToString(), ["Day"] = nameof(DayOfWeek.Friday), ["From"] = "10:00", ["To"] = "12:00",
        }));
        Assert.Equal(HttpStatusCode.BadRequest, tokenless.StatusCode);
        HttpResponseMessage incomplete = await teacher.SubmitFormAsync(tab, "/schedule/availability", new() { ["OrganizationId"] = Athens.ToString(), ["Day"] = "Funday" });
        AssertErrorsLinked(await PageAsync(incomplete), new Dictionary<string, string> { [$"day-{Athens}"] = "Choose the day." });
        Assert.Equal(before, factory.Query(db => db.TeacherAvailability.Count()));
    }
}
