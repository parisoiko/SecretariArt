using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Services;

// Email notifications step 7, the owner's Q6 A: one overdue notice (bell and email) the morning after a fee's due
// date if it's still unpaid, then nothing more; the office follows up. Eleftheria's Year 1 bundle fee at Athens Drama
// School is due on Saturday 5 September 2026. Times are the school's (Europe/Athens, UTC+3 in September).
public sealed class OverdueNoticeTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SecretariArtDbContext _db;
    private readonly MovableClock _clock = new();   // Tuesday 1 September 2026, 12:00 in Athens
    private readonly BillingService _billing;
    private readonly ApplicationUser _eleni, _eleftheria;
    private readonly int _athens;
    private static readonly DateOnly DueOn = new(2026, 9, 5);

    public OverdueNoticeTests()
    {
        _connection.Open();
        _db = Context();
        _db.Database.EnsureCreated();
        _billing = Billing(_db);

        _eleni = AddUser("Eleni");
        _eleftheria = AddUser("Eleftheria");
        _athens = AddOrganization("Athens Drama School", OrganizationStatus.Active);
        AddRole(_eleni, _athens, MembershipRole.Admin);
        AddRole(_eleftheria, _athens, MembershipRole.Student);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private SecretariArtDbContext Context(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<SecretariArtDbContext>().UseSqlite(_connection).AddInterceptors(interceptors).Options);

    private BillingService Billing(SecretariArtDbContext db) => new(db, TestEmail.Notifications(db, _clock), _clock, TestText.Payments);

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

    private int AddOrganization(string name, OrganizationStatus status)
    {
        var organization = new Organization
        {
            Name = name, City = "Athens", ContactEmail = "office@test.example", Status = status, RequestedById = _eleni.Id,
            InviteCode = status == OrganizationStatus.Active ? name[..6].ToUpperInvariant() : null,
        };
        _db.Organizations.Add(organization);
        _db.SaveChanges();
        return organization.Id;
    }

    private Membership AddRole(ApplicationUser user, int organizationId, MembershipRole role)
    {
        var membership = new Membership { UserId = user.Id, OrganizationId = organizationId, Role = role, Status = MembershipStatus.Active };
        _db.Memberships.Add(membership);
        _db.SaveChanges();
        return membership;
    }

    // The fee as the monthly billing makes it (not through AddChargeAsync, which tells the student of a new charge).
    private Charge AddFee(int organizationId, decimal amount = 180, DateOnly? dueOn = null, string description = "Year 1 – Acting (bundle), September 2026")
    {
        var charge = new Charge
        {
            OrganizationId = organizationId, StudentId = _eleftheria.Id, Kind = ChargeKind.Bundle, Description = description,
            BaseAmount = amount, Amount = amount, DueOn = dueOn ?? DueOn, CreatedAt = _clock.GetUtcNow().UtcDateTime,
        };
        _db.Charges.Add(charge);
        _db.SaveChanges();
        return charge;
    }

    // To this time in Athens (UTC+3 in September and October).
    private void SetSchoolTime(int month, int day, int hour, int minute = 0)
    {
        var target = new DateTimeOffset(2026, month, day, hour, minute, 0, TimeSpan.FromHours(3));
        _clock.Advance(target - _clock.GetUtcNow());
    }

    private List<OutgoingEmail> Outbox() => _db.OutgoingEmails.AsNoTracking().OrderBy(e => e.Id).ToList();

    private List<Notification> Bells() => _db.Notifications.AsNoTracking().OrderBy(n => n.Id).ToList();

    [Fact]
    public async Task TheMorningAfterTheDueDate_OneNotice_ThenNothingMore()
    {
        Charge fee = AddFee(_athens);

        // On the due date itself, and in the night after it: nothing yet.
        SetSchoolTime(9, 5, 23, 30);
        Assert.Equal(0, await _billing.SendOverdueNoticesAsync());
        SetSchoolTime(9, 6, 7, 59);
        Assert.Equal(0, await _billing.SendOverdueNoticesAsync());
        Assert.Empty(Bells());

        // From 08:00 the morning after: one.
        SetSchoolTime(9, 6, 8, 0);
        Assert.Equal(1, await _billing.SendOverdueNoticesAsync());

        Notification bell = Assert.Single(Bells());
        Assert.Equal((_eleftheria.Id, (int?)_athens, NotificationKind.PaymentOverdue, "/payments"), (bell.UserId, bell.OrganizationId, bell.Kind, bell.Url));
        Assert.Equal("Athens Drama School: €180.00 for Year 1 – Acting (bundle), September 2026 was due on Saturday 5 September and is still unpaid.", bell.Text);
        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Equal((_eleftheria.Id, (int?)_athens, "eleftheria@test.example", NotificationKind.PaymentOverdue),
            (email.UserId, email.OrganizationId, email.To, email.Kind));
        Assert.Equal("Athens Drama School: a payment is overdue", email.Subject);
        Assert.Contains("Hello Eleftheria,\n\n€180.00 for Year 1 – Acting (bundle), September 2026 was due on Saturday 5 September and is still unpaid.\n\n", email.Body);
        Assert.Contains($"Your fees and payments are on My payments:\n{TestEmail.PublicUrl}/payments\n", email.Body);
        Assert.Contains("You get this email because you're a student at Athens Drama School.", email.Body);
        Assert.DoesNotContain("Turn off", email.Body);   // Q3 A: can't be turned off
        Assert.Equal(email.CreatedAt, email.NextAttemptAt);  // daytime: goes at once
        Assert.NotNull(_db.Charges.AsNoTracking().Single(c => c.Id == fee.Id).OverdueNoticeSentAt);

        // The next hourly run, and the days after: nothing more.
        _clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(0, await _billing.SendOverdueNoticesAsync());
        SetSchoolTime(9, 9, 10);
        Assert.Equal(0, await _billing.SendOverdueNoticesAsync());
        Assert.Single(Bells());
        Assert.Single(Outbox());
    }

    [Fact]
    public async Task APaidOrWaivedFee_GetsNone_APartPaidOne_SaysWhatsLeft()
    {
        Charge paid = AddFee(_athens, description: "Acting I, September 2026");
        Charge waived = AddFee(_athens, description: "Voice and speech, September 2026");
        Charge partPaid = AddFee(_athens, 162, description: "Movement for actors, September 2026");
        Assert.True((await _billing.RecordPaymentAsync(_athens, paid.Id, new PaymentInput(180, new DateOnly(2026, 9, 1), PaymentMethod.Cash, null), _eleni.Id)).Succeeded);
        Assert.True((await _billing.RecordPaymentAsync(_athens, partPaid.Id, new PaymentInput(100, new DateOnly(2026, 9, 1), PaymentMethod.Card, null), _eleni.Id)).Succeeded);
        Assert.True((await _billing.WaiveChargeAsync(_athens, waived.Id, "Scholarship")).Succeeded);
        _db.Notifications.ExecuteDelete();
        _db.OutgoingEmails.ExecuteDelete();

        SetSchoolTime(9, 6, 9);
        Assert.Equal(1, await _billing.SendOverdueNoticesAsync());

        Assert.Equal("Athens Drama School: €62.00 for Movement for actors, September 2026 was due on Saturday 5 September and is still unpaid.",
            Assert.Single(Bells()).Text);
        Assert.Single(Outbox());
        Assert.Null(_db.Charges.AsNoTracking().Single(c => c.Id == paid.Id).OverdueNoticeSentAt);
    }

    // B6: what a removed student owes stays theirs (the removal email points them at My payments, and the reminders go
    // to them too). The overdue notice goes as well, and says when they left, as a late charge's notice does.
    [Fact]
    public async Task AFormerStudentStillOwing_IsToldToo_WithWhenTheyLeft()
    {
        AddFee(_athens);
        Membership student = _db.Memberships.Single(m => m.UserId == _eleftheria.Id && m.Role == MembershipRole.Student);
        student.Status = MembershipStatus.Removed;
        student.RemovedAt = new DateTime(2026, 9, 2, 9, 0, 0, DateTimeKind.Utc);
        _db.SaveChanges();

        SetSchoolTime(9, 6, 9);
        Assert.Equal(1, await _billing.SendOverdueNoticesAsync());

        Assert.Equal("Athens Drama School (you left on 2 Sept): €180.00 for Year 1 – Acting (bundle), September 2026 was due on Saturday 5 September and is still unpaid.",
            Assert.Single(Bells()).Text);
        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Contains("\n\n€180.00 for Year 1 – Acting (bundle), September 2026 was due on Saturday 5 September and is still unpaid. You left on 2 Sept.\n", email.Body);
        Assert.Contains("because you were a student at Athens Drama School.", email.Body);
    }

    [Fact]
    public async Task ASchoolNoLongerActive_SendsNone()
    {
        int closed = AddOrganization("Closed Studio", OrganizationStatus.Rejected);
        AddFee(closed);

        SetSchoolTime(9, 6, 9);
        Assert.Equal(0, await _billing.SendOverdueNoticesAsync());
        Assert.Empty(Outbox());
    }

    // A run missed (the app was down) still sends for a fee due up to a week ago; an older one is left to the office.
    [Fact]
    public async Task AMissedMorning_IsCaughtUpForAWeek_NotLonger()
    {
        AddFee(_athens, description: "Due a week ago");
        AddFee(_athens, dueOn: DueOn.AddDays(-1), description: "Due eight days ago");

        SetSchoolTime(9, 5 + PaymentDefaults.OverdueCatchUpDays, 9);
        Assert.Equal(1, await _billing.SendOverdueNoticesAsync());

        Assert.Contains("Due a week ago", Assert.Single(Bells()).Text);
    }

    // A one-off charge added with its due date already passed: its "new charge" notice gives the date, so no overdue
    // notice follows it.
    [Fact]
    public async Task AChargeAddedAlreadyOverdue_GetsNoSecondNotice()
    {
        SetSchoolTime(9, 6, 9);
        Assert.True((await _billing.AddChargeAsync(_athens, _eleftheria.Id, new ChargeInput("Costume hire", 35, DueOn))).Succeeded);

        _clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(0, await _billing.SendOverdueNoticesAsync());

        Assert.Equal([NotificationKind.NewCharge], Outbox().Select(e => e.Kind));
    }

    // A new due date (the office gave more time) earns its own notice if it passes unpaid too, as it earns a reminder.
    [Fact]
    public async Task ANewDueDate_EarnsANewNotice()
    {
        Charge fee = AddFee(_athens);
        SetSchoolTime(9, 6, 9);
        Assert.Equal(1, await _billing.SendOverdueNoticesAsync());

        Assert.True((await _billing.UpdateChargeAsync(_athens, fee.Id, 180, new DateOnly(2026, 9, 15))).Succeeded);
        Assert.Null(_db.Charges.AsNoTracking().Single(c => c.Id == fee.Id).OverdueNoticeSentAt);
        SetSchoolTime(9, 15, 9);
        Assert.Equal(0, await _billing.SendOverdueNoticesAsync());
        SetSchoolTime(9, 16, 8, 30);
        Assert.Equal(1, await _billing.SendOverdueNoticesAsync());

        Assert.Equal(2, Outbox().Count(e => e.Kind == NotificationKind.PaymentOverdue));
        Assert.Contains("was due on Tuesday 15 September", Bells().Last().Text);
    }

    // The office moves the due date into the past (it was agreed earlier): counted as told, as for a charge added
    // overdue; moved to today or later, it earns a notice again.
    [Fact]
    public async Task ADueDateMovedIntoThePast_SendsNoNotice()
    {
        Charge fee = AddFee(_athens, dueOn: new DateOnly(2026, 9, 20));
        SetSchoolTime(9, 10, 9);

        Assert.True((await _billing.UpdateChargeAsync(_athens, fee.Id, 180, new DateOnly(2026, 9, 8))).Succeeded);
        Assert.NotNull(_db.Charges.AsNoTracking().Single(c => c.Id == fee.Id).OverdueNoticeSentAt);
        _clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(0, await _billing.SendOverdueNoticesAsync());

        Assert.True((await _billing.UpdateChargeAsync(_athens, fee.Id, 180, new DateOnly(2026, 9, 10))).Succeeded);
        Assert.Null(_db.Charges.AsNoTracking().Single(c => c.Id == fee.Id).OverdueNoticeSentAt);
        SetSchoolTime(9, 11, 8);
        Assert.Equal(1, await _billing.SendOverdueNoticesAsync());
    }

    // Removed, then asked to join again (waiting, or turned down): still a former student in the footer.
    [Theory]
    [InlineData(MembershipStatus.Pending)]
    [InlineData(MembershipStatus.Rejected)]
    public async Task AFormerStudentAskingAgain_IsStillToldTheyWereAStudent(MembershipStatus now)
    {
        AddFee(_athens);
        Membership student = _db.Memberships.Single(m => m.UserId == _eleftheria.Id && m.Role == MembershipRole.Student);
        student.Status = now;
        student.RemovedAt = new DateTime(2026, 9, 2, 9, 0, 0, DateTimeKind.Utc);
        _db.SaveChanges();

        SetSchoolTime(9, 6, 9);
        Assert.Equal(1, await _billing.SendOverdueNoticesAsync());

        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Contains("You left on 2 Sept.", email.Body);
        Assert.Contains("because you were a student at Athens Drama School.", email.Body);
    }

    // Two app instances running the hourly billing at the same time: the second finds the charge already claimed by
    // the first (another context stamps it after this one has read the candidates) and sends nothing.
    [Fact]
    public async Task ANoticeClaimedByAnotherInstance_IsNotSentTwice()
    {
        AddFee(_athens);
        SetSchoolTime(9, 6, 9);
        await using SecretariArtDbContext other = Context();
        await using SecretariArtDbContext slower = Context(new RaceBeforeTransaction(async () =>
            Assert.Equal(1, await Billing(other).SendOverdueNoticesAsync())));

        Assert.Equal(0, await Billing(slower).SendOverdueNoticesAsync());

        Assert.Single(Outbox());
        Assert.Single(Bells());
    }

    // The demo's wording (DbInitializer seeds Eleftheria's and Yannis' notices with it) is the run's.
    [Fact]
    public void TheWording_IsPlain()
    {
        Assert.Equal("Athens Drama School: €62.00 for Year 1 – Acting (bundle), November 2026 was due on Thursday 5 November and is still unpaid.",
            BillingService.OverdueText("Athens Drama School", 62, "Year 1 – Acting (bundle), November 2026", new DateOnly(2026, 11, 5), null));
    }

    // ---- Greek step 6: in the student's own language, from a run with no request ----

    // A former student who chose Greek is told in Greek by the hourly run, which has no request and no page: the bell
    // is in their language, the fee worded from its facts, typed names as typed, and so is the email (Greek step 7).
    [Fact]
    public async Task AFormerStudentWhoChoseGreek_IsToldInGreek_ByTheHourlyRun()
    {
        Charge fee = AddFee(_athens);
        fee.ItemName = "Year 1 – Acting";
        fee.Month = new DateOnly(2026, 9, 1);
        _eleftheria.Language = Languages.Greek;
        Membership student = _db.Memberships.Single(m => m.UserId == _eleftheria.Id && m.Role == MembershipRole.Student);
        student.Status = MembershipStatus.Removed;
        student.RemovedAt = new DateTime(2026, 9, 2, 9, 0, 0, DateTimeKind.Utc);
        _db.SaveChanges();

        SetSchoolTime(9, 6, 9);
        Assert.Equal(1, await _billing.SendOverdueNoticesAsync());

        Notification bell = Assert.Single(Bells());
        Assert.Equal("Athens Drama School (αποχωρήσατε στις 2 Σεπ): το ποσό 180,00 € για «Year 1 – Acting (πακέτο μαθημάτων), Σεπτέμβριος 2026» " +
                     "έπρεπε να πληρωθεί έως Σάββατο 5 Σεπτεμβρίου και δεν έχει πληρωθεί ακόμη.", bell.Text.Replace((char)0xA0, ' '));
        Assert.Equal(Languages.Greek, bell.Language);
        OutgoingEmail email = Assert.Single(Outbox());
        Assert.Contains("έπρεπε να πληρωθεί έως Σάββατο 5 Σεπτεμβρίου και δεν έχει πληρωθεί ακόμη. Αποχωρήσατε στις 2 Σεπ.",
            email.Body!.Replace((char)0xA0, ' '));
        Assert.Equal("Athens Drama School: μια πληρωμή είναι ληξιπρόθεσμη", email.Subject);
        // A former student: the footer says what they were there.
        Assert.Contains("Λαμβάνετε αυτό το email επειδή είχατε τον ρόλο «Σπουδαστής» στη σχολή Athens Drama School.", email.Body);
    }

    // The thread's culture plays no part: a run that happens to be in Greek still tells an English reader in English.
    [Fact]
    public async Task TheRunsOwnCulture_NeverChoosesTheLanguage()
    {
        AddFee(_athens);
        SetSchoolTime(9, 6, 9);

        Assert.Equal(1, await TestCulture.In(TestCulture.Greek, () => _billing.SendOverdueNoticesAsync()));

        Notification bell = Assert.Single(Bells());
        Assert.Equal("Athens Drama School: €180.00 for Year 1 – Acting (bundle), September 2026 was due on Saturday 5 September and is still unpaid.", bell.Text);
        Assert.Equal(Languages.English, bell.Language);
    }
}
