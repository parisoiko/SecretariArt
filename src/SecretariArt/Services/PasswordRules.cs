using Microsoft.AspNetCore.Identity;

namespace SecretariArt.Services;

// The password rules, and the one sentence that says what a password still lacks (milestone 8, QA B15). Identity
// reports each failing rule as its own error, and the form's model used to stop at the length first; a new student would
// fix one rule, try again, and meet the next. Now the form checks every rule at once ([PasswordRules] on the view
// models) and lists only what's missing: "Your password needs at least 8 characters, a capital Latin letter (A–Z) and a number."
// The checks copy Identity's PasswordValidator exactly (ASCII letters and digits), so the form and Identity agree.
public static class PasswordRules
{
    // The rules themselves (Identity's defaults, except no symbol needed). AddSecretariArtIdentity applies them.
    public static void Apply(PasswordOptions options)
    {
        options.RequiredLength = 8;
        options.RequireDigit = true;
        options.RequireUppercase = true;
        options.RequireLowercase = true;
        options.RequireNonAlphanumeric = false;
        options.RequiredUniqueChars = 1;
    }

    public static PasswordOptions Configured
    {
        get
        {
            var options = new PasswordOptions();
            Apply(options);
            return options;
        }
    }

    // Identity's error codes, in the order the sentence lists them.
    private static readonly string[] Order =
    [
        nameof(IdentityErrorDescriber.PasswordTooShort),
        nameof(IdentityErrorDescriber.PasswordRequiresUpper),
        nameof(IdentityErrorDescriber.PasswordRequiresLower),
        nameof(IdentityErrorDescriber.PasswordRequiresDigit),
        nameof(IdentityErrorDescriber.PasswordRequiresNonAlphanumeric),
        nameof(IdentityErrorDescriber.PasswordRequiresUniqueChars),
    ];

    // The codes of the rules this password breaks, as Identity would report them.
    public static IReadOnlyList<string> Missing(string password, PasswordOptions options)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(password) || password.Length < options.RequiredLength) missing.Add(nameof(IdentityErrorDescriber.PasswordTooShort));
        if (options.RequireUppercase && !password.Any(IsUpper)) missing.Add(nameof(IdentityErrorDescriber.PasswordRequiresUpper));
        if (options.RequireLowercase && !password.Any(IsLower)) missing.Add(nameof(IdentityErrorDescriber.PasswordRequiresLower));
        if (options.RequireDigit && !password.Any(IsDigit)) missing.Add(nameof(IdentityErrorDescriber.PasswordRequiresDigit));
        if (options.RequireNonAlphanumeric && password.All(c => IsUpper(c) || IsLower(c) || IsDigit(c)))
        {
            missing.Add(nameof(IdentityErrorDescriber.PasswordRequiresNonAlphanumeric));
        }
        if (options.RequiredUniqueChars >= 1 && password.Distinct().Count() < options.RequiredUniqueChars)
        {
            missing.Add(nameof(IdentityErrorDescriber.PasswordRequiresUniqueChars));
        }
        return missing;
    }

    // The sentence for a typed password, or null when it meets every rule.
    public static string? Message(string password, PasswordOptions options) => Message(Missing(password, options), options);

    // The sentence for Identity's errors: only the password rules count (PasswordMismatch is a wrong current password,
    // not a rule). Null when none of them failed.
    public static string? Message(IEnumerable<IdentityError> errors, PasswordOptions options) =>
        Message(errors.Select(e => e.Code).Where(IsRule).ToList(), options);

    public static bool IsRule(IdentityError error) => IsRule(error.Code);

    private static bool IsRule(string code) => Order.Contains(code);

    // "Your password needs a number." / "…at least 8 characters and a capital Latin letter (A–Z)." / "…, … and …".
    // Identity counts only A–Z and a–z as letters, so the words say Latin (the owner's decision: a Greek capital
    // doesn't count, and people should know why).
    public static string? Message(IReadOnlyCollection<string> codes, PasswordOptions options)
    {
        List<string> needs = Needs(Order.Where(codes.Contains).Where(code => Applies(code, options)), options);
        return needs.Count == 0 ? null : $"Your password needs {List(needs)}.";
    }

    // The hint under the field, before anything is typed: "At least 8 characters, with a capital and a small Latin
    // letter (A–Z, a–z) and a number."
    public static string Hint(PasswordOptions options)
    {
        List<string> with = Needs(Order.Skip(1).Where(code => Applies(code, options)), options);
        string length = $"At least {Characters(options.RequiredLength)}";
        return with.Count == 0 ? length + "." : $"{length}, with {List(with)}.";
    }

    // Whether a rule is worth a word. One different character is what any non-empty password has, so Identity's
    // "unique characters" error for an empty password (with the default of 1) says nothing the length doesn't.
    private static bool Applies(string code, PasswordOptions options) => code switch
    {
        nameof(IdentityErrorDescriber.PasswordRequiresUpper) => options.RequireUppercase,
        nameof(IdentityErrorDescriber.PasswordRequiresLower) => options.RequireLowercase,
        nameof(IdentityErrorDescriber.PasswordRequiresDigit) => options.RequireDigit,
        nameof(IdentityErrorDescriber.PasswordRequiresNonAlphanumeric) => options.RequireNonAlphanumeric,
        nameof(IdentityErrorDescriber.PasswordRequiresUniqueChars) => options.RequiredUniqueChars > 1,
        _ => true,
    };

    // The words for these rules, in order; a capital and a small letter both missing read as one.
    private static List<string> Needs(IEnumerable<string> codes, PasswordOptions options)
    {
        List<string> list = codes.ToList();
        bool bothCases = list.Contains(nameof(IdentityErrorDescriber.PasswordRequiresUpper))
                         && list.Contains(nameof(IdentityErrorDescriber.PasswordRequiresLower));
        return list
            .Where(code => !(bothCases && code == nameof(IdentityErrorDescriber.PasswordRequiresLower)))
            .Select(code => bothCases && code == nameof(IdentityErrorDescriber.PasswordRequiresUpper) ? BothCases : Need(code, options))
            .ToList();
    }

    public const string Capital = "a capital Latin letter (A–Z)";
    public const string Small = "a small Latin letter (a–z)";
    private const string BothCases = "a capital and a small Latin letter (A–Z, a–z)";

    private static string Need(string code, PasswordOptions options) => code switch
    {
        nameof(IdentityErrorDescriber.PasswordTooShort) => $"at least {Characters(options.RequiredLength)}",
        nameof(IdentityErrorDescriber.PasswordRequiresUpper) => Capital,
        nameof(IdentityErrorDescriber.PasswordRequiresLower) => Small,
        nameof(IdentityErrorDescriber.PasswordRequiresDigit) => "a number",
        nameof(IdentityErrorDescriber.PasswordRequiresNonAlphanumeric) => "a symbol such as ! or #",
        nameof(IdentityErrorDescriber.PasswordRequiresUniqueChars) => $"at least {options.RequiredUniqueChars} different characters",
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Not a password rule."),
    };

    public static string Characters(int count) => count == 1 ? "1 character" : $"{count} characters";

    // British lists: "a, b and c" (no comma before "and").
    private static string List(IReadOnlyList<string> items) =>
        items.Count == 1 ? items[0] : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

    // As Identity's PasswordValidator: ASCII only.
    private static bool IsDigit(char c) => c is >= '0' and <= '9';
    private static bool IsLower(char c) => c is >= 'a' and <= 'z';
    private static bool IsUpper(char c) => c is >= 'A' and <= 'Z';
}
