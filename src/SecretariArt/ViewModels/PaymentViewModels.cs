using System.ComponentModel.DataAnnotations;
using System.Globalization;
using SecretariArt.Extensions;
using SecretariArt.Models;
using SecretariArt.Resources;
using SecretariArt.Services;

namespace SecretariArt.ViewModels;

// A one-off charge on a student's page (Components/Pages/Admin/PaymentsStudent.razor). The amount is text, read with
// MoneyText; the service checks it's between €0.01 and the most a price can be.
public class ChargeFormViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.SayChargeFor))]
    [StringLength(200, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo))]
    public string Description { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterAmount))]
    public string Amount { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterDueDate))]
    public DateOnly? DueOn { get; set; }
}

// Giving a student a discount: a named one, or "custom" with Percent (text, read with MoneyText) and Reason.
public class GiveDiscountViewModel : IValidatableObject
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseDiscount))]
    public string Kind { get; set; } = "";

    public string? Percent { get; set; }

    [StringLength(StudentDiscount.ReasonMaxLength, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo))]
    public string? Reason { get; set; }

    // "all", "course-5" or "bundle-3".
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseAppliesTo))]
    public string Scope { get; set; } = "all";

    // Also read unvalidated (a post the page no longer has a form for), where Scope can come back empty (null).
    public StudentDiscountInput ToInput(decimal? percent) => new(
        int.TryParse(Kind, out int id) ? id : null,
        Kind == "custom" ? percent : null,
        Kind == "custom" ? Reason : null,
        Scope?.StartsWith("course-") == true && int.TryParse(Scope["course-".Length..], out int course) ? course : null,
        Scope?.StartsWith("bundle-") == true && int.TryParse(Scope["bundle-".Length..], out int bundle) ? bundle : null);

    // A scope that is none of the three ("course-abc", only from a crafted post) is refused under the choice, rather than
    // read as no course and no bundle, which would give the discount on everything (review, milestone 8).
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        bool readable = Scope == "all"
            || (Scope.StartsWith("course-") && int.TryParse(Scope["course-".Length..], out _))
            || (Scope.StartsWith("bundle-") && int.TryParse(Scope["bundle-".Length..], out _));
        if (!readable)
        {
            yield return new ValidationResult(Messages.ChooseAnOption, [nameof(Scope)]);
        }
    }
}

// The Prices form (Components/Pages/Admin/PaymentsPrices.razor): one row per course and bundle, posted as
// Input.Courses[0].Price and so on. Amounts are kept as typed and read with MoneyText when saving, so a refused form
// shows back exactly what was typed, even what isn't an amount at all (QA, P13).
public class PricesViewModel
{
    // A list with no rows posted binds to null, not empty (as for checkbox lists, step 10).
    public List<CoursePriceRow> Courses { get; set => field = value ?? []; } = [];
    public List<BundlePriceRow> Bundles { get; set => field = value ?? []; } = [];

    public static PricesViewModel From(PriceList prices, CultureInfo culture) => new()
    {
        Courses = prices.Courses.Select(c => new CoursePriceRow
        {
            Id = c.Id, Name = c.Name, Pricing = c.Pricing.ToString(), Price = c.Pricing == CoursePricing.NotSet ? null : MoneyText.Field(c.Price, culture: culture),
        }).ToList(),
        Bundles = prices.Bundles.Select(b => new BundlePriceRow
        {
            Id = b.Id, Name = b.Name, MonthlyPrice = MoneyText.Field(b.MonthlyPrice, culture: culture),
            CourseNames = string.Join(", ", b.Courses.Select(l => l.Course!.Name).Order()),
        }).ToList(),
    };
}

