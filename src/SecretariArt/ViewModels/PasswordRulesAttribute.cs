using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using SecretariArt.Services;

namespace SecretariArt.ViewModels;

// A new password must meet Identity's rules: checked with the form's other fields, so one message lists everything
// it lacks at once ("Your password needs at least 8 characters and a capital Latin letter (A–Z).", QA B15) instead of
// the length first and Identity's rules on the next try. The rules come from the app's Identity options
// (DataAnnotationsValidator passes the app's services), or the configured ones if there are none. An empty (or
// all-spaces) password is [Required]'s to report.
[AttributeUsage(AttributeTargets.Property)]
public sealed class PasswordRulesAttribute : ValidationAttribute
{
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        // Spaces alone count as empty for [Required], which already says "Choose a password.": one message, not two.
        if (value is not string password || string.IsNullOrWhiteSpace(password))
        {
            return ValidationResult.Success;
        }
        PasswordOptions options = (validationContext.GetService(typeof(IOptions<IdentityOptions>)) as IOptions<IdentityOptions>)?.Value.Password
                                  ?? PasswordRules.Configured;
        string? message = PasswordRules.Message(password, options);
        return message == null
            ? ValidationResult.Success
            : new ValidationResult(message, validationContext.MemberName is string member ? [member] : null);
    }
}
