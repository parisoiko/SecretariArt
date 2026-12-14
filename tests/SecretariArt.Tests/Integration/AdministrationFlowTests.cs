using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Text.RegularExpressions;
using SecretariArt.Models;
using static SecretariArt.Tests.Integration.FieldErrorAssertions;

namespace SecretariArt.Tests.Integration;

// Milestone 2 through the real pages: an admin sets rules, adds a classroom, a course with a group and a bundle, and
// enrols a student; other people can't reach any of it.
[Collection(IntegrationTests.Name)]
public class AdministrationFlowTests(SecretariArtFactory factory) : IAsyncLifetime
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

    private const string Eleni = "eleni@demo.secretariart.app";   // admin, Athens
    private const string Nikos = "nikos@demo.secretariart.app";   // admin, Patras
    private const string Giorgos = "giorgos@demo.secretariart.app"; // student, Athens

    private int Athens => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "ATHENS26").Id);
    private int Patras => factory.Query(db => db.Organizations.Single(o => o.InviteCode == "PATRAS26").Id);

    private static void AssertLandedOn(string path, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(path, response.RequestMessage!.RequestUri!.AbsolutePath, ignoreCase: true);
    }

    private async Task<HttpClient> SignedInAsync(string email)
    {
        HttpClient browser = factory.CreateBrowser();
        await browser.SignInReadingAsync(email, Languages.English);
        return browser;
    }

    [Fact]
    public async Task DemoData_FillsEveryTab()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string root = $"/admin/{Athens}";

        Assert.Contains("Last saved", await admin.GetStringAsync($"{root}/rules"));
        Assert.Contains("Main stage", await admin.GetStringAsync($"{root}/classrooms"));
        string courses = await admin.GetStringAsync($"{root}/courses");
        Assert.Contains("Acting I", courses);
        Assert.Contains("No teacher is assigned to it yet.", courses); // Stage combat
        Assert.Contains("Year 1 – Acting", WebUtility.HtmlDecode(await admin.GetStringAsync($"{root}/bundles")));
        Assert.Contains("Giorgos Alexiou", await admin.GetStringAsync($"{root}/enrolments"));
        // Athens has done every step, so the checklist is gone; Patras has no rules yet, so it shows.
        Assert.DoesNotContain("Getting started", await admin.GetStringAsync($"{root}/members"));

        HttpClient nikos = await SignedInAsync(Nikos);
        Assert.Contains("Getting started", await nikos.GetStringAsync($"/admin/{Patras}/members"));
    }

    [Fact]
    public async Task AnAdmin_SetsUpACourseAndEnrolsAStudent_ThroughTheForms()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string root = $"/admin/{Athens}";
        string suffix = Guid.NewGuid().ToString("N")[..6];

        HttpResponseMessage room = await admin.SubmitFormAsync($"{root}/classrooms/new", $"{root}/classrooms/new", new()
        {
            ["Input.Name"] = $"Piano room {suffix}", ["Input.Capacity"] = "6", ["Input.Floor"] = nameof(FloorType.Carpet),
            ["Input.Features"] = nameof(RoomFeatures.Piano), ["_handler"] = "classroom",
        });
        Assert.Contains($"Piano room {suffix} added.", await room.Content.ReadAsStringAsync());
        // The message alone isn't proof: the error page shows it too. Check where the redirect landed.
        AssertLandedOn($"{root}/classrooms", room);

        string courseName = $"Singing {suffix}";
        HttpResponseMessage created = await admin.SubmitFormAsync($"{root}/courses/new", $"{root}/courses/new", new()
        {
            ["_handler"] = "course", ["Input.Name"] = courseName, ["Input.SessionMinutes"] = "60", ["Input.SessionsPerWeek"] = "1",
            ["Input.RequiredFeatures"] = nameof(RoomFeatures.Piano),
        });
        string coursePage = await created.Content.ReadAsStringAsync();
        Assert.Contains($"{courseName} added. Add a group to it", coursePage); // lands on the new course's page
        int courseId = factory.Query(db => db.Courses.Single(c => c.Name == courseName).Id);
        AssertLandedOn($"{root}/courses/{courseId}", created);

        HttpResponseMessage group = await admin.SubmitFormAsync($"{root}/courses/{courseId}/groups/new", $"{root}/courses/{courseId}/groups/new",
            new() { ["_handler"] = "group", ["Input.Name"] = "A", ["Input.Capacity"] = "6" });
        AssertLandedOn($"{root}/courses/{courseId}", group);
        int groupId = factory.Query(db => db.CourseGroups.Single(g => g.CourseId == courseId).Id);

        string giorgos = factory.Query(db => db.Users.Single(u => u.Email == Giorgos).Id);
        HttpResponseMessage enrolled = await admin.SubmitFormAsync($"{root}/enrolments/students/{giorgos}",
            $"{root}/enrolments/students/{giorgos}", new() { ["_handler"] = "group", ["GroupId"] = groupId.ToString() });
        Assert.Contains($"Giorgos Alexiou enrolled in {courseName}, group A.", await enrolled.Content.ReadAsStringAsync());
        AssertLandedOn($"{root}/enrolments/students/{giorgos}", enrolled);

        HttpResponseMessage rules = await admin.SubmitFormAsync($"{root}/rules", $"{root}/rules", new()
        {
            ["_handler"] = "rules", ["Input.Days"] = "Monday", ["Input.DayStarts"] = "10:00", ["Input.DayEnds"] = "22:00", ["Input.SlotMinutes"] = "15",
            ["Input.MinSessionMinutes"] = "45", ["Input.MaxSessionMinutes"] = "180", ["Input.MinSessionsPerWeek"] = "1", ["Input.MaxSessionsPerWeek"] = "3",
            ["Input.BreakBetweenSessionsMinutes"] = "15",
        });
        AssertLandedOn($"{root}/rules", rules);

        // A 6-person group fits the 6-person piano room, so no warning for it.
        string details = await admin.GetStringAsync($"{root}/courses/{courseId}");
        Assert.Contains("1 of 6 places taken", details);
        Assert.DoesNotContain("largest suitable room", details);
    }

    [Fact]
    public async Task InvalidForms_ExplainTheProblem_AndKeepWhatWasTyped()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string root = $"/admin/{Athens}";

        HttpResponseMessage rules = await admin.SubmitFormAsync($"{root}/rules", $"{root}/rules", new()
        {
            ["_handler"] = "rules", ["Input.Days"] = "Monday", ["Input.DayStarts"] = "18:00", ["Input.DayEnds"] = "09:00", ["Input.SlotMinutes"] = "15",
            ["Input.MinSessionMinutes"] = "45", ["Input.MaxSessionMinutes"] = "180", ["Input.MinSessionsPerWeek"] = "1", ["Input.MaxSessionsPerWeek"] = "3",
            ["Input.BreakBetweenSessionsMinutes"] = "0",
        });
        Assert.Contains("The day must end after it starts.", await rules.Content.ReadAsStringAsync());

        HttpResponseMessage course = await admin.SubmitFormAsync($"{root}/courses/new", $"{root}/courses/new", new()
        {
            ["_handler"] = "course", ["Input.Name"] = "Marathon rehearsal", ["Input.SessionMinutes"] = "600", ["Input.SessionsPerWeek"] = "1",
        });
        string page = await course.Content.ReadAsStringAsync();
        Assert.Contains("Sessions must last between 45 min and 3 h", page);
        Assert.Contains("value=\"Marathon rehearsal\"", page);
    }

    [Fact]
    public async Task OtherPeople_CannotReachTheAdministrationTabs()
    {
        int athens = Athens;
        HttpClient student = await SignedInAsync(Giorgos);
        HttpClient otherAdmin = await SignedInAsync(Nikos);

        foreach (string tab in new[] { "rules", "classrooms", "courses", "bundles", "enrolments" })
        {
            Assert.Contains("have access to this page", await student.GetStringAsync($"/admin/{athens}/{tab}"));
            Assert.Contains("have access to this page", await otherAdmin.GetStringAsync($"/admin/{athens}/{tab}"));
        }

        HttpResponseMessage signedOut = await factory.CreateBrowser(followRedirects: false).GetAsync($"/admin/{athens}/courses");
        Assert.Equal(HttpStatusCode.Redirect, signedOut.StatusCode);
        Assert.Contains("/account/login", signedOut.Headers.Location!.ToString());
    }

    [Fact]
    public async Task AnAdmin_CannotReachAnotherOrganisationsItems_ThroughTheirOwnRoutes()
    {
        HttpClient nikos = await SignedInAsync(Nikos);
        string ownRoot = $"/admin/{Patras}";
        int athensRoom = factory.Query(db => db.Classrooms.First(c => c.OrganizationId == Athens).Id);
        int athensCourse = factory.Query(db => db.Courses.First(c => c.OrganizationId == Athens).Id);

        Assert.Equal(HttpStatusCode.NotFound, (await nikos.GetAsync($"{ownRoot}/classrooms/{athensRoom}/edit")).StatusCode);
        int athensBundle = factory.Query(db => db.Bundles.First(b => b.OrganizationId == Athens).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await nikos.GetAsync($"{ownRoot}/bundles/{athensBundle}/edit")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await nikos.GetAsync($"{ownRoot}/courses/{athensCourse}")).StatusCode);

        // The delete form names the room in a field (DeleteId); the page looks it up in its own organisation only.
        HttpResponseMessage delete = await nikos.SubmitFormAsync($"{ownRoot}/classrooms", $"{ownRoot}/classrooms", new()
        {
            ["_handler"] = "delete", ["DeleteId"] = athensRoom.ToString(),
        });
        Assert.Contains("We couldn&#x27;t find that classroom.", await delete.Content.ReadAsStringAsync());
        AssertLandedOn($"{ownRoot}/classrooms", delete);
        Assert.True(factory.Query(db => db.Classrooms.Any(c => c.Id == athensRoom)));

        string athensStudent = factory.Query(db => db.Users.Single(u => u.Email == Giorgos).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await nikos.GetAsync($"{ownRoot}/enrolments/students/{athensStudent}")).StatusCode);
    }

    // Classrooms are a Blazor page since step 10: the form's fields are Input.*, and the features are plain checkboxes
    // that send one value each, collected into a list.
    [Fact]
    public async Task AClassroom_IsAddedEditedAndDeleted_ThroughTheForms()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string root = $"/admin/{Athens}";
        string name = $"Studio {Guid.NewGuid().ToString("N")[..6]}";

        HttpResponseMessage added = await admin.SubmitFormPairsAsync($"{root}/classrooms/new", $"{root}/classrooms/new",
        [
            new("_handler", "classroom"), new("Input.Name", name), new("Input.Capacity", "12"), new("Input.Floor", nameof(FloorType.SprungDanceFloor)),
            new("Input.Features", nameof(RoomFeatures.Piano)), new("Input.Features", nameof(RoomFeatures.Mirrors)),
        ]);
        AssertLandedOn($"{root}/classrooms", added);
        Classroom room = factory.Query(db => db.Classrooms.Single(c => c.Name == name));
        Assert.Equal(RoomFeatures.Piano | RoomFeatures.Mirrors, room.Features);
        Assert.Equal(FloorType.SprungDanceFloor, room.Floor);

        // The edit page shows the room as it is.
        string edit = await admin.GetStringAsync($"{root}/classrooms/{room.Id}/edit");
        Assert.Contains($"value=\"{name}\"", edit);
        Assert.Matches("""value="Piano"[^>]*checked""", edit);

        // Unticking every feature sends no Input.Features at all: the list is empty, and the room loses them.
        HttpResponseMessage saved = await admin.SubmitFormAsync($"{root}/classrooms/{room.Id}/edit", $"{root}/classrooms/{room.Id}/edit", new()
        {
            ["_handler"] = "classroom", ["Input.Name"] = name, ["Input.Capacity"] = "14", ["Input.Floor"] = nameof(FloorType.SprungDanceFloor),
            ["Input.StepFreeAccess"] = "true",
        });
        Assert.Contains($"{name} saved.", await saved.Content.ReadAsStringAsync());
        AssertLandedOn($"{root}/classrooms", saved);
        room = factory.Query(db => db.Classrooms.Single(c => c.Id == room.Id));
        Assert.Equal((RoomFeatures.None, 14, true), (room.Features, room.Capacity, room.StepFreeAccess));

        // No name and no one fits: each field is marked invalid and names its message (QA, B14).
        HttpResponseMessage empty = await admin.SubmitFormAsync($"{root}/classrooms/new", $"{root}/classrooms/new", new()
        {
            ["_handler"] = "classroom", ["Input.Name"] = "", ["Input.Capacity"] = "0", ["Input.Floor"] = nameof(FloorType.Standard),
        });
        string emptyPage = await empty.Content.ReadAsStringAsync();
        AssertErrorsLinked(emptyPage, new Dictionary<string, string>
        {
            ["name"] = "Give the classroom a name.", ["capacity"] = "Enter between 1 and 1000 people.",
        });

        // A name already in use: the service refuses, and the form comes back with what was typed.
        HttpResponseMessage duplicate = await admin.SubmitFormAsync($"{root}/classrooms/new", $"{root}/classrooms/new", new()
        {
            ["_handler"] = "classroom", ["Input.Name"] = "Main stage", ["Input.Capacity"] = "77", ["Input.Floor"] = nameof(FloorType.Standard),
        });
        string refused = WebUtility.HtmlDecode(await duplicate.Content.ReadAsStringAsync());
        Assert.Contains("There's already a classroom called Main stage.", refused);
        Assert.Contains("value=\"77\"", refused);
        AssertLandedOn($"{root}/classrooms/new", duplicate);

        HttpResponseMessage deleted = await admin.SubmitFormAsync($"{root}/classrooms", $"{root}/classrooms", new()
        {
            ["_handler"] = "delete", ["DeleteId"] = room.Id.ToString(),
        });
        Assert.Contains($"{name} deleted.", await deleted.Content.ReadAsStringAsync());
        AssertLandedOn($"{root}/classrooms", deleted);
        Assert.False(factory.Query(db => db.Classrooms.Any(c => c.Id == room.Id)));
    }

    [Fact]
    public async Task ABundle_IsAddedEditedAndDeleted_ThroughTheForms()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string root = $"/admin/{Athens}";
        string name = $"Summer {Guid.NewGuid().ToString("N")[..6]}";
        int athens = Athens;
        int[] courses = factory.Query(db => db.Courses.Where(c => c.OrganizationId == athens).OrderBy(c => c.Id).Select(c => c.Id).Take(2).ToArray());

        // No course ticked: refused on the form, with the name kept.
        HttpResponseMessage empty = await admin.SubmitFormAsync($"{root}/bundles/new", $"{root}/bundles/new", new()
        {
            ["_handler"] = "bundle", ["Input.Name"] = name,
        });
        string emptyPage = await empty.Content.ReadAsStringAsync();
        Assert.Contains("Choose at least one course.", emptyPage);
        Assert.Contains($"value=\"{name}\"", emptyPage);

        HttpResponseMessage added = await admin.SubmitFormPairsAsync($"{root}/bundles/new", $"{root}/bundles/new",
        [
            new("_handler", "bundle"), new("Input.Name", name),
            new("Input.CourseIds", courses[0].ToString()), new("Input.CourseIds", courses[1].ToString()),
        ]);
        Assert.Contains($"{name} added, with 2 courses.", await added.Content.ReadAsStringAsync());
        AssertLandedOn($"{root}/bundles", added);
        int bundleId = factory.Query(db => db.Bundles.Single(b => b.Name == name).Id);
        Assert.Equal(courses, factory.Query(db => db.BundleCourses.Where(l => l.BundleId == bundleId).OrderBy(l => l.CourseId).Select(l => l.CourseId).ToArray()));

        HttpResponseMessage saved = await admin.SubmitFormAsync($"{root}/bundles/{bundleId}/edit", $"{root}/bundles/{bundleId}/edit", new()
        {
            ["_handler"] = "bundle", ["Input.Name"] = name, ["Input.Description"] = "Four weeks in July", ["Input.CourseIds"] = courses[1].ToString(),
        });
        AssertLandedOn($"{root}/bundles", saved);
        Assert.Equal([courses[1]], factory.Query(db => db.BundleCourses.Where(l => l.BundleId == bundleId).Select(l => l.CourseId).ToArray()));
        Assert.Contains("Four weeks in July", await admin.GetStringAsync($"{root}/bundles"));

        HttpResponseMessage deleted = await admin.SubmitFormAsync($"{root}/bundles", $"{root}/bundles", new()
        {
            ["_handler"] = "delete", ["DeleteId"] = bundleId.ToString(),
        });
        Assert.Contains($"{name} deleted.", await deleted.Content.ReadAsStringAsync());
        AssertLandedOn($"{root}/bundles", deleted);
        Assert.False(factory.Query(db => db.Bundles.Any(b => b.Id == bundleId)));
    }

    // The course page since step 11: its own forms (delete the course, delete a group), the add-students endpoint and
    // the remove-a-student MVC action, all on a fresh course.
    [Fact]
    public async Task ACoursesPage_RunsItsGroups_ThroughTheForms()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        int athens = Athens;
        string root = $"/admin/{athens}";
        string name = $"Mime {Guid.NewGuid().ToString("N")[..6]}";

        // Two room needs (repeated Input.RequiredFeatures), then edited down to none.
        HttpResponseMessage created = await admin.SubmitFormPairsAsync($"{root}/courses/new", $"{root}/courses/new",
        [
            new("_handler", "course"), new("Input.Name", name), new("Input.SessionMinutes", "60"), new("Input.SessionsPerWeek", "1"),
            new("Input.RequiredFeatures", nameof(RoomFeatures.Mirrors)), new("Input.RequiredFeatures", nameof(RoomFeatures.SoundSystem)),
        ]);
        int courseId = factory.Query(db => db.Courses.Single(c => c.Name == name).Id);
        string details = $"{root}/courses/{courseId}";
        AssertLandedOn(details, created);
        Assert.Equal(RoomFeatures.Mirrors | RoomFeatures.SoundSystem, factory.Query(db => db.Courses.Single(c => c.Id == courseId).RequiredFeatures));

        HttpResponseMessage edited = await admin.SubmitFormAsync($"{details}/edit", $"{details}/edit", new()
        {
            ["_handler"] = "course", ["Input.Name"] = name, ["Input.SessionMinutes"] = "90", ["Input.SessionsPerWeek"] = "1",
        });
        AssertLandedOn(details, edited);
        Assert.Equal((RoomFeatures.None, 90), factory.Query(db => db.Courses.Where(c => c.Id == courseId).Select(c => new ValueTuple<RoomFeatures, int>(c.RequiredFeatures, c.SessionMinutes)).Single()));

        // Two groups; the form suggests the next free letter.
        foreach (string group in new[] { "A", "B" })
        {
            string form = await admin.GetStringAsync($"{details}/groups/new");
            Assert.Contains($"value=\"{group}\"", form);
            await admin.SubmitFormAsync($"{details}/groups/new", $"{details}/groups/new", new()
            {
                ["_handler"] = "group", ["Input.Name"] = group, ["Input.Capacity"] = "5",
            });
        }
        int groupA = factory.Query(db => db.CourseGroups.Single(g => g.CourseId == courseId && g.Name == "A").Id);
        int groupB = factory.Query(db => db.CourseGroups.Single(g => g.CourseId == courseId && g.Name == "B").Id);

        // Add students: none ticked is refused; two ticked are enrolled, and the post comes back to the course.
        string addUrl = $"{root}/courses/groups/{groupA}/students";
        HttpResponseMessage none = await admin.SubmitFormAsync(details, addUrl, []);
        Assert.Contains("Tick the students to add.", await none.Content.ReadAsStringAsync());
        AssertLandedOn(details, none);

        string[] students = factory.Query(db => db.Memberships
            .Where(m => m.OrganizationId == athens && m.Role == MembershipRole.Student && m.Status == MembershipStatus.Active)
            .OrderBy(m => m.UserId).Select(m => m.UserId).Take(2).ToArray());
        HttpResponseMessage added = await admin.SubmitFormPairsAsync(details, addUrl,
            [new("StudentIds", students[0]), new("StudentIds", students[1])]);
        AssertLandedOn(details, added);
        Assert.Equal(2, factory.Query(db => db.Enrolments.Count(e => e.GroupId == groupA)));

        // Remove one: the MVC action, which returns to the course page.
        int enrolment = factory.Query(db => db.Enrolments.First(e => e.GroupId == groupA).Id);
        HttpResponseMessage removed = await admin.SubmitFormAsync(details,
            $"{root}/enrolments/{enrolment}/remove?returnUrl={Uri.EscapeDataString($"{details}#group-{groupA}")}", []);
        Assert.Contains("is no longer enrolled in", await removed.Content.ReadAsStringAsync());
        AssertLandedOn(details, removed);

        // Delete group B: the page's one delete-group form, naming the group in a field.
        HttpResponseMessage groupDeleted = await admin.SubmitFormAsync(details, details, new()
        {
            ["_handler"] = "delete-group", ["DeleteGroupId"] = groupB.ToString(),
        });
        Assert.Contains($"Group B of {name} deleted", await groupDeleted.Content.ReadAsStringAsync());
        AssertLandedOn(details, groupDeleted);
        Assert.False(factory.Query(db => db.CourseGroups.Any(g => g.Id == groupB)));

        HttpResponseMessage deleted = await admin.SubmitFormAsync(details, details, new() { ["_handler"] = "delete-course" });
        Assert.Contains($"{name} deleted", await deleted.Content.ReadAsStringAsync());
        AssertLandedOn($"{root}/courses", deleted);
        Assert.False(factory.Query(db => db.Courses.Any(c => c.Id == courseId)));
    }

    // The add-students endpoint is a plain endpoint, so it must refuse a missing token itself (see step 9b), and it
    // must not reach another school's group, through either school's address.
    [Fact]
    public async Task AddingStudents_NeedsTheFormsToken_AndStaysInTheOrganisation()
    {
        int athens = Athens, patras = Patras;
        int athensGroup = factory.Query(db => db.CourseGroups.First(g => g.OrganizationId == athens).Id);
        string student = factory.Query(db => db.Memberships
            .First(m => m.OrganizationId == athens && m.Role == MembershipRole.Student && m.Status == MembershipStatus.Active
                        && !db.Enrolments.Any(e => e.StudentId == m.UserId && e.GroupId == athensGroup)).UserId);
        int before = factory.Query(db => db.Enrolments.Count(e => e.GroupId == athensGroup));

        HttpClient eleni = await SignedInAsync(Eleni);
        HttpResponseMessage tokenless = await eleni.PostAsync($"/admin/{athens}/courses/groups/{athensGroup}/students",
            new FormUrlEncodedContent([new("StudentIds", student)]));
        Assert.Equal(HttpStatusCode.BadRequest, tokenless.StatusCode);

        HttpClient nikos = await SignedInAsync(Nikos);
        // Through his own school's address: the group isn't found there.
        HttpResponseMessage own = await nikos.SubmitFormPairsAsync($"/admin/{patras}/courses", $"/admin/{patras}/courses/groups/{athensGroup}/students",
            [new("StudentIds", student)]);
        Assert.Contains("We couldn&#x27;t find that group.", await own.Content.ReadAsStringAsync());
        AssertLandedOn($"/admin/{patras}/courses", own);
        // Through Athens' address: the policy turns him away.
        HttpResponseMessage theirs = await nikos.SubmitFormPairsAsync($"/admin/{patras}/courses", $"/admin/{athens}/courses/groups/{athensGroup}/students",
            [new("StudentIds", student)]);
        Assert.Contains("have access to this page", await theirs.Content.ReadAsStringAsync());

        Assert.Equal(before, factory.Query(db => db.Enrolments.Count(e => e.GroupId == athensGroup)));
    }

    // Enrolments since step 12: the search (a GET form, read with [SupplyParameterFromQuery]), the student page's two
    // forms, and the remove endpoint coming back to the student. On a fresh course and bundle, removed at the end, so
    // the demo enrolments stay as they are.
    [Fact]
    public async Task AStudentsEnrolments_AreSearchedAddedAndRemoved_ThroughTheForms()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        int athens = Athens;
        string root = $"/admin/{athens}";

        string found = await admin.GetStringAsync($"{root}/enrolments?search=GIORGOS");
        Assert.Contains("Giorgos Alexiou", found);
        Assert.DoesNotContain("Maria Vlachou", found);
        Assert.Contains("value=\"GIORGOS\"", found);
        Assert.Contains("No student matches “nobody”", System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync($"{root}/enrolments?search=nobody")));

        string name = $"Clowning {Guid.NewGuid().ToString("N")[..6]}";
        await admin.SubmitFormAsync($"{root}/courses/new", $"{root}/courses/new", new()
        {
            ["_handler"] = "course", ["Input.Name"] = name, ["Input.SessionMinutes"] = "60", ["Input.SessionsPerWeek"] = "1",
        });
        int courseId = factory.Query(db => db.Courses.Single(c => c.Name == name).Id);
        await admin.SubmitFormAsync($"{root}/courses/{courseId}/groups/new", $"{root}/courses/{courseId}/groups/new", new()
        {
            ["_handler"] = "group", ["Input.Name"] = "A", ["Input.Capacity"] = "5",
        });
        await admin.SubmitFormAsync($"{root}/bundles/new", $"{root}/bundles/new", new()
        {
            ["_handler"] = "bundle", ["Input.Name"] = name, ["Input.CourseIds"] = courseId.ToString(),
        });
        int bundleId = factory.Query(db => db.Bundles.Single(b => b.Name == name).Id);

        string giorgos = factory.Query(db => db.Users.Single(u => u.Email == Giorgos).Id);
        string studentPage = $"{root}/enrolments/students/{giorgos}";

        HttpResponseMessage nothing = await admin.SubmitFormAsync(studentPage, studentPage, new() { ["_handler"] = "bundle" });
        Assert.Contains("Choose a bundle.", await nothing.Content.ReadAsStringAsync());
        AssertLandedOn(studentPage, nothing);

        // The bundle form: the courses he already takes stay as they are; the new one is added, through the bundle.
        HttpResponseMessage enrolled = await admin.SubmitFormAsync(studentPage, studentPage, new()
        {
            ["_handler"] = "bundle", ["BundleId"] = bundleId.ToString(), ["PreferredGroup"] = "A",
        });
        AssertLandedOn(studentPage, enrolled);
        int enrolment = factory.Query(db => db.Enrolments.Single(e => e.CourseId == courseId && e.StudentId == giorgos && e.BundleId == bundleId).Id);

        // Remove: the endpoint, back to his page.
        HttpResponseMessage removed = await admin.SubmitFormAsync(studentPage,
            $"{root}/enrolments/{enrolment}/remove?returnUrl={Uri.EscapeDataString(studentPage)}", []);
        Assert.Contains($"Giorgos Alexiou is no longer enrolled in {name}", await removed.Content.ReadAsStringAsync());
        AssertLandedOn(studentPage, removed);
        Assert.False(factory.Query(db => db.Enrolments.Any(e => e.Id == enrolment)));

        await admin.SubmitFormAsync($"{root}/bundles", $"{root}/bundles", new() { ["_handler"] = "delete", ["DeleteId"] = bundleId.ToString() });
        await admin.SubmitFormAsync($"{root}/courses/{courseId}", $"{root}/courses/{courseId}", new() { ["_handler"] = "delete-course" });
        Assert.False(factory.Query(db => db.Courses.Any(c => c.Id == courseId) || db.Bundles.Any(b => b.Id == bundleId)));
    }

    // The remove endpoint: a plain endpoint, so it refuses a missing token itself, and another school's admin can't use
    // it on Athens' enrolments through his own address.
    [Fact]
    public async Task RemovingAnEnrolment_NeedsTheFormsToken_AndStaysInTheOrganisation()
    {
        int athens = Athens, patras = Patras;
        int enrolment = factory.Query(db => db.Enrolments.First(e => e.OrganizationId == athens).Id);

        HttpClient eleni = await SignedInAsync(Eleni);
        HttpResponseMessage tokenless = await eleni.PostAsync($"/admin/{athens}/enrolments/{enrolment}/remove",
            new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.Equal(HttpStatusCode.BadRequest, tokenless.StatusCode);

        HttpClient nikos = await SignedInAsync(Nikos);
        HttpResponseMessage own = await nikos.SubmitFormAsync($"/admin/{patras}/enrolments", $"/admin/{patras}/enrolments/{enrolment}/remove", []);
        Assert.Contains("We couldn&#x27;t find that enrolment.", await own.Content.ReadAsStringAsync());
        AssertLandedOn($"/admin/{patras}/enrolments", own);

        Assert.True(factory.Query(db => db.Enrolments.Any(e => e.Id == enrolment)));
    }

    // Rules since step 13: one EditForm. The page shows the saved rules and their summary; a refused form comes back as
    // typed; tightening the rules says how many timetable classes it flags. Athens' rules are put back at the end.
    [Fact]
    public async Task Rules_AreShownCheckedAndSaved_ThroughTheForm()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        int athens = Athens;
        string page = $"/admin/{athens}/rules";
        OrganizationRules original = factory.Query(db => db.OrganizationRules.AsNoTracking().Single(r => r.OrganizationId == athens));
        OrganizationRules Saved() => factory.Query(db => db.OrganizationRules.AsNoTracking().Single(r => r.OrganizationId == athens));

        // Without the form's token the post is refused before the page runs (the anti-forgery middleware).
        HttpResponseMessage tokenless = await admin.PostAsync(page, new FormUrlEncodedContent(RulesFields(original, ("Input.DayEnds", "12:00"))));
        Assert.Equal(HttpStatusCode.BadRequest, tokenless.StatusCode);
        Assert.Equal(original.DayEnds, Saved().DayEnds);

        string shown = await admin.GetStringAsync(page);
        Assert.Contains($"value=\"{original.DayStarts:HH:mm}", shown);
        Assert.Contains("Last saved", shown);
        Assert.Contains($"to {original.DayEnds:HH:mm}</span>", shown);
        // Step 19: the fields and summary are a WebAssembly island ("webassembly" marker), rendered on the server first.
        Assert.Contains("\"type\":\"webassembly\"", shown);
        Assert.Contains("SecretariArt.Client", shown);

        // The rules are put back even if a check fails, so the tests after this one see them as they were.
        try
        {
            // No day ticked: refused, next to the days, and the rest stays as typed.
            var noDays = RulesFields(original, ("Input.MinSessionMinutes", "47")).Where(f => f.Key != "Input.Days");
            HttpResponseMessage refused = await admin.SubmitFormPairsAsync(page, page, noDays);
            string refusedPage = await refused.Content.ReadAsStringAsync();
            Assert.Contains("Choose at least one teaching day.", refusedPage);
            // Rendered by the island on the server: every day's box is invalid and names the days' message (QA, B14).
            AssertErrorsLinked(refusedPage, "Choose at least one teaching day.");
            Assert.Equal(7, Regex.Matches(refusedPage, @"<input(?=[^>]*name=""Input.Days"")(?=[^>]*aria-invalid=""true"")(?=[^>]*aria-describedby=""days-error"")[^>]*>").Count);
            Assert.Contains("value=\"47\"", refusedPage);
            Assert.Equal(original.MinSessionMinutes, Saved().MinSessionMinutes);

            // A refusal only the service makes (a length off the step): under the longest session, no alert (milestone 8).
            HttpResponseMessage offStep = await admin.SubmitFormPairsAsync(page, page, RulesFields(original,
                ("Input.MinSessionMinutes", "30"), ("Input.MaxSessionMinutes", "170"), ("Input.SlotMinutes", "15")));
            string offStepPage = await offStep.Content.ReadAsStringAsync();
            AssertErrorsLinked(offStepPage, new Dictionary<string, string> { ["max-session"] = "Session lengths must be multiples of the 15-minute step." });
            AssertNoFormAlert(offStepPage);
            Assert.Equal(original.MaxSessionMinutes, Saved().MaxSessionMinutes);

            // From wide rules (whatever earlier tests left), ending the day at noon leaves the evening classes outside it:
            // saved, and the message says so.
            var wide = new OrganizationRules
            {
                TeachingDays = DisplayNames.AllDays.Aggregate(TeachingDays.None, (all, d) => all | d), DayStarts = new(6, 0), DayEnds = new(23, 45),
                SlotMinutes = 15, MinSessionMinutes = 15, MaxSessionMinutes = 240, MinSessionsPerWeek = 1, MaxSessionsPerWeek = 14,
            };
            AssertLandedOn(page, await admin.SubmitFormPairsAsync(page, page, RulesFields(wide)));
            Assert.Equal(new TimeOnly(6, 0), Saved().DayStarts);
            HttpResponseMessage tightened = await admin.SubmitFormPairsAsync(page, page, RulesFields(wide, ("Input.DayEnds", "12:00")));
            string tightenedPage = await tightened.Content.ReadAsStringAsync();
            AssertLandedOn(page, tightened);
            Assert.Contains("in the timetable", tightenedPage);
            Assert.Contains("new problems or notes because of the change", tightenedPage);
            Assert.Equal(new TimeOnly(12, 0), Saved().DayEnds);
        }
        finally
        {
            await admin.SubmitFormPairsAsync(page, page, RulesFields(original));
        }
        // Put back as they were, every field.
        OrganizationRules restored = Saved();
        Assert.Equal((original.TeachingDays, original.DayEnds, original.MaxTeachingHoursPerDay, original.TermStarts, original.TermEnds),
                     (restored.TeachingDays, restored.DayEnds, restored.MaxTeachingHoursPerDay, restored.TermStarts, restored.TermEnds));
    }

    private string GroupEditUrl(int groupId) => $"/admin/{Athens}/courses/groups/{groupId}/edit";

    // Milestone 8: a refusal from the service that belongs to one field shows under that field, marked invalid and
    // linked to it (as B14's messages are), with no alert above the form.
    [Fact]
    public async Task ServiceRefusals_ShowUnderTheirFields_OnClassroomsCoursesGroupsAndBundles()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        string root = $"/admin/{Athens}";
        async Task<string> RefusedAsync(string page, Dictionary<string, string> fields)
        {
            HttpResponseMessage response = await admin.SubmitFormAsync(page, page, fields);
            AssertLandedOn(page, response);
            return await response.Content.ReadAsStringAsync();
        }

        // A classroom's name in use: under Name.
        string room = await RefusedAsync($"{root}/classrooms/new", new()
        {
            ["_handler"] = "classroom", ["Input.Name"] = "main STAGE", ["Input.Capacity"] = "10", ["Input.Floor"] = nameof(FloorType.Standard),
        });
        AssertErrorsLinked(room, new Dictionary<string, string> { ["name"] = "There's already a classroom called Main stage." });
        AssertNoFormAlert(room);

        // A course: the name, then a length and a frequency the rules don't allow (the model's own ranges allow them).
        int courses = factory.Query(db => db.Courses.Count());
        Dictionary<string, string> Course(string name, string minutes, string perWeek) => new()
        {
            ["_handler"] = "course", ["Input.Name"] = name, ["Input.SessionMinutes"] = minutes, ["Input.SessionsPerWeek"] = perWeek,
        };
        string course = await RefusedAsync($"{root}/courses/new", Course("acting i", "90", "1"));
        AssertErrorsLinked(course, new Dictionary<string, string> { ["name"] = "There's already a course called Acting I." });
        AssertNoFormAlert(course);
        course = await RefusedAsync($"{root}/courses/new", Course("Fencing", "5", "1"));
        AssertErrorsLinked(course, new Dictionary<string, string> { ["minutes"] = "Sessions must last between" });
        AssertNoFormAlert(course);
        course = await RefusedAsync($"{root}/courses/new", Course("Fencing", "90", "14"));
        AssertErrorsLinked(course, new Dictionary<string, string> { ["per-week"] = "sessions a week (see Rules)." });
        AssertNoFormAlert(course);
        Assert.Equal(courses, factory.Query(db => db.Courses.Count()));

        // A group's places below the students already in it: under Places.
        var group = factory.Query(db => db.CourseGroups
            .Where(g => g.OrganizationId == Athens && g.Course!.Pricing != CoursePricing.PerClass && g.Enrolments.Count >= 2)
            .Select(g => new { g.Id, g.Name, g.Capacity, g.TeacherId }).First());
        string groupPage = await RefusedAsync(GroupEditUrl(group.Id), new()
        {
            ["_handler"] = "group", ["Input.Name"] = group.Name, ["Input.Capacity"] = "1", ["Input.TeacherId"] = group.TeacherId ?? "",
        });
        AssertErrorsLinked(groupPage, new Dictionary<string, string> { ["capacity"] = "its places can't be fewer" });
        AssertNoFormAlert(groupPage);
        Assert.Equal(group.Capacity, factory.Query(db => db.CourseGroups.Single(g => g.Id == group.Id).Capacity));

        // A bundle: its name in use, then a course from another organisation (a forged post): under Courses.
        int mine = factory.Query(db => db.Courses.First(c => c.OrganizationId == Athens).Id);
        int theirs = factory.Query(db => db.Courses.First(c => c.OrganizationId == Patras).Id);
        string bundle = await RefusedAsync($"{root}/bundles/new", new()
        {
            ["_handler"] = "bundle", ["Input.Name"] = "Year 1 – acting", ["Input.CourseIds"] = mine.ToString(),
        });
        AssertErrorsLinked(bundle, new Dictionary<string, string> { ["name"] = "There's already a bundle called Year 1 – Acting." });
        AssertNoFormAlert(bundle);
        HttpResponseMessage forged = await admin.SubmitFormPairsAsync($"{root}/bundles/new", $"{root}/bundles/new",
        [
            new("_handler", "bundle"), new("Input.Name", "Forged"), new("Input.CourseIds", mine.ToString()), new("Input.CourseIds", theirs.ToString()),
        ]);
        string forgedPage = await forged.Content.ReadAsStringAsync();
        AssertErrorsLinked(forgedPage, "Choose courses from this organisation.");
        Assert.Contains("aria-describedby=\"courses-error\"", forgedPage);
        AssertNoFormAlert(forgedPage);
        Assert.False(factory.Query(db => db.Bundles.Any(b => b.Name == "Forged")));

        // A course naming another school's teacher (a forged post): under Teachers, whose boxes name the message.
        string otherTeacher = factory.Query(db => db.Memberships
            .First(m => m.OrganizationId == Patras && m.Role == MembershipRole.Teacher && m.Status == MembershipStatus.Active).UserId);
        string forgedCourse = await RefusedAsync($"{root}/courses/new", new()
        {
            ["_handler"] = "course", ["Input.Name"] = "Forged course", ["Input.SessionMinutes"] = "90", ["Input.SessionsPerWeek"] = "1",
            ["Input.TeacherIds"] = otherTeacher,
        });
        AssertErrorsLinked(forgedCourse, "Choose teachers from this organisation's approved teachers.");
        Assert.Contains("aria-describedby=\"teachers-error\"", forgedCourse);
        AssertNoFormAlert(forgedCourse);
        Assert.Equal(courses, factory.Query(db => db.Courses.Count()));

        // A group: a teacher who isn't on its course (a forged post), then the name of another group of the course.
        var pair = factory.Query(db => db.CourseGroups
            .Where(g => g.OrganizationId == Athens && g.Course!.Groups.Count >= 2)
            .Select(g => new { g.Id, g.Name, g.Capacity, g.TeacherId, Other = g.Course!.Groups.First(o => o.Id != g.Id).Name,
                               Teachers = g.Course.Teachers.Select(t => t.TeacherId).ToList() }).First());
        // A teacher of Athens who isn't on the course: our own, so the test doesn't depend on which teachers other tests
        // have added (the seed's two both teach that course). Removed again at the end.
        string offEmail = await factory.CreateBrowser().RegisterNewUserAsync("Offcourse");
        string offCourse = factory.Query(db => db.Users.Single(u => u.Email == offEmail).Id);
        int athens = Athens;
        factory.Query(db =>
        {
            db.Memberships.Add(new Membership
            {
                UserId = offCourse, OrganizationId = athens, Role = MembershipRole.Teacher, Status = MembershipStatus.Active,
                RequestedAt = DateTime.UtcNow, DecidedAt = DateTime.UtcNow,
            });
            return db.SaveChanges();
        });
        Dictionary<string, string> Group(string name, string teacher) => new()
        {
            ["_handler"] = "group", ["Input.Name"] = name, ["Input.Capacity"] = pair.Capacity.ToString(), ["Input.TeacherId"] = teacher,
        };
        try
        {
            string notOnCourse = await RefusedAsync(GroupEditUrl(pair.Id), Group(pair.Name, offCourse));
            AssertErrorsLinked(notOnCourse, new Dictionary<string, string> { ["teacher"] = "or add the teacher to the course first" });
            AssertNoFormAlert(notOnCourse);
        }
        finally
        {
            factory.Query(db =>
            {
                db.Memberships.RemoveRange(db.Memberships.Where(m => m.UserId == offCourse));
                db.Users.RemoveRange(db.Users.Where(u => u.Id == offCourse));
                return db.SaveChanges();
            });
        }
        string nameInUse = await RefusedAsync(GroupEditUrl(pair.Id), Group(pair.Other.ToLowerInvariant(), pair.TeacherId ?? ""));
        AssertErrorsLinked(nameInUse, new Dictionary<string, string> { ["name"] = $"already has a group called {pair.Other}." });
        Assert.Contains("aria-describedby=\"name-error\"", nameInUse);
        AssertNoFormAlert(nameInUse);
        var unchanged = factory.Query(db => db.CourseGroups.Where(g => g.Id == pair.Id).Select(g => new { g.Name, g.TeacherId }).Single());
        Assert.Equal((pair.Name, pair.TeacherId), (unchanged.Name, unchanged.TeacherId));
    }

    // The guard against a refusal vanishing: ShowRefusal puts a message on any property the model has, so every field a
    // setup page's service can name must render its message element, named by the field (or its boxes).
    [Theory]
    [InlineData("classrooms/new", "name")]
    [InlineData("courses/new", "name minutes per-week teachers")]
    [InlineData("group", "name capacity teacher")]
    [InlineData("bundles/new", "name courses")]
    [InlineData("rules", "days day-ends slot min-session max-session max-per-week term-starts term-ends")]
    // Step 2: payments and organisations. On a student's page, {charge} is the first charge with forms (Record
    // payment, Change, Waive, each posting to an endpoint that sends a field's refusal back).
    [InlineData("payments/prices", "price-0 price-1 bundle-price-0")]
    [InlineData("payments/settings", "discount-name discount-percent")]
    [InlineData("student", "charge-description charge-amount charge-due discount-kind discount-scope discount-percent discount-reason " +
                           "pay-{charge}-amount pay-{charge}-date pay-{charge}-method pay-{charge}-ref amount-{charge} due-{charge} reason-{charge}")]
    [InlineData("reject", "reason")]
    [InlineData("/organizations/request", "name")]
    [InlineData("/join", "invite-code role")]
    public async Task EveryFieldAServiceCanName_HasAMessageTheFieldNames(string page, string fields)
    {
        HttpClient admin = await SignedInAsync(Eleni);
        int athens = Athens;
        string url = page switch
        {
            "group" => GroupEditUrl(factory.Query(db => db.CourseGroups.First(g => g.OrganizationId == athens).Id)),
            // Eleftheria owes last month's fee, so her charge has all three forms.
            "student" => $"/admin/{athens}/payments/students/{factory.Query(db => db.Users.Single(u => u.Email == "eleftheria@demo.secretariart.app").Id)}",
            // Katerina's request to join is waiting.
            "reject" => $"/admin/{athens}/members/{factory.Query(db => db.Memberships.First(m => m.OrganizationId == athens && m.Status == MembershipStatus.Pending).Id)}/reject",
            _ when page.StartsWith('/') => page,
            _ => $"/admin/{athens}/{page}",
        };
        string html = await admin.GetStringAsync(url);
        string charge = Regex.Match(html, @"<form[^>]*\sid=""pay-(\d+)""").Groups[1].Value;
        foreach (string field in fields.Replace("{charge}", charge).Split(' '))
        {
            Assert.True(html.Split($" id=\"{field}-error\"").Length - 1 == 1, $"{url}: no single #{field}-error.");
            Assert.Matches($"""aria-describedby="(?:[^"]* )?{field}-error[ "]""", html);
        }
    }

    // Giving a group a teacher who already teaches at its times: a clash, but only the Teacher field can fix it, so the
    // message is under it, with no alert (the owner's decision, milestone 8).
    [Fact]
    public async Task AGroupsTeacherClash_IsShownUnderTeacher()
    {
        HttpClient admin = await SignedInAsync(Eleni);
        // A taught group with a class, and a second group of its course meeting at the same time (put straight into the
        // database: the forms would refuse it), with no teacher yet.
        var taught = factory.Query(db => db.ClassSessions
            .Where(s => s.OrganizationId == Athens && s.Group!.TeacherId != null)
            .Select(s => new { s.Group!.CourseId, s.Group.TeacherId, s.ClassroomId, s.Day, s.Starts, s.Ends }).First());
        string name = $"Twin {Guid.NewGuid().ToString("N")[..6]}";
        int twin = factory.Query(db =>
        {
            var group = new CourseGroup { OrganizationId = Athens, CourseId = taught.CourseId, Name = name, Capacity = 5 };
            db.CourseGroups.Add(group);
            db.SaveChanges();
            db.ClassSessions.Add(new ClassSession
            {
                OrganizationId = Athens, GroupId = group.Id, ClassroomId = taught.ClassroomId, Day = taught.Day, Starts = taught.Starts, Ends = taught.Ends,
            });
            db.SaveChanges();
            return group.Id;
        });
        try
        {
            string page = GroupEditUrl(twin);
            HttpResponseMessage refused = await admin.SubmitFormAsync(page, page, new()
            {
                ["_handler"] = "group", ["Input.Name"] = name, ["Input.Capacity"] = "5", ["Input.TeacherId"] = taught.TeacherId!,
            });
            AssertLandedOn(page, refused);
            string refusedPage = await refused.Content.ReadAsStringAsync();
            AssertErrorsLinked(refusedPage, new Dictionary<string, string> { ["teacher"] = "That teacher already teaches" });
            Assert.Contains("aria-describedby=\"teacher-error teacher-help\"", refusedPage);
            AssertNoFormAlert(refusedPage);
            Assert.Null(factory.Query(db => db.CourseGroups.Single(g => g.Id == twin).TeacherId));
        }
        finally
        {
            factory.Query(db =>
            {
                db.ClassSessions.RemoveRange(db.ClassSessions.Where(s => s.GroupId == twin));
                db.CourseGroups.RemoveRange(db.CourseGroups.Where(g => g.Id == twin));
                return db.SaveChanges();
            });
        }
    }

    // The rules form's fields for these rules, one Input.Days per teaching day, with some values changed.
    private static List<KeyValuePair<string, string>> RulesFields(OrganizationRules rules, params (string Key, string Value)[] changes)
    {
        var fields = new Dictionary<string, string>
        {
            ["Input.DayStarts"] = rules.DayStarts.ToString("HH:mm"), ["Input.DayEnds"] = rules.DayEnds.ToString("HH:mm"),
            ["Input.SlotMinutes"] = rules.SlotMinutes.ToString(),
            ["Input.MinSessionMinutes"] = rules.MinSessionMinutes.ToString(), ["Input.MaxSessionMinutes"] = rules.MaxSessionMinutes.ToString(),
            ["Input.MinSessionsPerWeek"] = rules.MinSessionsPerWeek.ToString(), ["Input.MaxSessionsPerWeek"] = rules.MaxSessionsPerWeek.ToString(),
            ["Input.BreakBetweenSessionsMinutes"] = rules.BreakBetweenSessionsMinutes.ToString(),
            ["Input.MaxTeachingHoursPerDay"] = rules.MaxTeachingHoursPerDay?.ToString() ?? "",
            ["Input.TermStarts"] = rules.TermStarts?.ToString("yyyy-MM-dd") ?? "",
            ["Input.TermEnds"] = rules.TermEnds?.ToString("yyyy-MM-dd") ?? "",
        };
        foreach (var (key, value) in changes)
        {
            fields[key] = value;
        }
        return
        [
            new("_handler", "rules"),
            .. DisplayNames.AllDays.Where(d => rules.TeachingDays.HasFlag(d)).Select(d => new KeyValuePair<string, string>("Input.Days", d.ToString())),
            .. fields,
        ];
    }
}
