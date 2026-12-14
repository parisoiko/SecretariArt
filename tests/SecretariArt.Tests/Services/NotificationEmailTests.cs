using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Services;

// Email notifications step 4: every notification has a kind, and the kinds the owner chose (Q1 A: everything about
// your own classes, payments and place at the school) also queue one email per person, in the same save, naming
// only that school. Two schools: Athens (Acting A: teacher Dimitra, students Giorgos and Maria; Petros also teaches
// Acting) and Patras, where Dimitra is a student. The clock starts on Tuesday 1 September 2026.
public sealed class NotificationEmailTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly NotificationService _notifications;
    private readonly ScheduleService _schedule;
    private readonly CourseService _courses;
    private readonly BillingService _billing;
    private readonly MembershipService _memberships;

    private readonly int _athens, _patras, _hall, _patrasStudio, _actingA, _balletA;
    private readonly ApplicationUser _admin, _dimitra, _petros, _giorgos, _maria;

    // The kinds that stay on the bell only (notices about other people, and rows from before kinds). Every other kind
    // is emailed. Changing either list is a product decision (the owner's Q1).
    private static readonly NotificationKind[] BellOnly = [NotificationKind.General, NotificationKind.AdminNotice];

    public NotificationEmailTests()
    {
        _connection.Open();
        _db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();

        _notifications = TestEmail.Notifications(_db, _clock);
        _billing = new BillingService(_db, _notifications, _clock, TestText.Payments);
        _memberships = new MembershipService(_db, _clock, _notifications, _billing, TestEmail.Settings(), TestText.Account, TestText.Admin);
        var rules = new RulesService(_db, _clock, TestText.Admin);
        _schedule = new ScheduleService(_db, rules, _notifications, _clock, TestText.Schedule);
        _courses = new CourseService(_db, rules, _memberships, _notifications, _clock, TestText.Admin);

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
        _petros = AddUser("Petros");
        AddRole(_petros, _athens, MembershipRole.Teacher);
        _giorgos = AddUser("Giorgos");
        AddRole(_giorgos, _athens, MembershipRole.Student);
        _maria = AddUser("Maria");
        AddRole(_maria, _athens, MembershipRole.Student);

        _hall = AddRoom(_athens, "Main stage");
        _patrasStudio = AddRoom(_patras, "Studio");
        _actingA = AddGroup(_athens, "Acting I", "A", _dimitra, [_dimitra, _petros]);
        _balletA = AddGroup(_patras, "Ballet", "A", null, []);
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

    private int AddGroup(int organizationId, string course, string group, ApplicationUser? teacher, ApplicationUser[] courseTeachers)
    {
        var c = new Course
        {
            OrganizationId = organizationId, Name = course, SessionMinutes = 60, SessionsPerWeek = 2, Pricing = CoursePricing.PerClass, Price = 15,
        };
        foreach (ApplicationUser t in courseTeachers)
        {
            c.Teachers.Add(new CourseTeacher { TeacherId = t.Id });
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

    private List<OutgoingEmail> Outbox() => _db.OutgoingEmails.AsNoTracking().OrderBy(e => e.Id).ToList();

    private static string Link(string path) => $"{TestEmail.PublicUrl}{path}";

    // ---- The kinds ----

    [Fact]
    public void EveryKind_IsEitherEmailedOrDeliberatelyBellOnly()
    {
        // A new kind throws in NotificationEmails.For until someone decides; this runs every one of them.
        foreach (NotificationKind kind in Enum.GetValues<NotificationKind>())
        {
            Assert.Equal(!BellOnly.Contains(kind), NotificationEmails.IsEmailed(kind));
            if (NotificationEmails.For(kind) is NotificationEmail how)
            {
                foreach (var culture in new[] { TestCulture.English, TestCulture.Greek })
                {
                    // A key that isn't there comes back as itself: "Notify.X.Subject".
                    foreach (string words in new[] { how.Subject(culture), how.LeadIn(culture), how.OpenIn(culture) })
                    {
                        Assert.False(string.IsNullOrWhiteSpace(words) || words.StartsWith("Notify.", StringComparison.Ordinal),
                            $"{kind} has no subject, lead or page in {culture.Name}: {words}");
                    }
                }
            }
        }
    }

    [Fact]
    public void AKindNobodyDecidedOn_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NotificationEmails.For((NotificationKind)999));
    }

    // When each emailed kind leaves the outbox, and which go even past the daily limit (steps 6 and 7). A new kind
    // fails here until someone puts it in a list on purpose (or leaves it AtOnce and limited, also on purpose).
    // Changing a list is a product decision (the owner's Q2; the limit's exceptions are membership news).
    [Fact]
    public void EveryEmailedKind_HasItsTimingAndLimitChosen()
    {
        NotificationKind[] grouped = [NotificationKind.ClassChanged, NotificationKind.TeachingChanged, NotificationKind.CheckInCancelled];
        NotificationKind[] daytime =
        [
            NotificationKind.PaymentReminder, NotificationKind.PaymentOverdue, NotificationKind.NewCharge, NotificationKind.PaymentReceived,
            NotificationKind.PaymentRemoved, NotificationKind.ChargeWaived,
        ];
        NotificationKind[] pastTheLimit =
        [
            NotificationKind.JoinApproved, NotificationKind.Removed, NotificationKind.MadeAdmin, NotificationKind.OrganizationApproved,
            NotificationKind.OfficeEmailChanged,
        ];
        // Turned down: the admin's own words, so counted (security review, step 7).
        NotificationKind[] atOnceAndLimited = [NotificationKind.JoinTurnedDown, NotificationKind.OrganizationTurnedDown];

        foreach (NotificationKind kind in Enum.GetValues<NotificationKind>().Where(NotificationEmails.IsEmailed))
        {
            Assert.True(grouped.Contains(kind) || daytime.Contains(kind) || pastTheLimit.Contains(kind) || atOnceAndLimited.Contains(kind),
                $"Decide when {kind} emails go and whether the daily limit holds them back, then list it here.");
            EmailTiming expected = grouped.Contains(kind) ? EmailTiming.Grouped : daytime.Contains(kind) ? EmailTiming.Daytime : EmailTiming.AtOnce;
            Assert.Equal(expected, NotificationEmails.Timing(kind));
            Assert.Equal(pastTheLimit.Contains(kind), NotificationEmails.GoesPastTheLimit(kind));
        }
    }

    public static TheoryData<NotificationKind> EmailedKinds() =>
        [.. Enum.GetValues<NotificationKind>().Where(k => !BellOnly.Contains(k))];

    public static TheoryData<NotificationKind> BellOnlyKinds() => [.. BellOnly];

    [Theory]
    [MemberData(nameof(EmailedKinds))]
    public async Task AnEmailedKind_QueuesOneEmail_ToThePerson_AboutTheSchool_WithALink(NotificationKind kind)
    {
        await _notifications.AddAsync([_giorgos.Id, _giorgos.Id], _athens, kind, Wording.Same("Athens Drama School: something of yours changed."), "/payments");
        await _db.SaveChangesAsync();

        Notification bell = Assert.Single(_db.Notifications.AsNoTracking());
        Assert.Equal((kind, _giorgos.Id), (bell.Kind, bell.UserId));
        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Equal((kind, _giorgos.Id, (int?)_athens, "giorgos@test.example", OutgoingEmailStatus.Queued),
            (email.Kind, email.UserId, email.OrganizationId, email.To, email.Status));
        Assert.StartsWith("Athens Drama School: ", email.Subject);
        Assert.Contains("Hello Giorgos,\n\nSomething of yours changed.\n", email.Body);
        Assert.Contains($"\n{Link("/payments")}\n", email.Body);
        Assert.Contains($"href=\"{Link("/payments")}\"", email.HtmlBody);
        Assert.Contains("You get this email because you're a student at Athens Drama School.", email.Body);
        Assert.DoesNotContain("Patras", email.Body + email.HtmlBody + email.Subject);
    }

    [Theory]
    [MemberData(nameof(BellOnlyKinds))]
    public async Task ABellOnlyKind_QueuesNoEmail(NotificationKind kind)
    {
        await _notifications.AddAsync([_admin.Id, _giorgos.Id], _athens, kind, Wording.Same("Athens Drama School: Eleni made Maria an admin."), $"/admin/{_athens}/members");
        await _db.SaveChangesAsync();

        Assert.Equal(2, _db.Notifications.Count(n => n.Kind == kind));
        Assert.Empty(Outbox());
    }

    [Fact]
    public async Task ANotificationNeverSaved_OrRolledBack_SendsNothing()
    {
        int classId = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);

        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            Assert.True((await _schedule.UpdateAsync(_athens, classId, new SessionInput(_actingA, _hall, DayOfWeek.Thursday, new TimeOnly(10, 0)))).Succeeded);
            Assert.Equal(3, _db.OutgoingEmails.Count());
            await transaction.RollbackAsync();
        }
        _db.ChangeTracker.Clear();
        Assert.Empty(Outbox());
        Assert.Empty(_db.Notifications);

        // Added but never saved (the change was refused or abandoned): nothing either.
        await _notifications.AddAsync([_giorgos.Id], _athens, NotificationKind.ClassChanged, Wording.Same("Athens Drama School: a change."), "/schedule");
        _db.ChangeTracker.Clear();
        Assert.Empty(Outbox());
    }

    // Step 9 (technical default 11): an address nobody has confirmed gets no notification emails; its bell still rings.
    [Fact]
    public async Task AnUnconfirmedAddress_GetsTheBellButNoEmail()
    {
        int classId = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);
        _db.Users.Where(u => u.Id == _giorgos.Id).ExecuteUpdate(u => u.SetProperty(x => x.EmailConfirmed, false));

        Assert.True((await _schedule.UpdateAsync(_athens, classId, new SessionInput(_actingA, _hall, DayOfWeek.Thursday, new TimeOnly(10, 0)))).Succeeded);

        Assert.Single(_db.Notifications, n => n.UserId == _giorgos.Id && n.Kind == NotificationKind.ClassChanged);
        Assert.DoesNotContain(Outbox(), e => e.To == _giorgos.Email);
        // The others in the group still get theirs.
        Assert.Contains(Outbox(), e => e.To == _maria.Email);
        Assert.Contains(Outbox(), e => e.To == _dimitra.Email);
    }

    // ---- The places that raise them ----

    [Fact]
    public async Task MovingAClass_EmailsEachStudentAndTheTeacherOnce()
    {
        int classId = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);

        Assert.True((await _schedule.UpdateAsync(_athens, classId, new SessionInput(_actingA, _hall, DayOfWeek.Thursday, new TimeOnly(10, 0)))).Succeeded);

        var emails = Outbox();
        Assert.Equal(["dimitra@test.example", "giorgos@test.example", "maria@test.example"], emails.Select(e => e.To).Order());
        Assert.All(emails, e =>
        {
            Assert.Equal((NotificationKind.ClassChanged, (int?)_athens), (e.Kind, e.OrganizationId));
            Assert.Equal("Athens Drama School: your classes changed", e.Subject);
            Assert.Contains("Acting I (group A) moved from Monday 10:00–11:00 in Main stage to Thursday 10:00–11:00 in Main stage.", e.Body);
            Assert.Contains($"Your classes are on My schedule:\n{Link("/schedule")}\n", e.Body);
        });
        Assert.Contains("because you're a teacher at Athens Drama School.", emails.Single(e => e.UserId == _dimitra.Id).Body);
        Assert.Contains("because you're a student at Athens Drama School.", emails.Single(e => e.UserId == _giorgos.Id).Body);
        Assert.Equal(3, _db.Notifications.Count(n => n.Kind == NotificationKind.ClassChanged));
    }

    [Fact]
    public async Task DimitrasEmails_EachNameOnlyTheirOwnSchool()
    {
        int athensClass = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);
        int patrasClass = await ClassAsync(_patras, _balletA, _patrasStudio, DayOfWeek.Tuesday, 18);

        Assert.True((await _schedule.UpdateAsync(_athens, athensClass, new SessionInput(_actingA, _hall, DayOfWeek.Monday, new TimeOnly(12, 0)))).Succeeded);
        Assert.True((await _schedule.UpdateAsync(_patras, patrasClass, new SessionInput(_balletA, _patrasStudio, DayOfWeek.Wednesday, new TimeOnly(18, 0)))).Succeeded);

        var hers = Outbox().Where(e => e.UserId == _dimitra.Id).ToList();
        Assert.Equal(2, hers.Count);
        OutgoingEmail athens = hers.Single(e => e.OrganizationId == _athens), patras = hers.Single(e => e.OrganizationId == _patras);
        Assert.Contains("because you're a teacher at Athens Drama School.", athens.Body);
        Assert.Contains("because you're a student at Patras Dance Studio.", patras.Body);
        Assert.DoesNotContain("Patras", athens.Subject + athens.Body + athens.HtmlBody);
        Assert.DoesNotContain("Athens", patras.Subject + patras.Body + patras.HtmlBody);
    }

    [Fact]
    public async Task MovingAClass_WithACheckIn_EmailsTheCancelledCheckInToo()
    {
        int classId = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Wednesday, 19);
        int courseId = _db.CourseGroups.Single(g => g.Id == _actingA).CourseId;
        _db.Bookings.Add(new Booking
        {
            OrganizationId = _athens, SessionId = classId, CourseId = courseId, Date = new DateOnly(2026, 9, 2), StudentId = _giorgos.Id,
            BookedAt = _clock.GetUtcNow().UtcDateTime,
        });
        _db.SaveChanges();

        Assert.True((await _schedule.UpdateAsync(_athens, classId, new SessionInput(_actingA, _hall, DayOfWeek.Thursday, new TimeOnly(19, 0)))).Succeeded);

        var his = Outbox().Where(e => e.UserId == _giorgos.Id).ToList();
        Assert.Equal([NotificationKind.ClassChanged, NotificationKind.CheckInCancelled], his.Select(e => e.Kind).Order());
        OutgoingEmail cancelled = his.Single(e => e.Kind == NotificationKind.CheckInCancelled);
        Assert.Equal("Athens Drama School: cancelled check-ins", cancelled.Subject);
        // The bell's "check in to another class on your Schedule" is the email's link instead, not said twice.
        Assert.Contains("You won't be billed for it.\n\nTo check in to another class, open My schedule:\n" + Link("/schedule?tab=book") + "\n", cancelled.Body);
    }

    [Fact]
    public async Task ChangingAGroupsTeacher_EmailsTheNewAndTheOldTeacher()
    {
        await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);

        Assert.True((await _courses.UpdateGroupAsync(_athens, _actingA, new GroupInput("A", 10, _petros.Id))).Succeeded);

        var emails = Outbox();
        Assert.Equal(new[] { _dimitra.Id, _petros.Id }.Order(), emails.Select(e => e.UserId).Order());
        Assert.All(emails, e => Assert.Equal((NotificationKind.TeachingChanged, "Athens Drama School: the groups you teach changed"), (e.Kind, e.Subject)));
        Assert.Contains("You now teach Acting I (group A).\n\nYour classes are on My schedule:", emails.Single(e => e.UserId == _petros.Id).Body);
        Assert.DoesNotContain("It's in your Schedule", emails.Single(e => e.UserId == _petros.Id).Body);
        Assert.Contains("You no longer teach Acting I (group A).", emails.Single(e => e.UserId == _dimitra.Id).Body);
    }

    [Fact]
    public async Task Payments_EmailTheStudent_EachWithItsKind()
    {
        // A new charge, then the reminder (due within three days), a payment, its removal and the waiver.
        Assert.True((await _billing.AddChargeAsync(_athens, _giorgos.Id, new ChargeInput("Costume hire", 35, new DateOnly(2026, 9, 3)))).Succeeded);
        int chargeId = _db.Charges.Single().Id;
        Assert.Equal(1, await _billing.SendRemindersAsync());
        Assert.Equal(0, await _billing.SendRemindersAsync());
        Assert.True((await _billing.RecordPaymentAsync(_athens, chargeId, new PaymentInput(10, new DateOnly(2026, 9, 1), PaymentMethod.Cash, null), _admin.Id)).Succeeded);
        Assert.True((await _billing.DeletePaymentAsync(_athens, _db.Payments.Single().Id)).Succeeded);
        Assert.True((await _billing.WaiveChargeAsync(_athens, chargeId, "Lent by a friend")).Succeeded);

        var emails = Outbox();
        Assert.Equal(
            [NotificationKind.NewCharge, NotificationKind.PaymentReminder, NotificationKind.PaymentReceived, NotificationKind.PaymentRemoved, NotificationKind.ChargeWaived],
            emails.Select(e => e.Kind));
        Assert.All(emails, e =>
        {
            Assert.Equal((_giorgos.Id, (int?)_athens, "giorgos@test.example"), (e.UserId, e.OrganizationId, e.To));
            Assert.Contains($"Your fees and payments are on My payments:\n{Link("/payments")}\n", e.Body);
        });
        Assert.Equal(["Athens Drama School: a new charge", "Athens Drama School: a payment is due soon", "Athens Drama School: payment received",
                      "Athens Drama School: a payment was removed", "Athens Drama School: a charge was waived"], emails.Select(e => e.Subject));
        Assert.Contains("Payment of €10.00 received for Costume hire. €25.00 still to pay.", emails[2].Body);
    }

    [Fact]
    public async Task AFormerStudentsCharge_SaysTheyWereAStudent()
    {
        Assert.True((await _memberships.RemoveAsync(_athens, _maria.Id, [MembershipRole.Student], _admin.Id)).Succeeded);
        ClearOutbox();

        Assert.True((await _billing.AddChargeAsync(_athens, _maria.Id, new ChargeInput("Costume hire", 35, new DateOnly(2026, 9, 20)))).Succeeded);

        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Contains("because you were a student at Athens Drama School.", email.Body);
        Assert.Contains("\n\nNew charge: Costume hire, €35.00, due on Sunday 20 September. You left on 1 Sept.\n", email.Body);
        Assert.DoesNotContain("Athens Drama School (", email.Body);
    }

    // Three check-ins for Giorgos and one for Maria, cancelled by one course delete: one CheckInCancelled notice and
    // email each, listing the classes (owner's decision), beside the "classes changed" one.
    [Fact]
    public async Task CheckInsCancelledByOneChange_MakeOneNoticePerStudent()
    {
        int wednesday = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Wednesday, 19);
        int thursday = await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Thursday, 19);
        int courseId = _db.CourseGroups.Single(g => g.Id == _actingA).CourseId;
        void Book(ApplicationUser student, int sessionId, int day) => _db.Bookings.Add(new Booking
        {
            OrganizationId = _athens, SessionId = sessionId, CourseId = courseId, Date = new DateOnly(2026, 9, day), StudentId = student.Id,
            BookedAt = _clock.GetUtcNow().UtcDateTime,
        });
        Book(_giorgos, wednesday, 2);
        Book(_giorgos, thursday, 3);
        Book(_giorgos, wednesday, 9);
        Book(_maria, thursday, 3);
        _db.SaveChanges();

        Assert.True((await _courses.DeleteAsync(_athens, courseId)).Succeeded);

        var cancelled = _db.Notifications.AsNoTracking().Where(n => n.Kind == NotificationKind.CheckInCancelled).ToList();
        Assert.Equal(new[] { _giorgos.Id, _maria.Id }.Order(), cancelled.Select(n => n.UserId).Order());
        string his = cancelled.Single(n => n.UserId == _giorgos.Id).Text;
        Assert.StartsWith("Athens Drama School: your 3 check-ins to Acting I on Wednesday 2 September at 19:00, " +
                          "Acting I on Thursday 3 September at 19:00 and Acting I on Wednesday 9 September at 19:00 were cancelled because ", his);
        Assert.EndsWith(". You won't be billed for them: check in to other classes on your Schedule.", his);
        Assert.StartsWith("Athens Drama School: your check-in to Acting I on Thursday 3 September at 19:00 was cancelled",
            cancelled.Single(n => n.UserId == _maria.Id).Text);

        var emails = Outbox();
        Assert.Equal(new[] { _giorgos.Id, _maria.Id }.Order(), emails.Where(e => e.Kind == NotificationKind.CheckInCancelled).Select(e => e.UserId).Order());
        Assert.Contains("You won't be billed for them.\n", emails.Single(e => e.Kind == NotificationKind.CheckInCancelled && e.UserId == _giorgos.Id).Body);
        // And the course's own notice: one each to the teacher and both students.
        Assert.Equal(3, emails.Count(e => e.Kind == NotificationKind.ClassChanged));
    }

    [Fact]
    public async Task DeletingAGroup_EmailsItsTeacherAndStudentsOnce()
    {
        await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Monday, 10);
        await ClassAsync(_athens, _actingA, _hall, DayOfWeek.Thursday, 10);

        Assert.True((await _courses.DeleteGroupAsync(_athens, _actingA)).Succeeded);

        var emails = Outbox();
        Assert.Equal(["dimitra@test.example", "giorgos@test.example", "maria@test.example"], emails.Select(e => e.To).Order());
        Assert.All(emails, e =>
        {
            Assert.Equal((NotificationKind.ClassChanged, "Athens Drama School: your classes changed"), (e.Kind, e.Subject));
            Assert.Contains("Group A of Acting I has been closed; its classes are off the timetable.", e.Body);
        });
    }

    // The hourly worker runs outside any request: with no PublicUrl (Development), the email names the page.
    [Fact]
    public async Task AReminderFromTheWorker_WithoutAnAddressForTheSite_NamesThePage()
    {
        Assert.True((await _billing.AddChargeAsync(_athens, _giorgos.Id, new ChargeInput("Costume hire", 35, new DateOnly(2026, 9, 3)))).Succeeded);
        ClearOutbox();
        var worker = new BillingService(_db, TestEmail.Notifications(_db, _clock, publicUrl: null), _clock, TestText.Payments);

        Assert.Equal(1, await worker.SendRemindersAsync());

        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Equal(NotificationKind.PaymentReminder, email.Kind);
        Assert.Contains("€35.00 for Costume hire is due on Thursday 3 September.\n\nYour fees and payments are on My payments.\n\n-- \n", email.Body);
        Assert.DoesNotContain("<a ", email.HtmlBody);
    }

    // Two app instances sending reminders in the same hour: the second finds the charge already claimed by the first
    // (here, another context stamps it after this one has read the candidates) and sends nothing.
    [Fact]
    public async Task AReminderClaimedByAnotherInstance_IsNotSentTwice()
    {
        Assert.True((await _billing.AddChargeAsync(_athens, _giorgos.Id, new ChargeInput("Costume hire", 35, new DateOnly(2026, 9, 3)))).Succeeded);
        ClearOutbox();
        await using var other = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        await using var slower = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection)
            .AddInterceptors(new RaceBeforeTransaction(async () =>
            {
                var first = new BillingService(other, TestEmail.Notifications(other, _clock), _clock, TestText.Payments);
                Assert.Equal(1, await first.SendRemindersAsync());
            })).Options);
        var second = new BillingService(slower, TestEmail.Notifications(slower, _clock), _clock, TestText.Payments);

        Assert.Equal(0, await second.SendRemindersAsync());

        Assert.Single(Outbox());
        Assert.Single(_db.Notifications.AsNoTracking().Where(n => n.Kind == NotificationKind.PaymentReminder));
    }

    [Fact]
    public async Task MakingAnAdmin_EmailsThem_ButTheOtherAdminsOnlyGetTheBell()
    {
        ApplicationUser other = AddUser("Ariadne");
        AddRole(other, _athens, MembershipRole.Admin);

        Assert.True((await _memberships.MakeAdminAsync(_athens, _petros.Id, _admin.Id)).Succeeded);

        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Equal((NotificationKind.MadeAdmin, _petros.Id, "Athens Drama School: you're now an admin"), (email.Kind, email.UserId, email.Subject));
        Assert.Contains($"To manage the school, open Members:\n{Link($"/admin/{_athens}/members")}\n", email.Body);
        Assert.Contains("because you're an admin and teacher at Athens Drama School.", email.Body);
        Assert.Equal(NotificationKind.AdminNotice, _db.Notifications.Single(n => n.UserId == other.Id).Kind);
    }

    [Fact]
    public async Task ARemoval_SendsItsOwnEmail_Once()
    {
        Assert.True((await _memberships.RemoveAsync(_athens, _giorgos.Id, [MembershipRole.Student], _admin.Id)).Succeeded);

        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Equal((NotificationKind.Removed, _giorgos.Id, "You're no longer a student at Athens Drama School"), (email.Kind, email.UserId, email.Subject));
        Assert.Equal(NotificationKind.Removed, _db.Notifications.Single(n => n.UserId == _giorgos.Id).Kind);
    }

    [Fact]
    public async Task WithoutAnAddressForTheSite_TheEmailNamesThePage()
    {
        NotificationService noAddress = TestEmail.Notifications(_db, _clock, publicUrl: null);

        await noAddress.AddAsync([_giorgos.Id], _athens, NotificationKind.PaymentReminder, Wording.Same("Athens Drama School: €35.00 is due."), "/payments");
        await _db.SaveChangesAsync();

        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Contains("€35.00 is due.\n\nYour fees and payments are on My payments.\n\n-- \n", email.Body);
        Assert.DoesNotContain("<a ", email.HtmlBody);
    }

    [Fact]
    public async Task AnEmailWrittenForOnePerson_CantGoToSeveral()
    {
        var content = new EmailContent { Subject = "S", Greeting = "Hello,", Why = "Why." };
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _notifications.AddAsync([_giorgos.Id, _maria.Id], _athens, NotificationKind.Removed, Wording.Same("Text"), null, _ => content));
    }
}
