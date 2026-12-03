using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SecretariArt.Services;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Services;

// QA B15: one sentence under Password lists only what the password still lacks (milestone 8).
public class PasswordRulesTests
{
    private static readonly PasswordOptions Configured = PasswordRules.Configured;

    [Theory]
    // One missing.
    [InlineData("Abcdefgh", "Your password needs a number.")]
    [InlineData("abcdefg1", "Your password needs a capital Latin letter (A–Z).")]
    [InlineData("ABCDEFG1", "Your password needs a small Latin letter (a–z).")]
    [InlineData("Abcde1", "Your password needs at least 8 characters.")]
    // Two missing.
    [InlineData("abcdefgh", "Your password needs a capital Latin letter (A–Z) and a number.")]
    [InlineData("ABC1", "Your password needs at least 8 characters and a small Latin letter (a–z).")]
    [InlineData("abc1", "Your password needs at least 8 characters and a capital Latin letter (A–Z).")]
    // Three missing, and every rule that's configured.
    [InlineData("abc", "Your password needs at least 8 characters, a capital Latin letter (A–Z) and a number.")]
    [InlineData("!!!", "Your password needs at least 8 characters, a capital and a small Latin letter (A–Z, a–z) and a number.")]
    // As Identity: spaces alone don't count towards the length.
    [InlineData("        ", "Your password needs at least 8 characters, a capital and a small Latin letter (A–Z, a–z) and a number.")]
    public void TheMessage_ListsOnlyWhatIsMissing(string password, string expected) =>
        Assert.Equal(expected, PasswordRules.Message(password, Configured));

    [Theory]
    [InlineData("Abcdefg1")]
    [InlineData("Demo!2026")]
    [InlineData("Brand!New2026")]
    public void APasswordThatMeetsEveryRule_HasNoMessage(string password) => Assert.Null(PasswordRules.Message(password, Configured));

    // The rules not used today (a symbol, different characters) are covered too, should they ever be switched on.
    [Fact]
    public void EveryIdentityRule_HasItsWords()
    {
        var strict = new PasswordOptions { RequiredLength = 10, RequireNonAlphanumeric = true, RequiredUniqueChars = 4 };

        Assert.Equal("Your password needs at least 10 characters, a capital and a small Latin letter (A–Z, a–z), a number, a symbol such as ! or # "
                     + "and at least 4 different characters.", PasswordRules.Message("", strict));
        Assert.Equal("Your password needs a symbol such as ! or #.", PasswordRules.Message("Abcdefghi1", strict));
        Assert.Equal("Your password needs at least 6 different characters.", PasswordRules.Message("Aaaaaaa1", new PasswordOptions { RequireNonAlphanumeric = false, RequiredUniqueChars = 6 }));
        Assert.Equal("At least 10 characters, with a capital and a small Latin letter (A–Z, a–z), a number, a symbol such as ! or # and at least 4 "
                     + "different characters.", PasswordRules.Hint(strict));
    }

    // Edges: "1 character", not "1 characters"; Identity's "unique characters" error for an empty password (with the
    // default of 1) adds nothing the length doesn't say.
    [Fact]
    public void Edges_ReadNaturally()
    {
        var one = new PasswordOptions { RequiredLength = 1, RequireDigit = false, RequireUppercase = false, RequireLowercase = false, RequireNonAlphanumeric = false };

        Assert.Equal("At least 1 character.", PasswordRules.Hint(one));
        Assert.Equal("Your password needs at least 1 character.", PasswordRules.Message("", one));
        Assert.Equal("Your password needs at least 1 character.", new PlainIdentityErrors().PasswordTooShort(1).Description);
        Assert.Contains(nameof(IdentityErrorDescriber.PasswordRequiresUniqueChars), PasswordRules.Missing("", Configured));
        Assert.DoesNotContain("different", PasswordRules.Message("", Configured));
    }

    // Spaces alone are empty to [Required] ("Choose a password."): the rules then say nothing more, so one message shows.
    [Fact]
    public void SpacesAlone_GetOneMessage()
    {
        var model = new RegisterViewModel { Password = "        " };
        var results = new List<ValidationResult>();
        Validator.TryValidateProperty(model.Password, new ValidationContext(model) { MemberName = nameof(model.Password) }, results);

        Assert.Equal("Choose a password.", Assert.Single(results).ErrorMessage);
    }

    [Fact]
    public void TheHint_SaysTheConfiguredRule() =>
        Assert.Equal("At least 8 characters, with a capital and a small Latin letter (A–Z, a–z) and a number.", PasswordRules.Hint(Configured));

    // Identity's errors (from CreateAsync, ResetPasswordAsync, ChangePasswordAsync) become the same one sentence; other
    // errors (a wrong current password) aren't rules.
    [Fact]
    public void IdentityErrors_BecomeOneSentence()
    {
        var describer = new PlainIdentityErrors();
        IdentityError[] errors = [describer.PasswordRequiresDigit(), describer.PasswordMismatch(), describer.PasswordTooShort(8), describer.PasswordRequiresUpper()];

        Assert.Equal("Your password needs at least 8 characters, a capital Latin letter (A–Z) and a number.", PasswordRules.Message(errors, Configured));
        Assert.Null(PasswordRules.Message([describer.PasswordMismatch()], Configured));
        Assert.False(PasswordRules.IsRule(describer.PasswordMismatch()));
    }

    // The form's check reads the app's Identity options (DataAnnotationsValidator passes the app's services).
    [Fact]
    public void TheAttribute_UsesTheAppsOptions_OrTheConfiguredOnes()
    {
        var model = new RegisterViewModel { Password = "Abcdefg1" };
        IServiceProvider services = new ServiceCollection()
            .Configure<IdentityOptions>(o => { PasswordRules.Apply(o.Password); o.Password.RequiredLength = 12; }).BuildServiceProvider();

        var results = new List<ValidationResult>();
        Validator.TryValidateProperty(model.Password, new ValidationContext(model, services, null) { MemberName = nameof(model.Password) }, results);
        Assert.Equal("Your password needs at least 12 characters.", Assert.Single(results).ErrorMessage);
        Assert.Equal([nameof(model.Password)], results[0].MemberNames);

        results.Clear();
        Assert.True(Validator.TryValidateProperty(model.Password, new ValidationContext(model) { MemberName = nameof(model.Password) }, results));
    }

    // Every message Identity can give is ours: a new method in a later version of Identity fails this test.
    [Fact]
    public void TheDescriber_RewordsEveryIdentityError()
    {
        MethodInfo[] defaults = typeof(IdentityErrorDescriber).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.IsVirtual && m.ReturnType == typeof(IdentityError)).ToArray();
        Assert.NotEmpty(defaults);
        foreach (MethodInfo method in defaults)
        {
            MethodInfo ours = typeof(PlainIdentityErrors).GetMethod(method.Name, method.GetParameters().Select(p => p.ParameterType).ToArray())!;
            Assert.True(ours.DeclaringType == typeof(PlainIdentityErrors), $"PlainIdentityErrors doesn't reword {method.Name}.");
        }
    }
}
