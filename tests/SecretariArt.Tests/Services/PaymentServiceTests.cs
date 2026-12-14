using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Services;

// Milestone 4: prices, discounts, charges made by billing, payments, reminders, and checking in to per-class courses.
// The clock starts on Tuesday 1 September 2026, 12:00 in Athens. One organisation: "Acting" by the month (€100),
// "Life drawing" per class (€15, Wednesdays 19:00, 3 places), and a "Year 1" bundle.
public sealed class PaymentServiceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();
    private readonly BillingService _billing;
    private readonly PaymentSetupService _setup;
    private readonly BookingService _bookings;
    private readonly EnrolmentService _enrolments;
    private readonly ScheduleService _schedule;
    private readonly CourseService _courses;

    private readonly int _org;
    private readonly ApplicationUser _admin;
    private readonly ApplicationUser _student;
    private readonly Course _acting;
    private readonly Course _drawing;
    private readonly CourseGroup _actingA;
    private readonly CourseGroup _drawingA;
    private readonly ClassSession _drawingClass;
    private static readonly DateOnly Wednesday = new(2026, 9, 2);

    public PaymentServiceTests()
    {
        _connection.Open();
        _db = new SecretariArtDbContext(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();

        var memberships = new MembershipService(_db, _clock, TestEmail.Notifications(_db, _clock), new BillingService(_db, TestEmail.Notifications(_db, _clock), _clock, TestText.Payments), TestEmail.Settings(), TestText.Account, TestText.Admin);
        var notifications = TestEmail.Notifications(_db, _clock);
        _billing = new BillingService(_db, notifications, _clock, TestText.Payments);
        _setup = new PaymentSetupService(_db, memberships, _billing, _clock, TestText.Payments);
        _bookings = new BookingService(_db, _clock, TestText.Schedule);
        _enrolments = new EnrolmentService(_db, memberships, _clock, notifications, TestText.Admin);
        var rules = new RulesService(_db, _clock, TestText.Admin);
        _schedule = new ScheduleService(_db, rules, notifications, _clock, TestText.Schedule);
        _courses = new CourseService(_db, rules, memberships, notifications, _clock, TestText.Admin);

        _admin = AddUser("admin");
        var organization = new Organization
        {
            Name = "Atelier", City = "Athens", ContactEmail = "x@test.example", Status = OrganizationStatus.Active,
            InviteCode = "ATELIER1", RequestedById = _admin.Id,
        };
        _db.Organizations.Add(organization);
        _db.SaveChanges();
        _org = organization.Id;
        _student = AddStudent("student");

        var room = new Classroom { OrganizationId = _org, Name = "Studio", Capacity = 20 };
        _acting = new Course { OrganizationId = _org, Name = "Acting", SessionMinutes = 120, SessionsPerWeek = 1, Pricing = CoursePricing.Monthly, Price = 100 };
        _drawing = new Course { OrganizationId = _org, Name = "Life drawing", SessionMinutes = 120, SessionsPerWeek = 1, Pricing = CoursePricing.PerClass, Price = 15 };
        _actingA = new CourseGroup { OrganizationId = _org, Course = _acting, Name = "A", Capacity = 10 };
        _drawingA = new CourseGroup { OrganizationId = _org, Course = _drawing, Name = "A", Capacity = 3 };
        _drawingClass = new ClassSession
        {
            OrganizationId = _org, Group = _drawingA, Classroom = room, Day = DayOfWeek.Wednesday, Starts = new TimeOnly(19, 0), Ends = new TimeOnly(21, 0),
        };
        _db.AddRange(room, _acting, _drawing, _actingA, _drawingA, _drawingClass);
        _db.SaveChanges();
        Enrol(_student, _actingA);
        Enrol(_student, _drawingA);
    }

    // ---- Setup helpers ----

    private ApplicationUser AddUser(string name)
    {
        var user = new ApplicationUser { EmailConfirmed = true, UserName = $"{name}@test.example", Email = $"{name}@test.example", FirstName = name, LastName = "Test" };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    private ApplicationUser AddStudent(string name)
    {
        ApplicationUser user = AddUser(name);
        _db.Memberships.Add(new Membership { UserId = user.Id, OrganizationId = _org, Role = MembershipRole.Student, Status = MembershipStatus.Active });
        _db.SaveChanges();
        return user;
    }

    private void Enrol(ApplicationUser student, CourseGroup group, Bundle? bundle = null)
    {
        _db.Enrolments.Add(new Enrolment { OrganizationId = _org, StudentId = student.Id, CourseId = group.CourseId, GroupId = group.Id, BundleId = bundle?.Id });
        _db.SaveChanges();
    }

    private void Settings(bool billNoShows, int cancelHours = 4, int dueDay = 5, int reminderDays = 3) =>
        Assert.True(_setup.SaveSettingsAsync(_org, new PaymentSettingsInput(dueDay, reminderDays, billNoShows, cancelHours)).Result.Succeeded);

    // Moves the clock to a school (Athens) time; summer time is UTC+3 until late October.
    private void SetSchoolTime(int month, int day, int hour, int minute = 0)
    {
        var target = new DateTimeOffset(2026, month, day, hour, minute, 0, TimeSpan.FromHours(month is >= 4 and <= 10 ? 3 : 2));
        _clock.Advance(target - _clock.GetUtcNow());
    }

    private List<Charge> Charges(ApplicationUser? student = null) =>
        _db.Charges.AsNoTracking().Include(c => c.Payments).Where(c => c.StudentId == (student ?? _student).Id).OrderBy(c => c.Id).ToList();

    // ---- Monthly fees and discounts ----

    // The note is stored and read by everyone: written the same whatever the culture of the request that billed it
    // (Greek milestone: an admin reading Greek must not save "12,5%" for an English reader).
    [Fact]
    public async Task TheDiscountNote_IsStoredTheSameWay_OnAGreekThread()
    {
        // Everything on the Greek thread: giving the discount already bills this month's fee.
        System.Globalization.CultureInfo.CurrentCulture = TestCulture.Greek;
        try
        {
            Assert.True((await _setup.AddDiscountAsync(_org, new DiscountInput("Scholarship", 12.5m))).Succeeded);
            int scholarship = _db.Discounts.Single().Id;
            Assert.True((await _setup.GiveDiscountAsync(_org, _student.Id, new StudentDiscountInput(scholarship, null, null, null, null))).Succeeded);
            await _billing.EnsureChargesAsync(_org);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = TestCulture.English;
        }

        Assert.Equal("Scholarship 12.5%", Assert.Single(Charges()).DiscountNote);
    }

    [Fact]
    public async Task MonthlyFees_AreMadeOncePerMonth_WithDiscountsTakenInTurn()
    {
        Assert.True((await _setup.AddDiscountAsync(_org, new DiscountInput("Siblings", 25))).Succeeded);
        int siblings = _db.Discounts.Single().Id;
        Assert.True((await _setup.GiveDiscountAsync(_org, _student.Id, new StudentDiscountInput(siblings, null, null, null, null))).Succeeded);
        Assert.True((await _setup.GiveDiscountAsync(_org, _student.Id, new StudentDiscountInput(null, 10, "Early enrolment", _acting.Id, null))).Succeeded);

        await _billing.EnsureChargesAsync(_org);
        await _billing.EnsureChargesAsync(_org);

        // 25% then 10% off €100: €75, then €67.50. Per-class courses aren't billed by the month.
        Charge fee = Assert.Single(Charges());
        Assert.Equal("Acting, September 2026", fee.Describe());
        Assert.Equal(100m, fee.BaseAmount);
        Assert.Equal(67.50m, fee.Amount);
        Assert.Equal("Siblings 25%, Early enrolment 10%", fee.DiscountNote);
        Assert.Equal(new DateOnly(2026, 9, 5), fee.DueOn);

        SetSchoolTime(10, 1, 9);
        await _billing.EnsureChargesAsync(_org);
        Assert.Equal(["Acting, September 2026", "Acting, October 2026"], Charges().Select(c => c.Describe()));
    }

    // Greek step 3: an automatic fee stores no words of its own (Description is empty), yet the Books still find it by
    // its course's name and its month, as worded.
    [Fact]
    public async Task TheBooksSearch_FindsAnAutomaticFee_ByItsCourseAndMonth()
    {
        await _billing.EnsureChargesAsync(_org);
        Charge fee = Assert.Single(Charges());
        Assert.Equal("", fee.Description);

        Assert.Equal([fee.Id], (await _billing.GetBooksAsync(_org, BooksFilter.All, "Acting")).Charges.Select(c => c.Id));
        Assert.Equal([fee.Id], (await _billing.GetBooksAsync(_org, BooksFilter.All, "september")).Charges.Select(c => c.Id));
        Assert.Empty((await _billing.GetBooksAsync(_org, BooksFilter.All, "Ballet")).Charges);
    }

    [Fact]
    public async Task AFeeMadeAfterTheDueDay_GivesAWeekToPay_AndMonthsOutsideTheTermAreNotBilled()
    {
        SetSchoolTime(9, 20, 10);
        await _billing.EnsureChargesAsync(_org);
        Assert.Equal(new DateOnly(2026, 9, 27), Assert.Single(Charges()).DueOn);

        _db.OrganizationRules.Add(new OrganizationRules { OrganizationId = _org, TermStarts = new DateOnly(2026, 9, 14), TermEnds = new DateOnly(2026, 9, 30) });
        _db.SaveChanges();
        SetSchoolTime(10, 2, 10);
        await _billing.EnsureChargesAsync(_org);
        Assert.Single(Charges());
    }

    [Fact]
    public async Task ABundlePrice_ReplacesItsCoursesPrices()
    {
        var bundle = new Bundle { OrganizationId = _org, Name = "Year 1", MonthlyPrice = 150, Courses = [new BundleCourse { CourseId = _acting.Id }] };
        _db.Bundles.Add(bundle);
        _db.SaveChanges();
        ApplicationUser other = AddStudent("bundled");
        Enrol(other, _actingA, bundle);

        await _billing.EnsureChargesAsync(_org);

        Charge fee = Assert.Single(Charges(other));
        Assert.Equal(ChargeKind.Bundle, fee.Kind);
        Assert.Equal("Year 1 (bundle), September 2026", fee.Describe());
        Assert.Equal(150m, fee.Amount);
    }

    [Fact]
    public async Task ABundlePriceSetLater_ReplacesTheCourseFeesAlreadyMade_AndClearingItBringsThemBack()
    {
        var bundle = new Bundle { OrganizationId = _org, Name = "Year 1", Courses = [new BundleCourse { CourseId = _acting.Id }] };
        _db.Bundles.Add(bundle);
        _db.SaveChanges();
        ApplicationUser other = AddStudent("bundled");
        Enrol(other, _actingA, bundle);
        await _billing.EnsureChargesAsync(_org);
        Assert.Equal(ChargeKind.Monthly, Charges(other).Single().Kind);

        ServiceResult priced = await _setup.SavePricesAsync(_org, [], [new BundlePriceInput(bundle.Id, 150)]);
        Assert.Contains("brought up to date: 1 removed, 1 added", priced.Message);
        Charge fee = Charges(other).Single();
        Assert.Equal((ChargeKind.Bundle, 150m), (fee.Kind, fee.Amount));

        await _setup.SavePricesAsync(_org, [], [new BundlePriceInput(bundle.Id, null)]);
        Assert.Equal((ChargeKind.Monthly, 100m), (Charges(other).Single().Kind, Charges(other).Single().Amount));
    }

    [Fact]
    public async Task ABundlePriceSetLater_WaitsUntilNextMonth_ForAStudentWhoAlreadyPaidACourseFee()
    {
        var bundle = new Bundle { OrganizationId = _org, Name = "Year 1", Courses = [new BundleCourse { CourseId = _acting.Id }] };
        _db.Bundles.Add(bundle);
        _db.SaveChanges();
        ApplicationUser payer = AddStudent("payer");
        Enrol(payer, _actingA, bundle);
        await _billing.EnsureChargesAsync(_org);
        Charge fee = Charges(payer).Single();
        await _billing.RecordPaymentAsync(_org, fee.Id, new PaymentInput(40, new DateOnly(2026, 9, 1), PaymentMethod.Cash, null), _admin.Id);

        ServiceResult priced = await _setup.SavePricesAsync(_org, [], [new BundlePriceInput(bundle.Id, 150)]);

        Assert.Contains("payer Test already paid part of this month's course fees, so their bundle price starts next month.", priced.Message);
        Assert.Equal(["Acting, September 2026"], Charges(payer).Select(c => c.Describe()));
        SetSchoolTime(10, 1, 9);
        await _billing.EnsureChargesAsync(_org);
        Assert.Equal(["Acting, September 2026", "Year 1 (bundle), October 2026"], Charges(payer).Select(c => c.Describe()));
    }

    [Fact]
    public async Task RemovingAPayment_TellsTheStudent()
    {
        await _billing.EnsureChargesAsync(_org);
        Charge fee = Charges().Single();
        await _billing.RecordPaymentAsync(_org, fee.Id, new PaymentInput(100, new DateOnly(2026, 9, 1), PaymentMethod.Cash, null), _admin.Id);

        await _billing.DeletePaymentAsync(_org, _db.Payments.Single().Id);

        Assert.Contains(_db.Notifications.Where(n => n.UserId == _student.Id), n =>
            n.Text == "Atelier: the payment of €100.00 on Tue 1 Sept for Acting, September 2026 was removed from your account, so it's owed again. Ask the office if you think that's a mistake.");
    }

    [Fact]
    public async Task AStudentsPerClassPrice_IncludesTheirDiscount()
    {
        Settings(billNoShows: true, cancelHours: 4);
        await _setup.AddDiscountAsync(_org, new DiscountInput("Staff family", 20));
        await _setup.GiveDiscountAsync(_org, _student.Id, new StudentDiscountInput(_db.Discounts.Single().Id, null, null, null, null));
        await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday);

        Assert.Equal(12m, (await _bookings.GetUpcomingForStudentAsync(_student.Id)).First().Price);
        SetSchoolTime(9, 2, 17);
        Assert.Contains("so it will still be billed (€12.00)", (await _bookings.CancelAsync(_student.Id, _db.Bookings.Single().Id)).Message);
    }

    [Fact]
    public async Task AStudentTakingPartOfABundle_PaysTheirCoursesOwnPrices()
    {
        var bundle = new Bundle
        {
            OrganizationId = _org, Name = "Year 1", MonthlyPrice = 150,
            Courses = [new BundleCourse { CourseId = _acting.Id }, new BundleCourse { CourseId = _drawing.Id }],
        };
        _db.Bundles.Add(bundle);
        _db.SaveChanges();
        ApplicationUser partial = AddStudent("partial");
        Enrol(partial, _actingA, bundle);

        await _billing.EnsureChargesAsync(_org);

        Charge fee = Charges(partial).Single();
        Assert.Equal(("Acting, September 2026", 100m), (fee.Describe(), fee.Amount));
    }

    [Fact]
    public async Task Prices_AreCheckedAllAtOnce_InWordsThatFitTheValue()
    {
        var bundle = new Bundle { OrganizationId = _org, Name = "Year 1" };
        _db.Bundles.Add(bundle);
        _db.SaveChanges();

        ServiceResult refused = await _setup.SavePricesAsync(_org,
            [new CoursePriceInput(_acting.Id, CoursePricing.Monthly, -5), new CoursePriceInput(_drawing.Id, CoursePricing.PerClass, 0.001m)],
            [new BundlePriceInput(bundle.Id, 0)]);

        Assert.Equal(
            "Acting: a price can't be negative.\nLife drawing: use whole cents, e.g. 12.50.\n" +
            "Year 1 (bundle): enter a price above €0, or leave it empty to use its courses' prices.", refused.Error);
        // Each one under its own price box, by the row's id (milestone 8).
        Assert.Equal(
            [
                new FieldProblem($"Courses[{_acting.Id}].Price", "A price can't be negative."),
                new FieldProblem($"Courses[{_drawing.Id}].Price", "Use whole cents, e.g. 12.50."),
                new FieldProblem($"Bundles[{bundle.Id}].MonthlyPrice", "Enter a price above €0, or leave it empty to use its courses' prices."),
            ],
            refused.Problems);
        Assert.Equal(100m, _db.Courses.AsNoTracking().Single(c => c.Id == _acting.Id).Price);
    }

    // A way to pay that isn't one (review, milestone 8) is refused under its row, and the price stays.
    [Fact]
    public async Task Prices_WithAWayToPayThatIsntOne_AreRefusedUnderItsRow()
    {
        ServiceResult refused = await _setup.SavePricesAsync(_org, [new CoursePriceInput(_acting.Id, (CoursePricing)7, 120)], []);

        Assert.Equal([new FieldProblem($"Courses[{_acting.Id}].Pricing", "Choose how it's paid.")], refused.Problems);
        Course acting = _db.Courses.AsNoTracking().Single(c => c.Id == _acting.Id);
        Assert.Equal((CoursePricing.Monthly, 100m), (acting.Pricing, acting.Price));
    }

    // A crafted post with one course twice (review, milestone 8): refused whole, nothing saved.
    [Fact]
    public async Task Prices_WithTheSameCourseTwice_AreRefusedWhole()
    {
        ServiceResult refused = await _setup.SavePricesAsync(_org,
            [new CoursePriceInput(_acting.Id, CoursePricing.Monthly, -1), new CoursePriceInput(_acting.Id, CoursePricing.Monthly, 120)], []);

        Assert.Equal("Each course and bundle can have only one price. Reload the page and try again.", refused.Error);
        Assert.Null(refused.Problems);
        Assert.Null(refused.Field);
        Assert.Equal(100m, _db.Courses.AsNoTracking().Single(c => c.Id == _acting.Id).Price);
    }

    // Changing a part-paid charge to more than any price may be: said as such, not as "less than what's paid" (review).
    [Fact]
    public async Task ChangingACharge_AboveTheMaximum_SaysSo_EvenWhenPartPaid()
    {
        await _billing.EnsureChargesAsync(_org);
        Charge fee = Charges().Single();
        Assert.True((await _billing.RecordPaymentAsync(_org, fee.Id, new PaymentInput(50, new DateOnly(2026, 9, 1), PaymentMethod.Cash, null), _admin.Id)).Succeeded);

        ServiceResult tooMuch = await _billing.UpdateChargeAsync(_org, fee.Id, PaymentDefaults.MaxPrice + 1, fee.DueOn);
        Assert.Equal(($"Enter an amount between €0.01 and {DisplayNames.Money(PaymentDefaults.MaxPrice)}.", nameof(ChargeInput.Amount)), (tooMuch.Error, tooMuch.Field));
        ServiceResult tooLittle = await _billing.UpdateChargeAsync(_org, fee.Id, 40, fee.DueOn);
        Assert.Equal("The amount can't be less than the €50.00 already paid.", tooLittle.Error);
        Assert.Equal(100m, Charges().Single().Amount);
    }

    // Milestone 8: a refusal names the one field that can put it right, so the page shows it there; one that no single
    // field can fix (already given, already waived) names none and goes in the form's alert.
    [Fact]
    public async Task Refusals_NameTheFieldThatCanFixThem()
    {
        Assert.Equal(("Enter a percentage between 1 and 100.", nameof(DiscountInput.Percent)),
            Parts(await _setup.AddDiscountAsync(_org, new DiscountInput("Siblings", 120))));
        Assert.True((await _setup.AddDiscountAsync(_org, new DiscountInput("Siblings", 25))).Succeeded);
        Assert.Equal(("There's already a discount called Siblings.", nameof(DiscountInput.Name)),
            Parts(await _setup.AddDiscountAsync(_org, new DiscountInput("siblings", 10))));

        // A one-off discount: the % and the reason each say what they lack.
        Assert.Equal(("Enter a percentage between 1 and 100.", nameof(StudentDiscountInput.Percent)),
            Parts(await _setup.GiveDiscountAsync(_org, _student.Id, new StudentDiscountInput(null, 120, "Teacher's child", null, null))));
        Assert.Equal(("Enter the reason for this discount.", nameof(StudentDiscountInput.Reason)),
            Parts(await _setup.GiveDiscountAsync(_org, _student.Id, new StudentDiscountInput(null, 10, " ", null, null))));
        Assert.Equal(nameof(StudentDiscountInput.DiscountId),
            (await _setup.GiveDiscountAsync(_org, _student.Id, new StudentDiscountInput(9999, null, null, null, null))).Field);
        Assert.Equal(nameof(StudentDiscountInput.BundleId),
            (await _setup.GiveDiscountAsync(_org, _student.Id, new StudentDiscountInput(null, 10, "Early", null, 9999))).Field);
        int siblings = _db.Discounts.Single().Id;
        Assert.True((await _setup.GiveDiscountAsync(_org, _student.Id, new StudentDiscountInput(siblings, null, null, null, null))).Succeeded);
        Assert.Equal(("student already has Siblings on everything.", (string?)null),
            Parts(await _setup.GiveDiscountAsync(_org, _student.Id, new StudentDiscountInput(siblings, null, null, null, null))));

        // A one-off charge, and changing one.
        Assert.Equal(nameof(ChargeInput.Amount),
            (await _billing.AddChargeAsync(_org, _student.Id, new ChargeInput("Books", 0, new DateOnly(2026, 9, 30)))).Field);
        Assert.Null((await _billing.AddChargeAsync(_org, _admin.Id, new ChargeInput("Books", 10, new DateOnly(2026, 9, 30)))).Field);
        await _billing.EnsureChargesAsync(_org);
        Charge fee = Charges().Single();
        Assert.Equal(nameof(ChargeInput.Amount), (await _billing.UpdateChargeAsync(_org, fee.Id, 0, fee.DueOn)).Field);

        // Recording a payment: too much and a date ahead are their fields'; a waived charge is no field's.
        DateOnly today = new(2026, 9, 1);
        Assert.Equal(nameof(PaymentInput.Amount),
            (await _billing.RecordPaymentAsync(_org, fee.Id, new PaymentInput(150, today, PaymentMethod.Cash, null), _admin.Id)).Field);
        Assert.Equal(nameof(PaymentInput.PaidOn),
            (await _billing.RecordPaymentAsync(_org, fee.Id, new PaymentInput(10, today.AddDays(1), PaymentMethod.Cash, null), _admin.Id)).Field);
        Assert.Equal(nameof(PaymentInput.Method),
            (await _billing.RecordPaymentAsync(_org, fee.Id, new PaymentInput(10, today, PaymentMethod.Online, null), _admin.Id)).Field);
        Assert.True((await _billing.WaiveChargeAsync(_org, fee.Id, "Moved away")).Succeeded);
        Assert.Equal(("That charge was waived, so there's nothing to pay.", (string?)null),
            Parts(await _billing.RecordPaymentAsync(_org, fee.Id, new PaymentInput(10, today, PaymentMethod.Cash, null), _admin.Id)));

        static (string?, string?) Parts(ServiceResult r) => (r.Error, r.Field);
    }

    // B6 (the owner's decisions): a one-off charge can go to a former student, anyone ever removed as a student here
    // whatever happened since (asked again, turned down), with no time limit; never to someone who was never a student
    // here: a first request pending or turned down, a removed teacher, or another school's student (even a removed one).
    [Fact]
    public async Task AOneOffCharge_GoesToAFormerStudent_ButNotToSomeoneWhoWasNeverAStudentHere()
    {
        var input = new ChargeInput("Costume repair", 25, new DateOnly(2026, 9, 30));
        // 22:30 UTC on 31 August is 01:30 on 1 September at the school: the bell gives the school's date ("Sept" is en-GB's
        // short September, as on the Members page).
        var leftAt = new DateTime(2026, 8, 31, 22, 30, 0, DateTimeKind.Utc);
        ApplicationUser removed = AddFormerStudent("removed", MembershipStatus.Removed, leftAt);
        ApplicationUser askedAgain = AddFormerStudent("askedagain", MembershipStatus.Pending, leftAt);
        ApplicationUser turnedDown = AddFormerStudent("turneddown", MembershipStatus.Rejected, leftAt);
        ApplicationUser pending = AddUser("pending");
        ApplicationUser rejected = AddUser("rejected");
        ApplicationUser removedTeacher = AddUser("teacher");
        ApplicationUser stranger = AddUser("stranger");
        var other = new Organization
        {
            Name = "Elsewhere", City = "Patras", ContactEmail = "y@test.example", Status = OrganizationStatus.Active,
            InviteCode = "ELSEWHERE", RequestedById = _admin.Id,
        };
        _db.Organizations.Add(other);
        _db.SaveChanges();
        ApplicationUser otherCurrent = AddUser("othercurrent");
        ApplicationUser otherRemoved = AddUser("otherremoved");
        _db.Memberships.AddRange(
            new Membership { UserId = pending.Id, OrganizationId = _org, Role = MembershipRole.Student, Status = MembershipStatus.Pending },
            new Membership { UserId = rejected.Id, OrganizationId = _org, Role = MembershipRole.Student, Status = MembershipStatus.Rejected },
            new Membership { UserId = removedTeacher.Id, OrganizationId = _org, Role = MembershipRole.Teacher, Status = MembershipStatus.Removed, RemovedAt = leftAt },
            new Membership { UserId = otherCurrent.Id, OrganizationId = other.Id, Role = MembershipRole.Student, Status = MembershipStatus.Active },
            new Membership { UserId = otherRemoved.Id, OrganizationId = other.Id, Role = MembershipRole.Student, Status = MembershipStatus.Removed, RemovedAt = leftAt });
        _db.SaveChanges();

        foreach (ApplicationUser former in new[] { removed, askedAgain, turnedDown })
        {
            // No charges yet: the account still opens, as a former student's.
            Statement? account = await _billing.GetStatementAsync(_org, former.Id);
            Assert.NotNull(account);
            Assert.False(account.Current);
            Assert.True(account.Chargeable);

            ServiceResult added = await _billing.AddChargeAsync(_org, former.Id, input);
            Assert.True(added.Succeeded, added.Error);
            Charge charge = Assert.Single(Charges(former));
            Assert.Equal((_org, 25m, ChargeKind.Other), (charge.OrganizationId, charge.Amount, charge.Kind));
            Assert.Equal("Atelier (you left on 1 Sept): new charge: Costume repair, €25.00, due on Wednesday 30 September.",
                _db.Notifications.Single(n => n.UserId == former.Id).Text);
        }

        foreach (ApplicationUser nobody in new[] { pending, rejected, removedTeacher, stranger, otherCurrent, otherRemoved })
        {
            ServiceResult refused = await _billing.AddChargeAsync(_org, nobody.Id, input);
            Assert.Equal("That person isn't an approved student of this organisation.", refused.Error);
            Assert.Empty(Charges(nobody));
            Assert.Null(await _billing.GetStatementAsync(_org, nobody.Id));
        }
        // A discount still needs a current student.
        Assert.False((await _setup.GiveDiscountAsync(_org, removed.Id, new StudentDiscountInput(null, 10, "Kind", null, null))).Succeeded);
    }

    // A current student's bell names only the school, even one removed before and approved again.
    [Fact]
    public async Task AOneOffCharge_ToACurrentStudent_HasThePlainBell()
    {
        ApplicationUser back = AddFormerStudent("back", MembershipStatus.Active, new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc));
        foreach (ApplicationUser current in new[] { _student, back })
        {
            Assert.True((await _billing.AddChargeAsync(_org, current.Id, new ChargeInput("Books", 10, new DateOnly(2026, 9, 30)))).Succeeded);
            Assert.Equal("Atelier: new charge: Books, €10.00, due on Wednesday 30 September.",
                _db.Notifications.Single(n => n.UserId == current.Id && n.Text.Contains("Books")).Text);
            Statement account = (await _billing.GetStatementAsync(_org, current.Id))!;
            Assert.True(account.Current && account.Chargeable);
        }
    }

    private ApplicationUser AddFormerStudent(string name, MembershipStatus status, DateTime removedAt)
    {
        ApplicationUser user = AddUser(name);
        _db.Memberships.Add(new Membership { UserId = user.Id, OrganizationId = _org, Role = MembershipRole.Student, Status = status, RemovedAt = removedAt });
        _db.SaveChanges();
        return user;
    }

    [Fact]
    public async Task TheSameNamedDiscount_CantBeGivenTwiceOnTheSameThing()
    {
        await _setup.AddDiscountAsync(_org, new DiscountInput("Siblings", 25));
        int siblings = _db.Discounts.Single().Id;
        var input = new StudentDiscountInput(siblings, null, null, null, null);
        Assert.True((await _setup.GiveDiscountAsync(_org, _student.Id, input)).Succeeded);

        Assert.Equal("student already has Siblings on everything.", (await _setup.GiveDiscountAsync(_org, _student.Id, input)).Error);
    }

    // QA, W4 (the owner's decision): a named discount applies to a fee at most once. On everything it covers every
    // course and bundle, so the same one on a course is refused, and the other way round; two courses never meet.
    [Fact]
    public async Task TheSameNamedDiscount_AppliesToAFeeAtMostOnce()
    {
        await _setup.AddDiscountAsync(_org, new DiscountInput("Siblings", 25));
        await _setup.AddDiscountAsync(_org, new DiscountInput("Scholarship", 10));
        int siblings = _db.Discounts.Single(d => d.Name == "Siblings").Id;
        int scholarship = _db.Discounts.Single(d => d.Name == "Scholarship").Id;
        var everything = new StudentDiscountInput(siblings, null, null, null, null);
        var onActing = everything with { CourseId = _acting.Id };
        Assert.True((await _setup.GiveDiscountAsync(_org, _student.Id, everything)).Succeeded);

        ServiceResult overEverything = await _setup.GiveDiscountAsync(_org, _student.Id, onActing);
        Assert.Equal(("student already has Siblings on everything.", (string?)null), (overEverything.Error, overEverything.Field));
        Assert.True((await _setup.GiveDiscountAsync(_org, _student.Id, new StudentDiscountInput(scholarship, null, null, _acting.Id, null))).Succeeded);

        await _setup.RemoveStudentDiscountAsync(_org, _db.StudentDiscounts.Single(d => d.DiscountId == siblings).Id);
        Assert.True((await _setup.GiveDiscountAsync(_org, _student.Id, onActing)).Succeeded);
        Assert.Equal("student already has Siblings on Acting.", (await _setup.GiveDiscountAsync(_org, _student.Id, onActing)).Error);
        Assert.Equal("student already has Siblings on Acting. Remove it there first to give it on everything.",
            (await _setup.GiveDiscountAsync(_org, _student.Id, everything)).Error);
        Assert.True((await _setup.GiveDiscountAsync(_org, _student.Id, everything with { CourseId = _drawing.Id })).Succeeded);

        Assert.Equal(2, _db.StudentDiscounts.Count(d => d.DiscountId == siblings));
    }

    [Fact]
    public async Task NewPrices_UpdateThisMonthsUnpaidFees_ButNotPaidOnes()
    {
        ApplicationUser payer = AddStudent("payer");
        Enrol(payer, _actingA);
        await _billing.EnsureChargesAsync(_org);
        Charge paid = Charges(payer).Single();
        Assert.True((await _billing.RecordPaymentAsync(_org, paid.Id, new PaymentInput(100, new DateOnly(2026, 9, 1), PaymentMethod.Cash, null), _admin.Id)).Succeeded);

        ServiceResult saved = await _setup.SavePricesAsync(_org, [new CoursePriceInput(_acting.Id, CoursePricing.Monthly, 120)], []);

        Assert.Contains("This month's unpaid fees were brought up to date: 1 changed.", saved.Message);
        Assert.Equal(120m, Charges().Single().Amount);
        Assert.Equal(100m, Charges(payer).Single().Amount);
    }

    // ---- Payments ----

    [Fact]
    public async Task Payments_CanBePartial_NeverMoreThanOwed_AndTheRestCanBeWaived()
    {
        await _billing.EnsureChargesAsync(_org);
        Charge fee = Charges().Single();
        DateOnly today = new(2026, 9, 1);

        Assert.Equal("That's more than the €100.00 still owed for Acting, September 2026.",
            (await _billing.RecordPaymentAsync(_org, fee.Id, new PaymentInput(150, today, PaymentMethod.Cash, null), _admin.Id)).Error);
        Assert.Equal("The payment date can't be in the future.",
            (await _billing.RecordPaymentAsync(_org, fee.Id, new PaymentInput(10, today.AddDays(1), PaymentMethod.Cash, null), _admin.Id)).Error);

        ServiceResult part = await _billing.RecordPaymentAsync(_org, fee.Id, new PaymentInput(60, today, PaymentMethod.BankTransfer, "TR-1"), _admin.Id);
        Assert.Contains("€40.00 still to pay", part.Message);
        Assert.Contains(_db.Notifications.Where(n => n.UserId == _student.Id), n => n.Text.Contains(": payment of €60.00 received"));

        // After the due day, what's left is overdue; waiving it clears the books but keeps the line.
        SetSchoolTime(9, 7, 10);
        Books books = await _billing.GetBooksAsync(_org, BooksFilter.Overdue, null);
        Assert.Equal(40m, books.Overdue);
        Assert.Single(books.Charges);

        Assert.True((await _billing.WaiveChargeAsync(_org, fee.Id, "Moved away")).Succeeded);
        Charge waived = Charges().Single();
        Assert.Equal(0m, waived.Balance);
        Assert.Equal("Moved away", waived.CancelReason);
        Assert.Equal(0m, (await _billing.GetBooksAsync(_org, BooksFilter.Overdue, null)).Overdue);
    }

    [Fact]
    public async Task BooksSearch_FindsAStudentByEmail_IgnoringCase()
    {
        // QA, B18: the desk often has only the email from a bank transfer.
        await _billing.EnsureChargesAsync(_org);

        Books byEmail = await _billing.GetBooksAsync(_org, BooksFilter.All, "STUDENT@Test.example");
        Assert.NotEmpty(byEmail.Charges);
        Assert.All(byEmail.Charges, c => Assert.Equal(_student.Id, c.StudentId));
        Assert.Contains(byEmail.Students, s => s.Student.Id == _student.Id);

        Books nobody = await _billing.GetBooksAsync(_org, BooksFilter.All, "nobody@test.example");
        Assert.Empty(nobody.Charges);
        Assert.Empty(nobody.Students);
    }

    [Fact]
    public async Task Reminders_GoOnce_AFewDaysBeforeTheDueDate()
    {
        Settings(billNoShows: false, dueDay: 10, reminderDays: 3);
        await _billing.EnsureChargesAsync(_org);
        Assert.Equal(0, await _billing.SendRemindersAsync());

        SetSchoolTime(9, 7, 9);
        Assert.Equal(1, await _billing.SendRemindersAsync());
        Assert.Equal(0, await _billing.SendRemindersAsync());
        Assert.Contains(_db.Notifications.Where(n => n.UserId == _student.Id),
            n => n.Text == "Atelier: €100.00 for Acting, September 2026 is due on Thursday 10 September.");
    }

    // ---- Checking in to per-class courses ----

    [Fact]
    public async Task AClassOfOnePlace_SaysPlaceInTheSingularWhenFull()
    {
        _drawingA.Capacity = 1;
        await _db.SaveChangesAsync();
        ApplicationUser other = AddStudent("drawer1");
        Enrol(other, _drawingA);

        Assert.True((await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday)).Succeeded);

        Assert.Equal("Life drawing on Wednesday 2 September at 19:00 is full (1 place). Try another class.",
            (await _bookings.BookAsync(other.Id, _drawingClass.Id, Wednesday)).Error);
    }

    [Fact]
    public async Task CheckingIn_KeepsWithinThePlaces_AndSaysWhenToCancelBy()
    {
        Settings(billNoShows: true, cancelHours: 4);
        var others = Enumerable.Range(1, 3).Select(i => AddStudent($"drawer{i}")).ToList();
        others.ForEach(s => Enrol(s, _drawingA));

        ServiceResult booked = await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday);
        Assert.Equal("You're checked in to Life drawing on Wednesday 2 September at 19:00. If you can't come, cancel by Wed 2 Sept 15:00, or you'll be billed for it.",
            booked.Message);
        Assert.False((await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday)).Succeeded);
        await _bookings.BookAsync(others[0].Id, _drawingClass.Id, Wednesday);
        await _bookings.BookAsync(others[1].Id, _drawingClass.Id, Wednesday);

        Assert.Equal("Life drawing on Wednesday 2 September at 19:00 is full (3 places). Try another class.",
            (await _bookings.BookAsync(others[2].Id, _drawingClass.Id, Wednesday)).Error);
        Assert.False((await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday.AddDays(1))).Succeeded);
        Assert.False((await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday.AddDays(28))).Succeeded);

        // Four students in a group of three places: enrolment isn't limited by places in a per-class course.
        Assert.Equal(4, _db.Enrolments.Count(e => e.GroupId == _drawingA.Id));
        ClassDate shown = (await _bookings.GetUpcomingForStudentAsync(others[2].Id)).First();
        Assert.Equal((3, 0), (shown.Taken, shown.Left));
    }

    [Fact]
    public async Task PerClassCharges_CountWhatWasAttended_OrNotCancelledInTime_WhenNoShowsAreBilled()
    {
        Settings(billNoShows: true, cancelHours: 4);
        DateOnly[] wednesdays = [Wednesday, Wednesday.AddDays(7), Wednesday.AddDays(14), Wednesday.AddDays(21)];
        foreach (DateOnly date in wednesdays)
        {
            Assert.True((await _bookings.BookAsync(_student.Id, _drawingClass.Id, date)).Succeeded);
        }

        // Cancelled in time: free. Cancelled two hours before: billed. Didn't come: billed. Came: billed.
        int Booking(DateOnly date) => _db.Bookings.Single(b => b.Date == date).Id;
        Assert.Equal("Check-in to Life drawing on Wednesday 2 September at 19:00 cancelled.",
            (await _bookings.CancelAsync(_student.Id, Booking(wednesdays[0]))).Message);
        SetSchoolTime(9, 9, 17);
        Assert.Contains("so it will still be billed (€15.00)", (await _bookings.CancelAsync(_student.Id, Booking(wednesdays[1]))).Message);
        SetSchoolTime(9, 16, 21);
        Assert.True((await _bookings.SetNoShowAsync(_org, Booking(wednesdays[2]), true, teacherId: null)).Succeeded);

        // Nothing is billed until the month is over, but the student sees it coming.
        SetSchoolTime(9, 30, 22);
        await _billing.EnsureChargesAsync(_org);
        Assert.DoesNotContain(Charges(), c => c.Kind == ChargeKind.PerClass);
        Statement statement = (await _billing.GetStatementAsync(_org, _student.Id))!;
        Assert.Equal((3, 45m), (statement.SoFar.Single().Classes, statement.SoFar.Single().Amount));

        SetSchoolTime(10, 1, 9);
        await _billing.EnsureChargesAsync(_org);
        Charge classes = Charges().Single(c => c.Kind == ChargeKind.PerClass);
        Assert.Equal("Life drawing, September 2026: 3 classes × €15.00", classes.Describe());
        Assert.Equal(45m, classes.Amount);
        Assert.Equal(new DateOnly(2026, 10, 5), classes.DueOn);

        // The billed month is closed: its check-ins can't be changed behind the charge.
        Assert.Contains("September 2026 is already billed", (await _bookings.SetNoShowAsync(_org, Booking(wednesdays[3]), true, null)).Error);
    }

    [Fact]
    public async Task SoFarThisMonth_CountsOnlyThisMonthsClassesUpToToday_AndNextMonthIsBilledInItsOwnMonth()
    {
        Settings(billNoShows: false);
        SetSchoolTime(9, 29, 10);
        DateOnly september = new(2026, 9, 30), october = new(2026, 10, 7);
        await _bookings.BookAsync(_student.Id, _drawingClass.Id, september);
        await _bookings.BookAsync(_student.Id, _drawingClass.Id, october);

        // The 30th hasn't come yet: nothing so far.
        Assert.Empty((await _billing.GetStatementAsync(_org, _student.Id))!.SoFar);
        SetSchoolTime(9, 30, 22);
        Assert.Equal(1, (await _billing.GetStatementAsync(_org, _student.Id))!.SoFar.Single().Classes);

        SetSchoolTime(10, 1, 9);
        await _billing.EnsureChargesAsync(_org);
        Assert.Equal("Life drawing, September 2026: 1 class × €15.00", Charges().Single(c => c.Kind == ChargeKind.PerClass).Describe());
        SetSchoolTime(11, 1, 9);
        await _billing.EnsureChargesAsync(_org);
        Assert.Equal(["Life drawing, September 2026: 1 class × €15.00", "Life drawing, October 2026: 1 class × €15.00"],
            Charges().Where(c => c.Kind == ChargeKind.PerClass).Select(c => c.Describe()));
    }

    [Fact]
    public async Task CheckingInInsideTheCancellationWindow_SaysCancellingStillBills()
    {
        Settings(billNoShows: true, cancelHours: 4);
        SetSchoolTime(9, 2, 17);

        ServiceResult booked = await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday);

        Assert.Equal("You're checked in to Life drawing on Wednesday 2 September at 19:00. It's less than 4 hours before the class, " +
                     "so if you cancel now you'll still be billed (€15.00).", booked.Message);
        await _bookings.CancelAsync(_student.Id, _db.Bookings.Single().Id);
        Assert.True((await _bookings.GetUpcomingForStudentAsync(_student.Id)).First().CancelledLate);
    }

    [Fact]
    public async Task WithoutBillingNoShows_OnlyClassesAttendedAreCharged()
    {
        Settings(billNoShows: false);
        await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday);
        await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday.AddDays(7));
        SetSchoolTime(9, 2, 18);
        Assert.Equal("Check-in to Life drawing on Wednesday 2 September at 19:00 cancelled.",
            (await _bookings.CancelAsync(_student.Id, _db.Bookings.Single(b => b.Date == Wednesday).Id)).Message);

        int missed = _db.Bookings.Single(b => b.Date == Wednesday.AddDays(7)).Id;
        SetSchoolTime(9, 9, 18);
        Assert.Equal("The class hasn't started yet: mark who didn't come once it has.",
            (await _bookings.SetNoShowAsync(_org, missed, true, null)).Error);
        SetSchoolTime(9, 9, 22);
        Assert.True((await _bookings.SetNoShowAsync(_org, missed, true, null)).Succeeded);

        SetSchoolTime(10, 1, 9);
        await _billing.EnsureChargesAsync(_org);
        Assert.DoesNotContain(Charges(), c => c.Kind == ChargeKind.PerClass);
    }

    // ---- Classes that change after students checked in (found while building milestone 5) ----

    [Fact]
    public async Task TakingAClassOffTheTimetable_CancelsUpcomingCheckIns_AndStillBillsPastOnes()
    {
        Settings(billNoShows: false);
        await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday);
        await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday.AddDays(7));
        SetSchoolTime(9, 3, 10); // after the first class

        ServiceResult removed = await _schedule.DeleteAsync(_org, _drawingClass.Id);

        Assert.True(removed.Succeeded, removed.Error);
        Assert.Contains("1 upcoming check-in was cancelled", removed.Message);
        Booking past = _db.Bookings.AsNoTracking().Single();
        Assert.Equal((Wednesday, (int?)null), (past.Date, past.SessionId));
        Assert.Contains(_db.Notifications.Where(n => n.UserId == _student.Id), n =>
            n.Text == "Atelier: your check-in to Life drawing on Wednesday 9 September at 19:00 was cancelled because the class was taken off " +
                      "the timetable. You won't be billed for it: check in to another class on your Schedule.");

        // The class that did happen is billed at the end of the month, though its weekly class is gone.
        SetSchoolTime(10, 1, 9);
        await _billing.EnsureChargesAsync(_org);
        Assert.Equal("Life drawing, September 2026: 1 class × €15.00", Charges().Single(c => c.Kind == ChargeKind.PerClass).Describe());
    }

    [Fact]
    public async Task MovingAClass_CancelsItsUpcomingCheckIns_ButANewRoomAloneDoesnt()
    {
        await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday);
        int studio = _db.Classrooms.Single().Id;
        var otherRoom = new Classroom { OrganizationId = _org, Name = "Loft", Capacity = 10 };
        _db.Classrooms.Add(otherRoom);
        _db.SaveChanges();

        await _schedule.UpdateAsync(_org, _drawingClass.Id, new SessionInput(_drawingA.Id, otherRoom.Id, DayOfWeek.Wednesday, new TimeOnly(19, 0)));
        Assert.Single(_db.Bookings);

        ServiceResult moved = await _schedule.UpdateAsync(_org, _drawingClass.Id, new SessionInput(_drawingA.Id, studio, DayOfWeek.Thursday, new TimeOnly(19, 0)));

        Assert.Contains("1 upcoming check-in was cancelled", moved.Message);
        Assert.Empty(_db.Bookings);
    }

    [Fact]
    public async Task LeavingAGroup_CancelsTheStudentsUpcomingCheckIns()
    {
        await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday);
        int enrolment = _db.Enrolments.Single(e => e.StudentId == _student.Id && e.GroupId == _drawingA.Id).Id;

        await _enrolments.UnenrolAsync(_org, enrolment);

        Assert.Empty(_db.Bookings);
        Assert.Contains(_db.Notifications.Where(n => n.UserId == _student.Id), n => n.Text.Contains("because you're no longer enrolled in Life drawing"));
    }

    [Fact]
    public async Task MovingToAnotherGroup_CancelsTheUpcomingCheckIns_AndStillTellsTheStudent()
    {
        // The move shares its cancelling with removal (B6 step 4), which tells the student in its own message instead.
        var groupB = new CourseGroup { OrganizationId = _org, CourseId = _drawingA.CourseId, Name = "B", Capacity = 10 };
        _db.CourseGroups.Add(groupB);
        _db.SaveChanges();
        await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday);

        Assert.True((await _enrolments.EnrolAsync(_org, _student.Id, groupB.Id)).Succeeded);

        Assert.Empty(_db.Bookings);
        Notification notice = Assert.Single(_db.Notifications.Where(n => n.UserId == _student.Id));
        Assert.StartsWith("Atelier: your check-in to Life drawing on ", notice.Text);
        Assert.Contains("was cancelled because you moved to group B. You won't be billed for it", notice.Text);
    }

    [Fact]
    public async Task ACourseWithCheckInsAndDiscounts_CanBeDeleted()
    {
        await _setup.GiveDiscountAsync(_org, _student.Id, new StudentDiscountInput(null, 10, "Early bird", _drawing.Id, null));
        await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday);

        ServiceResult deleted = await _courses.DeleteAsync(_org, _drawing.Id);

        Assert.True(deleted.Succeeded, deleted.Error);
        Assert.Empty(_db.Bookings);
        Assert.Empty(_db.StudentDiscounts);
    }

    [Fact]
    public async Task ATeacher_SeesOnlyTheirOwnClassesCheckIns()
    {
        ApplicationUser teacher = AddUser("teacher");
        _db.Memberships.Add(new Membership { UserId = teacher.Id, OrganizationId = _org, Role = MembershipRole.Teacher, Status = MembershipStatus.Active });
        _db.CourseGroups.Single(g => g.Id == _drawingA.Id).TeacherId = teacher.Id;
        _db.SaveChanges();
        await _bookings.BookAsync(_student.Id, _drawingClass.Id, Wednesday);

        ClassRoster roster = (await _bookings.GetRosterAsync(_org, _drawingClass.Id, Wednesday, teacher.Id))!;
        Assert.Equal(_student.Id, roster.Bookings.Single().StudentId);
        Assert.False(roster.Started);
        Assert.Null(await _bookings.GetRosterAsync(_org, _drawingClass.Id, Wednesday, _admin.Id));
        Assert.Contains(await _bookings.GetForTeacherAsync(teacher.Id), c => c.Date == Wednesday && c.Taken == 1);
    }

    [Fact]
    public async Task OneStudentsBooks_DontShowAnotherOrganisationsCharges()
    {
        await _billing.EnsureChargesAsync(_org);
        var other = new Organization
        {
            Name = "Elsewhere", City = "Patras", ContactEmail = "y@test.example", Status = OrganizationStatus.Active, InviteCode = "ELSE1", RequestedById = _admin.Id,
        };
        _db.Organizations.Add(other);
        _db.SaveChanges();

        Assert.Null(await _billing.GetStatementAsync(other.Id, _student.Id));
        Assert.Empty((await _billing.GetBooksAsync(other.Id, BooksFilter.All, null)).Charges);
        Assert.Equal(["Atelier"], (await _billing.GetMineAsync(_student.Id)).Select(s => s.Organization.Name));
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    // ---- Greek step 5: the payment admin's answers in their language ----

    // Greek money has a no-break space before the euro sign (it never ends a line alone); plain spaces read easier here.
    private static string? Plain(string? text) => text?.Replace(' ', ' ');

    // Recording, refusing, waiving and giving a discount answer the admin in Greek, with Greek money and dates; the
    // notices to the student are in the student's own language (Greek step 6): this one never chose, so English.
    [Fact]
    public async Task PaymentAnswers_AreGreek_AndAnEnglishStudentIsToldInEnglish()
    {
        await _billing.EnsureChargesAsync(_org);
        Charge fee = Charges().Single();

        ServiceResult tooMuch = await TestCulture.In(TestCulture.Greek, () =>
            _billing.RecordPaymentAsync(_org, fee.Id, new PaymentInput(500, new DateOnly(2026, 9, 1), PaymentMethod.Cash, null), _admin.Id));
        ServiceResult recorded = await TestCulture.In(TestCulture.Greek, () =>
            _billing.RecordPaymentAsync(_org, fee.Id, new PaymentInput(40.5m, new DateOnly(2026, 9, 1), PaymentMethod.Cash, null), _admin.Id));
        ServiceResult waived = await TestCulture.In(TestCulture.Greek, () => _billing.WaiveChargeAsync(_org, fee.Id, "Οικογενειακοί λόγοι"));
        ServiceResult added = await TestCulture.In(TestCulture.Greek, () =>
            _billing.AddChargeAsync(_org, _student.Id, new ChargeInput("Books", 1234.5m, new DateOnly(2026, 9, 30))));
        ServiceResult discount = await TestCulture.In(TestCulture.Greek, () => _setup.AddDiscountAsync(_org, new DiscountInput("Siblings", 12.5m)));

        Assert.Equal("Είναι περισσότερα από τα 100,00 € που οφείλονται ακόμη για: Acting, Σεπτέμβριος 2026.", Plain(tooMuch.Error));
        Assert.Equal(nameof(PaymentInput.Amount), tooMuch.Field);
        Assert.Equal("Καταχωρίστηκε πληρωμή 40,50 € (student Test) για: Acting, Σεπτέμβριος 2026. Απομένουν 59,50 €.", Plain(recorded.Message));
        Assert.Equal("Δόθηκε απαλλαγή από 59,50 € για «Acting, Σεπτέμβριος 2026».", Plain(waived.Message));
        Assert.Equal("student Test: προστέθηκε η χρέωση «Books» (1.234,50 €).", Plain(added.Message));
        Assert.Equal("Η έκπτωση Siblings (12,5%) προστέθηκε. Τη δίνετε από τη σελίδα κάθε ατόμου στα Οικονομικά.", discount.Message);
        // The same refusal, read in English, is as it was.
        Assert.Equal("Enter an amount between €0.01 and €100,000.00.",
            (await _billing.AddChargeAsync(_org, _student.Id, new ChargeInput("Books", 0, new DateOnly(2026, 9, 30)))).Error);

        List<Notification> notices = _db.Notifications.AsNoTracking().Where(n => n.UserId == _student.Id).ToList();
        Assert.Contains(notices, n => n.Text == "Atelier: payment of €40.50 received for Acting, September 2026. €59.50 still to pay.");
        Assert.Contains(notices, n => n.Text.StartsWith("Atelier: €59.50 for Acting, September 2026 was waived"));
        Assert.Contains(notices, n => n.Text.StartsWith("Atelier: new charge: Books, €1,234.50"));
        Assert.All(notices, n => Assert.DoesNotMatch(@"\p{IsGreek}", n.Text));
    }

    // Greek step 6: a student who chose Greek hears about the same actions in Greek, from an admin working in English:
    // the reminder (the hourly run), a payment recorded and removed, a waiver and a new charge. Amounts and dates the
    // Greek way; the course and the typed charge as typed. Their emails too (Greek step 7).
    [Fact]
    public async Task AStudentWhoChoseGreek_IsToldInGreek_FromAnEnglishAdmin()
    {
        _student.Language = Languages.Greek;
        _db.SaveChanges();
        Settings(billNoShows: false, dueDay: 10, reminderDays: 3);
        await _billing.EnsureChargesAsync(_org);
        Charge fee = Charges().Single();
        SetSchoolTime(9, 7, 9);
        Assert.Equal(1, await _billing.SendRemindersAsync());

        Assert.True((await _billing.RecordPaymentAsync(_org, fee.Id, new PaymentInput(40.5m, new DateOnly(2026, 9, 1), PaymentMethod.Cash, null), _admin.Id)).Succeeded);
        int paymentId = _db.Payments.AsNoTracking().Single().Id;
        Assert.True((await _billing.DeletePaymentAsync(_org, paymentId)).Succeeded);
        Assert.True((await _billing.WaiveChargeAsync(_org, fee.Id, "Family reasons")).Succeeded);
        Assert.True((await _billing.AddChargeAsync(_org, _student.Id, new ChargeInput("Books", 1234.5m, new DateOnly(2026, 9, 30)))).Succeeded);

        List<string> notices = _db.Notifications.AsNoTracking().Where(n => n.UserId == _student.Id).OrderBy(n => n.Id)
            .Select(n => n.Text).ToList().Select(t => Plain(t)!).ToList();
        Assert.Equal(
        [
            "Atelier: το ποσό 100,00 € για «Acting, Σεπτέμβριος 2026» πρέπει να πληρωθεί έως Πέμπτη 10 Σεπτεμβρίου.",
            "Atelier: καταχωρίστηκε η πληρωμή σας 40,50 € για «Acting, Σεπτέμβριος 2026». Απομένουν 59,50 €.",
            "Atelier: η πληρωμή 40,50 € (Τρί 1 Σεπ) για «Acting, Σεπτέμβριος 2026» αφαιρέθηκε από τον λογαριασμό σας, οπότε το ποσό οφείλεται ξανά. " +
            "Αν νομίζετε ότι πρόκειται για λάθος, ρωτήστε τη γραμματεία.",
            "Atelier: δόθηκε απαλλαγή από το ποσό 100,00 € για «Acting, Σεπτέμβριος 2026»· δεν χρειάζεται να το πληρώσετε.",
            "Atelier: νέα χρέωση: «Books», 1.234,50 €, με προθεσμία πληρωμής Τετάρτη 30 Σεπτεμβρίου.",
        ], notices);
        Assert.All(_db.Notifications.AsNoTracking().Where(n => n.UserId == _student.Id).ToList(), n => Assert.Equal(Languages.Greek, n.Language));
        // The emails: in Greek too, from the same facts.
        List<EmailMessage> emails = TestEmail.Queued(_db, _student.Email);
        Assert.Contains(emails, e => e.Subject == "Atelier: πλησιάζει μια προθεσμία πληρωμής" && e.Body.Replace((char)0xA0, ' ')
            .Contains("Το ποσό 100,00 € για «Acting, Σεπτέμβριος 2026» πρέπει να πληρωθεί έως Πέμπτη 10 Σεπτεμβρίου."));
        Assert.All(emails, e => Assert.StartsWith("Γεια σας,\n\n", e.Body));
    }

    // Prices refused per box, each problem in the admin's language under its own field.
    [Fact]
    public async Task PriceProblems_AreGreek_EachUnderItsBox()
    {
        ServiceResult refused = await TestCulture.In(TestCulture.Greek, () => _setup.SavePricesAsync(_org,
            [new CoursePriceInput(_acting.Id, CoursePricing.Monthly, -5), new CoursePriceInput(_drawing.Id, CoursePricing.PerClass, 12.345m)], []));

        Assert.False(refused.Succeeded);
        Assert.Equal(
            [(PaymentSetupService.CoursePriceField(_acting.Id), "Η τιμή δεν μπορεί να είναι αρνητική."),
             (PaymentSetupService.CoursePriceField(_drawing.Id), "Γράψτε το πολύ δύο δεκαδικά ψηφία, π.χ. 12,50.")],
            refused.Problems!.Select(p => (p.Field, p.Message)));
        Assert.Equal("Acting: η τιμή δεν μπορεί να είναι αρνητική.\nLife drawing: γράψτε το πολύ δύο δεκαδικά ψηφία, π.χ. 12,50.", refused.Error);
    }

    // The fees brought up to date, said in each language (the counted words and the names waiting for a bundle).
    [Fact]
    public void FeesBroughtUpToDate_ReadInEachLanguage()
    {
        var result = new RepriceResult(1, 2, 0, ["payer Test"]);
        Assert.Equal(" This month's unpaid fees were brought up to date: 1 changed, 2 removed. payer Test already paid part of this month's " +
                     "course fees, so their bundle price starts next month.", result.Describe());
        Assert.Equal(" Τα απλήρωτα δίδακτρα αυτού του μήνα ενημερώθηκαν: 1 άλλαξε, 2 αφαιρέθηκαν. payer Test: έχει ήδη πληρώσει μέρος των " +
                     "διδάκτρων του μήνα για μαθήματα, οπότε η τιμή του πακέτου μαθημάτων ισχύει από τον επόμενο μήνα.", result.Describe(TestCulture.Greek));
        Assert.Contains("έχουν ήδη πληρώσει", new RepriceResult(0, 0, 1, ["a", "b"]).Describe(TestCulture.Greek));
        Assert.Equal("", new RepriceResult(0, 0, 0, []).Describe(TestCulture.Greek));
    }

    // The books' search finds a charge by its words in either language, whichever the admin reads, and by what was typed.
    [Theory]
    [InlineData("September")]
    [InlineData("Σεπτέμβριος")]
    [InlineData("σεπτεμβριος")]
    [InlineData("acting")]
    public async Task TheBooks_FindAChargeByItsWords_InEitherLanguage(string search)
    {
        await _billing.EnsureChargesAsync(_org);

        Books books = await _billing.GetBooksAsync(_org, BooksFilter.All, search);

        Assert.Single(books.Charges);
    }
}
