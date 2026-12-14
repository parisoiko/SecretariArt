using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.RegularExpressions;
using SecretariArt.Models;
using SecretariArt.Resources;
using SecretariArt.Services;
using SecretariArt.ViewModels;

namespace SecretariArt.Tests.Services;

// Greek step 2: the words that aren't read through an injected IStringLocalizer (validation attributes, PasswordRules,
// account emails, email settings) are there in both languages, and nothing shows a key instead of words.
public partial class GreekResourcesTests
{
    // ResourceText.Get<Area>("Key"…) and ResourceText.Format<Area>("Key"…): the static way in, scanned like T["…"].
    [GeneratedRegex(@"ResourceText\.(?:Get|Format)<(\w+)>\(\s*""([A-Z][A-Za-z]*(?:\.[A-Z][A-Za-z]*)+)""")]
    private static partial Regex StaticCall();

    [Fact]
    public void EveryKeyReadStatically_IsInItsResourceFile()
    {
        var problems = new List<string>();
        int found = 0;
        string root = Path.Combine(Repository(), "src", "SecretariArt");
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            foreach (Match call in StaticCall().Matches(File.ReadAllText(file)))
            {
                found++;
                string area = call.Groups[1].Value, key = call.Groups[2].Value;
                if (!Read(Path.Combine(root, "Resources", area + ".resx")).ContainsKey(key))
                {
                    problems.Add($"{Path.GetFileName(file)}: \"{key}\" isn't in {area}.resx");
                }
            }
        }

