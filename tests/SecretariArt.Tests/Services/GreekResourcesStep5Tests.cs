using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using SecretariArt.Extensions;
using SecretariArt.Models;
using SecretariArt.Resources;
using SecretariArt.Services;
using SecretariArt.ViewModels;
using ClientPayments = SecretariArt.Client.Resources.PaymentsText;
using ClientWords = SecretariArt.Client.Text.Words;

namespace SecretariArt.Tests.Services;

// Greek step 5: the timetable's and payments' words that code asks for by a key made or passed at run time (a phrase's
// key, a tab's label, a way to pay, a count's form), which the scan of literal localizer calls can't see, are in both
// languages; the validation messages the timetable and payment forms name exist; and the sentences built from parts
// (an unclear amount, a flagged organisation name, a price unit) read right in Greek.
public partial class GreekResourcesTests
{
    private static Dictionary<string, string> Area(string area, bool greek = false, string project = "SecretariArt") =>
        Read(Path.Combine(Repository(), "src", project, "Resources", area + (greek ? ".el.resx" : ".resx")));

    // A phrase's key (Models/Phrase), in the code that makes phrases: every ScheduleText key named there, whether passed
    // to Phrase.Of, kept in a constant or chosen in a switch, is in both files, as itself or as a counted pair.
    [GeneratedRegex(@"""((?:Check|Gap|Draft|Names)\.[A-Za-z]+(?:\.[A-Za-z]+)*)""")]
    private static partial Regex PhraseKey();

