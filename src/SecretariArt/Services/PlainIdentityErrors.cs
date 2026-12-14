using Microsoft.AspNetCore.Identity;
using SecretariArt.Resources;

namespace SecretariArt.Services;

// Identity's errors in our own words (milestone 8), in the request's language (Greek step 2: ValidationText, keys
// "Identity.{Code}"). The pages put the field-specific ones under their field (a password rule under Password, a wrong
// current password under Current password) and join the password rules into one sentence (PasswordRules); this
// wording is what shows if one ever reaches a page by itself. Register never shows the "already an account" ones
// (step 9: a taken address answers like a new one and gets an email instead); they keep plain words in case another
// page ever reports them.
// Roles, logins and recovery codes are never shown to anyone, but get plain words too, so no default can leak.
public class PlainIdentityErrors : IdentityErrorDescriber
{
    private static IdentityError Error(string code) =>
        new() { Code = code, Description = ResourceText.Get<ValidationText>("Identity." + code) };

    // A password rule alone: "Your password needs a number.", as PasswordRules words it when several fail together.
    private static IdentityError Rule(string code, string need) =>
        new() { Code = code, Description = ResourceText.Format<ValidationText>("Password.Needs", null, need) };

    public override IdentityError DefaultError() => Error(nameof(DefaultError));

    public override IdentityError ConcurrencyFailure() => Error(nameof(ConcurrencyFailure));

    public override IdentityError PasswordMismatch() => Error(nameof(PasswordMismatch));

    public override IdentityError InvalidToken() => Error(nameof(InvalidToken));

    public override IdentityError RecoveryCodeRedemptionFailed() => Error(nameof(RecoveryCodeRedemptionFailed));

    public override IdentityError LoginAlreadyAssociated() => Error(nameof(LoginAlreadyAssociated));

    // The user name is the email, so both say the same.
    public override IdentityError InvalidUserName(string? userName) =>
        new() { Code = nameof(InvalidUserName), Description = ResourceText.Get<ValidationText>("InvalidEmail") };

    public override IdentityError InvalidEmail(string? email) =>
        new() { Code = nameof(InvalidEmail), Description = ResourceText.Get<ValidationText>("InvalidEmail") };

    public override IdentityError DuplicateUserName(string userName) =>
        new() { Code = nameof(DuplicateUserName), Description = ResourceText.Get<ValidationText>("Identity.DuplicateEmail") };

    public override IdentityError DuplicateEmail(string email) => Error(nameof(DuplicateEmail));

    public override IdentityError InvalidRoleName(string? role) => Error(nameof(InvalidRoleName));

    public override IdentityError DuplicateRoleName(string role) => Error(nameof(DuplicateRoleName));

    public override IdentityError UserAlreadyHasPassword() => Error(nameof(UserAlreadyHasPassword));

    public override IdentityError UserLockoutNotEnabled() => Error(nameof(UserLockoutNotEnabled));

    public override IdentityError UserAlreadyInRole(string role) => Error(nameof(UserAlreadyInRole));

    public override IdentityError UserNotInRole(string role) => Error(nameof(UserNotInRole));

    // Each rule on its own, worded as PasswordRules words it when several fail together.
    public override IdentityError PasswordTooShort(int length) =>
        Rule(nameof(PasswordTooShort), PasswordRules.Need(nameof(PasswordTooShort), new PasswordOptions { RequiredLength = length }));

    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) =>
        Rule(nameof(PasswordRequiresUniqueChars), PasswordRules.Need(nameof(PasswordRequiresUniqueChars), new PasswordOptions { RequiredUniqueChars = uniqueChars }));

    public override IdentityError PasswordRequiresNonAlphanumeric() =>
        Rule(nameof(PasswordRequiresNonAlphanumeric), PasswordRules.Need(nameof(PasswordRequiresNonAlphanumeric), PasswordRules.Configured));

    public override IdentityError PasswordRequiresDigit() =>
        Rule(nameof(PasswordRequiresDigit), PasswordRules.Need(nameof(PasswordRequiresDigit), PasswordRules.Configured));

    public override IdentityError PasswordRequiresLower() => Rule(nameof(PasswordRequiresLower), PasswordRules.Small());

    public override IdentityError PasswordRequiresUpper() => Rule(nameof(PasswordRequiresUpper), PasswordRules.Capital());
}
