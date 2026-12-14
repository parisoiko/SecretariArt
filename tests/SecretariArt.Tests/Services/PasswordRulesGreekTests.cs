using Microsoft.AspNetCore.Identity;
using SecretariArt.Services;

namespace SecretariArt.Tests.Services;

// Greek step 2: the password rules in Greek, as in English (QA B15): one sentence, listing only what the password still
// lacks, with Greek's "και" before the last. The same checks decide, so the form and Identity still agree.
public class PasswordRulesGreekTests
{
    private static readonly PasswordOptions Configured = PasswordRules.Configured;

    [Theory]
    [InlineData("Abcdefgh", "Ο κωδικός πρόσβασης πρέπει να έχει έναν αριθμό.")]
    [InlineData("abcdefg1", "Ο κωδικός πρόσβασης πρέπει να έχει ένα κεφαλαίο λατινικό γράμμα (A–Z).")]
    [InlineData("Abcde1", "Ο κωδικός πρόσβασης πρέπει να έχει τουλάχιστον 8 χαρακτήρες.")]
    [InlineData("abcdefgh", "Ο κωδικός πρόσβασης πρέπει να έχει ένα κεφαλαίο λατινικό γράμμα (A–Z) και έναν αριθμό.")]
    [InlineData("abc", "Ο κωδικός πρόσβασης πρέπει να έχει τουλάχιστον 8 χαρακτήρες, ένα κεφαλαίο λατινικό γράμμα (A–Z) και έναν αριθμό.")]
    [InlineData("!!!", "Ο κωδικός πρόσβασης πρέπει να έχει τουλάχιστον 8 χαρακτήρες, ένα κεφαλαίο και ένα πεζό λατινικό γράμμα (A–Z, a–z) και έναν αριθμό.")]
    // A Greek capital isn't one of Identity's (A–Z): the words say Latin, so a Greek speaker knows why.
    [InlineData("αθήναΑ2026", "Ο κωδικός πρόσβασης πρέπει να έχει ένα κεφαλαίο και ένα πεζό λατινικό γράμμα (A–Z, a–z).")]
    public void TheMessage_ListsOnlyWhatIsMissing_InOneGreekSentence(string password, string expected) =>
        Assert.Equal(expected, TestCulture.In(TestCulture.Greek, () => PasswordRules.Message(password, Configured)));

    [Fact]
    public void TheHint_AndTheCulturePassedExplicitly()
    {
        Assert.Equal("Τουλάχιστον 8 χαρακτήρες, με ένα κεφαλαίο και ένα πεζό λατινικό γράμμα (A–Z, a–z) και έναν αριθμό.",
            TestCulture.In(TestCulture.Greek, () => PasswordRules.Hint(Configured)));
        // A culture given wins over the thread's.
        Assert.Equal("At least 8 characters, with a capital and a small Latin letter (A–Z, a–z) and a number.",
            TestCulture.In(TestCulture.Greek, () => PasswordRules.Hint(Configured, TestCulture.English)));
        Assert.Equal("Ο κωδικός πρόσβασης πρέπει να έχει έναν αριθμό.", PasswordRules.Message("Abcdefgh", Configured, TestCulture.Greek));
        // "1 χαρακτήρα", not "1 χαρακτήρες".
        Assert.Equal("Τουλάχιστον 1 χαρακτήρα.", PasswordRules.Hint(
            new PasswordOptions { RequiredLength = 1, RequireDigit = false, RequireUppercase = false, RequireLowercase = false, RequireNonAlphanumeric = false }, TestCulture.Greek));
    }

    // Identity's own errors (PlainIdentityErrors) in the request's language, each rule as the sentence words it.
    [Fact]
    public void IdentitysErrors_AreGreekOnAGreekRequest()
    {
        var describer = new PlainIdentityErrors();
        (string digit, string upper, string mismatch, string token) = TestCulture.In(TestCulture.Greek, () => (
            describer.PasswordRequiresDigit().Description, describer.PasswordRequiresUpper().Description,
            describer.PasswordMismatch().Description, describer.InvalidToken().Description));

        Assert.Equal("Ο κωδικός πρόσβασης πρέπει να έχει έναν αριθμό.", digit);
        Assert.Equal("Ο κωδικός πρόσβασης πρέπει να έχει ένα κεφαλαίο λατινικό γράμμα (A–Z).", upper);
        Assert.Equal("Αυτός δεν είναι ο τρέχων κωδικός πρόσβασής σας.", mismatch);
        Assert.Equal("Ο σύνδεσμος έχει λήξει ή έχει ήδη χρησιμοποιηθεί. Ζητήστε νέο.", token);
        Assert.Equal("Your password needs a number.", describer.PasswordRequiresDigit().Description);
    }
}
