using System.Net;
using SecretariArt.Models;

namespace SecretariArt.Tests.Integration;

// Milestone 2 through the real pages: an admin sets rules, adds a classroom, a course with a group and a bundle, and
// enrols a student; other people can't reach any of it.
[Collection(IntegrationTests.Name)]
public class AdministrationFlowTests(SecretariArtFactory factory)
{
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
        await browser.SignInAsync(email);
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
            ["Name"] = courseName, ["SessionMinutes"] = "60", ["SessionsPerWeek"] = "1", ["RequiredFeatures"] = nameof(RoomFeatures.Piano),
        });
        string coursePage = await created.Content.ReadAsStringAsync();
        Assert.Contains($"{courseName} added. Add a group to it", coursePage); // lands on the new course's page
        int courseId = factory.Query(db => db.Courses.Single(c => c.Name == courseName).Id);
        AssertLandedOn($"{root}/courses/{courseId}", created);

        HttpResponseMessage group = await admin.SubmitFormAsync($"{root}/courses/{courseId}/groups/new", $"{root}/courses/{courseId}/groups/new",
            new() { ["Name"] = "A", ["Capacity"] = "6" });
        AssertLandedOn($"{root}/courses/{courseId}", group);
        int groupId = factory.Query(db => db.CourseGroups.Single(g => g.CourseId == courseId).Id);

        string giorgos = factory.Query(db => db.Users.Single(u => u.Email == Giorgos).Id);
        HttpResponseMessage enrolled = await admin.SubmitFormAsync($"{root}/enrolments/students/{giorgos}",
            $"{root}/enrolments/students/{giorgos}/group", new() { ["GroupId"] = groupId.ToString() });
        Assert.Contains($"Giorgos Alexiou enrolled in {courseName}, group A.", await enrolled.Content.ReadAsStringAsync());
        AssertLandedOn($"{root}/enrolments/students/{giorgos}", enrolled);

        HttpResponseMessage rules = await admin.SubmitFormAsync($"{root}/rules", $"{root}/rules", new()
        {
            ["Days"] = "Monday", ["DayStarts"] = "10:00", ["DayEnds"] = "22:00", ["SlotMinutes"] = "15",
            ["MinSessionMinutes"] = "45", ["MaxSessionMinutes"] = "180", ["MinSessionsPerWeek"] = "1", ["MaxSessionsPerWeek"] = "3",
            ["BreakBetweenSessionsMinutes"] = "15",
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
            ["Days"] = "Monday", ["DayStarts"] = "18:00", ["DayEnds"] = "09:00", ["SlotMinutes"] = "15",
            ["MinSessionMinutes"] = "45", ["MaxSessionMinutes"] = "180", ["MinSessionsPerWeek"] = "1", ["MaxSessionsPerWeek"] = "3",
            ["BreakBetweenSessionsMinutes"] = "0",
        });
        Assert.Contains("The day must end after it starts.", await rules.Content.ReadAsStringAsync());

        HttpResponseMessage course = await admin.SubmitFormAsync($"{root}/courses/new", $"{root}/courses/new", new()
        {
            ["Name"] = "Marathon rehearsal", ["SessionMinutes"] = "600", ["SessionsPerWeek"] = "1",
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
}
