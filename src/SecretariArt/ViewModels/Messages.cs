using System.Text.RegularExpressions;
using SecretariArt.Resources;

namespace SecretariArt.ViewModels;

// Validation wording shared by several forms (milestone 8: every message a person can reach is ours, not .NET's), in
// the page's language (Greek step 2). Every [Required], [StringLength], [Range] and [EmailAddress] on a view model gives
// its message, and PlainWordingTests fails if one doesn't. The framework's own wording ("The field X must be a string
// with a minimum length of…", "is not a valid e-mail address") never shows.
//
// Each message is a property reading Resources/ValidationText(.el).resx under its own name. An attribute names it
//     [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterCity))]
// and reads it each time it words a message, so it comes out in the language of the request being checked. (MVC's
// AddDataAnnotationsLocalization does this through IStringLocalizer, but only for MVC: Blazor's DataAnnotationsValidator
// calls the attributes directly, and an ErrorMessage constant would always be English.) A message with {1} and {2}
// (UpTo, Between) is filled in by the attribute, in the request's language too.
// Forms not translated yet (the admin pages, steps 4 and 5) still give their own English ErrorMessage.
public static partial class Messages
{
    private static string Text(string key) => ResourceText.Get<ValidationText>(key);

    public static string InvalidEmail => Text(nameof(InvalidEmail));

    // 7 to 20 digits, with spaces, brackets, dashes and a leading + allowed.
    public const string PhonePattern = @"^\+?[0-9][0-9 ()\-]{6,19}$";
    public static string InvalidPhone => Text(nameof(InvalidPhone));
    // An organisation's phone: a landline for the example.
    public static string InvalidContactPhone => Text(nameof(InvalidContactPhone));

    // For [StringLength]: the attribute fills in {1} (the most) and {2} (the fewest).
    public static string UpTo => Text(nameof(UpTo));
    public static string Between => Text(nameof(Between));

    public static string PasswordsDontMatch => Text(nameof(PasswordsDontMatch));

    public static string ChooseAnOption => Text(nameof(ChooseAnOption));

    // The account pages' own (Register, Sign in, password pages, My account, confirm, send the link again).
    public static string EnterFirstName => Text(nameof(EnterFirstName));
    public static string EnterLastName => Text(nameof(EnterLastName));
    public static string EnterEmail => Text(nameof(EnterEmail));
    public static string EnterPhone => Text(nameof(EnterPhone));
    public static string EnterPassword => Text(nameof(EnterPassword));
    public static string ChoosePassword => Text(nameof(ChoosePassword));
    public static string TypePasswordAgain => Text(nameof(TypePasswordAgain));
    public static string ChooseNewPassword => Text(nameof(ChooseNewPassword));
    public static string TypeNewPasswordAgain => Text(nameof(TypeNewPasswordAgain));
    public static string EnterCurrentPassword => Text(nameof(EnterCurrentPassword));
    public static string EnterAccountPassword => Text(nameof(EnterAccountPassword));
    // Reset password: the link's email and code travel as hidden fields, missing only when the link was cut short.
    public static string LinkIncomplete => Text(nameof(LinkIncomplete));

    // Register an organisation, and join one.
    public static string EnterOrganizationName => Text(nameof(EnterOrganizationName));
    public static string ChooseOrganizationType => Text(nameof(ChooseOrganizationType));
    public static string EnterCity => Text(nameof(EnterCity));
    public static string EnterContactEmail => Text(nameof(EnterContactEmail));
    public static string EnterInviteCode => Text(nameof(EnterInviteCode));
    public static string ChooseJoinRole => Text(nameof(ChooseJoinRole));

    // The same for a property: one marked [Choice] is a select whose values happen to be numbers (a group or room id),
    // so a crafted "xyz" there is an option that doesn't exist, not a number typed wrong (QA, W6).
    public static string Unreadable(System.Reflection.PropertyInfo property) =>
        Attribute.IsDefined(property, typeof(ChoiceAttribute)) ? ChooseAnOption : Unreadable(property.PropertyType);

    // A posted value the form couldn't read as its field's type ("1.5" for a whole number, a typed-over date). Blazor
    // writes "The value '1.5' is not valid for 'Capacity'." (or, in an interactive form, "The Capacity field must be a
    // number."); FieldMessages shows ours instead, by the field's type.
    public static string Unreadable(Type fieldType)
    {
        // A list by what it holds. Our lists are ticked boxes (days, courses by id): something there that isn't one
        // of them is an option that doesn't exist, whatever its type.
        if (fieldType != typeof(string) && fieldType.IsGenericType && fieldType.GetGenericArguments() is [Type element]
            && typeof(System.Collections.IEnumerable).IsAssignableFrom(fieldType))
        {
            Type held = Nullable.GetUnderlyingType(element) ?? element;
            return held.IsEnum || held.IsPrimitive ? ChooseAnOption : Unreadable(held);
        }
        Type type = Nullable.GetUnderlyingType(fieldType) ?? fieldType;
        return type switch
        {
            _ when type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) => Text("EnterWholeNumber"),
            _ when type == typeof(decimal) || type == typeof(double) || type == typeof(float) => Text("EnterNumber"),
            _ when type == typeof(DateOnly) || type == typeof(DateTime) || type == typeof(DateTimeOffset) => Text("EnterDate"),
            _ when type == typeof(TimeOnly) || type == typeof(TimeSpan) => Text("EnterTime"),
            { IsEnum: true } => ChooseAnOption,
            _ => Text("CheckWhatYouTyped"),
        };
    }

    // Blazor's own messages for a value it couldn't read (form mapping on a post; InputNumber, InputDate and InputSelect
    // when interactive). Always English: ASP.NET Core ships its messages in English only, whatever the page's language.
    public static bool IsUnreadable(string message) => Unreadables().IsMatch(message);

    // InputDate says "must be a date", "a time", "a date and time" or "a year and month", by its Type.
    [GeneratedRegex(@"^The value '.*' is not valid for '.*'\.$|^The .+ field (must be a (number|date|time|date and time|year and month)|is not valid)\.$", RegexOptions.Singleline)]
    private static partial Regex Unreadables();
}

// On a view model property whose form control is a select of options, though the value is a number (an id): a value
// that can't be read is then "Choose one of the options.", as for a day, not "Enter a whole number." (Messages.Unreadable).
[AttributeUsage(AttributeTargets.Property)]
public sealed class ChoiceAttribute : Attribute;