        Assert.Empty(problems);
        Assert.True(found > 3, $"Only {found} static reads found: is the scan still finding the code?");
    }

    // Every message a validation attribute names (ErrorMessageResourceName on Messages) is a property there, and reads
    // words in both languages, not its own name.
    [Fact]
    public void EveryValidationMessage_HasWordsInBothLanguages()
    {
        var problems = new List<string>();
        IEnumerable<(PropertyInfo Property, ValidationAttribute Attribute)> attributes = typeof(Messages).Assembly.GetTypes()
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .SelectMany(p => p.GetCustomAttributes<ValidationAttribute>().Select(a => (p, a)))
            .Where(x => x.a.ErrorMessageResourceName != null);
        foreach ((PropertyInfo property, ValidationAttribute attribute) in attributes)
        {
            if (attribute.ErrorMessageResourceType != typeof(Messages)
                || typeof(Messages).GetProperty(attribute.ErrorMessageResourceName!, BindingFlags.Public | BindingFlags.Static) == null)
            {
                problems.Add($"{property.DeclaringType!.Name}.{property.Name}: {attribute.ErrorMessageResourceName} isn't a Messages property");
            }
        }
        foreach (PropertyInfo message in typeof(Messages).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(p => p.PropertyType == typeof(string)))
        {
            string english = TestCulture.In(TestCulture.English, () => (string)message.GetValue(null)!);
            string greek = TestCulture.In(TestCulture.Greek, () => (string)message.GetValue(null)!);
            if (english == message.Name || greek == message.Name || english == greek)
            {
                problems.Add($"Messages.{message.Name}: \"{english}\" / \"{greek}\"");
            }
        }

        Assert.Empty(problems);
        // And the messages for a value that can't be read.
        foreach (Type type in new[] { typeof(int), typeof(decimal), typeof(DateOnly), typeof(TimeOnly), typeof(string) })
        {
            Assert.Matches(@"\p{IsGreek}", TestCulture.In(TestCulture.Greek, () => Messages.Unreadable(type)));
        }
    }

    // A message filled in by its attribute ({1} the most, {2} the fewest) in the request's language.
    [Fact]
    public void AnAttributesMessage_IsWordedInTheRequestsLanguage()
    {
        var model = new OrganizationRequestViewModel { Name = "x", City = new string('x', 101), ContactEmail = "nope", Type = SecretariArt.Models.OrganizationType.Atelier };
        List<string> Check()
        {
            var results = new List<ValidationResult>();
            Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
            return results.Select(r => r.ErrorMessage!).ToList();
        }

        Assert.Equal(["Use between 2 and 150 characters.", "Use up to 100 characters.", "Enter a valid email address, e.g. name@example.com."],
            TestCulture.In(TestCulture.English, Check));
        Assert.Equal(["Χρησιμοποιήστε από 2 έως 150 χαρακτήρες.", "Χρησιμοποιήστε έως 100 χαρακτήρες.", "Γράψτε μια έγκυρη διεύθυνση email, π.χ. name@example.com."],
            TestCulture.In(TestCulture.Greek, Check));
    }

    // Every email setting (My account, the turn-off page) has its label, topic and note in both languages.
    [Fact]
    public void EveryEmailSetting_HasItsWordsInBothLanguages()
    {
        foreach ((_, EmailSetting setting) in NotificationEmails.Settings)
        {
            var english = setting.Words(TestCulture.English);
            var greek = setting.Words(TestCulture.Greek);
            foreach (string words in new[] { english.Label, english.Topic, english.Note, greek.Label, greek.Topic, greek.Note })
            {
                Assert.DoesNotContain("Setting.", words);
            }
            Assert.Matches(@"\p{IsGreek}", greek.Label + greek.Topic + greek.Note);
            Assert.Equal(english.Label, setting.Label);
        }
    }

    // The account emails, built in Greek: every field has words (no key left), Greek ones, and "Γεια σας," with no name.
    [Fact]
    public void AccountEmails_InGreek_HaveNoKeysLeft()
    {
        EmailContent[] emails =
        [
            AccountEmailSender.ConfirmationEmail("https://x/c", "https://x/f", "el"),
            AccountEmailSender.AlreadyRegisteredEmail("Γιώργος", "https://x/l", "https://x/r", "el"),
            AccountEmailSender.NotYetConfirmedEmail("https://x/r", "el"),
            PasswordResetService.ResetEmail("Γιώργος", "https://x/r", "el"),
        ];
        foreach (EmailContent email in emails)
        {
            string[] texts = [email.Subject, email.Greeting, .. email.Paragraphs, email.Link!.Lead, email.Link.Label, .. email.After, email.Why,
                email.SentBy, email.OpenAddressText, email.OtherLink?.Lead ?? "Ο", email.OtherLink?.Label ?? "Ο"];
            Assert.All(texts, text => Assert.DoesNotMatch(@"^[A-Z][A-Za-z]*(\.[A-Z][A-Za-z]*)+$", text));
            Assert.All(texts.Where(t => t != email.SentBy), text => Assert.Matches(@"\p{IsGreek}", text));
            Assert.Equal("Γεια σας,", email.Greeting);
            Assert.Equal("el", email.Language);
            Assert.Contains("Στάλθηκε από το SecretariArt.", email.PlainText());
        }
        // English is unchanged, the name included once the address is confirmed.
        Assert.Equal("Hello Maria,", PasswordResetService.ResetEmail("Maria", "https://x/r").Greeting);
        Assert.Equal("Hello,", AccountEmailSender.ConfirmationEmail("https://x/c", "https://x/f").Greeting);
    }

    // The keys a Greek-only rule reads (ResourceText.AndList) say "and" in each language.
    [Fact]
    public void AList_JoinsWithTheLanguagesAnd()
    {
        Assert.Equal("a, b and c", ResourceText.AndList(["a", "b", "c"], TestCulture.English));
        Assert.Equal("α, β και γ", ResourceText.AndList(["α", "β", "γ"], TestCulture.Greek));
        Assert.Equal("α", ResourceText.AndList(["α"], TestCulture.Greek));
    }

    // ---- Keys built at run time, which no scan can see: each resolved in both cultures ----

    // A lookup that missed comes back as its key ("Identity.PasswordMismatch", "Setting.ClassChanges.Label").
    private static void AssertWords(string what, string text, bool greek)
    {
        Assert.False(string.IsNullOrWhiteSpace(text), $"{what}: empty");
        Assert.DoesNotMatch(@"(^|\s)[A-Z][A-Za-z]*(\.[A-Z][A-Za-z]*)+($|\s)", text);
        if (greek)
        {
            Assert.Matches(@"\p{IsGreek}", text);
        }
    }

    private static readonly (string Name, System.Globalization.CultureInfo Culture)[] Cultures =
        [("en", TestCulture.English), ("el", TestCulture.Greek)];

    [Fact]
    public void EveryIdentityError_HasWordsInBothLanguages()
    {
        var describer = new PlainIdentityErrors();
        MethodInfo[] overrides = typeof(PlainIdentityErrors).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.ReturnType == typeof(Microsoft.AspNetCore.Identity.IdentityError)).ToArray();
        Assert.True(overrides.Length >= 20, $"Only {overrides.Length} overrides found.");
        foreach ((string name, var culture) in Cultures)
        {
            foreach (MethodInfo method in overrides)
            {
                object?[] args = method.GetParameters().Select(p => p.ParameterType == typeof(int) ? (object)8 : "x").ToArray();
                var error = TestCulture.In(culture, () => (Microsoft.AspNetCore.Identity.IdentityError)method.Invoke(describer, args)!);
                AssertWords($"{method.Name} ({name})", error.Description, name == "el");
            }
        }
    }

    [Fact]
    public void EveryRoleAndOrganisationType_HasItsLabel()
    {
        foreach ((string name, var culture) in Cultures)
        {
            foreach (var role in Enum.GetValues<SecretariArt.Models.MembershipRole>())
            {
                AssertWords($"{role} ({name})", role.Label(culture), name == "el");
            }
            foreach (var type in Enum.GetValues<SecretariArt.Models.OrganizationType>())
            {
                AssertWords($"{type} ({name})", type.Display(culture), name == "el");
            }
        }
    }

    [Fact]
    public void EverySettingKey_ResolvesInBothLanguages()
    {
        foreach ((string name, var culture) in Cultures)
        {
            foreach ((_, EmailSetting setting) in NotificationEmails.Settings)
            {
                var words = setting.Words(culture);
                foreach (string text in new[] { words.Label, words.Topic, words.Note })
                {
                    AssertWords($"{setting.Key} ({name})", text, name == "el");
                }
            }
        }
    }

    // Every rule's words, the hint and the lengths, with every rule switched on.
    [Fact]
    public void EveryPasswordRule_HasItsWords()
    {
        var strict = new Microsoft.AspNetCore.Identity.PasswordOptions { RequiredLength = 10, RequireNonAlphanumeric = true, RequiredUniqueChars = 4 };
        string[] codes = ["PasswordTooShort", "PasswordRequiresUpper", "PasswordRequiresLower", "PasswordRequiresDigit",
            "PasswordRequiresNonAlphanumeric", "PasswordRequiresUniqueChars"];
        foreach ((string name, var culture) in Cultures)
        {
            foreach (string code in codes)
            {
                AssertWords($"{code} ({name})", PasswordRules.Need(code, strict, culture), name == "el");
            }
            AssertWords($"hint ({name})", PasswordRules.Hint(strict, culture), name == "el");
            AssertWords($"all ({name})", PasswordRules.Message("", strict, culture)!, name == "el");
            AssertWords($"one character ({name})", PasswordRules.Characters(1, culture), name == "el");
        }
    }

    // Every account email in both languages: each of its words found (AccountEmailSender.Words' keys).
    [Fact]
    public void EveryAccountEmail_HasItsWordsInBothLanguages()
    {
        foreach ((string name, _) in Cultures)
        {
            EmailContent[] emails =
            [
                AccountEmailSender.ConfirmationEmail("https://x/c", "https://x/f", name),
                AccountEmailSender.AlreadyRegisteredEmail("Maria", "https://x/l", "https://x/r", name),
                AccountEmailSender.NotYetConfirmedEmail("https://x/r", name),
                PasswordResetService.ResetEmail("Maria", "https://x/r", name),
            ];
            foreach (EmailContent email in emails)
            {
                string[] texts = [email.Subject, email.Greeting, .. email.Paragraphs, email.Link!.Lead, email.Link.Label, .. email.After,
                    email.Why, email.OpenAddressText, .. email.OtherLink is { } other ? new[] { other.Lead, other.Label } : []];
                foreach (string text in texts)
                {
                    AssertWords($"{email.Subject} ({name})", text, name == "el");
                }
            }
        }
    }

    // Join's refusals named by role ($"Join.Refused.Already.{role}"), for every role.
    [Fact]
    public void EveryJoinRefusal_ByRole_HasItsWords()
    {
        foreach ((string name, var culture) in Cultures)
        {
            foreach (var role in Enum.GetValues<SecretariArt.Models.MembershipRole>())
            {
                foreach (string key in new[] { $"Join.Refused.Already.{role}", $"Join.Refused.Waiting.{role}" })
                {
                    string text = TestCulture.In(culture, () => (string)TestText.Account[key, "Athens Drama School"]);
                    AssertWords($"{key} ({name})", text, name == "el");
                }
            }
        }
    }
}
