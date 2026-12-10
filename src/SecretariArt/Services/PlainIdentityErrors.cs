using Microsoft.AspNetCore.Identity;

namespace SecretariArt.Services;

// Identity's errors in our own words (milestone 8). The pages put the field-specific ones under their field (a password
// rule under Password, a wrong current password under Current password) and join the password rules into one sentence
// (PasswordRules); this wording is what shows if one ever reaches a page by itself. Register never shows the "already
// an account" ones (step 9: a taken address answers like a new one and gets an email instead); they keep plain words
// in case another page ever reports them.
// Roles, logins and recovery codes are never shown to anyone, but get plain words too, so no default can leak.
public class PlainIdentityErrors : IdentityErrorDescriber
{
    private static IdentityError Error(string code, string description) => new() { Code = code, Description = description };

    public override IdentityError DefaultError() =>
        Error(nameof(DefaultError), "Something went wrong. Please try again.");

    public override IdentityError ConcurrencyFailure() =>
        Error(nameof(ConcurrencyFailure), "Someone else changed this account at the same time. Please try again.");

    public override IdentityError PasswordMismatch() =>
        Error(nameof(PasswordMismatch), "That isn't your current password.");

    public override IdentityError InvalidToken() =>
        Error(nameof(InvalidToken), "This link has expired or has already been used. Ask for a new one.");

    public override IdentityError RecoveryCodeRedemptionFailed() =>
        Error(nameof(RecoveryCodeRedemptionFailed), "That recovery code didn't work.");

    public override IdentityError LoginAlreadyAssociated() =>
        Error(nameof(LoginAlreadyAssociated), "That sign-in is already linked to another account.");

    public override IdentityError InvalidUserName(string? userName) =>
        Error(nameof(InvalidUserName), "Enter a valid email address, e.g. name@example.com.");

    public override IdentityError InvalidEmail(string? email) =>
        Error(nameof(InvalidEmail), "Enter a valid email address, e.g. name@example.com.");

    // The user name is the email, so both say the same.
    public override IdentityError DuplicateUserName(string userName) =>
        Error(nameof(DuplicateUserName), "There's already an account with this email.");

    public override IdentityError DuplicateEmail(string email) =>
        Error(nameof(DuplicateEmail), "There's already an account with this email.");

    public override IdentityError InvalidRoleName(string? role) =>
        Error(nameof(InvalidRoleName), "That isn't a valid role name.");

    public override IdentityError DuplicateRoleName(string role) =>
        Error(nameof(DuplicateRoleName), "That role already exists.");

    public override IdentityError UserAlreadyHasPassword() =>
        Error(nameof(UserAlreadyHasPassword), "This account already has a password.");

    public override IdentityError UserLockoutNotEnabled() =>
        Error(nameof(UserLockoutNotEnabled), "This account can't be locked.");

    public override IdentityError UserAlreadyInRole(string role) =>
        Error(nameof(UserAlreadyInRole), "This account already has that role.");

    public override IdentityError UserNotInRole(string role) =>
        Error(nameof(UserNotInRole), "This account doesn't have that role.");

    // Each rule on its own, worded as PasswordRules words it when several fail together.
    public override IdentityError PasswordTooShort(int length) =>
        Error(nameof(PasswordTooShort), $"Your password needs at least {PasswordRules.Characters(length)}.");

    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) =>
        Error(nameof(PasswordRequiresUniqueChars), $"Your password needs at least {uniqueChars} different characters.");

    public override IdentityError PasswordRequiresNonAlphanumeric() =>
        Error(nameof(PasswordRequiresNonAlphanumeric), "Your password needs a symbol such as ! or #.");

    public override IdentityError PasswordRequiresDigit() =>
        Error(nameof(PasswordRequiresDigit), "Your password needs a number.");

    public override IdentityError PasswordRequiresLower() =>
        Error(nameof(PasswordRequiresLower), $"Your password needs {PasswordRules.Small}.");

    public override IdentityError PasswordRequiresUpper() =>
        Error(nameof(PasswordRequiresUpper), $"Your password needs {PasswordRules.Capital}.");
}
