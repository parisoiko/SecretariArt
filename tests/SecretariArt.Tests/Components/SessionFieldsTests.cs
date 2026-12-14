using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Components.Shared;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.Tests.Services;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Components;

// The class form's live clash check (step 18, Interactive Server). It keeps running on its own connection after the page
// was sent, so it checks for itself that the person is an active admin of this organisation before it loads the
// timetable or says anything about it, and again on every change. Rendered here as an interactive server component,
// with the real services over an in-memory database and bUnit's stand-in for who is signed in.
public sealed class SessionFieldsTests : BunitContext, IAsyncLifetime
{
    // Names that only the database knows: if any shows up in the markup, the timetable leaked.
    private const string RoomName = "Black Box Studio", CourseName = "Commedia dell'Arte", GroupName = "Masks";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly BunitAuthorizationContext _auth;
    private int _org, _otherOrg, _room, _group;
    private ApplicationUser _admin = null!, _pending = null!, _otherAdmin = null!, _student = null!, _teacher = null!;

    public SessionFieldsTests()
    {
        _connection.Open();
        Services.AddDbContext<SecretariArtDbContext>(o => o.UseSqlite(_connection));
        Services.AddSingleton<TimeProvider>(new MovableClock());
        Services.AddLocalization();
        Services.AddScoped<IMembershipService, MembershipService>();
        Services.AddScoped<IRulesService, RulesService>();
        Services.AddScoped<INotificationService, NotificationService>();
        Services.AddScoped<IBillingService, BillingService>();
        Services.AddScoped<IEmailOutbox, EmailOutbox>();
        Services.AddSingleton<EmailRenderer>();
        Services.AddSingleton(TestEmail.TurnOffTokens());
        Services.AddSingleton(TestEmail.Settings());
        Services.AddScoped<IScheduleService, ScheduleService>();
        _auth = AddAuthorization();
        // As in the page: an Interactive Server island, live on its circuit.
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    public async Task InitializeAsync()
    {
        await using SecretariArtDbContext db = Db();
        await db.Database.EnsureCreatedAsync();
        _admin = AddUser(db, "admin");
        _pending = AddUser(db, "pending");
        _otherAdmin = AddUser(db, "other");
        _student = AddUser(db, "student");
        _teacher = AddUser(db, "teacher");
        _org = AddOrganization(db, "Athens", _admin);
        _otherOrg = AddOrganization(db, "Patras", _otherAdmin);
        AddMembership(db, _admin, _org, MembershipRole.Admin, MembershipStatus.Active);
        AddMembership(db, _pending, _org, MembershipRole.Admin, MembershipStatus.Pending);
        AddMembership(db, _student, _org, MembershipRole.Student, MembershipStatus.Active);
        AddMembership(db, _teacher, _org, MembershipRole.Teacher, MembershipStatus.Active);
        AddMembership(db, _otherAdmin, _otherOrg, MembershipRole.Admin, MembershipStatus.Active);

        ServiceResult rules = await new RulesService(db, new MovableClock(), TestText.Admin).SaveAsync(_org, new RulesInput(
            TeachingDays.Monday | TeachingDays.Tuesday, new TimeOnly(9, 0), new TimeOnly(21, 0), 15, 45, 180, 1, 3, 15, null, null, null));
        Assert.True(rules.Succeeded, rules.Error);
        var room = new Classroom { OrganizationId = _org, Name = RoomName, Capacity = 20 };
        var course = new Course { OrganizationId = _org, Name = CourseName, SessionMinutes = 90, SessionsPerWeek = 1 };
        var group = new CourseGroup { OrganizationId = _org, Course = course, Name = GroupName, Capacity = 12 };
        db.AddRange(room, course, group);
        await db.SaveChangesAsync();
        (_room, _group) = (room.Id, group.Id);
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    private SecretariArtDbContext Db() =>
        new(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);

    private static ApplicationUser AddUser(SecretariArtDbContext db, string name)
    {
        var user = new ApplicationUser { EmailConfirmed = true, UserName = $"{name}@test.example", Email = $"{name}@test.example", FirstName = name, LastName = "Test" };
        db.Users.Add(user);
        db.SaveChanges();
        return user;
    }

    private static int AddOrganization(SecretariArtDbContext db, string name, ApplicationUser owner)
    {
        var organization = new Organization
        {
            Name = name, City = name, ContactEmail = "x@test.example", Status = OrganizationStatus.Active,
            InviteCode = name.ToUpperInvariant(), RequestedById = owner.Id,
        };
        db.Organizations.Add(organization);
        db.SaveChanges();
        return organization.Id;
    }

    private static void AddMembership(SecretariArtDbContext db, ApplicationUser user, int organizationId, MembershipRole role, MembershipStatus status)
    {
        db.Memberships.Add(new Membership { UserId = user.Id, OrganizationId = organizationId, Role = role, Status = status });
        db.SaveChanges();
    }

    // The school's own status: anything but Active (waiting for approval, or turned down) takes every right away, as
    // a suspension would (MembershipQueries.Live).
    private void SetSchoolStatus(OrganizationStatus status)
    {
        using SecretariArtDbContext db = Db();
        db.Organizations.Single(o => o.Id == _org).Status = status;
        db.SaveChanges();
    }

    private void SetAdminStatus(MembershipStatus status)
    {
        using SecretariArtDbContext db = Db();
        db.Memberships.Single(m => m.UserId == _admin.Id && m.OrganizationId == _org).Status = status;
        db.SaveChanges();
    }

    private void SignIn(ApplicationUser user)
    {
        _auth.SetAuthorized(user.UserName!);
        _auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, user.Id));
    }