    [Fact]
    public void EveryPhraseKey_IsInBothLanguages()
    {
        Dictionary<string, string> english = Area("ScheduleText"), greek = Area("ScheduleText", greek: true);
        string services = Path.Combine(Repository(), "src", "SecretariArt", "Services");
        string[] files =
        [
            Path.Combine(services, "ScheduleChecker.cs"), Path.Combine(services, "TimetableGenerator.cs"),
            Path.Combine(services, "TimetableDraftService.cs"), Path.Combine(services, "ScheduleService.cs"),
            Path.Combine(Repository(), "src", "SecretariArt", "Models", "Phrase.cs"),
        ];
        var keys = files.SelectMany(f => PhraseKey().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)).Distinct().ToList();
        Assert.True(keys.Count > 40, $"Only {keys.Count} phrase keys found.");
        foreach (string key in keys)
        {
            string[] forms = english.ContainsKey(key) ? [key] : [key + ".One", key + ".Other"];
            foreach (string form in forms)
            {
                Assert.True(english.TryGetValue(form, out string? en) && en.Length > 0, $"{form}: no English");
                Assert.True(greek.TryGetValue(form, out string? el) && el.Length > 0, $"{form}: no Greek");
            }
        }
    }

    // The keys picked at run time on the payment pages: the tabs, the ways to pay, "choose how it's paid", the counted
    // reprice words and the price units of the client's island.
    [Fact]
    public void EveryKeyMadeAtRunTime_OfThePaymentPages_IsInBothLanguages()
    {
        foreach (string key in new[] { "Nav.Books", "Nav.CheckIns", "Nav.Prices", "Nav.Settings", PaymentSetupService.ChooseHowItsPaid,
                     "Reprice.Waiting.One", "Reprice.Waiting.Other" })
        {
            AssertSentence(ResourceText.Get<PaymentsText>(key, TestCulture.English), ResourceText.Get<PaymentsText>(key, TestCulture.Greek), key);
        }
        foreach (CoursePricing pricing in Enum.GetValues<CoursePricing>())
        {
            AssertSentence(pricing.Display(TestCulture.English), pricing.Display(TestCulture.Greek), pricing.ToString());
        }
        Assert.Equal("Monthly fee", CoursePricing.Monthly.Display());
        Assert.Equal("Ανά ώρα μαθήματος που παρακολουθείται", CoursePricing.PerClass.Display(TestCulture.Greek));
        Assert.Equal("ανά ώρα μαθήματος", TestCulture.In(TestCulture.Greek, () => SecretariArt.Client.Payments.PriceUnit.For("PerClass")));
        Assert.Equal("ανά μήνα", TestCulture.In(TestCulture.Greek, () => SecretariArt.Client.Payments.PriceUnit.For("Monthly")));
        Assert.Equal("a class", SecretariArt.Client.Payments.PriceUnit.For("PerClass"));
        Assert.NotEqual("Prices.Course", ClientWords.Get<ClientPayments>("Prices.Course", TestCulture.Greek));
    }

    // Every message the timetable and payment forms name is a Messages property with words in both languages.
    [Fact]
    public void EveryValidationMessage_OfTheTimetableAndPaymentForms_IsInBothLanguages()
    {
        Type[] forms = [typeof(SessionFormViewModel), typeof(ChargeFormViewModel), typeof(GiveDiscountViewModel), typeof(PaymentSettingsViewModel),
            typeof(DiscountFormViewModel)];
        var names = forms.SelectMany(f => f.GetProperties())
            .SelectMany(p => p.GetCustomAttributes(typeof(ValidationAttribute), true).Cast<ValidationAttribute>())
            .Select(a =>
            {
                Assert.True(a.ErrorMessageResourceType == typeof(Messages), $"{a.GetType().Name} has its own English message ({a.ErrorMessage}).");
                return a.ErrorMessageResourceName!;
            })
            .Concat([nameof(Messages.AmountAsNumber), nameof(Messages.PercentAsNumber), nameof(Messages.NotAnAmount), "MoneyUnclear"])
            .Distinct().ToList();
        Assert.Contains(nameof(Messages.DueDayBetween), names);
        foreach (string name in names)
        {
            AssertSentence(ResourceText.Get<ValidationText>(name, TestCulture.English), ResourceText.Get<ValidationText>(name, TestCulture.Greek), name);
        }
        Assert.Equal("Επιλέξτε ημέρα από 1 έως 28, ώστε να υπάρχει σε κάθε μήνα.", TestCulture.In(TestCulture.Greek, () =>
            new RangeAttribute(1, 28) { ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.DueDayBetween) }
                .FormatErrorMessage("x")));
    }

    // An amount that could be read two ways says so in the page's language, with its decimal mark.
    [Fact]
    public void AnUnclearAmount_IsExplainedInEachLanguage()
    {
        Assert.False(MoneyText.TryParse("1.250", out _, out string? english));
        string? greek = TestCulture.In(TestCulture.Greek, () => MoneyText.TryParse("1.250", out _, out string? unclear) ? null : unclear);

        Assert.Equal("“1.250” could mean 1250 or 1.25. Write whichever you mean, with no thousands separator.", english);
        Assert.Equal("Το «1.250» μπορεί να σημαίνει 1250 ή 1,25. Γράψτε αυτό που εννοείτε, χωρίς διαχωριστικό χιλιάδων.", greek);
        Assert.Equal("Το «abc» δεν είναι ποσό. Γράψτε το όπως 45 ή 12,50.", TestCulture.In(TestCulture.Greek, () => Messages.NotAnAmount("abc")));
    }

    // A name that could pass for SecretariArt or a site is flagged for the platform admin in their language.
    [Fact]
    public void AFlaggedName_IsExplainedInEachLanguage()
    {
        Assert.Equal("Check this name: it contains a web address and the word SecretariArt. Its emails would come from " +
                     "\"SecretariArt.gr via SecretariArt\", so it could look like a message from SecretariArt or another site.",
            OrganizationNameCheck.Warning("SecretariArt.gr"));
        Assert.Equal("Ελέγξτε αυτό το όνομα: περιέχει μια διεύθυνση ιστοσελίδας και τη λέξη SecretariArt. Τα email του θα έρχονταν από " +
                     "«SecretariArt.gr μέσω SecretariArt», οπότε θα μπορούσαν να μοιάζουν με μηνύματα του SecretariArt ή άλλης ιστοσελίδας.",
            OrganizationNameCheck.Warning("SecretariArt.gr", TestCulture.Greek));
        Assert.Null(OrganizationNameCheck.Warning("Athens Drama School", TestCulture.Greek));
    }

    // The tabs above every payment page are keys of PaymentsText (a literal per tab, read at run time).
    [Fact]
    public void ThePaymentTabs_AreKeys()
    {
        string nav = File.ReadAllText(Path.Combine(Repository(), "src", "SecretariArt", "Components", "Shared", "PaymentsNav.razor"));
        var labels = Regex.Matches(nav, @"""(Nav\.\w+)""\)").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["Nav.Books", "Nav.CheckIns", "Nav.Prices", "Nav.Settings"], labels);
    }
}
