using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.Tests.Integration;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Services;

// Email notifications step 6 (owner, Q2 A): class changes wait about ten minutes (Email:GroupMinutes) from the first
// and go as one email per person and school; payment emails made at night wait until 08:00 school time; at most 20
// emails a day to a person from a school, then one "more news under the bell" email and nothing more that day. Two
// schools: Athens (Acting A: teacher Dimitra, students Giorgos and Maria) and Patras, where Dimitra is a student.
// The clock starts on Tuesday 1 September 2026, 09:00 UTC (12:00 in Athens).
public sealed class EmailGroupingTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly CapturedEmails _sent = new();
    private readonly NotificationService _notifications;
    private readonly ScheduleService _schedule;
    private readonly BillingService _billing;

    private readonly int _athens, _patras, _hall, _patrasStudio, _actingA, _balletA;
    private readonly ApplicationUser _admin, _dimitra, _giorgos, _maria;

    private const string Giorgos = "giorgos@test.example", Maria = "maria@test.example", Dimitra = "dimitra@test.example";

    public EmailGroupingTests()
    {
        _connection.Open();
        _db = NewContext();
        _db.Database.EnsureCreated();

        _notifications = TestEmail.Notifications(_db, _clock);
        _billing = new BillingService(_db, _notifications, _clock, TestText.Payments);
        var rules = new RulesService(_db, _clock, TestText.Admin);
        _schedule = new ScheduleService(_db, rules, _notifications, _clock, TestText.Schedule);

        _admin = AddUser("Eleni");
        _athens = AddOrganization("Athens Drama School");
        _patras = AddOrganization("Patras Dance Studio");
        foreach (int organization in new[] { _athens, _patras })
        {
            Assert.True(rules.SaveAsync(organization, new RulesInput(
                TeachingDays.Monday | TeachingDays.Tuesday | TeachingDays.Wednesday | TeachingDays.Thursday | TeachingDays.Friday,
                new TimeOnly(9, 0), new TimeOnly(21, 0), 15, 45, 180, 1, 3, 15, 6, null, null)).Result.Succeeded);
        }
        AddRole(_admin, _athens, MembershipRole.Admin);
        _dimitra = AddUser("Dimitra");
        AddRole(_dimitra, _athens, MembershipRole.Teacher);
        AddRole(_dimitra, _patras, MembershipRole.Student);
        _giorgos = AddUser("Giorgos");
        AddRole(_giorgos, _athens, MembershipRole.Student);
        _maria = AddUser("Maria");
        AddRole(_maria, _athens, MembershipRole.Student);

        _hall = AddRoom(_athens, "Main stage");
        _patrasStudio = AddRoom(_patras, "Studio");
        _actingA = AddGroup(_athens, "Acting I", "A", _dimitra);
        _balletA = AddGroup(_patras, "Ballet", "A", null);
        Enrol(_athens, _giorgos, _actingA);
        Enrol(_athens, _maria, _actingA);
        Enrol(_patras, _dimitra, _balletA);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    // ---- Setup helpers ----

    private SecretariArtDbContext NewContext(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).AddInterceptors(interceptors).Options);

    private ApplicationUser AddUser(string name)
    {
        var user = new ApplicationUser
        {
            EmailConfirmed = true, UserName = $"{name.ToLowerInvariant()}@test.example", Email = $"{name.ToLowerInvariant()}@test.example", FirstName = name, LastName = "Test",
        };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    private int AddOrganization(string name)
    {
        var organization = new Organization
        {
            Name = name, City = name, ContactEmail = "x@test.example", Status = OrganizationStatus.Active,
            InviteCode = name[..6].ToUpperInvariant(), RequestedById = _admin.Id,
        };
        _db.Organizations.Add(organization);
        _db.SaveChanges();
        return organization.Id;
    }

    private void AddRole(ApplicationUser user, int organizationId, MembershipRole role)
    {
        _db.Memberships.Add(new Membership { UserId = user.Id, OrganizationId = organizationId, Role = role, Status = MembershipStatus.Active });
        _db.SaveChanges();
    }

    private int AddRoom(int organizationId, string name)
    {
        var room = new Classroom { OrganizationId = organizationId, Name = name, Capacity = 30 };
        _db.Classrooms.Add(room);
        _db.SaveChanges();
        return room.Id;
    }

    private int AddGroup(int organizationId, string course, string group, ApplicationUser? teacher)
    {
        var c = new Course
        {
            OrganizationId = organizationId, Name = course, SessionMinutes = 60, SessionsPerWeek = 2, Pricing = CoursePricing.PerClass, Price = 15,
        };
        if (teacher != null)
        {
            c.Teachers.Add(new CourseTeacher { TeacherId = teacher.Id });
        }
        var g = new CourseGroup { OrganizationId = organizationId, Course = c, Name = group, Capacity = 10, TeacherId = teacher?.Id };
        _db.AddRange(c, g);
        _db.SaveChanges();
        return g.Id;
    }

    private void Enrol(int organizationId, ApplicationUser student, int groupId)
    {
        CourseGroup group = _db.CourseGroups.Single(g => g.Id == groupId);
        _db.Enrolments.Add(new Enrolment { OrganizationId = organizationId, StudentId = student.Id, CourseId = group.CourseId, GroupId = groupId });
        _db.SaveChanges();
    }

    // A class made through the timetable editor, with its notices and emails cleared, so a test sees only its own.
    private async Task<int> ClassAsync(int organizationId, int groupId, int roomId, DayOfWeek day, int hour)
    {
        ServiceResult created = await _schedule.CreateAsync(organizationId, new SessionInput(groupId, roomId, day, new TimeOnly(hour, 0)));
        Assert.True(created.Succeeded, created.Error);
        ClearOutbox();
        return created.CreatedId!.Value;
    }

    private void ClearOutbox()
    {
        _db.OutgoingEmails.ExecuteDelete();
        _db.Notifications.ExecuteDelete();
    }

    private async Task MoveAsync(int organizationId, int classId, int groupId, int roomId, DayOfWeek day, int hour) =>
        Assert.True((await _schedule.UpdateAsync(organizationId, classId, new SessionInput(groupId, roomId, day, new TimeOnly(hour, 0)))).Succeeded);

    private EmailOutboxSender Worker(IEmailSender? sender = null, SecretariArtDbContext? db = null, int groupMinutes = 10) =>
        TestEmail.Worker(db ?? _db, _clock, sender ?? _sent, Settings(groupMinutes));

    private static IOptions<EmailSettings> Settings(int groupMinutes = 10) =>
        Options.Create(new EmailSettings { PublicUrl = TestEmail.PublicUrl, GroupMinutes = groupMinutes });

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    private static string Moved(string from, string to) =>
        $"Acting I (group A) moved from {from} 10:00–11:00 in Main stage to {to} 10:00–11:00 in Main stage.";

    private List<OutgoingEmail> Outbox() => _db.OutgoingEmails.AsNoTracking().OrderBy(e => e.Id).ToList();

    // ---- Grouping class changes ----

    // Eleni moves Acting I A three times in six minutes: nothing leaves until ten minutes after the first move, then
    // one email to each of the group's people, listing the three moves in the order she made them.
    [Fact]
    public async Task ThreeEditsWithinTenMinutes_MakeOneEmailPerPerson_ListingAllThree()
    {
        int classId = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);

        await MoveAsync(_athens, classId, _actingA, _hall, DayOfWeek.Tuesday, 10);
        _clock.Advance(TimeSpan.FromMinutes(3));
        await MoveAsync(_athens, classId, _actingA, _hall, DayOfWeek.Wednesday, 10);
        _clock.Advance(TimeSpan.FromMinutes(3));
        await MoveAsync(_athens, classId, _actingA, _hall, DayOfWeek.Thursday, 10);

        // Six minutes after the first move: still waiting for more.
        Assert.Equal(new OutboxRun(0, 0, 0), await Worker().SendDueAsync());
        _clock.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(new OutboxRun(3, 0, 0, Merged: 6), await Worker().SendDueAsync());

        Assert.Equal([Dimitra, Giorgos, Maria], _sent.All.Select(m => m.To).Order());
        foreach (EmailMessage email in _sent.All)
        {
            Assert.Equal("Athens Drama School: 3 changes to your classes", email.Subject);
            string first = Moved("Monday", "Tuesday"), second = Moved("Tuesday", "Wednesday"), third = Moved("Wednesday", "Thursday");
            Assert.Contains($"\n\n{first}\n\n{second}\n\n{third}\n\nYour classes are on My schedule:\n{TestEmail.PublicUrl}/schedule\n", email.Body);
            Assert.Contains(third, email.HtmlBody);
            // All three are class changes: the one switch for them still works, in the footer and the headers.
            Assert.Contains("Turn off emails about class changes: ", email.Body);
            Assert.StartsWith($"<{TestEmail.PublicUrl}/emails/turn-off/one-click?token=", email.Headers!["List-Unsubscribe"]);
        }
        Assert.StartsWith("Hello Giorgos,", _sent.To(Giorgos).Single().Body);
        Assert.Contains("because you're a teacher at Athens Drama School.", _sent.To(Dimitra).Single().Body);

        // The rows say what happened: one sent per person (with what was sent), the other two went in it.
        var rows = Outbox();
        Assert.Equal(3, rows.Count(r => r.Status == OutgoingEmailStatus.Sent));
        Assert.All(rows.Where(r => r.Status == OutgoingEmailStatus.Sent), r => Assert.Equal("Athens Drama School: 3 changes to your classes", r.Subject));
        Assert.All(rows.Where(r => r.Status == OutgoingEmailStatus.Merged),
            r => Assert.Equal(rows.Single(s => s.Status == OutgoingEmailStatus.Sent && s.UserId == r.UserId).Id, r.MergedIntoId));
        // The bell keeps each change on its own.
        Assert.Equal(3, _db.Notifications.Count(n => n.UserId == _giorgos.Id));
        Assert.Equal(new OutboxRun(0, 0, 0), await Worker().SendDueAsync());
    }

    // A change fifteen minutes after the first is past its ten minutes: the first goes alone, as before, and the late
    // one starts an email of its own.
    [Fact]
    public async Task AnEditFifteenMinutesLater_StartsANewEmail()
    {
        int classId = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);

        await MoveAsync(_athens, classId, _actingA, _hall, DayOfWeek.Tuesday, 10);
        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(3, (await Worker().SendDueAsync()).Sent);
        _clock.Advance(TimeSpan.FromMinutes(5));
        await MoveAsync(_athens, classId, _actingA, _hall, DayOfWeek.Wednesday, 10);
        Assert.Equal(new OutboxRun(0, 0, 0), await Worker().SendDueAsync());
        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(3, (await Worker().SendDueAsync()).Sent);

        List<EmailMessage> his = _sent.To(Giorgos);
        Assert.Equal(2, his.Count);
        // One change: the email of a single change, as before grouping.
        Assert.All(his, m => Assert.Equal("Athens Drama School: your classes changed", m.Subject));
        Assert.Contains(Moved("Monday", "Tuesday"), his[0].Body);
        Assert.DoesNotContain("Wednesday", his[0].Body);
        Assert.Contains(Moved("Tuesday", "Wednesday"), his[1].Body);
        Assert.DoesNotContain(Moved("Monday", "Tuesday"), his[1].Body);
    }

    // Moving a class Giorgos checked in to: the move and the cancelled check-in, one email. Two kinds with their own
    // switches, so the footer offers the settings page rather than one switch, and there's no one-click header.
    [Fact]
    public async Task AMoveWithACheckIn_IsOneEmail()
    {
        int classId = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Wednesday, 19);
        int courseId = _db.CourseGroups.Single(g => g.Id == _actingA).CourseId;
        _db.Bookings.Add(new Booking
        {
            OrganizationId = _athens, SessionId = classId, CourseId = courseId, Date = new DateOnly(2026, 9, 2), StudentId = _giorgos.Id,
            BookedAt = UtcNow,
        });
        _db.SaveChanges();

        await MoveAsync(_athens, classId, _actingA, _hall, DayOfWeek.Thursday, 19);
        Assert.Equal(2, Outbox().Count(e => e.UserId == _giorgos.Id));
        _clock.Advance(TimeSpan.FromMinutes(10));
        await Worker().SendDueAsync();

        EmailMessage email = Assert.Single(_sent.To(Giorgos));
        Assert.Equal("Athens Drama School: 2 changes to your classes", email.Subject);
        Assert.Contains("Acting I (group A) moved from Wednesday 19:00–20:00 in Main stage to Thursday 19:00–20:00 in Main stage.", email.Body);
        Assert.Contains("You won't be billed for it.", email.Body);
        Assert.DoesNotContain("Turn off emails about", email.Body);
        Assert.Contains($"Manage your email settings: {TestEmail.PublicUrl}/account/emails", email.Body);
        Assert.Null(email.Headers);
    }

    // Dimitra teaches at Athens and studies at Patras: a change at each, at the same moment, never share an email.
    [Fact]
    public async Task DimitrasAthensAndPatrasChanges_NeverMerge()
    {
        int athensClass = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);
        int patrasClass = await ClassAsync(_patras, _balletA, _patrasStudio, DayOfWeek.Tuesday, 18);

        await MoveAsync(_athens, athensClass, _actingA, _hall, DayOfWeek.Monday, 12);
        await MoveAsync(_patras, patrasClass, _balletA, _patrasStudio, DayOfWeek.Wednesday, 18);
        _clock.Advance(TimeSpan.FromMinutes(10));
        await Worker().SendDueAsync();

        List<EmailMessage> hers = _sent.To(Dimitra);
        Assert.Equal(2, hers.Count);
        EmailMessage athens = hers.Single(m => m.Subject.StartsWith("Athens", StringComparison.Ordinal));
        EmailMessage patras = hers.Single(m => m.Subject.StartsWith("Patras", StringComparison.Ordinal));
        Assert.All(hers, m => Assert.EndsWith(": your classes changed", m.Subject));
        Assert.DoesNotContain("Patras", athens.Subject + athens.Body + athens.HtmlBody);
        Assert.DoesNotContain("Athens", patras.Subject + patras.Body + patras.HtmlBody);
    }

    // Payment and account emails never wait for class changes, and never take them along.
    [Fact]
    public async Task PaymentAndAccountEmails_AreNeverDelayedOrMergedByGrouping()
    {
        int classId = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);
        await MoveAsync(_athens, classId, _actingA, _hall, DayOfWeek.Tuesday, 10);
        Assert.True((await _billing.AddChargeAsync(_athens, _giorgos.Id, new ChargeInput("Costume hire", 35, new DateOnly(2026, 9, 10)))).Succeeded);

        Assert.Equal(1, (await Worker().SendDueAsync()).Sent);

        EmailMessage charge = Assert.Single(_sent.To(Giorgos));
        Assert.Equal("Athens Drama School: a new charge", charge.Subject);
        Assert.DoesNotContain("moved", charge.Body);
    }

    // Email:GroupMinutes = 0: each class change goes at once, on its own.
    [Fact]
    public async Task GroupMinutesZero_SendsEachChangeAtOnce()
    {
        var notifications = new NotificationService(_db, _clock, TestEmail.Localization(), TestEmail.Outbox(_db, _clock, Settings(groupMinutes: 0)), Settings(0),
            TestEmail.TurnOffTokens());
        var schedule = new ScheduleService(_db, new RulesService(_db, _clock, TestText.Admin), notifications, _clock, TestText.Schedule);
        int classId = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);

        Assert.True((await schedule.UpdateAsync(_athens, classId, new SessionInput(_actingA, _hall, DayOfWeek.Tuesday, new TimeOnly(10, 0)))).Succeeded);
        Assert.True((await schedule.UpdateAsync(_athens, classId, new SessionInput(_actingA, _hall, DayOfWeek.Wednesday, new TimeOnly(10, 0)))).Succeeded);

        Assert.Equal(6, (await Worker(groupMinutes: 0).SendDueAsync()).Sent);
        Assert.All(Outbox(), e => Assert.False(e.Grouped));
    }

    // The provider is down when the grouped email first goes: the next try sends the same email, with all three.
    [Fact]
    public async Task AGroupedEmailThatFails_IsRetriedWithAllItsChanges()
    {
        int classId = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);
        await MoveAsync(_athens, classId, _actingA, _hall, DayOfWeek.Tuesday, 10);
        await MoveAsync(_athens, classId, _actingA, _hall, DayOfWeek.Wednesday, 10);
        await MoveAsync(_athens, classId, _actingA, _hall, DayOfWeek.Thursday, 10);
        _clock.Advance(TimeSpan.FromMinutes(10));

        Assert.Equal(new OutboxRun(0, 3, 0), await Worker(new ThrowingEmailSender()).SendDueAsync());
        // A change made now is past the first one's ten minutes: it doesn't join the retry.
        await MoveAsync(_athens, classId, _actingA, _hall, DayOfWeek.Friday, 10);
        _clock.Advance(EmailOutboxSender.RetryAfter[0]);
        Assert.Equal(new OutboxRun(3, 0, 0, Merged: 6), await Worker().SendDueAsync());

        EmailMessage email = Assert.Single(_sent.To(Giorgos));
        Assert.Equal("Athens Drama School: 3 changes to your classes", email.Subject);
        Assert.DoesNotContain("Friday", email.Body);
    }

    // ---- Two workers ----

    // Two app instances: one claims the first change and, before it takes the others along, the other instance runs
    // the whole outbox. Every change is sent exactly once, whichever email it ends up in.
    [Fact]
    public async Task TwoWorkersMergingTheSameGroup_NeverSendAChangeTwice()
    {
        string[] changes = ["First change.", "Second change.", "Third change."];
        foreach (string change in changes)
        {
            await _notifications.AddAsync([_giorgos.Id], _athens, NotificationKind.ClassChanged, Wording.Same($"Athens Drama School: {change}"), "/schedule");
            await _db.SaveChangesAsync();
            _clock.Advance(TimeSpan.FromMinutes(2));
        }
        _clock.Advance(TimeSpan.FromMinutes(20));
        await using SecretariArtDbContext otherDb = NewContext();
        OutboxRun? other = null;
        await using SecretariArtDbContext slowerDb = NewContext(new RaceBeforeCommand("\"MergedIntoId\"", async _ =>
            other = await Worker(db: otherDb).SendDueAsync()));

        OutboxRun slower = await Worker(db: slowerDb).SendDueAsync();

        // The slower worker holds the first change; the other sends the second and third together.
        Assert.Equal(new OutboxRun(1, 0, 0), slower);
        Assert.Equal(new OutboxRun(1, 0, 0, Merged: 1), other);
        string all = string.Join("\n", _sent.To(Giorgos).Select(m => m.Body));
        Assert.All(changes, change => Assert.Single(System.Text.RegularExpressions.Regex.Matches(all, System.Text.RegularExpressions.Regex.Escape(change))));
        Assert.Equal(new OutboxRun(0, 0, 0), await Worker().SendDueAsync());
    }

    // The other instance runs first, while this one is about to claim: it sends all three in one email, and this one
    // finds nothing left.
    [Fact]
    public async Task AWorkerThatLosesTheClaim_SendsNothingOfTheGroup()
    {
        foreach (string change in new[] { "First change.", "Second change.", "Third change." })
        {
            await _notifications.AddAsync([_giorgos.Id], _athens, NotificationKind.ClassChanged, Wording.Same($"Athens Drama School: {change}"), "/schedule");
            await _db.SaveChangesAsync();
            _clock.Advance(TimeSpan.FromMinutes(2));
        }
        _clock.Advance(TimeSpan.FromMinutes(5));
        await using SecretariArtDbContext otherDb = NewContext();
        await using SecretariArtDbContext slowerDb = NewContext(new RaceBeforeCommand("\"ClaimId\"", async _ =>
            Assert.Equal(new OutboxRun(1, 0, 0, Merged: 2), await Worker(db: otherDb).SendDueAsync())));

        Assert.Equal(new OutboxRun(0, 0, 0), await Worker(db: slowerDb).SendDueAsync());

        EmailMessage email = Assert.Single(_sent.All);
        Assert.Equal("Athens Drama School: 3 changes to your classes", email.Subject);
    }

    // ---- Night-time wait for payment emails ----

    // The hourly billing run at 02:00 in Athens: the reminder waits until 08:00 there (05:00 UTC in summer time).
    [Fact]
    public async Task APaymentReminderAt0200_WaitsUntil0800SchoolTime()
    {
        Assert.True((await _billing.AddChargeAsync(_athens, _giorgos.Id, new ChargeInput("Costume hire", 35, new DateOnly(2026, 9, 4)))).Succeeded);
        ClearOutbox();
        _clock.Advance(TimeSpan.FromHours(14)); // 1 Sept 23:00 UTC = 2 Sept 02:00 in Athens

        Assert.Equal(1, await _billing.SendRemindersAsync());

        OutgoingEmail reminder = Assert.Single(Outbox());
        Assert.Equal(new DateTime(2026, 9, 2, 5, 0, 0), reminder.NextAttemptAt);
        // The bell has it at once.
        Assert.Single(_db.Notifications.Where(n => n.Kind == NotificationKind.PaymentReminder));
        _clock.Advance(TimeSpan.FromHours(6) - TimeSpan.FromSeconds(1));
        Assert.Equal(new OutboxRun(0, 0, 0), await Worker().SendDueAsync());
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(new OutboxRun(1, 0, 0), await Worker().SendDueAsync());
        Assert.Equal("Athens Drama School: a payment is due soon", Assert.Single(_sent.To(Giorgos)).Subject);
    }

    // Class changes don't wait for the morning: a class moved at 02:00 goes after its ten minutes.
    [Fact]
    public async Task AClassChangeAtNight_GoesAfterItsTenMinutes()
    {
        int classId = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);
        _clock.Advance(TimeSpan.FromHours(14));

        await MoveAsync(_athens, classId, _actingA, _hall, DayOfWeek.Tuesday, 10);

        Assert.All(Outbox(), e => Assert.Equal(UtcNow.AddMinutes(10), e.NextAttemptAt));
    }

    // Night is 22:00 to 08:00 school time. The clocks change in Athens at 03:00 (spring forward, last Sunday of March)
    // and 04:00 (back, last Sunday of October); 08:00 always comes once, in that day's offset.
    [Theory]
    [InlineData("2026-09-02T04:59:00", "2026-09-02T05:00:00")] // 07:59 summer time: 08:00
    [InlineData("2026-09-02T05:00:00", "2026-09-02T05:00:00")] // 08:00: at once
    [InlineData("2026-09-02T18:59:00", "2026-09-02T18:59:00")] // 21:59: at once
    [InlineData("2026-09-02T19:00:00", "2026-09-03T05:00:00")] // 22:00: the next morning
    [InlineData("2026-12-01T21:30:00", "2026-12-02T06:00:00")] // 23:30 winter time: 08:00 is 06:00 UTC
    [InlineData("2026-03-29T00:00:00", "2026-03-29T05:00:00")] // 02:00 winter time, the night summer time starts
    [InlineData("2026-03-29T01:30:00", "2026-03-29T05:00:00")] // 04:30 summer time, an hour after the change
    [InlineData("2026-03-28T20:30:00", "2026-03-29T05:00:00")] // 22:30 the evening before: 08:00 in summer time
    [InlineData("2026-10-24T23:00:00", "2026-10-25T06:00:00")] // 02:00 summer time, the night winter time comes back
    [InlineData("2026-10-25T00:30:00", "2026-10-25T06:00:00")] // 03:30, first time round
    [InlineData("2026-10-25T01:30:00", "2026-10-25T06:00:00")] // 03:30, second time round
    [InlineData("2026-10-24T19:30:00", "2026-10-25T06:00:00")] // 22:30 the evening before: 08:00 in winter time
    public void Daytime_IsEightInTheMorningSchoolTime(string madeUtc, string sentUtc)
    {
        Assert.Equal(DateTime.Parse(sentUtc), EmailDigest.Daytime(DateTime.Parse(madeUtc)));
    }

    // ---- The daily limit ----

    // 25 emails for Giorgos from Athens in one day: 20 go, the 21st says the rest are under the bell, the last four
    // aren't sent. The bell has all 25. Dimitra's Patras emails aren't Athens': her own count.
    [Fact]
    public async Task The21stEmailInADay_SaysTheRestAreUnderTheBell_AndNothingMoreGoesThatDay()
    {
        for (int i = 1; i <= 25; i++)
        {
            await _notifications.AddAsync([_giorgos.Id], _athens, NotificationKind.PaymentReceived, Wording.Same($"Athens Drama School: payment number {i} received."), "/payments");
        }
        await _notifications.AddAsync([_dimitra.Id], _patras, NotificationKind.PaymentReceived, Wording.Same("Patras Dance Studio: payment received."), "/payments");
        await _db.SaveChangesAsync();

        Assert.Equal(new OutboxRun(22, 0, 0, Capped: 4), await Worker().SendDueAsync());

        List<EmailMessage> his = _sent.To(Giorgos);
        Assert.Equal(21, his.Count);
        Assert.Contains("Payment number 20 received.", his[19].Body);
        EmailMessage overflow = his[20];
        Assert.Equal("Athens Drama School: more news under the bell", overflow.Subject);
        Assert.Contains("You've had a lot of news from Athens Drama School today, so we won't email you about it again until tomorrow.", overflow.Body);
        Assert.Contains($"Read it all on Notifications:\n{TestEmail.PublicUrl}/notifications\n", overflow.Body);
        Assert.DoesNotContain("number 21", overflow.Body);
        // About the limit, not about receipts: nothing to turn off in it.
        Assert.DoesNotContain("Turn off", overflow.Body);
        Assert.Null(overflow.Headers);
        Assert.Single(_sent.To(Dimitra));
        Assert.Equal(25, _db.Notifications.Count(n => n.UserId == _giorgos.Id));
        Assert.Equal(4, Outbox().Count(e => e.Status == OutgoingEmailStatus.Capped));

        // Later the same day (in Athens): still nothing.
        await _notifications.AddAsync([_giorgos.Id], _athens, NotificationKind.PaymentReceived, Wording.Same("Athens Drama School: one more."), "/payments");
        await _db.SaveChangesAsync();
        Assert.Equal(new OutboxRun(0, 0, 0, Capped: 1), await Worker().SendDueAsync());

        // The next day, 08:00 in Athens (receipts wait for the morning): emails go again.
        _clock.Advance(TimeSpan.FromHours(20)); // 2 Sept 05:00 UTC = 08:00 in Athens
        await _notifications.AddAsync([_giorgos.Id], _athens, NotificationKind.PaymentReceived, Wording.Same("Athens Drama School: a new day."), "/payments");
        await _db.SaveChangesAsync();
        Assert.Equal(new OutboxRun(1, 0, 0), await Worker().SendDueAsync());
        Assert.Contains("A new day.", _sent.To(Giorgos)[^1].Body);
    }

    // A grouped email counts once towards the limit.
    [Fact]
    public async Task AGroupedEmail_CountsOnceTowardsTheLimit()
    {
        for (int i = 1; i <= 19; i++)
        {
            await _notifications.AddAsync([_giorgos.Id], _athens, NotificationKind.PaymentReceived, Wording.Same($"Athens Drama School: payment {i}."), "/payments");
        }
        for (int i = 1; i <= 3; i++)
        {
            await _notifications.AddAsync([_giorgos.Id], _athens, NotificationKind.ClassChanged, Wording.Same($"Athens Drama School: change {i}."), "/schedule");
        }
        await _db.SaveChangesAsync();
        _clock.Advance(TimeSpan.FromMinutes(10));

        Assert.Equal(new OutboxRun(20, 0, 0, Merged: 2), await Worker().SendDueAsync());

        Assert.Equal("Athens Drama School: 3 changes to your classes", _sent.To(Giorgos)[^1].Subject);
    }

    // The limit counts school days: from midnight in Athens, not in UTC.
    [Theory]
    [InlineData("2026-09-01T20:59:00", "2026-08-31T21:00:00")] // 23:59 on 1 Sept in Athens
    [InlineData("2026-09-01T21:00:00", "2026-09-01T21:00:00")] // 00:00 on 2 Sept in Athens
    [InlineData("2026-12-01T22:30:00", "2026-12-01T22:00:00")] // 00:30 on 2 Dec, winter time
    public void TheDayStartsAtMidnightInAthens(string nowUtc, string startUtc)
    {
        Assert.Equal(DateTime.Parse(startUtc), EmailDigest.SchoolDayStart(DateTime.Parse(nowUtc)));
    }

    // ---- Personal data ----

    [Fact]
    public async Task MergedRows_AreClearedWithTheEmailTheyWentIn()
    {
        for (int i = 1; i <= 2; i++)
        {
            await _notifications.AddAsync([_giorgos.Id], _athens, NotificationKind.ClassChanged, Wording.Same($"Athens Drama School: change {i}."), "/schedule");
        }
        await _db.SaveChangesAsync();
        _clock.Advance(TimeSpan.FromMinutes(10));
        await Worker().SendDueAsync();
        _clock.Advance(EmailOutboxSender.KeepBodies);

        Assert.Equal(2, await Worker().ClearOldBodiesAsync());

        Assert.All(Outbox(), e => Assert.Equal(("", null, null, null), (e.To, e.Body, e.HtmlBody, e.Content)));
    }

    // ---- Step 6 review ----

    private async Task NoticeAsync(ApplicationUser person, NotificationKind kind, string text, string url = "/payments")
    {
        await _notifications.AddAsync([person.Id], _athens, kind, Wording.Same($"Athens Drama School: {text}"), url);
        await _db.SaveChangesAsync();
    }

    // Leaving a school and becoming an admin are never held back or swapped for the "more news" email: they go with
    // their own words, past the limit too. They don't count towards it, so a removal sent as the 21st doesn't make the
    // next ordinary email Capped without the "more news" email ever going. Payment emails past the limit are held.
    [Fact]
    public async Task ARemovalOrNewAdminAtTheLimit_StillGoesWithItsOwnWords_AndTheMoreNewsEmailStillComes()
    {
        for (int i = 1; i <= 20; i++)
        {
            await NoticeAsync(_giorgos, NotificationKind.PaymentReceived, $"payment {i} received.");
        }
        await NoticeAsync(_giorgos, NotificationKind.Removed, "you're no longer a student here.");                  // the 21st
        await NoticeAsync(_giorgos, NotificationKind.MadeAdmin, "you're now an admin.", $"/admin/{_athens}/members"); // the 22nd
        await NoticeAsync(_giorgos, NotificationKind.PaymentReceived, "payment 21 received.");                     // the limit's email
        await NoticeAsync(_giorgos, NotificationKind.PaymentReminder, "a fee is due soon.");                        // held
        await NoticeAsync(_giorgos, NotificationKind.Removed, "you're no longer a teacher here.");                  // still goes

        Assert.Equal(new OutboxRun(24, 0, 0, Capped: 1), await Worker().SendDueAsync());

        List<EmailMessage> his = _sent.To(Giorgos);
        Assert.Equal("Athens Drama School: your place changed", his[20].Subject);
        Assert.Contains("You're no longer a student here.", his[20].Body);
        Assert.Equal("Athens Drama School: you're now an admin", his[21].Subject);
        Assert.Equal("Athens Drama School: more news under the bell", his[22].Subject);
        Assert.Contains("You're no longer a teacher here.", his[23].Body);
        Assert.Equal(OutgoingEmailStatus.Capped, Outbox().Single(e => e.Kind == NotificationKind.PaymentReminder).Status);
    }

    // A receipt made at 22:00 waits for the morning; at 23:00 Giorgos turns receipts off from another email's
    // one-click link. In the morning it isn't sent; the bell still has it.
    [Fact]
    public async Task AReceiptTurnedOffWhileWaitingForTheMorning_IsNotSent()
    {
        _clock.Advance(TimeSpan.FromHours(10)); // 19:00 UTC = 22:00 in Athens
        await NoticeAsync(_giorgos, NotificationKind.PaymentReceived, "payment received.");
        _clock.Advance(TimeSpan.FromHours(1));
        string token = TestEmail.TurnOffTokens().Create(_giorgos.Id, NotificationKind.PaymentReceived);
        Assert.True((await TestEmail.Preferences(_db, _clock).TurnOffAsync(token)).Succeeded);

        _clock.Advance(TimeSpan.FromHours(9)); // 08:00 in Athens
        Assert.Equal(new OutboxRun(0, 0, 0, Skipped: 1), await Worker().SendDueAsync());

        Assert.Empty(_sent.All);
        Assert.Equal(OutgoingEmailStatus.Skipped, Assert.Single(Outbox()).Status);
        Assert.Single(_db.Notifications.Where(n => n.UserId == _giorgos.Id));
    }

    // Check-ins turned off while a group waits: the email tells the class changes only, even when the first row (the
    // one that carries the email) is the check-in.
    [Fact]
    public async Task AKindTurnedOffWhileAGroupWaits_LeavesTheRestOfTheGroup()
    {
        await NoticeAsync(_giorgos, NotificationKind.CheckInCancelled, "your check-in was cancelled.", "/schedule");
        await NoticeAsync(_giorgos, NotificationKind.ClassChanged, "first move.", "/schedule");
        await NoticeAsync(_giorgos, NotificationKind.ClassChanged, "second move.", "/schedule");
        Assert.True((await TestEmail.Preferences(_db, _clock).TurnOffAsync(
            TestEmail.TurnOffTokens().Create(_giorgos.Id, NotificationKind.CheckInCancelled))).Succeeded);
        _clock.Advance(TimeSpan.FromMinutes(10));

        Assert.Equal(new OutboxRun(1, 0, 0, Merged: 2, Skipped: 1), await Worker().SendDueAsync());

        EmailMessage email = Assert.Single(_sent.All);
        Assert.Equal("Athens Drama School: 2 changes to your classes", email.Subject);
        Assert.Contains("First move.\n\nSecond move.", email.Body);
        Assert.DoesNotContain("check-in", email.Body);
        // Both class changes: their own switch is offered.
        Assert.Contains("Turn off emails about class changes", email.Body);
    }

    // Everything in a group turned off: nothing is sent, every row says why.
    [Fact]
    public async Task AGroupAllTurnedOff_SendsNothing()
    {
        await NoticeAsync(_giorgos, NotificationKind.ClassChanged, "first move.", "/schedule");
        await NoticeAsync(_giorgos, NotificationKind.ClassChanged, "second move.", "/schedule");
        Assert.True((await TestEmail.Preferences(_db, _clock).TurnOffAsync(
            TestEmail.TurnOffTokens().Create(_giorgos.Id, NotificationKind.ClassChanged))).Succeeded);
        _clock.Advance(TimeSpan.FromMinutes(10));

        Assert.Equal(new OutboxRun(0, 0, 0, Skipped: 2), await Worker().SendDueAsync());

        Assert.Empty(_sent.All);
        Assert.All(Outbox(), e => Assert.Equal(OutgoingEmailStatus.Skipped, e.Status));
    }

    // A grouped email given up after its last try: its merged rows are Failed too (never left as "Merged", which
    // reads as sent).
    [Fact]
    public async Task AGroupThatFails_FailsEveryRowInIt()
    {
        for (int i = 1; i <= 3; i++)
        {
            await NoticeAsync(_giorgos, NotificationKind.ClassChanged, $"move {i}.", "/schedule");
        }
        _clock.Advance(TimeSpan.FromMinutes(10));
        var down = new ThrowingEmailSender();
        await Worker(down).SendDueAsync();
        foreach (TimeSpan wait in EmailOutboxSender.RetryAfter)
        {
            _clock.Advance(wait);
            await Worker(down).SendDueAsync();
        }

        Assert.Equal(EmailOutboxSender.MaxAttempts, down.Attempts);
        Assert.All(Outbox(), e => Assert.Equal(OutgoingEmailStatus.Failed, e.Status));
        Assert.All(Outbox(), e => Assert.NotNull(e.FailedAt));
    }

    // A grouped email past the limit: every row in it is Capped.
    [Fact]
    public async Task AGroupPastTheLimit_CapsEveryRowInIt()
    {
        for (int i = 1; i <= 21; i++)
        {
            await NoticeAsync(_giorgos, NotificationKind.PaymentReceived, $"payment {i}.");
        }
        for (int i = 1; i <= 3; i++)
        {
            await NoticeAsync(_giorgos, NotificationKind.ClassChanged, $"move {i}.", "/schedule");
        }
        _clock.Advance(TimeSpan.FromMinutes(10));

        Assert.Equal(new OutboxRun(21, 0, 0, Capped: 3), await Worker().SendDueAsync());

        Assert.All(Outbox().Where(e => e.Kind == NotificationKind.ClassChanged), e => Assert.Equal(OutgoingEmailStatus.Capped, e.Status));
    }

    // One row's stored words are broken: its email is retried later (and in the end given up), and the run still
    // sends everyone else's.
    [Fact]
    public async Task ABrokenRow_DoesntStopTheRun()
    {
        await NoticeAsync(_giorgos, NotificationKind.ClassChanged, "first move.", "/schedule");
        await NoticeAsync(_giorgos, NotificationKind.ClassChanged, "second move.", "/schedule");
        await NoticeAsync(_maria, NotificationKind.ClassChanged, "a move.", "/schedule");
        int broken = Outbox().Where(e => e.UserId == _giorgos.Id).Max(e => e.Id);
        await _db.OutgoingEmails.Where(e => e.Id == broken).ExecuteUpdateAsync(set => set.SetProperty(e => e.Content, "{not json"));
        _clock.Advance(TimeSpan.FromMinutes(10));

        Assert.Equal(new OutboxRun(1, 1, 0), await Worker().SendDueAsync());

        Assert.Single(_sent.To(Maria));
        Assert.Empty(_sent.To(Giorgos));
    }

    // A grouped row without its stored words (a bug) is never dropped: it goes on its own, the others together.
    [Fact]
    public async Task AGroupedRowWithoutItsWords_GoesOnItsOwn()
    {
        for (int i = 1; i <= 3; i++)
        {
            await NoticeAsync(_giorgos, NotificationKind.ClassChanged, $"move {i}.", "/schedule");
        }
        int wordless = Outbox().Max(e => e.Id);
        await _db.OutgoingEmails.Where(e => e.Id == wordless).ExecuteUpdateAsync(set => set.SetProperty(e => e.Content, (string?)null));
        _clock.Advance(TimeSpan.FromMinutes(10));

        Assert.Equal(new OutboxRun(2, 0, 0, Merged: 1), await Worker().SendDueAsync());

        List<EmailMessage> his = _sent.To(Giorgos);
        Assert.Equal("Athens Drama School: 2 changes to your classes", his[0].Subject);
        Assert.Contains("Move 3.", his[1].Body);
        Assert.DoesNotContain("Move 3.", his[0].Body);
    }
}
