using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;

namespace SecretariArt.Services;

public interface IBillingService
{
    // Makes any charges that are due by now: this month's fees, and last month's classes. Safe to run any time.
    // Returns how many charges it made.
    Task<int> EnsureChargesAsync(int organizationId, string? studentId = null);
    Task<int> SendRemindersAsync();

    // Email notifications step 7 (owner, Q6 A): the morning after a fee's due date, if it's still unpaid, one notice
    // and email to the student; then nothing more. Returns how many.
    Task<int> SendOverdueNoticesAsync();

    // B6: a student being removed is billed now for the classes they attended; the preview shows that amount first.
    Task<int> BillAttendedAsync(int organizationId, string studentId);
    Task<decimal> UnbilledAttendedAsync(int organizationId, string studentId);

    // Unpaid fees for this month follow today's prices and discounts. Returns how many changed.
    Task<RepriceResult> RepriceAsync(int organizationId, string? studentId);

    Task<Books> GetBooksAsync(int organizationId, BooksFilter filter, string? search);
    Task<Statement?> GetStatementAsync(int organizationId, string studentId);
    Task<List<Statement>> GetMineAsync(string studentId);

    Task<ServiceResult> RecordPaymentAsync(int organizationId, int chargeId, PaymentInput input, string recordedById);
    Task<ServiceResult> DeletePaymentAsync(int organizationId, int paymentId);
    Task<ServiceResult> AddChargeAsync(int organizationId, string studentId, ChargeInput input);
    Task<ServiceResult> UpdateChargeAsync(int organizationId, int chargeId, decimal amount, DateOnly dueOn);
    Task<ServiceResult> WaiveChargeAsync(int organizationId, int chargeId, string reason);
    Task<Charge?> FindChargeAsync(int organizationId, int chargeId);
}