    // "Add a class" with every field filled in: Monday 10:00 in the room, as after a refused post.
    private IRenderedComponent<SessionFields> RenderFilledIn() =>
        Render<SessionFields>(p => p
            .Add(c => c.FormName, "add")
            .Add(c => c.OrganizationId, _org)
            .Add(c => c.WithGroup, true)
            .Add(c => c.GroupId, _group)
            .Add(c => c.Day, DayOfWeek.Monday)
            .Add(c => c.Starts, new TimeOnly(10, 0))
            .Add(c => c.ClassroomId, _room));

    // Something positive to wait for: data-live is set once start-up (the rights check, the lists, the first verdict)
    // has finished, allowed or not. Checking for absence before then would prove nothing.
    private static void WaitUntilStarted(IRenderedComponent<SessionFields> cut) =>
        cut.WaitForAssertion(() => Assert.Equal("on", cut.Find(".live-check").GetAttribute("data-live")));

    private static void AssertNothingFromTheDatabase(IRenderedComponent<SessionFields> cut)
    {
        Assert.Empty(cut.FindAll(".live-check-result"));
        Assert.Contains("Choose the group, day, time and room", cut.Find(".live-check").TextContent);
        Assert.DoesNotContain(RoomName, cut.Markup);
        Assert.DoesNotContain(CourseName, cut.Markup);
        Assert.DoesNotContain(GroupName, cut.Markup);
        // Only "Choose…" in each list: no groups, days or rooms.
        Assert.All(cut.FindAll("select"), s => Assert.Equal(["Choose…"], s.QuerySelectorAll("option").Select(o => o.TextContent)));
    }

