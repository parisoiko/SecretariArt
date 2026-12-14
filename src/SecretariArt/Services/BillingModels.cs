using SecretariArt.Models;

namespace SecretariArt.Services;

// The records BillingService takes and returns.

public record PaymentInput(decimal Amount, DateOnly PaidOn, PaymentMethod Method, string? Reference);

public record ChargeInput(string Description, decimal Amount, DateOnly DueOn);

// Classes checked in to this month, not billed yet: shown as "so far" until the month is billed.
public record ClassesSoFar(Course Course, int Classes, decimal Amount);

// One student's account at one organisation. Current: they are a student there now. A removed student's account
// stays (what they still owe), but they have no enrolments left to change. Chargeable: a one-off charge can be added
// (a current or former student, as BillingService.AddChargeAsync decides).
public record Statement(
    Organization Organization, ApplicationUser Student, IReadOnlyList<Charge> Charges, IReadOnlyList<StudentDiscount> Discounts,
    IReadOnlyList<Enrolment> Enrolments,
    IReadOnlyDictionary<int, Bundle> Bundled, IReadOnlyList<ClassesSoFar> SoFar, DateOnly Today, bool Current, bool Chargeable)
{
    public decimal Owed => Charges.Sum(c => c.Balance);
    public decimal Overdue => Charges.Where(c => c.IsOverdue(Today)).Sum(c => c.Balance);
}

// What a price or discount change did to this month's unpaid fees.
public record RepriceResult(int Updated, int Removed, int Added, IReadOnlyList<string> WaitingForBundle)
{
    // " This month's unpaid fees were brought up to date: 2 changed, 3 removed, 1 added." or nothing; in the culture
    // given (the admin's), English without one.
    public string Describe(System.Globalization.CultureInfo? culture = null)
    {
        var c = culture ?? Languages.EnglishCulture;
        var parts = new[] { (Updated, "Reprice.Changed"), (Removed, "Reprice.Removed"), (Added, "Reprice.Added") }
            .Where(p => p.Item1 > 0).Select(p => Resources.ResourceText.Plural<Resources.PaymentsText>(p.Item2, p.Item1, c)).ToList();
        string waiting = WaitingForBundle.Count == 0 ? "" :
            Resources.ResourceText.Format<Resources.PaymentsText>(WaitingForBundle.Count == 1 ? "Reprice.Waiting.One" : "Reprice.Waiting.Other", c,
                string.Join(", ", WaitingForBundle));
        return (parts.Count == 0 ? "" : Resources.ResourceText.Format<Resources.PaymentsText>("Reprice.Updated", c, string.Join(", ", parts))) + waiting;
    }
}

public enum BooksFilter { Open, Overdue, Paid, All }

public record BooksStudent(ApplicationUser Student, decimal Owed, decimal Overdue, DateOnly? NextDue, bool HasDiscount);

// The organisation's books for one view: the charges that match, and the totals that always show.
public record Books(
    IReadOnlyList<Charge> Charges, IReadOnlyList<BooksStudent> Students, decimal Overdue, decimal DueSoon,
    decimal CollectedThisMonth, DateOnly Today, int OverdueCount);

// Each charge billing makes has a key that is unique per organisation (a database index), so making charges twice
// (two requests at once, the hourly run) can't bill twice. These formats are stored: don't change them.
public static class ChargeKeys
{
    public static string Bundle(int bundleId, string studentId, DateOnly month) => FormattableString.Invariant($"B:{bundleId}:{studentId}:{month:yyyy-MM}");

    public static string Monthly(int courseId, string studentId, DateOnly month) => FormattableString.Invariant($"M:{courseId}:{studentId}:{month:yyyy-MM}");

    public static string PerClass(int courseId, string studentId, DateOnly month) => FormattableString.Invariant($"P:{courseId}:{studentId}:{month:yyyy-MM}");

    // B6: the classes a removed student attended, billed at the removal. Its own format, so the month's usual key
    // stays free for classes after a return; named by the first check-in it bills.
    public static string PerClassAtRemoval(int courseId, string studentId, DateOnly month, int firstBookingId) =>
        FormattableString.Invariant($"PR:{courseId}:{studentId}:{month:yyyy-MM}:{firstBookingId}");
}