// Its answers to the admin who pressed (recorded, waived, refused) are worded in their request's language (Greek step 5);
// the notices it sends the student are worded in their own language (Greek step 6).
public class BillingService(SecretariArtDbContext db, INotificationService notifications, TimeProvider clock, IStringLocalizer<PaymentsText> T)
    : IBillingService
{
    public async Task<int> EnsureChargesAsync(int organizationId, string? studentId = null)
    {
        DateOnly today = clock.SchoolToday();
        DateOnly month = today.FirstOfMonth();
        OrganizationRules? rules = await db.OrganizationRules.AsNoTracking().FirstOrDefaultAsync(r => r.OrganizationId == organizationId);
        var (run, enrolments) = await NewRunAsync(organizationId, studentId, today);

        // Monthly fees, for this month, if the term runs in it.
        var added = rules.TermRunsIn(month) ? MonthlyCharges(run, month, enrolments) : [];

        // Classes checked in to in months that are over. By the course on the check-in, so a class taken off the
        // timetable since is still billed.
        var perClassCourses = await db.Courses.PerClassAsync(organizationId);
        var settled = await SettledAtRemovalAsync(organizationId, studentId);
        var bookings = (await db.Bookings.Include(b => b.Session)
                .Where(b => b.OrganizationId == organizationId && b.ChargeId == null && b.Date < month &&
                            (studentId == null || b.StudentId == studentId))
                .ToListAsync())
            .Where(b => perClassCourses.ContainsKey(b.CourseId) && !Settled(settled, b)).ToList();
        var perClass = PerClassCharges(run, bookings, perClassCourses, (courseId, student, billedMonth, _) => ChargeKeys.PerClass(courseId, student, billedMonth));
        added.AddRange(perClass.Select(p => p.Charge));

        return await SaveNewChargesAsync(added, perClass);
    }

    // B6: a student who is removed is billed at once for every class they attended that isn't billed yet (this
    // month's too, and any earlier month's not billed yet), with their discounts and bundles as they are now, before
    // those go. Returns how many charges it made. Their check-ins to classes that started before the removal count as
    // settled from then on, so a later run never bills a class their bundle covered (see SettledAtRemovalAsync).
    public async Task<int> BillAttendedAsync(int organizationId, string studentId)
    {
        var perClass = await AttendedChargesAsync(organizationId, studentId);
        return await SaveNewChargesAsync(perClass.Select(p => p.Charge).ToList(), perClass);
    }

    // What BillAttendedAsync would bill now, for the remove page's preview. Nothing is saved.
    public async Task<decimal> UnbilledAttendedAsync(int organizationId, string studentId) =>
        (await AttendedChargesAsync(organizationId, studentId)).Sum(p => p.Charge.Amount);

    // The student's per-class check-ins not billed yet whose class has started, or that were cancelled (of any date:
    // a late cancellation can be billed as a no-show, which Billable judges), as charges by course and month. The
    // same run as EnsureChargesAsync (discounts and bundle coverage as they are now), but each charge gets its own
    // key: the month's usual one stays free, so if the student comes back that month, their later classes are billed
    // on the 1st as usual. The key names the first check-in it bills, so two removals at once can't bill twice.
    private async Task<List<(Charge Charge, List<Booking> Bookings)>> AttendedChargesAsync(int organizationId, string studentId)
    {
        DateTime now = clock.SchoolNow();
        DateOnly today = DateOnly.FromDateTime(now);
        var (run, _) = await NewRunAsync(organizationId, studentId, today);

        var perClassCourses = await db.Courses.PerClassAsync(organizationId);
        var settled = await SettledAtRemovalAsync(organizationId, studentId);
        var bookings = (await db.Bookings.Include(b => b.Session)
                .Where(b => b.OrganizationId == organizationId && b.ChargeId == null && b.StudentId == studentId &&
                            (b.Date <= today || b.CancelledAt != null))
                .ToListAsync())
            .Where(b => perClassCourses.ContainsKey(b.CourseId) && !Settled(settled, b) &&
                        (b.CancelledAt != null || ClassStart(b) <= now))
            .ToList();
        return PerClassCharges(run, bookings, perClassCourses,
            (courseId, student, billedMonth, these) => ChargeKeys.PerClassAtRemoval(courseId, student, billedMonth, these.Min(b => b.Id)));
    }

    // A billing run for the organisation (or one student): approved students' places, the charge keys that exist,
    // discounts and bundle coverage as they are today.
    private async Task<(BillingRun Run, List<Enrolment> Enrolments)> NewRunAsync(int organizationId, string? studentId, DateOnly today)
    {
        DateOnly month = today.FirstOfMonth();
        var students = (await db.Memberships.AsNoTracking().Approved(MembershipRole.Student)
                .Where(m => m.OrganizationId == organizationId && (studentId == null || m.UserId == studentId))
                .Select(m => m.UserId).ToListAsync()).ToHashSet();
        var enrolments = (await EnrolmentsAsync(organizationId, studentId)).Where(e => students.Contains(e.StudentId)).ToList();
        var existingKeys = await db.Charges
            .Where(c => c.OrganizationId == organizationId && c.Key != null && (studentId == null || c.StudentId == studentId))
            .Select(c => c.Key!).ToListAsync();
        var run = new BillingRun(
            organizationId, await db.PaymentSettings.ForOrganizationAsync(organizationId), today, clock.GetUtcNow().UtcDateTime,
            await DiscountsAsync(organizationId, studentId), existingKeys.ToHashSet(),
            BundleCoverage(enrolments, await SettledCourseFeesAsync(organizationId, studentId, month), out _));
        return (run, enrolments);
    }

    // Students removed here (B6) → when they were removed, in school time. Their check-ins to classes that started
    // before then were billed at the removal (BillAttendedAsync); what wasn't billed then (covered by their bundle, or
    // not billable) stays unbilled, even though their places and bundle are gone now. Classes after the removal (if
    // they come back) are billed as usual.
    private async Task<Dictionary<string, DateTime>> SettledAtRemovalAsync(int organizationId, string? studentId) =>
        (await db.Memberships.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && m.Role == MembershipRole.Student && m.RemovedAt != null &&
                        (studentId == null || m.UserId == studentId))
            .Select(m => new { m.UserId, m.RemovedAt }).ToListAsync())
        .ToDictionary(m => m.UserId, m => m.RemovedAt!.Value.ToSchoolTime());

    // Needs the check-in's Session loaded; a class taken off the timetable since counts from the start of its day.
    private static bool Settled(Dictionary<string, DateTime> settled, Booking booking) =>
        settled.TryGetValue(booking.StudentId, out DateTime removedAt) && ClassStart(booking) < removedAt;

    private static DateTime ClassStart(Booking booking) => booking.Date.ToDateTime(booking.Session?.Starts ?? TimeOnly.MinValue);

    // What every charge made in one billing run shares. Keys holds every charge key that exists, and grows as charges
    // are made, so nothing is billed twice.
    private sealed record BillingRun(
        int OrganizationId, PaymentSettings Settings, DateOnly Today, DateTime Now, List<StudentDiscount> Discounts,
        HashSet<string> Keys, Dictionary<(string StudentId, int CourseId), Bundle> Bundled)
    {
        public Charge NewCharge(string studentId, ChargeKind kind, string key, int? courseId, int? bundleId, DateOnly month,
            string itemName, int? classes, decimal baseAmount, DateOnly dueMonth) =>
            BillingService.NewCharge(OrganizationId, studentId, kind, key, courseId, bundleId, month, itemName, classes,
                baseAmount, Discounts, Due(dueMonth, Settings, Today), Now);
    }

    // This month's fees: a priced bundle's price for students who take all of it, each monthly course's price otherwise.
    private static List<Charge> MonthlyCharges(BillingRun run, DateOnly month, List<Enrolment> enrolments)
    {
        var charges = new List<Charge>();
        foreach (var group in run.Bundled.GroupBy(b => (b.Key.StudentId, BundleId: b.Value.Id)))
        {
            Bundle bundle = group.First().Value;
            string key = ChargeKeys.Bundle(bundle.Id, group.Key.StudentId, month);
            if (run.Keys.Add(key))
            {
                charges.Add(run.NewCharge(group.Key.StudentId, ChargeKind.Bundle, key, null, bundle.Id, month,
                    bundle.Name, null, bundle.MonthlyPrice!.Value, month));
            }
        }

        var monthly = enrolments.Where(e => !run.Bundled.ContainsKey((e.StudentId, e.CourseId)) &&
                                            e.Course!.Pricing == CoursePricing.Monthly && e.Course.Price > 0);
        foreach (Enrolment enrolment in monthly)
        {
            string key = ChargeKeys.Monthly(enrolment.CourseId, enrolment.StudentId, month);
            if (run.Keys.Add(key))
            {
                charges.Add(run.NewCharge(enrolment.StudentId, ChargeKind.Monthly, key, enrolment.CourseId, null, month,
                    enrolment.Course!.Name, null, enrolment.Course.Price, month));
            }
        }
        return charges;
    }

    // One charge per student, course and month for the billable check-ins (due the next month), with the check-ins it
    // covers. A course covered by a priced bundle isn't charged per class.
    private static List<(Charge Charge, List<Booking> Bookings)> PerClassCharges(
        BillingRun run, List<Booking> bookings, Dictionary<int, Course> courses,
        Func<int, string, DateOnly, List<Booking>, string> keyOf)
    {
        var charges = new List<(Charge, List<Booking>)>();
        foreach (var group in bookings.GroupBy(b => (b.StudentId, b.CourseId, Month: b.Date.FirstOfMonth())))
        {
            var (student, courseId, billedMonth) = group.Key;
            Course course = courses[courseId];
            int billable = group.Count(b => BookingService.Billable(b, run.Settings));
            string key = keyOf(course.Id, student, billedMonth, group.ToList());
            if (billable == 0 || course.Price <= 0 || run.Bundled.ContainsKey((student, course.Id)) || !run.Keys.Add(key))
            {
                continue;
            }
            charges.Add((run.NewCharge(student, ChargeKind.PerClass, key, course.Id, null, billedMonth, course.Name,
                billable, course.Price * billable, billedMonth.AddMonths(1)), group.ToList()));
        }
        return charges;
    }

    private async Task<int> SaveNewChargesAsync(List<Charge> added, List<(Charge Charge, List<Booking> Bookings)> perClass)
    {
        if (added.Count == 0)
        {
            return 0;
        }
        db.Charges.AddRange(added);
        try
        {
            await db.SaveChangesAsync();
            // The month's check-ins now belong to its charge: they can't be changed behind it.
            foreach (var (charge, these) in perClass)
            {
                these.ForEach(b => b.ChargeId = charge.Id);
            }
            await db.SaveChangesAsync();
            return added.Count;
        }
        catch (DbUpdateException)
        {
            // Another request (or the hourly run) made the same charges a moment ago: theirs stand.
            db.ChangeTracker.Clear();
            return 0;
        }
    }

    public async Task<int> SendRemindersAsync()
    {
        DateOnly today = clock.SchoolToday();
        var settings = await db.PaymentSettings.AsNoTracking().ToDictionaryAsync(s => s.OrganizationId);
        var candidates = await db.Charges.Include(c => c.Payments).Include(c => c.Organization)
            .Where(c => c.ReminderSentAt == null && c.CancelledAt == null && c.DueOn >= today && c.Organization!.Status == OrganizationStatus.Active)
            .ToListAsync();

        int sent = 0;
        DateTime now = clock.GetUtcNow().UtcDateTime;
        // Two app instances may run this in the same hour: each reminder is claimed in the database (only while
        // ReminderSentAt is still empty) before its notice and email are added, all in one transaction. On SQL Server
        // the second instance's claim waits for the first to commit, then finds the charge already reminded.
        await using var transaction = await db.Database.BeginTransactionAsync();
        foreach (Charge charge in candidates)
        {
            int days = settings.TryGetValue(charge.OrganizationId, out PaymentSettings? s) ? s.ReminderDays : PaymentDefaults.ReminderDays;
            if (days == 0 || charge.Balance == 0 || charge.DueOn > today.AddDays(days))
            {
                continue;
            }
            int claimed = await db.Charges.Where(c => c.Id == charge.Id && c.ReminderSentAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.ReminderSentAt, now));
            if (claimed == 0)
            {
                continue;
            }
            // As stored: the tracked charge would otherwise still say "not reminded" (and a later change in this
            // context, a new due date clearing it, wouldn't be saved).
            db.AsStored(charge, c => c.ReminderSentAt = now);
            // In the student's language (Greek step 6): this hourly run has no request, so never the thread's.
            string school = charge.Organization!.Name;
            decimal owed = charge.Balance;
            await notifications.AddAsync([charge.StudentId], charge.OrganizationId, NotificationKind.PaymentReminder,
                Wording.Of(c => charge.DueOn == today
                    ? ResourceText.Format<NotificationsText>("Notice.Pay.DueToday", c, school, DisplayNames.Money(owed, c), charge.Describe(c))
                    : ResourceText.Format<NotificationsText>("Notice.Pay.DueOn", c, school, DisplayNames.Money(owed, c), charge.Describe(c),
                        DisplayNames.LongDate(charge.DueOn, c))),
                "/payments");
            sent++;
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return sent;
    }

    // Hourly from BillingWorker, like the reminders, but only from 08:00 school time: the notice comes the morning after
    // the due date (bell and email together), never in the night. For a charge still owing something, not waived, at
    // an active school, due yesterday or up to PaymentDefaults.OverdueCatchUpDays ago (a run missed while the app was
    // down still goes; an older charge is left to the office).
    // Former students who still owe get it too, like the reminders, and their bell says when they left, as a late
    // charge's does (B6: what they owe stays theirs, and the removal email points them at My payments).
    // Two app instances: each notice is claimed in the database (only while OverdueNoticeSentAt is still empty) before
    // its notice and email are added, all in one transaction, as SendRemindersAsync does.
    public async Task<int> SendOverdueNoticesAsync()
    {
        DateTime schoolNow = clock.SchoolNow();
        if (TimeOnly.FromDateTime(schoolNow) < EmailDigest.MorningStarts)
        {
            return 0;
        }
        DateOnly today = DateOnly.FromDateTime(schoolNow);
        DateOnly oldest = today.AddDays(-PaymentDefaults.OverdueCatchUpDays);
        // Balances are worked out in memory (SQLite can't sum decimals).
        var candidates = (await db.Charges.Include(c => c.Payments).Include(c => c.Organization)
                .Where(c => c.OverdueNoticeSentAt == null && c.CancelledAt == null && c.DueOn < today && c.DueOn >= oldest &&
                            c.Organization!.Status == OrganizationStatus.Active)
                .OrderBy(c => c.DueOn).ThenBy(c => c.Id)
                .ToListAsync())
            .Where(c => c.Balance > 0).ToList();
        if (candidates.Count == 0)
        {
            return 0;
        }

        // Who is a student there now, and when the others left (a former student's bell says so).
        var students = candidates.Select(c => c.StudentId).Distinct().ToList();
        var studentRows = await db.Memberships.AsNoTracking().Include(m => m.Organization)
            .Where(m => students.Contains(m.UserId) && m.Role == MembershipRole.Student)
            .ToListAsync();

        int sent = 0;
        DateTime now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync();
        foreach (Charge charge in candidates)
        {
            int claimed = await db.Charges.Where(c => c.Id == charge.Id && c.OverdueNoticeSentAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.OverdueNoticeSentAt, now));
            if (claimed == 0)
            {
                continue;
            }
            db.AsStored(charge, c => c.OverdueNoticeSentAt = now);

            var rows = studentRows.Where(m => m.UserId == charge.StudentId && m.OrganizationId == charge.OrganizationId).ToList();
            DateTime? leftAt = rows.Any(m => m.IsLive) ? null : rows.Max(m => m.RemovedAt);
            decimal owed = charge.Balance;
            await notifications.AddAsync([charge.StudentId], charge.OrganizationId, NotificationKind.PaymentOverdue,
                Wording.Of(c => OverdueText(charge.Organization!.Name, owed, charge.Describe(c), charge.DueOn, leftAt, c)), "/payments");
            sent++;
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return sent;
    }

    // "Athens Drama School: €180.00 for Year 1 – Acting (bundle), November 2026 was due on Thursday 5 November and is
    // still unpaid." A former student's: "Athens Drama School (you left on 1 Sept): …". Also the demo data's wording.
    // In the culture given (the student's, Greek step 6); English without one.
    public static string OverdueText(string school, decimal owed, string description, DateOnly dueOn, DateTime? leftAt, CultureInfo? culture = null)
    {
        CultureInfo c = culture ?? Languages.EnglishCulture;
        return DisplayNames.Truncate(ResourceText.Format<NotificationsText>("Notice.Pay.Overdue", c, From(school, leftAt, c), DisplayNames.Money(owed, c),
            description, DisplayNames.LongDate(dueOn, c)), TextLimits.Long);
    }

    // The school, and for a former student when they left: "Athens Drama School (you left on 1 Sept)".
    private static string From(string school, DateTime? leftAt, CultureInfo c) =>
        leftAt is DateTime left
            ? ResourceText.Format<NotificationsText>("Notice.Pay.Left", c, school, DisplayNames.DayMonth(left.ToSchoolTime(), c))
            : school;

    public async Task<RepriceResult> RepriceAsync(int organizationId, string? studentId)
    {
        DateOnly month = clock.SchoolToday().FirstOfMonth();
        var charges = await db.Charges.Include(c => c.Payments)
            .Where(c => c.OrganizationId == organizationId && c.Month == month && c.CancelledAt == null &&
                        (c.Kind == ChargeKind.Monthly || c.Kind == ChargeKind.Bundle) && !c.Payments.Any() &&
                        (studentId == null || c.StudentId == studentId))
            .ToListAsync();
        // Only current students' fees follow changes. A removed student's (B6) keep their amounts: with their places
        // and discounts gone, repricing would otherwise delete or raise what they owe.
        var students = (await db.Memberships.AsNoTracking().Approved(MembershipRole.Student)
            .Where(m => m.OrganizationId == organizationId).Select(m => m.UserId).ToListAsync()).ToHashSet();
        charges = charges.Where(c => students.Contains(c.StudentId)).ToList();

        var courses = await db.Courses.AsNoTracking().Where(c => c.OrganizationId == organizationId).ToDictionaryAsync(c => c.Id);
        var bundled = BundleCoverage(await EnrolmentsAsync(organizationId, studentId), await SettledCourseFeesAsync(organizationId, studentId, month), out var waiting);
        var discounts = await DiscountsAsync(organizationId, studentId);

        int updated = 0, removed = 0;
        foreach (Charge charge in charges)
        {
            decimal price = CurrentPrice(charge, bundled, courses);
            if (price <= 0)
            {
                db.Charges.Remove(charge);
                removed++;
                continue;
            }

            var (discount, note) = ApplyDiscounts(price, Applicable(discounts, charge.StudentId, charge.CourseId, charge.BundleId));
            if (charge.BaseAmount != price || charge.DiscountAmount != discount)
            {
                charge.BaseAmount = price;
                charge.DiscountAmount = discount;
                charge.DiscountNote = note;
                charge.Amount = price - discount;
                updated++;
            }
        }
        await db.SaveChangesAsync();

        // Then make what's due now in their place (a bundle fee for the course fees just removed, or the other way round).
        int added = await EnsureChargesAsync(organizationId, studentId);
        var waitingNames = await db.Users.Where(u => waiting.Contains(u.Id)).OrderBy(u => u.FirstName).Select(u => u.FirstName + " " + u.LastName).ToListAsync();
        return new RepriceResult(updated, removed, added, waitingNames);
    }

    // What a monthly fee should be now, or 0 if it shouldn't exist any more. A bundle fee while the student takes the
    // whole priced bundle; a course fee while the course is priced monthly and not covered by such a bundle (a bundle
    // price set later replaces the course fees already made, rather than adding to them).
    private static decimal CurrentPrice(
        Charge charge, Dictionary<(string StudentId, int CourseId), Bundle> bundled, Dictionary<int, Course> courses)
    {
        if (charge.Kind == ChargeKind.Bundle)
        {
            Bundle? bundle = bundled.FirstOrDefault(b => b.Key.StudentId == charge.StudentId && b.Value.Id == charge.BundleId).Value;
            return bundle?.MonthlyPrice ?? 0;
        }

        int courseId = charge.CourseId!.Value;
        bool coveredByBundle = bundled.ContainsKey((charge.StudentId, courseId));
        return !coveredByBundle && courses.GetValueOrDefault(courseId) is { Pricing: CoursePricing.Monthly } course ? course.Price : 0;
    }

    public async Task<Books> GetBooksAsync(int organizationId, BooksFilter filter, string? search)
    {
        await EnsureChargesAsync(organizationId);
        DateOnly today = clock.SchoolToday();
        DateOnly month = today.FirstOfMonth();

        // All in memory: SQLite (the tests) can't sum or compare decimals, and one organisation's books are small.
        var charges = await db.Charges.AsNoTracking().Include(c => c.Payments).Include(c => c.Student)
            .Where(c => c.OrganizationId == organizationId).ToListAsync();
        var students = await db.Memberships.AsNoTracking().Include(m => m.User)
            .Approved(MembershipRole.Student).Where(m => m.OrganizationId == organizationId)
            .Select(m => m.User!).ToListAsync();
        var discounted = (await db.StudentDiscounts.Where(d => d.OrganizationId == organizationId).Select(d => d.StudentId).ToListAsync()).ToHashSet();

        var matching = charges.Where(c => filter switch
            {
                BooksFilter.Open => c.Balance > 0,
                BooksFilter.Overdue => c.IsOverdue(today),
                BooksFilter.Paid => c.IsPaid || c.CancelledAt != null,
                _ => true,
            })
            .Where(c => string.IsNullOrWhiteSpace(search) || Finds(c.Student!, search) || Finds(c, search))
            .ToList();
        // Open and overdue lists: overdue first, then the soonest due. Paid and all: the latest first.
        bool latestFirst = filter is BooksFilter.Paid or BooksFilter.All;
        matching = matching
            .OrderBy(c => latestFirst || c.IsOverdue(today) ? 0 : 1)
            .ThenBy(c => latestFirst ? -c.DueOn.DayNumber : c.DueOn.DayNumber)
            .ThenBy(c => c.Student!.LastName).ThenBy(c => c.Student!.FirstName)
            .ToList();

        var people = SummariseStudents(students.Concat(charges.Select(c => c.Student!)).DistinctBy(s => s.Id)
            .Where(s => string.IsNullOrWhiteSpace(search) || Finds(s, search)), charges, discounted, today);

        return new Books(matching, people,
            charges.Where(c => c.IsOverdue(today)).Sum(c => c.Balance),
            charges.Where(c => c.Balance > 0 && !c.IsOverdue(today) && c.DueOn <= today.AddDays(PaymentDefaults.DueSoonDays)).Sum(c => c.Balance),
            charges.SelectMany(c => c.Payments).Where(p => p.PaidOn >= month).Sum(p => p.Amount),
            today, charges.Count(c => c.IsOverdue(today)));
    }

    // A student by name or email: the desk often has only the email from a bank transfer (QA, B18). Both through
    // TextMatch, so case and accents are ignored as for names.
    private static bool Finds(ApplicationUser student, string search) =>
        TextMatch.Contains(student.FullName, search) || TextMatch.Contains(student.Email, search);

    // A charge by its words in either language, whichever the admin reads: "December" and "Δεκέμβριος" both find
    // December's fees, and a course's or one-off charge's own words (the same in both) find it too (Greek step 5).
    private static bool Finds(Charge charge, string search) =>
        TextMatch.Contains(charge.Describe(Languages.EnglishCulture), search) || TextMatch.Contains(charge.Describe(Languages.GreekCulture), search);

    // Each student's totals for the books, the most overdue first.
    private static List<BooksStudent> SummariseStudents(
        IEnumerable<ApplicationUser> students, List<Charge> charges, HashSet<string> discounted, DateOnly today)
    {
        var byStudent = charges.ToLookup(c => c.StudentId);
        return students
            .Select(s =>
            {
                var theirs = byStudent[s.Id].ToList();
                return new BooksStudent(s,
                    Owed: theirs.Sum(c => c.Balance),
                    Overdue: theirs.Where(c => c.IsOverdue(today)).Sum(c => c.Balance),
                    NextDue: theirs.Where(c => c.Balance > 0).Select(c => (DateOnly?)c.DueOn).Min(),
                    HasDiscount: discounted.Contains(s.Id));
            })
            .OrderByDescending(s => s.Overdue).ThenByDescending(s => s.Owed)
            .ThenBy(s => s.Student.LastName).ThenBy(s => s.Student.FirstName)
            .ToList();
    }

    public async Task<Statement?> GetStatementAsync(int organizationId, string studentId)
    {
        ApplicationUser? student = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == studentId);
        // A student here now or before (so a former student with nothing owed can still be charged), or anyone with
        // charges here.
        bool known = (await StudentStandingAsync(organizationId, studentId)).Chargeable
                     || await db.Charges.AnyAsync(c => c.StudentId == studentId && c.OrganizationId == organizationId);
        if (student == null || !known)
        {
            return null;
        }

        await EnsureChargesAsync(organizationId, studentId);
        return await StatementAsync(organizationId, student);
    }

    public async Task<List<Statement>> GetMineAsync(string studentId)
    {
        ApplicationUser student = await db.Users.AsNoTracking().FirstAsync(u => u.Id == studentId);
        var organizationIds = await db.Memberships.Live()
            .Where(m => m.UserId == studentId && m.Role == MembershipRole.Student)
            .Select(m => m.OrganizationId)
            .Union(db.Charges.Where(c => c.StudentId == studentId).Select(c => c.OrganizationId))
            .ToListAsync();

        var result = new List<Statement>();
        foreach (int organizationId in organizationIds)
        {
            await EnsureChargesAsync(organizationId, studentId);
            result.Add(await StatementAsync(organizationId, student));
        }
        return result.OrderByDescending(s => s.Overdue).ThenBy(s => s.Organization.Name).ToList();
    }

    public async Task<ServiceResult> RecordPaymentAsync(int organizationId, int chargeId, PaymentInput input, string recordedById)
    {
        Charge? charge = await db.Charges.Include(c => c.Payments).Include(c => c.Student)
            .FirstOrDefaultAsync(c => c.Id == chargeId && c.OrganizationId == organizationId);
        if (charge == null)
        {
            return ChargeNotFound;
        }
        if (charge.CancelledAt != null)
        {
            return ServiceResult.Fail(T["Pay.Waived"]);
        }
        if (input.Amount <= 0)
        {
            return ServiceResult.Fail(T["Pay.EnterAmount"], nameof(PaymentInput.Amount));
        }
        if (charge.Balance == 0)
        {
            return ServiceResult.Fail(T["Pay.AlreadyPaid", charge.Describe(Culture)]);
        }
        if (input.Amount > charge.Balance)
        {
            return ServiceResult.Fail(T["Pay.TooMuch", DisplayNames.Money(charge.Balance, Culture), charge.Describe(Culture)], nameof(PaymentInput.Amount));
        }
        if (input.PaidOn > clock.SchoolToday())
        {
            return ServiceResult.Fail(T["Pay.Future"], nameof(PaymentInput.PaidOn));
        }
        if (input.Method == PaymentMethod.Online)
        {
            return ServiceResult.Fail(T["Pay.DeskMethod"], nameof(PaymentInput.Method));
        }

        charge.Payments.Add(new Payment
        {
            OrganizationId = organizationId, Amount = Math.Round(input.Amount, 2), PaidOn = input.PaidOn, Method = input.Method,
            Reference = string.IsNullOrWhiteSpace(input.Reference) ? null : input.Reference.Trim(),
            RecordedById = recordedById, RecordedAt = clock.GetUtcNow().UtcDateTime,
        });
        bool settled = charge.Balance == 0;
        string school = await OrganizationNameAsync(organizationId);
        decimal left = charge.Balance;
        await notifications.AddAsync([charge.StudentId], organizationId, NotificationKind.PaymentReceived,
            Wording.Of(c => settled
                ? ResourceText.Format<NotificationsText>("Notice.Pay.ReceivedFull", c, school, DisplayNames.Money(input.Amount, c), charge.Describe(c))
                : ResourceText.Format<NotificationsText>("Notice.Pay.ReceivedPart", c, school, DisplayNames.Money(input.Amount, c), charge.Describe(c),
                    DisplayNames.Money(left, c))),
            "/payments");
        await db.SaveChangesAsync();
        return ServiceResult.Ok(T["Pay.Recorded", DisplayNames.Money(input.Amount, Culture), charge.Student!.FullName, charge.Describe(Culture)] +
            (settled ? T["Pay.PaidInFull"] : T["Pay.StillToPay", DisplayNames.Money(charge.Balance, Culture)]));
    }

    public async Task<ServiceResult> DeletePaymentAsync(int organizationId, int paymentId)
    {
        Payment? payment = await db.Payments.Include(p => p.Charge)
            .FirstOrDefaultAsync(p => p.Id == paymentId && p.OrganizationId == organizationId);
        if (payment == null)
        {
            return ServiceResult.Fail(T["Pay.AlreadyRemoved"]);
        }

        db.Payments.Remove(payment);
        // The student was told when it was recorded, so they're told it's gone (QA, P14).
        string school = await OrganizationNameAsync(organizationId);
        await notifications.AddAsync([payment.Charge!.StudentId], organizationId, NotificationKind.PaymentRemoved,
            Wording.Of(c => ResourceText.Format<NotificationsText>("Notice.Pay.Removed", c, school, DisplayNames.Money(payment.Amount, c),
                DisplayNames.ShortDate(payment.PaidOn, c), payment.Charge.Describe(c))), "/payments");
        await db.SaveChangesAsync();
        return ServiceResult.Ok(T["Pay.Removed", DisplayNames.Money(payment.Amount, Culture), payment.Charge!.Describe(Culture)]);
    }

    // A current student, or a former one: anyone ever removed as a student here, whatever has happened since (asked to
    // join again, turned down), with no time limit (B6, the owner's decisions): a late charge for something from their
    // time here still has to be possible. Never someone who was never a student here (a first request pending or
    // turned down, a removed teacher, another school's). A former student's bell says when they left, so the charge
    // isn't read as a sign they're still enrolled.
    public async Task<ServiceResult> AddChargeAsync(int organizationId, string studentId, ChargeInput input)
    {
        ApplicationUser? student = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == studentId);
        StudentStanding standing = await StudentStandingAsync(organizationId, studentId);
        if (student == null || !standing.Chargeable)
        {
            return ServiceResult.Fail(T["NotAStudent"]);
        }
        if (input.Amount is <= 0 or > PaymentDefaults.MaxPrice)
        {
            return ServiceResult.Fail(AmountRange(), nameof(ChargeInput.Amount));
        }

        var charge = new Charge
        {
            OrganizationId = organizationId, StudentId = studentId, Kind = ChargeKind.Other, Description = input.Description.Trim(),
            BaseAmount = Math.Round(input.Amount, 2), Amount = Math.Round(input.Amount, 2), DueOn = input.DueOn,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
        };
        if (charge.DueOn < clock.SchoolToday())
        {
            // Added already overdue: the notice below gives its due date, so no overdue notice follows it.
            charge.OverdueNoticeSentAt = charge.CreatedAt;
        }
        db.Charges.Add(charge);
        string school = await OrganizationNameAsync(organizationId);
        DateTime? leftAt = standing.Current ? null : standing.LeftAt;
        await notifications.AddAsync([studentId], organizationId, NotificationKind.NewCharge,
            Wording.Of(c => ResourceText.Format<NotificationsText>("Notice.Pay.NewCharge", c, From(school, leftAt, c), charge.Describe(c),
                DisplayNames.Money(charge.Amount, c), DisplayNames.LongDate(charge.DueOn, c))), "/payments");
        await db.SaveChangesAsync();
        return ServiceResult.Ok(T["Charge.Added", charge.Describe(Culture), DisplayNames.Money(charge.Amount, Culture), student.FullName], charge.Id);
    }

    // Where a person stands as a student here: a current one (approved now), and when they were last removed as one
    // (kept on the row whatever happened since: asked again, turned down, approved again). Only this organisation's row.
    private async Task<StudentStanding> StudentStandingAsync(int organizationId, string studentId) =>
        new(await db.Memberships.HasApprovedAsync(studentId, organizationId, MembershipRole.Student),
            await db.Memberships
                .Where(m => m.UserId == studentId && m.OrganizationId == organizationId && m.Role == MembershipRole.Student)
                .MaxAsync(m => m.RemovedAt));

    private record StudentStanding(bool Current, DateTime? LeftAt)
    {
        public bool Chargeable => Current || LeftAt != null;
    }

    public async Task<ServiceResult> UpdateChargeAsync(int organizationId, int chargeId, decimal amount, DateOnly dueOn)
    {
        Charge? charge = await db.Charges.Include(c => c.Payments)
            .FirstOrDefaultAsync(c => c.Id == chargeId && c.OrganizationId == organizationId);
        if (charge == null)
        {
            return ChargeNotFound;
        }
        if (charge.CancelledAt != null)
        {
            return ServiceResult.Fail(T["Charge.WaivedNoChange"]);
        }
        if (amount > PaymentDefaults.MaxPrice)
        {
            // Its own message: "can't be less than what's paid" would be wrong for an amount that's too high.
            return ServiceResult.Fail(AmountRange(), nameof(ChargeInput.Amount));
        }
        if (amount < charge.Paid || amount <= 0)
        {
            return ServiceResult.Fail(charge.Paid > 0
                ? T["Charge.BelowPaid", DisplayNames.Money(charge.Paid, Culture)]
                : T["Charge.AboveZero"], nameof(ChargeInput.Amount));
        }

        bool dueChanged = charge.DueOn != dueOn;
        charge.Amount = Math.Round(amount, 2);
        charge.DueOn = dueOn;
        if (dueChanged)
        {
            // A new due date earns a new reminder, and a new overdue notice if it passes unpaid. One already passed
            // counts as told, as for a charge added overdue: the student isn't emailed about a date the office moved
            // into the past.
            charge.ReminderSentAt = null;
            charge.OverdueNoticeSentAt = dueOn < clock.SchoolToday() ? clock.GetUtcNow().UtcDateTime : null;
        }
        await db.SaveChangesAsync();
        return ServiceResult.Ok(T["Charge.Saved", charge.Describe(Culture), DisplayNames.Money(charge.Amount, Culture), DisplayNames.LongDate(charge.DueOn, Culture)]);
    }

    public async Task<ServiceResult> WaiveChargeAsync(int organizationId, int chargeId, string reason)
    {
        Charge? charge = await db.Charges.Include(c => c.Payments)
            .FirstOrDefaultAsync(c => c.Id == chargeId && c.OrganizationId == organizationId);
        if (charge == null)
        {
            return ChargeNotFound;
        }
        if (charge.CancelledAt != null)
        {
            return ServiceResult.Fail(T["Charge.AlreadyWaived"]);
        }
        if (charge.Balance == 0)
        {
            return ServiceResult.Fail(T["Charge.NothingToWaive"]);
        }

        decimal waived = charge.Balance;
        charge.CancelledAt = clock.GetUtcNow().UtcDateTime;
        charge.CancelReason = reason.Trim();
        string school = await OrganizationNameAsync(organizationId);
        await notifications.AddAsync([charge.StudentId], organizationId, NotificationKind.ChargeWaived,
            Wording.Of(c => ResourceText.Format<NotificationsText>("Notice.Pay.Waived", c, school, DisplayNames.Money(waived, c), charge.Describe(c))),
            "/payments");
        await db.SaveChangesAsync();
        return ServiceResult.Ok(T["Charge.Waived", DisplayNames.Money(waived, Culture), charge.Describe(Culture)]);
    }

    public Task<Charge?> FindChargeAsync(int organizationId, int chargeId) =>
        db.Charges.AsNoTracking().Include(c => c.Payments).Include(c => c.Student)
            .FirstOrDefaultAsync(c => c.Id == chargeId && c.OrganizationId == organizationId);

    // ---- Working out amounts ----

    // Each discount takes its percentage off what's left after the ones before it, e.g. 25% then 10% is 32.5% off.
    public static (decimal Discount, string? Note) ApplyDiscounts(decimal baseAmount, IEnumerable<StudentDiscount> discounts)
    {
        decimal amount = baseAmount;
        var notes = new List<string>();
        foreach (StudentDiscount discount in discounts.OrderBy(d => d.Id))
        {
            decimal cut = Math.Round(amount * discount.EffectivePercent / 100, 2, MidpointRounding.AwayFromZero);
            amount -= cut;
            // Stored (Charge.DiscountNote) and read by everyone: "12.5%", never the culture of whoever opened the page.
            notes.Add(FormattableString.Invariant($"{discount.Label()} {discount.EffectivePercent:0.##}%"));
        }
        return (baseAmount - amount, notes.Count == 0 ? null : string.Join(", ", notes));
    }

    // Discounts on everything apply to every fee; one on a course or bundle only to that course's or bundle's.
    public static IEnumerable<StudentDiscount> Applicable(IEnumerable<StudentDiscount> discounts, string studentId, int? courseId, int? bundleId) =>
        discounts.Where(d => d.StudentId == studentId &&
                             ((d.CourseId == null && d.BundleId == null) || (d.CourseId != null && d.CourseId == courseId) ||
                              (d.BundleId != null && d.BundleId == bundleId)));

    private static Charge NewCharge(
        int organizationId, string studentId, ChargeKind kind, string key, int? courseId, int? bundleId, DateOnly month,
        string itemName, int? classes, decimal baseAmount, IEnumerable<StudentDiscount> discounts, DateOnly dueOn, DateTime now)
    {
        var (discount, note) = ApplyDiscounts(baseAmount, Applicable(discounts, studentId, courseId, bundleId));
        return new Charge
        {
            OrganizationId = organizationId, StudentId = studentId, Kind = kind, Key = key, CourseId = courseId, BundleId = bundleId,
            // The words ("Acting I, December 2026") are made when shown, in the reader's language (ChargeText).
            Month = month, ItemName = itemName, Classes = classes, BaseAmount = baseAmount, DiscountAmount = discount,
            DiscountNote = note, Amount = baseAmount - discount, DueOn = dueOn, CreatedAt = now,
        };
    }

    // Due on the organisation's day of the given month; if that's passed already, a week from today.
    private static DateOnly Due(DateOnly month, PaymentSettings settings, DateOnly today)
    {
        DateOnly due = month.Day(settings.DueDay);
        return due >= today ? due : today.AddDays(PaymentDefaults.LateChargeDays);
    }

    // The courses each student takes through a priced bundle, with that bundle. The bundle price applies only to a
    // student who takes every course of the bundle through it; someone taking part of it pays those courses' own
    // prices (QA, P2). A student who already paid (or was let off) a course fee of the bundle this month keeps this
    // month's course fees, and the bundle price starts next month: never both for the same course (QA, P11).
    private static Dictionary<(string StudentId, int CourseId), Bundle> BundleCoverage(
        IEnumerable<Enrolment> enrolments, IReadOnlySet<(string StudentId, int CourseId)> settled, out HashSet<string> waiting)
    {
        var result = new Dictionary<(string StudentId, int CourseId), Bundle>();
        waiting = [];
        foreach (var group in enrolments.Where(e => e.Bundle?.MonthlyPrice > 0).GroupBy(e => (e.StudentId, e.BundleId)))
        {
            Bundle bundle = group.First().Bundle!;
            var taken = group.Select(e => e.CourseId).ToHashSet();
            if (bundle.Courses.Count == 0 || !bundle.Courses.All(l => taken.Contains(l.CourseId)))
            {
                continue;
            }
            if (group.Any(e => settled.Contains((e.StudentId, e.CourseId))))
            {
                waiting.Add(group.Key.StudentId);
                continue;
            }
            foreach (Enrolment enrolment in group)
            {
                result[(enrolment.StudentId, enrolment.CourseId)] = bundle;
            }
        }
        return result;
    }

    // This month's course fees that are paid, part paid or waived: they stay as they are.
    private async Task<HashSet<(string StudentId, int CourseId)>> SettledCourseFeesAsync(int organizationId, string? studentId, DateOnly month) =>
        (await db.Charges.Where(c => c.OrganizationId == organizationId && c.Month == month && c.Kind == ChargeKind.Monthly &&
                                     (c.CancelledAt != null || c.Payments.Any()) && (studentId == null || c.StudentId == studentId))
            .Select(c => new { c.StudentId, CourseId = c.CourseId!.Value }).ToListAsync())
        .Select(c => (c.StudentId, c.CourseId)).ToHashSet();

    private Task<List<Enrolment>> EnrolmentsAsync(int organizationId, string? studentId) =>
        db.Enrolments.AsNoTracking().Include(e => e.Course).Include(e => e.Group).Include(e => e.Bundle).ThenInclude(b => b!.Courses)
            .Where(e => e.OrganizationId == organizationId && (studentId == null || e.StudentId == studentId))
            .ToListAsync();

    private async Task<string> OrganizationNameAsync(int organizationId) =>
        await db.Organizations.Where(o => o.Id == organizationId).Select(o => o.Name).FirstAsync();

    private async Task<Statement> StatementAsync(int organizationId, ApplicationUser student)
    {
        DateOnly today = clock.SchoolToday();
        DateOnly month = today.FirstOfMonth();
        PaymentSettings settings = await db.PaymentSettings.ForOrganizationAsync(organizationId);
        Organization organization = await db.Organizations.AsNoTracking().FirstAsync(o => o.Id == organizationId);
        var charges = await db.Charges.AsNoTracking().Include(c => c.Payments).ThenInclude(p => p.RecordedBy)
            .Where(c => c.OrganizationId == organizationId && c.StudentId == student.Id).ToListAsync();
        var enrolments = await EnrolmentsAsync(organizationId, student.Id);
        var discounts = await db.StudentDiscounts.AsNoTracking().Include(d => d.Discount).Include(d => d.Course).Include(d => d.Bundle)
            .Where(d => d.OrganizationId == organizationId && d.StudentId == student.Id).OrderBy(d => d.Id).ToListAsync();

        var bundled = BundleCoverage(enrolments, await SettledCourseFeesAsync(organizationId, student.Id, month), out _)
            .ToDictionary(b => b.Key.CourseId, b => b.Value);
        var soFar = await ClassesSoFarAsync(organizationId, student.Id, settings, discounts, bundled, month, today);

        var ordered = charges
            .OrderBy(c => c.Balance > 0 ? 0 : 1)
            .ThenBy(c => c.Balance > 0 ? c.DueOn.DayNumber : -c.DueOn.DayNumber)
            // Then by what it's for, as stored (never as worded: the order mustn't depend on the reader's language).
            .ThenBy(c => c.Month).ThenBy(c => c.ItemName ?? c.Description, StringComparer.Ordinal).ThenBy(c => c.Id).ToList();
        StudentStanding standing = await StudentStandingAsync(organizationId, student.Id);
        return new Statement(organization, student, ordered, discounts, enrolments.OrderBy(e => e.Course!.Name).ToList(), bundled, soFar, today,
            standing.Current, standing.Chargeable);
    }

    // This month's check-ins up to today, priced as they will be billed next month, per course. Courses covered by a
    // priced bundle are paid through the bundle.
    private async Task<List<ClassesSoFar>> ClassesSoFarAsync(int organizationId, string studentId, PaymentSettings settings,
        List<StudentDiscount> discounts, Dictionary<int, Bundle> bundled, DateOnly month, DateOnly today)
    {
        var perClassCourses = await db.Courses.PerClassAsync(organizationId);
        var bookings = await db.Bookings.AsNoTracking().Include(b => b.Session)
            .Where(b => b.OrganizationId == organizationId && b.StudentId == studentId && b.Date >= month && b.Date <= today &&
                        b.ChargeId == null)
            .ToListAsync();
        var settled = await SettledAtRemovalAsync(organizationId, studentId);
        return bookings
            .Where(b => perClassCourses.ContainsKey(b.CourseId) && BookingService.Billable(b, settings) && !bundled.ContainsKey(b.CourseId) &&
                        !Settled(settled, b))
            .GroupBy(b => b.CourseId)
            .Select(g =>
            {
                Course course = perClassCourses[g.Key];
                decimal amount = course.Price * g.Count();
                var (discount, _) = ApplyDiscounts(amount, Applicable(discounts, studentId, course.Id, null));
                return new ClassesSoFar(course, g.Count(), amount - discount);
            })
            .Where(c => c.Amount > 0)
            .OrderBy(c => c.Course.Name).ToList();
    }

    private Task<List<StudentDiscount>> DiscountsAsync(int organizationId, string? studentId) =>
        db.StudentDiscounts.AsNoTracking().Include(d => d.Discount)
            .Where(d => d.OrganizationId == organizationId && (studentId == null || d.StudentId == studentId)).ToListAsync();

    private ServiceResult ChargeNotFound => ServiceResult.Fail(T["Charge.Gone"]);

    // The admin's own language (the request's), for the money and charges in an answer to them.
    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    // "Enter an amount between €0.01 and €10,000.00." / "… από 0,01 € έως 10.000,00 €."
    private string AmountRange() =>
        T["Charge.AmountRange", DisplayNames.Money(0.01m, Culture), DisplayNames.Money(PaymentDefaults.MaxPrice, Culture)];
}