    [Fact]
    public void AnActiveAdmin_GetsAVerdict()
    {
        SignIn(_admin);

        IRenderedComponent<SessionFields> cut = RenderFilledIn();

        WaitUntilStarted(cut);
        Assert.Single(cut.FindAll(".live-check-result"));
        Assert.Contains("ends 11:30", cut.Find(".live-check-result").TextContent);
        // The lists come from the database (the control for the tests below, which expect none of this).
        Assert.Contains(RoomName, cut.Markup);
        Assert.Contains(CourseName, cut.Markup);

        // Another day, checked again over the "connection".
        cut.Find("#add-day").Change(nameof(DayOfWeek.Tuesday));
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".live-check-result")));
    }

    public static TheoryData<string> Outsiders =>
    [
        "another organisation's admin", "a pending admin", "a student here", "a teacher here", "an admin of a school not yet approved", "signed out",
    ];

    [Theory]
    [MemberData(nameof(Outsiders))]
    public void SomeoneWhoIsNotAnActiveAdminHere_GetsNoVerdict_AndSeesNothingFromTheDatabase(string who)
    {
        switch (who)
        {
            case "another organisation's admin": SignIn(_otherAdmin); break;
            case "a pending admin": SignIn(_pending); break;
            case "a student here": SignIn(_student); break;
            case "a teacher here": SignIn(_teacher); break;
            case "an admin of a school not yet approved": SignIn(_admin); SetSchoolStatus(OrganizationStatus.Pending); break;
            default: _auth.SetNotAuthorized(); break;
        }

        IRenderedComponent<SessionFields> cut = RenderFilledIn();
        WaitUntilStarted(cut);
        AssertNothingFromTheDatabase(cut);

        // And changing a field (the browser can send any value over the connection) still checks nothing.
        cut.Find("#add-room").Change(_room.ToString());
        cut.Find("#add-day").Change(nameof(DayOfWeek.Monday));

        AssertNothingFromTheDatabase(cut);
    }

    [Theory]
    [InlineData("no longer an admin")]
    [InlineData("the school is no longer active")]
    public void RightsLostWhileTheFormIsOpen_TheNextChangeGetsNoVerdict(string what)
    {
        SignIn(_admin);
        IRenderedComponent<SessionFields> cut = RenderFilledIn();
        WaitUntilStarted(cut);
        Assert.Single(cut.FindAll(".live-check-result"));

        if (what == "no longer an admin")
        {
            SetAdminStatus(MembershipStatus.Pending);
        }
        else
        {
            SetSchoolStatus(OrganizationStatus.Rejected);
        }
        cut.Find("#add-day").Change(nameof(DayOfWeek.Tuesday));

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".live-check-result")));
        Assert.Contains("Choose the group, day, time and room", cut.Find(".live-check").TextContent);

        // Refused for good: back as an admin, the open island still says nothing (a fresh page would load again).
        SetAdminStatus(MembershipStatus.Active);
        SetSchoolStatus(OrganizationStatus.Active);
        cut.Find("#add-day").Change(nameof(DayOfWeek.Monday));
        Assert.Empty(cut.FindAll(".live-check-result"));
    }

    // B6 step 7 (the QA probe "Rights lost, live"): a second admin removes this one, through the real removal, while
    // the form is open. The next change gets no verdict, and nothing more from the timetable.
    [Fact]
    public async Task RemovedAsAnAdminByAnotherAdmin_WhileTheFormIsOpen_TheNextChangeGetsNoVerdict()
    {
        SignIn(_admin);
        IRenderedComponent<SessionFields> cut = RenderFilledIn();
        WaitUntilStarted(cut);
        Assert.Single(cut.FindAll(".live-check-result"));

        await using (SecretariArtDbContext db = Db())
        {
            ApplicationUser second = AddUser(db, "second");
            AddMembership(db, second, _org, MembershipRole.Admin, MembershipStatus.Active);
            var clock = new MovableClock();
            var notifications = TestEmail.Notifications(db, clock);
            var memberships = new MembershipService(db, clock, notifications, new BillingService(db, notifications, clock, TestText.Payments),
                TestEmail.Settings(), TestText.Account, TestText.Admin);
            ServiceResult removed = await memberships.RemoveAsync(_org, _admin.Id, [MembershipRole.Admin], second.Id);
            Assert.True(removed.Succeeded, removed.Error);
        }
        cut.Find("#add-day").Change(nameof(DayOfWeek.Tuesday));

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".live-check-result")));
        Assert.Contains("Choose the group, day, time and room", cut.Find(".live-check").TextContent);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
        }
    }

    // Greek step 5: on a Greek page the fields, the days and the live verdict are Greek; the typed names stay as typed.
    // The circuit runs in the culture of the request that started it, which the thread's culture stands in for here.
    [Fact]
    public void TheFieldsAndTheVerdict_SpeakGreek()
    {
        SignIn(_admin);
        TestCulture.In(TestCulture.Greek, () =>
        {
            IRenderedComponent<SessionFields> cut = RenderFilledIn();
            WaitUntilStarted(cut);

            Assert.Equal("Τμήμα", cut.Find("label[for=add-group]").TextContent);
            Assert.Equal(["Επιλέξτε…", "Δευτέρα", "Τρίτη"], cut.FindAll("#add-day option").Select(o => o.TextContent));
            Assert.Equal($"{CourseName} · {GroupName} (1 ώ. 30 λεπ.)", cut.Find("#add-group option[value='" + _group + "']").TextContent);
            // No teacher yet: it can go here, with a note.
            string note = cut.Find(".live-check-result").TextContent;
            Assert.Contains("Μπορεί να μπει εδώ, με σημείωση", note);
            Assert.Contains("(λήγει στις 11:30)", note);
            Assert.Contains($"Το τμήμα {GroupName} δεν έχει ακόμη ανάθεση διδασκαλίας.", note);

            // Off the quarter hour: it can't.
            cut.Find("#add-starts").Change("10:05");
            cut.WaitForAssertion(() => Assert.Contains("Δεν μπορεί να μπει εδώ", cut.Find(".live-check-result").TextContent));
            Assert.Contains("Οι ώρες μαθήματος ξεκινούν κάθε 15 λεπτά από τις 09:00 (δείτε τους κανόνες).", cut.Find(".live-check-result").TextContent);
            Assert.Empty(Integration.GreekAccountPagesTests.EnglishWords(cut.Markup, [RoomName, CourseName, GroupName]));
            return cut;
        });
    }
}
