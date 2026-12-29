using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;
using SecretariArt.Tests.Integration;

namespace SecretariArt.Tests.Services;

// B6 step 1: removing a student (MembershipService.RemoveAsync and PreviewRemovalAsync). The clock starts on Tuesday
// 1 September 2026, 12:00 in Athens. Two schools: the Atelier, where Maria takes Acting (monthly, €100, with a 10%
// discount) and Life drawing (per class, €15, Wednesdays 19:00); and the Studio, where she also takes Ballet (monthly,
// €80, with its own discount). Removing her at the Atelier must leave the Studio exactly as it was.
public sealed class MemberRemovalTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly MembershipService _memberships;
    private readonly BillingService _billing;
    private readonly BookingService _bookings;

    private readonly ApplicationUser _admin;
    private readonly ApplicationUser _maria;
    private readonly int _atelier;
    private readonly int _studio;
    private readonly ClassSession _drawingClass;
    private readonly ClassSession _balletClass;
    private readonly int _actingCourse;
    private readonly int _drawingCourse;
    private static readonly DateOnly Wednesday = new(2026, 9, 2);

    public MemberRemovalTests()
    {
        _connection.Open();
        _db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();

        var notifications = TestEmail.Notifications(_db, _clock);
        _billing = new BillingService(_db, notifications, _clock, TestText.Payments);
        _memberships = new MembershipService(_db, _clock, notifications, _billing, TestEmail.Settings(), TestText.Account, TestText.Admin);
        _bookings = new BookingService(_db, _clock, TestText.Schedule);

        _admin = AddUser("admin");
        _maria = AddUser("maria");
        _atelier = AddOrganization("Atelier");
        _studio = AddOrganization("Studio");
        Member(_admin, _atelier, MembershipRole.Admin);
        Member(_maria, _atelier, MembershipRole.Student);
        Member(_maria, _studio, MembershipRole.Student);

        var acting = Group(_atelier, "Acting", CoursePricing.Monthly, 100);
        var drawing = Group(_atelier, "Life drawing", CoursePricing.PerClass, 15);
        _actingCourse = acting.CourseId;
        _drawingCourse = drawing.CourseId;
        var ballet = Group(_studio, "Ballet", CoursePricing.PerClass, 12);
        _drawingClass = Class(drawing, DayOfWeek.Wednesday);
        _balletClass = Class(ballet, DayOfWeek.Wednesday);
        foreach (CourseGroup group in new[] { acting, drawing, ballet })
        {
            _db.Enrolments.Add(new Enrolment { OrganizationId = group.OrganizationId, StudentId = _maria.Id, CourseId = group.CourseId, GroupId = group.Id });
        }
        _db.StudentDiscounts.AddRange(
            new StudentDiscount { OrganizationId = _atelier, StudentId = _maria.Id, Percent = 10, Reason = "Early bird" },
            new StudentDiscount { OrganizationId = _studio, StudentId = _maria.Id, Percent = 20, Reason = "Scholarship" });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    // ---- Setup helpers ----

    private ApplicationUser AddUser(string name)
    {
        var user = new ApplicationUser { EmailConfirmed = true, UserName = $"{name}@test.example", Email = $"{name}@test.example", FirstName = name, LastName = "Test" };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    private int AddOrganization(string name)
    {
        var organization = new Organization
        {
            Name = name, City = "Athens", ContactEmail = "x@test.example", Status = OrganizationStatus.Active,
            InviteCode = name.ToUpperInvariant() + "1", RequestedById = _admin.Id,
        };
        _db.Organizations.Add(organization);
        _db.SaveChanges();
        return organization.Id;
    }

    private Membership Member(ApplicationUser user, int organizationId, MembershipRole role, MembershipStatus status = MembershipStatus.Active)
    {
        var membership = new Membership { UserId = user.Id, OrganizationId = organizationId, Role = role, Status = status };
        _db.Memberships.Add(membership);
        _db.SaveChanges();
        return membership;
    }

    private CourseGroup Group(int organizationId, string course, CoursePricing pricing, decimal price)
    {
        var group = new CourseGroup
        {
            OrganizationId = organizationId, Name = "A", Capacity = 10,
            Course = new Course { OrganizationId = organizationId, Name = course, SessionMinutes = 120, SessionsPerWeek = 1, Pricing = pricing, Price = price },
        };
        _db.CourseGroups.Add(group);
        _db.SaveChanges();
        return group;
    }

    private ClassSession Class(CourseGroup group, DayOfWeek day)
    {
        var room = new Classroom { OrganizationId = group.OrganizationId, Name = "Room", Capacity = 20 };
        var session = new ClassSession
        {
            OrganizationId = group.OrganizationId, Group = group, Classroom = room, Day = day, Starts = new TimeOnly(19, 0), Ends = new TimeOnly(21, 0),
        };
        _db.AddRange(room, session);
        _db.SaveChanges();
        return session;
    }

    // Moves the clock to a school (Athens) time; summer time is UTC+3 until late October.
    private void SetSchoolTime(int month, int day, int hour)
    {
        var target = new DateTimeOffset(2026, month, day, hour, 0, 0, TimeSpan.FromHours(month is >= 4 and <= 10 ? 3 : 2));
        _clock.Advance(target - _clock.GetUtcNow());
    }

    private Membership MembershipOf(ApplicationUser user, int organizationId, MembershipRole role) =>
        _db.Memberships.AsNoTracking().Single(m => m.UserId == user.Id && m.OrganizationId == organizationId && m.Role == role);

    private Task<ServiceResult> RemoveStudent(int organizationId, ApplicationUser user) =>
        _memberships.RemoveAsync(organizationId, user.Id, [MembershipRole.Student], _admin.Id);

    private List<(int Id, string? Key, decimal Amount, decimal Discount, DateTime? Cancelled)> ChargesOf(int organizationId) =>
        _db.Charges.AsNoTracking().Where(c => c.OrganizationId == organizationId && c.StudentId == _maria.Id).OrderBy(c => c.Id)
            .AsEnumerable().Select(c => (c.Id, c.Key, c.Amount, c.DiscountAmount, c.CancelledAt)).ToList();

    // Maria's September at both schools: this month's fees made, a Life drawing class attended (2 Sep) and one ahead
    // (9 Sep), and a Ballet class ahead (9 Sep). The clock ends on Thursday 3 September.
    private async Task SeptemberAsync()
    {
        await _billing.EnsureChargesAsync(_atelier);
        await _billing.EnsureChargesAsync(_studio);
        Assert.True((await _bookings.BookAsync(_maria.Id, _drawingClass.Id, Wednesday)).Succeeded);
        Assert.True((await _bookings.BookAsync(_maria.Id, _drawingClass.Id, Wednesday.AddDays(7))).Succeeded);
        Assert.True((await _bookings.BookAsync(_maria.Id, _balletClass.Id, Wednesday.AddDays(7))).Succeeded);
        SetSchoolTime(9, 3, 10);
    }

    // ---- The student's side ----

    [Fact]
    public async Task RemovingAStudent_EndsTheirPlacesAndDiscounts_AndMarksTheMembershipRemoved()
    {
        await SeptemberAsync();

        ServiceResult result = await RemoveStudent(_atelier, _maria);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("maria Test is no longer a student here.", result.Message);
        Membership removed = MembershipOf(_maria, _atelier, MembershipRole.Student);
        Assert.Equal(MembershipStatus.Removed, removed.Status);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime, removed.RemovedAt);
        Assert.Equal(_admin.Id, removed.RemovedById);
        Assert.False(await _db.Enrolments.AnyAsync(e => e.OrganizationId == _atelier && e.StudentId == _maria.Id));
        Assert.False(await _db.StudentDiscounts.AnyAsync(d => d.OrganizationId == _atelier && d.StudentId == _maria.Id));
        Assert.False(await _memberships.HasActiveRoleAsync(_maria.Id, _atelier, MembershipRole.Student));
    }

    [Fact]
    public async Task RemovingAStudent_CancelsUpcomingCheckIns_AndKeepsAttendedOnes()
    {
        await SeptemberAsync();

        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);

        var drawing = await _db.Bookings.AsNoTracking().Where(b => b.SessionId == _drawingClass.Id).ToListAsync();
        Assert.Equal([Wednesday], drawing.Select(b => b.Date));
    }

    // ---- Telling them (step 4) ----

    [Fact]
    public async Task RemovingAStudent_TellsThemOnce_ByBellAndEmail_NamingOnlyThatSchool()
    {
        await SeptemberAsync();

        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);

        // One notification for the whole removal: the cancelled check-in is in it, not a notice of its own.
        Notification notice = Assert.Single(await _db.Notifications.AsNoTracking().Where(n => n.UserId == _maria.Id).ToListAsync());
        Assert.Equal(_atelier, notice.OrganizationId);
        Assert.Equal("Atelier: you're no longer a student there. Your upcoming check-in was cancelled: you won't be billed for it. " +
                     "What you still owe there is on My payments.", notice.Text);
        Assert.Equal("/payments", notice.Url);

        EmailMessage email = Assert.Single(TestEmail.Queued(_db, _maria.Email));
        Assert.Equal("You're no longer a student at Atelier", email.Subject);
        Assert.Equal("Hello maria,\n\nYou're no longer a student at Atelier. Your upcoming check-in was cancelled: you won't be billed for it.\n" +
                     $"\nWhat you still owe there is on My payments:\n{TestEmail.PublicUrl}/payments\n" +
                     "\n-- \nYou get this email because you were a student at Atelier.\nSent by SecretariArt for Atelier.\n" +
                     "Replies to this email aren't read: please contact Atelier directly.\n" +
                     $"Manage your email settings: {TestEmail.PublicUrl}/account/emails\n", email.Body);
        Assert.Contains($"<a href=\"{TestEmail.PublicUrl}/payments\"", email.HtmlBody);
        Assert.Single(TestEmail.Queued(_db));
        Assert.DoesNotContain("Studio", notice.Text + email.Subject + email.Body + email.HtmlBody);
    }

    // The email leaves after the removal, from the outbox: a sender that fails there touches nothing of the removal,
    // and the email waits for its next try.
    [Fact]
    public async Task AFailedEmail_LeavesTheRemovalSaved_AndTheBellNotification()
    {
        await SeptemberAsync();

        ServiceResult result = await _memberships.RemoveAsync(_atelier, _maria.Id, [MembershipRole.Student], _admin.Id);
        var failing = new ThrowingEmailSender();
        OutboxRun run = await TestEmail.Worker(_db, _clock, failing).SendDueAsync();

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("maria Test is no longer a student here.", result.Message);
        Assert.Equal((1, new OutboxRun(0, 1, 0)), (failing.Attempts, run));
        Assert.Equal(OutgoingEmailStatus.Queued, Assert.Single(_db.OutgoingEmails.AsNoTracking()).Status);
        Assert.Equal(MembershipStatus.Removed, MembershipOf(_maria, _atelier, MembershipRole.Student).Status);
        Assert.False(await _db.Enrolments.AnyAsync(e => e.OrganizationId == _atelier && e.StudentId == _maria.Id));
        Assert.Single(await _db.Notifications.AsNoTracking().Where(n => n.UserId == _maria.Id).ToListAsync());
    }

    // Queued with the removal, for this school, and sent once however often the worker runs.
    [Fact]
    public async Task TheRemovalEmail_LeavesOnce_ThroughTheWorker()
    {
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        CapturedEmails sent = TestEmail.Sender();

        await TestEmail.Worker(_db, _clock, sent).SendDueAsync();
        _clock.Advance(TimeSpan.FromHours(1));
        await TestEmail.Worker(_db, _clock, sent).SendDueAsync();

        EmailMessage email = Assert.Single(sent.All);
        Assert.Equal((_maria.Email, "You're no longer a student at Atelier"), (email.To, email.Subject));
        OutgoingEmail row = Assert.Single(_db.OutgoingEmails.AsNoTracking());
        Assert.Equal((NotificationKind.Removed, (int?)_atelier, _maria.Id, OutgoingEmailStatus.Sent), (row.Kind, row.OrganizationId, row.UserId, row.Status));
    }

    [Fact]
    public async Task WithoutAPublicUrl_TheLinkUsesTheSitesOwnAddress()
    {
        await SeptemberAsync();
        var notifications = TestEmail.Notifications(_db, _clock);
        var memberships = new MembershipService(_db, _clock, notifications, _billing, TestEmail.Settings(publicUrl: null), TestText.Account, TestText.Admin);

        Assert.True((await memberships.RemoveAsync(_atelier, _maria.Id, [MembershipRole.Student], _admin.Id, "https://office.example/")).Succeeded);

        Assert.Contains("\nhttps://office.example/payments\n", Assert.Single(TestEmail.Queued(_db, _maria.Email)).Body);
    }

    [Fact]
    public async Task ARefusedRemoval_TellsNobody()
    {
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        int before = await _db.Notifications.CountAsync();

        Assert.False((await RemoveStudent(_atelier, _maria)).Succeeded);

        // Only the first removal's email.
        Assert.Single(TestEmail.Queued(_db));
        Assert.Equal(before, await _db.Notifications.CountAsync());
    }

    [Fact]
    public async Task RemovingAStudent_LeavesEveryChargeAndPayment_AndMyPaymentsStillShowsTheSchool()
    {
        await SeptemberAsync();
        Charge fee = await _db.Charges.SingleAsync(c => c.OrganizationId == _atelier && c.StudentId == _maria.Id);
        Assert.True((await _billing.RecordPaymentAsync(_atelier, fee.Id,
            new PaymentInput(40, new DateOnly(2026, 9, 2), PaymentMethod.Cash, null), _admin.Id)).Succeeded);
        var before = ChargesOf(_atelier);
        int paymentsBefore = await _db.Payments.CountAsync(p => p.OrganizationId == _atelier);

        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);

        // What was there stays as it was; the one addition is the class she attended, billed at the removal.
        var after = ChargesOf(_atelier);
        Assert.Equal(before, after.Take(before.Count));
        Assert.Single(after.Skip(before.Count));
        Assert.Equal(paymentsBefore, await _db.Payments.CountAsync(p => p.OrganizationId == _atelier));
        var mine = await _billing.GetMineAsync(_maria.Id);
        Statement atelier = Assert.Single(mine, s => s.Organization.Id == _atelier);
        Assert.Equal(50m + 13.50m, atelier.Charges.Sum(c => c.Balance));
        // And the office can still take her payment.
        Assert.True((await _billing.RecordPaymentAsync(_atelier, fee.Id,
            new PaymentInput(50, new DateOnly(2026, 9, 3), PaymentMethod.Cash, null), _admin.Id)).Succeeded);
    }

    [Fact]
    public async Task RemovingAStudent_BillsTheClassesTheyAttended_AtOnce_WithTheirDiscount()
    {
        await SeptemberAsync();

        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);

        // The 2 Sep class: €15 less the 10% Early bird, due next month as on the 1st. The 9 Sep one was cancelled.
        Charge drawing = await _db.Charges.AsNoTracking()
            .SingleAsync(c => c.OrganizationId == _atelier && c.StudentId == _maria.Id && c.Kind == ChargeKind.PerClass);
        Assert.Equal(13.50m, drawing.Amount);
        Assert.Equal(1.50m, drawing.DiscountAmount);
        Assert.Equal(1, drawing.Classes);
        Assert.Equal(new DateOnly(2026, 9, 1), drawing.Month);
        int attended = (await _db.Bookings.AsNoTracking().SingleAsync(b => b.SessionId == _drawingClass.Id)).Id;
        Assert.Equal(ChargeKeys.PerClassAtRemoval(_drawingCourse, _maria.Id, new DateOnly(2026, 9, 1), attended), drawing.Key);
        Assert.Equal(drawing.Id, (await _db.Bookings.AsNoTracking().SingleAsync(b => b.SessionId == _drawingClass.Id)).ChargeId);
    }

    [Fact]
    public async Task AfterRemoval_NoNewMonthlyFee_AndTheAttendedClassIsNotBilledAgain()
    {
        await SeptemberAsync();
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        var atRemoval = ChargesOf(_atelier);

        SetSchoolTime(10, 1, 10);
        await _billing.EnsureChargesAsync(_atelier);
        SetSchoolTime(11, 1, 10);
        await _billing.EnsureChargesAsync(_atelier);

        Assert.Equal(atRemoval, ChargesOf(_atelier));
        Assert.Single(atRemoval, c => c.Key!.StartsWith("PR:"));
    }

    // Back as a student here, in Life drawing again (as the admin would: approve, then enrol).
    private async Task ComeBackAsync()
    {
        Assert.True((await _memberships.JoinAsync(_maria.Id, "ATELIER1", MembershipRole.Student)).Succeeded);
        Assert.True((await _memberships.ApproveAsync(_atelier, MembershipOf(_maria, _atelier, MembershipRole.Student).Id, _admin.Id)).Succeeded);
        _db.Enrolments.Add(new Enrolment
        {
            OrganizationId = _atelier, StudentId = _maria.Id, CourseId = _drawingCourse, GroupId = _drawingClass.GroupId,
        });
        _db.SaveChanges();
    }

    private List<Charge> PerClassCharges() =>
        _db.Charges.AsNoTracking().Where(c => c.OrganizationId == _atelier && c.StudentId == _maria.Id && c.Kind == ChargeKind.PerClass)
            .OrderBy(c => c.Id).ToList();

    [Fact]
    public async Task BackTheSameMonth_LaterClassesAreBilledOnThe1st_AlongsideTheRemovalCharge()
    {
        await SeptemberAsync();
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        await ComeBackAsync();
        Assert.True((await _bookings.BookAsync(_maria.Id, _drawingClass.Id, Wednesday.AddDays(7))).Succeeded);

        SetSchoolTime(10, 1, 10);
        await _billing.EnsureChargesAsync(_atelier);

        // The 2 Sep class at the removal (with her discount then); the 9 Sep one on the 1st, at full price (her
        // discount went with the removal), under the month's usual key.
        var charges = PerClassCharges();
        Assert.Equal(2, charges.Count);
        Assert.StartsWith("PR:", charges[0].Key);
        Assert.Equal((1, 13.50m), (charges[0].Classes, charges[0].Amount));
        Assert.Equal(ChargeKeys.PerClass(_drawingCourse, _maria.Id, new DateOnly(2026, 9, 1)), charges[1].Key);
        Assert.Equal((1, 15m), (charges[1].Classes, charges[1].Amount));
    }

    [Fact]
    public async Task BackAndRemovedAgainTheSameMonth_TheSecondRemovalBillsItsClass_UnderASecondKey_AndNothingMoreLater()
    {
        await SeptemberAsync();
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        await ComeBackAsync();
        Assert.True((await _bookings.BookAsync(_maria.Id, _drawingClass.Id, Wednesday.AddDays(7))).Succeeded);
        SetSchoolTime(9, 10, 10);

        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);

        // One charge per removal, each for its own class: 2 Sep (with her discount then), 9 Sep (at full price).
        var charges = PerClassCharges();
        Assert.Equal(2, charges.Count);
        Assert.All(charges, c => Assert.StartsWith("PR:", c.Key));
        Assert.NotEqual(charges[0].Key, charges[1].Key);
        Assert.Equal([(1, 13.50m), (1, 15m)], charges.Select(c => (c.Classes, c.Amount)));
        var afterRemoval = ChargesOf(_atelier);

        SetSchoolTime(10, 1, 10);
        await _billing.EnsureChargesAsync(_atelier);

        Assert.Equal(afterRemoval, ChargesOf(_atelier));
    }

    [Fact]
    public async Task BackTheSameDay_AClassLaterThatDayIsStillBilled()
    {
        // Removed on Wednesday 2 September at 10:00 (her 19:00 check-in is cancelled), back by noon, checks in again.
        Assert.True((await _bookings.BookAsync(_maria.Id, _drawingClass.Id, Wednesday)).Succeeded);
        SetSchoolTime(9, 2, 10);
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        SetSchoolTime(9, 2, 12);
        await ComeBackAsync();
        Assert.True((await _bookings.BookAsync(_maria.Id, _drawingClass.Id, Wednesday)).Succeeded);

        SetSchoolTime(10, 1, 10);
        await _billing.EnsureChargesAsync(_atelier);

        Charge charge = Assert.Single(PerClassCharges());
        Assert.Equal((1, 15m), (charge.Classes, charge.Amount));
    }

    [Fact]
    public async Task ALateCancellation_ForAClassStillAhead_IsBilledAtTheRemoval_WhenNoShowsAreBilled()
    {
        _db.PaymentSettings.Add(new PaymentSettings { OrganizationId = _atelier, BillNoShows = true, CancelHours = 48 });
        _db.SaveChanges();
        Assert.True((await _bookings.BookAsync(_maria.Id, _drawingClass.Id, Wednesday.AddDays(7))).Succeeded);
        SetSchoolTime(9, 8, 12);
        int booking = _db.Bookings.Single(b => b.StudentId == _maria.Id).Id;
        Assert.True((await _bookings.CancelAsync(_maria.Id, booking)).Succeeded);

        // Tuesday 8 September: the Wednesday class is tomorrow, cancelled too late, so it's owed.
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);

        Charge charge = Assert.Single(PerClassCharges());
        Assert.Equal((1, 13.50m), (charge.Classes, charge.Amount));
        Assert.Equal(charge.Id, _db.Bookings.AsNoTracking().Single(b => b.Id == booking).ChargeId);
    }

    [Fact]
    public async Task AClassHerBundleCovered_IsNeverBilled_AfterTheBundleIsGone()
    {
        // Acting and Life drawing together for €150 a month: her drawing classes are paid through the bundle.
        var bundle = new Bundle
        {
            OrganizationId = _atelier, Name = "Year 1", MonthlyPrice = 150,
            Courses = [new BundleCourse { CourseId = _actingCourse }, new BundleCourse { CourseId = _drawingCourse }],
        };
        _db.Bundles.Add(bundle);
        _db.SaveChanges();
        foreach (Enrolment enrolment in _db.Enrolments.Where(e => e.OrganizationId == _atelier && e.StudentId == _maria.Id))
        {
            enrolment.BundleId = bundle.Id;
        }
        _db.SaveChanges();
        await SeptemberAsync();
        Assert.Single(ChargesOf(_atelier), c => c.Key!.StartsWith("B:"));

        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        SetSchoolTime(10, 1, 10);
        await _billing.EnsureChargesAsync(_atelier);
        Statement statement = (await _billing.GetStatementAsync(_atelier, _maria.Id))!;

        Assert.Empty(PerClassCharges());
        Assert.Null((await _db.Bookings.AsNoTracking().SingleAsync(b => b.SessionId == _drawingClass.Id)).ChargeId);
        Assert.Empty(statement.SoFar);
    }

    [Fact]
    public async Task RepricingLater_LeavesARemovedStudentsUnpaidFeeAsItWas()
    {
        await SeptemberAsync();
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        var before = ChargesOf(_atelier);

        // A price change (or any discount change) brings this month's unpaid fees up to date: not hers any more.
        await _billing.RepriceAsync(_atelier, null);
        await _billing.RepriceAsync(_atelier, _maria.Id);

        Assert.Equal(before, ChargesOf(_atelier));
        Assert.Contains(before, c => c.Amount == 90m && c.Discount == 10m);
    }

    [Fact]
    public async Task RemovingAStudent_TouchesNothingAtTheirOtherSchool()
    {
        await SeptemberAsync();
        var studioCharges = ChargesOf(_studio);

        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);

        Assert.Equal(MembershipStatus.Active, MembershipOf(_maria, _studio, MembershipRole.Student).Status);
        Assert.True(await _db.Enrolments.AnyAsync(e => e.OrganizationId == _studio && e.StudentId == _maria.Id));
        Assert.True(await _db.StudentDiscounts.AnyAsync(d => d.OrganizationId == _studio && d.StudentId == _maria.Id));
        Assert.True(await _db.Bookings.AnyAsync(b => b.SessionId == _balletClass.Id && b.Date == Wednesday.AddDays(7)));
        Assert.Equal(studioCharges, ChargesOf(_studio));
        Assert.False(await _db.Notifications.AnyAsync(n => n.OrganizationId == _studio));

        // She still checks in at the Studio, and can't at the Atelier any more.
        Assert.True((await _bookings.BookAsync(_maria.Id, _balletClass.Id, Wednesday.AddDays(14))).Succeeded);
        Assert.False((await _bookings.BookAsync(_maria.Id, _drawingClass.Id, Wednesday.AddDays(14))).Succeeded);
    }

    [Fact]
    public async Task RemovingAStudent_KeepsTheirOtherRolesAtTheSameSchool()
    {
        Member(_maria, _atelier, MembershipRole.Teacher);

        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);

        Assert.Equal(MembershipStatus.Active, MembershipOf(_maria, _atelier, MembershipRole.Teacher).Status);
    }

    // ---- Refusals ----

    [Fact]
    public async Task Remove_RefusesNothingTicked_UnderTheRolesField()
    {
        ServiceResult result = await _memberships.RemoveAsync(_atelier, _maria.Id, [], _admin.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(MembershipService.RolesField, result.Field);
        Assert.Equal(MembershipStatus.Active, MembershipOf(_maria, _atelier, MembershipRole.Student).Status);
    }

    [Fact]
    public async Task Remove_Twice_SaysAlreadyRemoved_AndChangesNothing()
    {
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        DateTime? removedAt = MembershipOf(_maria, _atelier, MembershipRole.Student).RemovedAt;
        _clock.Advance(TimeSpan.FromMinutes(1));

        ServiceResult again = await RemoveStudent(_atelier, _maria);

        Assert.False(again.Succeeded);
        Assert.Equal("maria Test was already removed as a student.", again.Error);
        Assert.Equal(removedAt, MembershipOf(_maria, _atelier, MembershipRole.Student).RemovedAt);
    }

    [Fact]
    public async Task Remove_ForAPersonOfAnotherOrganisation_IsRefused_AndTouchesNothing()
    {
        ApplicationUser stranger = AddUser("stranger");
        Member(stranger, _studio, MembershipRole.Student);

        // The Atelier's admin names a Studio-only student.
        ServiceResult result = await RemoveStudent(_atelier, stranger);

        Assert.False(result.Succeeded);
        Assert.Equal("We couldn't find that person here.", result.Error);
        Assert.Equal(MembershipStatus.Active, MembershipOf(stranger, _studio, MembershipRole.Student).Status);
    }

    [Theory]
    [InlineData(MembershipStatus.Pending)]
    [InlineData(MembershipStatus.Rejected)]
    public async Task Remove_RefusesARoleNotHeld(MembershipStatus status)
    {
        ApplicationUser newcomer = AddUser("newcomer");
        Member(newcomer, _atelier, MembershipRole.Student, status);

        ServiceResult result = await RemoveStudent(_atelier, newcomer);

        Assert.False(result.Succeeded);
        Assert.Equal(MembershipService.RolesField, result.Field);
        Assert.Equal(status, MembershipOf(newcomer, _atelier, MembershipRole.Student).Status);
    }

    // ---- The two gaps the design found ----

    [Fact]
    public async Task Approve_RefusesARemovedMembership()
    {
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        int id = MembershipOf(_maria, _atelier, MembershipRole.Student).Id;

        ServiceResult result = await _memberships.ApproveAsync(_atelier, id, _admin.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(MembershipStatus.Removed, MembershipOf(_maria, _atelier, MembershipRole.Student).Status);
    }

    [Fact]
    public async Task Approve_StillUndoesARejection()
    {
        ApplicationUser newcomer = AddUser("newcomer");
        Membership request = Member(newcomer, _atelier, MembershipRole.Student, MembershipStatus.Rejected);

        Assert.True((await _memberships.ApproveAsync(_atelier, request.Id, _admin.Id)).Succeeded);
    }

    [Fact]
    public void HomesRequests_LeaveARemovedMembershipOut()
    {
        Organization atelier = _db.Organizations.Find(_atelier)!;
        Membership With(MembershipStatus status) => new() { Organization = atelier, OrganizationId = _atelier, Status = status, Role = MembershipRole.Student };
        var model = new SecretariArt.ViewModels.HomeViewModel
        {
            FirstName = "Maria",
            Memberships = [With(MembershipStatus.Pending), With(MembershipStatus.Rejected), With(MembershipStatus.Removed), With(MembershipStatus.Active)],
            OrganizationRequests = [],
            PendingJoinRequests = new Dictionary<int, int>(),
        };

        Assert.Equal([MembershipStatus.Pending, MembershipStatus.Rejected], model.WaitingMemberships.Select(m => m.Status));
    }

    // ---- The preview ----

    [Fact]
    public async Task Preview_CountsWhatAStudentsRemovalTakes_AndWhatTheyStillOwe()
    {
        await SeptemberAsync();

        RemovalPreview? preview = await _memberships.PreviewRemovalAsync(_atelier, _maria.Id);

        Assert.NotNull(preview);
        Assert.Equal(_maria.Id, preview.Person.Id);
        Assert.Equal([MembershipRole.Student], preview.Roles);
        // Two places, the 9 Sep Life drawing check-in (not the Studio's), one discount, and what she owes: the €90
        // September fee plus the 2 Sep class the removal will bill (€13.50).
        Assert.Equal(new StudentRemoval(Enrolments: 2, UpcomingCheckIns: 1, Discounts: 1, Owed: 103.50m), preview.Student);
        Assert.False(await _db.Charges.AnyAsync(c => c.Kind == ChargeKind.PerClass), "The preview saves nothing.");
    }

    // ---- Coming back, and two admins at once ----

    [Fact]
    public async Task Join_ReopensARemovedMembership_AsARequest_KeepingWhenAndWhoRemovedIt()
    {
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        Membership removed = MembershipOf(_maria, _atelier, MembershipRole.Student);
        _clock.Advance(TimeSpan.FromDays(3));

        ServiceResult joined = await _memberships.JoinAsync(_maria.Id, "ATELIER1", MembershipRole.Student);

        Assert.True(joined.Succeeded, joined.Error);
        Membership request = MembershipOf(_maria, _atelier, MembershipRole.Student);
        Assert.Equal(removed.Id, request.Id);
        Assert.Equal(MembershipStatus.Pending, request.Status);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime, request.RequestedAt);
        Assert.Null(request.DecidedAt);
        Assert.Equal(removed.RemovedAt, request.RemovedAt);
        Assert.Equal(_admin.Id, request.RemovedById);
        Assert.True((await _memberships.ApproveAsync(_atelier, request.Id, _admin.Id)).Succeeded);
    }

    [Fact]
    public async Task ApprovedAgain_SheStartsWithNoPlacesOrDiscounts_AndHerOldChargesStay()
    {
        await SeptemberAsync();
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        var atRemoval = ChargesOf(_atelier);
        var studioBefore = ChargesOf(_studio);
        SetSchoolTime(9, 10, 10);

        Assert.True((await _memberships.JoinAsync(_maria.Id, "ATELIER1", MembershipRole.Student)).Succeeded);
        Assert.True((await _memberships.ApproveAsync(_atelier, MembershipOf(_maria, _atelier, MembershipRole.Student).Id, _admin.Id)).Succeeded);

        Assert.True(await _memberships.HasActiveRoleAsync(_maria.Id, _atelier, MembershipRole.Student));
        Assert.False(await _db.Enrolments.AnyAsync(e => e.OrganizationId == _atelier && e.StudentId == _maria.Id));
        Assert.False(await _db.StudentDiscounts.AnyAsync(d => d.OrganizationId == _atelier && d.StudentId == _maria.Id));
        Assert.False(await _db.Bookings.AnyAsync(b => b.SessionId == _drawingClass.Id && b.CancelledAt == null && b.Date > Wednesday));
        // Her September fee and the class billed at the removal are still there, unchanged; with no places, the
        // next month brings nothing new.
        Assert.Equal(atRemoval, ChargesOf(_atelier));
        SetSchoolTime(10, 1, 10);
        await _billing.EnsureChargesAsync(_atelier);
        Assert.Equal(atRemoval, ChargesOf(_atelier));
        // The Studio's place and discount were never touched.
        Assert.True(await _db.Enrolments.AnyAsync(e => e.OrganizationId == _studio && e.StudentId == _maria.Id));
        Assert.True(await _db.StudentDiscounts.AnyAsync(d => d.OrganizationId == _studio && d.StudentId == _maria.Id));
        Assert.Equal(studioBefore, ChargesOf(_studio));
    }

    [Fact]
    public async Task RemovedThenTurnedDown_AsksAgainAfterTheWait_AndTheRequestCarriesBothNotes()
    {
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        DateTime removedAt = MembershipOf(_maria, _atelier, MembershipRole.Student).RemovedAt!.Value;
        Assert.True((await _memberships.JoinAsync(_maria.Id, "ATELIER1", MembershipRole.Student)).Succeeded);
        int id = MembershipOf(_maria, _atelier, MembershipRole.Student).Id;

        Assert.True((await _memberships.RejectAsync(_atelier, id, "Not this term", _admin.Id)).Succeeded);

        // Turned down: in the Turned down list, still marked as removed before; asking again at once waits as usual.
        Membership rejected = MembershipOf(_maria, _atelier, MembershipRole.Student);
        Assert.Equal((MembershipStatus.Rejected, removedAt), (rejected.Status, rejected.RemovedAt));
        Assert.False((await _memberships.JoinAsync(_maria.Id, "ATELIER1", MembershipRole.Student)).Succeeded);
        _clock.Advance(RejectionReasons.RejoinWait);

        Assert.True((await _memberships.JoinAsync(_maria.Id, "ATELIER1", MembershipRole.Student)).Succeeded);
        Membership request = MembershipOf(_maria, _atelier, MembershipRole.Student);
        Assert.Equal(MembershipStatus.Pending, request.Status);
        Assert.Equal((removedAt, _admin.Id), (request.RemovedAt, request.RemovedById));
        Assert.Equal("Not this term", request.RejectionReason);
        Assert.NotNull(request.LastRejectedAt);
        Assert.True((await _memberships.ApproveAsync(_atelier, request.Id, _admin.Id)).Succeeded);
    }

    [Fact]
    public async Task RemovedAgainAfterComingBack_TheNewRemovalReplacesWhenAndWho()
    {
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        Assert.True((await _memberships.JoinAsync(_maria.Id, "ATELIER1", MembershipRole.Student)).Succeeded);
        Assert.True((await _memberships.ApproveAsync(_atelier, MembershipOf(_maria, _atelier, MembershipRole.Student).Id, _admin.Id)).Succeeded);
        ApplicationUser second = AddUser("second");
        Member(second, _atelier, MembershipRole.Admin);
        SetSchoolTime(10, 5, 9);

        Assert.True((await _memberships.RemoveAsync(_atelier, _maria.Id, [MembershipRole.Student], second.Id)).Succeeded);

        Membership removed = MembershipOf(_maria, _atelier, MembershipRole.Student);
        Assert.Equal((MembershipStatus.Removed, _clock.GetUtcNow().UtcDateTime, second.Id), (removed.Status, removed.RemovedAt, removed.RemovedById));
    }

    [Fact]
    public async Task TwoAdminsRemovingAtOnce_TheSecondIsToldTheyWereAlreadyRemoved()
    {
        await SeptemberAsync();
        // The other admin's removal lands after this one's checks, just before it claims her membership.
        await using var otherDb = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        var otherNotifications = TestEmail.Notifications(otherDb, _clock);
        var other = new MembershipService(otherDb, _clock, otherNotifications, new BillingService(otherDb, otherNotifications, _clock, TestText.Payments), TestEmail.Settings(), TestText.Account, TestText.Admin);
        await using var slowerDb = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection)
            .AddInterceptors(new RaceBeforeTransaction(async () =>
                Assert.True((await other.RemoveAsync(_atelier, _maria.Id, [MembershipRole.Student], _admin.Id)).Succeeded)))
            .Options);
        var slowerNotifications = TestEmail.Notifications(slowerDb, _clock);
        var slower = new MembershipService(slowerDb, _clock, slowerNotifications, new BillingService(slowerDb, slowerNotifications, _clock, TestText.Payments), TestEmail.Settings(), TestText.Account, TestText.Admin);
        DateTime firstAt = _clock.GetUtcNow().UtcDateTime;

        ServiceResult result = await slower.RemoveAsync(_atelier, _maria.Id, [MembershipRole.Student], "second-admin");

        Assert.False(result.Succeeded);
        Assert.Equal("maria Test was already removed as a student.", result.Error);
        Membership removed = MembershipOf(_maria, _atelier, MembershipRole.Student);
        Assert.Equal(MembershipStatus.Removed, removed.Status);
        Assert.Equal((firstAt, _admin.Id), (removed.RemovedAt, removed.RemovedById));
        // The first removal's work only: one charge for the class she attended, one removal notice, one email (queued
        // by the admin who won; the other's was never saved).
        Assert.Single(ChargesOf(_atelier), c => c.Key!.StartsWith("PR:"));
        Assert.Single(await _db.Notifications.AsNoTracking().Where(n => n.UserId == _maria.Id).ToListAsync());
        Assert.Equal(_maria.Email, Assert.Single(TestEmail.Queued(_db)).To);
        // One Removed event, the winner's (membership history, step 3).
        MembershipEvent removal = Assert.Single(_db.MembershipEvents.AsNoTracking().Where(e => e.UserId == _maria.Id && e.Kind == MembershipEventKind.Removed));
        Assert.Equal((removed.Id, _admin.Id, firstAt), (removal.MembershipId, removal.ById, removal.At));
    }

    [Fact]
    public async Task AnotherChangeDuringTheRemoval_UndoesIt_AndAsksToTryAgain()
    {
        await SeptemberAsync();
        // Her discount is deleted elsewhere a moment before this removal saves (inside its transaction).
        await using var raceDb = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection)
            .AddInterceptors(new RaceBeforeSave(async context =>
            {
                // The first save is billing's (the class she attended); the race comes on the removal's own one.
                if (!context.ChangeTracker.Entries<StudentDiscount>().Any())
                {
                    return false;
                }
                await context.Set<StudentDiscount>().Where(d => d.StudentId == _maria.Id && d.OrganizationId == _atelier).ExecuteDeleteAsync();
                return true;
            }))
            .Options);
        var notifications = TestEmail.Notifications(raceDb, _clock);
        var memberships = new MembershipService(raceDb, _clock, notifications, new BillingService(raceDb, notifications, _clock, TestText.Payments), TestEmail.Settings(), TestText.Account, TestText.Admin);
        var chargesBefore = ChargesOf(_atelier);

        ServiceResult result = await memberships.RemoveAsync(_atelier, _maria.Id, [MembershipRole.Student], _admin.Id);

        Assert.False(result.Succeeded);
        Assert.Equal("Something changed at the same moment; try again.", result.Error);
        // All of it undone: still a student, still enrolled, no charge made at the removal, nobody told.
        Membership membership = MembershipOf(_maria, _atelier, MembershipRole.Student);
        Assert.Equal((MembershipStatus.Active, (DateTime?)null), (membership.Status, membership.RemovedAt));
        Assert.True(await _db.Enrolments.AnyAsync(e => e.OrganizationId == _atelier && e.StudentId == _maria.Id));
        Assert.Equal(chargesBefore, ChargesOf(_atelier));
        Assert.False(await _db.Notifications.AnyAsync(n => n.UserId == _maria.Id));
        // The email was in the save that rolled back: nothing queued.
        Assert.Empty(TestEmail.Queued(_db));
        // Nor recorded (membership history, step 3): the event was in the save that rolled back.
        Assert.False(await _db.MembershipEvents.AnyAsync(e => e.UserId == _maria.Id && e.Kind == MembershipEventKind.Removed));
        // And trying again works, recorded once.
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        Assert.Single(_db.MembershipEvents.AsNoTracking().Where(e => e.UserId == _maria.Id && e.Kind == MembershipEventKind.Removed));
    }

    [Fact]
    public async Task Preview_IsNullForSomeoneWhoHoldsNothingHere()
    {
        ApplicationUser stranger = AddUser("stranger");
        Member(stranger, _studio, MembershipRole.Student);

        Assert.Null(await _memberships.PreviewRemovalAsync(_atelier, stranger.Id));
        Assert.True((await RemoveStudent(_atelier, _maria)).Succeeded);
        Assert.Null(await _memberships.PreviewRemovalAsync(_atelier, _maria.Id));
    }
}
