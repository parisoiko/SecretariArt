using System.Text.RegularExpressions;

namespace SecretariArt.ViewModels;

// Validation wording and patterns shared by several forms (milestone 8: every message a person can reach is ours, not
// .NET's). Every [Required], [StringLength], [Range] and [EmailAddress] on a view model gives an ErrorMessage, and
// PlainWordingTests fails if one doesn't. The framework's own wording ("The field X must be a string with a minimum
// length of…", "is not a valid e-mail address") never shows.
public static partial class Messages
{
    public const string InvalidEmail = "Enter a valid email address, e.g. name@example.com.";

    // 7 to 20 digits, with spaces, brackets, dashes and a leading + allowed.
    public const string PhonePattern = @"^\+?[0-9][0-9 ()\-]{6,19}$";
    public const string InvalidPhone = "Enter a phone number with 7 to 20 digits, e.g. +30 690 123 4567.";

    // For [StringLength]: the attribute fills in {1} (the most) and {2} (the fewest).
    public const string UpTo = "Use up to {1} characters.";
    public const string Between = "Use between {2} and {1} characters.";

    public const string PasswordsDontMatch = "The passwords don't match.";

    public const string ChooseAnOption = "Choose one of the options.";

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
            _ when type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) => "Enter a whole number.",
            _ when type == typeof(decimal) || type == typeof(double) || type == typeof(float) => "Enter a number.",
            _ when type == typeof(DateOnly) || type == typeof(DateTime) || type == typeof(DateTimeOffset) => "Enter a date.",
            _ when type == typeof(TimeOnly) || type == typeof(TimeSpan) => "Enter a time.",
            { IsEnum: true } => ChooseAnOption,
            _ => "Check what you typed here.",
        };
    }

    // Blazor's own messages for a value it couldn't read (form mapping on a post; InputNumber, InputDate and InputSelect
    // when interactive).
    public static bool IsUnreadable(string message) => Unreadables().IsMatch(message);

    // InputDate says "must be a date", "a time", "a date and time" or "a year and month", by its Type.
    [GeneratedRegex(@"^The value '.*' is not valid for '.*'\.$|^The .+ field (must be a (number|date|time|date and time|year and month)|is not valid)\.$", RegexOptions.Singleline)]
    private static partial Regex Unreadables();
}

// On a view model property whose form control is a select of options, though the value is a number (an id): a value
// that can't be read is then "Choose one of the options.", as for a day, not "Enter a whole number." (Messages.Unreadable).
[AttributeUsage(AttributeTargets.Property)]
public sealed class ChoiceAttribute : Attribute;