// Name (and a bundle's CourseNames) are for showing only: the form doesn't post them.
public class CoursePriceRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    // The way to pay as posted, a CoursePricing name, read by the page (as amounts are, with MoneyText): a value that
    // isn't one (only a crafted post sends it) is then refused under its row. Bound as the enum, it would fail
    // Blazor's form mapping, and a plain form gets no model at all.
    public string? Pricing { get; set; }
    public string? Price { get; set; }

    // The posted way to pay, or null when it isn't one of the names (a number, even a defined one, isn't a name).
    public CoursePricing? ReadPricing() =>
        !int.TryParse(Pricing, out _) && Enum.TryParse(Pricing, out CoursePricing pricing) && Enum.IsDefined(pricing) ? pricing : null;
}

public class BundlePriceRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string CourseNames { get; set; } = "";
    public string? MonthlyPrice { get; set; }
}

public class PaymentSettingsViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterDueDay))]
    [Range(1, 28, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.DueDayBetween))]
    [Display(Name = "Fees are due on day")]
    public int? DueDay { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterReminderDays))]
    [Range(0, 30, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.DaysBetween))]
    [Display(Name = "Remind students this many days before")]
    public int? ReminderDays { get; set; }

    [Display(Name = "Bill students who check in but don't come")]
    public bool BillNoShows { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterCancelHours))]
    [Range(0, 72, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.HoursBetween))]
    [Display(Name = "Free cancellation until this many hours before the class")]
    public int? CancelHours { get; set; }

    public static PaymentSettingsViewModel From(PaymentSettings settings) => new()
    {
        DueDay = settings.DueDay, ReminderDays = settings.ReminderDays, BillNoShows = settings.BillNoShows, CancelHours = settings.CancelHours,
    };

    public PaymentSettingsInput ToInput() => new(DueDay!.Value, ReminderDays!.Value, BillNoShows, CancelHours!.Value);
}

// A named discount (Siblings 10%). The percentage is text, read with MoneyText; the service checks it's 1 to 100.
public class DiscountFormViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.NameDiscount))]
    [StringLength(100, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo))]
    public string Name { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterPercentage))]
    public string Percent { get; set; } = "";
}

public static class PaymentDisplay
{
    // "Bank transfer" / "Τραπεζική μεταφορά" (PaymentsText, Method.{name}); English without a culture.
    public static string Display(this PaymentMethod method, CultureInfo? culture = null) =>
        ResourceText.Get<PaymentsText>($"Method.{(Enum.IsDefined(method) ? method : PaymentMethod.Cash)}", culture ?? Languages.EnglishCulture);

    // "Monthly fee" / "Μηνιαία δίδακτρα" (PaymentsText, Pricing.{name}); English without a culture.
    public static string Display(this CoursePricing pricing, CultureInfo? culture = null) =>
        ResourceText.Get<PaymentsText>($"Pricing.{(Enum.IsDefined(pricing) ? pricing : CoursePricing.NotSet)}", culture ?? Languages.EnglishCulture);

    public static readonly PaymentMethod[] DeskMethods = [PaymentMethod.Cash, PaymentMethod.Card, PaymentMethod.BankTransfer];

    // The words and colour for a charge's state; never colour alone.
    // In the culture given (a page passes its own); English without one.
    public static (string Text, string Css) State(Charge charge, DateOnly today, CultureInfo? culture = null)
    {
        CultureInfo c = culture ?? Languages.EnglishCulture;
        string due = DisplayNames.ShortDate(charge.DueOn, c);
        return charge.CancelledAt != null ? (ResourceText.Get<PaymentsText>("State.Waived", c), "status-waived")
            : charge.IsPaid ? (ResourceText.Get<PaymentsText>("State.Paid", c), "status-active")
            : charge.IsOverdue(today) ? (ResourceText.Format<PaymentsText>("State.OverdueSince", c, due), "status-rejected")
            : charge.Paid > 0 ? (ResourceText.Format<PaymentsText>("State.PartPaid", c, due), "status-pending")
            : (ResourceText.Format<PaymentsText>("State.Due", c, due), "status-pending");
    }
}
